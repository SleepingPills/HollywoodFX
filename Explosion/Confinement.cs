using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;
using Random = UnityEngine.Random;

namespace HollywoodFX.Explosion;

public struct Cell
{
    public Vector3 Position;
    public int Count;
    public bool Occupied;
}

public struct Sample
{
    public Vector3 Direction;
    public float Magnitude;
}

public class Grid
{
    public readonly List<(int x, int y, int z)> Entries;
    public Vector3 Origin;

    private readonly Cell[,,] _cells;
    private readonly List<Sample> _samples;
    private readonly int _size;
    private readonly int _radius;
    private readonly float _rounding;

    public Grid(float radius, float rounding)
    {
        // Add a bit of buffer around the desired size
        _radius = Mathf.CeilToInt(radius / rounding);
        var size = 2 * _radius + 1;
        var cellCount = size * size * size;

        _samples = new List<Sample>(cellCount);
        Entries = new List<(int x, int y, int z)>(cellCount);
        _cells = new Cell[size, size, size];

        _rounding = rounding;
        _size = size;
    }


    // SPT5: this runs once per ray (thousands per explosion) and every Vector3/Mathf/Bounds operator is a call into IL2CPP,
    // so the math is written out on the fields. The per cell bounds are gone because nothing ever read them.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Add(float x, float y, float z)
    {
        // Need to offset the grid coordinates so that we get rid of -ve vector components and everything is in the +ve quadrant of the grid.
        // Ensure we don't go out of bounds
        var cx = Math.Clamp((int)MathF.Round((x - Origin.x) / _rounding) + _radius, 0, _size - 1);
        var cy = Math.Clamp((int)MathF.Round((y - Origin.y) / _rounding) + _radius, 0, _size - 1);
        var cz = Math.Clamp((int)MathF.Round((z - Origin.z) / _rounding) + _radius, 0, _size - 1);

        ref var cell = ref _cells[cx, cy, cz];

        if (cell.Occupied)
        {
            var t = 1f / (cell.Count + 1);
            cell.Position.x += (x - cell.Position.x) * t;
            cell.Position.y += (y - cell.Position.y) * t;
            cell.Position.z += (z - cell.Position.z) * t;
            cell.Count++;
        }
        else
        {
            cell.Position.x = x;
            cell.Position.y = y;
            cell.Position.z = z;
            cell.Count = 1;
            cell.Occupied = true;
            Entries.Add((cx, cy, cz));
        }
    }

    public void Clear()
    {
        // Clear out all the occupied cells
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var i = 0; i < Entries.Count; i++)
        {
            var coords = Entries[i];
            _cells[coords.x, coords.y, coords.z] = default;
        }

        // Clear out all the entries
        Entries.Clear();
        _samples.Clear();
    }
    
    public List<Sample> Pick(int count=0)
    {
        _samples.Clear();

        if (count >= Entries.Count || count <= 0)
        {
            count = Entries.Count;
        }
        else
        {
            // Partial Fisher-Yates: only shuffle the first 'count' positions
            for (var i = 0; i < count; i++)
            {
                var randomIndex = Random.Range(i, Entries.Count);
                (Entries[i], Entries[randomIndex]) = (Entries[randomIndex], Entries[i]);
            }            
        }
        
        for (var i = 0; i < count; i++)
        {
            var coords = Entries[i];
            ref var cell = ref _cells[coords.x, coords.y, coords.z];

            var ray = cell.Position - Origin;
            _samples.Add(new Sample
            {
                Direction = ray.normalized,
                Magnitude = ray.magnitude,
            });
        }

        // First 'count' elements are now the random sample
        return _samples;
    }
}

public class Confinement : IDisposable
{
    public readonly Grid Confined;

    public Vector3 Normal = Vector3.up;
    public float Proximity = 1f;

    public readonly int ConfinedNorm;
    
    private readonly RadialRaycastBatch _proximityBatch;
    private readonly RadialRaycastBatch _raycastBatch;
    
    public Confinement(LayerMask layerMask, float radius, float spacing)
    {
        Confined = new Grid(radius, 1.5f);

        _proximityBatch = new RadialRaycastBatch(CalculateRayCountForSphere(2f, 0.7f), layerMask, radius);
        _raycastBatch = new RadialRaycastBatch(CalculateRayCountForHemisphere(radius, spacing), layerMask, radius);
        
        Simulate();
        
        ConfinedNorm = Confined.Entries.Count;
        
        Clear();
    }

    public void ScheduleProximity(Vector3 origin)
    {
        _proximityBatch.ScheduleSphere(origin);
    }

    public void CompleteProximity()
    {
        _proximityBatch.Complete();
        
        var origin = _proximityBatch.Origin;
        var candidate = Vector3.zero;

        var directions = _proximityBatch.Directions;
        var results = _proximityBatch.Results;
        var distance = _proximityBatch.Radius;

        for (var i = 0; i < results.Length; i++)
        {
            ref readonly var result = ref results[i];

            if (RadialRaycastBatch.IsHit(in result))
            {
                candidate.x += result.m_Point.x - origin.x;
                candidate.y += result.m_Point.y - origin.y;
                candidate.z += result.m_Point.z - origin.z;
            }
            else
            {
                ref readonly var direction = ref directions[i];
                candidate.x += distance * direction.x;
                candidate.y += distance * direction.y;
                candidate.z += distance * direction.z;
            }
        }
        
        candidate /= _proximityBatch.RayCount;
        
        Proximity = candidate.magnitude;
        
        // Force the normal upright unless it's at a very horizontal angle and there's nothing nearby blocking it
        if (Vector3.Angle(Vector3.up, candidate) <= 60f || Proximity <= 0.5f)
        {
            Normal = Vector3.up;
        }
        else
        {
            Normal = candidate;
            Normal.Normalize();
        }
        
        // ConsoleScreen.Log($"Norm calc ray count: {_proximityBatch.RayCount} offset mag: {Proximity}");
        // DebugGizmos.Line(origin, origin + Normal, expiretime: 30f, color: new Color(0f, 1f, 0f));
    }
    
    public void ScheduleMain(Vector3 origin)
    {
        _raycastBatch.ScheduleHemisphere(origin + 0.05f * Normal, Normal);
    }

    public void CompleteMain()
    {
        _raycastBatch.Complete();

        var origin = _raycastBatch.Origin;

        Confined.Origin = origin;

        var directions = _raycastBatch.Directions;
        var results = _raycastBatch.Results;
        var distance = _raycastBatch.Radius;

        for (var i = 0; i < results.Length; i++)
        {
            ref readonly var result = ref results[i];

            if (RadialRaycastBatch.IsHit(in result))
            {
                Confined.Add(result.m_Point.x, result.m_Point.y, result.m_Point.z);
            }
            else
            {
                ref readonly var direction = ref directions[i];
                Confined.Add(
                    origin.x + distance * direction.x, origin.y + distance * direction.y, origin.z + distance * direction.z
                );
            }
        }
    }

    public void Dispose()
    {
        _proximityBatch.Dispose();
        _raycastBatch.Dispose();
    }

    public void Clear()
    {
        Confined.Clear();
    }

    private void Simulate()
    {
        _raycastBatch.GenerateHemisphereRays(Vector3.up);
        
        var directions = _raycastBatch.Directions;
        var distance = _raycastBatch.Radius;

        for (var i = 0; i < directions.Length; i++)
        {
            ref readonly var direction = ref directions[i];
            Confined.Add(distance * direction.x, distance * direction.y, distance * direction.z);
        }
    }

    private static int CalculateRayCountForHemisphere(float radius, float spacing)
    {
        return CalculateRayCountForSphere(radius, spacing) / 2;
    }

    private static int CalculateRayCountForSphere(float radius, float spacing)
    {
        var sphereArea = 4f * Mathf.PI * radius * radius;
        var areaPerRay = spacing * spacing;
        return Mathf.CeilToInt(sphereArea / areaPerRay);
    }
}