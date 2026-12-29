using System.Collections.Generic;
using EFT.CameraControl;
using EFT.InventoryLogic;
using HollywoodFX.Particles;
using Il2CppSystems.Effects;
using SPTushonka.Reflection.Il2Cpp;
using UnityEngine;
using Random = UnityEngine.Random;

namespace HollywoodFX.Muzzle;

internal class MuzzleBlast(
    float kineticNormFactor,
    EffectBundle coreJet,
    EffectBundle mainJet,
    EffectBundle forwardJet,
    EffectBundle portJet,
    EffectBundle portJetBase,
    EffectBundle portJetBright,
    EffectBundle forwardSmoke,
    EffectBundle ringSmoke,
    EffectBundle portSmoke,
    EffectBundle lingerSmoke,
    EffectBundle sparks,
    EffectBundle lights,
    float chanceJet,
    float chanceSmoke,
    float chanceSparks,
    float mainJetFpSize = 1f,
    float mainJetTpSize = 0.75f,
    float portJetSize = 1f,
    float proximityContrib = 1f
)
{
    public void Emit(MuzzleState state, Ammo ammo, float sqrCameraDistance)
    {
        // Kinetics
        var mass = Mathf.Max(ammo.BulletMassGram, 1f) * ammo.ProjectileCount / 1000;
        var speed = ammo.InitialSpeed * (ammo.ProjectileCount > 1 ? 2 : 1); // Adjustment for shotguns
        var impulse = mass * speed;
        var energy = impulse * speed / 2;

        // Viewport
        var fireportDir = -1 * state.Fireport.up;
        var isThirdPerson = sqrCameraDistance > 0.5f;
        var camera = CameraManager.Instance.Camera;
        var camAngle = Vector3.Angle(camera.transform.forward, fireportDir);

        // Core scale factors
        var kineticsFactor = Mathf.Clamp(Mathf.Sqrt(energy / kineticNormFactor), 0.5f, 1.2f);
        var frontFacingFactor = Mathf.InverseLerp(160f, 140f, camAngle);
        var orthogonalityFactor = camAngle > 90f ? frontFacingFactor : Mathf.InverseLerp(20f, 40f, camAngle);

        var proximityFactor = proximityContrib * Mathf.InverseLerp(100f, 1225f, sqrCameraDistance);
        var perspectiveFactor = isThirdPerson ? 1.875f : 0.75f;
        var scaleBase = perspectiveFactor * kineticsFactor;

        var jetEmitted = EmitJets(state, scaleBase, kineticsFactor, proximityFactor, orthogonalityFactor, fireportDir, isThirdPerson);

        if (!jetEmitted || Random.Range(0f, 1f) < chanceSparks)
        {
            // Add a bit of randomness to the spark size
            var scaleSparks = scaleBase * Plugin.MuzzleEffectSparksSize.Value * Random.Range(0.75f, 1.25f);
            sparks.Emit(state.Fireport.position, fireportDir, scaleSparks);
        }

        EmitSmoke(state, scaleBase, frontFacingFactor, fireportDir, jetEmitted);
    }

    private bool EmitJets(MuzzleState state, float scaleBase, float kineticsFactor, float proximityFactor, float orthogonalityFactor,
        Vector3 fireportDir, bool isThirdPerson)
    {
        var deltaTimeLastShot = Time.unscaledTime - state.Time;

        // Boost the emission chance for far away jets and if there wasn't any shot fired for a while.
        var chanceProximityScale = 1 + 0.25f * proximityFactor;
        var chanceShotDeltaTimeScale = 1 + 0.5f * Mathf.InverseLerp(0f, 10f, deltaTimeLastShot);
        var chanceJetAdjusted = chanceJet * chanceProximityScale * chanceShotDeltaTimeScale;

        if (!(Random.Range(0f, 1f) < chanceJetAdjusted)) return false;

        var scaleJet = scaleBase * Plugin.MuzzleEffectJetsSize.Value;

        var proximityFactor50 = 1f + 0.5f * proximityFactor;
        var portJetRandomization = Random.Range(0.75f, 1.1f);
        var scalePortJet = portJetSize * scaleJet * proximityFactor50 * portJetRandomization;

        var adjustCoreJet = mainJetTpSize * (1f + 0.25f * (1f - orthogonalityFactor));
        var adjustForwardJet = isThirdPerson ? orthogonalityFactor * proximityFactor50 * Random.Range(0.75f, 1.1f) : 0.5f;
        var adjustMainJet = isThirdPerson ? adjustCoreJet * (1f + proximityFactor) : mainJetFpSize;

        if (state.Jets.Count <= 2)
        {
            var jetCountFactor = 3 - state.Jets.Count;

            scalePortJet *= 1f + 0.25f * jetCountFactor;
            adjustMainJet *= 1f + 0.15f * jetCountFactor;
        }

        var fireportPosition = state.Fireport.position;

        // Only emit this in 3rd pov as it generates too much bloom in fpv
        if (isThirdPerson)
            coreJet.Emit(fireportPosition, fireportDir, scaleJet * adjustCoreJet);

        mainJet.Emit(fireportPosition, fireportDir, scaleJet * adjustMainJet);

        if (adjustForwardJet > 0.01f)
            forwardJet.Emit(fireportPosition, fireportDir, scaleJet * adjustForwardJet);

        // Some chance to emit brighter port jets
        var portJetMain = Random.Range(0f, 1f) < 0.5f && portJetRandomization > 0.8 && portJetBright != null ? portJetBright : portJet;

        for (var i = 0; i < state.Jets.Count; i++)
        {
            var jetTransform = state.Jets[i].transform;
            var jetPosition = jetTransform.position;
            var jetDir = -1 * jetTransform.up;
            portJetMain.EmitDirect(jetPosition, jetDir, scalePortJet, 1);
            portJetBase.EmitDirect(jetPosition, jetDir, scalePortJet, 1);
        }

        // Lights
        lights.Emit(fireportPosition, fireportDir, kineticsFactor * portJetRandomization);

        return true;
    }

    private void EmitSmoke(MuzzleState state, float scaleBase, float frontFacingFactor, Vector3 fireportDir, bool jetEmitted)
    {
        var scaleSmoke = Mathf.Min(scaleBase * Plugin.MuzzleEffectSmokeSize.Value * Random.Range(0.75f, 1f), 1.25f);
        var emissionSmoke = Plugin.MuzzleEffectSmokeEmission.Value;

        var notFrontFacing = frontFacingFactor >= 0.09;
        if (!jetEmitted || Random.Range(0f, 1f) < chanceSmoke)
        {
            // Only emit the smoke if it's not directly facing the camera
            if (notFrontFacing)
                forwardSmoke.EmitDirect(state.Fireport.position, fireportDir, scaleSmoke,
                    (int)(Random.Range(8f, 16f) * emissionSmoke * frontFacingFactor));

            var scaleSmokeMisc = scaleSmoke * 0.5f;

            // Emit the misc smoke things like shell ejector port puffs 
            for (var i = 0; i < state.Smokes.Count; i++)
            {
                var smoke = state.Smokes[i];
                portSmoke.EmitDirect(smoke.transform.position, -1 * smoke.transform.up, scaleSmokeMisc, (int)(Random.Range(3, 5) * emissionSmoke));
            }
        }

        if (Random.Range(0f, 1f) < chanceSmoke)
        {
            if (state.Jets.Count == 2)
            {
                // Port smoke emission
                for (var i = 0; i < state.Jets.Count; i++)
                {
                    var jet = state.Jets[i];
                    portSmoke.EmitDirect(jet.transform.position, -1 * jet.transform.up, scaleSmoke, (int)(Random.Range(7, 10) * emissionSmoke));
                }
            }
            else
            {
                ringSmoke.EmitDirect(state.Fireport.position, fireportDir, scaleSmoke, (int)(Random.Range(10, 20) * emissionSmoke));
            }
        }

        if (!notFrontFacing) return;
        
        var smokeLingerDeltaTime = Time.unscaledTime - state.TimeSmokeEmitted;
        var smokeLingerRoll = Random.Range(0f, 1f) < 0.5 * chanceSmoke;
        var smokeLingerPacing = smokeLingerDeltaTime >= state.TimeSmokeThreshold;

        if (!(smokeLingerRoll && smokeLingerPacing)) return;

        lingerSmoke.EmitDirect(state.Fireport.position, fireportDir, scaleSmoke);
        state.TimeSmokeEmitted = Time.unscaledTime;
        // The next smoke emission can happen in a random time between 250 and 500ms;
        state.TimeSmokeThreshold = Random.Range(0.25f, 0.5f);
    }
}

internal class MuzzleBlastBundle(MuzzleBlast handgun, MuzzleBlast smg, MuzzleBlast rifle, MuzzleBlast shotgun)
{
    public readonly MuzzleBlast Handgun = handgun;
    public readonly MuzzleBlast Smg = smg;
    public readonly MuzzleBlast Rifle = rifle;
    public readonly MuzzleBlast Shotgun = shotgun;
}

internal class MuzzleEffects
{
    protected readonly List<ParticleSystem> ParticleSystems;

    private readonly MuzzleBlastBundle _regularMuzzleBlasts;
    private readonly MuzzleBlastBundle _silencedMuzzleBlasts;

    public MuzzleEffects(Effects eftEffects, bool forceWorldSim)
    {
        var muzzleBlastsPrefab = AssetRegistry.AssetBundle.LoadAsset<GameObject>("Assets/HollywoodFX/Particles/Prefabs/HFX Muzzle Blasts.prefab");
        var lightPrefab = AssetRegistry.AssetBundle.LoadAsset<GameObject>("Assets/HollywoodFX/Particles/Prefabs/Light/Muzzle Light.prefab");
        
        var lightComponent = lightPrefab.GetComponent<Light>();
        lightComponent.shadows = Plugin.MuzzleLightShadowEnabled.Value ? LightShadows.Hard : LightShadows.None;

        var effectMap = EffectBundle.LoadPrefab(eftEffects, muzzleBlastsPrefab, true);

        ParticleSystems = [];

        foreach (var bundle in effectMap.Values)
        {
            foreach (var emitter in bundle.Emitters)
            {
                // We only add the top level particle systems as modifying the sub-system parent-child hierarchy breaks things
                ParticleSystems.Add(emitter.Main);

                if (!forceWorldSim) continue;

                foreach (var subSystem in emitter.Main.GetComponentsInChildren<ParticleSystem>())
                {
                    Plugin.LogDebug($"Forcing {subSystem.name} to world space simulation");
                    var main = subSystem.main;
                    main.simulationSpace = ParticleSystemSimulationSpace.World;
                }
            }
        }

        Plugin.LogDebug("Constructing muzzle blasts");

        var rifleCoreJet = effectMap["Rifle_Core_Jet"];
        var rifleMainJet = effectMap["Rifle_Main_Jet"];
        var rifleMainJetDim = effectMap["Rifle_Main_Jet_Dim"];

        var riflePortJet = effectMap["Rifle_Port_Jet"];
        var riflePortJetBase = effectMap["Rifle_Port_Jet_Base"];
        var riflePortJetBright = effectMap["Rifle_Port_Jet_Bright"];
        var riflePortJetDim = effectMap["Rifle_Port_Jet_Dim"];

        var rifleForwardJetDim = effectMap["Rifle_Forward_Jet_Dim"];
        var rifleForwardJet = effectMap["Rifle_Forward_Jet"];

        var rifleForwardSmoke = effectMap["Rifle_Forward_Smoke"];
        var riflePortSmoke = effectMap["Rifle_Port_Smoke"];
        var rifleRingSmoke = effectMap["Rifle_Ring_Smoke"];
        var rifleLingerSmoke = effectMap["Rifle_Linger_Smoke"];

        var rifleSparks = effectMap["Rifle_Sparks"];
        rifleSparks.ScaleDensity(Plugin.MuzzleEffectSparksEmission.Value);

        var rifleSparksDim = effectMap["Rifle_Sparks_Dim"];
        rifleSparksDim.ScaleDensity(Plugin.MuzzleEffectSparksEmission.Value);

        var shotgunForwardJet = EffectBundle.Merge(effectMap["Rifle_Forward_Jet_Big"], rifleForwardJet);
        var shotgunSparks = effectMap["Rifle_Sparks_Big"];
        shotgunSparks.ScaleDensity(Plugin.MuzzleEffectSparksEmission.Value);

        var handgunMainJet = effectMap["Handgun_Main_Jet"];
        var handgunForwardJet = effectMap["Handgun_Forward_Jet"];
        var smgForwardJet = EffectBundle.Merge(handgunForwardJet, rifleForwardJet);

        var light = effectMap["Muzzle_Light"];
        var lightDim = effectMap["Muzzle_Light_Dim"];

        var rifleBlast = new MuzzleBlast(
            2500f,
            rifleCoreJet, rifleMainJet, rifleForwardJet, riflePortJet, riflePortJetBase, riflePortJetBright,
            rifleForwardSmoke, rifleRingSmoke, riflePortSmoke, rifleLingerSmoke, rifleSparks, light,
            0.5f, 0.5f, 0.5f
        );

        var rifleBlastDim = new MuzzleBlast(
            2500f,
            rifleCoreJet, rifleMainJetDim, rifleForwardJetDim, riflePortJetDim, riflePortJetBase, null,
            rifleForwardSmoke, rifleRingSmoke, riflePortSmoke, rifleLingerSmoke, rifleSparksDim, lightDim,
            0.4f, 0.85f, 0.85f, proximityContrib: 0.5f
        );

        var smgBlast = new MuzzleBlast(
            1000f,
            rifleCoreJet, handgunMainJet, smgForwardJet, riflePortJet, riflePortJetBase, riflePortJetBright,
            rifleForwardSmoke, rifleRingSmoke, riflePortSmoke, rifleLingerSmoke, rifleSparks, light,
            0.35f, 0.5f, 0.5f, proximityContrib: 0.75f
        );

        var smgBlastDim = new MuzzleBlast(
            1000f,
            rifleCoreJet, rifleMainJetDim, rifleForwardJetDim, riflePortJetDim, riflePortJetBase, null,
            rifleForwardSmoke, rifleRingSmoke, riflePortSmoke, rifleLingerSmoke, rifleSparksDim, lightDim,
            0.2f, 0.85f, 0.85f, proximityContrib: 0.5f
        );

        var shotgunBlast = new MuzzleBlast(
            2000f,
            rifleCoreJet, rifleMainJet, shotgunForwardJet, riflePortJet, riflePortJetBase, riflePortJetBright,
            rifleForwardSmoke, rifleRingSmoke, riflePortSmoke, rifleLingerSmoke, shotgunSparks, light,
            0.9f, 0.75f, 0.75f, mainJetFpSize: 1.25f
        );

        var shotgunBlastDim = new MuzzleBlast(
            2500f, // Larger norm factor to force smaller muzzle blast
            rifleCoreJet, rifleMainJetDim, rifleForwardJetDim, riflePortJetDim, riflePortJetBase, null,
            rifleForwardSmoke, rifleRingSmoke, riflePortSmoke, rifleLingerSmoke, rifleSparksDim, lightDim,
            0.65f, 0.85f, 0.85f, mainJetFpSize: 1.25f, proximityContrib: 0.5f
        );

        var handgunBlast = new MuzzleBlast(
            1000f,
            rifleCoreJet, handgunMainJet, handgunForwardJet, riflePortJet, riflePortJetBase, riflePortJetBright,
            rifleForwardSmoke, rifleRingSmoke, riflePortSmoke, rifleLingerSmoke, rifleSparks, light,
            0.9f, 0.85f, 0.5f, mainJetFpSize: 1.4f, portJetSize: 0.35f,
            proximityContrib: 0.5f
        );

        var handgunBlastDim = new MuzzleBlast(
            1250f,
            rifleCoreJet, rifleMainJetDim, rifleForwardJetDim, riflePortJetDim, riflePortJetBase, null,
            rifleForwardSmoke, rifleRingSmoke, riflePortSmoke, rifleLingerSmoke, rifleSparks, lightDim,
            0.65f, 0.85f, 0.85f, portJetSize: 0.35f, proximityContrib: 0.5f
        );

        _regularMuzzleBlasts = new MuzzleBlastBundle(handgunBlast, smgBlast, rifleBlast, shotgunBlast);
        _silencedMuzzleBlasts = new MuzzleBlastBundle(handgunBlastDim, smgBlastDim, rifleBlastDim, shotgunBlastDim);
    }

    public bool Emit(CurrentShot currentShot, MuzzleState state, bool isVisible, float sqrCameraDistance)
    {
        if (currentShot.Handled)
        {
            // The last bullet fired was already handled. We are seeing muzzle updates for underbarrel stuff or a grenade launcher, etc... 
            return true;
        }

        currentShot.Handled = true;

        if (isVisible || sqrCameraDistance < 200f)
        {
            var bundle = currentShot.Silenced ? _silencedMuzzleBlasts : _regularMuzzleBlasts;

            var blast = state.Weapon switch
            {
                AssaultRifle or MarksmanRifle or SniperRifle => bundle.Rifle,
                Pistol or Revolver => bundle.Handgun,
                Smg => bundle.Smg,
                Shotgun => bundle.Shotgun,
                _ => bundle.Rifle
            };

            blast.Emit(state, currentShot.Ammo, sqrCameraDistance);
        }

        // Smoke trail
        if (state.Trails == null || (!isVisible && !(sqrCameraDistance < 16f))) return false;

        for (var i = 0; i < state.Trails.Length; i++)
        {
            var t = state.Trails[i];
            t.Shot();
        }

        return false;
    }
}

internal class LocalPlayerMuzzleEffects(Effects eftEffects) : MuzzleEffects(eftEffects, false)
{
    public void UpdateParents(MuzzleState state)
    {
        var parent = state.Fireport.transform;

        // For the local player, locally or custom simulated particle systems need to get the parents and transforms assigned.
        // This is needed because the particles will lag behind the gun barrel during fast camera movements in first person view.  
        for (var i = 0; i < ParticleSystems.Count; i++)
        {
            var particleSystem = ParticleSystems[i];
            var main = particleSystem.main;

            if (main.simulationSpace == ParticleSystemSimulationSpace.World) continue;

            particleSystem.transform.SetParent(parent);

            // Custom space simulated systems also need the simulation space transform assigned 
            if (main.simulationSpace == ParticleSystemSimulationSpace.Custom)
            {
                main.customSimulationSpace = parent;
            }
        }
    }
}