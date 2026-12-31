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

    // SPT5: every frame the game tries to put each body part in this list to sleep. Our corpses are only ever stopped by the timer below, so
    // the ragdoll gets an empty list and the loop has nothing to do. This also avoids the NRE the loop runs into when a ragdoll is reactivated
    // after its rigidbodies were removed. The game only reads the list, so all ragdolls can share it. The pooled player keeps its own.
    private static Il2CppSystem.Collections.Generic.List<PlayerRigidbodySleepHierarchy> _emptySleepHierarchy;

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

        _emptySleepHierarchy ??= new Il2CppSystem.Collections.Generic.List<PlayerRigidbodySleepHierarchy>();
        __instance._rigidbodySleepHierarchy = _emptySleepHierarchy;
    }

    private static bool CheckCorpseIsStill(bool sleeping, float timePassed)
    {
        return timePassed >= 15f;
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

/*
 * SPT5: on a Fika client every corpse is an ObservedCorpse. As soon as its ragdoll exists the game stops the simulation (kinematic
 * rigidbodies, no working cycle) and from then on poses the bones from the host's snapshots, so no force applied here has any effect.
 * The three patches below keep the ragdoll simulated locally instead, as it was in 4.1. The corpse may come to rest in a different
 * place than on the host.
 *
 * ObservedCorpse is a game class and only Fika's client code creates one, so none of this runs in single player or on a host.
 */
internal class ObservedCorpseOnRagdollCreatedPrefixPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return typeof(ObservedCorpse).GetMethod(nameof(ObservedCorpse.OnRagdollCreated));
    }

    // The original only creates the snapshot interpolator and takes network authority, which is what stops the ragdoll
    [PatchPrefix]
    public static bool Prefix()
    {
        if (Plugin.DebugLoggingEnabled)
            Plugin.LogDebug("Observed corpse created, keeping its ragdoll simulated locally");

        return false;
    }
}

internal class ObservedCorpseApplyNetPacketPrefixPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return typeof(ObservedCorpse).GetMethod(nameof(ObservedCorpse.ApplyNetPacket));
    }

    // The host's pose packets would take network authority on the first one. Only corpses that are already network driven get them, see
    // ObservedCorpseApplyTransformSyncsPrefixPatch.
    [PatchPrefix]
    // ReSharper disable InconsistentNaming
    public static bool Prefix(ObservedCorpse __instance)
    {
        return __instance._networkAuthority;
    }
}

internal class ObservedCorpseApplyTransformSyncsPrefixPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return typeof(ObservedCorpse).GetMethod(nameof(ObservedCorpse.ApplyTransformSyncs));
    }

    /*
     * The game itself only gets here once the corpse is network driven. The one caller that reaches a locally simulated corpse is Fika,
     * when it spawns a player that was already dead (joining late) and poses the corpse the way the host has it. We weren't around for
     * that death and have nothing to simulate, so the corpse is handed back to the network the way OnRagdollCreated would have done it.
     */
    [PatchPrefix]
    // ReSharper disable InconsistentNaming
    public static void Prefix(ObservedCorpse __instance)
    {
        if (__instance._networkAuthority)
            return;

        if (Plugin.DebugLoggingEnabled)
            Plugin.LogDebug("Observed corpse posed by the host, handing it back to the network");

        __instance.EnsureInterpolator();
        __instance.BeginNetworkAuthority();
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