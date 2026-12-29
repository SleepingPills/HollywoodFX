using System.Reflection;
using EFT;
using EFT.Ballistics;
using HollywoodFX.Gore;
using HollywoodFX.Helpers;
using SPTushonka.Reflection.Patching;
using Il2CppSystems.Effects;
using UnityEngine;

namespace HollywoodFX.Patches;

public class ShotDelegateWrapperPatch : ModulePatch
{
    public static ShotDelegate OriginalShotDelegate;

    // SPT5: OnShot converted to the game's delegate type. Created once and kept referenced here, the game only holds the native side.
    private static ShotDelegate _hfxShotDelegate;

    protected override MethodBase GetTargetMethod()
    {
        return typeof(GameWorld).GetMethod(nameof(GameWorld.OnGameStarted));
    }

    [PatchPostfix]
    // ReSharper disable once InconsistentNaming
    public static void Postfix(GameWorld __instance)
    {
        if (GameWorldAwakePrefixPatch.IsHideout)
            return;

        var ballistics = __instance.gameObject.GetComponent<BallisticsCalculator>();
        
        Plugin.LogDebug("Getting the shot delegate field from BallisticsCalculator");
        OriginalShotDelegate = ballistics._shotDelegate;
        Plugin.LogDebug($"Original shot delegate retrieved: {OriginalShotDelegate != null}");
        _hfxShotDelegate ??= new System.Action<Shot>(OnShot);
        ballistics._shotDelegate = _hfxShotDelegate;
        Plugin.LogDebug("Replaced the shot delegate with internal HFX override");
    }
    
    /*
     * This has to be handled here because we must stash player hits before the player gets killed in the ClientGameWorld.ShotDelegate
     * Furthermore, Fika now overrides the ShotDelegate method and doesn't call the base class, which means we have to hook in before ShotDelegate
     * is called at all.
     */
    private static void OnShot(Shot shotResult)
    {
        var bullet = ImpactStatic.Kinetics.Bullet;

        bullet.Update(shotResult);
        
        var hitCollider = bullet.Info.HitCollider;

        if (hitCollider != null && bullet.HitColliderRoot.gameObject.layer == LayersMaskController.PlayerLayer)
        {
            HfxSingleton<PlayerDamageRegistry>.Instance.RegisterDamage(ImpactStatic.Kinetics.Bullet, hitCollider, bullet.HitColliderRoot);            
        }
        
        OriginalShotDelegate.Invoke(shotResult);
    }
}

public class EffectsEmitPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        // Need to disambiguate the correct emit method
        // SPT5: SPT0002 is expected here, the inlined copies are in PlayKnifeHitEffect and this patch ignores knife hits anyway
        return typeof(Effects).GetMethod(nameof(Effects.Emit),
        [
            typeof(MaterialType), typeof(BallisticCollider), typeof(Vector3), typeof(Vector3), typeof(Vector3), typeof(float),
            typeof(bool), typeof(bool), typeof(EPointOfView)
        ]);
    }

    [PatchPrefix]
    // ReSharper disable once InconsistentNaming
    public static void Prefix(Effects __instance, MaterialType material, BallisticCollider hitCollider,
        Vector3 position, Vector3 normal, Vector3 hitDirection, float volume, bool isKnife, bool isHitPointVisible, EPointOfView pov)
    {
        if (GameWorldAwakePrefixPatch.IsHideout || isKnife)
            return;

        ImpactStatic.Kinetics.Update(material, position, normal, isHitPointVisible);
        HfxSingleton<ImpactController>.Instance.Emit(ImpactStatic.Kinetics);
    }
}