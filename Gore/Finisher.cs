using System.Collections.Generic;
using UnityEngine;

namespace HollywoodFX.Gore;

public struct PlayerDamage(BulletKinetics bullet, float frameTime, Collider hitCollider)
{
    public readonly float Impulse = bullet.Impulse;
    public readonly float PenetrationPower = bullet.Info.PenetrationPower;
    public readonly float SizeScale = bullet.SizeScale;
    public readonly float FrameTime = frameTime;
    
    public Vector3 Direction = bullet.Info.Direction;
    public Vector3 HitPoint = bullet.Info.HitPoint;
    public Vector3 HitNormal = bullet.Info.HitNormal;

    public readonly bool Penetrated = bullet.Penetrated;
    
    public readonly Collider HitCollider = hitCollider;
    
}

// SPT5: keyed by the raw 64 bit entity id. In Unity 6 GetInstanceID() only returns its lower half.
public class PlayerDamageRegistry : Dictionary<ulong, PlayerDamage>
{
    public static ulong GetId(Transform root)
    {
        return root.GetEntityId().m_rawData;
    }

    public void RegisterDamage(BulletKinetics bullet, Collider collider, Transform root)
    {
        this[GetId(root)] = new PlayerDamage(bullet, Time.fixedTime, collider);
    }
}