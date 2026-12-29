using System;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;
using Il2CppSystems.Effects;
using UnityEngine;
using UnityEngine.Bindings;

namespace HollywoodFX.Gore;

/*
 * SPT5: the game doesn't use particle collisions, so the C# side of ParticleSystem.collision is stripped from the build, and
 * ParticleSystem.GetCollisionEvents needs a list of a struct type the game's runtime doesn't know. The engine functions behind both
 * still exist, so they are called directly. All of this is main thread only, like the Unity API it replaces.
 */
internal static unsafe class ParticleCollisions
{
    private const int BufferCapacity = 64;

    private static readonly delegate* unmanaged[Cdecl]<IntPtr*, byte> GetEnabled =
        (delegate* unmanaged[Cdecl]<IntPtr*, byte>)Resolve("UnityEngine.ParticleSystem/CollisionModule::get_enabled");

    private static readonly delegate* unmanaged[Cdecl]<IntPtr, IntPtr, MarshalledArray*, int> GetCollisionEvents =
        (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, MarshalledArray*, int>)Resolve(
            "UnityEngine.ParticleSystemExtensionsImpl::GetCollisionEvents_Injected"
        );

    private static readonly CollisionEvent* Buffer = (CollisionEvent*)NativeMemory.AllocZeroed(BufferCapacity, (nuint)sizeof(CollisionEvent));

    public static bool IsEnabled(ParticleSystem particleSystem)
    {
        if (GetEnabled == null || GetCollisionEvents == null)
            return false;

        // The engine side takes a pointer to the CollisionModule struct, whose only field is the reference to the particle system
        var module = particleSystem.Pointer;
        return GetEnabled(&module) != 0;
    }

    public static void EmitBleeding(Effects effects, ParticleSystem particleSystem, GameObject other)
    {
        // An empty list with a fixed capacity. The engine swaps in its own memory if there are more events than that.
        var events = new MarshalledArray
        {
            data = (IntPtr)Buffer,
            size = 0,
            capacity = BufferCapacity,
            dataOwner = MarshalledArray.DataOwner.PinnedBuffer
        };

        var count = GetCollisionEvents(particleSystem.m_CachedPtr, other.m_CachedPtr, &events);

        var isNativeOwned = events.dataOwner == MarshalledArray.DataOwner.NativeOwnedMemory;
        var isTemporary = events.dataOwner is MarshalledArray.DataOwner.TempAllocated or MarshalledArray.DataOwner.TempAllocatedCleanupRequired;

        try
        {
            if (events.data == IntPtr.Zero)
                return;

            // Native owned memory is a handle, its first field points to the data
            var data = isNativeOwned ? *(CollisionEvent**)events.data : (CollisionEvent*)events.data;
            count = Math.Min(count, events.size);

            for (var i = 0; i < count; i++)
            {
                effects.EmitBleeding(data[i].Intersection, data[i].Normal);
            }
        }
        finally
        {
            if (isNativeOwned || isTemporary)
                events.Free();
        }
    }

    private static IntPtr Resolve(string name)
    {
        var pointer = IL2CPP.il2cpp_resolve_icall(name);

        if (pointer == IntPtr.Zero)
            Plugin.LogSource.LogError($"Engine function {name} not found, blood squirts won't leave decals on surfaces");

        return pointer;
    }

    // Same layout as UnityEngine.ParticleCollisionEvent
    [StructLayout(LayoutKind.Sequential)]
    private struct CollisionEvent
    {
        public Vector3 Intersection;
        public Vector3 Normal;
        public Vector3 Velocity;
        public ulong ColliderEntityId;
    }
}
