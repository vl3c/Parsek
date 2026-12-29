using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Another terrain detail setting has the ground at another height, so a rival's ship that lands is raised or lowered
    /// over its last seconds, as a ghost of the player's own is (<see cref="ParsekFlightGhostPositioner.ResolveTailLiftPlan"/>).
    /// Kept by slot and flight, never by id: a ship that flies again and again has one id for all its launches.
    /// </summary>
    internal sealed class RivalGroundLift
    {
        private struct Entry
        {
            internal RivalFlight Of;
            internal bool IsKnown;
            internal TerrainCorrector.TailLiftPlan Plan;
            internal TrajectoryPoint Last;
            internal double Altitude;
        }

        private readonly IReadOnlyList<RivalFlight> flights;
        private readonly Dictionary<string, int> slots = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Entry[] entries;

        /// <param name="flights">By slot; what stands in a slot changes, its playback id does not.</param>
        internal RivalGroundLift(IReadOnlyList<RivalFlight> flights)
        {
            this.flights = flights;
            entries = new Entry[flights.Count];
            for (int i = 0; i < flights.Count; i++)
                slots[flights[i].RecordingId] = i;
        }

        /// <summary>What to add to the altitude of a sample at <paramref name="ut"/>, in metres.</summary>
        internal double At(string playbackId, CelestialBody body, double ut)
        {
            if (playbackId == null || ReferenceEquals(body, null) || !slots.TryGetValue(playbackId, out int slot))
                return 0.0;
            RivalFlight flight = flights[slot];
            if (!flight.HasPayload)
                return 0.0;
            if (!ReferenceEquals(entries[slot].Of, flight))
                entries[slot] = new Entry { Of = flight };
            if (!entries[slot].IsKnown && !TryPlan(ref entries[slot], body))
                return 0.0;
            Entry entry = entries[slot];
            if (!entry.Plan.Active || entry.Last.bodyName != body.bodyName)
                return 0.0;
            if (entry.Plan.SurfaceUnread && ut > entry.Plan.RampStartUT)
            {
                double bareTerrain = Rendering.TerrainCacheBuckets.GetCachedSurfaceHeight(body, entry.Last.latitude, entry.Last.longitude);
                if (!double.IsNaN(bareTerrain) && ParsekFlightGhostPositioner.TryReadSurfaceUnderEnd(playbackId, flight,
                        entry.Altitude, entry.Last, body, bareTerrain, in entry.Plan, out TerrainCorrector.TailLiftPlan settled))
                    entries[slot].Plan = entry.Plan = settled;
            }
            return TerrainCorrector.EvaluateTailLift(ut, in entry.Plan);
        }

        // False when it is to be asked again: the body or its ground is not there yet.
        private static bool TryPlan(ref Entry entry, CelestialBody body)
        {
            RivalFlight flight = entry.Of;
            string why = null;
            double terrain = double.NaN;
            TerminalState? ended = flight.TerminalStateValue;
            if (ended != TerminalState.Landed && ended != TerminalState.Splashed && ended != TerminalState.Recovered)
                why = "non-surface-terminal";
            else if (double.IsNaN(flight.TerrainHeightAtEnd))
                why = "recorded-terrain-nan";
            else
            {
                List<TrajectoryPoint> points = flight.Points;
                if (points.Count > 0 && points[points.Count - 1].bodyName != body.bodyName)
                    return false;
                why = flight.TryGetGroundEnd(body.Radius, out entry.Last, out double sinceUT, out entry.Altitude);
                if (why == null && !ParsekFlightGhostPositioner.TailLiftTerminalPointIsAbsolute(flight, entry.Last))
                    why = "terminal-non-absolute-frame";
                if (why == null)
                {
                    terrain = Rendering.TerrainCacheBuckets.GetCachedSurfaceHeight(body, entry.Last.latitude, entry.Last.longitude);
                    if (double.IsNaN(terrain))
                        return false;
                    entry.Plan = TerrainCorrector.BuildTailLiftPlan(ended, flight.TerrainHeightAtEnd, terrain, sinceUT,
                        TerrainCorrector.DefaultTailLiftRampSeconds, TerrainCorrector.TailLiftMinAbsDeltaMeters);
                    if (!entry.Plan.Active)
                        why = "delta-below-threshold";
                    else if (TerrainCorrector.StoredTerrainIsHeightAboveGround(flight.TerrainHeightAtEnd, entry.Altitude, terrain))
                    {
                        entry.Plan = TerrainCorrector.TailLiftPlan.Inactive;
                        why = "stored-height-above-ground";
                    }
                }
            }
            entry.IsKnown = true;
            ParsekLog.VerboseRateLimited(RivalFlight.LogTag, "ground-lift-" + flight.RecordingId + "|" + (why ?? "none"), string.Format(CultureInfo.InvariantCulture,
                "ground under the landing: rec={0} lift={1:F2}m reason={2} landedUT={3:F1} recTerrain={4:F1} curTerrain={5:F1}",
                flight.RecordingId, entry.Plan.Active ? entry.Plan.TerrainDelta : 0.0, why ?? "none",
                entry.Plan.TerminalUT, flight.TerrainHeightAtEnd, terrain), 30.0);
            return true;
        }
    }
}
