using System;
using System.Reflection;
using HollywoodFX.Decal;
using HollywoodFX.Helpers;
using HollywoodFX.Muzzle;
using HollywoodFX.Muzzle.Patches;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using SPTushonka.Reflection.Il2Cpp;
using SPTushonka.Reflection.Patching;
using Il2CppSystems.Effects;
using UnityEngine;
using Object = UnityEngine.Object;

namespace HollywoodFX.Patches;

public class EffectsAwakePrefixPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return typeof(Effects).GetMethod(nameof(Effects.Awake));
    }

    [PatchPrefix]
    // ReSharper disable once InconsistentNaming
    public static void Prefix(Effects __instance)
    {
        if (__instance.name.Contains("HFX"))
        {
            Plugin.LogDebug($"Skipping EffectsAwakePrefixPatch Reentrancy for HFX effects {__instance.name}");
            return;
        }

        if (GameWorldAwakePrefixPatch.IsHideout)
        {
            Plugin.LogDebug("Skipping EffectsAwakePrefixPatch for the Hideout");
            return;
        }

        try
        {
            SetDecalLimits(__instance);
            SetDecalsProps(__instance);
            WipeDefaultParticles(__instance);
        }
        catch (Exception e)
        {
            Plugin.LogSource.LogError($"EffectsAwakePrefixPatch Exception: {e}");
            throw;
        }
    }

    private static void SetDecalsProps(Effects eftEffects)
    {
        var decalsHfxPrefab = AssetRegistry.AssetBundle.LoadAsset<GameObject>("Assets/HollywoodFX/Particles/Prefabs/HFX Decals.prefab");
        Plugin.LogDebug("Instantiating Decal Effects Prefab");
        var decalsHfxInstance = Object.Instantiate(decalsHfxPrefab);
        Plugin.LogDebug("Getting Effects Component");
        var decalsHfxEffects = decalsHfxInstance.GetComponent<Effects>();

        if (Plugin.WoundDecalsEnabled.Value)
        {
            Plugin.LogDebug("Overriding blood decal textures");
            eftEffects.TexDecals._renderTexDimension = PowOfTwoDimensions._1024;
            eftEffects.TexDecals._bloodDecalTexture = decalsHfxEffects.TexDecals._bloodDecalTexture;
            eftEffects.TexDecals._vestDecalTexture = decalsHfxEffects.TexDecals._vestDecalTexture;
            eftEffects.TexDecals._backDecalTexture = decalsHfxEffects.TexDecals._backDecalTexture;
            eftEffects.TexDecals._decalSize = new Vector2(0.1f, 0.115f) * Plugin.WoundDecalsSize.Value;
        }

        if (Plugin.BloodSplatterDecalsEnabled.Value)
        {
            var decalRenderer = eftEffects.DeferredDecals;

            if (decalRenderer == null) return;

            var bleedingDecalOrig = decalRenderer._bleedingDecal;
            var bleedingDecalNew = decalsHfxEffects.DeferredDecals._bleedingDecal;

            if (bleedingDecalOrig == null || bleedingDecalNew == null) return;

            bleedingDecalOrig.DecalMaterial = bleedingDecalNew.DecalMaterial;
            bleedingDecalOrig.DynamicDecalMaterial = bleedingDecalNew.DynamicDecalMaterial;
            bleedingDecalOrig.TileSheetRows = bleedingDecalNew.TileSheetRows;
            bleedingDecalOrig.TileSheetColumns = bleedingDecalNew.TileSheetColumns;
            bleedingDecalOrig.DecalSize = new Vector2(0.125f, 0.175f) * Plugin.BloodSplatterDecalsSize.Value;

            var splatterDecalOrig = decalRenderer._environmentBlood;
            var splatterDecalNew = decalsHfxEffects.DeferredDecals._environmentBlood;

            if (splatterDecalOrig == null || splatterDecalNew == null) return;

            splatterDecalOrig.DecalMaterial = splatterDecalNew.DecalMaterial;
            splatterDecalOrig.DynamicDecalMaterial = splatterDecalNew.DynamicDecalMaterial;
            splatterDecalOrig.TileSheetRows = splatterDecalNew.TileSheetRows;
            splatterDecalOrig.TileSheetColumns = splatterDecalNew.TileSheetColumns;
            splatterDecalOrig.DecalSize = 1.5f * splatterDecalOrig.DecalSize * Plugin.BloodSplatterDecalsSize.Value;
        }

        var impactDecals = decalsHfxEffects.DeferredDecals._decals;
        Decals.TracerScorchMark = impactDecals[0];
        Plugin.LogDebug($"Extracted decal: {Decals.TracerScorchMark} > {Decals.TracerScorchMark.DecalMaterial.name}");
        Plugin.LogDebug("Decal overrides complete");
    }

    private static void SetDecalLimits(Effects effects)
    {
        if (!Plugin.MiscDecalsEnabled.Value)
            return;

        Plugin.LogDebug("Adjusting decal limits");

        var decalRenderer = effects.DeferredDecals;

        if (decalRenderer == null) return;

        var newDecalLimit = Plugin.MiscMaxDecalCount.Value;

        Plugin.LogDebug($"Current static decals limit is: {decalRenderer._maxDecals}");
        if (decalRenderer._maxDecals != newDecalLimit)
        {
            Plugin.LogDebug($"Setting max static decals to {newDecalLimit}");
            decalRenderer._maxDecals = newDecalLimit;
        }

        Plugin.LogDebug($"Current dynamic decals limit is: {decalRenderer._maxDynamicDecals}");
        if (decalRenderer._maxDynamicDecals == newDecalLimit) return;
        
        Plugin.LogDebug($"Setting max dynamic decals to {newDecalLimit}");
        decalRenderer._maxDynamicDecals = newDecalLimit;
    }

    private static void WipeDefaultParticles(Effects effects)
    {
        Plugin.LogDebug("Dropping default impact effects");

        foreach (var effect in effects.EffectsArray)
        {
            // Skip effects which have no material attached
            var name = effect.Name.ToLower();
            
            if (effect.MaterialTypes.Length == 0 || name.Contains("water") || name.Contains("swamp"))
            {
                Plugin.LogDebug($"Skipping {effect.Name}");
                continue;
            }

            if (name.Contains("metal"))
            {
                Plugin.LogDebug("Enhancing lighting");
                effect.FlashMaxDist *= 2f;
                effect.LightIntensity *= 2f;
                effect.LightRange *= 1.5f;
                effect.LightMaxDist *= 2f;
            }

            Plugin.LogDebug($"Wiping {effect.Name}");
            effect.Particles = new Il2CppReferenceArray<Effects.Effect.ParticleSys>(0L);
        }
    }
}

public class EffectsAwakePostfixPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return typeof(Effects).GetMethod(nameof(Effects.Awake));
    }

    [PatchPostfix]
    // ReSharper disable once InconsistentNaming
    public static void Postfix(Effects __instance)
    {
        if (__instance.name.Contains("HFX"))
        {
            Plugin.LogDebug($"Skipping EffectsAwakePostfixPatch Reentrancy for HFX effects {__instance.name}");
            return;
        }

        if (GameWorldAwakePrefixPatch.IsHideout)
        {
            Plugin.LogDebug("Skipping EffectsAwakePostfixPatch for the Hideout");
            return;
        }

        try
        {
            HfxSingleton<ImpactController>.Create(new ImpactController(__instance));
            HfxSingleton<DecalPainter>.Create(new DecalPainter(__instance.DeferredDecals));
            
            if (Plugin.MuzzleEffectsEnabled.Value)
            {
                HfxSingleton<FirearmsEffectsCache>.Create(new FirearmsEffectsCache());
                HfxSingleton<MuzzleStatic>.Create(new MuzzleStatic());
                HfxSingleton<MuzzleEffects>.Create(new MuzzleEffects(__instance, true));
                HfxSingleton<LocalPlayerMuzzleEffects>.Create(new LocalPlayerMuzzleEffects(__instance));
            }
        }
        catch (Exception e)
        {
            Plugin.LogSource.LogError($"EffectsAwakePostfixPatch Exception: {e}");
            throw;
        }
    }
}