using System.Collections.Generic;
using UnityEngine;
using Il2CppStringList = Il2CppSystem.Collections.Generic.List<string>;

namespace HollywoodFX.Lighting;

public class MaterialRegistry
{
    // SPT5: keyed by the full entity id, GetInstanceID only returns its lower half
    public readonly HashSet<ulong> SeenMaterials = new();
    public readonly List<Material> DynamicAlpha = new();
    public readonly List<Material> StaticAlpha = new();
    public readonly Dictionary<ulong, Texture> Textures = new();

    private readonly Il2CppStringList _texturePropertyNames = new();
    
    public void Register(ParticleSystem system, bool dynamicAlpha)
    {
        foreach (var renderer in system.GetComponentsInChildren<ParticleSystemRenderer>())
        {
            if (renderer == null || renderer.material == null) continue;

            Register(renderer.material, dynamicAlpha);
        }
    }

    public void SetMipBias(float bias)
    {
        foreach (var texture in Textures.Values)
        {
            texture.mipMapBias = -bias;
        }
    }
    
    private void Register(Material material, bool dynamicAlpha)
    {
        RegisterTextures(material);
        
        if (!material.shader.name.ToLower().Contains("alpha blended lighted")) return;

        var materialId = material.GetEntityId().m_rawData;

        if (!SeenMaterials.Add(materialId))
        {
            return;
        }

        Plugin.LogDebug($"Registering material {material}");
        
        if (dynamicAlpha)
            DynamicAlpha.Add(material);
        else
            StaticAlpha.Add(material);
    }

    private void RegisterTextures(Material material)
    {
        // SPT5: GetTexturePropertyNameIDs is stripped from the game, this variant is still in there
        _texturePropertyNames.Clear();
        material.GetTexturePropertyNames(_texturePropertyNames);

        for (var i = 0; i < _texturePropertyNames.Count; i++)
        {
            var texture = material.GetTexture(_texturePropertyNames[i]);
            
            if (texture == null)
                continue;
            
            var textureId = texture.GetEntityId().m_rawData;

            if (Textures.ContainsKey(textureId))
            {
                continue;
            }
            
            Plugin.LogDebug($"Registering texture {texture}");
            Textures.Add(textureId, texture);
        }
    }
}