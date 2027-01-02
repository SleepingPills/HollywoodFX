using System;
using System.Text.Json;
using Il2CppSystems.Effects;
using SPTushonka.Reflection.Il2Cpp;
using UnityEngine;
using Vector3 = System.Numerics.Vector3;

namespace HollywoodFX.Gore.Blood;

/// <summary>
/// Blood bursts on bodies. Keeps each burst at the wound it comes from for as long as it is emitted, and leaves the game's blood decals
/// where the blood lands. Nothing is put on the body itself, so it can be destroyed at any time.
///
/// Everything is allocated up front. If the assets are missing or can't be used, there is one error in the log and every call does nothing.
/// </summary>
public sealed class BloodEffects : IDisposable
{
    private const string AssetFolder = "Assets/HollywoodFX/Blood/";

    private const int MaxSheets = 24;

    // What stops the blood: Default (0), DoorLowPolyCollider (9), Terrain (11), HighPolyCollider (12), LowPolyCollider (18), Interactive (22).
    // No layer of a body may be in here (Player, HitCollider, Deadbody): blood that hits its own victim would stop in mid-air at a
    // plane that stays where the body was.
    private const int CollisionMask = 4463105;

    private static readonly JsonSerializerOptions JsonOptions = new() { IncludeFields = true };

    private struct Attachment
    {
        public int Burst;

        // The wound, relative to the body it is on
        public Transform Body;
        public UnityEngine.Vector3 LocalPosition;
        public UnityEngine.Vector3 LocalAxis;

        public Vector3 LastPosition;
    }

    /// <summary>A hit on someone who is still alive.</summary>
    public BloodBurstSettings BulletWound { get; }

    /// <summary>The shot that killed.</summary>
    public BloodBurstSettings Finisher { get; }

    /// <summary>A fresh body bleeding out, in pulses.</summary>
    public BloodBurstSettings Bleed { get; }

    private readonly Effects _eftEffects;

    // Null if the effects are off
    private BloodBurstSystem _system;

    // In the order they were emitted. An emitting burst has a sheet in the air or a pulse to come, and there are as many of one as of
    // the other, so this can only fill up with bursts that are finished but not yet removed.
    private readonly Attachment[] _attachments = new Attachment[MaxSheets * 2];
    private int _attachmentCount;

    public BloodEffects(Effects eftEffects)
    {
        _eftEffects = eftEffects;

        // Gore was off when the game was started and got enabled since. Without the tick the blood would hang in the air forever.
        if (!Plugin.FrameTickEnabled)
        {
            Plugin.LogSource.LogWarning("Blood squirts, finishers and bleeds need a restart of the game after enabling the gore effects");
            return;
        }

        try
        {
            BulletWound = LoadTemplate("Bullet Wound");
            Finisher = LoadTemplate("Finisher");
            Bleed = LoadTemplate("Bleed");

            // Nothing in the scene references the compute shader
            var compute = LoadAsset<ComputeShader>("BloodSim.compute").KeepLoaded();
            var sheetShader = LoadAsset<Shader>("BloodSheet.shader");

            var config = new BloodSystemConfig
            {
                maxSheets = MaxSheets,
                collisionMask = CollisionMask,
                castShadows = Plugin.BloodShadowsEnabled.Value
            };
            config.SetQuality(Plugin.BloodQuality.Value);

            _system = new BloodBurstSystem(compute, sheetShader, config);
        }
        catch (Exception e)
        {
            Plugin.LogSource.LogError(
                "Blood squirts, finishers and bleeds are off, their assets can't be used. Is the 'hollywoodfx' asset bundle next to the dll " +
                $"from the same version of the mod? {e}"
            );
        }
    }

    /// <summary>False when no blood is in the air and none is to come. There is no need to call <see cref="Tick"/> then.</summary>
    public bool IsActive => _attachmentCount > 0 || _system is { IsActive: true };

    /// <summary>Starts a burst at a wound and keeps it there while the body moves.</summary>
    /// <param name="template">One of the templates of this instance.</param>
    /// <param name="rigidbody">The part of the body the wound is on.</param>
    /// <param name="position">Of the wound, in the world.</param>
    /// <param name="normal">The direction the blood leaves it in.</param>
    /// <param name="scale">Size of the burst. At 0 there is none.</param>
    public void Emit(BloodBurstSettings template, Rigidbody rigidbody, UnityEngine.Vector3 position, UnityEngine.Vector3 normal, float scale)
    {
        if (_system == null || scale <= 0f)
            return;

        var body = rigidbody.transform;
        var wound = BloodBurstSystem.ToNumerics(position);

        // How fast the wound moves is known from the next frame on
        var burst = _system.Emit(template, wound, Vector3.Zero, BloodBurstSystem.ToNumerics(normal), scale);

        if (_attachmentCount == _attachments.Length)
            RemoveOldest();

        _attachments[_attachmentCount++] = new Attachment
        {
            Burst = burst,
            Body = body,
            LocalPosition = body.InverseTransformPoint(position),
            LocalAxis = body.InverseTransformDirection(normal),
            LastPosition = wound
        };
    }

    /// <summary>Called once per frame while <see cref="IsActive"/>.</summary>
    public void Tick(float deltaTime)
    {
        if (_system == null)
            return;

        UpdateAttachments(deltaTime);

        _system.Simulate(deltaTime);

        // The effects are gone first when the scene is being unloaded
        if (_system.ImpactCount == 0 || _eftEffects == null)
            return;

        for (var i = 0; i < _system.ImpactCount; i++)
        {
            ref readonly var impact = ref _system.GetImpact(i);
            _eftEffects.EmitBleeding(BloodBurstSystem.ToUnity(impact.Position), BloodBurstSystem.ToUnity(impact.Normal));
        }
    }

    /// <summary>The setting for the shadows has changed.</summary>
    public void ApplyConfig()
    {
        if (_system == null)
            return;

        _system.Config.castShadows = Plugin.BloodShadowsEnabled.Value;
        _system.ApplyConfig();
    }

    public void Dispose()
    {
        Array.Clear(_attachments);
        _attachmentCount = 0;

        _system?.Dispose();
        _system = null;
    }

    // Tells the system where the wounds are now, and closes the gaps left by those that are done
    private void UpdateAttachments(float deltaTime)
    {
        var count = 0;

        for (var i = 0; i < _attachmentCount; i++)
        {
            ref var attachment = ref _attachments[i];

            if (!_system.IsEmitting(attachment.Burst))
                continue;

            // The body is gone, and the wound with it
            if (attachment.Body == null)
            {
                _system.Stop(attachment.Burst);
                continue;
            }

            var position = BloodBurstSystem.ToNumerics(attachment.Body.TransformPoint(attachment.LocalPosition));
            var axis = BloodBurstSystem.ToNumerics(attachment.Body.TransformDirection(attachment.LocalAxis));
            var velocity = deltaTime < 1e-5f ? Vector3.Zero : (position - attachment.LastPosition) / deltaTime;

            attachment.LastPosition = position;
            _system.SetEmitter(attachment.Burst, position, velocity, axis);

            if (count != i)
                _attachments[count] = attachment;

            count++;
        }

        // Let go of the bodies
        Array.Clear(_attachments, count, _attachmentCount - count);
        _attachmentCount = count;
    }

    private void RemoveOldest()
    {
        _system.Stop(_attachments[0].Burst);
        _attachmentCount--;
        Array.Copy(_attachments, 1, _attachments, 0, _attachmentCount);
    }

    private static BloodBurstSettings LoadTemplate(string name)
    {
        var template = JsonSerializer.Deserialize<BloodBurstSettings>(LoadAsset<TextAsset>($"Templates/{name}.json").text, JsonOptions);

        if (template?.sheets == null)
            throw new InvalidOperationException($"The blood template '{name}' has no sheets");

        return template;
    }

    private static T LoadAsset<T>(string path) where T : UnityEngine.Object
    {
        var asset = AssetRegistry.AssetBundle.LoadAsset<T>(AssetFolder + path);

        if (asset == null)
            throw new InvalidOperationException($"{AssetFolder}{path} is missing from the asset bundle");

        return asset;
    }
}
