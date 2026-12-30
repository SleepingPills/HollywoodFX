using System;
using System.Collections.Generic;
using System.Reflection;
using EFT.AssetsManager;
using EFT.Interactive;
using SPTushonka.Reflection.Patching;
using UnityEngine;
using Object = UnityEngine.Object;

namespace HollywoodFX.Patches;

internal class PlayerPoolObjectRoleModelPostfixPatch : ModulePatch
{
    private static readonly Dictionary<string, float> DragOverrides = new()
    {
        { "Base HumanLCalf", 1.25f },
        { "Base HumanRCalf", 1.25f },
        { "Base HumanLThigh1", 1.5f },
        { "Base HumanRThigh1", 1.5f },
        { "Base HumanPelvis", 1.75f },
        { "Base HumanSpine2", 1.5f },
        { "Base HumanSpine3", 1.25f },
    };

    private static readonly Dictionary<string, float> MassFactors = new()
    {
        { "Base HumanSpine2", 1.25f },
        { "Base HumanSpine3", 1.5f },
        { "Base HumanHead", 1.5f },
    };


    protected override MethodBase GetTargetMethod()
    {
        return typeof(PlayerPoolObject).GetMethod(nameof(PlayerPoolObject.OnCreatePoolRoleModel));
    }

    [PatchPostfix]
    // ReSharper disable InconsistentNaming
    public static void Postfix(PlayerPoolObject __instance)
    {
        foreach (var spawner in __instance.RigidbodySpawners)
        {
            var name = spawner.name;

            if (Plugin.DebugLoggingEnabled)
                Plugin.LogDebug(
                    $"Adjusting rigidbody spawner: {name}"
                );

            var drag = DragOverrides.GetValueOrDefault(name, 1f);
            var mass = MassFactors.GetValueOrDefault(name, 1f);

            spawner.angularDrag = 0f;
            spawner.drag = drag;
            spawner.mass *= mass;

            var collider = spawner.GetComponent<Collider>();

            if (collider == null)
                continue;

            collider.material.bounciness = 0.75f;
            collider.material.bounceCombine = PhysicsMaterialCombine.Maximum;

            collider.sharedMaterial.bounciness = 0.75f;
            collider.sharedMaterial.bounceCombine = PhysicsMaterialCombine.Maximum;
        }

        foreach (var spawner in __instance.JointSpawners)
        {
            if (Plugin.DebugLoggingEnabled)
                Plugin.LogDebug(
                    $"Adjusting joint spawner: {spawner.name} projection: {spawner.enableProjection} distance: {spawner.projectionDistance} angle: {spawner.projectionAngle}"
                );

            spawner.enableProjection = true;

            // SPT5: the limits are struct properties now, each one is copied, changed and assigned back
            var swing1Limit = spawner.swing1Limit;
            swing1Limit.bounciness = 0.3f;
            spawner.swing1Limit = swing1Limit;

            var swing2Limit = spawner.swing2Limit;
            swing2Limit.bounciness = 0.3f;
            spawner.swing2Limit = swing2Limit;

            var highTwistLimit = spawner.highTwistLimit;
            highTwistLimit.bounciness = 0.3f;
            spawner.highTwistLimit = highTwistLimit;

            var lowTwistLimit = spawner.lowTwistLimit;
            lowTwistLimit.bounciness = 0.3f;
            spawner.lowTwistLimit = lowTwistLimit;

            var swingLimitSpring = spawner.swingLimitSpring;
            swingLimitSpring.spring = 150f;
            swingLimitSpring.damper = 0.3f;
            spawner.swingLimitSpring = swingLimitSpring;

            var twistLimitSpring = spawner.twistLimitSpring;
            twistLimitSpring.spring = 150f;
            twistLimitSpring.damper = 0.3f;
            spawner.twistLimitSpring = twistLimitSpring;
        }
    }
}

internal class RagdollStartPrefixPatch : ModulePatch
{
    // SPT5: converted to the game's delegate type once, shared by all ragdolls and kept referenced here. The game calls it every frame.
    private static Il2CppSystem.Func<bool, float, bool> _checkCorpseIsStill;

    protected override MethodBase GetTargetMethod()
    {
        return typeof(CorpseRagdoll).GetMethod(nameof(CorpseRagdoll.Start));
    }

    [PatchPrefix]
    // ReSharper disable InconsistentNaming
    public static void Prefix(CorpseRagdoll __instance)
    {
        _checkCorpseIsStill ??= new Func<bool, float, bool>(CheckCorpseIsStill);
        __instance._checkCorpseIsStill = _checkCorpseIsStill;
    }

    private static bool CheckCorpseIsStill(bool sleeping, float timePassed)
    {
        return timePassed >= 15f;
    }
}

internal class PlayerRigidbodySleepHierarchyTryPutToSleepPrefixPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return typeof(PlayerRigidbodySleepHierarchy).GetMethod(nameof(PlayerRigidbodySleepHierarchy.TryPutToSleep));
    }

    [PatchPrefix]
    // ReSharper disable InconsistentNaming
    public static bool Prefix(PlayerRigidbodySleepHierarchy __instance, ref bool __result)
    {
        // There's a NRE triggered in CanSleep sometimes when a dead body ragdoll is reactivated and the game tries to put it to sleep again.
        if (__instance.RigidbodySpawner._rigidbody != null) return true;

        __result = true;
        __instance.MustBeSleeping = true;
        return false;
    }
}

internal class RagdollM1PostfixPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return typeof(CorpseRagdoll).GetMethod(nameof(CorpseRagdoll.StopRigidbody));
    }

    [PatchPrefix]
    // ReSharper disable InconsistentNaming
    public static bool Prefix(CorpseRagdoll __instance, Rigidbody rigidbody)
    {
        return rigidbody != null;
    }
}

internal class RagdollStartPostfixPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return typeof(CorpseRagdoll).GetMethod(nameof(CorpseRagdoll.Start));
    }

    [PatchPostfix]
    // ReSharper disable InconsistentNaming
    public static void Postfix(CorpseRagdoll __instance)
    {
        foreach (var spawner in __instance._rigidbodySpawners)
        {
            spawner.Rigidbody.maxDepenetrationVelocity = 1f;
        }
    }
}

internal class AttachWeaponPostfixPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return typeof(CorpseRagdoll).GetMethod(nameof(CorpseRagdoll.AttachWeapon));
    }

    [PatchPostfix]
    private static void Postfix(CorpseRagdoll __instance, Rigidbody weaponRigidbody)
    {
        // SPT5: when the ragdoll is already done (network driven corpses) the game freezes the weapon in place and creates no joint
        if (weaponRigidbody == null || __instance._isPhysicsDone)
            return;

        var component = weaponRigidbody.gameObject.GetComponent<SpringJoint>();
        if (component != null)
        {
            Object.Destroy(component);
            return;
        }

        weaponRigidbody.gameObject.SetActive(false);
    }
}

internal class LootItemIsRigidBodyDonePrefixPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return typeof(LootItem).GetMethod(nameof(LootItem.IsRigidbodyDone));
    }

    [PatchPrefix]
    private static bool Prefix(LootItem __instance, ref bool __result)
    {
        __result = __instance.RigidBody.IsSleeping() || __instance._currentPhysicsTime >= 15f;

        return false;
    }
}