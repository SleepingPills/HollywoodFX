using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Il2CppSystems.Effects;
using UnityEngine;
using Random = UnityEngine.Random;

namespace HollywoodFX.Particles;

public class Emitter
{
    public readonly ParticleSystem Main;
    // SPT5: cached, every read of Main.transform is a native call
    private readonly Transform _transform;
    private readonly List<SubEmitter> _emitters;

    public Emitter(ParticleSystem main)
    {
        Main = main;
        _transform = main.transform;
        _emitters = [];

        BuildEmitters();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Emit(Vector3 position, Vector3 normal, float scale)
    {
        var rotation = Quaternion.LookRotation(normal);

        _transform.position = position;
        _transform.localScale = new Vector3(scale, scale, scale);
        _transform.rotation = rotation;

        Main.Play(true);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void EmitDirect(Vector3 position, Vector3 normal, float scale)
    {
        var rotation = Quaternion.LookRotation(normal);

        _transform.position = position;
        _transform.localScale = new Vector3(scale, scale, scale);
        _transform.rotation = rotation;

        for (var i = 0; i < _emitters.Count; i++)
        {
            var emitter = _emitters[i];

            if (emitter.Chance < 0.99f && Random.Range(0f, 1f) > emitter.Chance)
                continue;

            var system = emitter.ParticleSystem;
            
            // The upper bound of the integer range is exclusive
            var count = emitter.MinCount == emitter.MaxCount ? emitter.MaxCount : Random.Range(emitter.MinCount, emitter.MaxCount + 1);

            system.Emit(count);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void EmitDirect(Vector3 position, Vector3 normal, float scale, int count)
    {
        var rotation = Quaternion.LookRotation(normal);

        _transform.position = position;
        _transform.localScale = new Vector3(scale, scale, scale);
        _transform.rotation = rotation;

        Main.Emit(count);
    }

    public void ScaleDensity(float density)
    {
        foreach (var subSystem in Main.GetComponentsInChildren<ParticleSystem>())
        {
            ParticleHelpers.ScaleEmissionRate(subSystem, density);
        }

        BuildEmitters();
    }

    public void ScaleLimit(float scaling)
    {
        foreach (var system in Main.GetComponentsInChildren<ParticleSystem>())
        {
            var main = system.main;
            main.maxParticles = (int)(main.maxParticles * scaling);
        }
    }

    public void ScaleLifetime(float scaling)
    {
        foreach (var system in Main.GetComponentsInChildren<ParticleSystem>())
        {
            var main = system.main;
            var lifetime = main.startLifetime;
            // No need to scale the plain constant, it is the same field as constantMax
            lifetime.constantMin *= scaling;
            lifetime.constantMax *= scaling;
            lifetime.curveMultiplier *= scaling;
            main.startLifetime = lifetime;
        }
    }

    private void BuildEmitters()
    {
        _emitters.Clear();

        foreach (var subSystem in Main.GetComponentsInChildren<ParticleSystem>())
        {
            var emission = subSystem.emission;

            if (!emission.enabled)
                continue;

            for (var i = 0; i < emission.burstCount; i++)
            {
                var burst = emission.GetBurst(i);

                var minCount = (int) burst.count.constant;
                var maxCount = (int) burst.count.constant;

                if (burst.count.mode == ParticleSystemCurveMode.TwoConstants)
                {
                    minCount = burst.minCount;
                    maxCount =  burst.maxCount;
                }
                
                _emitters.Add(
                    new SubEmitter { ParticleSystem = subSystem, MinCount = minCount, MaxCount = maxCount, Chance = burst.probability }
                );
            }
        }
    }
}

public struct SubEmitter
{
    public ParticleSystem ParticleSystem;
    public int MinCount;
    public int MaxCount;
    public float Chance;
}

public class EffectBundle(Emitter[] emitters)
{
    public readonly Emitter[] Emitters = emitters;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Emit(Vector3 position, Vector3 normal, float scale)
    {
        var pick = Emitters.Length == 1 ? Emitters[0] : Emitters[Random.Range(0, Emitters.Length)];
        pick.Emit(position, normal, scale);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void EmitDirect(Vector3 position, Vector3 normal, float scale)
    {
        var pick = Emitters.Length == 1 ? Emitters[0] : Emitters[Random.Range(0, Emitters.Length)];
        pick.EmitDirect(position, normal, scale);
    }


    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void EmitDirect(Vector3 position, Vector3 normal, float scale, int count)
    {
        var pick = Emitters.Length == 1 ? Emitters[0] : Emitters[Random.Range(0, Emitters.Length)];
        pick.EmitDirect(position, normal, scale, count);
    }

    public void Shuffle(int count = 0)
    {
        if (count >= Emitters.Length || count <= 0)
        {
            count = Emitters.Length;
        }

        // Partial Fisher-Yates: only shuffle the first 'count' positions
        for (var i = 0; i < count; i++)
        {
            var randomIndex = Random.Range(i, Emitters.Length);
            (Emitters[i], Emitters[randomIndex]) = (Emitters[randomIndex], Emitters[i]);
        }
    }


    public static EffectBundle Merge(params EffectBundle[] bundles)
    {
        return new EffectBundle(bundles.SelectMany(b => b.Emitters).ToArray());
    }

    public static Dictionary<string, EffectBundle> LoadPrefab(Effects eftEffects, GameObject prefab, bool dynamicAlpha)
    {
        var effectMap = new Dictionary<string, EffectBundle>();

        foreach (var (name, particleSystems) in ParticleHelpers.LoadEmitterBundles(eftEffects, prefab, dynamicAlpha))
        {
            effectMap[name] = new EffectBundle(particleSystems);
        }

        return effectMap;
    }

    public void ScaleDensity(float density)
    {
        if (Mathf.Approximately(density, 1f)) return;

        foreach (var emitter in Emitters)
        {
            emitter.ScaleDensity(density);
        }
    }
    
    public void ScaleLifetime(float scaling)
    {
        if (Mathf.Approximately(scaling, 1f)) return;

        foreach (var emitter in Emitters)
        {
            emitter.ScaleLifetime(scaling);
        }
    }

    public void ScaleLimit(float scaling)
    {
        if (Mathf.Approximately(scaling, 1f)) return;

        foreach (var emitter in Emitters)
        {
            emitter.ScaleLimit(scaling);
        }
    }
}