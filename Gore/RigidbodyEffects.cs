using System;
using System.Collections.Generic;
using Comfort.Common;
using HollywoodFX.Helpers;
using HollywoodFX.Particles;
using Il2CppSystems.Effects;
using UnityEngine;
using Object = UnityEngine.Object;
using Random = UnityEngine.Random;

namespace HollywoodFX.Gore;

internal class DetachOnDisable : MonoBehaviour
{
    public DetachOnDisable(IntPtr pointer) : base(pointer) { }

    private void OnDisable()
    {
        if (Singleton<Effects>.Instance is null)
            return;

        transform.SetParent(Singleton<Effects>.Instance.transform);
        enabled = true;
    }
}

internal class RigidbodyEffects
{
    private readonly float _lifetime;

    private readonly List<ParticleSystem> _pool = [];
    private readonly Queue<Emission> _active = new();
    private readonly Effects _eftEffects;

    // public bool Debug;

    public RigidbodyEffects(Effects eftEffects, GameObject prefab, int copyCount, float lifetime, float density)
    {
        _lifetime = lifetime;
        _eftEffects = eftEffects;

        Plugin.LogDebug($"Creating RigidbodyEffects for {prefab.name} lifetime {_lifetime}");

        for (var i = 0; i < copyCount; i++)
        {
            Plugin.LogDebug($"Instantiating Effects Prefab {prefab.name} installment {i + 1}");

            var rootInstance = Object.Instantiate(prefab);

            foreach (var child in rootInstance.transform.GetChildren())
            {
                if (!child.gameObject.TryGetComponent<ParticleSystem>(out var particleSystem)) continue;

                child.parent = eftEffects.transform;
                HfxSingleton<EffectTextures>.Instance.Register(particleSystem);
                _pool.Add(particleSystem);

                foreach (var subSystem in particleSystem.GetComponentsInChildren<ParticleSystem>())
                {
                    ParticleHelpers.ScaleEmissionRate(subSystem, density);
                }

                Plugin.LogDebug($"Adding Effect {child.name} density {density}");
            }
        }

        foreach (var effect in _pool)
        {
            effect.gameObject.AddComponent<DetachOnDisable>();

            var particleSystems = effect.GetComponentsInChildren<ParticleSystem>(true);

            if (particleSystems == null)
                continue;

            foreach (var particleSystem in particleSystems)
            {
                if (!ParticleCollisions.IsEnabled(particleSystem))
                    continue;

                particleSystem.gameObject.AddComponent<BloodSquirtCollisionHandler>();
            }
        }
    }

    // public void OnGUI()
    // {
    //     if (!Debug) return;
    //     
    //     var rect = new Rect(0f, 50f, 0f, 0f);
    //
    //     foreach (var effect in _active)
    //     {
    //         var streamEffect = effect.Effect.transform.Find("Stream")?.gameObject.GetComponent<ParticleSystem>();
    //
    //         if (streamEffect == null)
    //             continue;
    //
    //         rect = DebugUI.Label(new Vector2(50, rect.y + rect.height),
    //             $"{effect.Effect.name} stream count: {streamEffect.particleCount}", centered: false);
    //     }
    // }

    /// <summary>
    /// Takes the finished effects off their rigidbodies, so that they aren't destroyed together with them. Called every frame, only looks
    /// at the oldest effect unless that one has finished.
    /// </summary>
    public void ReclaimFinished(float time)
    {
        while (_active.TryPeek(out var emission) && time - emission.Timestamp > _lifetime)
        {
            _active.Dequeue();

            // Destroyed together with the body it was attached to, or the scene is being unloaded
            if (emission.Effect == null || _eftEffects == null)
                continue;

            emission.Effect.transform.SetParent(_eftEffects.transform);
            _pool.Add(emission.Effect);
        }
    }

    public void Emit(Rigidbody rigidbody, Vector3 position, Vector3 normal, float scale = 1f)
    {
        var time = Time.time;

        // The per-frame call is missing if gore was off when the game was started and got enabled since
        ReclaimFinished(time);

        ParticleSystem effect;

        if (_pool.Count > 0)
        {
            // Pick a random effect from the pool
            var pick = _pool.Count == 1 ? 0 : Random.Range(0, _pool.Count);
            effect = _pool[pick];
            var last = _pool.Count - 1;
            // Swap the last item to the one we just removed
            _pool[pick] = _pool[last];
            // Pop the last item in the list
            _pool.RemoveAt(last);
        }
        else
        {
            // Suppress effect
            return;
            
            // Steal an active emission
            // var emission = _active.Dequeue();
            // effect = emission.Effect;
        }

        effect.transform.position = position;
        effect.transform.localScale = new Vector3(scale, scale, scale);
        effect.transform.rotation = Quaternion.LookRotation(normal);
        effect.transform.SetParent(rigidbody.transform);
        effect.Play(true);

        _active.Enqueue(new Emission(effect, time));
    }

    private struct Emission(ParticleSystem effect, float timestamp)
    {
        public readonly ParticleSystem Effect = effect;
        public readonly float Timestamp = timestamp;
    }
}

public class BloodSquirtCollisionHandler : MonoBehaviour
{
    public BloodSquirtCollisionHandler(IntPtr pointer) : base(pointer) { }

    private Effects _effects;
    private ParticleSystem _particleSystem;

    public void Start()
    {
        _effects = Singleton<Effects>.Instance;
        _particleSystem = GetComponent<ParticleSystem>();
        Plugin.LogDebug($"Starting gore effects collision handler for {_particleSystem.name}");
    }

    public void OnParticleCollision(GameObject other)
    {
        if (other == null)
            return;

        ParticleCollisions.EmitBleeding(_effects, _particleSystem, other);
    }
}