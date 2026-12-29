using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// A rival's ship near the player's own, as the running race draws it (multiplayer, lanes RACE-36 and RACE-37). The
    /// cells of <see cref="RaceRivalLane"/> drive a lane of their own with a rival they make up; this one only watches.
    /// </summary>
    public class RaceRivalBeside
    {
        private const double NearMeters = 2000.0;
        private const double WatchSeconds = 5.0;

        /// <summary>A flight that ends this soon is watched past its end: what it leaves must be where it was.</summary>
        private const double EndAheadSeconds = 40.0;
        private const double PastEndSeconds = 3.0;

        /// <summary>One physics step on an orbit of Kerbin is 40 m: a ghost drawn a step late or early shows here at once.</summary>
        private const double MaxOffMeters = 1.0;

        [InGameTest(Category = "RaceRivalBeside", Scene = GameScenes.FLIGHT,
            Description = "In a running race, a rival's ship within 2 km of the player's own: it is drawn in every frame of five seconds, and over the end of its flight, or the end of a pause before the next piece of it, when that is near, and its place seen from the player's ship changes by a straight drift, with no jump over a metre between two frames")]
        public IEnumerator ShipBesideOursFliesSmoothly()
        {
            RaceTestContext.RequireSession();
            ParsekFlightRivalLane lane = ParsekFlight.Instance != null ? ParsekFlight.Instance.RivalLane : null;
            InGameAssert.IsTrue(lane != null && !lane.IsStopped, "The rival lane of the running race runs");

            int slot = -1;
            for (float giveUp = Time.realtimeSinceStartup + 10f; slot < 0 && Time.realtimeSinceStartup < giveUp;)
            {
                yield return new WaitForEndOfFrame();
                slot = Nearest(lane);
            }
            if (slot < 0)
            {
                InGameAssert.Skip("Needs a rival's ship within 2 km of the active vessel");
                yield break;
            }

            RivalFlight flight = lane.Flights[slot];
            double begin = Planetarium.GetUniversalTime();
            // In a pause (RivalPauses) its own end is over, and the next piece takes its ghost over at the end of the pause.
            double end = flight.FlightEndUT > begin ? flight.FlightEndUT : flight.EndUT;
            double ahead = end - begin;
            bool overEnd = ahead > 0.0 && ahead < EndAheadSeconds;
            double stop = overEnd ? end + PastEndSeconds : begin + WatchSeconds;
            int next = NextPiece(lane, flight);
            bool goesOnInNext = false;
            var seen = new List<KeyValuePair<double, Vector3d>>();
            int blank = 0;
            while (Planetarium.GetUniversalTime() < stop)
            {
                if (TryOffset(lane, slot, out Vector3d offset))
                    seen.Add(new KeyValuePair<double, Vector3d>(Planetarium.GetUniversalTime(), offset));
                else if (next >= 0 && Planetarium.GetUniversalTime() >= end && TryOffset(lane, next, out offset))
                {
                    seen.Add(new KeyValuePair<double, Vector3d>(Planetarium.GetUniversalTime(), offset));
                    goesOnInNext = true;
                }
                else
                    blank++;
                yield return new WaitForEndOfFrame();
            }

            InGameAssert.IsFalse(lane.IsStopped, "The lane must not stop");
            InGameAssert.IsTrue(seen.Count >= 20, "Enough frames, got " + seen.Count);
            KeyValuePair<double, Vector3d> first = seen[0], last = seen[seen.Count - 1];
            Vector3d drift = (last.Value - first.Value) / (last.Key - first.Key);
            double jump = 0.0, swing = 0.0;
            for (int i = 1; i < seen.Count; i++)
            {
                jump = Math.Max(jump, (seen[i].Value - seen[i - 1].Value - drift * (seen[i].Key - seen[i - 1].Key)).magnitude);
                swing = Math.Max(swing, (seen[i].Value - first.Value - drift * (seen[i].Key - first.Key)).magnitude);
            }
            string report = string.Format(CultureInfo.InvariantCulture,
                "rec={0} away={1:F0} frames={2} blank={3} jump={4:F2} swing={5:F2} drift={6:F2} overEnd={7} next={8}",
                flight.Header.RecordingId, first.Value.magnitude, seen.Count, blank, jump, swing, drift.magnitude, overEnd ? "true" : "false",
                goesOnInNext ? lane.Flights[next].Header.RecordingId : "none");
            ParsekLog.Info("TestRunner", "RaceRivalBeside measured: " + report);
            InGameAssert.AreEqual(0, blank, "It is drawn in every frame, " + report);
            InGameAssert.IsTrue(jump <= MaxOffMeters, "It does not jump, " + report);
            InGameAssert.IsTrue(swing <= MaxOffMeters, "It does not swing, " + report);
            ParsekLog.Info("TestRunner", "RaceRivalBeside OK: " + report);
        }

        /// <summary>The piece of the same flight that begins where this one is drawn to; -1 for none.</summary>
        private static int NextPiece(ParsekFlightRivalLane lane, RivalFlight flight)
        {
            RivalFlightHeader header = flight.Header;
            for (int i = 0; i < lane.Flights.Count && !string.IsNullOrEmpty(header.ChainId); i++)
            {
                RivalFlight other = lane.Flights[i];
                if (other.CopyOf == null && other.Header.PlayerId == header.PlayerId && other.Header.TreeId == header.TreeId && other.Header.ChainId == header.ChainId
                    && other.Header.ChainBranch == header.ChainBranch && other.Header.ChainIndex > header.ChainIndex && Math.Abs(other.StartUT - flight.EndUT) <= SeamCarry.MaxGapSeconds)
                    return i;
            }
            return -1;
        }

        private static int Nearest(ParsekFlightRivalLane lane)
        {
            int nearest = -1;
            double best = NearMeters;
            for (int i = 0; i < lane.Flights.Count; i++)
                if (TryOffset(lane, i, out Vector3d offset) && offset.magnitude < best)
                {
                    nearest = i;
                    best = offset.magnitude;
                }
            return nearest;
        }

        /// <summary>From the player's ship to the drawn ghost, as the frame that was just rendered shows both.</summary>
        private static bool TryOffset(ParsekFlightRivalLane lane, int slot, out Vector3d offset)
        {
            offset = Vector3d.zero;
            Vessel active = FlightGlobals.ActiveVessel;
            if (active == null || !lane.Engine.TryGetGhostState(slot, out GhostPlaybackState state)
                || state.ghost == null || !state.ghost.activeInHierarchy)
                return false;
            offset = (Vector3d)state.ghost.transform.position - active.transform.position;
            return true;
        }
    }
}
