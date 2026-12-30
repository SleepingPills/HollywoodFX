using UnityEngine;

namespace HollywoodFX.Shells;

/// <summary>
/// All the numbers that decide how simulated shells feel. Lengths are in meters and apply to a shell of size 1, the carrier's scale
/// (Spent Shells Size) multiplies them.
/// </summary>
internal static class ShellTuning
{
    // Body
    public const float Mass = 0.01f;
    // Two sets of damping: what stops a casing from rolling on and on would visibly brake it in the air. The switch happens on the first
    // collision.
    public const float FlightLinearDamping = 0f;
    public const float FlightAngularDamping = 1.5f;
    public const float GroundLinearDamping = 1f;
    public const float GroundAngularDamping = 6f;
    // Unity's default of 7 rad/s would clamp a tumbling casing. Leaves room for the highest spin settings plus the game's own rotation.
    public const float MaxAngularVelocity = 300f;
    // Keeps a shell that spawns inside geometry from being shot out of it
    public const float MaxDepenetrationVelocity = 1f;
    public const CollisionDetectionMode DetectionMode = CollisionDetectionMode.ContinuousSpeculative;
    // The game steps physics itself, once per rendered frame, so there is nothing to interpolate
    public const RigidbodyInterpolation Interpolation = RigidbodyInterpolation.None;

    // Ejection. Shells that aren't thrown out sideways, like the ones dropped from a revolver or a launcher, don't get the extra spin.
    public const float MinSpinForce = 0.1f;
    // How far the axis of the extra spin can lean from the weapon's up direction, in degrees at a spin randomness of 1
    public const float MaxSpinTilt = 40f;

    // Collider
    public const float ContactOffset = 0.002f;
    public const float MinRadius = 0.002f;
    public const float MaxRadius = 0.03f;
    public const float MinHeight = 0.005f;
    public const float MaxHeight = 0.15f;
    public const float DefaultRadius = 0.005f;
    public const float DefaultHeight = 0.04f;

    // Surface. Environment colliders mostly have no bounce of their own, so the shell's value wins.
    public const float Bounciness = 0.35f;
    public const float DynamicFriction = 0.4f;
    public const float StaticFriction = 0.45f;
    public const PhysicsMaterialCombine BounceCombine = PhysicsMaterialCombine.Maximum;
    public const PhysicsMaterialCombine FrictionCombine = PhysicsMaterialCombine.Average;

    // The size setting goes down to 0, which isn't a valid collider scale
    public const float MinScale = 0.01f;

    // Sound
    public const float MinSoundSpeed = 1f;
    public const int MaxSoundsPerShell = 2;

    // Spreads out the cleanup when the first shot after a long pause finds a ring full of expired shells
    public const int MaxExpiredPerEjection = 4;

    // Seconds until a shell that doesn't come to rest stops asking the game to step physics
    public const float MaxSimulatedTime = 6f;

    // The game walks its whole list of bodies whenever one is removed. This spreads out a long burst that settles all at once.
    public const int MaxSettledPerFrame = 8;
}
