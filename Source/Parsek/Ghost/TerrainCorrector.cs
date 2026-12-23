using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Pure static utilities for terrain-aware altitude correction.
    /// Used at spawn time to adjust surface vessel altitude when terrain height
    /// has changed between recording and playback (KSP's procedural terrain
    /// varies between sessions at the same lat/lon).
    /// </summary>
    internal static class TerrainCorrector
    {
        private const string Tag = "TerrainCorrect";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        internal const double DefaultTailLiftRampSeconds = 30.0;
        internal const double TailLiftMinAbsDeltaMeters = 2.0;

        internal readonly struct TailLiftPlan
        {
            public readonly bool Active;
            public readonly double TerminalUT;
            public readonly double RampStartUT;
            public readonly double TerrainDelta;

            /// <summary>
            /// The lift lowers the ghost and rests on the bare terrain alone: what looks like
            /// ground that sank can be something built that the bare terrain does not count, so
            /// the surface itself is still to be read (<see cref="LiftOverBuiltGround"/>).
            /// </summary>
            public readonly bool SurfaceUnread;

            internal TailLiftPlan(
                double terminalUT, double rampStartUT, double terrainDelta, bool surfaceUnread = false)
            {
                SurfaceUnread = surfaceUnread;
                Active = true;
                TerminalUT = terminalUT;
                RampStartUT = rampStartUT;
                TerrainDelta = terrainDelta;
            }

            internal static TailLiftPlan Inactive => default(TailLiftPlan);
        }

        // ComputeCorrectedAltitude removed (#309): the terrain-relative clearance
        // model ("currentTerrain + (recordedAlt - recordedTerrain)") buries any
        // vessel recorded on a mesh object (Island Airfield runway, launchpad,
        // KSC buildings) because body.TerrainAltitude() is PQS-only and returns
        // the raw planetary surface UNDER placed colliders. Replaced by
        // "trust the recorded altitude + underground safety floor" semantics in
        // VesselSpawner.ClampAltitudeForLanded and ParsekFlight.ApplyLandedGhostClearance.
        // The recorded altitude is the authoritative surface position, and stock does
        // not repair a wrong one: a LANDED vessel of two or more parts whose saved PQSMin /
        // PQSMax match the body's skips Vessel.CheckGroundCollision (stock Vessel.GoOffRails).

        /// <summary>
        /// Clamps a ghost altitude so it stays above terrain surface.
        /// Pure math — testable without KSP runtime.
        /// Returns ghostAltitude unchanged if already above terrain + minClearance,
        /// otherwise returns terrainHeight + minClearance.
        /// </summary>
        internal static double ClampAltitude(double ghostAltitude, double terrainHeight,
            double minClearance = 0.5)
        {
            double minAlt = terrainHeight + minClearance;
            return ghostAltitude < minAlt ? minAlt : ghostAltitude;
        }

        internal static TailLiftPlan BuildTailLiftPlan(
            TerminalState? terminalState,
            double terrainHeightAtEnd,
            double currentTerrainAtEnd,
            double terminalUT,
            double rampSeconds,
            double minDeltaMeters)
        {
            if (!terminalState.HasValue)
                return TailLiftPlan.Inactive;

            TerminalState ts = terminalState.Value;
            bool isSurfaceTerminal = ts == TerminalState.Landed
                || ts == TerminalState.Splashed
                || ts == TerminalState.Recovered;
            if (!isSurfaceTerminal)
                return TailLiftPlan.Inactive;

            if (double.IsNaN(terrainHeightAtEnd) || double.IsNaN(currentTerrainAtEnd))
                return TailLiftPlan.Inactive;

            if (rampSeconds <= 0.0)
                return TailLiftPlan.Inactive;

            double delta = currentTerrainAtEnd - terrainHeightAtEnd;
            if (System.Math.Abs(delta) < minDeltaMeters)
                return TailLiftPlan.Inactive;

            return new TailLiftPlan(terminalUT, terminalUT - rampSeconds, delta, surfaceUnread: delta < 0.0);
        }

        /// <summary>How far a surface must stand over the bare terrain to count as built.</summary>
        internal const double BuiltGroundMinHeightMeters = 0.25;

        /// <summary>
        /// Pure: the lift of a plan that lowers the ghost, once the surface under its end was read
        /// (<paramref name="surfaceNow"/>, the scenery a down ray meets there). The stored height
        /// is the surface the ship stood on, buildings and the Space Center's grounds included,
        /// about 3 m over the bare terrain there. When something built stands at that spot now and
        /// lies nearer to the stored height than the bare terrain does, it is what the ship stood
        /// on and the ghost moves by what IT moved; otherwise the terrain sank and the plan stays.
        /// </summary>
        internal static TailLiftPlan LiftOverBuiltGround(
            in TailLiftPlan plan, double storedHeight, double bareTerrainNow, double surfaceNow,
            double minDeltaMeters, out bool built)
        {
            double delta = surfaceNow - storedHeight;
            built = plan.Active && surfaceNow - bareTerrainNow >= BuiltGroundMinHeightMeters
                && System.Math.Abs(delta) < System.Math.Abs(bareTerrainNow - storedHeight);
            if (!plan.Active)
                return plan;
            if (!built)
                return new TailLiftPlan(plan.TerminalUT, plan.RampStartUT, plan.TerrainDelta);
            return System.Math.Abs(delta) < minDeltaMeters
                ? TailLiftPlan.Inactive
                : new TailLiftPlan(plan.TerminalUT, plan.RampStartUT, delta);
        }

        /// <summary>
        /// Pure: true when a surface recording's stored terrain height is really its height above
        /// the ground. Builds up to 1.0.5 stored that for an end finalized from the cache (a
        /// dropped booster), and a saved recording is never rewritten. Of the two readings of
        /// the number, the one that puts the ground nearer to where it is now is taken: as a
        /// terrain height the ground is at <paramref name="storedHeight"/>, as a height above
        /// ground it is at <paramref name="recordedAltitude"/> minus it. A tie keeps the stored
        /// meaning, and so does any unknown input. A real terrain height is taken for the other
        /// only when the ground has sunk to under half its height, or when it has moved and
        /// stands less high than the craft's own root above it (a few metres from sea level).
        /// The ghost is then drawn at its recorded altitude, without the lift.
        /// </summary>
        internal static bool StoredTerrainIsHeightAboveGround(
            double storedHeight, double recordedAltitude, double currentTerrain)
        {
            double asTerrainHeight = System.Math.Abs(currentTerrain - storedHeight);
            double asHeightAboveGround = System.Math.Abs(
                currentTerrain - (recordedAltitude - storedHeight));
            return asHeightAboveGround < asTerrainHeight;
        }

        internal static double EvaluateTailLift(double pointUT, in TailLiftPlan plan)
        {
            if (!plan.Active)
                return 0.0;
            if (pointUT >= plan.TerminalUT)
                return plan.TerrainDelta;
            if (pointUT <= plan.RampStartUT)
                return 0.0;

            double span = plan.TerminalUT - plan.RampStartUT;
            if (span <= 0.0)
                return pointUT >= plan.TerminalUT ? plan.TerrainDelta : 0.0;

            double fraction = (pointUT - plan.RampStartUT) / span;
            return plan.TerrainDelta * fraction;
        }

        /// <summary>
        /// Pure decision: should the spawn's underground terrain correction apply to this
        /// recording?
        ///
        /// Returns true when:
        /// 1. Terminal state is Landed, AND
        /// 2. recordedTerrainHeight is a valid number (not NaN).
        ///
        /// Returns false for Splashed: a Splashed end spawns at its recorded depth (owner
        /// ruling 2026-11-17), already bounded by the sea floor by the spawn's own Splashed
        /// depth rule (ResolveSplashedSpawnAltitude). Also false for orbital/sub-orbital
        /// recordings, destroyed/recovered vessels, or recordings that lack terrain height
        /// data (NaN default).
        /// </summary>
        internal static bool ShouldCorrectTerrain(
            TerminalState? terminalState,
            double recordedTerrainHeight)
        {
            if (!terminalState.HasValue)
            {
                ParsekLog.Verbose(Tag,
                    "ShouldCorrectTerrain: no terminal state — returning false");
                return false;
            }

            var ts = terminalState.Value;
            if (ts == TerminalState.Splashed)
            {
                ParsekLog.Verbose(Tag,
                    "ShouldCorrectTerrain: terminal=Splashed keeps its recorded depth (sea floor bounded by the spawn) — returning false");
                return false;
            }
            bool isSurface = ts == TerminalState.Landed;
            if (!isSurface)
            {
                ParsekLog.Verbose(Tag,
                    $"ShouldCorrectTerrain: terminal={ts} is not surface — returning false");
                return false;
            }

            if (double.IsNaN(recordedTerrainHeight))
            {
                ParsekLog.Verbose(Tag,
                    "ShouldCorrectTerrain: recordedTerrainHeight is NaN — returning false");
                return false;
            }

            ParsekLog.Verbose(Tag,
                $"ShouldCorrectTerrain: terminal={ts} terrainHeight={recordedTerrainHeight.ToString("F1", IC)} — returning true");
            return true;
        }
    }
}
