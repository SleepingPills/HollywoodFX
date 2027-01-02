using System;
using System.Runtime.CompilerServices;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;
using Vector3 = System.Numerics.Vector3;

namespace HollywoodFX.Gore.Blood;

/// <summary>Blood has reached a surface. The caller puts a decal there.</summary>
public struct BloodImpact
{
    /// <summary>On the surface.</summary>
    public Vector3 Position;
    /// <summary>Of the surface, pointing away from it.</summary>
    public Vector3 Normal;
    /// <summary>Of the fluid when it arrived, in m/s.</summary>
    public Vector3 Velocity;
    /// <summary>Size scale of the sheet: the scale given to Emit times the pick from the template's sizeScale.</summary>
    public float Scale;
    /// <summary>The handle Emit returned.</summary>
    public int Burst;
}

/// <summary>
/// Blood in the air: a fixed pool of sheets that are simulated on the GPU. Particles disappear when they hit a
/// surface or when their time runs out. Marks on surfaces are up to the caller, who gets the places from
/// <see cref="GetImpact"/> after every <see cref="Simulate"/>.
///
/// Nothing is allocated after construction. A burst takes free sheets from the pool, or the oldest ones when all
/// are in the air. The CPU only supplies the emitter each frame and flies a few ballistic probes per sheet, which
/// find the collision planes and the impacts.
///
/// A template can ask for several pulses. <see cref="Emit"/> starts the first one, <see cref="Simulate"/> the rest
/// when they are due, with new sheets from wherever the wound is by then.
/// </summary>
/*
 * Ported from the prototype in the Unity project, in the same order so that the two can be compared. The uniforms are a contract with
 * BloodSim.compute and BloodSheet.shader. What differs on purpose:
 *
 * - Methods, operators and constructors of Unity's vectors and Mathf are calls into the game here. All the maths is done with
 *   System.Numerics, Unity's structs are only filled in field by field where an engine call wants them.
 * - The arrays for the planes live on the game's side, as handing over a managed array would copy it into a new one on every call.
 * - Each sheet's object is moved to its wound and has bounds of a limited size, for culling and light probes.
 */
public sealed class BloodBurstSystem : IDisposable
{
    public const int MaxPlanes = 8;
    public const int MaxSheetsPerBurst = 4;
    public const int MaxPulses = 16;

    private const float FixedStep = 1f / 120f;
    private const int MaxStepsPerFrame = 4;
    private const int MaxProbes = BloodSheetSettings.MaxProbesAcross * BloodSheetSettings.MaxProbesAlong;

    // Probes fly this much faster than the fluid, so a surface is known before the first drop gets there
    private const float ProbeLead = 2f;

    // Size of BloodParticle in BloodCommon.hlsl
    private const int ParticleStride = 32;

    // Half the size of the cube around the wound that a sheet counts as visible in
    private const float BoundsExtent = 30f;

    private const float Deg2Rad = MathF.PI / 180f;

    private struct Probe
    {
        public Vector3 Position;
        public Vector3 Velocity;
        public float U;
        public float S;
        public bool Born;
        public bool Done;
        public float FlightTime;

        // What it hit, until the fluid behind it gets there too
        public bool Pending;
        public Vector3 HitPoint;
        public Vector3 HitNormal;
        public Vector3 HitVelocity;
        public float DueAge;
    }

    private sealed class Slot
    {
        public int Index;
        public bool Active;
        public int Serial;
        public float Age;
        public float Seed;

        // What this sheet is: the template, its entry in there, and what was picked from its ranges when the burst
        // started. What the sheet can override is read through EmitDuration, Dynamics and the like, not from Settings.
        public BloodBurstSettings Settings;
        public BloodSheetSettings Sheet;
        public float Scale;
        public float Speed;
        public float Cone;
        public float Arc;
        public float Twist;
        public float Tilt;
        public float TiltSide;
        public float VolumeMl;
        public float LobeCells;

        public Vector3 PosPrev, PosCur;
        public Vector3 VelPrev, VelCur;
        public Vector3 AxisPrev, AxisCur;

        public int PlaneCount;
        public readonly Il2CppStructArray<float> Planes = new(MaxPlanes * 4);
        public readonly Il2CppStructArray<float> PlaneHits = new(MaxPlanes * 4);
        public readonly Probe[] Probes = new Probe[MaxProbes];
        public int ProbeCount;

        // Held here for good, as the game's objects are only free to use as long as their wrappers are alive
        public GameObject GameObject;
        public Transform Transform;
        public MeshRenderer Renderer;
        public MaterialPropertyBlock Block;
    }

    // What a pulse emits: every sheet (the first one of a burst), the sheets that follow the burst, or the one sheet
    // with this index, which has its own emission
    private const int AllSheets = -2;
    private const int BurstSheets = -1;

    // A burst that still has pulses to come, or one of its sheets that repeats on its own.
    // Free when there are none remaining.
    private struct PulseRecord
    {
        public int Burst;
        public BloodBurstSettings Settings;
        public int Sheets;
        public float Scale;
        public int Remaining;
        public float Timer;

        // The wound as last given by the caller
        public Vector3 Position;
        public Vector3 Velocity;
        public Vector3 Axis;
    }

    private static class Ids
    {
        public static readonly int Dst = Shader.PropertyToID("_Dst");
        public static readonly int Src = Shader.PropertyToID("_Src");
        public static readonly int Base = Shader.PropertyToID("_Base");
        public static readonly int Rows = Shader.PropertyToID("_Rows");
        public static readonly int Cols = Shader.PropertyToID("_Cols");
        public static readonly int Age = Shader.PropertyToID("_Age");
        public static readonly int Dt = Shader.PropertyToID("_Dt");
        public static readonly int EmitDuration = Shader.PropertyToID("_EmitDuration");
        public static readonly int Seed = Shader.PropertyToID("_Seed");
        public static readonly int LifeRange = Shader.PropertyToID("_LifeRange");
        public static readonly int LobeCells = Shader.PropertyToID("_LobeCells");
        public static readonly int Stagger = Shader.PropertyToID("_Stagger");
        public static readonly int TailVolume = Shader.PropertyToID("_TailVolume");
        public static readonly int EmitPosA = Shader.PropertyToID("_EmitPosA");
        public static readonly int EmitPosB = Shader.PropertyToID("_EmitPosB");
        public static readonly int EmitVelA = Shader.PropertyToID("_EmitVelA");
        public static readonly int EmitVelB = Shader.PropertyToID("_EmitVelB");
        public static readonly int EmitAxisA = Shader.PropertyToID("_EmitAxisA");
        public static readonly int EmitAxisB = Shader.PropertyToID("_EmitAxisB");
        public static readonly int Shape = Shader.PropertyToID("_Shape");
        public static readonly int Shape2 = Shader.PropertyToID("_Shape2");
        public static readonly int Dyn = Shader.PropertyToID("_Dyn");
        public static readonly int Dyn2 = Shader.PropertyToID("_Dyn2");
        public static readonly int TearSim = Shader.PropertyToID("_Tear");
        public static readonly int TearFreq = Shader.PropertyToID("_TearFreq");
        public static readonly int PlaneCount = Shader.PropertyToID("_PlaneCount");
        public static readonly int Planes = Shader.PropertyToID("_Planes");
        public static readonly int PlaneHits = Shader.PropertyToID("_PlaneHits");

        public static readonly int BloodParticles = Shader.PropertyToID("_BloodParticles");
        public static readonly int CellVolume = Shader.PropertyToID("_CellVolume");

        public static readonly int ThickColor = Shader.PropertyToID("_ThickColor");
        public static readonly int ThinColor = Shader.PropertyToID("_ThinColor");
        public static readonly int SpecularColor = Shader.PropertyToID("_SpecularColor");
        public static readonly int Smoothness = Shader.PropertyToID("_Smoothness");
        public static readonly int MinPixels = Shader.PropertyToID("_MinPixels");

        public static readonly int VolumeScale = Shader.PropertyToID("_VolumeScale");
        public static readonly int MaxThickness = Shader.PropertyToID("_MaxThickness");
        public static readonly int MinThickness = Shader.PropertyToID("_MinThickness");
        public static readonly int RimBead = Shader.PropertyToID("_RimBead");
        public static readonly int EdgeThickness = Shader.PropertyToID("_EdgeThickness");
        public static readonly int Ripple = Shader.PropertyToID("_Ripple");
        public static readonly int BumpStrength = Shader.PropertyToID("_BumpStrength");
        public static readonly int Tear = Shader.PropertyToID("_Tear");
        public static readonly int TearGrowth = Shader.PropertyToID("_TearGrowth");
        public static readonly int RimWidth = Shader.PropertyToID("_RimWidth");
        public static readonly int NoiseAmt = Shader.PropertyToID("_NoiseAmt");
        public static readonly int NoiseFreq = Shader.PropertyToID("_NoiseFreq");
        public static readonly int TailSpray = Shader.PropertyToID("_TailSpray");
        public static readonly int StrandVolume = Shader.PropertyToID("_StrandVolume");
        public static readonly int StrandDensity = Shader.PropertyToID("_StrandDensity");
        public static readonly int MaxStrandRadius = Shader.PropertyToID("_MaxStrandRadius");
        public static readonly int MinStrandRadius = Shader.PropertyToID("_MinStrandRadius");
        public static readonly int BeadLength = Shader.PropertyToID("_BeadLength");
        public static readonly int BeadFreq = Shader.PropertyToID("_BeadFreq");
        public static readonly int DropletDensity = Shader.PropertyToID("_DropletDensity");
        public static readonly int DropletSize = Shader.PropertyToID("_DropletSize");
        public static readonly int DropletStretch = Shader.PropertyToID("_DropletStretch");
        public static readonly int DropletMaxStretch = Shader.PropertyToID("_DropletMaxStretch");
    }

    public BloodSystemConfig Config { get; }

    /// <summary>How many impacts fell due during the last call of <see cref="Simulate"/>.</summary>
    public int ImpactCount => _impactCount;

    /// <summary>False when no blood is in the air and no pulses are to come. <see cref="Simulate"/> has nothing to do then.</summary>
    public bool IsActive { get; private set; }

    private readonly Material _sheetMaterial;

    private readonly ComputeShader _compute;
    private readonly int _kernelInit;
    private readonly int _kernelStep;
    private readonly int _rows;
    private readonly int _cols;
    private readonly int _cells;
    private readonly int _groups;

    private readonly ComputeBuffer[] _buffers = new ComputeBuffer[2];
    private int _current;

    private readonly Slot[] _slots;
    private readonly PulseRecord[] _pulses;
    private readonly Mesh _sheetMesh;
    private readonly BloodImpact[] _impacts;
    private int _impactCount;
    private float _accumulator;
    private int _serial;
    private readonly System.Random _random = new();

    // The values of a burst for a sheet that doesn't override them, filled again on every read
    private readonly BloodEmissionSettings _burstEmission = new();
    private readonly BloodDynamicsSettings _burstDynamics = new();
    private readonly BloodTearingSettings _burstTearing = new();
    private readonly BloodVolumeSettings _burstVolume = new();
    private readonly BloodStrandSettings _burstStrands = new();
    private readonly BloodDropSettings _burstDrops = new();

    public BloodBurstSystem(ComputeShader compute, Shader sheetShader, BloodSystemConfig config)
    {
        Config = config;
        _compute = compute;
        _kernelInit = compute.FindKernel("Init");
        _kernelStep = compute.FindKernel("Step");

        _rows = Math.Max(config.rows, 4);
        _cols = Math.Max(config.cols, 4);
        _cells = _rows * _cols;
        _groups = (int)MathF.Ceiling(_cells / 64f);

        var sheetCount = Math.Max(config.maxSheets, 1);
        for (var i = 0; i < 2; i++)
        {
            _buffers[i] = new ComputeBuffer(sheetCount * _cells, ParticleStride, ComputeBufferType.Structured)
            {
                name = $"HFX Blood Particles {i}"
            };
        }

        _sheetMaterial = new Material(sheetShader) { name = "HFX Blood Sheet", hideFlags = HideFlags.HideAndDontSave };

        _sheetMesh = BuildSheetMesh(_rows, _cols);

        _impacts = new BloodImpact[sheetCount * MaxProbes];
        _pulses = new PulseRecord[sheetCount];
        _slots = new Slot[sheetCount];
        for (var i = 0; i < sheetCount; i++)
        {
            var gameObject = new GameObject($"HFX Blood Sheet {i}") { hideFlags = HideFlags.HideAndDontSave, layer = 0 };
            gameObject.AddComponent<MeshFilter>().sharedMesh = _sheetMesh;

            var renderer = gameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = _sheetMaterial;
            renderer.receiveShadows = true;
            renderer.lightProbeUsage = LightProbeUsage.BlendProbes;
            renderer.enabled = false;

            _slots[i] = new Slot
            {
                Index = i,
                GameObject = gameObject,
                Transform = gameObject.transform,
                Renderer = renderer,
                Block = new MaterialPropertyBlock()
            };
        }

        ApplyConfig();
    }

    /// <summary>
    /// Starts a burst: one sheet for every entry of the template, each with its own pick from the ranges.
    /// Returns a handle to keep feeding the emitter with <see cref="SetEmitter"/> while <see cref="IsEmitting"/>.
    /// If the template asks for more than one pulse, <see cref="Simulate"/> emits the others under the same handle.
    /// </summary>
    /// <param name="settings">The template. Has to stay as it is from here on.</param>
    /// <param name="position">Where the wound is.</param>
    /// <param name="velocity">How fast it moves.</param>
    /// <param name="axis">The direction the blood leaves it in.</param>
    /// <param name="scale">Size of the burst, on top of the size scale of the template. 2 is twice as big in every direction.</param>
    public int Emit(BloodBurstSettings settings, Vector3 position, Vector3 velocity, Vector3 axis, float scale = 1f)
    {
        if (++_serial == 0)
            _serial = 1;

        // Simulate finds out when it's over
        IsActive = true;

        EmitPulse(_serial, settings, AllSheets, position, velocity, axis, scale);

        // A sheet with its own emission repeats on its own, the others together with the burst
        var sheets = settings.sheets;
        var followers = false;

        for (var i = 0; i < sheets.Length; i++)
            followers |= sheets[i] != null && !HasOwnEmission(sheets[i]);

        if (followers)
            AddRepeats(_serial, settings, BurstSheets, settings.pulses, settings.pulseInterval, position, velocity, axis, scale);

        for (var i = 0; i < sheets.Length; i++)
        {
            if (!HasOwnEmission(sheets[i]))
                continue;

            var emission = sheets[i].emission;
            AddRepeats(_serial, settings, i, emission.pulses, emission.pulseInterval, position, velocity, axis, scale);
        }

        return _serial;
    }

    private void AddRepeats(
        int burst, BloodBurstSettings settings, int sheets, IntRange range, float interval,
        Vector3 position, Vector3 velocity, Vector3 axis, float scale)
    {
        var pulses = interval > 0f ? Math.Clamp(range.Pick(_random), 1, MaxPulses) : 1;
        if (pulses <= 1)
            return;

        _pulses[FindPulseRecord()] = new PulseRecord
        {
            Burst = burst,
            Settings = settings,
            Sheets = sheets,
            Scale = scale,
            Remaining = pulses - 1,
            Timer = interval,
            Position = position,
            Velocity = velocity,
            Axis = axis
        };
    }

    // One emission of a burst, the first or a later one. See AllSheets for which of its sheets.
    private void EmitPulse(
        int burst, BloodBurstSettings settings, int which, Vector3 position, Vector3 velocity, Vector3 axis, float scale)
    {
        axis = axis.LengthSquared() > 1e-8f ? Vector3.Normalize(axis) : Vector3.UnitY;
        scale = MathF.Max(scale * settings.sizeScale.Pick(_random), 0.05f);

        // The floor under the wound is where most of it ends up, don't wait for a probe to find it
        var floor = default(RaycastHit);
        var hasFloor = Config.collisions &&
                       Physics.Raycast(
                           ToUnity(position), ToUnity(-Vector3.UnitY), out floor, 4f, Config.collisionMask, QueryTriggerInteraction.Ignore
                       );

        var sheets = settings.sheets;
        var count = 0;

        for (var i = 0; i < sheets.Length && count < MaxSheetsPerBurst; i++)
        {
            var sheet = sheets[i];
            if (sheet == null)
                continue;

            if (which == BurstSheets ? HasOwnEmission(sheet) : which != AllSheets && which != i)
                continue;

            if (sheet.chance < 1f && _random.NextDouble() >= sheet.chance)
                continue;

            var slot = StartSheet(burst, settings, i, position, velocity, axis, scale);
            if (hasFloor)
                AddPlane(slot, ToNumerics(floor.m_Point), ToNumerics(floor.m_Normal), Config.planeRadius * 3f);

            count++;
        }
    }

    /// <summary>True while the wound of this burst is still feeding its sheets, or has pulses to come.</summary>
    public bool IsEmitting(int burst)
    {
        for (var i = 0; i < _pulses.Length; i++)
        {
            if (_pulses[i].Remaining > 0 && _pulses[i].Burst == burst)
                return true;
        }

        for (var i = 0; i < _slots.Length; i++)
        {
            var slot = _slots[i];
            if (slot.Active && slot.Serial == burst && slot.Age < EmitDuration(slot))
                return true;
        }

        return false;
    }

    /// <summary>Where the wound is now. Call every frame while the burst is emitting, also between its pulses.</summary>
    public void SetEmitter(int burst, Vector3 position, Vector3 velocity, Vector3 axis)
    {
        var hasAxis = axis.LengthSquared() > 1e-8f;
        if (hasAxis)
            axis = Vector3.Normalize(axis);

        for (var i = 0; i < _pulses.Length; i++)
        {
            ref var record = ref _pulses[i];
            if (record.Remaining <= 0 || record.Burst != burst)
                continue;

            record.Position = position;
            record.Velocity = velocity;
            if (hasAxis)
                record.Axis = axis;
        }

        for (var i = 0; i < _slots.Length; i++)
        {
            var slot = _slots[i];
            if (!slot.Active || slot.Serial != burst)
                continue;

            slot.PosCur = position;
            slot.VelCur = velocity;
            if (hasAxis)
                slot.AxisCur = Lean(axis, slot.Tilt, slot.TiltSide);
        }
    }

    /// <summary>
    /// The burst has no pulses to come any more, for when its wound is gone or nobody will tell where it is.
    /// What is in the air stays.
    /// </summary>
    public void Stop(int burst)
    {
        for (var i = 0; i < _pulses.Length; i++)
        {
            if (_pulses[i].Burst == burst)
                _pulses[i].Remaining = 0;
        }
    }

    /// <summary>Colours, shadows and the like have changed in the config.</summary>
    public void ApplyConfig()
    {
        var config = Config;
        _sheetMaterial.SetColor(Ids.ThickColor, config.thickColor);
        _sheetMaterial.SetColor(Ids.ThinColor, config.thinColor);
        _sheetMaterial.SetColor(Ids.SpecularColor, config.specularColor);
        _sheetMaterial.SetFloat(Ids.Smoothness, config.smoothness);
        _sheetMaterial.SetFloat(Ids.MinPixels, config.minPixels);

        var shadows = config.castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
        for (var i = 0; i < _slots.Length; i++)
            _slots[i].Renderer.shadowCastingMode = shadows;
    }

    /// <summary>One of the places where blood reached a surface during the last call of <see cref="Simulate"/>.</summary>
    public ref readonly BloodImpact GetImpact(int index)
    {
        return ref _impacts[index];
    }

    public void Simulate(float deltaTime)
    {
        _impactCount = 0;
        EmitDuePulses(deltaTime);

        _accumulator += deltaTime;
        var steps = (int)MathF.Floor(_accumulator / FixedStep);
        if (steps > MaxStepsPerFrame)
        {
            steps = MaxStepsPerFrame;
            _accumulator = 0f;
        }
        else
        {
            _accumulator -= steps * FixedStep;
        }

        if (steps == 0)
            return;

        // Between two pulses, or after the last one
        if (!HasActiveSheets())
        {
            IsActive = HasPendingPulses();
            return;
        }

        // The emitters are where the wounds are now, but the steps end a little before now: by what is left
        // over for the next frame. Going all the way would move the wounds in jumps when the frame rate is uneven.
        var simulated = steps * FixedStep;
        var reach = simulated / (simulated + _accumulator);

        _compute.SetInt(Ids.Rows, _rows);
        _compute.SetInt(Ids.Cols, _cols);
        _compute.SetFloat(Ids.Dt, FixedStep);

        for (var step = 0; step < steps; step++)
        {
            var t0 = step / (float)steps * reach;
            var t1 = (step + 1) / (float)steps * reach;

            _compute.SetBuffer(_kernelStep, Ids.Src, _buffers[_current]);
            _compute.SetBuffer(_kernelStep, Ids.Dst, _buffers[1 - _current]);

            for (var i = 0; i < _slots.Length; i++)
            {
                var slot = _slots[i];
                if (!slot.Active)
                    continue;

                slot.Age += FixedStep;
                SetSheetUniforms(slot);

                _compute.SetFloat(Ids.Age, slot.Age);
                _compute.SetVector(Ids.EmitPosA, Pack(Vector3.Lerp(slot.PosPrev, slot.PosCur, t0)));
                _compute.SetVector(Ids.EmitPosB, Pack(Vector3.Lerp(slot.PosPrev, slot.PosCur, t1)));
                _compute.SetVector(Ids.EmitVelA, Pack(Vector3.Lerp(slot.VelPrev, slot.VelCur, t0)));
                _compute.SetVector(Ids.EmitVelB, Pack(Vector3.Lerp(slot.VelPrev, slot.VelCur, t1)));
                _compute.SetVector(Ids.EmitAxisA, Pack(Slerp(slot.AxisPrev, slot.AxisCur, t0)));
                _compute.SetVector(Ids.EmitAxisB, Pack(Slerp(slot.AxisPrev, slot.AxisCur, t1)));
                _compute.SetInt(Ids.PlaneCount, slot.PlaneCount);
                _compute.SetFloats(Ids.Planes, slot.Planes);
                _compute.SetFloats(Ids.PlaneHits, slot.PlaneHits);
                _compute.Dispatch(_kernelStep, _groups, 1, 1);
            }

            _current = 1 - _current;
        }

        for (var i = 0; i < _slots.Length; i++)
        {
            var slot = _slots[i];
            if (!slot.Active)
                continue;

            if (Config.collisions)
            {
                UpdateProbes(slot, simulated);
                ReportImpacts(slot);
            }

            slot.PosPrev = Vector3.Lerp(slot.PosPrev, slot.PosCur, reach);
            slot.VelPrev = Vector3.Lerp(slot.VelPrev, slot.VelCur, reach);
            slot.AxisPrev = Slerp(slot.AxisPrev, slot.AxisCur, reach);

            // The last particle out has reached the longest lifetime
            if (slot.Age >= EmitDuration(slot) + LifeRange(slot).y)
            {
                slot.Active = false;
                slot.Renderer.enabled = false;
            }
        }

        _sheetMaterial.SetBuffer(Ids.BloodParticles, _buffers[_current]);
    }

    public void Dispose()
    {
        for (var i = 0; i < _slots.Length; i++)
            DestroyObject(_slots[i].GameObject);

        _buffers[0]?.Release();
        _buffers[1]?.Release();

        DestroyObject(_sheetMesh);
        DestroyObject(_sheetMaterial);
    }

    private static void DestroyObject(Object target)
    {
        if (target != null)
            Object.Destroy(target);
    }

    private bool HasActiveSheets()
    {
        for (var i = 0; i < _slots.Length; i++)
        {
            if (_slots[i].Active)
                return true;
        }

        return false;
    }

    private bool HasPendingPulses()
    {
        for (var i = 0; i < _pulses.Length; i++)
        {
            if (_pulses[i].Remaining > 0)
                return true;
        }

        return false;
    }

    private void EmitDuePulses(float deltaTime)
    {
        for (var i = 0; i < _pulses.Length; i++)
        {
            ref var record = ref _pulses[i];
            if (record.Remaining <= 0)
                continue;

            record.Timer -= deltaTime;
            if (record.Timer > 0f)
                continue;

            // One pulse per call at most, what a long frame has missed is not made up for
            record.Timer = MathF.Max(record.Timer + PulseInterval(record.Settings, record.Sheets), 0f);
            record.Remaining--;
            EmitPulse(record.Burst, record.Settings, record.Sheets, record.Position, record.Velocity, record.Axis, record.Scale);
        }
    }

    // The interval of the repeats of a burst, or of one of its sheets that has its own emission
    private static float PulseInterval(BloodBurstSettings settings, int which)
    {
        return which < 0 ? settings.pulseInterval : settings.sheets[which].emission.pulseInterval;
    }

    // A free record, or else the one of the burst that was started first
    private int FindPulseRecord()
    {
        var oldest = 0;

        for (var i = 0; i < _pulses.Length; i++)
        {
            if (_pulses[i].Remaining <= 0)
                return i;

            // By distance to the newest handle, which still works after the handles have wrapped around
            if (unchecked(_serial - _pulses[i].Burst) > unchecked(_serial - _pulses[oldest].Burst))
                oldest = i;
        }

        return oldest;
    }

    private Slot StartSheet(
        int burst, BloodBurstSettings settings, int sheetIndex,
        Vector3 position, Vector3 velocity, Vector3 axis, float scale)
    {
        var slot = FindSlot();
        var sheet = settings.sheets[sheetIndex];
        var random = _random;

        slot.Active = true;
        slot.Serial = burst;
        slot.Age = 0f;
        slot.Seed = (float)random.NextDouble();
        slot.Settings = settings;
        slot.Sheet = sheet;
        slot.Scale = scale;
        slot.Speed = sheet.speed.Pick(random);
        slot.Cone = sheet.coneDeg.Pick(random) * Deg2Rad;
        slot.Arc = sheet.arcDeg.Pick(random) * Deg2Rad;
        slot.Twist = sheet.twistDeg.Pick(random) * Deg2Rad;
        slot.Tilt = sheet.tiltDeg.Pick(random) * Deg2Rad;
        slot.TiltSide = (float)random.NextDouble() * MathF.PI * 2f;
        slot.VolumeMl = sheet.volumeMl.Pick(random);

        // See BloodLobes in BloodCommon.hlsl for how many tongues the cells of the noise make
        slot.LobeCells = MathF.Max(sheet.tongues.Pick(random) * 3f - 2f, 1f);

        axis = Lean(axis, slot.Tilt, slot.TiltSide);
        slot.PosPrev = slot.PosCur = position;
        slot.VelPrev = slot.VelCur = velocity;
        slot.AxisPrev = slot.AxisCur = axis;
        slot.PlaneCount = 0;
        slot.Planes.AsSpan().Clear();
        slot.PlaneHits.AsSpan().Clear();

        var across = Math.Clamp(sheet.probesAcross, 1, BloodSheetSettings.MaxProbesAcross);
        var along = Math.Clamp(sheet.probesAlong, 1, BloodSheetSettings.MaxProbesAlong);
        slot.ProbeCount = across * along;

        for (var a = 0; a < across; a++)
        {
            for (var b = 0; b < along; b++)
            {
                slot.Probes[a * along + b] = new Probe
                {
                    U = (a + 0.5f) / across,
                    S = b / (float)along
                };
            }
        }

        _compute.SetInt(Ids.Base, slot.Index * _cells);
        _compute.SetInt(Ids.Rows, _rows);
        _compute.SetInt(Ids.Cols, _cols);
        _compute.SetVector(Ids.EmitPosB, Pack(position));

        for (var i = 0; i < 2; i++)
        {
            _compute.SetBuffer(_kernelInit, Ids.Dst, _buffers[i]);
            _compute.Dispatch(_kernelInit, _groups, 1, 1);
        }

        // The shader ignores where the object is, but culling and the light probes go by it
        slot.Transform.position = ToUnity(position);

        FillBlock(slot);
        slot.Renderer.SetPropertyBlock(slot.Block);
        slot.Renderer.enabled = true;
        return slot;
    }

    // A free sheet, or else the one that has been in the air the longest
    private Slot FindSlot()
    {
        Slot oldest = null;

        for (var i = 0; i < _slots.Length; i++)
        {
            var slot = _slots[i];
            if (!slot.Active)
                return slot;

            if (oldest == null || slot.Age > oldest.Age)
                oldest = slot;
        }

        return oldest;
    }

    // The wound direction, leaned over by the tilt of a sheet
    private static Vector3 Lean(Vector3 axis, float tilt, float side)
    {
        if (tilt < 1e-5f)
            return axis;

        var up = MathF.Abs(axis.Y) < 0.95f ? Vector3.UnitY : Vector3.UnitX;
        var t = Vector3.Normalize(Vector3.Cross(up, axis));
        var b = Vector3.Cross(axis, t);
        var away = t * MathF.Cos(side) + b * MathF.Sin(side);
        return Vector3.Normalize(axis * MathF.Cos(tilt) + away * MathF.Sin(tilt));
    }

    // A surface that stops the particles of the sheet, valid within the radius around the point
    private static void AddPlane(Slot slot, Vector3 point, Vector3 normal, float radius)
    {
        var planes = slot.Planes.AsSpan();
        var planeHits = slot.PlaneHits.AsSpan();

        normal = Vector3.Normalize(normal);
        var d = -Vector3.Dot(normal, point);

        // Same surface as one we already have: widen that one
        for (var i = 0; i < slot.PlaneCount; i++)
        {
            var n = new Vector3(planes[i * 4], planes[i * 4 + 1], planes[i * 4 + 2]);
            if (Vector3.Dot(n, normal) < 0.97f || MathF.Abs(planes[i * 4 + 3] - d) > 0.04f)
                continue;

            var center = new Vector3(planeHits[i * 4], planeHits[i * 4 + 1], planeHits[i * 4 + 2]);
            planeHits[i * 4 + 3] = MathF.Max(planeHits[i * 4 + 3], Vector3.Distance(center, point) + radius);
            return;
        }

        if (slot.PlaneCount >= MaxPlanes)
            return;

        var index = slot.PlaneCount++;
        planes[index * 4] = normal.X;
        planes[index * 4 + 1] = normal.Y;
        planes[index * 4 + 2] = normal.Z;
        planes[index * 4 + 3] = d;
        planeHits[index * 4] = point.X;
        planeHits[index * 4 + 1] = point.Y;
        planeHits[index * 4 + 2] = point.Z;
        planeHits[index * 4 + 3] = radius;
    }

    // A burst at scale 2 is the same burst twice as big: every length doubles and the fluid is eight times as much.
    // It also has to move faster by the square root of the scale to trace the same arcs under the same gravity.
    private float CellVolume(Slot slot)
    {
        return slot.VolumeMl * 1e-6f * slot.Scale * slot.Scale * slot.Scale / _cells;
    }

    // Shortest (x) and longest (y) lifetime of a particle, from the sheet if it has its own emission.
    // A bigger burst traces its arcs in more time, by the square root too.
    private static Vector4 LifeRange(Slot slot)
    {
        var lifetime = HasOwnEmission(slot.Sheet) ? slot.Sheet.emission.particleLifetime : slot.Settings.particleLifetime;
        var root = MathF.Sqrt(slot.Scale);
        return Pack(lifetime.min * root, MathF.Max(lifetime.min, lifetime.max) * root, 0f, 0f);
    }

    // What a sheet can override comes from here and nowhere else: its own values if it overrides them, else those
    // of the burst. A group that is missing from the JSON counts as not overridden. The groups are only good until
    // the next sheet is asked for, and must not be written to.
    private static bool HasOwnEmission(BloodSheetSettings sheet)
    {
        return sheet != null && sheet.overrideEmission && sheet.emission != null;
    }

    // Read without the shared group: this is asked for from all over, also while another group is in use
    private static float EmitDuration(Slot slot)
    {
        return HasOwnEmission(slot.Sheet) ? slot.Sheet.emission.emitDuration : slot.Settings.emitDuration;
    }

    // How far the particles of a row leave the wound one by one instead of together, 0 to 1. A row as a whole is
    // what makes a sheet, but a sheet that is emitted for seconds has so few rows per second that each shows as a
    // pulse. Rows that come faster than the first of these are left alone, slower than the second fully spread:
    // with 72 rows nothing changes up to an emit duration of 1 s, and all of it is there from 1.6 s.
    private const float StaggerFrom = 1f / 70f;
    private const float StaggerFull = 1f / 45f;

    private float Stagger(Slot slot)
    {
        return Math.Clamp((EmitDuration(slot) / (_rows - 1) - StaggerFrom) / (StaggerFull - StaggerFrom), 0f, 1f);
    }

    // The fluid of the last blood out as BloodVolumeProfile in BloodCommon.hlsl wants it, where the first is at 0.6.
    // In double, so that the default comes out as exactly the 2.2 that was fixed before this was a setting.
    private static float TailVolume(BloodEmissionSettings emission)
    {
        return (float)(0.6 * MathF.Max(emission.tailVolume, 0f));
    }

    private BloodEmissionSettings Emission(Slot slot)
    {
        if (HasOwnEmission(slot.Sheet))
            return slot.Sheet.emission;

        slot.Settings.CopyTo(_burstEmission);
        return _burstEmission;
    }

    private BloodDynamicsSettings Dynamics(Slot slot)
    {
        if (slot.Sheet.overrideDynamics && slot.Sheet.dynamics != null)
            return slot.Sheet.dynamics;

        slot.Settings.CopyTo(_burstDynamics);
        return _burstDynamics;
    }

    private BloodTearingSettings Tearing(Slot slot)
    {
        if (slot.Sheet.overrideTearing && slot.Sheet.tearing != null)
            return slot.Sheet.tearing;

        slot.Settings.CopyTo(_burstTearing);
        return _burstTearing;
    }

    private BloodVolumeSettings Volume(Slot slot)
    {
        if (slot.Sheet.overrideVolume && slot.Sheet.volume != null)
            return slot.Sheet.volume;

        slot.Settings.CopyTo(_burstVolume);
        return _burstVolume;
    }

    private BloodStrandSettings Strands(Slot slot)
    {
        if (slot.Sheet.overrideStrands && slot.Sheet.strands != null)
            return slot.Sheet.strands;

        slot.Settings.CopyTo(_burstStrands);
        return _burstStrands;
    }

    private BloodDropSettings Drops(Slot slot)
    {
        if (slot.Sheet.overrideDrops && slot.Sheet.drops != null)
            return slot.Sheet.drops;

        slot.Settings.CopyTo(_burstDrops);
        return _burstDrops;
    }

    private void SetSheetUniforms(Slot slot)
    {
        var emission = Emission(slot);
        var dynamics = Dynamics(slot);
        var tearing = Tearing(slot);
        var strands = Strands(slot);
        var scale = slot.Scale;
        var root = MathF.Sqrt(scale);

        _compute.SetInt(Ids.Base, slot.Index * _cells);
        _compute.SetFloat(Ids.Seed, slot.Seed);
        _compute.SetFloat(Ids.EmitDuration, EmitDuration(slot));
        _compute.SetVector(Ids.LifeRange, LifeRange(slot));
        _compute.SetFloat(Ids.LobeCells, slot.LobeCells);
        _compute.SetFloat(Ids.Stagger, Stagger(slot));
        _compute.SetFloat(Ids.TailVolume, TailVolume(emission));
        _compute.SetVector(Ids.Shape, Pack(slot.Speed * root, slot.Cone, slot.Arc, slot.Twist));
        _compute.SetVector(Ids.Shape2, Pack(emission.tailSpeed, emission.speedNoise, emission.directionNoise, emission.emitRadius * scale));
        _compute.SetVector(Ids.Dyn, Pack(dynamics.viscosity / root, dynamics.tension / scale, dynamics.drag, dynamics.gravity));
        _compute.SetVector(Ids.Dyn2, Pack(emission.inheritVelocity, dynamics.turbulence, CellVolume(slot), scale));
        _compute.SetVector(Ids.TearSim, Pack(
            tearing.tearThicknessMm * 0.001f * scale, tearing.tearGrowth / root, tearing.tailSpray, strands.strandDensity));
        _compute.SetVector(Ids.TearFreq, Pack(
            tearing.tearNoiseAcross, tearing.tearNoiseAlong, strands.beadLength * scale, MathF.Max(dynamics.dropDragMm * scale, 0.05f)));
    }

    // The look of a sheet. Has to describe the same sheet as SetSheetUniforms, the shader and the simulation
    // decide separately where the film has torn.
    private void FillBlock(Slot slot)
    {
        var tearing = Tearing(slot);
        var volume = Volume(slot);
        var strands = Strands(slot);
        var drops = Drops(slot);
        var emission = Emission(slot);
        var scale = slot.Scale;
        var root = MathF.Sqrt(scale);
        var block = slot.Block;

        block.SetFloat(Ids.Base, slot.Index * _cells);
        block.SetFloat(Ids.Rows, _rows);
        block.SetFloat(Ids.Cols, _cols);
        block.SetVector(Ids.LifeRange, LifeRange(slot));
        block.SetFloat(Ids.LobeCells, slot.LobeCells);
        block.SetFloat(Ids.TailVolume, TailVolume(emission));
        block.SetFloat(Ids.Seed, slot.Seed);
        block.SetFloat(Ids.CellVolume, CellVolume(slot));

        block.SetFloat(Ids.VolumeScale, volume.thicknessExaggeration);
        block.SetFloat(Ids.MaxThickness, volume.maxThickness * scale);
        block.SetFloat(Ids.MinThickness, volume.minThickness * scale);
        block.SetFloat(Ids.RimBead, volume.rimBead * scale);
        block.SetFloat(Ids.EdgeThickness, volume.edgeThickness);
        block.SetFloat(Ids.Ripple, volume.ripple);
        block.SetFloat(Ids.BumpStrength, volume.rimRounding);
        block.SetFloat(Ids.Tear, tearing.tearThicknessMm * 0.001f * scale);
        block.SetFloat(Ids.TearGrowth, tearing.tearGrowth / root);
        block.SetFloat(Ids.RimWidth, tearing.rimWidth);
        block.SetFloat(Ids.NoiseAmt, tearing.tearNoise);
        block.SetVector(Ids.NoiseFreq, Pack(tearing.tearNoiseAcross, tearing.tearNoiseAlong, 0f, 0f));
        block.SetFloat(Ids.TailSpray, tearing.tailSpray);
        block.SetFloat(Ids.StrandVolume, strands.strandVolume);
        block.SetFloat(Ids.StrandDensity, strands.strandDensity);
        block.SetFloat(Ids.MaxStrandRadius, strands.maxStrandRadius * scale);
        block.SetFloat(Ids.MinStrandRadius, strands.minStrandRadius * scale);
        block.SetFloat(Ids.BeadLength, strands.beadLength * scale);
        block.SetFloat(Ids.BeadFreq, strands.beadFrequency);
        block.SetFloat(Ids.DropletDensity, drops.dropletDensity);
        block.SetVector(Ids.DropletSize, Pack(drops.dropletSize.min, drops.dropletSize.max, 0f, 0f));
        block.SetFloat(Ids.DropletStretch, drops.dropletStretch);
        block.SetFloat(Ids.DropletMaxStretch, drops.dropletMaxStretch);
    }

    // A few particles flown on the CPU along the same paths as the sheet, ahead of it. Where one hits the world,
    // the sheet gets a plane that stops its particles, and an impact falls due when the fluid arrives. This stands in
    // for a GPU readback, which the game build doesn't have.
    // Every other probe flies like the fastest drops, the rest like the slow film.
    private void UpdateProbes(Slot slot, float deltaTime)
    {
        var emission = Emission(slot);
        var dynamics = Dynamics(slot);
        var emitDuration = EmitDuration(slot);
        var config = Config;
        var probes = slot.Probes;
        var root = MathF.Sqrt(slot.Scale);
        var maxLifetime = LifeRange(slot).y;

        for (var i = 0; i < slot.ProbeCount; i++)
        {
            ref var probe = ref probes[i];
            if (probe.Done)
                continue;

            var fast = (i & 1) == 0;

            if (!probe.Born)
            {
                if (slot.Age < probe.S * emitDuration)
                    continue;

                var n = slot.AxisCur;
                EmitFrame(n, slot.Seed, out var t, out var b);

                var phi = (probe.U - 0.5f) * slot.Arc + probe.S * slot.Twist;
                var radial = MathF.Cos(phi) * t + MathF.Sin(phi) * b;
                var direction = Vector3.Normalize(n * MathF.Cos(slot.Cone) + radial * MathF.Sin(slot.Cone));
                var speed = slot.Speed * root * (1f + (emission.tailSpeed - 1f) * MathF.Pow(probe.S, 0.6f));
                if (fast)
                    speed *= 1f + emission.speedNoise;

                probe.Position = slot.PosCur;
                probe.Velocity = slot.VelCur * emission.inheritVelocity + direction * speed;
                probe.Born = true;
            }

            var step = deltaTime * ProbeLead;
            var dragMm = (fast ? MathF.Max(dynamics.dropDragMm, 0.1f) : 0.6f) * slot.Scale;

            var velocity = probe.Velocity;
            velocity -= velocity * MathF.Min(velocity.Length() * dynamics.drag / dragMm * step, 0.9f);
            velocity.Y -= dynamics.gravity * step;

            var from = probe.Position;
            var move = velocity * step;
            var distance = move.Length();

            if (distance > 1e-5f &&
                Physics.Raycast(
                    ToUnity(from), ToUnity(move / distance), out var hit, distance + 0.05f, config.collisionMask, QueryTriggerInteraction.Ignore
                ))
            {
                var hitPoint = ToNumerics(hit.m_Point);
                var hitNormal = ToNumerics(hit.m_Normal);

                AddPlane(slot, hitPoint, hitNormal, config.planeRadius);
                probe.Done = true;

                // The ray reaches a little further than the step
                probe.FlightTime += step * MathF.Min(hit.m_Distance / distance, 1f);

                // Fluid on the same path takes as long, but in sheet time: the probe is here early.
                // What would take longer than the longest lifetime never arrives.
                if (probe.FlightTime <= maxLifetime)
                {
                    probe.Pending = true;
                    probe.HitPoint = hitPoint;
                    probe.HitNormal = hitNormal;
                    probe.HitVelocity = velocity;
                    probe.DueAge = probe.S * emitDuration + probe.FlightTime;
                }

                continue;
            }

            probe.Position = from + move;
            probe.Velocity = velocity;
            probe.FlightTime += step;

            // No fluid lasts this long, whatever is further along the path doesn't matter
            if (probe.FlightTime > maxLifetime)
                probe.Done = true;
        }
    }

    // The impacts of the probes whose fluid has arrived by now
    private void ReportImpacts(Slot slot)
    {
        var probes = slot.Probes;

        for (var i = 0; i < slot.ProbeCount; i++)
        {
            ref var probe = ref probes[i];
            if (!probe.Pending || slot.Age < probe.DueAge)
                continue;

            probe.Pending = false;
            _impacts[_impactCount++] = new BloodImpact
            {
                Position = probe.HitPoint,
                Normal = probe.HitNormal,
                Velocity = probe.HitVelocity,
                Scale = slot.Scale,
                Burst = slot.Serial
            };
        }
    }

    // Has to match EmitFrame in BloodSim.compute
    private static void EmitFrame(Vector3 n, float seed, out Vector3 t, out Vector3 b)
    {
        var up = MathF.Abs(n.Y) < 0.95f ? Vector3.UnitY : Vector3.UnitX;
        t = Vector3.Normalize(Vector3.Cross(up, n));

        var angle = seed * MathF.PI * 2f;
        var sin = MathF.Sin(angle);
        var cos = MathF.Cos(angle);
        t = t * cos + Vector3.Cross(n, t) * sin + n * (Vector3.Dot(n, t) * (1f - cos));
        b = Vector3.Cross(n, t);
    }

    // Between two unit vectors, like the one of Unity's Vector3
    private static Vector3 Slerp(Vector3 from, Vector3 to, float t)
    {
        var dot = Vector3.Dot(from, to);

        if (dot > 0.9995f)
            return Vector3.Normalize(Vector3.Lerp(from, to, t));

        // Straight back: any way around will do
        var side = dot < -0.9995f
            ? Vector3.Cross(from, MathF.Abs(from.Y) < 0.95f ? Vector3.UnitY : Vector3.UnitX)
            : to - from * dot;

        var angle = MathF.Acos(Math.Clamp(dot, -1f, 1f)) * t;
        return from * MathF.Cos(angle) + Vector3.Normalize(side) * MathF.Sin(angle);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static UnityEngine.Vector3 ToUnity(Vector3 value)
    {
        UnityEngine.Vector3 result = default;
        result.x = value.X;
        result.y = value.Y;
        result.z = value.Z;
        return result;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Vector3 ToNumerics(UnityEngine.Vector3 value)
    {
        return new Vector3(value.x, value.y, value.z);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector4 Pack(Vector3 value)
    {
        return Pack(value.X, value.Y, value.Z, 0f);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector4 Pack(float x, float y, float z, float w)
    {
        Vector4 result = default;
        result.x = x;
        result.y = y;
        result.z = z;
        result.w = w;
        return result;
    }

    // Vertices carry (column, row, side or corner, type) and no position, see BloodSheet.shader
    private static Mesh BuildSheetMesh(int rows, int cols)
    {
        var cells = rows * cols;
        var uvs = new Vector4[cells * 8];

        for (var r = 0; r < rows; r++)
        {
            for (var c = 0; c < cols; c++)
            {
                var cell = r * cols + c;
                uvs[cell] = Pack(c, r, 1f, 0f);
                uvs[cells + cell] = Pack(c, r, -1f, 0f);
                uvs[cells * 2 + cell] = Pack(c, r, -1f, 1f);
                uvs[cells * 3 + cell] = Pack(c, r, 1f, 1f);

                for (var corner = 0; corner < 4; corner++)
                    uvs[cells * 4 + cell * 4 + corner] = Pack(c, r, corner, 2f);
            }
        }

        var membraneQuads = (rows - 1) * (cols - 1) * 2;
        var strandQuads = (rows - 1) * cols;
        var indices = new int[(membraneQuads + strandQuads + cells) * 6];
        var index = 0;

        // Membrane, two shells
        for (var shell = 0; shell < 2; shell++)
        {
            var offset = shell * cells;

            for (var r = 0; r < rows - 1; r++)
            {
                for (var c = 0; c < cols - 1; c++)
                {
                    var a = offset + r * cols + c;
                    index = AddQuad(indices, index, a, a + cols, a + 1, a + cols + 1);
                }
            }
        }

        // Strands, a strip along every column
        for (var r = 0; r < rows - 1; r++)
        {
            for (var c = 0; c < cols; c++)
            {
                var a = cells * 2 + r * cols + c;
                var b = cells * 3 + r * cols + c;
                index = AddQuad(indices, index, a, a + cols, b, b + cols);
            }
        }

        // The drop of each particle, corners (-1,-1) (1,-1) (-1,1) (1,1)
        for (var cell = 0; cell < cells; cell++)
        {
            var a = cells * 4 + cell * 4;
            index = AddQuad(indices, index, a, a + 2, a + 1, a + 3);
        }

        return CreateMesh("HFX Blood Sheet Grid", uvs, indices);
    }

    private static int AddQuad(int[] indices, int index, int a, int b, int c, int d)
    {
        indices[index++] = a;
        indices[index++] = b;
        indices[index++] = c;
        indices[index++] = c;
        indices[index++] = b;
        indices[index++] = d;
        return index;
    }

    private static Mesh CreateMesh(string name, Vector4[] uvs, int[] indices)
    {
        var mesh = new Mesh
        {
            name = name,
            hideFlags = HideFlags.HideAndDontSave,
            indexFormat = IndexFormat.UInt32
        };

        // All at zero, only their number matters
        mesh.vertices = new Il2CppStructArray<UnityEngine.Vector3>(uvs.Length);
        mesh.SetUVs(0, new Il2CppStructArray<Vector4>(uvs));
        mesh.SetIndices(new Il2CppStructArray<int>(indices), MeshTopology.Triangles, 0, false);

        // The shader places the vertices in world space, the mesh itself has no extent. The bounds go along with the object of the sheet,
        // which is at the wound.
        Bounds bounds = default;
        bounds.m_Extents = ToUnity(new Vector3(BoundsExtent));
        mesh.bounds = bounds;
        return mesh;
    }
}
