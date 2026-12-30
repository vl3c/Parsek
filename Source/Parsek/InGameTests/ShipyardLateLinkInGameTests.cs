using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.InGameTests.Helpers;
using Parsek.Patches;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The two rare ways a ship a base built gets on record (<see cref="ShipyardBuilds"/>, design 4.12),
    /// both on a recorded kerbal's flight that knew neither the ship nor the base: another ship of the
    /// flight, which nobody flies, docks with it, and the kerbal pockets it whole. The base joins the
    /// flight each time. The build itself is noted by hand, so the cells need no mod.
    /// </summary>
    public class ShipyardLateLinkInGameTests
    {
        internal const string Category = "ShipyardLateLinks";
        private const string Tag = "TestRunner";
        // The kerbal's own ship is within a few metres of him, on either side.
        private const double ShipMeters = 60.0, MemberMeters = 75.0, YardMeters = 120.0;
        private const float WaitSeconds = 60f;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "A built ship from outside the flight is absorbed at a dock by a ship of the flight nobody flies: its base joins the flight")]
        public IEnumerator ABuiltShipAbsorbedByABackgroundShipBringsItsBase() => Dock(shipStays: false);

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "The same dock with the built ship as the one that stays")]
        public IEnumerator ABuiltShipThatAbsorbsABackgroundShipBringsItsBase() => Dock(shipStays: true);

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "A kerbal pockets a built ship whole in EVA construction, as stock's PickupPart ends its vessel: its base joins the flight")]
        public IEnumerator ABuiltShipPocketedWholeBringsItsBase()
        {
            var rig = new Rig();
            IEnumerator set = rig.Prepare(VesselType.Debris);
            while (set.MoveNext()) yield return set.Current;
            EVAConstructionModeController panel = EVAConstructionModeController.Instance;
            Vessel kerbal = FlightGlobals.ActiveVessel;
            ProtoCrewMember crew = kerbal.GetVesselCrew()[0];
            string ownTrait = crew.trait;
            try
            {
                // Stock opens the panel for an engineer alone (CanOpenConstructionPanel: RepairSkill).
                SetTrait(crew, kerbal.rootPart, KerbalRoster.engineerTrait);
                yield return null; // stock reads the skill once a frame
                yield return null;
                panel.OpenConstructionPanel();
                InGameAssert.IsTrue(panel.IsOpen, "the construction panel opens, RepairSkill="
                    + kerbal.VesselValues.RepairSkill.value.ToString(IC));
                uint shipPid = rig.Ship.persistentId;
                InGameAssert.IsTrue(EvaConstructionPickupScopePatch.OpenFor(rig.Ship.rootPart), "the pick-up scope opens");
                try
                {
                    rig.Ship.Die();
                }
                finally
                {
                    EvaConstructionPickupScope.Close();
                }
                Recording ship = rig.Tree.Recordings.Values.FirstOrDefault(r => r.VesselPersistentId == shipPid);
                InGameAssert.IsNotNull(ship, "the pocketed ship is on record");
                InGameAssert.AreEqual(TerminalState.Disassembled, ship.TerminalStateValue.GetValueOrDefault(), "its ending");
                rig.CheckLink(rig.Tree.ActiveRecordingId, "pocketed");
            }
            finally
            {
                if (panel != null && panel.IsOpen) panel.ClosePanel();
                SetTrait(crew, kerbal.rootPart, ownTrait);
                rig.Clean();
            }
        }

        private static void SetTrait(ProtoCrewMember crew, Part part, string trait)
        {
            if (crew.trait == trait) return;
            crew.UnregisterExperienceTraits(part);
            KerbalRoster.SetExperienceTrait(crew, trait);
            crew.RegisterExperienceTraits(part);
        }

        private static IEnumerator Dock(bool shipStays)
        {
            var rig = new Rig();
            IEnumerator set = rig.Prepare(VesselType.Probe);
            while (set.MoveNext()) yield return set.Current;
            try
            {
                Vessel member = null;
                IEnumerator spawn = rig.Spawn("member", VesselType.Probe, MemberMeters, v => member = v);
                while (spawn.MoveNext()) yield return spawn.Current;
                rig.AddMember(member);
                yield return new WaitForSeconds(1f);

                Vessel stays = shipStays ? rig.Ship : member, joins = shipStays ? member : rig.Ship;
                uint staysPid = stays.persistentId;
                joins.rootPart.Couple(stays.rootPart);
                BranchPoint dock = null;
                IEnumerator branched = ShipyardBuildInGameTests.Until(
                    () => (dock = rig.Tree.BranchPoints.FirstOrDefault(b => b.Type == BranchPointType.Dock)) != null,
                    "the dock is written into the flight");
                while (branched.MoveNext()) yield return branched.Current;
                InGameAssert.AreEqual(rig.Tree.BackgroundMap[staysPid], dock.ChildRecordingIds[0],
                    "the joined ship is recorded on in the background");
                rig.CheckLink(dock.ChildRecordingIds[0], shipStays ? "docked, stays" : "docked, absorbed");
            }
            finally
            {
                rig.Clean();
            }
        }

        /// <summary>The kerbal's running flight, with a built ship and its base near him, both outside it.</summary>
        private sealed class Rig
        {
            internal Vessel Ship, Yard;
            internal RecordingTree Tree;
            private readonly List<uint> spawned = new List<uint>();

            internal IEnumerator Prepare(VesselType shipType)
            {
                Vessel kerbal = FlightGlobals.ActiveVessel;
                if (kerbal == null || !kerbal.isEVA) InGameAssert.Skip("needs a kerbal on EVA with the focus");
                ShipyardBuildInGameTests.DropRecording();
                IEnumerator spawn = Spawn("yard", VesselType.Station, YardMeters, v => Yard = v);
                while (spawn.MoveNext()) yield return spawn.Current;
                spawn = Spawn("ship", shipType, ShipMeters, v => Ship = v);
                while (spawn.MoveNext()) yield return spawn.Current;
                ParsekFlight.Instance.StartRecording(suppressStartScreenMessage: true);
                IEnumerator started = QuickloadResumeHelpers.WaitForActiveRecording(WaitSeconds);
                while (started.MoveNext()) yield return started.Current;
                Tree = ParsekFlight.Instance.ActiveTreeForSerialization;
                InGameAssert.IsTrue(Tree.Recordings.Count == 1, "the kerbal's flight starts alone");
                // Not to be started: the ship never gets the focus here.
                ShipyardBuilds.Note(new ShipyardBuild
                {
                    ShipPid = Ship.persistentId, ShipGuid = AnchorDetector.TryReadLiveVesselGuid(Ship),
                    YardPid = Yard.persistentId, YardGuid = AnchorDetector.TryReadLiveVesselGuid(Yard),
                    YardName = Yard.vesselName, Mod = "test", UT = Planetarium.GetUniversalTime(), StartTried = true
                });
            }

            internal IEnumerator Spawn(string what, VesselType type, double meters, Action<Vessel> onLive)
            {
                uint pid = GrappleCaptureInGameTest.SpawnSinglePartVessel(JointTurnGhostTests.CorePart,
                    "parsektest-" + what, type, FlightGlobals.ActiveVessel, meters);
                InGameAssert.IsTrue(pid != 0, what + " could be spawned");
                spawned.Add(pid);
                Vessel live = null;
                IEnumerator wait = GrappleCaptureInGameTest.WaitForSpawnedVesselLive(pid, what, v => live = v);
                while (wait.MoveNext()) yield return wait.Current;
                InGameAssert.IsNotNull(live, what + " loads and leaves rails");
                onLive(live);
            }

            /// <summary>The ship as one the flight has left behind: recorded on, flown by nobody.</summary>
            internal void AddMember(Vessel v)
            {
                double ut = Planetarium.GetUniversalTime();
                ConfigNode snapshot = FlightRecorder.TryBackupSnapshot(v);
                var rec = new Recording
                {
                    RecordingId = Guid.NewGuid().ToString("N"), TreeId = Tree.Id, VesselName = v.vesselName,
                    VesselPersistentId = v.persistentId, RecordedVesselGuid = AnchorDetector.TryReadLiveVesselGuid(v),
                    ExplicitStartUT = ut, GhostVisualSnapshot = snapshot, VesselSnapshot = snapshot?.CreateCopy()
                };
                Tree.AddOrReplaceRecording(rec);
                Tree.BackgroundMap[v.persistentId] = rec.RecordingId;
                ParsekFlight.Instance.backgroundRecorder.OnVesselBackgrounded(v.persistentId,
                    initialTrajectoryPoint: BackgroundRecorder.CreateAbsoluteTrajectoryPointFromVessel(
                        v, ut, preferRootPartSurfacePose: true));
            }

            internal void CheckLink(string shipRecordingId, string what)
            {
                BranchPoint build = Tree.BranchPoints.FirstOrDefault(b => b.IsShipyardBuild);
                bool held = Tree.BackgroundMap.TryGetValue(Yard.persistentId, out string baseRec);
                ParsekLog.Info(Tag, "ShipyardLateLink checked, " + what + ": linked=" + (build != null)
                    + " base recorded=" + held + " recordings=" + Tree.Recordings.Count.ToString(IC));
                InGameAssert.IsTrue(build != null && held, what + ": the base joined the flight as the ship's builder");
                InGameAssert.IsTrue(build.ParentRecordingIds.SequenceEqual(new[] { shipRecordingId })
                    && build.ChildRecordingIds.SequenceEqual(new[] { baseRec }), what + ": the link goes from the ship to the base");
            }

            internal void Clean()
            {
                ShipyardBuildInGameTests.DropRecording();
                foreach (uint pid in spawned)
                {
                    Vessel v = FlightRecorder.FindVesselByPid(pid);
                    if (v != null) v.Die();
                }
            }
        }
    }
}
