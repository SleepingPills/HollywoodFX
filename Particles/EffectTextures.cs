using System.Collections.Generic;
using UnityEngine;
using Il2CppStringList = Il2CppSystem.Collections.Generic.List<string>;

namespace HollywoodFX.Particles;

/// <summary>
/// Collects the textures used by the effects, so that the mip bias setting can be applied to them.
/// </summary>
public class EffectTextures
{
    // SPT5: keyed by the full entity id, GetInstanceID only returns its lower half
    private readonly HashSet<ulong> _seenMaterials = new();
    private readonly Dictionary<ulong, Texture> _textures = new();

    private readonly Il2CppStringList _texturePropertyNames = new();
    
    public void Register(ParticleSystem system)
    {
        foreach (var renderer in system.GetComponentsInChildren<ParticleSystemRenderer>())
        {
            // Not renderer.material, that clones the material for each renderer
            var material = renderer.sharedMaterial;

            if (material == null) continue;

            Register(material);
        }
    }

    public void SetMipBias(float bias)
    {
        foreach (var texture in _textures.Values)
        {
            texture.mipMapBias = -bias;
        }
    }
    
    private void Register(Material material)
    {
        if (!_seenMaterials.Add(material.GetEntityId().m_rawData)) return;

        RegisterTextures(material);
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

            if (_textures.ContainsKey(textureId))
            {
                continue;
            }
            
            Plugin.LogDebug($"Registering texture {texture}");
            _textures.Add(textureId, texture);
        }
    }
}