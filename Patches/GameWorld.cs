using System.Reflection;
using EFT;
using EFT.Ballistics;
using EFT.CameraControl;
using HollywoodFX.Gore;
using HollywoodFX.Helpers;
using HollywoodFX.Lighting;
using HollywoodFX.Shells;
using SPTushonka.Reflection.Patching;
using UnityEngine;

namespace HollywoodFX.Patches;

public class GameWorldAwakePrefixPatch : ModulePatch
{
    public static bool IsHideout;

    protected override MethodBase GetTargetMethod()
    {
        return typeof(GameWorld).GetMethod(nameof(GameWorld.Awake));
    }

    [PatchPrefix]
    // ReSharper disable once InconsistentNaming
    public static void Prefix(GameWorld __instance)
    {
        IsHideout = __instance is HideoutGameWorld;
        Plugin.LogDebug($"Game world hideout flag: {IsHideout}");

        // SPT5: the game loads its hard settings after the plugins, so the overrides are applied here instead of in Plugin.Load()
        Plugin.ApplyHardSettings();

        // Ahead of the hideout check, the shooting range ejects shells too
        if (Plugin.ShellSimulationEnabled)
            ShellSimulation.Create(__instance);

        if (IsHideout) return;

        HfxSingleton<MaterialRegistry>.Create(new MaterialRegistry());
        HfxSingleton<PlayerDamageRegistry>.Create(new PlayerDamageRegistry());
    }
}

public class GameWorldStartedPostfixPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return typeof(GameWorld).GetMethod(nameof(GameWorld.OnGameStarted));
    }

    [PatchPostfix]
    // ReSharper disable once InconsistentNaming
    public static void Postfix(GameWorld __instance)
    {
        if (GameWorldAwakePrefixPatch.IsHideout)
            return;

        ImpactStatic.LocalPlayer = __instance.MainPlayer;
        Plugin.LogDebug($"Found local player: {__instance.MainPlayer.ProfileId}");

        var locationId = __instance.LocationId.ToLower();

        Plugin.LogDebug($"Location: {locationId}");

        // if (locationId.Contains("factory") || locationId.Contains("laboratory") || locationId.Contains("labyrinth"))
        // {
        //     Plugin.LogDebug("Static lighting location detected, applying static lighting");
        //     StaticMaterialAmbientLighting.AdjustLighting(locationId);
        // }
        // else
        // {
        //     __instance.gameObject.AddComponent<AmbientLightingController>();
        // }

        HfxSingleton<MaterialRegistry>.Instance?.SetMipBias(Plugin.MipBias.Value);
        Plugin.LogDebug($"Updated mipmap bias to {Plugin.MipBias.Value}");
        
        var cam = CameraManager.Instance.Camera;
        
        if (cam == null || cam.GetComponent<ShadowMapCopy>() != null) return;
        
        cam.gameObject.AddComponent<ShadowMapCopy>();
        Plugin.LogDebug("ShadowMapCopy attached to main camera");
    }
}

public class MichelinManPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return typeof(ClientGameWorld).GetMethod(nameof(ClientGameWorld.ShotDelegate));
    }

    [PatchPrefix]
    // ReSharper disable once InconsistentNaming
    public static void Prefix(Shot shotResult)
    {
        var hitCollider = shotResult.HitCollider;

        if (hitCollider == null)
            return;

        var rigidbody = hitCollider.attachedRigidbody;

        if (rigidbody == null)
            return;

        var hitColliderRoot = hitCollider.transform.root;

        if (hitColliderRoot.gameObject.layer != LayersMaskController.PlayerLayer)
            return;

        if (hitColliderRoot == ImpactStatic.LocalPlayer.Transform.Original)
            return;

        var sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        sphere.transform.position = rigidbody.transform.position;
        // sphere.transform.localScale = Vector3.one * 0.2f;
        sphere.transform.parent = rigidbody.transform;
    }
}