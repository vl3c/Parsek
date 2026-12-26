using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Every effective (ERS) Orbiting recording that ends in coast frames and has a live spawned
    /// vessel must have that vessel on the orbit those frames were flown on, however long after
    /// the recording's end it spawned (todo TAIL-SEED-ROTATION-DRIFT-AT-SPAWN; lane SPW-12).
    /// <c>LeafVesselPlacement</c> asks the same of the stored terminal orbit, which is the wrong
    /// judge when a burn followed it. Unloaded vessels keep their on-rails orbit, so any scene
    /// that holds <c>FlightGlobals.Vessels</c> will do. A vessel moved by the player or by a
    /// Parsek <c>TimeJump</c> since its spawn reads off: a lane moves the clock by warp only.
    /// </summary>
    public class SpawnTailPlacementInGameTests
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private const string Tag = "SpawnTailPlacement";

        [InGameTest(Category = "SpawnTailPlacement",
            Description = "Every committed Orbiting recording's live spawned vessel, run back along its orbit, passes within 500 m of the recording's last coast frames (lane SPW-12)")]
        public IEnumerator SpawnedVesselsFlyTheOrbitOfTheirLastRecordedFrames()
        {
            GameScenes scene = HighLogic.LoadedScene;
            if (scene != GameScenes.FLIGHT && scene != GameScenes.SPACECENTER
                && scene != GameScenes.TRACKSTATION)
            {
                InGameAssert.Skip("needs FLIGHT, SPACECENTER or TRACKSTATION (scene=" + scene + ")");
                yield break;
            }
            yield return new WaitForSeconds(1.0f);
            yield return new WaitForEndOfFrame();

            IReadOnlyList<Recording> committed = EffectiveState.ComputeERS();
            double nowUT = Planetarium.GetUniversalTime();
            int compared = 0, ok = 0, absent = 0, noTail = 0;
            var failures = new List<string>();

            for (int i = 0; committed != null && i < committed.Count; i++)
            {
                Recording rec = committed[i];
                if (rec == null || rec.SpawnedVesselPersistentId == 0
                    || rec.TerminalStateValue != TerminalState.Orbiting)
                    continue;

                uint pid = rec.SpawnedVesselPersistentId;
                Vessel live = GhostMapPresence.IsGhostMapVessel(pid)
                    ? null : Parsek.FlightRecorder.FindVesselByPid(pid);
                Orbit orbit = live != null ? live.orbit : null;
                CelestialBody body = orbit?.referenceBody;
                if (body == null)
                {
                    absent++;
                    continue;
                }
                List<TrajectoryPoint> frames = SpawnTailPlacement.TailFrames(rec, body.bodyName);
                if (frames == null)
                {
                    noTail++;
                    continue;
                }

                double worst = 0.0;
                for (int f = 0; f < frames.Count; f++)
                {
                    TrajectoryPoint frame = frames[f];
                    Vector3d world = orbit.getPositionAtUT(frame.ut);
                    double longitude = SpawnTailPlacement.LongitudeAtUT(
                        body.GetLongitude(world), nowUT, frame.ut, body.rotates, body.rotationPeriod);
                    double miss = SpawnTailPlacement.MissMeters(
                        body.GetLatitude(world), longitude, body.GetAltitude(world),
                        frame.latitude, frame.longitude, frame.altitude, body.Radius);
                    // A NaN miss stays: it is no pass.
                    if (!(miss <= worst)) worst = miss;
                }

                compared++;
                string line = SpawnTailPlacement.FormatLine(rec.RecordingId, rec.VesselName, pid,
                    body.bodyName, frames.Count, nowUT - frames[frames.Count - 1].ut, worst);
                ParsekLog.Info(Tag, line);
                if (SpawnTailPlacement.IsOnFlownOrbit(worst)) ok++;
                else failures.Add(line);
            }

            ParsekLog.Info(Tag, SpawnTailPlacement.FormatSummary(
                scene.ToString(), compared, ok, failures.Count, absent, noTail));

            if (failures.Count > 0)
            {
                InGameAssert.Fail(failures.Count.ToString(IC)
                    + " spawned vessel(s) off the orbit their recording flew: "
                    + string.Join(" | ", failures.ToArray()));
                yield break;
            }
            if (compared == 0)
                InGameAssert.Skip("no live spawned vessel of a recording that ends in coast frames (absent="
                    + absent.ToString(IC) + ", noTail=" + noTail.ToString(IC) + ")");
        }
    }
}
