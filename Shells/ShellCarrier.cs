using System;
using Il2CppInterop.Runtime.Attributes;
using UnityEngine;

namespace HollywoodFX.Shells;

/// <summary>
/// Sits on every carrier body and forwards its collisions.
/// </summary>
internal class ShellCarrier(IntPtr pointer) : MonoBehaviour(pointer)
{
    private ShellSimulation _simulation;
    private int _index;

    // The game's runtime doesn't know the parameter type
    [HideFromIl2Cpp]
    public void Setup(ShellSimulation simulation, int index)
    {
        _simulation = simulation;
        _index = index;
    }

    private void OnCollisionEnter(Collision collision)
    {
        _simulation.OnCollision(_index, collision);
    }
}
