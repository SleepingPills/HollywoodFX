using EFT;
using EFT.AssetsManager;
using UnityEngine;

namespace HollywoodFX.Shells;

/// <summary>
/// What all the objects of one of the game's shell pools have in common. Measured on the first of them.
/// </summary>
internal class ShellType
{
    private const int AxisCount = 3;

    // Only here to keep the wrapper alive, which makes reading the pool of the other objects free. It also keeps the pool's address, which
    // identifies the type, from being used again. Null when the measurement is for a single object.
    public readonly IAssetPool Pool;

    // To notice an object that isn't like the others in its pool
    public readonly int ChildCount;

    public readonly ECaliber Caliber;

    // False when the object brings its own rigidbody, which can't be nested in a carrier. The game simulates those.
    public readonly bool IsSupported;

    public readonly float Radius;
    public readonly float Height;
    public readonly int Axis;
    public readonly Vector3 Center;

    public ShellType(AmmoPoolObject pooled, Shell shell, Transform transform, int childCount, IAssetPool pool)
    {
        Pool = pool;
        ChildCount = childCount;
        Caliber = shell._caliber;
        IsSupported = pooled.GetComponentsInChildren<Rigidbody>(true).Length == 0;

        if (!TryMeasure(pooled, transform, out var bounds))
        {
            Radius = ShellTuning.DefaultRadius;
            Height = ShellTuning.DefaultHeight;
            Axis = 2;
            Center = Vector3.zero;
            return;
        }

        var size = bounds.size;
        Axis = 0;

        for (var i = 1; i < AxisCount; i++)
        {
            if (size[i] > size[Axis])
                Axis = i;
        }

        var width = Mathf.Max(size[(Axis + 1) % AxisCount], size[(Axis + 2) % AxisCount]);

        Radius = Mathf.Clamp(0.5f * width, ShellTuning.MinRadius, ShellTuning.MaxRadius);
        Height = Mathf.Max(Mathf.Clamp(size[Axis], ShellTuning.MinHeight, ShellTuning.MaxHeight), 2f * Radius);
        Center = bounds.center;
    }

    // The game switches from the full round to the empty shell only after the ejection, so the active state says nothing here. The mesh
    // bounds are used instead of the renderer's because they are valid on inactive objects too.
    private static bool TryMeasure(AmmoPoolObject pooled, Transform root, out Bounds bounds)
    {
        var filters = pooled.GetComponentsInChildren<MeshFilter>(true);
        var shellParts = pooled._shellGameObjects;
        var fullParts = pooled._fullGameObjects;

        var foundShell = false;
        var foundOther = false;
        var foundAny = false;

        var shellBounds = default(Bounds);
        var otherBounds = default(Bounds);
        var anyBounds = default(Bounds);

        for (var i = 0; i < filters.Length; i++)
        {
            var filter = filters[i];
            var mesh = filter.sharedMesh;

            if (mesh == null)
                continue;

            var meshBounds = mesh.bounds;
            var meshTransform = filter.transform;

            Encapsulate(ref anyBounds, ref foundAny, root, meshBounds, meshTransform);

            if (IsPartOf(meshTransform, root, shellParts))
                Encapsulate(ref shellBounds, ref foundShell, root, meshBounds, meshTransform);
            else if (!IsPartOf(meshTransform, root, fullParts))
                Encapsulate(ref otherBounds, ref foundOther, root, meshBounds, meshTransform);
        }

        bounds = foundShell ? shellBounds : foundOther ? otherBounds : anyBounds;
        return foundAny;
    }

    // The lists are filled by name, so they can contain the root as well. That would match every mesh.
    private static bool IsPartOf(Transform candidate, Transform root, Il2CppSystem.Collections.Generic.List<Transform> parts)
    {
        for (var i = 0; i < parts.Count; i++)
        {
            var part = parts[i];

            if (part != null && part != root && candidate.IsChildOf(part))
                return true;
        }

        return false;
    }

    private static void Encapsulate(ref Bounds bounds, ref bool hasBounds, Transform root, Bounds meshBounds, Transform meshTransform)
    {
        for (var i = 0; i < 8; i++)
        {
            var corner = meshBounds.center + Vector3.Scale(
                meshBounds.extents,
                new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f)
            );
            var point = root.InverseTransformPoint(meshTransform.TransformPoint(corner));

            if (hasBounds)
            {
                bounds.Encapsulate(point);
            }
            else
            {
                bounds = new Bounds(point, Vector3.zero);
                hasBounds = true;
            }
        }
    }
}
