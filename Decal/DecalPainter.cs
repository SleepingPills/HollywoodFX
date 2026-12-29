using DeferredDecals;
using EFT.Ballistics;
using Il2CppSystem.Collections.Generic;
using UnityEngine;

namespace HollywoodFX.Decal;

public class DecalPainter
{
    private readonly DeferredDecalRenderer _renderer;

    private readonly Dictionary<Material, DeferredDecalRenderer.ManagedMesh> _meshesDict;
    private readonly Dictionary<Camera, DeferredDecalRenderer.CameraData> _cameras;
    
    public DecalPainter(DeferredDecalRenderer renderer)
    {
        _renderer = renderer;
        _meshesDict = _renderer._meshesDict;
        _cameras = _renderer._cameras;
    }

    public void DrawDecal(
        DeferredDecalRenderer.SingleDecal decal,
        Vector3 position,
        Vector3 normal,
        BallisticCollider hitCollider,
        float projectorHeight=0.1f)
    {
        if (!_meshesDict.ContainsKey(decal.DecalMaterial))
        {
            foreach (var keyValuePair in _cameras)
                keyValuePair.Value.IsStaticBufferDirty = true;
            _renderer.CreateDecalMesh(decal);
        }
        _renderer.AddCubeToMesh(position, normal, _meshesDict[decal.DecalMaterial], decal, projectorHeight);
    }
}