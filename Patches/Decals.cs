using System.Collections.Generic;
using System.Reflection;
using SPTushonka.Reflection.Patching;
using UnityEngine;
// ReSharper disable InconsistentNaming

namespace HollywoodFX.Patches;

/*
 * This patch is required because BSG now applies switching between player model LOD levels. Unfortunately decals are tied to renderers which are
 * themselves tied to specific LODs. If a decal is placed on a far away LOD level, it will not be visible up close (and vice versa). So we simply
 * apply decals irrespective of visibility. This will also ensure that dead bodies from firefights far away get covered in blood as appropriate.
 */
class TextureDecalsPainterVisCheckPatch : ModulePatch
{
    // Whether a shader supports decals, by entity id. Reading the shader name allocates a string every time.
    private static readonly Dictionary<ulong, bool> DecalShaders = new();

    protected override MethodBase GetTargetMethod()
    {
        return typeof(TextureDecalsPainter).GetMethod(nameof(TextureDecalsPainter.IsCorrectRenderer));
    }

    [PatchPrefix]
    public static bool Prefix(TextureDecalsPainter __instance, Renderer objRenderer, ref bool __result)
    {
        // objRenderer.isVisible nixed
        
        // SPT5: the game's own check now also rejects missing renderers
        __result = objRenderer != null && objRenderer.enabled && objRenderer.gameObject.activeSelf &&
                   HasDecalShader(objRenderer);
        
        return false;
    }

    // Shaders can get unloaded between raids and their ids reused
    public static void ClearCache()
    {
        DecalShaders.Clear();
    }

    private static bool HasDecalShader(Renderer renderer)
    {
        // The game reads Renderer.material here, which clones it. The painter does that itself before it writes to the material.
        var material = renderer.sharedMaterial;

        if (material == null)
            return false;

        var shader = material.shader;
        var shaderId = shader.GetEntityId().m_rawData;

        if (!DecalShaders.TryGetValue(shaderId, out var isDecalShader))
            DecalShaders[shaderId] = isDecalShader = shader.name.Contains("_Decal");

        return isDecalShader;
    }
}