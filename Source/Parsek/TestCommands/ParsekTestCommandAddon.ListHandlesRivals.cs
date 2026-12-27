using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek.TestCommands
{
    /// <summary>
    /// The live read behind <c>ListHandles kind=rivals</c> (multiplayer T-20). Read-only: the rivals from
    /// this PC's own files, the ghosts from the flight scene's rival lane as its last frame left them.
    /// </summary>
    public partial class ParsekTestCommandAddon
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static RivalsReading GatherRivalsReading()
        {
            var reading = new RivalsReading { Rivals = new List<RivalRow>(), Ghosts = new List<RivalGhostRow>() };
            RaceRuntime race = RaceRuntime.Current;
            if (race == null)
                return reading;
            reading.RaceRuns = true;
            foreach (RivalStandingVerdict verdict in race.ReadRivals())
                reading.Rivals.Add(new RivalRow
                {
                    PlayerId = verdict.PlayerId,
                    SiteSlot = verdict.Shared?.Look.SiteSlot ?? verdict.Manifest?.SiteSlot ?? -1,
                    Look = verdict.Shared?.Look.Look ?? verdict.Manifest?.Look ?? -1,
                    AppliedSeq = verdict.AppliedSeq,
                    Recordings = verdict.Shared?.Recordings.Count ?? 0,
                    FilesDone = verdict.FilesDone,
                    FilesTotal = verdict.FilesTotal,
                });

            ParsekFlight flight = ParsekFlight.Instance;
            ParsekFlightRivalLane lane = flight != null ? flight.RivalLane : null;
            if (lane == null)
                return reading;
            reading.LaneExists = true;
            reading.LaneStopped = lane.IsStopped;
            IReadOnlyList<RivalFlight> flights = lane.Flights;
            for (int slot = 0; slot < flights.Count; slot++)
            {
                if (!lane.Engine.TryGetGhostState(slot, out GhostPlaybackState state))
                    continue;
                RivalGhostRow row = ReadRivalGhost(flights[slot], state, lane.VerdictOf(slot), flight.GhostCommNet);
                ReadRivalIcon(lane.Map.PidOf(flights[slot]), ref row);
                reading.Ghosts.Add(row);
            }
            return reading;
        }

        /// <summary>By the pose the icon placement asks for, whatever the distance.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ReadRivalIcon(uint mapVesselPid, ref RivalGhostRow row)
        {
            if (mapVesselPid == 0u
                || !GhostMapVessels.TryGetForeignPose(mapVesselPid, Planetarium.GetUniversalTime(), out ForeignGhostPose pose)
                || pose.Kind != GhostIconPoseKind.Recorded && pose.Kind != GhostIconPoseKind.Tail)
                return;
            row.IconBodyName = pose.Body.bodyName;
            row.IconAltitude = pose.BodyRelative.magnitude - pose.Body.Radius;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static RivalGhostRow ReadRivalGhost(
            RivalFlight flight, GhostPlaybackState state, RivalLaneVerdict verdict, GhostCommNetManager commNet)
        {
            var row = new RivalGhostRow
            {
                PlayerId = flight.Header.PlayerId,
                RecordingId = flight.Header.RecordingId + (flight.CopyOf != null ? RivalFlight.CopySuffix : ""),
                BodyName = state.lastInterpolatedBodyName,
                Altitude = state.lastInterpolatedAltitude,
                Verdict = RivalLaneFrame.Token(verdict),
                InCommNet = commNet != null && commNet.TryGetRegisteredNode(flight.RecordingId, out _),
            };
            if (state.ghost == null)
                return row;
            row.HasMesh = true;
            foreach (Collider collider in state.ghost.GetComponentsInChildren<Collider>(true))
                if (collider.enabled)
                    row.Colliders++;
            Vector3 place = state.ghost.transform.position;
            if (FlightGlobals.ActiveVessel != null)
                row.FromShip = (FlightGlobals.ActiveVessel.transform.position - place).magnitude;
            row.IsVessel = state.ghost.GetComponentInChildren<Vessel>(true) != null
                || FlightGlobals.Vessels.Exists(v => v != null
                    && !GhostMapPresence.IsGhostMapVessel(v.persistentId)
                    && (v.transform.position - place).sqrMagnitude < 1e-4f);
            return row;
        }
    }
}
