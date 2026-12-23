using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace Parsek.InGameTests
{
    // The live check of the landing-turn rider (todo REAIM-LANDING-DROPPED-STAGE-TURN, owner ruling
    // 2026-12-20 "Turn the stages with the ship"): the REAL flight positioner (ParsekFlight's
    // ParsekFlightGhostPositioner, the IGhostPositioner the engine calls) places a probe ghost on a
    // recorded Kerbin conic at a drawn UT, once unstamped and once stamped the way the engine
    // stamps a turned rider (GhostPlaybackLogic.StampLandingTurnRider with the target body and the
    // live UT), and the result is read against Kerbin's LIVE rotation.
    //
    // WHAT IT ASSERTS, for two drawn UTs whose planet turn is away from 0 and 180 degrees (review
    // C5). (1) The body-fixed oracle: the stamped ghost stands over the latitude, longitude and
    // altitude the recorded conic had at the drawn UT (live CelestialBody.GetLatitude /
    // GetLongitude / GetAltitude; Kerbin turned 360 (now - drawn) / T_rot further east since then,
    // so the stamped ghost's longitude is the unstamped one's plus that turn). A sign flip or a
    // double turn misses by degrees. (2) The attitude turned with it (the angle between the two
    // rotations is the turn). (3) The distance / zone query (TryResolvePlaybackWorldPosition, review
    // C2) reads the stamped place within 1 m, and the unstamped one the raw conic. (4) An unstamped
    // ghost is the raw conic (within 1 m of a stock Orbit built from the same elements).
    //
    // NOT COVERED HERE: the framed / frameless checkpoint branches and the predicted tails take the
    // same PositionGhostFromOrbit turn (source-gated by LandingRiderTurnSourceGateTests); the
    // engine's stamp before the first render is the headless LoopFallEndTests.LandingRider cells.
    //
    // ONE SUMMARY LINE (Info, tag ReaimE2E):
    //   landing rider turn Kerbin: cases=2 worstLatDeg=.. worstLonDeg=.. worstAltM=.. worstQueryM=.. | per case
    public class LandingRiderTurnInGameTest
    {
        // A ghost slot no live ghost uses; its orbit cache keys (index * 10000 + segment) are
        // removed again after the test.
        internal const int ProbeIndex = 99001;
        internal const double LatLimitDeg = 1e-4;
        internal const double LonLimitDeg = 1e-3;
        internal const double AltLimitMeters = 1.0;
        internal const double QueryLimitMeters = 1.0;
        internal const double AttitudeLimitDeg = 0.05;
        internal static readonly double[] TurnFractions = { 0.15, 0.35 };

        private static double WrapHalf(double deg)
        {
            double r = deg % 360.0;
            if (r > 180.0) r -= 360.0;
            else if (r <= -180.0) r += 360.0;
            return r;
        }

        [InGameTest(Category = "LoopTailTurn", Scene = GameScenes.FLIGHT,
            Description = "A dropped stage of a turned looped landing is placed turned with the planet by the real flight positioner: over its recorded ground in Kerbin's live frame, attitude turned, distance query on the drawn place (REAIM-LANDING-DROPPED-STAGE-TURN)")]
        public void Reaim_LandingRider_PlacedTurnedWithThePlanet_OnKerbin()
        {
            var ic = CultureInfo.InvariantCulture;
            ParsekFlight flight = ParsekFlight.Instance;
            if (flight == null)
            {
                InGameAssert.Skip("needs a ParsekFlight instance (FLIGHT scene)");
                return;
            }
            CelestialBody kerbin = FlightGlobals.Bodies?.Find(b => b.bodyName == "Kerbin");
            if (kerbin == null || !kerbin.rotates || !(kerbin.rotationPeriod > 0.0))
            {
                InGameAssert.Skip("no rotating Kerbin in FlightGlobals.Bodies (non-stock pack)");
                return;
            }
            double now = Planetarium.GetUniversalTime();
            double T = kerbin.rotationPeriod;
            ParsekFlightGhostPositioner positioner = flight.Positioner;
            IGhostPositioner ip = positioner;

            var rows = new StringBuilder();
            double worstLat = 0.0, worstLon = 0.0, worstAlt = 0.0, worstQuery = 0.0;
            var cacheKeys = new List<long>();
            var ghost = new GameObject("ParsekLandingRiderTurnProbe");
            try
            {
                for (int c = 0; c < TurnFractions.Length; c++)
                {
                    double drawnUT = now - TurnFractions[c] * T;
                    double turnDeg = WrapHalf(360.0 * (now - drawnUT) / T);
                    var seg = new OrbitSegment
                    {
                        bodyName = kerbin.bodyName, semiMajorAxis = kerbin.Radius + 400000.0,
                        eccentricity = 0.01, inclination = 30.0, longitudeOfAscendingNode = 70.0,
                        argumentOfPeriapsis = 20.0, meanAnomalyAtEpoch = 0.5, epoch = drawnUT - 100.0,
                        startUT = drawnUT - 1000.0, endUT = drawnUT + 1000.0,
                    };
                    var rec = new Recording
                    {
                        RecordingId = "ingame-landing-rider-" + c.ToString(ic),
                        VesselName = "Landing rider probe " + c.ToString(ic),
                        IsDebris = true,
                        TerminalStateValue = TerminalState.Orbiting,
                        TerminalOrbitBody = kerbin.bodyName,
                    };
                    rec.OrbitSegments.Add(seg);
                    cacheKeys.Add((long)ProbeIndex * 10000L);
                    var state = new GhostPlaybackState
                    {
                        ghost = ghost, vesselName = rec.VesselName, recordingId = rec.RecordingId,
                        loopCycleIndex = 0,
                    };

                    // Unstamped: the raw recorded conic.
                    GhostPlaybackLogic.StampLandingTurnRider(state, null, now);
                    ip.PositionFromOrbit(ProbeIndex, rec, state, drawnUT);
                    Vector3d rawPos = ghost.transform.position;
                    Quaternion rawRot = ghost.transform.rotation;
                    var stock = new Orbit(seg.inclination, seg.eccentricity, seg.semiMajorAxis,
                        seg.longitudeOfAscendingNode, seg.argumentOfPeriapsis, seg.meanAnomalyAtEpoch, seg.epoch, kerbin);
                    double rawMiss = (rawPos - stock.getPositionAtUT(drawnUT)).magnitude;
                    InGameAssert.IsTrue(rawMiss < QueryLimitMeters,
                        "case " + c + ": the unstamped probe is " + rawMiss.ToString("F3", ic) + " m off the raw conic");
                    InGameAssert.IsTrue(positioner.TryResolvePlaybackWorldPosition(ProbeIndex, rec, state, drawnUT, out Vector3d rawQuery),
                        "case " + c + ": the unstamped query resolved");
                    double rawQueryMiss = (rawQuery - rawPos).magnitude;
                    InGameAssert.IsTrue(rawQueryMiss < QueryLimitMeters,
                        "case " + c + ": the unstamped query is " + rawQueryMiss.ToString("F3", ic) + " m off the probe");

                    // Stamped as the engine stamps a turned rider of a turned window.
                    GhostPlaybackLogic.StampLandingTurnRider(state, kerbin.bodyName, now);
                    ip.PositionFromOrbit(ProbeIndex, rec, state, drawnUT);
                    Vector3d turnedPos = ghost.transform.position;
                    Quaternion turnedRot = ghost.transform.rotation;

                    double dLat = Math.Abs(kerbin.GetLatitude(turnedPos) - kerbin.GetLatitude(rawPos));
                    double dLon = Math.Abs(WrapHalf(kerbin.GetLongitude(turnedPos) - kerbin.GetLongitude(rawPos) - turnDeg));
                    double dAlt = Math.Abs(kerbin.GetAltitude(turnedPos) - kerbin.GetAltitude(rawPos));
                    double moved = (turnedPos - rawPos).magnitude;
                    double attitude = Quaternion.Angle(turnedRot, rawRot);
                    InGameAssert.IsTrue(positioner.TryResolvePlaybackWorldPosition(ProbeIndex, rec, state, drawnUT, out Vector3d turnedQuery),
                        "case " + c + ": the stamped query resolved");
                    double queryMiss = (turnedQuery - turnedPos).magnitude;
                    worstLat = Math.Max(worstLat, dLat);
                    worstLon = Math.Max(worstLon, dLon);
                    worstAlt = Math.Max(worstAlt, dAlt);
                    worstQuery = Math.Max(worstQuery, queryMiss);
                    rows.Append(string.Format(ic,
                        " | case={0} turnDeg={1:F3} moved={2:F0}m dLat={3:G3} dLon={4:G3} dAlt={5:G3}m attitudeDeg={6:F3} queryM={7:G3}",
                        c, turnDeg, moved, dLat, dLon, dAlt, attitude, queryMiss));

                    string at = "case " + c + " (turn " + turnDeg.ToString("F2", ic) + " deg)";
                    InGameAssert.IsTrue(Math.Abs(WrapHalf(turnDeg)) > 20.0 && Math.Abs(WrapHalf(turnDeg)) < 160.0,
                        at + ": the turn must be away from 0 and 180 degrees");
                    InGameAssert.IsTrue(moved > 1000.0, at + ": the stamped probe did not move (" + moved.ToString("F1", ic) + " m)");
                    InGameAssert.IsTrue(dLat < LatLimitDeg, at + ": latitude off by " + dLat.ToString("G4", ic) + " deg");
                    InGameAssert.IsTrue(dLon < LonLimitDeg, at + ": longitude off the planet turn by " + dLon.ToString("G4", ic) + " deg");
                    InGameAssert.IsTrue(dAlt < AltLimitMeters, at + ": altitude off by " + dAlt.ToString("G4", ic) + " m");
                    InGameAssert.IsTrue(Math.Abs(attitude - Math.Abs(turnDeg)) < AttitudeLimitDeg,
                        at + ": attitude turned " + attitude.ToString("F3", ic) + " deg, not the planet turn");
                    InGameAssert.IsTrue(queryMiss < QueryLimitMeters,
                        at + ": the distance query is " + queryMiss.ToString("F3", ic) + " m off the drawn probe");
                }
                ParsekLog.Info("ReaimE2E", string.Format(ic,
                    "landing rider turn {0}: cases={1} worstLatDeg={2:G3} worstLonDeg={3:G3} worstAltM={4:G3} worstQueryM={5:G3}{6}",
                    kerbin.bodyName, TurnFractions.Length, worstLat, worstLon, worstAlt, worstQuery, rows.ToString()));
            }
            finally
            {
                foreach (long key in cacheKeys)
                    flight.Lane.orbitCache?.Remove(key);
                flight.Lane.ghostPosEntries.RemoveAll(e => e.ghost == ghost);
                UnityEngine.Object.Destroy(ghost);
            }
        }
    }
}
