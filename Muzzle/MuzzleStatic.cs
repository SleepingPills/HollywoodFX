using System.Collections.Generic;
using EFT;
using EFT.InventoryLogic;
using UnityEngine;

namespace HollywoodFX.Muzzle;

internal class CurrentShot
{
    public bool Handled = true;

    public Ammo Ammo;
    public bool Silenced;
}

internal class MuzzleState
{
    public Transform Fireport;
    public readonly List<MuzzleJet> Jets = [];
    public readonly List<MuzzleFume> Smokes = [];
    public MuzzleSmoke[] Trails;
    public Weapon Weapon;
    public IPlayer Player;
    
    public float Time;
    public float TimeSmokeEmitted = 0f;
    public float TimeSmokeThreshold = 0.25f;
}

internal class MuzzleStatic
{
    public readonly CurrentShot CurrentShot = new();
    // SPT5: keyed by the raw 64 bit entity id. In Unity 6 GetInstanceID() only returns its lower half.
    private readonly Dictionary<ulong, MuzzleState> _muzzleStates = new();

    public bool TryGetMuzzleState(MuzzleManager manager, out MuzzleState state)
    {
        var managerId = manager.GetEntityId().m_rawData;
        return _muzzleStates.TryGetValue(managerId, out state);
    }

    public void UpdateCurrentShot(Ammo ammo, bool silenced)
    {
        CurrentShot.Handled = false;
        CurrentShot.Ammo = ammo;
        CurrentShot.Silenced = silenced;
    }

    public MuzzleState UpdateMuzzleState(MuzzleManager manager, Weapon weapon, IPlayer player)
    {
        // Grab the fireport of the current weapon
        Transform fireport = null;

        var children = manager.Hierarchy.GetComponentsInChildren<Transform>();
        for (var i = 0; i < children.Length; i++)
        {
            var child = children[i];

            if (child.name == "fireport")
                fireport = child;
        }

        if (fireport == null)
            return null;

        var fireportDir = -1 * fireport.up;

        var fumes = manager._muzzleFumes;

        if (fumes == null)
            return null;

        var managerId = manager.GetEntityId().m_rawData;

        // Get or create the muzzle state entry for this manager
        if (!_muzzleStates.TryGetValue(managerId, out var state))
        {
            _muzzleStates[managerId] = state = new MuzzleState();
            state.Time = Time.unscaledTime;
        }

        // It seems like the smoke emitters are the best way to determine the actual muzzle opening as the fireport doesn't take silencers into account
        const float fwdAngle = 25f;
        var candidateAngle = 10f;

        state.Smokes.Clear();

        for (var i = 0; i < fumes.Length; i++)
        {
            var fume = fumes[i];

            var angle = Vector3.Angle(fireportDir, -1 * fume.transform.up);

            // Add the non-forward fume components
            if (angle > fwdAngle)
            {
                state.Smokes.Add(fume);
            }

            if (angle > candidateAngle)
                continue;

            fireport = fume.transform;
            candidateAngle = angle;
        }

        state.Fireport = fireport;
        state.Weapon = weapon;
        state.Player = player;

        // Update the jets
        state.Jets.Clear();

        // 4.1 called this field __muzzleJets, its _muzzleJets was the GameObject[] now behind the MuzzleJets property
        var jets = manager._muzzleJets;

        if (jets != null)
        {
            for (var i = 0; i < jets.Length; i++)
            {
                var jet = jets[i];
                var jetDir = -1 * jet.transform.up;
                var jetAngle = Vector3.Angle(jetDir, fireportDir);

                if (jetAngle > 20)
                    state.Jets.Add(jet);
            }
        }

        // Update the smokes (copied into a managed array, so that the shots don't have to go through the interop to index it)
        state.Trails = manager._muzzleSmokes;

        return state;
    }
}