using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    // A looped or supply ship at a station whose port the player has turned since the recording: near the port it is
    // drawn on the port as it stands now (StationDockPort). Every place that draws or reads such a ship comes through
    // the two methods here, with the station's pose it is about to put the recorded offset on.
    internal sealed partial class ParsekFlightGhostPositioner
    {
        // The port each ship leaves, null included, until the committed recordings change.
        private readonly Dictionary<(string ship, string station), StationDockPort> leftPorts =
            new Dictionary<(string ship, string station), StationDockPort>();
        private int leftPortsVersion = int.MinValue;

        /// <summary>Moves the station's pose with its port for a ship at <paramref name="offset"/> from the station's
        /// root, by its distance from the port and by <paramref name="liveWeight"/>. Untouched when nothing was turned.</summary>
        private void TurnWithPort(
            uint stationPid, string stationGuid, StationDockPort port, Vector3d offset, double liveWeight,
            ref Vector3d stationPos, ref Quaternion stationRot)
        {
            if (port == null || !(liveWeight > 0.0)
                || !TryReadPort(stationPid, stationGuid, port, out Vector3 recordedPos, out Quaternion recordedRot,
                    out Vector3 livePos, out Quaternion liveRot))
                return;
            bool turned = StationPortTurn.IsTurned(recordedPos, recordedRot, livePos, liveRot);
            double weight = turned ? liveWeight * port.WeightAt(offset, recordedPos) : 0.0;
            if (weight > 0.0)
            {
                port.LastTurn = StationPortTurn.WayRound(recordedRot, liveRot, port.LastTurn);
                StationPortTurn.Apply(recordedPos, livePos, port.LastTurn, weight, ref stationPos, ref stationRot);
            }
            if (turned == port.TurnLogged || (turned && !(weight > 0.0)))
                return;
            port.TurnLogged = turned;
            var ic = CultureInfo.InvariantCulture;
            ParsekLog.Info(LoopStationAnchor.Tag, "station port " + (turned ? "turned since the recording" : "back where it was recorded")
                + ": port pid=" + port.PartPid.ToString(ic) + " station pid=" + stationPid.ToString(ic)
                + " moved=" + (livePos - recordedPos).magnitude.ToString("F2", ic) + "m"
                + " turned=" + TrajectoryMath.ComputeQuaternionAngleDegrees(recordedRot, liveRot).ToString("F1", ic) + "deg"
                + " weight=" + weight.ToString("F2", ic) + " (the ship is drawn on the port as it stands)");
        }

        /// <summary><see cref="TurnWithPort"/> for a ship that leaves <paramref name="station"/>: only on a loop or
        /// route whose ship is at that very station on this launch. A plain replay keeps to its recording, whose docked
        /// pair stands beside it. A loop that starts at the undock is asked about that instant, so every piece of the
        /// ship gets the same answer.</summary>
        private void TurnWithLeftPort(
            string recordingId, Recording station, List<TrackSection> sections, int sectionIndex, double targetUT, double liveWeight,
            ref Vector3d worldPos, ref Quaternion worldRotation)
        {
            if (station == null || !(liveWeight > 0.0))
                return;
            StationDockPort port = LeftPortOf(recordingId, station);
            if (port == null
                || !LoopStationAnchor.TryInterpolateRelativeOffset(
                    sections[sectionIndex].frames, targetUT, out Vector3d offset, out _)
                || VisitsLiveStation(recordingId, station, port.LeftUT) != true)
                return;
            TurnWithPort(station.VesselPersistentId, station.RecordedVesselGuid, port, offset, liveWeight,
                ref worldPos, ref worldRotation);
        }

        private StationDockPort LeftPortOf(string recordingId, Recording station)
        {
            recordingId = ShipRowId.Recorded(recordingId);
            if (leftPortsVersion != RecordingStore.StateVersion)
            {
                leftPorts.Clear();
                leftPortsVersion = RecordingStore.StateVersion;
            }
            var key = (recordingId, station.RecordingId);
            if (leftPorts.TryGetValue(key, out StationDockPort port))
                return port;
            if (TryFindRelativeAnchorFocusTree(recordingId, out RecordingTree tree))
                port = StationLeavePort.Find(tree, recordingId, station);
            leftPorts[key] = port;
            return port;
        }

        /// <summary>Where the port was on the station's root in the recording, and where it is on the live station:
        /// the parts' transforms while it is loaded, its saved parts otherwise (both from the root part, which is the
        /// vessel's transform; decompiled <c>Part.UpdateOrgPosAndRot</c>, <c>ProtoPartSnapshot</c>, KSP 1.12.5: a servo
        /// and a turned port write <c>orgPos</c> before they are saved).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private bool TryReadPort(
            uint stationPid, string stationGuid, StationDockPort port,
            out Vector3 recordedPos, out Quaternion recordedRot, out Vector3 livePos, out Quaternion liveRot)
        {
            recordedPos = livePos = Vector3.zero;
            recordedRot = liveRot = Quaternion.identity;
            if (port.PartPid == 0u)
                return false;
            LiveStationIdentity station = StationIdentityFor(stationPid, stationGuid);
            Vessel v = LiveStationVessels.Find(station, out LiveStationMatch match, out _);
            if (v == null)
                return false;
            // Docked into a bigger ship the station is measured from the part that was its root, as it was recorded.
            uint dockedRoot = match == LiveStationMatch.Part ? station.DockedRootPartUId : 0u;
            if (v.loaded)
            {
                Part rootPart = dockedRoot == 0u ? v.rootPart : LiveStationVessels.PartOf(v, dockedRoot);
                if (rootPart == null || !port.TryRecordedPose(rootPart.persistentId, out recordedPos, out recordedRot))
                    return false;
                int at = LoadedPortIndex(port, v.parts);
                if (at < 0)
                    return false;
                Transform root = rootPart.partTransform, part = v.parts[at].partTransform;
                livePos = root.InverseTransformPoint(part.position);
                liveRot = Quaternion.Inverse(root.rotation) * part.rotation;
                return true;
            }
            ProtoVessel saved = v.protoVessel;
            List<ProtoPartSnapshot> parts = saved?.protoPartSnapshots;
            int savedRoot = dockedRoot == 0u ? saved?.rootIndex ?? -1 : LiveStationVessels.IndexOfPart(parts, dockedRoot);
            if (parts == null || savedRoot < 0 || savedRoot >= parts.Count
                || !port.TryRecordedPose(parts[savedRoot].persistentId, out recordedPos, out recordedRot))
                return false;
            int index = SavedPortIndex(port, parts);
            if (index < 0)
                return false;
            livePos = parts[index].position;
            liveRot = parts[index].rotation;
            if (dockedRoot != 0u)
                LiveStationVessels.OnPart(parts[savedRoot].position, parts[savedRoot].rotation, ref livePos, ref liveRot);
            return true;
        }

        private static int LoadedPortIndex(StationDockPort port, List<Part> parts)
        {
            int hint = port.LiveIndexHint;
            if (hint >= 0 && hint < parts.Count && parts[hint] != null && port.IsPort(parts[hint].persistentId))
                return hint;
            for (int i = 0; i < parts.Count; i++)
                if (parts[i] != null && port.IsPort(parts[i].persistentId))
                    return port.LiveIndexHint = i;
            return -1;
        }

        private static int SavedPortIndex(StationDockPort port, List<ProtoPartSnapshot> parts)
        {
            int hint = port.LiveIndexHint;
            if (hint >= 0 && hint < parts.Count && port.IsPort(parts[hint].persistentId))
                return hint;
            for (int i = 0; i < parts.Count; i++)
                if (port.IsPort(parts[i].persistentId))
                    return port.LiveIndexHint = i;
            return -1;
        }
    }
}
