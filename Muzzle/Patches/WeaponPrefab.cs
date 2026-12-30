using System.Reflection;
using EFT;
using EFT.InventoryLogic;
using HollywoodFX.Helpers;
using HollywoodFX.Patches;
using SPTushonka.Reflection.Patching;

namespace HollywoodFX.Muzzle.Patches;

internal class WeaponPrefabInitHotObjectsPostfixPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return typeof(WeaponPrefab).GetMethod(nameof(WeaponPrefab.InitHotObjects));
    }

    [PatchPostfix]
    // ReSharper disable once InconsistentNaming
    private static void Postfix(WeaponPrefab __instance, Weapon weapon)
    {
        if (GameWorldAwakePrefixPatch.IsHideout)
            return;
        
        if (HfxSingleton<MuzzleStatic>.Instance is null || HfxSingleton<LocalPlayerMuzzleEffects>.Instance is null)
            return;
        
        if (__instance.ObjectInHands is not Firearms weaponManagerClass)
            return;
        
        var player = __instance._player;

        if (player == null)
            return;

        var muzzleManager = weaponManagerClass.FirearmsEffects._muzzleManager;

        if (muzzleManager is null)
            return;

        var isLocalPlayer = player.IsYourPlayer;
        var muzzleState = HfxSingleton<MuzzleStatic>.Instance.UpdateMuzzleState(muzzleManager, weapon, isLocalPlayer);

        if (!isLocalPlayer || muzzleState == null) return;
        
        HfxSingleton<LocalPlayerMuzzleEffects>.Instance.UpdateParents(muzzleState);
    }
}