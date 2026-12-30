using EFT;
using EFT.Ballistics;
using HollywoodFX.Gore;
using HollywoodFX.Particles;
using SPTushonka.Reflection.Il2Cpp;
using Il2CppSystems.Effects;
using UnityEngine;

namespace HollywoodFX;

internal class ImpactController
{
    private readonly BattleAmbience _battleAmbience;
    private readonly ImpactEffects _impactEffects;
    private readonly GoreController _goreController;

    public ImpactController(Effects eftEffects)
    {
        Plugin.LogDebug("Loading Impacts Prefabs");

        var ambiencePrefab = AssetRegistry.AssetBundle.LoadAsset<GameObject>("Assets/HollywoodFX/Particles/Prefabs/HFX Ambience.prefab");
        var ambiencePuffsPrefab = AssetRegistry.AssetBundle.LoadAsset<GameObject>("Assets/HollywoodFX/Particles/Prefabs/HFX Ambience Puffs.prefab");
        _battleAmbience = new BattleAmbience(eftEffects, ambiencePrefab, ambiencePuffsPrefab);

        var impactsMainPrefab = AssetRegistry.AssetBundle.LoadAsset<GameObject>("Assets/HollywoodFX/Particles/Prefabs/HFX Impacts.prefab");
        var impactsTracerPrefab = AssetRegistry.AssetBundle.LoadAsset<GameObject>("Assets/HollywoodFX/Particles/Prefabs/HFX Impacts Tracer.prefab");

        var impactEffectsMap = EffectBundle.LoadPrefab(eftEffects, impactsMainPrefab);
        
        _impactEffects = new ImpactEffects(eftEffects, impactEffectsMap, impactsTracerPrefab);

        _goreController = new GoreController(eftEffects, impactEffectsMap);
    }

    // Only call this if ImpactKinetics.Update returned true
    public void Emit(ImpactKinetics kinetics)
    {
        var hitColliderRoot = kinetics.Bullet.HitColliderRoot;

        // Don't render effects on the local player in first person view
        var localPlayer = ImpactStatic.LocalPlayer;
        if (hitColliderRoot != null && hitColliderRoot == localPlayer.Transform.Original && localPlayer.PointOfView == EPointOfView.FirstPerson)
            return;

        var isBodyShot = kinetics.Material is MaterialType.Body or MaterialType.BodyArmor or MaterialType.Helmet or MaterialType.GlassVisor
            or MaterialType.HelmetRicochet;

        if (kinetics.IsHitPointVisible)
        {
            _impactEffects.Emit(kinetics);
            
            if (isBodyShot)
                _goreController.Apply(kinetics);
        }

        _battleAmbience.Emit(kinetics, isBodyShot ? 0.3f : 0.6f);
    }
}