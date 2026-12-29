using System.Reflection;
using EFT;
using EFT.AssetsManager;
using SPTushonka.Reflection.Patching;

namespace HollywoodFX.Patches;

// SPT5: AmmoPoolObject.StartAutoDestroyCountDown is inlined everywhere, so a patch on it never runs. The four methods that
// eject a shell and start its countdown are patched instead.
internal static class EjectedShell
{
    public static void Apply(AmmoPoolObject shell)
    {
        shell.c = Plugin.MiscShellLifetime.Value;
        shell.Shell.transform.localScale *= Plugin.MiscShellSize.Value;
    }
}

// Regular shots and manual extraction, one or all chambers
public class AmmoPoolObjectAutoDestroyPostfixPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return typeof(Firearms).GetMethod(nameof(Firearms.SpawnExtractingCartridge));
    }

    [PatchPostfix]
    // ReSharper disable once InconsistentNaming
    private static void Postfix(AmmoPoolObject __result)
    {
        if (__result == null)
            return;

        EjectedShell.Apply(__result);
    }
}

// Underbarrel launchers
public class AmmoPoolObjectAutoDestroyUnderbarrelPostfixPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return typeof(Player.FirearmController.UnderbarrelContainer).GetMethod(
            nameof(Player.FirearmController.UnderbarrelContainer.SpawnExtractingCartridge)
        );
    }

    [PatchPostfix]
    // ReSharper disable once InconsistentNaming
    private static void Postfix(AmmoPoolObject __result)
    {
        if (__result == null)
            return;

        EjectedShell.Apply(__result);
    }
}

// Shells cleared out of a jammed weapon
public class AmmoPoolObjectAutoDestroyJamPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return typeof(Firearms).GetMethod(nameof(Firearms.SpawnShellAfterJam));
    }

    [PatchPrefix]
    // ReSharper disable InconsistentNaming
    private static void Prefix(Firearms __instance, int chamberNumber, out AmmoPoolObject __state)
    {
        __state = GetShellInPort(__instance, chamberNumber);
    }

    [PatchPostfix]
    private static void Postfix(Firearms __instance, int chamberNumber, AmmoPoolObject __state)
    {
        // The shell is only taken out of the port when it was actually ejected
        if (__state == null || GetShellInPort(__instance, chamberNumber) != null)
            return;

        EjectedShell.Apply(__state);
    }

    private static AmmoPoolObject GetShellInPort(Firearms firearms, int chamberNumber)
    {
        var shells = firearms._shellsInShellPort;
        return shells != null && chamberNumber < shells.Length ? shells[chamberNumber] : null;
    }
}

// Misfired cartridges, ejected by a coroutine
public class AmmoPoolObjectAutoDestroyMisfirePatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return typeof(Firearms._SpawnMisfiredCartridge_d__74).GetMethod(nameof(Firearms._SpawnMisfiredCartridge_d__74.MoveNext));
    }

    [PatchPrefix]
    // ReSharper disable InconsistentNaming
    private static void Prefix(Firearms._SpawnMisfiredCartridge_d__74 __instance, out AmmoPoolObject __state)
    {
        // The first step only takes the cartridge out of the port, the second one ejects it and clears the field
        __state = __instance.__1__state == 1 ? __instance._shell_5__2 : null;
    }

    [PatchPostfix]
    private static void Postfix(AmmoPoolObject __state)
    {
        if (__state == null)
            return;

        EjectedShell.Apply(__state);
    }
}
