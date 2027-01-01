using System;
using System.Collections.Generic;

namespace Parsek.Logistics
{
    /// <summary>
    /// The stays the transport's line was in without a recorded dock: the flight, or the part of
    /// it flown after the player came back to the ship, began already docked. No connection window
    /// covers them, yet what the docked pair made there may be the other vessel's (a base with
    /// drills, a station with a refinery), so none of it counts as the ship's mining.
    ///
    /// <para>Told leg by leg, because docking and undocking always start a new recording:
    /// an EVA, a boarding, another ship's undock, a look at another ship or an optimizer cut all
    /// split the stay, and only the leg the undock ends has its start-docked proof bound. Two
    /// signs, either is enough. An undock on the line: the legs before it held the vessel that
    /// parted, back to the first one; where that one begins with a recorded dock the connection
    /// windows judge the stay (<see cref="OpenDockStays"/>), where it is a launch the vessel is the
    /// ship's own. A start-docked proof, bound or not: the recorder saw the leg begin docked. A
    /// station with more than one ship docked to it leaves no proof, and a ship that leaves through
    /// a decoupler leaves no undock. What neither tells stays counted.</para>
    /// </summary>
    internal static partial class RouteAnalysisEngine
    {
        /// <summary>
        /// The times the ship was docked, for what its drills and refineries made meanwhile: the
        /// cargo windows and the stays no dock was recorded for. Pure.
        /// </summary>
        private static List<RouteConnectionWindow> DockedTimes(
            RecordingTree tree, HashSet<string> carrierLine, List<PerWindowManifests> built)
        {
            List<RouteConnectionWindow> times = ConnectionWindowsOf(built);
            times.AddRange(StartDockedStays(tree, carrierLine, built));
            return times;
        }

        private static List<RouteConnectionWindow> StartDockedStays(
            RecordingTree tree, HashSet<string> carrierLine, List<PerWindowManifests> built)
            => StartDockedStays(tree, carrierLine,
                built.Count > 0 ? built[built.Count - 1].Window?.TransportPartPersistentIds : null);

        /// <summary>
        /// One window per leg of <paramref name="carrierLine"/> that was docked, whole except where
        /// a half with no command part left in the middle of it (that undock starts no new
        /// recording). <paramref name="transportParts"/> are the ship's parts at the last dock: a
        /// payload docked to the ship and still aboard there is the ship's own, and so is a rock it
        /// lets go. Pure.
        /// </summary>
        private static List<RouteConnectionWindow> StartDockedStays(
            RecordingTree tree, HashSet<string> carrierLine, List<uint> transportParts)
        {
            var legs = new List<Recording>();
            foreach (string id in carrierLine)
            {
                if (tree.Recordings.TryGetValue(id, out Recording rec) && rec != null)
                    legs.Add(rec);
            }
            legs.Sort((a, b) => a.StartUT != b.StartUT ? a.StartUT.CompareTo(b.StartUT) : a.EndUT.CompareTo(b.EndUT));
            var entries = new BranchPoint[legs.Count];
            for (int i = 0; i < legs.Count; i++)
                entries[i] = EntryOf(tree, legs[i]);

            var dockedUntil = new double[legs.Count];
            for (int i = 0; i < legs.Count; i++)
            {
                dockedUntil[i] = double.NegativeInfinity;
                RouteOriginProof proof = legs[i].RouteOriginProof;
                if ((proof != null && !IsPairAboard(proof.StartDockedPair, transportParts))
                    || (i > 0 && dockedUntil[i - 1] >= legs[i - 1].EndUT && KeepsTheStay(entries[i])))
                    dockedUntil[i] = EndOfStayInLeg(tree, legs[i]);
            }

            for (int i = 1; i < legs.Count; i++)
            {
                if (entries[i]?.Type != BranchPointType.Undock)
                    continue;
                ConfigNode parted = PartedVessel(tree, entries[i], carrierLine);
                if (VesselSnapshotOps.IsSpaceObjectOnlySnapshot(parted, out _))
                    continue;
                int first = i - 1;
                while (first > 0 && HeldBefore(entries[first], legs[first - 1], parted))
                    first--;
                if (entries[first]?.Type == BranchPointType.Dock || IsLaunch(legs[first]))
                    continue;
                for (int leg = first; leg < i; leg++)
                    dockedUntil[leg] = legs[leg].EndUT;
            }

            var stays = new List<RouteConnectionWindow>();
            for (int i = 0; i < legs.Count; i++)
            {
                if (dockedUntil[i] > legs[i].StartUT)
                    stays.Add(new RouteConnectionWindow
                    {
                        WindowId = legs[i].RecordingId, DockUT = legs[i].StartUT, UndockUT = dockedUntil[i],
                    });
            }
            return stays;
        }

        /// <summary>
        /// The recording a flight's origin is read from: the tree root, which holds the launch site or
        /// the proof of the depot it started docked to; <paramref name="fallback"/> when the tree has
        /// no root. A root that was still docked to its depot when it was saved holds the pair but no
        /// origin: then the recording of the same stay whose undock bound that pair
        /// (<see cref="RouteSplitStay.FindPairAtStartOfStay"/>). The analysis, the build and the
        /// labels all ask here. Pure.
        /// </summary>
        internal static Recording ResolveOriginRecording(RecordingTree tree, Recording fallback)
        {
            if (tree?.Recordings == null || string.IsNullOrEmpty(tree.RootRecordingId)
                || !tree.Recordings.TryGetValue(tree.RootRecordingId, out Recording root) || root == null)
                return fallback;
            StartDockedSeamPair pair = root.RouteOriginProof?.StartDockedPair;
            if (pair == null || IsKscOriginRecording(root) || HasDockedOriginProof(root))
                return root;
            HashSet<string> path = null;
            foreach (KeyValuePair<string, Recording> kv in tree.Recordings)
            {
                Recording rec = kv.Value;
                if (ReferenceEquals(rec, root) || !HasDockedOriginProof(rec)
                    || !RouteSplitStay.IsSamePair(pair, rec.RouteOriginProof.StartDockedPair, withParts: false))
                    continue;
                path = path ?? CollectSourcePathRecordingIds(tree);
                if (path != null && path.Contains(kv.Key) && RouteSplitStay.IsOneStay(tree, root, rec))
                    return rec;
            }
            return root;
        }

        // The branch point a leg began at; null for the flight's first leg and for a chain piece.
        private static BranchPoint EntryOf(RecordingTree tree, Recording leg)
        {
            return string.IsNullOrEmpty(leg.ParentBranchPointId)
                ? RouteHarvestAnalysis.FindBranchPointByChild(tree, leg.RecordingId)
                : tree.BranchPoints?.Find(
                    b => b != null && string.Equals(b.Id, leg.ParentBranchPointId, StringComparison.Ordinal));
        }

        // A leg with no proof of its own (a ship left in the background, a cut piece) goes on with
        // the stay of the leg before it where nothing but a kerbal came or went.
        private static bool KeepsTheStay(BranchPoint entry)
            => entry == null || entry.Type == BranchPointType.EVA || entry.Type == BranchPointType.Board;

        /// <summary>
        /// Whether the vessel that later parted was already docked in the leg before
        /// <paramref name="entry"/>. Nothing joins at any other branch point, so there it was; at a
        /// dock, and over the time the player was away, it was when that leg holds its root part
        /// (not any part: a ship leaves a tank behind). A leg with no part list cannot be ruled
        /// out. With no snapshot of the vessel that parted nothing tells: the walk goes on over the time
        /// away and stops at a dock, whose own connection window covers the stay from there.
        /// </summary>
        private static bool HeldBefore(BranchPoint entry, Recording before, ConfigNode parted)
        {
            if (entry == null || (entry.Type != BranchPointType.Dock
                    && entry.Type != BranchPointType.VesselSwitchContinuation))
                return true;
            uint root = RootPartDecouple.ReadSnapshotRootPartPid(parted);
            if (root == 0u)
                return entry.Type != BranchPointType.Dock;
            List<uint> parts = VesselSnapshotOps.CollectPartPersistentIds(
                before.GhostVisualSnapshot ?? before.VesselSnapshot);
            return parts.Count == 0 || parts.Contains(root);
        }

        // What a launched ship carries is its own, docked to it or not.
        private static bool IsLaunch(Recording leg)
            => IsKscOriginRecording(leg)
                || string.Equals(leg.StartSituation, "Prelaunch", StringComparison.OrdinalIgnoreCase);

        // The vessel an undock let go of: the child that is not on the transport's line.
        private static ConfigNode PartedVessel(RecordingTree tree, BranchPoint undock, HashSet<string> carrierLine)
        {
            for (int i = 0; undock.ChildRecordingIds != null && i < undock.ChildRecordingIds.Count; i++)
            {
                string id = undock.ChildRecordingIds[i];
                if (id != null && !carrierLine.Contains(id)
                    && tree.Recordings.TryGetValue(id, out Recording child) && child != null)
                    return child.GhostVisualSnapshot ?? child.VesselSnapshot;
            }
            return null;
        }

        /// <summary>
        /// True when both halves of a docked pair are on the ship at its last dock: one whole, and
        /// of the other at least a part (it may have dropped a stage). A half with no part list
        /// reads false: it cannot be told. Pure.
        /// </summary>
        private static bool IsPairAboard(StartDockedSeamPair pair, List<uint> transportParts)
        {
            List<uint> a = pair?.HalfA?.PartPersistentIds;
            List<uint> b = pair?.HalfB?.PartPersistentIds;
            if (a == null || a.Count == 0 || b == null || b.Count == 0 || transportParts == null)
                return false;
            var ship = new HashSet<uint>(transportParts);
            return (ship.IsSupersetOf(a) && ship.Overlaps(b)) || (ship.IsSupersetOf(b) && ship.Overlaps(a));
        }

        // The undock of a half with no command part cuts no recording; its own recording says when.
        // Of several the last one counts: nothing tells which of them the ship was docked to.
        private static double EndOfStayInLeg(RecordingTree tree, Recording leg)
        {
            double end = double.NegativeInfinity;
            RecordingTree whole = tree.WithUndockedHalves;
            foreach (Recording half in whole.Recordings.Values)
            {
                if (half != null && half.UndockedHalf && half.StartUT > end
                    && EntryOf(whole, half)?.ParentRecordingIds?.Contains(leg.RecordingId) == true)
                    end = half.StartUT;
            }
            return double.IsNegativeInfinity(end) ? leg.EndUT : Math.Min(end, leg.EndUT);
        }
    }
}
