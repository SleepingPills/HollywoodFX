using System.Reflection;
using EFT;
using HollywoodFX.Decal;
using HollywoodFX.Gore;
using HollywoodFX.Gore.Blood;
using HollywoodFX.Helpers;
using HollywoodFX.Muzzle;
using HollywoodFX.Particles;
using SPTushonka.Reflection.Patching;

namespace HollywoodFX.Patches;

public class GameWorldDisposePostfixPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return typeof(GameWorld).GetMethod(nameof(GameWorld.Dispose));
    }

    [PatchPostfix]
    // ReSharper disable once InconsistentNaming
    public static void Prefix()
    {
        Plugin.LogDebug("Disposing of static & long lived objects.");
        
        HfxSingleton<DecalPainter>.Release(HfxSingleton<DecalPainter>.Instance);
        HfxSingleton<ImpactController>.Release(HfxSingleton<ImpactController>.Instance);
        HfxSingleton<BodyImpactEffects>.Release(HfxSingleton<BodyImpactEffects>.Instance);
        HfxSingleton<BloodEffects>.Instance?.Dispose();
        HfxSingleton<BloodEffects>.Release(HfxSingleton<BloodEffects>.Instance);
        HfxSingleton<PlayerDamageRegistry>.Release(HfxSingleton<PlayerDamageRegistry>.Instance);
        HfxSingleton<EffectTextures>.Release(HfxSingleton<EffectTextures>.Instance);
        
        HfxSingleton<LocalPlayerMuzzleEffects>.Release(HfxSingleton<LocalPlayerMuzzleEffects>.Instance);
        HfxSingleton<MuzzleEffects>.Release(HfxSingleton<MuzzleEffects>.Instance);
        HfxSingleton<MuzzleStatic>.Release(HfxSingleton<MuzzleStatic>.Instance);

        ImpactStatic.Kinetics = new ImpactKinetics();
        ImpactStatic.LocalPlayer = null;
        Decals.TracerScorchMark = null;
        
        ShotDelegateWrapperPatch.OriginalShotDelegate = null;
        TextureDecalsPainterVisCheckPatch.ClearCache();
        
        Plugin.LogDebug("Disposing complete.");
    }
}
