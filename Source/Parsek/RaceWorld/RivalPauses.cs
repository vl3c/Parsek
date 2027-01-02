using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// The time between two pieces of one flight that nobody recorded (todo MP-RIVAL-CONTINUATION-COAST). The player's own
    /// ship is drawn through it: on its orbit up to the next piece, on the ground where it is for as long as it lasts,
    /// anywhere else where it is for a few seconds. A rival's ship is drawn the same way. Pure.
    /// </summary>
    internal static class RivalPauses
    {
        internal const string Stands = "stands";
        internal const string Coasts = "coasts";
        internal const string NotEnding = "ending";
        internal const string NotPlaced = "end-not-placed";
        internal const string NotInTheAir = "in-the-air";

        /// <summary>How far above the ground or the air the low point of an orbit has to be, as for the own ship
        /// (ParsekPlaybackPolicy.UnfinishedEndOrbitMinClearanceM).</summary>
        internal const double MinClearanceMeters = 1000.0;

        /// <summary>
        /// Gives each piece the date its flight goes on at, when that is longer after its end than a cut
        /// (<see cref="SeamCarry.MaxGapSeconds"/>, which <see cref="RivalSeams"/> sees to).
        /// </summary>
        /// <param name="mission">The flights of one mission of one player.</param>
        internal static void Find(List<RivalFlightHeader> mission)
        {
            var chains = new Dictionary<(string, int), List<int>>();
            // A piece that this game cannot play does not say which chain it is of.
            List<RivalFlightHeader> notPlayable = mission.FindAll(h => !h.Playable);
            for (int i = 0; i < mission.Count; i++)
            {
                RivalFlightHeader header = mission[i];
                if (string.IsNullOrEmpty(header.ChainId) || header.IsDebris || !header.Playable)
                    continue;
                if (!chains.TryGetValue((header.ChainId, header.ChainBranch), out List<int> chain))
                    chains[(header.ChainId, header.ChainBranch)] = chain = new List<int>();
                chain.Add(i);
            }
            foreach (List<int> chain in chains.Values)
            {
                chain.Sort((a, b) => mission[a].ChainIndex != mission[b].ChainIndex ? mission[a].ChainIndex.CompareTo(mission[b].ChainIndex) : a.CompareTo(b));
                for (int k = 0; k + 1 < chain.Count; k++)
                {
                    RivalFlightHeader ending = mission[chain[k]], next = mission[chain[k + 1]];
                    double pause = next.StartUT - ending.EndUT;
                    if (next.ChainIndex == ending.ChainIndex || !(pause > SeamCarry.MaxGapSeconds) || double.IsInfinity(pause)
                        || ending.TerminalStateValue == TerminalState.Destroyed
                        || notPlayable.Exists(h => h.StartUT < next.StartUT && h.EndUT > ending.EndUT))
                        continue;
                    ending.GoesOnUT = next.StartUT;
                    mission[chain[k]] = ending;
                }
            }
        }

        /// <summary>How the ship gets from the end of its files to <paramref name="untilUT"/>, or why it does not.</summary>
        /// <param name="flight">With its points and orbits, and its end as flown.</param>
        /// <param name="isPlacedAtItsEnd">Whether its files say where it was then.</param>
        /// <param name="orbit">For <see cref="Coasts"/>.</param>
        /// <param name="drawnUntilUT">Its own end when it is not drawn on.</param>
        internal static string Decide(IPlaybackTrajectory flight, bool isPlacedAtItsEnd, double untilUT, Func<string, UnrecordedCoastBridge.BridgeBody?> bodies, out OrbitSegment orbit, out double drawnUntilUT)
        {
            orbit = default(OrbitSegment);
            drawnUntilUT = flight.EndUT;
            TerminalState? end = flight.TerminalStateValue;
            if (end == TerminalState.Recovered)
                return NotEnding;
            if (!isPlacedAtItsEnd)
                return NotPlaced;
            bool isOnTheGround = SeamCarry.EndsOnTheGround(flight);
            bool fliesOn = !end.HasValue || end == TerminalState.Docked || end == TerminalState.Boarded;
            if (!isOnTheGround && (fliesOn || end == TerminalState.Orbiting || end == TerminalState.SubOrbital)
                && RecordedEndOrbit.TryBuild(flight, out orbit, out _, out _, bodies)
                && (end != TerminalState.SubOrbital || LeavesTheSun(flight, orbit, bodies)) && IsFlown(orbit, flight.EndUT, untilUT, fliesOn, bodies, out double coastsUntilUT))
            {
                drawnUntilUT = coastsUntilUT;
                return Coasts;
            }
            if (!isOnTheGround && untilUT - flight.EndUT > SeamCarry.MaxStandingPauseSeconds)
                return NotInTheAir;
            // It stands at its last sample.
            if (flight.Points.Count == 0 || !isOnTheGround && flight.Points[flight.Points.Count - 1].ut < flight.EndUT - SeamCarry.MaxGapSeconds)
                return NotPlaced;
            drawnUntilUT = untilUT;
            return Stands;
        }

        // Such a ship stays on its open orbit, as the own one does (EscapingEnding.HoldEnding). One that leaves a
        // planet goes on around the next body, which that orbit does not say.
        private static bool LeavesTheSun(IPlaybackTrajectory flight, OrbitSegment orbit, Func<string, UnrecordedCoastBridge.BridgeBody?> bodies)
        {
            UnrecordedCoastBridge.BridgeBody? body = bodies(orbit.bodyName);
            return body.HasValue && double.IsPositiveInfinity(body.Value.SphereOfInfluence)
                && EscapingEnding.Is(flight.TerminalStateValue, orbit, flight.EndUT, new RecordingOptimizer.BodyFacts
                {
                    Known = true, Radius = body.Value.Rotation.Radius, AtmosphereDepth = body.Value.AtmosphereTop,
                    SoiRadius = body.Value.SphereOfInfluence, GravParameter = body.Value.Rotation.GravParameter,
                });
        }

        // An orbit that comes down is no coast, unless the flight is known to have ended on it.
        private static bool IsFlown(OrbitSegment orbit, double fromUT, double untilUT, bool needsClearance, Func<string, UnrecordedCoastBridge.BridgeBody?> bodies, out double drawnUntilUT)
        {
            drawnUntilUT = fromUT;
            UnrecordedCoastBridge.BridgeBody? body = bodies(orbit.bodyName);
            if (!body.HasValue)
                return false;
            orbit.startUT = fromUT;
            orbit.endUT = untilUT;
            TrajectoryMath.BoundaryFrame.BodyRotation turns = body.Value.Rotation;
            if (!StockOrbitLimits.CanSolve(orbit, turns.GravParameter)
                || needsClearance && !(orbit.semiMajorAxis * (1.0 - orbit.eccentricity) - turns.Radius > body.Value.AtmosphereTop + MinClearanceMeters))
                return false;
            // Where it goes from the edge of the body's reach nobody recorded.
            drawnUntilUT = Math.Min(untilUT, RivalLeftover.LeavesBodyUT(orbit, turns.GravParameter, body.Value.SphereOfInfluence));
            return drawnUntilUT > fromUT;
        }
    }
}
