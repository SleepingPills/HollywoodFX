using System.Reflection;
using HollywoodFX.Gore.Blood;
using HollywoodFX.Helpers;
using HollywoodFX.Shells;
using SPTushonka.Reflection.Patching;
using UnityEngine;

namespace HollywoodFX.Patches;

/*
 * The mod's per-frame work. The application object calls this method once per frame, in the menu as well and whether or not there is any
 * physics to step. An Update method on a component of ours would allocate on every call, a patch on a static method doesn't.
 *
 * Runs after the physics step, so that shells which came to rest in it are seen right away. Everything called from here has to cost next
 * to nothing when its feature is off or there is no raid.
 */
public class FrameTickPostfixPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return typeof(PhysicsExtensions.Simulation).GetMethod(nameof(PhysicsExtensions.Simulation.Update));
    }

    [PatchPostfix]
    private static void Postfix()
    {
        ShellSimulation.SettleActive();

        // Checked here so that not even the time is asked for when there is no blood in the air
        var bloodEffects = HfxSingleton<BloodEffects>.Instance;

        if (bloodEffects is { IsActive: true })
            bloodEffects.Tick(Time.deltaTime);
    }
}
