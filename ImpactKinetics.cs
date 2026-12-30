using System.Diagnostics.CodeAnalysis;
using EFT.Ballistics;
using UnityEngine;
using Random = UnityEngine.Random;

namespace HollywoodFX;

public class BulletKinetics
{
    private const float SizeNormFactor = 2000f;
    
    public float Impulse = 3.6f;
    public float Energy = 1620f;
    public float SizeScale = 1f;
    public float ChanceScale = 1f;
    // Only valid for hits on players and rigidbodies
    public bool Penetrated;
    public bool IsPlayerHit;
    public bool IsLocalPlayerShot;
    public Shot Info;
    public Transform HitColliderRoot;
    
    public void Update(Shot bulletInfo)
    {
        Impulse = 3.6f;
        Energy = 1620f;
        Penetrated = false;
        IsPlayerHit = false;
        IsLocalPlayerShot = false;
        HitColliderRoot = null;

        if (bulletInfo == null) return;
        
        Info = bulletInfo;

        // KE = 1/2 * m * v^2, but EFT bullet weight is in g instead of kg so we need to divide by 1000 as well
        // NB: We floor the bullet weight for KE calculations as BSG specified that buckshot pellets weigh 0.1g for example. IRL it's 3.5g
        var mass = Mathf.Max(bulletInfo.BulletMassGram, 3.5f) / 1000;
        var speed = bulletInfo.VelocityMagnitude;

        // Only apply this to the local player
        IsLocalPlayerShot = bulletInfo.Player is { iPlayer.IsYourPlayer: true };
        if (IsLocalPlayerShot)
            speed *= Plugin.KineticsScaling.Value;
        
        Impulse = mass * speed;
        Energy = Impulse * speed / 2;
        
        SizeScale = Mathf.Clamp(Mathf.Sqrt(Energy / SizeNormFactor), 0.75f, 1.25f);
        
        // Chance scaling has linear scaling below 1, quadratic above. This ensures visible difference for large calibers without suppressing
        // things too much for smaller ones.
        ChanceScale = SizeScale < 1f ? SizeScale : Mathf.Pow(SizeScale, 2f);

        var hitCollider = bulletInfo.HitCollider;

        if (hitCollider == null) return;
        
        HitColliderRoot = hitCollider.transform.root;
        IsPlayerHit = HitColliderRoot.gameObject.layer == LayersMaskController.PlayerLayer;

        // Reading the nullables allocates, so skip it for hits on the environment. The layer has to be checked as well because a living player's
        // colliders may only get their rigidbodies when this very shot kills them.
        if (IsPlayerHit || hitCollider.attachedRigidbody != null)
        {
            // Taken from DamageInfoStruct.Penetrated but use `and` instead of `or`
            Penetrated = !bulletInfo.BlockedBy.HasValue && !bulletInfo.DeflectedBy.HasValue;
        }
    }
}

[SuppressMessage("ReSharper", "MemberCanBePrivate.Global")]
public class ImpactKinetics
{
    public MaterialType Material;
    public Vector3 Position;
    public Vector3 Normal;
    public bool IsHitPointVisible;

    public float DistanceToImpact;

    public float CamAngle;
    public CamDir CamDir;
    public WorldDir WorldDir;
    
    public Vector3 RandNormal;
    public Vector3 RandNormalOffset;

    public readonly BulletKinetics Bullet = new();

    /// <summary>
    /// Returns false if the impact is neither visible nor close enough for the ambience. Nothing should be emitted in that case, the
    /// orientation is left out of date.
    /// </summary>
    public bool Update(MaterialType material,
        Vector3 position,
        Vector3 normal,
        bool isHitPointVisible,
        Transform cameraTransform)
    {
        Material = material;
        Position = position;
        Normal = normal;
        IsHitPointVisible = isHitPointVisible;
    
        DistanceToImpact = Vector3.Distance(cameraTransform.position, Position);

        // Render things closer than 3 meters, so that impacts near the player add to the ambience
        if (DistanceToImpact <= 3f)
        {
            IsHitPointVisible = true;
        }

        if (!IsHitPointVisible && !(DistanceToImpact < Plugin.AmbientSimulationRange.Value))
            return false;

        var cameraForward = cameraTransform.forward;
        
        // Add a small amount of randomization to simulate hitting rough surfaces and reduce the jarring uniformity
        RandNormal = (0.85f * Normal + 0.15f * Random.onUnitSphere).normalized;

        (CamDir, CamAngle) = Orientation.GetCamDir(RandNormal, cameraForward);
        WorldDir = Orientation.GetWorldDir(RandNormal);
        
        RandNormalOffset = Orientation.GetNormOffset(RandNormal, CamDir, CamAngle, cameraForward);

        return true;
    }
}