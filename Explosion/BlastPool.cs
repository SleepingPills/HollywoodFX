using System;
using Il2CppSystems.Effects;
using UnityEngine;

namespace HollywoodFX.Explosion;

// A ring of identical copies. Each emission takes the copy that was used the longest ago.
public class BlastPool<T> : IDisposable where T : IBlast
{
    private readonly T[] _blasts;
    private int _next;

    public BlastPool(Effects eftEffects, GameObject prefab, Func<Effects, GameObject, T> builder, int copyCount)
    {
        _blasts = new T[copyCount];

        for (var i = 0; i < copyCount; i++)
        {
            Plugin.LogDebug($"Instantiating explosion effects prefab {prefab.name} installment {i + 1}");
            // The builder instantiates the prefab itself
            _blasts[i] = builder(eftEffects, prefab);
        }
    }

    public void Emit(Vector3 position, Vector3 normal)
    {
        var blast = _blasts[_next];
        _next = (_next + 1) % _blasts.Length;

        blast.Emit(position, normal);
    }

    public void Dispose()
    {
        foreach (var blast in _blasts)
            (blast as IDisposable)?.Dispose();
    }
}
