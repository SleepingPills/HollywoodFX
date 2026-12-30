using System;
using System.Collections.Generic;
using EFT;
using EFT.AssetsManager;
using EFT.Ballistics;
using HollywoodFX.Helpers;
using UnityEngine;
using Object = UnityEngine.Object;
using Random = UnityEngine.Random;

namespace HollywoodFX.Shells;

/// <summary>
/// Simulates ejected shells with real rigidbodies. The bodies ("carriers") are created once per game world and reused in a ring, a
/// shell is parented to one while it is simulated. Shells are only retired when another one is ejected.
///
/// The game steps physics itself, and only while a body registered with it is active. Carriers are registered from launch until they come
/// to rest, so that lying shells don't keep the simulation running. The only per-frame work is SettleActive, which does nothing when no
/// body is registered.
///
/// Nothing may allocate once every pooled shell, weapon and surface has been seen. The interop caches its wrappers in a weak table, so
/// this class holds on to every wrapper it is going to need again.
/// </summary>
internal class ShellSimulation
{
    private struct Slot
    {
        public GameObject GameObject;
        public Transform Transform;
        public Rigidbody Body;
        public CapsuleCollider Collider;
        public float Scale;

        // Null when the slot is free
        public PooledShell Shell;
        public float EjectedAt;
        public int SoundsPlayed;
        public bool HasCollided;
        // Whether the game knows about the body and steps physics for it
        public bool IsRegistered;
    }

    // The simulation while it has a registered body, null otherwise
    private static ShellSimulation _active;

    // The world this simulation belongs to. The next world can be created before the previous one is disposed.
    private readonly IntPtr _world;

    private readonly Slot[] _slots;
    private int _oldest;
    private int _count;

    // While any slot is registered, _oldestRegistered is the registered one that was ejected first
    private int _oldestRegistered;
    private int _registeredCount;

    private readonly Dictionary<IntPtr, PooledShell> _shells;
    // By the address of the pool the objects come from
    private readonly Dictionary<IntPtr, ShellType> _shellTypes = new(32);
    // The interop makes a new wrapper for every array the engine returns, but not for a list that is reused
    private readonly Il2CppSystem.Collections.Generic.List<Collider> _colliderBuffer = new();
    private readonly Dictionary<ulong, BallisticCollider> _surfaces = new(256);
    // Only here to keep the wrappers alive, which makes reading Shell.CollisionListener free
    private readonly HashSet<object> _listeners = new(64, ReferenceEqualityComparer.Instance);

    private PhysicsMaterial _material;

    private readonly float _velocityRotation;
    // Whether the setting has to be put back
    private readonly bool _hasEnabledCollisionReuse;

    // The engine reuses this object for every callback. Only here to keep the wrapper alive, otherwise each callback would make a new one.
    private Collision _collision;

    private ShellSimulation(IntPtr world, int capacity)
    {
        _world = world;
        _slots = new Slot[capacity];
        // The game has more objects than fit in the ring: each type has its own, and retired ones take a frame to go back to their pool
        _shells = new Dictionary<IntPtr, PooledShell>(2 * capacity + 64);
        _velocityRotation = EFTHardSettings.Instance.Shells.velocityRotation;

        CreateCarriers();

        // Otherwise the engine makes a new Collision for every callback, and the interop a new wrapper for it. This is a global setting, the
        // game's own handlers only use the object during the call.
        if (!Physics.reuseCollisionCallbacks)
        {
            Physics.reuseCollisionCallbacks = true;
            _hasEnabledCollisionReuse = true;
        }
    }

    public static void Create(GameWorld world)
    {
        // Still there if the previous world wasn't disposed
        Release(HfxSingleton<ShellSimulation>.Instance);

        HfxSingleton<ShellSimulation>.Create(new ShellSimulation(world.Pointer, Plugin.MiscShellLimit.Value));
    }

    public static void Dispose(GameWorld world)
    {
        var simulation = HfxSingleton<ShellSimulation>.Instance;

        if (simulation != null && simulation._world == world.Pointer)
            Release(simulation);
    }

    private static void Release(ShellSimulation simulation)
    {
        if (simulation == null)
            return;

        HfxSingleton<ShellSimulation>.Release(simulation);

        // The carriers must not take any of the game's pooled objects with them
        for (var i = 0; i < simulation._slots.Length; i++)
        {
            simulation.Retire(i);
        }

        if (simulation._hasEnabledCollisionReuse)
            Physics.reuseCollisionCallbacks = false;

        simulation.DestroyCarriers();
    }

    /// <summary>
    /// Takes over an ejected shell. Returns false if the game has to simulate it.
    /// </summary>
    public bool TryEject(AmmoPoolObject pooled, Vector3 force, Vector3 torque, Vector3 parentForce, Vector3 weaponForward)
    {
        if (!_shells.TryGetValue(pooled.Pointer, out var shell))
        {
            shell = Inspect(pooled);
            _shells.Add(pooled.Pointer, shell);
        }

        if (!shell.Type.IsSupported)
            return false;

        // The game took the shell back without going through us
        if (shell.Slot >= 0)
            Retire(shell.Slot);

        var now = Time.time;

        RetireExpired(now);

        if (_count == _slots.Length)
            RetireOldest();

        var index = (_oldest + _count) % _slots.Length;
        ref var slot = ref _slots[index];

        shell.Transform.GetPositionAndRotation(out var position, out var rotation);

        // Same as the game's EnablePhysics and ActivatePhysics
        var velocity = rotation * force + parentForce;

        if (_velocityRotation > 0f)
            velocity = Quaternion.AngleAxis(_velocityRotation, weaponForward) * velocity;

        velocity *= Plugin.MiscShellVelocity.Value;

        // The game rotates the shell in local space by torque degrees per 1/100 s
        var spin = torque * (100f * Mathf.Deg2Rad);

        // At this point the shell's axes are the weapon's: x to the right, y up and z to the muzzle, where the mouth of the case points. The
        // extractor holds on to the rim on the side of the port, which swings the mouth out to that side.
        if (Mathf.Abs(force.x) >= ShellTuning.MinSpinForce)
            spin += Mathf.Sign(force.x) * GetEjectionSpin();

        var angularVelocity = rotation * spin;

        slot.Shell = shell;
        slot.EjectedAt = now;
        slot.SoundsPlayed = 0;
        slot.HasCollided = false;
        shell.Slot = index;
        _count++;

        shell.DisableColliders();
        SetCapsule(ref slot, shell.Type.Radius, shell.Type.Height, shell.Type.Axis, shell.Type.Center);

        Launch(ref slot, shell.Transform, position, rotation, velocity, angularVelocity);
        // The game drops inactive bodies right away, so this has to come after the launch
        RegisterBody(index);

        return true;
    }

    // In radians per second, around an axis that leans away from the shell's y axis in a random direction
    private static Vector3 GetEjectionSpin()
    {
        var randomness = Plugin.MiscShellSpinRandomness.Value;
        var rate = 2f * Mathf.PI * Plugin.MiscShellSpin.Value * (1f + Random.Range(-randomness, randomness));
        var tilt = Random.Range(0f, randomness * ShellTuning.MaxSpinTilt) * Mathf.Deg2Rad;
        var direction = Random.Range(0f, 2f * Mathf.PI);
        var lean = Mathf.Sin(tilt);

        return rate * new Vector3(lean * Mathf.Cos(direction), Mathf.Cos(tilt), lean * Mathf.Sin(direction));
    }

    /// <summary>
    /// Called every frame, in the menu as well, so it has to cost nothing when no body is registered.
    /// </summary>
    public static void SettleActive()
    {
        _active?.SettleShells();
    }

    // Only looks at the oldest registered shell: one that is still rolling holds up the ones behind it, but no longer than the time cap
    private void SettleShells()
    {
        var now = Time.time;

        for (var i = 0; i < ShellTuning.MaxSettledPerFrame && _registeredCount > 0; i++)
        {
            ref var slot = ref _slots[_oldestRegistered];

            if (!slot.Body.IsSleeping() && now - slot.EjectedAt <= ShellTuning.MaxSimulatedTime)
                break;

            UnregisterBody(_oldestRegistered);
        }
    }

    // The slot has to be the newest one in the ring
    private void RegisterBody(int index)
    {
        ref var slot = ref _slots[index];

        slot.IsRegistered = true;

        if (_registeredCount++ == 0)
        {
            _oldestRegistered = index;
            _active = this;
        }

        PhysicsExtensions.UpdateController.SupportRigidbody(slot.Body, 0f, null);
    }

    private void UnregisterBody(int index)
    {
        ref var slot = ref _slots[index];

        if (!slot.IsRegistered)
            return;

        slot.IsRegistered = false;
        _registeredCount--;

        if (_registeredCount == 0)
        {
            _active = null;
        }
        else
        {
            // Slots can be retired out of order, which leaves gaps
            while (!_slots[_oldestRegistered].IsRegistered)
            {
                _oldestRegistered = (_oldestRegistered + 1) % _slots.Length;
            }
        }

        PhysicsExtensions.UpdateController.UnsupportRigidbody(slot.Body);
    }

    /// <summary>
    /// Whether the shell is on one of our bodies right now.
    /// </summary>
    public bool IsSimulated(AmmoPoolObject pooled)
    {
        return _shells.TryGetValue(pooled.Pointer, out var shell) && shell.Slot >= 0;
    }

    public void OnCollision(int index, Collision collision)
    {
        _collision = collision;

        ref var slot = ref _slots[index];

        if (!slot.HasCollided)
        {
            slot.HasCollided = true;
            SetDamping(ref slot, ShellTuning.GroundLinearDamping, ShellTuning.GroundAngularDamping);
        }

        if (slot.SoundsPlayed < ShellTuning.MaxSoundsPerShell &&
            collision.relativeVelocity.sqrMagnitude >= ShellTuning.MinSoundSpeed * ShellTuning.MinSoundSpeed)
        {
            PlaySound(ref slot, collision);
        }
    }

    private void PlaySound(ref Slot slot, Collision collision)
    {
        // The interface is implemented by the game's Firearms and UnderbarrelContainer wrappers, so this returns the wrapper we hold
        var listener = slot.Shell.Shell.CollisionListener;

        // The game clears it when it takes a shell back without going through us
        if (listener == null)
            return;

        _listeners.Add(listener);

        // Collision.collider makes a new wrapper for every collider we don't hold, the id doesn't
        var pair = collision.m_Pair;
        var colliderId = (collision.m_Flipped ? pair.m_ColliderID : pair.m_OtherColliderID).m_rawData;

        if (!_surfaces.TryGetValue(colliderId, out var surface))
        {
            surface = collision.collider.GetComponent<BallisticCollider>();
            _surfaces.Add(colliderId, surface);
        }

        var position = slot.Transform.position;
        var surfaceSound = surface != null ? surface.GetSurfaceSound(position) : BaseBallistic.ESurfaceSound.Soil;

        slot.SoundsPlayed++;

        listener.InvokeShellCollision(position, surfaceSound, slot.Shell.Type.Caliber);
    }

    private PooledShell Inspect(AmmoPoolObject pooled)
    {
        var shell = pooled.Shell;
        var transform = pooled.transform;

        return new PooledShell(pooled, shell, transform, GetShellType(pooled, shell, transform), _colliderBuffer);
    }

    private ShellType GetShellType(AmmoPoolObject pooled, Shell shell, Transform transform)
    {
        var childCount = transform.childCount;
        var pool = pooled._assetsPoolParent;

        if (pool == null)
            return new ShellType(pooled, shell, transform, childCount, null);

        if (!_shellTypes.TryGetValue(pool.Pointer, out var type))
        {
            type = new ShellType(pooled, shell, transform, childCount, pool);
            _shellTypes.Add(pool.Pointer, type);
        }

        // An object that isn't like the others in its pool gets its own measurement
        return type.ChildCount == childCount ? type : new ShellType(pooled, shell, transform, childCount, null);
    }

    private void RetireExpired(float now)
    {
        var lifetime = Plugin.MiscShellLifetime.Value;

        for (var i = 0; i < ShellTuning.MaxExpiredPerEjection && _count > 0; i++)
        {
            ref var slot = ref _slots[_oldest];

            if (slot.Shell != null && now - slot.EjectedAt <= lifetime)
                return;

            RetireOldest();
        }
    }

    private void RetireOldest()
    {
        Retire(_oldest);

        _oldest = (_oldest + 1) % _slots.Length;
        _count--;
    }

    private void Retire(int index)
    {
        ref var slot = ref _slots[index];
        var shell = slot.Shell;

        // Free, or retired out of order before
        if (shell == null)
            return;

        slot.Shell = null;
        shell.Slot = -1;

        // While the carrier is still active. Otherwise a slot that is relaunched in the same frame would be in the game's list twice.
        UnregisterBody(index);

        // Otherwise the game has destroyed it or already taken it back. A flag set on a pooled shell would delete it on its next ejection.
        if (shell.Transform != null && shell.Transform.IsChildOf(slot.Transform))
        {
            // The game returns the shell to its pool on its next update, and resets the scale there. Until then it stays where it is.
            shell.Transform.SetParent(null, true);
            shell.Pooled.ShouldBeDestroyed = true;
        }

        shell.RestoreColliders();
        slot.GameObject.SetActive(false);
    }

    private static void SetCapsule(ref Slot slot, float radius, float height, int axis, Vector3 center)
    {
        slot.Collider.radius = radius;
        slot.Collider.height = height;
        slot.Collider.direction = axis;
        slot.Collider.center = center;
    }

    private static void SetDamping(ref Slot slot, float linear, float angular)
    {
        slot.Body.linearDamping = linear;
        slot.Body.angularDamping = angular;
    }

    private static void Launch(
        ref Slot slot, Transform shell, Vector3 position, Quaternion rotation, Vector3 velocity, Vector3 angularVelocity
    )
    {
        var scale = Mathf.Max(Plugin.MiscShellSize.Value, ShellTuning.MinScale);

        if (slot.Scale != scale)
        {
            slot.Scale = scale;
            slot.Transform.localScale = new Vector3(scale, scale, scale);
        }

        slot.Transform.SetPositionAndRotation(position, rotation);
        // Before the shell is attached, so that the shell itself is never switched off and on
        slot.GameObject.SetActive(true);

        // The shell keeps its own scale, the carrier's multiplies it
        shell.SetParent(slot.Transform, false);
        shell.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);

        // These belong to the engine's physics objects, which are rebuilt when the carrier is switched on. An inactive body has no velocity
        // either.
        slot.Collider.contactOffset = ShellTuning.ContactOffset;
        // Still has the ground values if the carrier was used before
        SetDamping(ref slot, ShellTuning.FlightLinearDamping, ShellTuning.FlightAngularDamping);
        slot.Body.maxAngularVelocity = ShellTuning.MaxAngularVelocity;
        slot.Body.maxDepenetrationVelocity = ShellTuning.MaxDepenetrationVelocity;
        slot.Body.linearVelocity = velocity;
        slot.Body.angularVelocity = angularVelocity;
    }

    private void CreateCarriers()
    {
        _material = new PhysicsMaterial
        {
            bounciness = ShellTuning.Bounciness,
            dynamicFriction = ShellTuning.DynamicFriction,
            staticFriction = ShellTuning.StaticFriction,
            bounceCombine = ShellTuning.BounceCombine,
            frictionCombine = ShellTuning.FrictionCombine
        };

        var layer = LayersMaskController.ShellsLayer;
        var excludedLayers = GetExcludedLayers();

        for (var i = 0; i < _slots.Length; i++)
        {
            ref var slot = ref _slots[i];

            slot.GameObject = new GameObject("HFX Shell Carrier");
            slot.GameObject.SetActive(false);
            slot.GameObject.layer = layer;
            // The world is created while scenes are still being loaded and unloaded. DestroyCarriers cleans up.
            Object.DontDestroyOnLoad(slot.GameObject);

            slot.Transform = slot.GameObject.transform;
            slot.Scale = 1f;

            slot.Collider = slot.GameObject.AddComponent<CapsuleCollider>();
            slot.Collider.sharedMaterial = _material;

            slot.Body = slot.GameObject.AddComponent<Rigidbody>();
            slot.Body.mass = ShellTuning.Mass;
            slot.Body.collisionDetectionMode = ShellTuning.DetectionMode;
            slot.Body.interpolation = ShellTuning.Interpolation;
            slot.Body.excludeLayers = excludedLayers;

            slot.GameObject.AddComponent<ShellCarrier>().Setup(this, i);
        }
    }

    private void DestroyCarriers()
    {
        for (var i = 0; i < _slots.Length; i++)
        {
            Object.Destroy(_slots[i].GameObject);
        }

        Object.Destroy(_material);

        // The carrier components keep this object alive until the game's garbage collector gets to them. It must not keep the game's objects
        // alive for that long.
        Array.Clear(_slots);
        _collision = null;
        _shells.Clear();
        _shellTypes.Clear();
        _surfaces.Clear();
        _listeners.Clear();
    }

    // The shell spawns right next to the shooter, so everything that belongs to a player is left out. Triggers because the game's own
    // shells ignore them.
    private static LayerMask GetExcludedLayers()
    {
        return (1 << LayersMaskController.ShellsLayer) |
               (1 << LayersMaskController.PlayerLayer) |
               (1 << LayersMaskController.HitColliderLayer) |
               (1 << LayersMaskController.PlayerCollisionTestLayer) |
               LayersMaskController.TriggersMask.value;
    }
}
