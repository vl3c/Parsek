using System;
using System.Collections.Generic;
using Parsek.Reaim;

namespace Parsek
{
    // What a launch whose ships are aimed at the moon on the way draws in place of the recorded coasts. One
    // answer per recording and launch, kept, so that every reader of a frame gets the same lists.
    internal sealed partial class MoonTurn
    {
        private readonly struct SurfaceKey : IEquatable<SurfaceKey>
        {
            private readonly string recordingId;
            private readonly double offset;

            internal SurfaceKey(string recordingId, double offset)
            {
                this.recordingId = recordingId;
                this.offset = offset;
            }

            public bool Equals(SurfaceKey other)
                => offset == other.offset && string.Equals(recordingId, other.recordingId, StringComparison.Ordinal);

            public override bool Equals(object other) => other is SurfaceKey key && Equals(key);

            public override int GetHashCode() => recordingId.GetHashCode() ^ offset.GetHashCode();
        }

        private sealed class AimedSurface
        {
            internal List<OrbitSegment> Recorded;
            // The recorded orbits with the aimed coasts in them; null: this launch flies them as recorded.
            internal List<OrbitSegment> Segments;
            // The aimed coasts alone.
            internal List<OrbitSegment> Coasts;
            // What it draws over the unrecorded holes; null for none.
            internal List<OrbitSegment> Bridges;
            internal IPlaybackTrajectory Inner;
            internal IPlaybackTrajectory Trajectory;
        }

        private readonly Dictionary<SurfaceKey, AimedSurface> surfaces = new Dictionary<SurfaceKey, AimedSurface>();
        private const int SurfacesKept = 128;
        private TrajectoryMath.BoundaryFrame.BodyRotation planetBody;

        /// <summary>
        /// The orbits recording <paramref name="recordingId"/> is drawn on by a flight launched
        /// <paramref name="offsetSeconds"/> after the recorded one, about the unturned planet, and
        /// <paramref name="coasts"/>, the aimed ones alone. False when none of its orbits is aimed again.
        /// <paramref name="recorded"/> may be the answer itself. Pure.
        /// </summary>
        public bool TryGetAimedSegments(
            string recordingId, List<OrbitSegment> recorded, double offsetSeconds,
            out List<OrbitSegment> segments, out List<OrbitSegment> coasts)
        {
            AimedSurface surface = SurfaceOf(recordingId, recorded, offsetSeconds);
            segments = surface?.Segments;
            coasts = surface?.Coasts;
            return segments != null;
        }

        /// <summary><paramref name="recorded"/> as that flight draws it, or itself. Pure.</summary>
        public IPlaybackTrajectory AimedTrajectory(IPlaybackTrajectory recorded, double offsetSeconds)
        {
            AimedSurface surface = recorded == null ? null
                : SurfaceOf(recorded.RecordingId, recorded.OrbitSegments, offsetSeconds);
            if (surface?.Segments == null)
                return recorded;
            if (!ReferenceEquals(surface.Inner, recorded))
            {
                surface.Inner = recorded;
                surface.Trajectory = new ReaimedPieceTrajectory(recorded, new OrbitArrivalTurn.TurnedPieceSurface
                {
                    Segments = surface.Segments,
                    Sections = AimedCoast.Replace(recorded.TrackSections, surface.Coasts, planetBody),
                    Points = AimedCoast.Replace(recorded.Points, surface.Coasts, planetBody),
                }, 0.0, null) { CoastBridges = surface.Bridges };
            }
            return surface.Trajectory;
        }

        // The samples it moves lie on its coasts, which the map draws from their orbits.
        public Recording DrawnRecording(Recording recorded, double offsetSeconds) => recorded;

        private AimedSurface SurfaceOf(string recordingId, List<OrbitSegment> recorded, double offsetSeconds)
        {
            if (bends == null || recordingId == null || !Finite(offsetSeconds)
                || !bends.TryGetBendsOf(recordingId, out MoonBends.Drawn drawn))
                return null;
            var key = new SurfaceKey(recordingId, offsetSeconds);
            if (surfaces.TryGetValue(key, out AimedSurface surface)
                && (ReferenceEquals(surface.Recorded, recorded) || ReferenceEquals(surface.Segments, recorded)))
                return surface;
            if (surfaces.Count >= SurfacesKept)
                surfaces.Clear();
            surface = new AimedSurface { Recorded = recorded };
            if (TryAim(offsetSeconds, out MoonBend.Aim[] aimed))
            {
                var coasts = new List<OrbitSegment>();
                foreach (int b in drawn.Bends)
                    if (bends.All[b].TryWriteSegment(aimed[b], planetBody.BodyName, out OrbitSegment coast))
                        coasts.Add(coast);
                if (coasts.Count == drawn.Bends.Count)
                {
                    surface.Coasts = coasts;
                    // A hole is drawn on its conic, which is in the list too, for the map.
                    surface.Segments = TrajectoryMath.CloseEdgeHoles(AimedCoast.Replace(
                        UnrecordedCoastBridge.MergeForPlayback(recorded, drawn.Bridges), coasts, drawn.StartUT, drawn.EndUT));
                    for (int i = 0; drawn.Bridges != null && i < drawn.Bridges.Count; i++)
                    {
                        OrbitSegment hole = drawn.Bridges[i];
                        surface.Bridges = surface.Bridges ?? new List<OrbitSegment>();
                        surface.Bridges.AddRange(AimedCoast.Replace(new[] { hole }, coasts, hole.startUT, hole.endUT));
                    }
                    LogAimed(recordingId, offsetSeconds, drawn, aimed);
                }
            }
            surfaces[key] = surface;
            return surface;
        }

        private void LogAimed(string recordingId, double offsetSeconds, MoonBends.Drawn drawn, MoonBend.Aim[] aimed)
        {
            var ic = System.Globalization.CultureInfo.InvariantCulture;
            var parts = new List<string>();
            foreach (int b in drawn.Bends)
                parts.Add($"{(bends.All[b].Arrives ? "to" : "from")} the moon ut={bends.All[b].StartUT.ToString("F1", ic)}-" +
                    $"{bends.All[b].EndUT.ToString("F1", ic)} burn={aimed[b].BurnMetersPerSecond.ToString("F1", ic)}m/s " +
                    $"edgeStep={aimed[b].EdgeStep.ToString("F2", ic)}");
            ParsekLog.InfoRateLimited("Mission", "moon-aimed|" + recordingId + "|" + offsetSeconds.ToString("F0", ic),
                $"MoonTurn: rec={recordingId} launched {offsetSeconds.ToString("F1", ic)}s after the recorded flight is aimed again: " +
                string.Join("; ", parts.ToArray()), 60.0);
        }
    }
}
