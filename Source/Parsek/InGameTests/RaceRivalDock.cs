using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;
using Parsek.TestCommands;

namespace Parsek.InGameTests
{
    /// <summary>
    /// A rival's looped ship docking with a station that a flight of his left, seen from the player's own ship near both
    /// (multiplayer, lanes RACE-46, RACE-47, RACE-49 to RACE-51). The ship of a supply route is over at its last dock, as in
    /// its owner's game, and the recordings of one launch follow one another. Like <see cref="RaceRivalBeside"/> it only
    /// watches what the running race draws.
    /// </summary>
    public class RaceRivalDock
    {
        internal const string PictureLabel = "rival-dock";

        /// <summary>The two are watched from here on; the picture is taken then too, with a gap between them.</summary>
        private const double FromMeters = 100.0;
        private const double DockedMeters = 1.0;
        private const double DockedSeconds = 4.0;
        private const double PlayerNearMeters = 2000.0;

        /// <summary>No ship comes in faster to a station, no lander faster to a base over its last 100 m: a longer way between two
        /// frames is a jump. One step on an orbit of Kerbin is 40 m.</summary>
        private const double MaxClosingSpeed = 20.0;
        private const double MaxLandingSpeed = 60.0;
        private const double MaxOffMeters = 1.0;

        [InGameTest(Category = "RaceRivalDock", Scene = GameScenes.FLIGHT,
            Description = "In a running race, a rival's looped ship that comes in to a station of his, both within 2 km of the player's own ship: from 100 m on both are drawn in every frame until the launch is over, the gap closes without a jump, and docked the two stay in one place")]
        public IEnumerator LoopedShipDocksWithItsStation()
        {
            RaceTestContext.RequireSession();
            ParsekFlightRivalLane lane = ParsekFlight.Instance != null ? ParsekFlight.Instance.RivalLane : null;
            InGameAssert.IsTrue(lane != null && !lane.IsStopped, "The rival lane of the running race runs");

            int ship = -1, station = -1;
            Vector3d gap = Vector3d.zero;
            for (float giveUp = Time.realtimeSinceStartup + 90f; Time.realtimeSinceStartup < giveUp;)
            {
                yield return new WaitForEndOfFrame();
                if (TryFind(lane, out ship, out station) && TryGap(lane, ship, station, out gap, out _) && gap.magnitude <= FromMeters)
                    break;
                ship = -1;
            }
            if (ship < 0)
            {
                InGameAssert.Skip("Needs a rival's looped ship within 100 m of its station, near the active vessel");
                yield break;
            }

            string shipId = lane.Flights[ship].Header.RecordingId, stationId = lane.Flights[station].Header.RecordingId, firstId = shipId;
            RivalFlightHeader launch = lane.Flights[ship].Header;
            double from = gap.magnitude, last = from, lastUT = Planetarium.GetUniversalTime(), jump = 0.0, docked = 0.0, away = double.NaN, dockedUT = double.NaN;
            int frames = 0, blank = 0, handovers = 0;
            double overUT = lane.Flights[ship].EndUT;
            double mostSpeed = RivalLeftover.StandsOnGround(lane.Flights[station].Header) ? MaxLandingSpeed : MaxClosingSpeed;
            FlightCamera camera = FlightCamera.fetch;
            float fov = camera.FieldOfView;
            bool pictured = false;
            try
            {
                camera.SetFoV(40f);
                camera.SetDistanceImmediate(30f);
                for (float giveUp = Time.realtimeSinceStartup + 60f; Time.realtimeSinceStartup < giveUp
                    && !(Planetarium.GetUniversalTime() - dockedUT >= DockedSeconds);)
                {
                    if (!pictured)
                        Aim(camera, lane, ship, station);
                    yield return new WaitForEndOfFrame();
                    if (Planetarium.GetUniversalTime() >= overUT)
                    {
                        // The next recording of the same launch goes on where this one ends, and until it is drawn this one still
                        // is: a frame with neither counts as blank below. After the last the ship is gone.
                        if (TryFind(lane, out int next, out int at) && lane.Flights[next].EndUT > overUT)
                        {
                            ship = next;
                            station = at;
                            shipId = lane.Flights[next].Header.RecordingId;
                            stationId = lane.Flights[station].Header.RecordingId;
                            overUT = lane.Flights[next].EndUT;
                            handovers++;
                        }
                        else if (!GoesOn(lane, launch, overUT))
                            break;
                    }
                    if (!Is(lane, ship, shipId) || !Is(lane, station, stationId))
                        TryFind(lane, out ship, out station);
                    if (!TryGap(lane, ship, station, out gap, out Vector3d toStation))
                    {
                        blank++;
                        continue;
                    }
                    // The camera takes a few frames to come around. Of a ship that was docked already the lane takes its own.
                    if (!pictured && from > DockedMeters && frames >= 5)
                    {
                        Picture();
                        pictured = true;
                    }
                    double ut = Planetarium.GetUniversalTime(), apart = gap.magnitude;
                    jump = Math.Max(jump, Math.Abs(apart - last) - mostSpeed * (ut - lastUT));
                    last = apart;
                    lastUT = ut;
                    frames++;
                    if (double.IsNaN(dockedUT) && apart <= DockedMeters)
                        dockedUT = ut;
                    if (!double.IsNaN(dockedUT))
                    {
                        docked = Math.Max(docked, apart);
                        away = toStation.magnitude;
                    }
                }
            }
            finally
            {
                camera.SetFoV(fov);
            }

            string report = string.Format(CultureInfo.InvariantCulture,
                "ship={0} station={1} from={2:F0} docked={3:F2} frames={4} handovers={9} blank={5} jump={6:F2} own={7} away={8:F0}",
                firstId, stationId, from, double.IsNaN(dockedUT) ? last : docked, frames, blank, Math.Max(0.0, jump),
                FlightGlobals.ActiveVessel.persistentId, away, handovers);
            ParsekLog.Info("TestRunner", "RaceRivalDock measured: " + report);
            InGameAssert.IsFalse(lane.IsStopped, "The lane must not stop");
            InGameAssert.IsTrue(frames >= 20, "Enough frames, " + report);
            InGameAssert.AreEqual(0, blank, "Both are drawn in every frame, " + report);
            InGameAssert.IsFalse(double.IsNaN(dockedUT), "The ship reaches the station, " + report);
            InGameAssert.IsTrue(jump <= MaxOffMeters, "The gap closes without a jump, " + report);
            InGameAssert.IsTrue(docked <= DockedMeters, "Docked they stay in one place, " + report);
            InGameAssert.IsTrue(away > 10.0 && away < PlayerNearMeters, "The station is not at the player's own ship, " + report);
            ParsekLog.Info("TestRunner", "RaceRivalDock OK: " + report);
        }

        private static bool Is(ParsekFlightRivalLane lane, int slot, string recordingId)
        {
            return slot >= 0 && slot < lane.Flights.Count && lane.Flights[slot].Header.RecordingId == recordingId;
        }

        /// <summary>Whether another recording of the same looped mission begins where one ended.</summary>
        private static bool GoesOn(ParsekFlightRivalLane lane, RivalFlightHeader launch, double overUT)
        {
            for (int i = 0; i < lane.Flights.Count; i++)
            {
                RivalFlight flight = lane.Flights[i];
                if (flight.CopyOf != null && flight.Header.PlayerId == launch.PlayerId && flight.Header.TreeId == launch.TreeId
                    && !flight.Header.IsDebris && Math.Abs(flight.StartUT - overUT) <= SeamCarry.MaxGapSeconds && flight.EndUT > overUT)
                    return true;
            }
            return false;
        }

        /// <summary>The looped ship and the craft left in orbit that stand nearest to one another.</summary>
        private static bool TryFind(ParsekFlightRivalLane lane, out int ship, out int station)
        {
            ship = station = -1;
            double best = PlayerNearMeters, ut = Planetarium.GetUniversalTime();
            IReadOnlyList<RivalFlight> flights = lane.Flights;
            for (int i = 0; i < flights.Count; i++)
                for (int j = 0; flights[i].CopyOf != null && j < flights.Count; j++)
                    if (flights[j].CopyOf == null && flights[j].IsLeftoverAt(ut) && TryGap(lane, i, j, out Vector3d gap, out Vector3d toStation)
                        && gap.magnitude < best && toStation.magnitude < PlayerNearMeters)
                    {
                        ship = i;
                        station = j;
                        best = gap.magnitude;
                    }
            return ship >= 0;
        }

        /// <summary>From the station to the ship and from the player's ship to the station, as the frame that was just rendered shows them.</summary>
        private static bool TryGap(ParsekFlightRivalLane lane, int ship, int station, out Vector3d gap, out Vector3d toStation)
        {
            gap = toStation = Vector3d.zero;
            Vessel active = FlightGlobals.ActiveVessel;
            if (active == null || !TryPlace(lane, ship, out Vector3d shipAt) || !TryPlace(lane, station, out Vector3d stationAt))
                return false;
            gap = shipAt - stationAt;
            toStation = stationAt - (Vector3d)active.transform.position;
            return true;
        }

        private static bool TryPlace(ParsekFlightRivalLane lane, int slot, out Vector3d at)
        {
            at = Vector3d.zero;
            if (slot < 0 || !lane.Engine.TryGetGhostState(slot, out GhostPlaybackState state) || state.ghost == null || !state.ghost.activeInHierarchy)
                return false;
            at = state.ghost.transform.position;
            return true;
        }

        // Past the player's ship to the middle between the two: FlightCamera turns by its reference frame, heading, then pitch.
        private static void Aim(FlightCamera camera, ParsekFlightRivalLane lane, int ship, int station)
        {
            if (!TryGap(lane, ship, station, out Vector3d gap, out Vector3d toStation))
                return;
            Vector3 way = Quaternion.Inverse(camera.getReferenceFrame()) * ((Vector3)(toStation + gap * 0.5)).normalized;
            camera.camHdg = Mathf.Atan2(way.x, way.z);
            camera.camPitch = -Mathf.Asin(Mathf.Clamp(way.y, -1f, 1f));
        }

        // Where the harness looks for the pictures of a run (ParsekTestCommandAddon.CaptureScreenshot).
        private static void Picture()
        {
            string folder = Path.Combine(KSPUtil.ApplicationRootPath, TestCommandCaptureScreenshot.ScreenshotsDirName);
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, TestCommandCaptureScreenshot.FileNameFor(PictureLabel));
            File.Delete(path);
            ScreenCapture.CaptureScreenshot(path);
        }
    }
}
