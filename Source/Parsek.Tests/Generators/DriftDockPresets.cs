using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Tests.Generators
{
    /// <summary>
    /// The two presets authored against <c>dkn-drift-dock-lko</c> (UT 355.83: the DKN Tug
    /// drifts onto the DKN Station and docks at about UT 405 with nobody flying; stock keeps
    /// the station, a Ship, and absorbs the tug, a Probe). Both rely on the station being
    /// recorded over that dock and the flight then rewound.
    /// <list type="bullet">
    /// <item><c>resumed-spawn-dock</c> (<c>CI-14-resumed-spawn-docked-rewind</c>): the tug is a
    /// Parsek spawn the player flew on. One committed recording of it whose launch guid is the
    /// ORIGINAL launch's, and the Resume link row that joins the live tug's guid to it.</item>
    /// <item><c>hold-copy-refly</c> (<c>CI-15-refly-hold-from-own-world</c>): a crewless flight
    /// that split before the save's clock, with an open rewind point whose quicksave holds the
    /// host's own three ships.</item>
    /// </list>
    /// </summary>
    internal static class DriftDockPresets
    {
        internal const double HostSaveUT = 355.83153320304433;

        internal const uint StationPid = 2710523000u;
        internal const string StationGuid = "b18c337347d4b0e93238b4945a5f54ef";
        internal const uint TugPid = 2710524000u;
        internal const string TugGuid = "72491b530be9547e384fa412d838b946";
        internal const string TugName = "DKN Tug";
        internal const uint WatcherPid = 2710522000u;

        // The tug's saved ORBIT node, verbatim (epoch = the save's clock).
        private const double TugSma = 699745.7811511183;
        private const double TugEcc = 0.010354146214026444;
        private const double TugInc = 0.08823517196253418;
        private const double TugLpe = 175.47939256815485;
        private const double TugLan = 139.11961554587046;
        private const double TugMna = 1.7774249601229961;
        private const double HostLat = -0.08792470560504867;
        private const double HostLon = -38.347974475418631;
        private const double HostAlt = 101304.94805513578;
        // Ground track per second near this orbit: 360 deg / 1957.6 s less Kerbin's own turn.
        private const double GroundTrackDegPerSecond = 0.1672;

        // ---- resumed-spawn-dock ------------------------------------------------------------

        internal const string ResumedRecordingId = "rsd-resumed-tug";
        internal const string RelayPart = "RelayAntenna100";

        /// <summary>
        /// The resumed recording ends just before the save's clock and starts AFTER the UT the
        /// rewind lands on (the docking flight's start, about UT 358, less the 15 s lead), so
        /// the rewind puts it back into replay and a flight scene entered in time sees it play.
        /// </summary>
        internal const double ResumedStartUT = 345.0;
        internal const double ResumedEndUT = 355.5;

        /// <summary>The launch guid of the tug's ORIGINAL launch, which its recording keeps.</summary>
        internal static string OriginalLaunchGuid =>
            ScenarioWriter.DeriveVesselLaunchGuid(ResumedRecordingId);

        // No spawnedPid, which a commit in flight writes: the rewind strips a ship the save stamps
        // when the recording starts after the landing, and the lane needs the tug held instead.
        internal static RecordingBuilder ResumedTug()
        {
            var b = new RecordingBuilder(TugName)
                .WithRecordingId(ResumedRecordingId)
                .WithVesselPersistentId(TugPid)
                .WithRecordedVesselGuid(OriginalLaunchGuid);
            b.AddPoint(ResumedStartUT, HostLat,
                HostLon - GroundTrackDegPerSecond * (HostSaveUT - ResumedStartUT), HostAlt);
            b.AddOrbitSegment(ResumedStartUT, ResumedEndUT, inc: TugInc, ecc: TugEcc, sma: TugSma,
                lan: TugLan, argPe: TugLpe, mna: TugMna, epoch: HostSaveUT);
            b.WithTerminalState((int)TerminalState.Orbiting);
            b.WithTerminalOrbit("Kerbin", TugSma, TugEcc, TugInc, TugLan, TugLpe, TugMna, HostSaveUT);
            b.WithVesselSnapshot(ResumedTugSnapshot());
            b.WithGhostVisualSnapshot(ResumedTugSnapshot());
            return b;
        }

        // The end snapshot names the LIVE launch, as a commit after a resume writes it. It is a
        // relay satellite, not the live tug's three parts, for one reason: only a recording that
        // can relay registers a ghost CommNet node, and that node is what makes the held tug log
        // covered-by-recording-node (the live tug's own antenna cannot relay).
        private static VesselSnapshotBuilder ResumedTugSnapshot() =>
            VesselSnapshotBuilder.RelaySatellite(TugName, TugPid, relayPart: RelayPart)
                .WithLaunchGuid(TugGuid)
                .AsOrbiting(TugSma, TugEcc, TugInc, lan: TugLan, argPe: TugLpe, mna: TugMna, epoch: HostSaveUT);

        /// <summary>The VESSEL_NAMES node the resume leaves: live guid -> original guid.</summary>
        internal static ConfigNode ResumeLinkNode()
        {
            var node = new ConfigNode(VesselNameStore.NodeName);
            node.AddValue("nextSeq", "1");
            ConfigNode link = node.AddNode(VesselNameStore.LinkNodeName);
            link.AddValue("guid", TugGuid);
            link.AddValue("to", OriginalLaunchGuid);
            link.AddValue("kind", VesselIdentityLinkKind.Resume.ToString());
            return node;
        }

        internal static void PopulateResumedSpawnDock(ScenarioWriter writer)
        {
            writer.AddRecordingAsTree(ResumedTug());
            writer.AddScenarioNode(VesselNameStore.NodeName, ResumeLinkNode());
        }

        /// <summary>
        /// The host has CommNet off; the covered-by-recording-node line needs it on. Throws when
        /// the save does not carry the one key it changes.
        /// </summary>
        internal static string EnableCommNet(string saveText)
        {
            const string off = "EnableCommNet = False";
            int at = saveText.IndexOf(off, StringComparison.Ordinal);
            if (at < 0 || saveText.IndexOf(off, at + 1, StringComparison.Ordinal) >= 0)
                throw new InvalidOperationException("expected exactly one '" + off + "' in the save");
            return saveText.Replace(off, "EnableCommNet = True");
        }

        // ---- hold-copy-refly ---------------------------------------------------------------

        internal const string RewindPointId = "rp_hcr_root";
        internal const string BranchPointId = "bp_hcr_root";
        internal const string RootRecordingId = "hcr-stack-root";
        internal const string UpperRecordingId = "hcr-upper-b";
        internal const string BoosterRecordingId = "hcr-booster-a";
        internal const string SlotVesselNamePrefix = "HCR Slot ";
        internal const int UpperSlotIndex = 0;
        internal const int BoosterSlotIndex = 1;

        /// <summary>
        /// The split, 25 s before the save. It must lie before the UT the plain rewind lands on
        /// (about 342): a rewind point in the player's future cannot be re-flown.
        /// </summary>
        internal const double SplitUT = HostSaveUT - 25.0;

        /// <summary>Mean-anomaly offset of the slot ships from the host's ships: about 14 km
        /// ahead (upper) and behind (booster), outside physics range of them.</summary>
        internal const double SlotMeanAnomalyOffset = 0.02;

        internal static RewindPoint BuildRewindPoint()
        {
            return new RewindPoint
            {
                RewindPointId = RewindPointId,
                BranchPointId = BranchPointId,
                UT = SplitUT,
                QuicksaveFilename = RecordingPaths.BuildRewindPointRelativePath(RewindPointId),
                FocusSlotIndex = UpperSlotIndex,
                SessionProvisional = false,
                CreatingSessionId = null,
                Corrupted = false,
                ChildSlots = new List<ChildSlot>
                {
                    new ChildSlot { SlotIndex = UpperSlotIndex, OriginChildRecordingId = UpperRecordingId, Controllable = true },
                    new ChildSlot { SlotIndex = BoosterSlotIndex, OriginChildRecordingId = BoosterRecordingId, Controllable = true },
                },
                PidSlotMap = new Dictionary<uint, int>
                {
                    [ScenarioWriter.DeriveVesselPersistentId(UpperRecordingId)] = UpperSlotIndex,
                    [ScenarioWriter.DeriveVesselPersistentId(BoosterRecordingId)] = BoosterSlotIndex,
                },
                RootPartPidMap = new Dictionary<uint, int>
                {
                    [ScenarioWriter.DeriveRootPartPersistentId(UpperRecordingId)] = UpperSlotIndex,
                    [ScenarioWriter.DeriveRootPartPersistentId(BoosterRecordingId)] = BoosterSlotIndex,
                },
            };
        }

        internal static void PopulateHoldCopyReFly(ScenarioWriter writer)
        {
            BranchPoint bp = ScenarioWriter.SeparationBranch(BranchPointId, RootRecordingId,
                new[] { UpperRecordingId, BoosterRecordingId }, SplitUT);
            bp.RewindPointId = RewindPointId;
            writer.AddRecordingsAsTree(
                new[]
                {
                    BuildLeg("HCR Stack", RootRecordingId, null, SplitUT - 3.0, SplitUT, MergeState.Immutable),
                    // Both ends are Destroyed before the save's clock, so the tree spawns nothing;
                    // only the booster is open for a Re-Fly.
                    BuildLeg("HCR Upper B", UpperRecordingId, RootRecordingId, SplitUT, SplitUT + 4.0, MergeState.Immutable),
                    BuildLeg("HCR Booster A", BoosterRecordingId, RootRecordingId, SplitUT, SplitUT + 4.0, MergeState.CommittedProvisional),
                },
                branchPoints: new[] { bp });
            writer.AddRewindPoint(BuildRewindPoint());
            writer.RewindSlotVesselNamePrefix = SlotVesselNamePrefix;
            writer.RewindPointWorldAuthor = AuthorReFlyWorld;
        }

        private static RecordingBuilder BuildLeg(
            string name, string id, string parentId, double startUT, double endUT, MergeState mergeState)
        {
            uint pid = ScenarioWriter.DeriveVesselPersistentId(id);
            string guid = ScenarioWriter.DeriveVesselLaunchGuid(id);
            var b = new RecordingBuilder(name)
                .WithRecordingId(id)
                .WithMergeState(mergeState)
                .WithRecordedVesselGuid(guid)
                .WithRecordingGroup("Hold-Copy-ReFly");
            for (double ut = startUT; ut <= endUT + 1e-6; ut += 1.0)
                b.AddPoint(ut, HostLat, HostLon - GroundTrackDegPerSecond * (HostSaveUT - ut), HostAlt);
            if (parentId != null)
                b.WithParentRecordingId(parentId).WithTerminalState((int)TerminalState.Destroyed);
            b.WithVesselSnapshot(VesselSnapshotBuilder.ProbeShip(name, pid).WithLaunchGuid(guid)
                .AsOrbiting(TugSma, TugEcc, TugInc, lan: TugLan, argPe: TugLpe, mna: TugMna, epoch: HostSaveUT));
            return b;
        }

        /// <summary>
        /// The rewind point's world: the two slot ships (clones of the DKN Station, in orbit away
        /// from everything, with part ids of their own), then the host's own ships verbatim. The
        /// tug and the station are what the committed docking flight uses later, so the Re-Fly
        /// holds them; their pid and guid are the ones that flight recorded.
        /// </summary>
        internal static void AuthorReFlyWorld(RewindPointQuicksaveWorld world)
        {
            var ic = CultureInfo.InvariantCulture;
            // The writer copies the donor's clock; a rewind point's save is written at the split.
            world.FlightState.SetValue("UT", SplitUT.ToString("R", ic), true);
            foreach (ConfigNode slot in world.FlightState.GetNodes("VESSEL"))
            {
                uint pid = uint.Parse(slot.GetValue("persistentId"), ic);
                RewindReadbackFixture.GiveClonePartsFreshIdentities(slot, "hcr-slot:" + pid.ToString(ic));
                double sign = pid == ScenarioWriter.DeriveVesselPersistentId(BoosterRecordingId) ? -1.0 : 1.0;
                ConfigNode orbit = slot.GetNode("ORBIT");
                double mna = double.Parse(orbit.GetValue("MNA"), ic) + sign * SlotMeanAnomalyOffset;
                orbit.SetValue("MNA", mna.ToString("R", ic));
            }
            foreach (ConfigNode donor in world.RemovedDonorVessels)
                world.ReadmitDonorVessel(donor);
        }
    }
}
