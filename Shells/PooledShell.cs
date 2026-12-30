using EFT;
using EFT.AssetsManager;
using UnityEngine;

namespace HollywoodFX.Shells;

/// <summary>
/// One of the game's pooled shell objects. Built the first time the object is ejected and kept until the world is disposed: as long as
/// these references are held, the interop returns the same wrappers for free.
/// </summary>
internal class PooledShell
{
    public readonly AmmoPoolObject Pooled;
    public readonly Shell Shell;
    public readonly Transform Transform;
    public readonly ShellType Type;

    // The slot this shell currently occupies, -1 when it isn't simulated
    public int Slot = -1;

    // Colliders on the shell itself would become part of the carrier's body, so they are switched off while it is simulated
    private readonly Collider[] _colliders;
    private readonly bool[] _colliderStates;

    public PooledShell(AmmoPoolObject pooled, Shell shell, Transform transform, ShellType type, Il2CppSystem.Collections.Generic.List<Collider> buffer)
    {
        Pooled = pooled;
        Shell = shell;
        Transform = transform;
        Type = type;

        pooled.GetComponentsInChildren(true, buffer);

        _colliders = new Collider[buffer.Count];
        _colliderStates = new bool[_colliders.Length];

        for (var i = 0; i < _colliders.Length; i++)
        {
            _colliders[i] = buffer[i];
        }

        buffer.Clear();
    }

    public void DisableColliders()
    {
        for (var i = 0; i < _colliders.Length; i++)
        {
            var collider = _colliders[i];

            _colliderStates[i] = collider.enabled;
            collider.enabled = false;
        }
    }

    public void RestoreColliders()
    {
        for (var i = 0; i < _colliders.Length; i++)
        {
            var collider = _colliders[i];

            // The game can destroy a shell while it is simulated
            if (collider != null)
                collider.enabled = _colliderStates[i];
        }
    }
}
