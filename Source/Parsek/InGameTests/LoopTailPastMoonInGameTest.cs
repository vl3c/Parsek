using System;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace Parsek.InGameTests
{
    // The live check of a looped fall that passes a standing moon (todo
    // ABANDONED-STAGE-ASTEROID-AND-MULTI-SOI-LOOP): the real flight positioner draws the dropped
    // stage of `duna3-landing-stock` (Duna, past Ike, Duna, crash) one loop later, with stock's own
    // Duna and Ike.
    //
    // WHAT IT ASSERTS. Ike reads as standing over Duna's ground and the Mun as not standing over
    // Kerbin's, from the live bodies. Where the path enters and leaves Ike's sphere the two legs
    // meet within 0.4 of its radius: what is left is Ike's uneven speed on its slightly oval orbit.
    // The control: the leg round Ike left as recorded opens more than 0.8 of the radius. The map's
    // turned conic is the place the flight ghost is drawn at, on every leg.
    //
    // Places are read from the distance query (double precision): the ghost's own transform is a
    // float about 1e10 m from the ship, a grid of about 1 km.
    //
    // ONE SUMMARY LINE PER RECORDING SHAPE (Info, tag ReaimE2E):
    //   loop tail past Ike: points=.. turnDeg=.. enterGapKm=.. leaveGapKm=.. rawEnterGapKm=.. rawLeaveGapKm=.. worstMapM=..
    public class LoopTailPastMoonInGameTest
    {
        internal const int ProbeIndex = 99002;
        internal const double JoinLimitSoi = 0.4;
        internal const double RawFloorSoi = 0.8;
        internal const double MapLimitMeters = 100.0;
        internal const double TransformLimitMeters = 10000.0;
        internal const double MinTurnDeg = 60.0;
        private const double EdgeSeconds = 0.01;

        /// <summary>The stage's three predicted legs, copied from the fixture's recording 27c66011.</summary>
        internal static OrbitSegment[] StageLegs() => new[]
        {
            Leg("Duna", 50759191.170580514, 50766240.676715165, 25.041905800546736, 1.4984388686381462,
                -545995.765150884, 219.76453842451244, 313.56423844845267, -15.560627428978975),
            Leg("Ike", 50766240.676715165, 50768515.3466355, 90.894298693538829, 11.896979726591443,
                -24787.29583896949, 242.46008118323655, 275.44310962698086, -39.712894114253785),
            Leg("Duna", 50768515.3466355, 50770496.762752004, 30.680529520007809, 1.5342831899837637,
                -563148.2101667315, 59.059998505474034, 109.44721993700128, -2.6977021851817251),
        };

        private static OrbitSegment Leg(string body, double start, double end, double inc, double ecc,
            double sma, double lan, double argPe, double mna)
            => new OrbitSegment
            {
                bodyName = body, startUT = start, endUT = end, inclination = inc, eccentricity = ecc,
                semiMajorAxis = sma, longitudeOfAscendingNode = lan, argumentOfPeriapsis = argPe,
                meanAnomalyAtEpoch = mna, epoch = start, isPredicted = true,
            };

        [InGameTest(Category = "LoopTailTurn", Scene = GameScenes.FLIGHT,
            Description = "A looped fall that passes Ike on its way down to Duna stays one path: the real flight positioner draws the legs before, around and after Ike meeting at the edge of its sphere, and the map's conics lie on the ghost (ABANDONED-STAGE-ASTEROID-AND-MULTI-SOI-LOOP)")]
        public void LoopedFallPastIke_StaysOnePath_OnDuna()
        {
            var ic = CultureInfo.InvariantCulture;
            ParsekFlight flight = ParsekFlight.Instance;
            if (flight == null)
            {
                InGameAssert.Skip("needs a ParsekFlight instance (FLIGHT scene)");
                return;
            }
            CelestialBody duna = FlightGlobals.Bodies?.Find(b => b.bodyName == "Duna");
            CelestialBody ike = FlightGlobals.Bodies?.Find(b => b.bodyName == "Ike");
            if (duna == null || ike == null || ike.referenceBody != duna || Math.Abs(duna.rotationPeriod - 65517.859) > 0.01)
            {
                InGameAssert.Skip("needs stock Duna and Ike (non-stock pack)");
                return;
            }
            OrbitSegment[] legs = StageLegs();
            double enter = legs[1].startUT, now = Planetarium.GetUniversalTime();
            double turns = (now - enter) / duna.rotationPeriod;
            double turnDeg = 360.0 * (turns - Math.Round(turns));
            if (Math.Abs(turnDeg) < MinTurnDeg)
            {
                InGameAssert.Skip("needs a game time at which Duna is turned at least " + MinTurnDeg.ToString("F0", ic)
                    + " degrees from the recording (now " + turnDeg.ToString("F1", ic) + ")");
                return;
            }

            var rec = new Recording
            {
                RecordingId = "ingame-loop-tail-past-moon", VesselName = "Loop tail probe", IsDebris = true,
                TerminalStateValue = TerminalState.Destroyed, TerminalOrbitBody = "Duna",
            };
            rec.OrbitSegments.AddRange(legs);
            InGameAssert.IsTrue(GhostPlaybackLogic.ResolveTailTurnBody(rec, legs[1]) == "Duna",
                "the leg round Ike is not turned with Duna");
            OrbitSegment pastMun = legs[1];
            pastMun.bodyName = "Mun";
            var kerbinFall = new Recording { TerminalStateValue = TerminalState.Destroyed };
            OrbitSegment before = legs[0], after = legs[2];
            before.bodyName = after.bodyName = "Kerbin";
            kerbinFall.OrbitSegments.AddRange(new[] { before, pastMun, after });
            InGameAssert.IsTrue(GhostPlaybackLogic.ResolveTailTurnBody(kerbinFall, pastMun) == null,
                "a leg round the Mun was turned with Kerbin");

            // The stage has recorded points before its fall; a recording with none (a piece that was
            // only ever on rails) is placed and queried by other code, so both are flown.
            CheckPath(flight, rec, legs, duna, ike, now, turnDeg, "no points");
            for (int i = 2; i >= 1; i--)
                rec.Points.Add(new TrajectoryPoint
                {
                    ut = legs[0].startUT - 100.0 * i, bodyName = "Duna", altitude = 60000.0,
                    rotation = Quaternion.identity,
                });
            CheckPath(flight, rec, legs, duna, ike, now, turnDeg, "with points");
        }

        private static void CheckPath(ParsekFlight flight, Recording rec, OrbitSegment[] legs,
            CelestialBody duna, CelestialBody ike, double now, double turnDeg, string shape)
        {
            var ic = CultureInfo.InvariantCulture;
            double enter = legs[1].startUT, leave = legs[1].endUT;
            ParsekFlightGhostPositioner positioner = flight.Positioner;
            IGhostPositioner ip = positioner;
            var ghost = new GameObject("ParsekLoopTailPastMoonProbe");
            double worstMap = 0.0, worstTransform = 0.0;
            var rows = new StringBuilder();
            try
            {
                Vector3d Place(double ut, int cycle)
                {
                    var state = new GhostPlaybackState
                    {
                        ghost = ghost, vesselName = rec.VesselName, recordingId = rec.RecordingId, loopCycleIndex = cycle,
                    };
                    ip.PositionFromOrbit(ProbeIndex, rec, state, ut);
                    InGameAssert.IsTrue(positioner.TryResolvePlaybackWorldPosition(ProbeIndex, rec, state, ut, out Vector3d at),
                        shape + ": no place at recorded UT " + ut.ToString("F2", ic));
                    worstTransform = Math.Max(worstTransform, ((Vector3d)ghost.transform.position - at).magnitude);
                    return at;
                }

                double enterGap = (Place(enter - EdgeSeconds, 0) - Place(enter + EdgeSeconds, 0)).magnitude;
                double leaveGap = (Place(leave - EdgeSeconds, 0) - Place(leave + EdgeSeconds, 0)).magnitude;
                // A ghost that is no loop cycle is drawn as recorded.
                double rawEnterGap = (Place(enter - EdgeSeconds, 0) - Place(enter + EdgeSeconds, -1)).magnitude;
                double rawLeaveGap = (Place(leave - EdgeSeconds, -1) - Place(leave + EdgeSeconds, 0)).magnitude;

                foreach (OrbitSegment leg in legs)
                {
                    CelestialBody body = leg.bodyName == "Ike" ? ike : duna;
                    double ut = 0.5 * (leg.startUT + leg.endUT);
                    OrbitSegment drawn = GhostPlaybackLogic.TurnMapTailSegment(rec, leg, now - ut, body, "in-game-test");
                    var conic = new Orbit(drawn.inclination, drawn.eccentricity, drawn.semiMajorAxis,
                        drawn.longitudeOfAscendingNode, drawn.argumentOfPeriapsis, drawn.meanAnomalyAtEpoch, drawn.epoch, body);
                    double miss = (conic.getPositionAtUT(ut) - Place(ut, 0)).magnitude;
                    worstMap = Math.Max(worstMap, miss);
                    rows.Append(string.Format(ic, " | {0} mapM={1:F1}", leg.bodyName, miss));
                }

                double soi = ike.sphereOfInfluence;
                ParsekLog.Info("ReaimE2E", string.Format(ic,
                    "loop tail past Ike: points={9} turnDeg={0:F1} enterGapKm={1:F1} leaveGapKm={2:F1} rawEnterGapKm={3:F1} rawLeaveGapKm={4:F1} worstMapM={5:F1} worstTransformM={6:F0} soiKm={7:F1}{8}",
                    turnDeg, enterGap / 1000.0, leaveGap / 1000.0, rawEnterGap / 1000.0, rawLeaveGap / 1000.0,
                    worstMap, worstTransform, soi / 1000.0, rows.ToString(), rec.Points.Count));
                InGameAssert.IsTrue(enterGap < JoinLimitSoi * soi,
                    shape + ": entering Ike's sphere the path jumps " + (enterGap / 1000.0).ToString("F1", ic) + " km");
                InGameAssert.IsTrue(leaveGap < JoinLimitSoi * soi,
                    shape + ": leaving Ike's sphere the path jumps " + (leaveGap / 1000.0).ToString("F1", ic) + " km");
                InGameAssert.IsTrue(rawEnterGap > RawFloorSoi * soi && rawLeaveGap > RawFloorSoi * soi,
                    shape + ": the control shows no jump: " + (rawEnterGap / 1000.0).ToString("F1", ic) + " / " + (rawLeaveGap / 1000.0).ToString("F1", ic) + " km");
                InGameAssert.IsTrue(worstMap < MapLimitMeters,
                    shape + ": the map's conic is " + worstMap.ToString("F1", ic) + " m off the ghost");
                InGameAssert.IsTrue(worstTransform < TransformLimitMeters,
                    shape + ": the ghost is " + worstTransform.ToString("F0", ic) + " m off its queried place");
            }
            finally
            {
                for (int i = 0; i < legs.Length; i++)
                    flight.Lane.orbitCache?.Remove((long)ProbeIndex * 10000L + i);
                flight.Lane.ghostPosEntries.RemoveAll(e => e.ghost == ghost);
                UnityEngine.Object.Destroy(ghost);
            }
        }
    }
}
