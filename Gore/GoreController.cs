using System.Collections.Generic;
using Comfort.Common;
using EFT;
using EFT.Ballistics;
using EFT.Interactive;
using HollywoodFX.Helpers;
using HollywoodFX.Particles;
using Il2CppSystems.Effects;
using SPTushonka.Reflection.Il2Cpp;
using UnityEngine;

namespace HollywoodFX.Gore;

public class GoreController
{
    // Null if gore was disabled when the raid was loaded
    private readonly BodyImpactEffects _bodyImpactEffects;

    public GoreController(Effects eftEffects, Dictionary<string, EffectBundle> impactEffects)
    {
        if (!Plugin.GoreEnabled.Value)
            return;

        var prefabMain = AssetRegistry.AssetBundle.LoadAsset<GameObject>("Assets/HollywoodFX/Particles/Prefabs/HFX Blood Main.prefab");
        var prefabSquirts = AssetRegistry.AssetBundle.LoadAsset<GameObject>("Assets/HollywoodFX/Particles/Prefabs/HFX Blood Squirts.prefab");
        var prefabBleedouts = AssetRegistry.AssetBundle.LoadAsset<GameObject>("Assets/HollywoodFX/Particles/Prefabs/HFX Blood Bleedout.prefab");
        var prefabFinishers = AssetRegistry.AssetBundle.LoadAsset<GameObject>("Assets/HollywoodFX/Particles/Prefabs/HFX Blood Finishers.prefab");

        HfxSingleton<BodyImpactEffects>.Create(_bodyImpactEffects = new BodyImpactEffects(
            eftEffects, impactEffects, prefabMain, prefabSquirts, prefabBleedouts, prefabFinishers
        ));
    }

    public void Apply(ImpactKinetics kinetics)
    {
        var bullet = kinetics.Bullet;
        var bulletInfo = bullet.Info;

        if (bulletInfo == null)
            return;

        if (bulletInfo.HitCollider == null)
            return;

        var hitColliderRoot = bullet.HitColliderRoot;

        var rigidbody = bulletInfo.HitCollider.attachedRigidbody;

        if (rigidbody == null)
            return;

        if (rigidbody.gameObject.layer == LayersMaskController.DeadbodyLayer)
        {
            Player player = null;

            if (Plugin.RagdollEnabled.Value)
            {
                var applyUpthrust = true;
                
                // Reactivate static (kinematic) ragdolls
                if (rigidbody.isKinematic)
                {
                    if (hitColliderRoot.TryGetComponent(out player))
                    {
                        // SPT5: network driven corpses (Fika clients) are posed by the game every frame until they're done, a restarted
                        // ragdoll would fight that
                        if (!player.IsYourPlayer && player.TryGetComponent(out Corpse corpse)
                                                 && corpse is not ObservedCorpse { _networkAuthority: true, _isDone: false })
                        {
                            corpse.Ragdoll.Start();
                            applyUpthrust = false;
                        }
                    }
                }

                // Apply the impulse to dead bodies
                ApplyRagdollImpulse(kinetics, bulletInfo, hitColliderRoot, rigidbody, applyUpthrust);
            }

            if (Plugin.WoundDecalsEnabled.Value)
            {
                // Hackery for adding decals to dead bodies 
                if (player != null || hitColliderRoot.TryGetComponent(out player))
                {
                    var preAllocatedRenderersList = player._preAllocatedRenderersList;

                    preAllocatedRenderersList.Clear();
                    player._playerBody.GetBodyRenderersNonAlloc(preAllocatedRenderersList);
                    Singleton<Effects>.Instance.EffectsCommutator.PlayerMeshesHit(preAllocatedRenderersList, kinetics.Position, -kinetics.Normal);
                }
            }
        }

        if (_bodyImpactEffects != null && Plugin.GoreEnabled.Value)
        {
            _bodyImpactEffects.Emit(kinetics, rigidbody);
        }
    }

    public static float CalculateImpactImpulse(float impulse, float penetration)
    {
        var penetrationFactor = 0.7f + 0.3f * Mathf.InverseLerp(50f, 20f, penetration);
        return 5f * impulse * penetrationFactor * Plugin.RagdollForceMultiplier.Value;
    }

    private static void ApplyRagdollImpulse(ImpactKinetics kinetics, Shot bulletInfo, Transform root, Rigidbody rigidbody, bool applyUpthrust=true)
    {
        var impactImpulse = CalculateImpactImpulse(kinetics.Bullet.Impulse, kinetics.Bullet.Info.PenetrationPower);
        impactImpulse = Mathf.Clamp(impactImpulse, 25f, 75f);

        var direction = bulletInfo.Direction;
        
        if (applyUpthrust)
        {
            // Generate an upwards force depending on how far up the hit point is compared to the base of the ragdoll.
            // Head is ~1.6, we scale progressively from 0.8 upwards and achieve maximum upthrust at 1.2.
            var upThrust = bulletInfo.HitPoint - root.position;
            upThrust.y = Mathf.InverseLerp(1.2f, 1.6f, upThrust.y);
            direction += upThrust;
        }

        direction.Normalize();
        rigidbody.AddForceAtPosition(direction * impactImpulse, bulletInfo.HitPoint, ForceMode.Impulse);
    }
}