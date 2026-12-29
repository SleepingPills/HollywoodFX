using System.Reflection;
using HollywoodFX.Helpers;
using HollywoodFX.Patches;
using SPTushonka.Reflection.Patching;
using UnityEngine;

namespace HollywoodFX.Muzzle.Patches;

internal class MuzzleManagerShotPrefixPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return typeof(MuzzleManager).GetMethod(nameof(MuzzleManager.Shot));
    }

    [PatchPrefix]
    // ReSharper disable once InconsistentNaming
    private static bool Prefix(MuzzleManager __instance, bool isVisible, float sqrCameraDistance)
    {
        if (GameWorldAwakePrefixPatch.IsHideout)
            return true;

        var muzzleStatic = HfxSingleton<MuzzleStatic>.Instance;

        if (!muzzleStatic.TryGetMuzzleState(__instance, out var state))
            return true;

        var result = state.Player.IsYourPlayer
            ? HfxSingleton<LocalPlayerMuzzleEffects>.Instance.Emit(muzzleStatic.CurrentShot, state, isVisible, sqrCameraDistance)
            : HfxSingleton<MuzzleEffects>.Instance.Emit(muzzleStatic.CurrentShot, state, isVisible, sqrCameraDistance);

        state.Time = Time.unscaledTime;
        
        return result;
    }
}