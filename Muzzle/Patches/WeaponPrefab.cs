using System.Collections.Generic;
using System.Reflection;
using EFT;
using EFT.InventoryLogic;
using HollywoodFX.Helpers;
using HollywoodFX.Patches;
using SPTushonka.Reflection.Patching;

namespace HollywoodFX.Muzzle.Patches;


// SPT5: keyed by the raw 64 bit entity id. In Unity 6 GetInstanceID() only returns its lower half.
internal class FirearmsEffectsCache : Dictionary<ulong, MuzzleManager>;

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
        
        var cache = HfxSingleton<FirearmsEffectsCache>.Instance;
        
        if (cache is null || HfxSingleton<MuzzleStatic>.Instance is null || HfxSingleton<LocalPlayerMuzzleEffects>.Instance is null)
            return;
        
        if (__instance.ObjectInHands is not Firearms weaponManagerClass)
            return;
        
        var player = __instance._player;

        if (player == null)
            return;

        var firearmsEffects = weaponManagerClass.FirearmsEffects;
        var firearmsEffectsId = firearmsEffects.GetEntityId().m_rawData;

        if (!cache.TryGetValue(firearmsEffectsId, out var muzzleManager))
        {
            muzzleManager = firearmsEffects._muzzleManager;
            
            if (muzzleManager is null)
                return;
            
            cache[firearmsEffectsId] = muzzleManager;
        }
        
        var muzzleState = HfxSingleton<MuzzleStatic>.Instance.UpdateMuzzleState(muzzleManager, weapon, player);

        if (!player.IsYourPlayer || muzzleState == null) return;
        
        HfxSingleton<LocalPlayerMuzzleEffects>.Instance.UpdateParents(muzzleState);
    }
}