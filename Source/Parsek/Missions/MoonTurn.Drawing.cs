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
            private readonly MoonLaunch launch;

            internal SurfaceKey(string recordingId, in MoonLaunch launch)
            {
                this.recordingId = recordingId;
                this.launch = launch;
            }

            public bool Equals(SurfaceKey other)
                => launch.Equals(other.launch) && string.Equals(recordingId, other.recordingId, StringComparison.Ordinal);

            public override bool Equals(object other) => other is SurfaceKey key && Equals(key);

            public override int GetHashCode() => recordingId.GetHashCode() ^ launch.GetHashCode();
        }

        private sealed class AimedSurface
        {
            internal List<OrbitSegment> Recorded;
            // The recorded orbits with the aimed coasts in them; null: this launch flies them as recorded.
            internal List<OrbitSegment> Segments;
            // The aimed coasts alone, before and after Tilts.
            internal List<OrbitSegment> Coasts, DrawnCoasts;
            // Where they meet the recorded path at the planet's end.
            internal List<double> JointUTs;
            // What it draws over the unrecorded holes; null for none.
            internal List<OrbitSegment> Bridges;
            // Set for a ship let go on another one's new coast: how that one flies it.
            internal MoonBends.Rider Rider;
            internal MoonBend.Aim CarrierAim;
            internal IPlaybackTrajectory Inner;
            internal IPlaybackTrajectory Trajectory;
            // What turns its part at a moon into the orbit of a station there; null for nothing.
            internal IReadOnlyDictionary<string, ITiltedTurn> Tilts;
        }

        // The launch says more than when it left: how long it stretches its coasts.
        private sealed class OneLaunch : IAimedLaunch
        {
            private readonly MoonTurn moon;
            private readonly MoonLaunch launch;

            internal OneLaunch(MoonTurn moon, in MoonLaunch launch)
            {
                this.moon = moon;
                this.launch = launch;
            }

            public bool TryGetAimedSegments(
                string recordingId, List<OrbitSegment> recorded, double offsetSeconds,
                out List<OrbitSegment> segments, out List<OrbitSegment> coasts)
                => moon.TryGetAimedSegments(recordingId, recorded, launch, out segments, out coasts);

            public IPlaybackTrajectory AimedTrajectory(IPlaybackTrajectory recorded, double offsetSeconds)
                => moon.AimedTrajectory(recorded, launch);

            // The samples it moves lie on its coasts, which the map draws from their orbits, but for a part at a moon
            // that is turned into the orbit of the station there.
            public Recording DrawnRecording(Recording recorded, double offsetSeconds)
            {
                IPlaybackTrajectory aimed = recorded == null || recorded.ViewPathKey != 0 || moon.TiltsOf(launch) == null
                    ? recorded : moon.AimedTrajectory(recorded, launch);
                return ReferenceEquals(aimed, recorded) ? recorded : recorded.CreateReadViewWithPath(
                    aimed.Points, aimed.OrbitSegments, aimed.TrackSections, bridges, BitConverter.DoubleToInt64Bits(launch.OffsetSeconds) | 1L);
            }

            private readonly UnrecordedCoastBridgeCache bridges = new UnrecordedCoastBridgeCache();

            public OrbitSegment? OrbitLeftOn(string recordingId, double waitUT) => null;

            public TrajectoryMath.AxisTurn? TiltAt(string bodyName)
                => bodyName != null && moon.TiltsOf(launch) is IReadOnlyDictionary<string, ITiltedTurn> tilts
                    && tilts.TryGetValue(bodyName, out ITiltedTurn tilt) ? tilt.Whole : (TrajectoryMath.AxisTurn?)null;
        }

        private readonly Dictionary<MoonLaunch, OneLaunch> launches = new Dictionary<MoonLaunch, OneLaunch>();

        /// <summary><paramref name="launch"/> of this turn as its readers take it, the same object for the same one.</summary>
        internal IAimedLaunch Of(in MoonLaunch launch)
        {
            if (launches.TryGetValue(launch, out OneLaunch one))
                return one;
            if (launches.Count >= SurfacesKept)
                launches.Clear();
            return launches[launch] = new OneLaunch(this, launch);
        }

        private readonly Dictionary<SurfaceKey, AimedSurface> surfaces = new Dictionary<SurfaceKey, AimedSurface>();
        private const int SurfacesKept = 128;
        private TrajectoryMath.BoundaryFrame.BodyRotation planetBody;

        /// <summary>
        /// The orbits recording <paramref name="recordingId"/> is drawn on by <paramref name="launch"/>, about the unturned planet, and
        /// <paramref name="coasts"/>, the aimed ones alone. False when none of its orbits is aimed again.
        /// <paramref name="recorded"/> may be the answer itself. Pure.
        /// </summary>
        internal bool TryGetAimedSegments(
            string recordingId, List<OrbitSegment> recorded, in MoonLaunch launch,
            out List<OrbitSegment> segments, out List<OrbitSegment> coasts)
        {
            AimedSurface surface = SurfaceOf(recordingId, recorded, launch);
            segments = surface?.Segments;
            coasts = surface?.DrawnCoasts;
            return segments != null && (coasts.Count > 0 || !ReferenceEquals(segments, surface.Recorded));
        }

        /// <summary><paramref name="recorded"/> as that launch draws it, or itself. Pure.</summary>
        internal IPlaybackTrajectory AimedTrajectory(IPlaybackTrajectory recorded, in MoonLaunch launch)
        {
            AimedSurface surface = recorded == null ? null
                : SurfaceOf(recorded.RecordingId, recorded.OrbitSegments, launch);
            if (surface?.Coasts == null)
                return recorded;
            if (!ReferenceEquals(surface.Inner, recorded))
            {
                surface.Inner = recorded;
                List<TrackSection> sections = AimedCoast.Replace(recorded.TrackSections, surface.Coasts, planetBody, surface.JointUTs);
                List<TrajectoryPoint> points = AimedCoast.Replace(recorded.Points, surface.Coasts, planetBody, surface.JointUTs);
                if (surface.Rider != null)
                {
                    points = BesideTheCarrier(points ?? recorded.Points, recorded.TrackSections, surface);
                    sections = BesideTheCarrier(sections ?? recorded.TrackSections, surface);
                }
                if (surface.Tilts != null)
                {
                    points = Tilted(points ?? recorded.Points, recorded.TrackSections, surface.Tilts);
                    sections = Tilted(sections ?? recorded.TrackSections, surface.Tilts);
                }
                bool asRecorded = ReferenceEquals(surface.Segments, recorded.OrbitSegments) && surface.Coasts.Count == 0
                    && ReferenceEquals(sections, recorded.TrackSections) && ReferenceEquals(points, recorded.Points);
                surface.Trajectory = asRecorded ? recorded : new ReaimedPieceTrajectory(recorded, new OrbitArrivalTurn.TurnedPieceSurface
                {
                    Segments = surface.Segments, Sections = sections, Points = points,
                }, 0.0, new TurnedBodies { Tilts = surface.Tilts }) { CoastBridges = surface.Bridges
                    ?? (surface.JointUTs.Count != 0 ? null : surface.Tilts == null ? CoastBridgePlayback.Bridges(recorded)
                        : Tilted(CoastBridgePlayback.Bridges(recorded), surface.Tilts)) };
            }
            return surface.Trajectory;
        }

        private AimedSurface SurfaceOf(string recordingId, List<OrbitSegment> recorded, in MoonLaunch launch)
        {
            if (bends == null || recordingId == null || !Finite(launch.OffsetSeconds))
                return null;
            IReadOnlyDictionary<string, ITiltedTurn> tilt = TiltsOf(launch);
            if (!bends.TryGetBendsOf(recordingId, out MoonBends.Drawn drawn) && tilt == null)
                return null;
            var key = new SurfaceKey(recordingId, launch);
            if (surfaces.TryGetValue(key, out AimedSurface surface)
                && (ReferenceEquals(surface.Recorded, recorded) || ReferenceEquals(surface.Segments, recorded)))
                return surface;
            if (surfaces.Count >= SurfacesKept)
                surfaces.Clear();
            surface = new AimedSurface { Recorded = recorded };
            if (TryAim(launch, out MoonBend.Aim[] aimed) && drawn == null)
            {
                // A ship that stays round the moon, or a later piece of one: no coast of its own.
                surface.Coasts = surface.DrawnCoasts = new List<OrbitSegment>();
                surface.JointUTs = new List<double>();
                surface.Tilts = tilt;
                surface.Segments = Tilted(recorded, tilt);
            }
            else if (aimed != null)
            {
                var coasts = new List<OrbitSegment>();
                bool written = true;
                foreach (int b in drawn.Bends)
                    written &= bends.All[b].TryAddSegments(aimed[b], planetBody.BodyName, coasts);
                if (written)
                {
                    surface.Coasts = coasts;
                    surface.DrawnCoasts = tilt == null ? coasts : Tilted(coasts, tilt);
                    // Nothing is flown where a ship that goes free ends: its last sample is on the coast too.
                    surface.JointUTs = drawn.Bends.FindAll(b => bends.All[b].MeetsTheRecordedPath).ConvertAll(b => bends.All[b].JointUT);
                    // A hole is drawn on its conic, which is in the list too, for the map.
                    surface.Segments = coasts.Count == 0 ? recorded : TrajectoryMath.CloseEdgeHoles(AimedCoast.Replace(
                        UnrecordedCoastBridge.MergeForPlayback(recorded, drawn.Bridges), coasts, drawn.StartUT, drawn.EndUT));
                    surface.Tilts = tilt;
                    if (drawn.Rider != null)
                    {
                        surface.Rider = drawn.Rider;
                        for (int b = 0; b < aimed.Length; b++)
                            if (ReferenceEquals(bends.All[b], drawn.Rider.On))
                                surface.CarrierAim = aimed[b];
                    }
                    for (int i = 0; drawn.Bridges != null && i < drawn.Bridges.Count; i++)
                    {
                        OrbitSegment hole = drawn.Bridges[i];
                        surface.Bridges = surface.Bridges ?? new List<OrbitSegment>();
                        surface.Bridges.AddRange(AimedCoast.Replace(new[] { hole }, coasts, hole.startUT, hole.endUT));
                    }
                    if (tilt != null)
                    {
                        surface.Segments = Tilted(surface.Segments, tilt);
                        surface.Bridges = Tilted(surface.Bridges, tilt);
                    }
                    LogAimed(recordingId, launch.OffsetSeconds, drawn, aimed, tilt != null);
                }
            }
            surfaces[key] = surface;
            return surface;
        }

        // The samples of a ship from the instant it was let go until it is on an orbit of its own: as far from the other ship as
        // recorded, wherever that one is on its new coast. Not those that are metres beside a ship, which go where it is.
        private List<TrajectoryPoint> BesideTheCarrier(List<TrajectoryPoint> samples, List<TrackSection> flatIn, AimedSurface surface, bool besideAShip = false)
        {
            List<TrajectoryPoint> result = null;
            MoonBends.Rider rider = surface.Rider;
            for (int i = 0; samples != null && i < samples.Count; i++)
            {
                TrajectoryPoint p = samples[i];
                if (!rider.IsBefore(p.ut, besideAShip) || !(p.ut <= rider.On.EndUT)
                    || (flatIn != null && FlatPointFrameDispatch.Classify(flatIn, p, out _) != FlatPointFrame.BodyFixed)
                    || !rider.TryCarrierAt(p.ut, planetBody, out Vector3d was) || !rider.On.TryStateOn(surface.CarrierAim, p.ut, out Vector3d now, out _)
                    || !TrajectoryMath.BoundaryFrame.TryStoredFrameToBodyFixed(
                        MoonBends.StoredFrame(p, planetBody) + (now - was), planetBody, p.ut, out double lat, out double lon, out double alt))
                    continue;
                p.latitude = lat;
                p.longitude = lon;
                p.altitude = alt;
                (result = result ?? new List<TrajectoryPoint>(samples))[i] = p;
            }
            return result ?? samples;
        }

        private List<TrackSection> BesideTheCarrier(List<TrackSection> sections, AimedSurface surface)
        {
            List<TrackSection> result = null;
            for (int i = 0; sections != null && i < sections.Count; i++)
            {
                TrackSection s = sections[i];
                if (s.referenceFrame == ReferenceFrame.Relative)
                    s.bodyFixedFrames = BesideTheCarrier(s.bodyFixedFrames, null, surface, besideAShip: true);
                else
                    s.frames = BesideTheCarrier(s.frames, null, surface);
                if (!ReferenceEquals(s.frames, sections[i].frames) || !ReferenceEquals(s.bodyFixedFrames, sections[i].bodyFixedFrames))
                    (result = result ?? new List<TrackSection>(sections))[i] = s;
            }
            return result ?? sections;
        }

        /// <summary>
        /// For <paramref name="piece"/>, one of the orbits of <paramref name="recordingId"/> on a coast that
        /// <paramref name="launch"/> flies longer or shorter, how long before it and after it the ship is on the same
        /// orbit past the clock's change. False for every other orbit. Pure.
        /// </summary>
        internal bool TryGetStretchAt(
            string recordingId, in MoonLaunch launch, in OrbitSegment piece, out double beforeSeconds, out double afterSeconds)
        {
            beforeSeconds = afterSeconds = 0.0;
            if (bends == null || recordingId == null || !bends.TryGetBendsOf(recordingId, out MoonBends.Drawn drawn))
                return false;
            foreach (int b in drawn.Bends)
            {
                MoonBend bend = bends.All[b];
                double extra = launch.Of(bend.Leg).ExtraSeconds;
                if (extra == 0.0 || !(piece.startUT >= bend.StartUT) || !(piece.endUT <= bend.EndUT))
                    continue;
                if (Math.Abs(piece.endUT - bend.ChangesAtUT(extra)) <= SamePieceSeconds)
                    afterSeconds = Math.Min(bend.EndUT, drawn.EndUT) - piece.endUT + extra;
                else if (Math.Abs(piece.startUT - bend.ChangesAtUT(extra)) <= SamePieceSeconds)
                    beforeSeconds = piece.startUT - Math.Max(bend.StartUT, drawn.StartUT) + extra;
            }
            return beforeSeconds != 0.0 || afterSeconds != 0.0;
        }

        private const double SamePieceSeconds = 1e-3;

        private void LogAimed(string recordingId, double offsetSeconds, MoonBends.Drawn drawn, MoonBend.Aim[] aimed, bool tilted)
        {
            var ic = System.Globalization.CultureInfo.InvariantCulture;
            var parts = new List<string>();
            foreach (int b in drawn.Bends)
                parts.Add($"{(bends.All[b].Arrives ? "to" : "from")} the moon ut={bends.All[b].StartUT.ToString("F1", ic)}-" +
                    $"{bends.All[b].EndUT.ToString("F1", ic)} burn={aimed[b].BurnMetersPerSecond.ToString("F1", ic)}m/s " +
                    $"edgeStep={aimed[b].EdgeStep.ToString("F2", ic)}" +
                    (aimed[b].ExtraSeconds == 0.0 ? "" : $" extra={aimed[b].ExtraSeconds.ToString("F1", ic)}s"));
            ParsekLog.InfoRateLimited("Mission", "moon-aimed|" + recordingId + "|" + offsetSeconds.ToString("F0", ic),
                $"MoonTurn: rec={recordingId} launched {offsetSeconds.ToString("F1", ic)}s after the recorded flight is aimed again: " +
                string.Join("; ", parts.ToArray()) + (tilted ? "; the part at the station is turned into its orbit" : ""), 60.0);
        }
    }
}
