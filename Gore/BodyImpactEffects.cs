using System.Collections.Generic;
using System.Runtime.CompilerServices;
using EFT.Ballistics;
using HollywoodFX.Gore.Blood;
using HollywoodFX.Particles;
using Il2CppSystems.Effects;
using UnityEngine;

namespace HollywoodFX.Gore;

public class BodyImpactEffects
{
    private readonly EffectSystem[] _puffs;

    // Squirts, finishers and bleedouts, which stay with the rigidbody they come from
    private readonly BloodEffects _bloodEffects;

    private readonly List<EffectSystem> _dustyImpact;
    private readonly EffectSystem _bodyArmorImpact;
    private readonly EffectSystem _helmetImpact;

    private float _timestampLocal;
    private float _timestampOther;

    public BodyImpactEffects(
        Effects eftEffects, Dictionary<string, EffectBundle> impactEffects, GameObject prefabMain, BloodEffects bloodEffects
    )
    {
        _bloodEffects = bloodEffects;

        var effectMap = EffectBundle.LoadPrefab(eftEffects, prefabMain);
        
        Plugin.LogDebug("Building blood puffs");
        _puffs =
        [
            new EffectSystem(directional:
                [
                    new DirectionalEffect(effectMap["Puff_Blood"])
                ],
                useOffsetNormals: true
            ),
            new EffectSystem(directional:
                [
                    new DirectionalEffect(effectMap["Puff_Blood_Front"]),
                ]
            )
        ];

        Plugin.LogDebug("Building blood sprays");

        // Note: duplicated from ImpactEffects
        var puffFront = EffectBundle.Merge(impactEffects["Puff_Front"], impactEffects["Puff_Front_Dusty"]);
        var puffGeneric = impactEffects["Puff"];

        var sprayDust = impactEffects["Spray_Dust"];
        var spraySparksLight = EffectBundle.Merge(
            impactEffects["Spray_Sparks_Light"], impactEffects["Spray_Dust"], impactEffects["Spray_Dust"],
            impactEffects["Spray_Dust"], impactEffects["Spray_Dust"]
        );

        _dustyImpact =
        [
            new EffectSystem(directional: [], generic: puffGeneric, forceGeneric: 1f, useOffsetNormals: true),
            new EffectSystem(directional: [new DirectionalEffect(puffFront)])
        ];

        _bodyArmorImpact = new EffectSystem(
            directional:
            [
                new DirectionalEffect(sprayDust, chance: 0.5f, isChanceScaledByKinetics: true, pacing: 0.05f),
                new DirectionalEffect(
                    EffectBundle.Merge(impactEffects["Debris_Armor_Metal"], impactEffects["Debris_Armor_Fabric"]),
                    chance: 0.5f, isChanceScaledByKinetics: true, pacing: 0.1f
                )
            ]
        );

        _helmetImpact = new EffectSystem(
            directional:
            [
                new DirectionalEffect(spraySparksLight, chance: 0.4f, isChanceScaledByKinetics: true, pacing: 0.05f),
                new DirectionalEffect(impactEffects["Debris_Armor_Metal"], chance: 0.5f, isChanceScaledByKinetics: true, pacing: 0.1f)
            ]
        );
    }

    public void Emit(ImpactKinetics kinetics, Rigidbody rigidbody)
    {
        var bullet = kinetics.Bullet;

        // Emit some material specific effects under all conditions
        switch (kinetics.Material)
        {
            case MaterialType.BodyArmor:
                _bodyArmorImpact.Emit(kinetics, Plugin.EffectSize.Value);
                break;
            case MaterialType.Helmet or MaterialType.GlassVisor or MaterialType.HelmetRicochet:
                _helmetImpact.Emit(kinetics, Plugin.EffectSize.Value);
                break;
        }

        if (!bullet.Penetrated)
        {
            // If the bullet didn't penetrate, emit dust
            for (var i = 0; i < _dustyImpact.Count; i++)
            {
                var effect = _dustyImpact[i];
                effect.Emit(kinetics, Plugin.EffectSize.Value);
            }

            return;
        }

        var sizeScaleKinetics = Mathf.Min(bullet.SizeScale, 1f);
        var chanceScaleArmor = kinetics.Material != MaterialType.Body ? 0.5f : 1f;
        var chanceBase = chanceScaleArmor * Mathf.Min(bullet.ChanceScale, 1f);

        // Separate timestamp tracking for the local player and others.
        // The objective is to ensure that bots (or coop partners) don't hog the pacing. 
        ref var timestamp = ref bullet.IsLocalPlayerShot ? ref _timestampLocal : ref _timestampOther;

        // Apply pacing to the heavier effects
        if (Time.unscaledTime >= timestamp)
        {
            // First roll to decide whether we emit anything at all
            if (Random.Range(0f, 1f) < chanceBase)
            {
                // Bump the timer
                timestamp = Time.unscaledTime + 0.5f;
                
                var normal = kinetics.Normal - bullet.Info.Direction;
                normal.Normalize();
                
                var (camDir, camAngle) = Orientation.GetCamDir(normal);
                var normalOffset = Orientation.GetNormOffset(normal, camDir, camAngle);
                
                _bloodEffects.Emit(
                    _bloodEffects.BulletWound, rigidbody, kinetics.Position, normalOffset, sizeScaleKinetics * Plugin.BloodSquirtSize.Value
                );
            }
        }

        if (Random.Range(0f, 1f) < chanceBase)
        {
            for (var i = 0; i < _puffs.Length; i++)
            {
                _puffs[i].Emit(kinetics, sizeScaleKinetics);
            }
        }
        else
        {
            for (var i = 0; i < _dustyImpact.Count; i++)
            {
                var effect = _dustyImpact[i];
                effect.Emit(kinetics, Plugin.EffectSize.Value);
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void EmitBleedout(Rigidbody rigidbody, Vector3 position, Vector3 normal, float sizeScale)
    {
        _bloodEffects.Emit(_bloodEffects.Bleed, rigidbody, position, normal, sizeScale * Plugin.BloodBleedoutSize.Value);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void EmitFinisher(Rigidbody rigidbody, Vector3 position, Vector3 normal, float sizeScale)
    {
        _bloodEffects.Emit(_bloodEffects.Finisher, rigidbody, position, normal, sizeScale * Plugin.BloodFinisherSize.Value);
    }
}