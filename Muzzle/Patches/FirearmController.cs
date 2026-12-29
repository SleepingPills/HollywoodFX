using System.Reflection;
using EFT;
using EFT.InventoryLogic;
using HollywoodFX.Helpers;
using HollywoodFX.Patches;
using SPTushonka.Reflection.Patching;

namespace HollywoodFX.Muzzle.Patches;

public class FirearmControllerInitiateShotPrefixPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return typeof(Player.FirearmController).GetMethod(nameof(Player.FirearmController.InitiateShot));
    }

    [PatchPrefix]
    // ReSharper disable InconsistentNaming
    public static void Prefix(Player.FirearmController __instance, Ammo ammo)
    {
        if (GameWorldAwakePrefixPatch.IsHideout)
            return;
        
        HfxSingleton<MuzzleStatic>.Instance.UpdateCurrentShot(ammo, __instance.IsSilenced);
    }
}