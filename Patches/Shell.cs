using System.Reflection;
using EFT;
using EFT.Ballistics;
using SPTushonka.Reflection.Patching;
using UnityEngine;

namespace HollywoodFX.Patches;

public class ShellOnBouncePrefixPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return typeof(Shell).GetMethod(nameof(Shell.OnBounce));
    }

    [PatchPrefix]
    // ReSharper disable once InconsistentNaming
    public static bool Prefix(Shell __instance, Collider collider)
    {
        // Only does some debug crap and can be safely ignored
        // base.OnBounce(collider);

        var shells = EFTHardSettings.Instance.Shells;
        var velocitySqrMagnitude = __instance.VelocitySqrMagnitude;

        __instance._rotationVector = 5f * velocitySqrMagnitude * new Vector3(
            shells.ReboundRotationX.Random(true),
            shells.ReboundRotationY.Random(true),
            shells.ReboundRotationZ.Random(true)
        );

        var collisionListener = __instance.CollisionListener;

        if (collisionListener == null)
            return false;

        if (velocitySqrMagnitude < 1.0f)
            return false;

        var component = collider.gameObject.GetComponent<BallisticCollider>();

        var position = __instance.transform.position;
        var material = component != null ? component.GetSurfaceSound(position) : BaseBallistic.ESurfaceSound.Soil;

        collisionListener.InvokeShellCollision(position, material, __instance._caliber);

        return false;
    }
}