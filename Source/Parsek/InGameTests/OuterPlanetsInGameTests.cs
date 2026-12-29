using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The <c>outer-planets</c> preset's recordings: which body each one orbits and the numbers it
    /// was authored with. The fixture (<c>Source/Parsek.Tests/Generators/OuterPlanetsFixture.cs</c>)
    /// builds the recordings from this table and the in-game cells below read it back.
    ///
    /// <para><b>Offline numbers, NEVER READ FROM A RUNNING GAME.</b> <see cref="Entry.OfflineRadius"/>
    /// and <see cref="Entry.SemiMajorAxis"/> need the mod's config: they were written before Outer
    /// Planets Mod was ever installed on a harness copy. The first cell compares them with the live
    /// bodies and prints the live values, so a wrong one fails by name with its replacement. No other
    /// body fact (gravity, rotation, SOI, atmosphere) is needed offline.</para>
    /// </summary>
    internal static class OuterPlanetsReplayPreset
    {
        internal struct Entry
        {
            internal string RecordingId;
            internal string VesselName;
            internal string BodyName;
            /// <summary>The body it must orbit in game; null = the star.</summary>
            internal string ParentName;
            /// <summary>Metres. NEEDS THE MOD'S CONFIG (see the class comment).</summary>
            internal double OfflineRadius;
            /// <summary>Metres, circular. NEEDS THE MOD'S CONFIG: must clear the air and stay in the SOI.</summary>
            internal double SemiMajorAxis;
            internal double DurationSeconds;
        }

        internal const string SarnusRecordingId = "opm-sarnus-orbiter";
        internal const string UrlumRecordingId = "opm-urlum-orbiter";
        internal const string EelooRecordingId = "opm-eeloo-orbiter";

        internal static readonly Entry[] Entries =
        {
            new Entry
            {
                RecordingId = SarnusRecordingId, VesselName = "OPM Sarnus Orbiter",
                BodyName = "Sarnus", ParentName = null,
                OfflineRadius = 5300000.0, SemiMajorAxis = 8000000.0, DurationSeconds = 3600.0,
            },
            new Entry
            {
                RecordingId = UrlumRecordingId, VesselName = "OPM Urlum Orbiter",
                BodyName = "Urlum", ParentName = null,
                OfflineRadius = 2177000.0, SemiMajorAxis = 5000000.0, DurationSeconds = 100000.0,
            },
            // Eeloo orbits the Sun in stock and Sarnus with Outer Planets Mod: the moon case.
            new Entry
            {
                RecordingId = EelooRecordingId, VesselName = "OPM Eeloo Orbiter",
                BodyName = "Eeloo", ParentName = "Sarnus",
                OfflineRadius = 210000.0, SemiMajorAxis = 400000.0, DurationSeconds = 100000.0,
            },
        };
    }

    /// <summary>
    /// Live check that recordings around the planets of a planet pack replay where they were flown
    /// (todo PLANET-MOD-SUPPORT-PRIORITY). Consumer: lane <c>OPM-1-outer-planets-replays</c> on the
    /// <c>modded-planets</c> install, in FLIGHT and in the Tracking Station, over the
    /// <c>outer-planets</c> preset. Every cell skips when Outer Planets Mod is not installed.
    /// </summary>
    public class OuterPlanetsInGameTests
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>Largest allowed angle between the map ghost and the recorded orbit's position
        /// (StandaloneLoopMapInGameTests' limit: far above float and one-frame clock skew).</summary>
        internal const double MaxPositionAngleDeg = 0.5;

        /// <summary>Largest allowed difference of orbital radius (metres).</summary>
        internal const double MaxRadiusErrorMeters = 5000.0;

        /// <summary>A wrong offline radius moves only the recordings' first two samples; this is
        /// tight so the number is corrected rather than carried.</summary>
        internal const double MaxRadiusMismatchMeters = 1.0;

        [InGameTest(Category = "OuterPlanetsReplay",
            Description = "Outer Planets Mod's bodies as the game has them: Sarnus and Urlum orbit the star, Eeloo orbits Sarnus, and the outer-planets preset's radii and orbits fit the live bodies (prints every body; lane OPM-1)")]
        public void OuterPlanetsBodies_FitThePresetsNumbers()
        {
            SkipUnlessInstalled();
            string scene = SceneName();
            CelestialBody star = Planetarium.fetch != null ? Planetarium.fetch.Sun : null;
            InGameAssert.IsNotNull(star, "no star");

            // Every body first, so a red cell still leaves the numbers the preset needs.
            for (int i = 0; i < FlightGlobals.Bodies.Count; i++)
            {
                CelestialBody b = FlightGlobals.Bodies[i];
                if (b != null)
                    ParsekLog.Info("TestRunner", "OuterPlanetsReplay (" + scene + ") " + DescribeBody(b));
            }

            var problems = new List<string>();
            foreach (OuterPlanetsReplayPreset.Entry e in OuterPlanetsReplayPreset.Entries)
            {
                CelestialBody body = FlightGlobals.GetBodyByName(e.BodyName);
                if (body == null)
                {
                    problems.Add("no body named " + e.BodyName);
                    continue;
                }
                CelestialBody parent = e.ParentName == null ? star : FlightGlobals.GetBodyByName(e.ParentName);
                if (body.referenceBody != parent)
                    problems.Add(e.BodyName + " orbits "
                        + (body.referenceBody != null ? body.referenceBody.bodyName : "(none)")
                        + ", the preset expects " + (parent != null ? parent.bodyName : e.ParentName));
                if (System.Math.Abs(body.Radius - e.OfflineRadius) > MaxRadiusMismatchMeters)
                    problems.Add(e.BodyName + " radius is " + body.Radius.ToString("R", IC)
                        + ", the preset's offline number is " + e.OfflineRadius.ToString("R", IC));
                double floor = body.Radius + (body.atmosphere ? body.atmosphereDepth : 0.0);
                if (e.SemiMajorAxis <= floor || e.SemiMajorAxis >= body.sphereOfInfluence)
                    problems.Add(e.BodyName + " preset orbit " + e.SemiMajorAxis.ToString("R", IC)
                        + " does not fit between " + floor.ToString("R", IC) + " and its SOI "
                        + body.sphereOfInfluence.ToString("R", IC));
            }
            InGameAssert.IsTrue(problems.Count == 0, string.Join("; ", problems.ToArray()));
            ParsekLog.Info("TestRunner", string.Format(IC,
                "OuterPlanetsReplay ({0}) bodies PASS: bodies={1} checked={2}",
                scene, FlightGlobals.Bodies.Count, OuterPlanetsReplayPreset.Entries.Length));
        }

        [InGameTest(Category = "OuterPlanetsReplay",
            Description = "Each outer-planets recording has a map ghost around the body it was flown at, on its recorded orbit, on the flight map and in the Tracking Station (outer-planets preset, lane OPM-1)")]
        public IEnumerator OuterPlanetsGhosts_SitOnTheirRecordedOrbits()
        {
            GameScenes scene = HighLogic.LoadedScene;
            if (scene != GameScenes.FLIGHT && scene != GameScenes.TRACKSTATION)
            {
                InGameAssert.Skip("needs FLIGHT or TRACKSTATION (scene=" + scene + ")");
                yield break;
            }
            SkipUnlessInstalled();

            // Let the scene's map-presence passes run after the batch starts, then read after this
            // frame's drive (StandaloneLoopMapInGameTests' timing).
            yield return new WaitForSeconds(1.0f);
            yield return new WaitForEndOfFrame();

            IReadOnlyList<Recording> committed = RecordingStore.CommittedRecordings;
            double ut = Planetarium.GetUniversalTime();
            var problems = new List<string>();
            int checkedCount = 0;
            foreach (OuterPlanetsReplayPreset.Entry e in OuterPlanetsReplayPreset.Entries)
            {
                int idx = FindCommitted(committed, e.RecordingId);
                if (idx < 0)
                {
                    InGameAssert.Skip("needs the outer-planets preset (recording " + e.RecordingId
                        + " is not committed)");
                    yield break;
                }
                string problem = CheckMapGhost(committed[idx], idx, e, ut, SceneName());
                if (problem != null)
                    problems.Add(e.VesselName + ": " + problem);
                checkedCount++;
            }
            InGameAssert.IsTrue(problems.Count == 0, string.Join("; ", problems.ToArray()));
            ParsekLog.Info("TestRunner", string.Format(IC,
                "OuterPlanetsReplay ({0}) ghosts PASS: checked={1} ut={2:F1}", SceneName(), checkedCount, ut));
        }

        /// <summary>One recording's map ghost against its recorded orbit; null when it is right,
        /// else what is wrong. Logs the measurement either way.</summary>
        private static string CheckMapGhost(Recording rec, int idx, OuterPlanetsReplayPreset.Entry e,
            double ut, string scene)
        {
            if (ut < rec.StartUT || ut > rec.EndUT)
                return string.Format(IC, "the clock {0:F1} is outside its window {1:F1} to {2:F1}",
                    ut, rec.StartUT, rec.EndUT);
            OrbitSegment? seg = TrajectoryMath.FindOrbitSegment(rec.OrbitSegments, ut);
            if (!seg.HasValue)
                return "no orbit segment at UT " + ut.ToString("F1", IC);
            CelestialBody body = FlightGlobals.GetBodyByName(seg.Value.bodyName);
            if (body == null)
                return "body '" + seg.Value.bodyName + "' not found";
            if (body.bodyName != e.BodyName)
                return "its orbit segment is at " + body.bodyName;
            Orbit recorded = MapRenderProbe.BuildOrbitFromSegment(seg.Value, body);
            if (recorded == null)
                return "could not build the recorded orbit";

            uint pid = GhostMapPresence.GetGhostVesselPidForRecording(idx);
            if (pid == 0u || !GhostMapPresence.TryGetGhostWorldPosForRecording(idx, out Vector3d worldPos))
                return "no map ghost";
            string ghostBody = GhostBodyName(pid);
            Vector3d actualRel = worldPos - body.position;
            Vector3d expectedRel = MapRenderProbe.OrbitRelativePositionYup(recorded, ut);
            double angle = Vector3d.Angle(actualRel, expectedRel);
            double radiusError = System.Math.Abs(actualRel.magnitude - expectedRel.magnitude);
            ParsekLog.Info("TestRunner", string.Format(IC,
                "OuterPlanetsReplay ({0}) ghost: vessel='{1}' body={2} ghostBody={3} pid={4} ut={5:F1} angleDeg={6:F3} radiusErrM={7:F0}",
                scene, e.VesselName, e.BodyName, ghostBody, pid, ut, angle, radiusError));
            if (ghostBody != e.BodyName)
                return "its map ghost orbits " + ghostBody;
            // Written so a NaN reads as wrong, never as close enough.
            if (!(angle <= MaxPositionAngleDeg))
                return "its map ghost is " + angle.ToString("F3", IC) + " deg off the recorded orbit";
            if (!(radiusError <= MaxRadiusErrorMeters))
                return "its map ghost's orbital radius is off by " + radiusError.ToString("F0", IC) + " m";
            return null;
        }

        private static string GhostBodyName(uint pid)
        {
            for (int i = 0; i < FlightGlobals.Vessels.Count; i++)
            {
                Vessel v = FlightGlobals.Vessels[i];
                if (v != null && v.persistentId == pid)
                    return v.orbitDriver != null && v.orbitDriver.orbit != null
                        && v.orbitDriver.orbit.referenceBody != null
                        ? v.orbitDriver.orbit.referenceBody.bodyName : "(none)";
            }
            return "(no vessel)";
        }

        private static int FindCommitted(IReadOnlyList<Recording> committed, string recordingId)
        {
            for (int i = 0; committed != null && i < committed.Count; i++)
                if (committed[i] != null && committed[i].RecordingId == recordingId)
                    return i;
            return -1;
        }

        private static void SkipUnlessInstalled()
        {
            if (FlightGlobals.Bodies == null || FlightGlobals.GetBodyByName("Sarnus") == null)
                InGameAssert.Skip("needs Outer Planets Mod (no body named Sarnus)");
        }

        private static string SceneName()
        {
            return HighLogic.LoadedScene.ToString();
        }

        internal static string DescribeBody(CelestialBody b)
        {
            Orbit o = b.orbit;
            return string.Format(IC,
                "body: name={0} index={1} parent={2} radius={3:R} atmosphereDepth={4:R} soi={5:R} mu={6:R} rotationPeriod={7:R} sma={8:R} ecc={9:R} inc={10:R} lan={11:R} argPe={12:R} mna={13:R} epoch={14:R}",
                b.bodyName, b.flightGlobalsIndex,
                b.referenceBody != null && b.referenceBody != b ? b.referenceBody.bodyName : "(none)",
                b.Radius, b.atmosphere ? b.atmosphereDepth : 0.0, b.sphereOfInfluence, b.gravParameter,
                b.rotationPeriod, o != null ? o.semiMajorAxis : 0.0,
                o != null ? o.eccentricity : 0.0, o != null ? o.inclination : 0.0, o != null ? o.LAN : 0.0,
                o != null ? o.argumentOfPeriapsis : 0.0, o != null ? o.meanAnomalyAtEpoch : 0.0, o != null ? o.epoch : 0.0);
        }
    }
}
