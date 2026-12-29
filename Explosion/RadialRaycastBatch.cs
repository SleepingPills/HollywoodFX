using System;
using System.Runtime.CompilerServices;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;

namespace HollywoodFX.Explosion;

// SPT5: NativeArray<T> is a boxed IL2CPP object here. Its indexer is an IL2CPP call that boxes every element it returns, so the
// commands and results are accessed directly in the native buffers. RaycastCommand (52 bytes) and RaycastHit (48 bytes) have the
// same layout in the interop as in the game.
public unsafe class RadialRaycastBatch : IDisposable
{
    public Vector3 Origin;
    public readonly int RayCount;

    public float Radius => _radius;
    public ReadOnlySpan<Vector3> Directions => _directions;
    // Only valid after Complete() and until Dispose()
    public ReadOnlySpan<RaycastHit> Results => new(_resultsArray.m_Buffer, RayCount);

    private readonly NativeArray<RaycastCommand> _commandsArray;
    private readonly NativeArray<RaycastHit> _resultsArray;
    // The ray distribution is fixed, only the hemisphere signs depend on the normal
    private readonly Vector3[] _directions;
    private int _distributionCount;

    private JobHandle _jobHandle;
    private bool _isDisposed;

    private readonly float _radius;
    private readonly LayerMask _layerMask;
    private readonly int _minCommandsPerJob;
    
    public RadialRaycastBatch(int rayCount, LayerMask layerMask, float radius = 5f, int minCommandsPerJob=128)
    {
        _radius = radius;
        _layerMask = layerMask;
        _minCommandsPerJob = minCommandsPerJob;

        RayCount = Mathf.Max(30, rayCount);
        _directions = new Vector3[RayCount];
        _commandsArray = new NativeArray<RaycastCommand>(RayCount, Allocator.Persistent);
        _resultsArray = new NativeArray<RaycastHit>(RayCount, Allocator.Persistent);
    }
    
    public void ScheduleHemisphere(Vector3 origin, Vector3 normal)
    {
        Origin = origin;
        
        GenerateHemisphereRays(normal);
        Schedule();
    }

    public void ScheduleSphere(Vector3 origin)
    {
        Origin = origin;
        
        GenerateSphereRays();
        Schedule();
    }

    private void Schedule()
    {
        // The buffers can't be written while a previous job still reads them
        _jobHandle.Complete();

        // One call into IL2CPP fills in the physics scene and the query, the loop only changes the direction
        var command = new RaycastCommand(Origin, Vector3.up, new QueryParameters(_layerMask), _radius);
        var commands = (RaycastCommand*)_commandsArray.m_Buffer;

        for (var i = 0; i < RayCount; i++)
        {
            command._direction_k__BackingField = _directions[i];
            commands[i] = command;
        }

        _jobHandle = RaycastCommand.ScheduleBatch(_commandsArray, _resultsArray, _minCommandsPerJob);
    }

    // A ray that hits nothing leaves the collider id at zero. Reading RaycastHit.collider would look up the object for every ray.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsHit(in RaycastHit hit)
    {
        return hit.m_Collider.m_rawData != 0;
    }
    
    public void Complete()
    {
        _jobHandle.Complete();
    }

    public void GenerateSphereRays()
    {
        BuildDistribution(RayCount);
    }
    
    public void GenerateHemisphereRays(Vector3 normal)
    {
        BuildDistribution(RayCount * 2);

        for (var i = 0; i < RayCount; i++)
        {
            ref var direction = ref _directions[i];

            // If the direction is pointing down relative to the up direction, flip it
            if (direction.x * normal.x + direction.y * normal.y + direction.z * normal.z >= 0)
                continue;

            direction.x = -direction.x;
            direction.y = -direction.y;
            direction.z = -direction.z;
        }
    }

    private void BuildDistribution(int totalCount)
    {
        if (_distributionCount == totalCount)
            return;

        for (var i = 0; i < RayCount; i++)
        {
            _directions[i] = GenerateUniformSphereDirection(i, totalCount);
        }

        _distributionCount = totalCount;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector3 GenerateUniformSphereDirection(int index, int totalCount)
    {
        // Use Fibonacci sphere algorithm for uniform distribution
        var theta = 2f * MathF.PI * index / (1f + MathF.Sqrt(5f)); // Golden angle
        var y = 1f - 2f * index / (totalCount - 1f); // Linear spacing in y
        var radius = MathF.Sqrt(1f - y * y);

        var x = radius * MathF.Cos(theta);
        var z = radius * MathF.Sin(theta);

        return new Vector3(x, y, z).normalized;
    }

    // SPT5: there is no finalizer because it would call into Unity from the GC thread. The owner has to call this on the main
    // thread: BlastController.OnDestroy > BlastPool > ConfinedBlast > Confinement.
    public void Dispose()
    {
        if (_isDisposed)
            return;

        _isDisposed = true;

        _jobHandle.Complete();
        _commandsArray.Dispose();
        _resultsArray.Dispose();
    }
}
