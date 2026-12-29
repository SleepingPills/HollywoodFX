using System.IO;
using System.Reflection;
using UnityEngine;

namespace HollywoodFX;

internal static class AssetRegistry
{
    // ReSharper disable once NotAccessedField.Global
    public static AssetBundle AssetBundle;

    public static void LoadBundles()
    {
        var bundleDirectory = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
        
        var assetBundlePath = $"{bundleDirectory}\\hollywoodfx";
        Plugin.LogDebug($"Loading Impacts Bundle: {assetBundlePath}");
        AssetBundle = AssetBundle.LoadFromFile(assetBundlePath);

        if (AssetBundle == null)
            Plugin.LogSource.LogError($"Failed to load the asset bundle: {assetBundlePath}. The 'hollywoodfx' asset bundle must sit next to the dll and be built with Unity 6000.5.7f1.");
        else
            Plugin.LogDebug($"Loaded Impacts Bundle: {assetBundlePath}");
    }
}