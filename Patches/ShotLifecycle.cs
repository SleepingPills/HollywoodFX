using System.Reflection;
using EFT;
using EFT.Ballistics;
using EFT.CameraControl;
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

/*
 * SPT5: Effects.Emit is inlined into the knife hit methods, so we hook its only other caller instead. PlayHitEffect works out the material,
 * position and visibility itself before it calls Emit, the prefix has to derive them in the same way.
 */
public class EffectsCommutatorPlayHitEffectPrefixPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return typeof(EffectsCommutator).GetMethod(nameof(EffectsCommutator.PlayHitEffect));
    }

    [PatchPrefix]
    // ReSharper disable once InconsistentNaming
    public static void Prefix(EffectsCommutator __instance, Shot info, PlayerHitInfo playerHitInfo)
    {
        if (GameWorldAwakePrefixPatch.IsHideout)
            return;

        var hitPoint = info.HitPoint;

        // The game skips these hits as well. It only adds the hit point to the processed list after this prefix.
        if (__instance.IsHitPointAlreadyProcessed(hitPoint))
            return;

        var hitCollider = info.HittedBallisticCollider;

        if (hitCollider == null)
            return;

        // ShotDelegateWrapperPatch.OnShot already updated the bullet for this shot, the game calls PlayHitEffect from within the shot delegate.
        // Don't update it again: it's wasteful, and Penetrated has to be the value from before the damage was applied.
        var kinetics = ImpactStatic.Kinetics;

        var material = playerHitInfo != null ? playerHitInfo.Material : hitCollider.TypeOfMaterial;
        var normal = info.HitNormal;
        var position = hitPoint + normal * ImpactStatic.DecalShift;
        var isHitPointVisible = (kinetics.Bullet.IsLocalPlayerShot && info.FragmentIndex == 0) || IsInViewport(hitPoint);

        kinetics.Update(material, position, normal, isHitPointVisible);
        HfxSingleton<ImpactController>.Instance.Emit(kinetics);
    }

    // Same margins as the game
    private static bool IsInViewport(Vector3 point)
    {
        var viewportPoint = CameraManager.Instance.Camera.WorldToViewportPoint(point);

        return viewportPoint.z > 0f && viewportPoint.x > -0.01f && viewportPoint.x < 1.01f && viewportPoint.y > -0.01f && viewportPoint.y < 1.01f;
    }
}