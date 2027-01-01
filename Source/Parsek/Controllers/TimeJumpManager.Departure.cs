using System;
using System.Collections.Generic;

namespace Parsek
{
    // The live side of ShipDepartureFinder: every coast a ship beside the player still has ahead, read from
    // the recordings on its path (PlacementReferencePath), for the Real Spawn Control scan.
    internal static partial class TimeJumpManager
    {
        /// <summary>One recording's coasts and engine starts, built once per store version.</summary>
        private sealed class RecordedCoasts
        {
            internal int StateVersion;
            internal readonly List<ShipStretch> Coasts = new List<ShipStretch>();
            internal readonly List<double> BurnStarts = new List<double>();
        }

        private static readonly Dictionary<string, RecordedCoasts> recordedCoastsCache =
            new Dictionary<string, RecordedCoasts>(StringComparer.Ordinal);

        /// <summary>
        /// The next departure of the ship <paramref name="target"/> puts into the world
        /// (<see cref="GhostPlaybackLogic.BecomesRealAtUT"/>); false
        /// when it stays until then, on its orbit or, for a player on the ground, within their reach, or when
        /// the recordings do not show it go (the move gates speak then). Quiet.
        /// </summary>
        internal static bool TryFindDeparture(
            Recording target, PlacementReferencePath path, double nowUT, Vessel active, out ShipDeparture departure)
        {
            departure = default(ShipDeparture);
            // A ship a hold puts back flies nowhere before that: no flight of its own is ahead.
            if (target == null || path == null || active == null || path.Release != null)
                return false;
            if (!TimeJumpPlacement.IsOrbitalPlayerVessel(active.situation))
                return active.mainBody != null
                    && !EvaluateSurfaceReadyGate(target, active.mainBody.name, active.mainBody.Radius,
                        active.latitude, active.longitude).Passed
                    && GroundDepartureFinder.TryFind(path.Flights != null ? path.Flights() : null,
                        nowUT, active.mainBody.name, active.mainBody.Radius, out departure);
            if (!TryResolveReferenceAt(target, path, nowUT, nowUT, quiet: true, active: active,
                    out OrbitSegment now, out CelestialBody body, out _, out _))
                return false;

            var coasts = new List<ShipStretch>();
            var burnStarts = new List<double>();
            CollectCoastsAhead(target, path, nowUT, coasts, burnStarts);
            double realAtUT = GhostPlaybackLogic.BecomesRealAtUT(target);
            ReadyEndEstimate end = GetReadyEndEstimateForScan(target, realAtUT);
            if (end.Ok || ShipDepartureFinder.EndsOnTheSurface(target))
                coasts.Add(new ShipStretch
                {
                    StartUT = realAtUT,
                    EndUT = realAtUT,
                    Orbit = end.Segment,
                    Recording = target,
                    OnSurface = !end.Ok,
                });
            JumpEnd stop = JumpAlarmStop.Preview(nowUT, realAtUT);
            return ShipDepartureFinder.TryFind(coasts, burnStarts, now, nowUT,
                stop.StopsAtAlarm ? stop.UT : double.NaN, body.gravParameter, out departure);
        }

        /// <summary>
        /// Where the Warp to a departure ends: the jump lead before it, but not before the coast it departs
        /// from began.
        /// </summary>
        internal static double ResolveDepartureTarget(double departureUT, double coastStartUT, double currentUT)
        {
            double target = ResolveJumpLeadTarget(departureUT, currentUT);
            return coastStartUT > target && coastStartUT < departureUT ? coastStartUT : target;
        }

        private static void CollectCoastsAhead(
            Recording target, PlacementReferencePath path, double nowUT, List<ShipStretch> coasts, List<double> burnStarts)
        {
            if (path.WaitsOn.HasValue)
                coasts.Add(new ShipStretch
                {
                    StartUT = nowUT,
                    EndUT = Math.Min(path.WaitsUntilUT, GhostPlaybackLogic.BecomesRealAtUT(target)),
                    Orbit = path.WaitsOn.Value,
                    Recording = target,
                });
            IReadOnlyList<Recording> flights = path.Flights != null ? path.Flights() : null;
            for (int i = 0; flights != null && i < flights.Count; i++)
            {
                Recording rec = flights[i];
                if (rec == null)
                    continue;
                if (rec.EndUT > nowUT)
                {
                    RecordedCoasts own = GetRecordedCoasts(rec, nowUT);
                    coasts.AddRange(own.Coasts);
                    burnStarts.AddRange(own.BurnStarts);
                }
                Recording next = i + 1 < flights.Count ? flights[i + 1] : null;
                double waitsUntilUT = next != null ? next.StartUT : GhostPlaybackLogic.BecomesRealAtUT(rec);
                if (!(waitsUntilUT > rec.EndUT) || !(waitsUntilUT > nowUT))
                    continue;
                ReadyEndEstimate wait = GetReadyEndEstimateForScan(rec, rec.EndUT);
                if (wait.Ok)
                    coasts.Add(new ShipStretch
                    {
                        StartUT = rec.EndUT, EndUT = waitsUntilUT, Orbit = wait.Segment, Recording = rec,
                    });
            }
        }

        private static RecordedCoasts GetRecordedCoasts(Recording rec, double nowUT)
        {
            int version = RecordingStore.StateVersion;
            string key = rec.RecordingId ?? string.Empty;
            if (recordedCoastsCache.TryGetValue(key, out RecordedCoasts cached) && cached.StateVersion == version)
                return cached;
            var built = new RecordedCoasts { StateVersion = version };
            var pairs = new List<ShipDepartureFinder.SamplePair>();
            for (int i = 0; rec.OrbitSegments != null && i < rec.OrbitSegments.Count; i++)
            {
                OrbitSegment seg = rec.OrbitSegments[i];
                double end = Math.Min(seg.endUT, rec.EndUT);
                if (end > seg.startUT)
                    built.Coasts.Add(new ShipStretch { StartUT = seg.startUT, EndUT = end, Orbit = seg, Recording = rec });
            }
            for (int i = 0; rec.TrackSections != null && i < rec.TrackSections.Count; i++)
            {
                if (rec.TrackSections[i].environment == SegmentEnvironment.ExoPropulsive)
                    built.BurnStarts.Add(rec.TrackSections[i].startUT);
                ShipDepartureFinder.CollectPairs(rec.TrackSections[i], pairs);
            }
            for (int i = 0; i < pairs.Count; i++)
            {
                ShipDepartureFinder.SamplePair pair = pairs[i];
                if (TrajectoryMath.FindOrbitSegment(rec.OrbitSegments, pair.Next.ut).HasValue)
                    continue;
                CelestialBody body = MapRenderProbe.ResolveBodyByName(pair.Next.bodyName);
                if (body != null && TimeJumpReference.TryFitPair(
                        body, pair.Previous, pair.Next, nowUT, true, out OrbitSegment fitted, out _))
                    built.Coasts.Add(new ShipStretch
                    {
                        StartUT = pair.StartUT, EndUT = pair.EndUT, Orbit = fitted, Recording = rec,
                    });
            }
            built.Coasts.Sort((a, b) => a.StartUT.CompareTo(b.StartUT));
            recordedCoastsCache[key] = built;
            ParsekLog.Verbose(PlacementTag, string.Format(ic,
                "Coasts of {0}: segments={1} pairs={2} coasts={3} burns={4}",
                rec.RecordingId ?? "(null)", rec.OrbitSegments != null ? rec.OrbitSegments.Count : 0,
                pairs.Count, built.Coasts.Count, built.BurnStarts.Count));
            return built;
        }
    }
}
