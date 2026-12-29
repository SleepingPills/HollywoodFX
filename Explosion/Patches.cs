using System;
using System.Collections.Generic;
using System.Reflection;
using EFT;
using EFT.UI;
using HollywoodFX.Helpers;
using HollywoodFX.Lighting;
using HollywoodFX.Patches;
using SPTushonka.Reflection.Patching;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppSystems.Effects;
using UnityEngine;

namespace HollywoodFX.Explosion;

public class EffectsInitBlastControllerPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return typeof(Effects).GetMethod(nameof(Effects.Awake));
    }

    [PatchPostfix]
    // ReSharper disable once InconsistentNaming
    public static void Postfix(Effects __instance)
    {
        if (GameWorldAwakePrefixPatch.IsHideout)
            return;
        
        var blastController = __instance.gameObject.AddComponent<BlastController>();
        blastController.Init(__instance);
        HfxSingleton<BlastController>.Create(blastController);
    }
}


public class EffectsWipeDefaultExplosionSystemsPatch : ModulePatch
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
            Plugin.LogDebug($"Skipping EffectsWipeDefaultExplosionSystemsPatch Reentrancy for HFX effects {__instance.name}");
            return;
        }

        if (GameWorldAwakePrefixPatch.IsHideout)
        {
            Plugin.LogDebug("Skipping EffectsWipeDefaultExplosionSystemsPatch for the Hideout");
            return;
        }

        try
        {
            WipeDefaultParticles(__instance);
        }
        catch (Exception e)
        {
            Plugin.LogSource.LogError($"EffectsWipeDefaultExplosionSystemsPatch Exception: {e}");
            throw;
        }
    }
    
    private static void WipeDefaultParticles(Effects effects)
    {
        Plugin.LogDebug("Processing grenade effects");

        foreach (var effect in effects.EffectsArray)
        {
            // Skip non-grenade effects
            var name = effect.Name.ToLower();
            
            if (name.Contains("smoke") || (!name.Contains("grenade") && !name.Contains("explosion") && !name.Contains("mine") && !name.Contains("big_round")))
            {
                Plugin.LogDebug($"Skipping {effect.Name}");
                continue;
            }

            Plugin.LogDebug($"Found explosion script {effect.Name}");
            effect.BasicParticleSystemMediator = null;
            effect.Particles = new Il2CppReferenceArray<Effects.Effect.ParticleSys>(0);
        }
    }
}

public class EffectsEmitGrenadePatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return typeof(Effects).GetMethod(nameof(Effects.EmitGrenade));
    }

    [PatchPrefix]
    // ReSharper disable once InconsistentNaming
    public static void Prefix(string ename, Vector3 position, Vector3 normal)
    {
        if (GameWorldAwakePrefixPatch.IsHideout)
            return;

        // The controller clears its slot when it's destroyed together with the Effects object
        HfxSingleton<BlastController>.Instance?.Emit(ename, position, normal);
    }
}