using System.Reflection;
using EFT;
using EFT.AssetsManager;
using HollywoodFX.Helpers;
using HollywoodFX.Shells;
using SPTushonka.Reflection.Patching;
using UnityEngine;

namespace HollywoodFX.Patches;

// Every ejection ends up here: regular shots, jams, misfires and underbarrel launchers
public class AmmoPoolObjectEnablePhysicsPrefixPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return typeof(AmmoPoolObject).GetMethod(nameof(AmmoPoolObject.EnablePhysics));
    }

    [PatchPrefix]
    // ReSharper disable once InconsistentNaming
    private static bool Prefix(AmmoPoolObject __instance, Vector3 force, Vector3 torque, Vector3 parentForce, Vector3 weaponForward)
    {
        var simulation = HfxSingleton<ShellSimulation>.Instance;

        return simulation == null || !simulation.TryEject(__instance, force, torque, parentForce, weaponForward);
    }
}

/*
 * The callers of EnablePhysics start a countdown of one second right after it, which would send the shell back to the pool. That code is
 * inlined into them, so the countdown is stopped on its first tick instead. This runs once per ejected shell.
 */
public class AmmoPoolObjectUpdatePrefixPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return typeof(AmmoPoolObject).GetMethod(nameof(AmmoPoolObject.Update));
    }

    [PatchPrefix]
    // ReSharper disable once InconsistentNaming
    private static bool Prefix(AmmoPoolObject __instance)
    {
        var simulation = HfxSingleton<ShellSimulation>.Instance;

        // Shells left to the game need their countdown
        if (simulation == null || !simulation.IsSimulated(__instance))
            return true;

        __instance.enabled = false;
        return false;
    }
}

// The game returns its shells to the pool in this method and may destroy the pools afterwards, so they have to be detached before it runs
public class GameWorldDisposeShellsPrefixPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return typeof(GameWorld).GetMethod(nameof(GameWorld.Dispose));
    }

    [PatchPrefix]
    // ReSharper disable once InconsistentNaming
    private static void Prefix(GameWorld __instance)
    {
        ShellSimulation.Dispose(__instance);
    }
}

// The game steps physics in this method, once per frame. Runs after it, so that shells which came to rest in this step are seen right away.
public class PhysicsSimulationUpdatePostfixPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return typeof(PhysicsExtensions.Simulation).GetMethod(nameof(PhysicsExtensions.Simulation.Update));
    }

    [PatchPostfix]
    private static void Postfix()
    {
        ShellSimulation.SettleActive();
    }
}
