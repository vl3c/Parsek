using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using BodyRotation = Parsek.TrajectoryMath.BoundaryFrame.BodyRotation;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek
{
    /// <summary>
    /// The path of a loop's or route's ship while it flies beside a real station, for the map. The flight scene
    /// draws such a stretch from the real station (<c>ParsekFlightGhostPositioner.SettleBesideLiveStation</c>),
    /// which is never exactly where the recording had it. The line, the icon and the marker read body-fixed
    /// samples, so here each sample is put where the flight scene draws the ship at that sample's time
    /// (<see cref="StationLeaveBlend.Settle"/>, the one choice both make, and the approach's frame on the way to a
    /// dock), less the turn its reader adds.
    /// One instance per built <see cref="GhostPlaybackLogic.LoopUnitSet"/>.
    /// </summary>
    internal sealed partial class BesideStationPaths : IPathCrossOvers
    {
        /// <summary>A path is kept while the station stays this close to where the path has it: the line is
        /// made anew with every path, and a loaded station's orbit changes a little on every frame.</summary>
        internal const double KeptMeters = 100.0;
        // A loaded station's orbit trembles, and a dock many orbits ahead magnifies that past KeptMeters on every frame.
        // A stretch the ship is not on is made anew no sooner than this.
        private const double RenewSeconds = 10.0;
        private const int PathsKept = 64;

        // One section the ship flew beside a station.
        private sealed class Piece
        {
            internal List<TrackSection> Sections;
            internal int Index;
            // The ship's own section that holds the samples, and whether it is Absolute (a leave that was
            // recorded from the station's side, StationLeaveInversion, or a sample between two stretches).
            internal int OwnIndex;
            internal bool Absolute;
            // Whether the station's offsets were turned round for it: its readers turn it as the ship's own path.
            internal bool TurnedRound;
            // The station it was recorded beside, null when the flight has no recording of it.
            internal Recording Station;
            // The approach this section is a part of, or null. Its station can be another one: a ship on its way
            // was often recorded against the station it came from.
            internal LoopStationApproachPlan Approach;
            internal double StartUT, EndUT;
            internal double HandOverStartUT, HandOverEndUT;
            internal double StretchStartUT;
            internal double FarthestMeters;
        }

        private sealed class Pieces
        {
            internal List<TrackSection> Own;
            internal LoopStationApproachPlan Approach;
            internal bool FliesOn;
            internal List<Piece> List;
            internal string LogKey;
        }

        // A real station as it was read.
        private struct LiveStation
        {
            internal bool Found;
            internal OrbitSegment Elements;
            internal TwoBodyOrbit Orbit;
            // The top of the air there, or the ground.
            internal double LowestRadius;
            // Its surface-relative attitude at AttitudeUT; not a rotation when it was not read.
            internal Quaternion Attitude;
            internal double AttitudeUT;
            internal StartStationPhase Start;
        }

        // What a piece's samples were put in place with.
        private struct Setting
        {
            // The station of the piece and the one of the approach.
            internal LiveStation Beside, Met;
            internal BodyRotation Rotation;
            internal CelestialBody Body;
            // Live time less recorded time.
            internal double OffsetSeconds;
            // The turn the readers of the samples add, and the one the ship's own path is drawn with; they differ
            // where the station itself is not drawn turned (LoopTurnBack.AnchoredShiftFor).
            internal BodyFixedTurn Turn, OwnTurn;
            internal bool? Visits;
            // The wait the ship circles in now, its clock standing at HeadUT: every reader of a sample carries it
            // round that orbit, and no line is drawn.
            internal LoopCircling Circling;
            internal double HeadUT;
            // It circles before the stretch beside the station ends, and is beside the station up to then.
            internal bool StaysBeside;

            internal bool IsLive => Beside.Found || Met.Found;
        }

        private sealed class Path
        {
            internal List<TrackSection> Own;
            internal long AimedKey;
            // The moment it was last looked at: every map surface asks for it on every frame.
            internal double LiveUT, HeadUT, MadeUT;
            internal Setting[] Settings;
            internal List<TrackSection> Sections;
            internal List<TrajectoryPoint> Points;
            internal long Key;
            internal readonly UnrecordedCoastBridgeCache Bridges = new UnrecordedCoastBridgeCache();
        }

        private readonly IStationGeometrySource source;
        private readonly IReadOnlyList<RecordingTree> trees;
        // By row index: the committed ones, then those of the further ships of a flight (PlaybackRows).
        private readonly IReadOnlyList<Recording> rows;
        private readonly Dictionary<string, Pieces> piecesById = new Dictionary<string, Pieces>(StringComparer.Ordinal);
        private readonly Dictionary<(string id, long cycle), Path> paths = new Dictionary<(string id, long cycle), Path>();
        private readonly LoopTurnBackBodiesCache turnBodies = new LoopTurnBackBodiesCache();

        internal BesideStationPaths(
            IStationGeometrySource source, IReadOnlyList<RecordingTree> trees, IReadOnlyList<Recording> rows)
        {
            this.source = source;
            this.trees = trees;
            this.rows = rows;
        }

        /// <summary>
        /// <paramref name="aimed"/> (<paramref name="recorded"/>, or the view of it that the launch is aimed on)
        /// with its stretches beside a real station put there, or itself. <paramref name="headUT"/> is the recorded
        /// time the ship is drawn at, not a number for the map's own clock.
        /// </summary>
        internal Recording Drawn(
            GhostPlaybackLogic.LoopUnitSet units, int index, in GhostPlaybackLogic.LoopUnit unit,
            Recording recorded, Recording aimed, double liveUT, long copyCycle, double headUT)
        {
            bool copy = copyCycle != GhostPlaybackLogic.PrimaryCopyCycle;
            // Such a launch has a clock of its own, without waits.
            bool ownClock = copy || GhostPlaybackLogic.UnitMemberOverlaps(unit);
            Pieces pieces = PiecesOf(recorded, ownClock ? null : unit.StationApproachOf(index));
            if (pieces.List == null)
                return aimed;
            if (!GhostPlaybackLogic.TryComputeUnitLoopUT(unit, liveUT, out double loopUT, out long cycle))
                return aimed;
            if (double.IsNaN(headUT))
            {
                if (copy)
                    return aimed;
                headUT = GhostPlaybackLogic.ResolveTrackingStationSampleUT(
                    index, recorded.StartUT, recorded.EndUT, liveUT, units, out bool hidden);
                if (hidden)
                    headUT = loopUT;
            }
            if (copy)
                cycle = copyCycle;

            (string, long) key = (recorded.RecordingId, cycle);
            if (!paths.TryGetValue(key, out Path path) || !ReferenceEquals(path.Own, pieces.Own)
                || path.AimedKey != aimed.ViewPathKey)
                path = null;
            if (path != null && path.LiveUT == liveUT && path.HeadUT == headUT)
                return View(recorded, aimed, path);
            var settings = new Setting[pieces.List.Count];
            bool kept = path != null, onlyCircles = path?.Sections != null;
            for (int p = 0; p < settings.Length; p++)
            {
                Piece piece = pieces.List[p];
                bool here = headUT >= piece.StartUT && headUT <= piece.EndUT;
                double atUT = here ? headUT : 0.5 * (piece.StartUT + piece.EndUT);
                double offset = here || ownClock ? liveUT - headUT
                    : path != null ? path.Settings[p].OffsetSeconds
                    : OffsetAt(units, index, unit, recorded, cycle, liveUT, loopUT, atUT);
                bool asBefore = path != null && !here && !ownClock;
                settings[p] = Read(units, index, unit, recorded, piece, liveUT, atUT, offset, copy,
                    asBefore ? path.Settings[p] : (Setting?)null);
                bool stands = path != null && (IsKept(path.Settings[p], settings[p], piece, atUT, liveUT)
                    || (!here && liveUT >= path.MadeUT && liveUT - path.MadeUT < RenewSeconds && IsSameStation(path.Settings[p], settings[p])));
                kept = kept && stands;
                onlyCircles = onlyCircles && (stands || CirclesOn(path.Settings[p], settings[p], piece));
            }
            if (!kept && onlyCircles)
                Carry(index, unit, aimed, pieces, settings, path);
            else if (!kept)
            {
                path = Make(index, unit, recorded, aimed, pieces, settings);
                if (paths.Count >= PathsKept)
                    paths.Clear();
                paths[key] = path;
                path.MadeUT = liveUT;
            }
            path.LiveUT = liveUT;
            path.HeadUT = headUT;
            ParsekLog.VerboseRateLimitedComposed(LoopStationAnchor.Tag, pieces.LogKey,
                new PathLine { Recording = recorded.RecordingId, Cycle = cycle, Pieces = pieces, Path = path }, PathLineFormatter, 5.0);
            return View(recorded, aimed, path);
        }

        private static Recording View(Recording recorded, Recording aimed, Path path)
            => path.Sections == null ? aimed
                : recorded.CreateReadViewWithPath(path.Points ?? aimed.Points, aimed.OrbitSegments, path.Sections, path.Bridges, path.Key, aimed.ViewLeftOn);

        // ------------------------------------------------------------------ the stretches of a recording

        private Pieces PiecesOf(Recording rec, LoopStationApproachPlan approach)
        {
            bool fliesOn = IsDrawnOn(rec);
            if (piecesById.TryGetValue(rec.RecordingId ?? "", out Pieces known) && ReferenceEquals(known.Own, rec.TrackSections)
                && ReferenceEquals(known.Approach, approach) && known.FliesOn == fliesOn)
                return known;
            var found = new Pieces
            {
                Own = rec.TrackSections, Approach = approach, FliesOn = fliesOn,
                LogKey = ParsekLog.ComposeKey(LoopStationAnchor.Tag, "map-beside|" + rec.RecordingId),
            };
            piecesById[rec.RecordingId ?? ""] = found;
            return Find(found, rec, approach);
        }

        private Pieces Find(Pieces found, Recording rec, LoopStationApproachPlan approach)
        {
            // The rows of a further ship share the recording's samples; its tree knows the recording alone.
            rec = rec.ShipRowOf ?? rec;
            RecordingTree tree = TreeOf(rec.RecordingId);
            // A part that fell off is drawn on its own samples, whatever it fell from.
            if (tree == null || rec.TrackSections == null || source == null
                || !string.IsNullOrEmpty(rec.ParentAnchorRecordingId) || rec.LoopAnchorVesselId != 0u)
                return found;
            for (int k = 0; k < rec.TrackSections.Count; k++)
            {
                if (rec.TrackSections[k].referenceFrame != ReferenceFrame.Relative)
                    continue;
                Add(found, tree, rec, rec.TrackSections, k, k);
                if (!StationLeaveBlend.IsDrawnByItsNeighbours(rec.TrackSections, k + 1))
                    continue;
                TrackSection between = rec.TrackSections[k];
                between.startUT = rec.TrackSections[k + 1].startUT;
                between.endUT = rec.TrackSections[k + 1].endUT;
                between.bodyFixedFrames = rec.TrackSections[k + 1].frames;
                Add(found, tree, rec, new List<TrackSection>(rec.TrackSections) { [k + 1] = between }, k + 1, k + 1);
            }
            StationLeaveStretch leave = StationLeaveInversion.Derive(tree, rec, out _);
            for (int k = 0; leave != null && k < leave.Sections.Count; k++)
            {
                TrackSection s = leave.Sections[k];
                int own = s.referenceFrame != ReferenceFrame.Relative ? -1 : rec.TrackSections.FindIndex(
                    o => o.referenceFrame == ReferenceFrame.Absolute && ReferenceEquals(o.frames, s.bodyFixedFrames));
                if (own >= 0)
                    Add(found, tree, rec, leave.Sections, k, own, turned: true);
            }
            if (approach == null || !approach.IsTurnedRound || approach.AsRecorded)
                return found;
            for (int k = approach.SectionIndex; k <= approach.RunLastSectionIndex && k < rec.TrackSections.Count; k++)
            {
                TrackSection s = rec.TrackSections[k];
                s.referenceFrame = ReferenceFrame.Relative;
                s.startUT = Math.Max(s.startUT, approach.SectionStartUT);
                s.anchorRecordingId = null;
                s.anchorVesselId = approach.StationPid;
                s.bodyFixedFrames = s.frames;
                s.frames = approach.ReanchoredFrames;
                Add(found, tree, rec, new List<TrackSection>(rec.TrackSections) { [k] = s }, k, k, turned: true, onApproach: true);
            }
            return found;
        }

        private static void Add(
            Pieces to, RecordingTree tree, Recording rec, List<TrackSection> sections, int k, int own, bool turned = false,
            bool onApproach = false)
        {
            TrackSection s = sections[k];
            if (s.bodyFixedFrames == null || s.bodyFixedFrames.Count == 0 || s.frames == null || s.frames.Count == 0)
                return;
            LoopStationApproachPlan approach = to.Approach;
            if (approach != null && !onApproach && (turned || approach.AsRecorded || k < approach.SectionIndex
                || k > Math.Max(approach.SectionIndex, approach.LastSectionIndex)))
                approach = null;
            // The station's own piece, recorded from the ship that left it, stays where it was recorded.
            bool inTree = tree.Recordings.TryGetValue(GhostPlaybackLogic.NormalizeTurnBackAnchorId(s.anchorRecordingId) ?? "", out Recording station)
                && station != null && station.VesselPersistentId != 0u
                && (turned || !string.Equals(StationLeaveInversion.Derive(tree, station, out _)?.Station.RecordingId,
                    rec.RecordingId, StringComparison.Ordinal));
            if (!inTree && approach == null)
                return;
            var piece = new Piece
            {
                Sections = sections, Index = k, OwnIndex = own,
                Absolute = rec.TrackSections[own].referenceFrame == ReferenceFrame.Absolute,
                TurnedRound = turned, Station = inTree ? station : null, Approach = approach,
                StartUT = s.startUT, EndUT = s.endUT,
                StretchStartUT = StationLeaveBlend.StretchStartUT(sections, k, tree.Recordings),
            };
            if (!StationLeaveBlend.TryFindHandOver(sections, k, tree.Recordings, out piece.HandOverStartUT, out piece.HandOverEndUT,
                    to.FliesOn))
                piece.HandOverStartUT = piece.HandOverEndUT = double.PositiveInfinity;
            foreach (TrajectoryPoint p in s.frames) // metres along the station's own axes
                piece.FarthestMeters = Math.Max(piece.FarthestMeters,
                    Math.Sqrt(p.latitude * p.latitude + p.longitude * p.longitude + p.altitude * p.altitude));
            (to.List = to.List ?? new List<Piece>()).Add(piece);
        }

        // Whether the ship is drawn on from the end of its recording: on the orbit it was left on, or in its next recording.
        private bool IsDrawnOn(Recording rec)
            => PlaybackRows.FliesOnPastItsEnd(rec.RecordingId)
                || StationLeaveBlend.GoesOnAlone(rec, TreeOf((rec.ShipRowOf ?? rec).RecordingId)?.Recordings);

        private RecordingTree TreeOf(string recordingId)
        {
            for (int i = 0; trees != null && recordingId != null && i < trees.Count; i++)
                if (trees[i]?.Recordings != null && trees[i].Recordings.ContainsKey(recordingId))
                    return trees[i];
            return null;
        }

        // ------------------------------------------------------------------ where the station is

        // Live time less the map's recorded time when the launch reaches recorded time atUT, its waits and the
        // approach's time step included.
        private static double OffsetAt(
            GhostPlaybackLogic.LoopUnitSet units, int index, in GhostPlaybackLogic.LoopUnit unit, Recording rec,
            long cycle, double liveUT, double loopUT, double atUT)
        {
            double from = loopUT <= atUT ? liveUT : unit.Launches.LaunchUT(cycle);
            if (!GhostPlaybackLogic.TryResolveLiveUTAtLoopUT(unit, from, atUT, out double at))
                return liveUT - loopUT;
            double head = GhostPlaybackLogic.ResolveTrackingStationSampleUT(index, rec.StartUT, rec.EndUT, at, units, out bool hidden);
            return at - (hidden ? atUT : head);
        }

        private Setting Read(
            GhostPlaybackLogic.LoopUnitSet units, int index, in GhostPlaybackLogic.LoopUnit unit, Recording rec, Piece piece,
            double liveUT, double atUT, double offset, bool copy, Setting? before)
        {
            var now = new Setting { OffsetSeconds = offset };
            double then = atUT + offset;
            string bodyName = piece.Sections[piece.Index].bodyFixedFrames[0].bodyName;
            BodyRotation? rotation = source.BodyRotationOf(bodyName);
            now.Body = GhostMapPresence.FindBodyByName(bodyName);
            if (!rotation.HasValue || ReferenceEquals(now.Body, null))
                return now;
            now.Rotation = rotation.Value;
            // The flight scene binds a stretch of the ship's own tree by the vessel id alone.
            if (piece.Station != null && !GhostPlaybackLogic.HasCircledAwayFromStation(unit, then, atUT)
                && Array.IndexOf(GhostPlaybackLogic.LoopUnitSet.StationsAsRecordedAt(unit, atUT) ?? Array.Empty<uint>(), piece.Station.VesselPersistentId) < 0)
                now.Beside = ReadStation(piece.Station.VesselPersistentId, piece.Station.RecordedVesselGuid, now.Rotation, liveUT, byId: true);
            if (piece.Approach != null)
                now.Met = ReadStation(piece.Approach.StationPid, piece.Approach.StationGuid, now.Rotation, liveUT, byId: false);
            if (!now.IsLive)
                return now;
            StartStationPhase start = copy ? default(StartStationPhase)
                : GhostPlaybackEngine.ResolveCarrierStartStationPhase(unit, index, then);
            if (start.IsSet && piece.Station != null && start.Pid == piece.Station.VesselPersistentId)
                now.Beside.Start = start;
            now.StaysBeside = !copy && now.Beside.Found && StaysBeside(units, index, unit, liveUT, offset);
            if (before.HasValue && before.Value.IsLive)
            {
                now.Turn = before.Value.Turn;
                now.OwnTurn = before.Value.OwnTurn;
                now.Visits = before.Value.Visits;
                return now;
            }
            LoopTurnBack turnBack = GhostPlaybackLogic.ResolveSampleLoopTurnBack(index, then, atUT, rows, units, turnBodies);
            double knob = copy ? GhostPlaybackLogic.ResolveCopyMarkerShiftSeconds(index, atUT, units)
                : GhostPlaybackLogic.ComputeUnitMemberBodyFixedShiftSeconds(index, then, atUT, units);
            now.Turn = piece.TurnedRound ? turnBack.ShiftFor(bodyName, knob)
                : turnBack.AnchoredShiftFor(GhostPlaybackLogic.TurnBackAnchorKey(piece.Sections[piece.Index]), bodyName, knob);
            turnBack.ShadowSections = true;
            now.OwnTurn = turnBack.ShiftFor(bodyName, knob);
            now.Circling = string.Equals(turnBack.Circling?.Orbit.bodyName, bodyName, StringComparison.Ordinal) ? turnBack.Circling : null;
            now.HeadUT = atUT;
            if (piece.Station != null)
                now.Visits = units.VisitsLiveStation(rec.RecordingId, piece.Station.VesselPersistentId,
                    piece.Station.RecordedVesselGuid, piece.StretchStartUT, then, rows);
            return now;
        }

        // One on the ground stands where it stood.
        private LiveStation ReadStation(uint pid, string guid, in BodyRotation rotation, double liveUT, bool byId)
        {
            StationLiveOrbit live = source.ReadStationOrbit(pid, guid);
            if (!live.Found || live.OnSurface || (byId && live.VesselPid != pid && live.Match != LiveStationMatch.Part)
                || !string.Equals(live.Elements.bodyName, rotation.BodyName, StringComparison.Ordinal)
                || !TwoBodyOrbit.TryCreateFromSegmentStoredFrame(live.Elements, rotation.GravParameter, out TwoBodyOrbit orbit))
                return default(LiveStation);
            return new LiveStation
            {
                LowestRadius = rotation.Radius + (live.BodyHasAtmosphere ? live.BodyAtmosphereDepth : 0.0),
                Found = true, Elements = live.Elements, Orbit = orbit, Attitude = live.SurfaceAttitude, AttitudeUT = live.ReadUT > 0.0 ? live.ReadUT : liveUT,
            };
        }

        // The same wait a moment later: the ship's clock stands, only its place round the orbit is another.
        private static bool CirclesOn(in Setting old, in Setting now, Piece piece)
            => !piece.Absolute && old.Circling != null && now.Circling != null && old.HeadUT == now.HeadUT
                && IsSameStation(old, now) && old.Visits == now.Visits;

        private static bool IsSameStation(in Setting old, in Setting now)
            => old.Beside.Found == now.Beside.Found && old.Met.Found == now.Met.Found;

        private static bool IsKept(in Setting old, in Setting now, Piece piece, double atUT, double liveUT)
        {
            if (old.IsLive != now.IsLive)
                return false;
            return !now.IsLive
                || (old.Visits == now.Visits && old.StaysBeside == now.StaysBeside && old.Circling == null && now.Circling == null && IsKept(old.Turn, now.Turn, now) && IsKept(old.OwnTurn, now.OwnTurn, now)
                    && IsKept(old, old.Beside, now, now.Beside, piece, atUT, liveUT) && IsKept(old, old.Met, now, now.Met, piece, atUT, liveUT));
        }

        private static bool IsKept(
            in Setting old, in LiveStation was, in Setting now, in LiveStation station, Piece piece, double atUT, double liveUT)
        {
            if (was.Found != station.Found)
                return false;
            if (!station.Found)
                return true;
            if (!(PlaceAt(old, was, atUT, atUT + old.OffsetSeconds, out Vector3d before)
                && PlaceAt(now, station, atUT, atUT + now.OffsetSeconds, out Vector3d after) && (after - before).magnitude <= KeptMeters))
                return false;
            if (!IsRotation(station.Attitude) || !IsRotation(was.Attitude))
                return IsRotation(station.Attitude) == IsRotation(was.Attitude);
            return RadiansBetween(AttitudeAt(old, was, liveUT), AttitudeAt(now, station, liveUT)) * piece.FarthestMeters <= KeptMeters;
        }

        private static double RadiansBetween(Quaternion a, Quaternion b)
        {
            a = TrajectoryMath.PureNormalize(a);
            b = TrajectoryMath.PureNormalize(b);
            double dot = Math.Abs((double)a.x * b.x + (double)a.y * b.y + (double)a.z * b.z + (double)a.w * b.w);
            return 2.0 * Math.Acos(Math.Min(1.0, dot));
        }

        private static bool IsKept(BodyFixedTurn old, BodyFixedTurn now, in Setting s)
        {
            double turned = Math.Abs(TrajectoryMath.FrameTransform.RotationAngleAtUT(s.Body, now.Seconds - old.Seconds)) % 360.0;
            return old.WithSeconds(0.0).At(0.0).Equals(now.WithSeconds(0.0).At(0.0))
                && Math.Min(turned, 360.0 - turned) * Math.PI / 180.0 * (s.Beside.Found ? s.Beside : s.Met).Elements.semiMajorAxis <= KeptMeters;
        }

        private static bool IsRotation(Quaternion q) => q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w > 0.5f;

        // It keeps its attitude in space while the ground turns under it.
        private static Quaternion AttitudeAt(in Setting s, in LiveStation station, double liveUT)
            => new BodyFixedTurn(liveUT - station.AttitudeUT).TurnAttitude(station.Attitude, s.Body);

        // The body's own axes: longitude 0 on x, 90 on z, north on y, as surface-relative attitudes are held.
        private static Vector3d Local(double latDeg, double lonDeg, double radius)
        {
            const double deg = Math.PI / 180.0;
            double c = Math.Cos(latDeg * deg);
            return new Vector3d(c * Math.Cos(lonDeg * deg), Math.Sin(latDeg * deg), c * Math.Sin(lonDeg * deg)) * radius;
        }

        // Where the station stands over the turning ground at liveUT, when the ship is drawn at recorded time ut. A
        // start station is read as far on as the flight scene reads it (StartStationPhase).
        private static bool PlaceAt(in Setting s, in LiveStation station, double ut, double liveUT, out Vector3d local)
        {
            local = Vector3d.zero;
            double lead = station.Start.IsSet ? station.Start.LeadSeconds(ut, liveUT) : 0.0;
            if (!TrajectoryMath.BoundaryFrame.TryStoredFrameToBodyFixed(station.Orbit.GetPositionAtUT(liveUT + lead),
                    s.Rotation, liveUT, out double lat, out double lon, out double alt))
                return false;
            local = Local(lat, lon, s.Rotation.Radius + alt);
            return true;
        }

        // ------------------------------------------------------------------ the path

        private static Path Make(int index, in GhostPlaybackLogic.LoopUnit unit, Recording recorded, Recording aimed, Pieces pieces, Setting[] settings)
        {
            var path = new Path { Own = pieces.Own, AimedKey = aimed.ViewPathKey, Settings = settings, Key = aimed.ViewPathKey };
            Dictionary<double, TrajectoryPoint> flat = null;
            for (int p = 0; p < settings.Length; p++)
            {
                Piece piece = pieces.List[p];
                List<TrackSection> from = path.Sections ?? aimed.TrackSections;
                if (!settings[p].IsLive || from == null || piece.OwnIndex >= from.Count)
                    continue;
                TrackSection own = from[piece.OwnIndex];
                List<TrajectoryPoint> placed = Place(index, unit, piece, settings[p], piece.Absolute ? own.frames : own.bodyFixedFrames,
                    piece.Absolute && piece.EndUT < own.endUT ? piece.EndUT : double.PositiveInfinity, ref flat);
                if (placed == null)
                    continue;
                if (piece.Absolute)
                    own.frames = placed;
                else
                    own.bodyFixedFrames = placed;
                path.Sections = path.Sections ?? new List<TrackSection>(aimed.TrackSections);
                path.Sections[piece.OwnIndex] = own;
                unchecked
                {
                    path.Key = path.Key * 1000003L ^ BitConverter.DoubleToInt64Bits(settings[p].OffsetSeconds);
                    path.Key = path.Key * 1000003L ^ BitConverter.DoubleToInt64Bits(placed[placed.Count - 1].longitude);
                    path.Key = path.Key * 1000003L ^ BitConverter.DoubleToInt64Bits(placed[0].longitude) | 1L;
                }
            }
            // The flat list holds the samples of an Absolute section a second time.
            for (int i = 0; flat != null && aimed.Points != null && i < aimed.Points.Count; i++)
            {
                TrajectoryPoint point = aimed.Points[i];
                if (!flat.TryGetValue(point.ut, out TrajectoryPoint placed)
                    || FlatPointFrameDispatch.Classify(aimed.TrackSections, point, out _) != FlatPointFrame.BodyFixed)
                    continue;
                path.Points = path.Points ?? new List<TrajectoryPoint>(aimed.Points);
                path.Points[i] = placed;
            }
            return path;
        }

        // A wait lasts for many orbits, so the path is not made anew for it: the samples round the head are put in place
        // again in the lists it has, and its key, with the line made from it, stays. No line is drawn of a ship that
        // circles.
        private static void Carry(
            int index, in GhostPlaybackLogic.LoopUnit unit, Recording aimed, Pieces pieces, Setting[] settings, Path path)
        {
            for (int p = 0; p < settings.Length; p++)
            {
                if (settings[p].Circling == null)
                    continue;
                Piece piece = pieces.List[p];
                path.Settings[p] = settings[p];
                List<TrajectoryPoint> own = aimed.TrackSections[piece.OwnIndex].bodyFixedFrames;
                TrackSection drawn = path.Sections[piece.OwnIndex];
                bool shared = ReferenceEquals(drawn.bodyFixedFrames, own);
                for (int i = 0; i < own.Count; i++)
                {
                    TrajectoryPoint sample = own[i];
                    if (IsAwayFromHead(own, i, settings[p].HeadUT))
                        continue;
                    bool placed = TryPlace(index, unit, piece, settings[p], own, ref sample);
                    if (shared && placed)
                    {
                        drawn.bodyFixedFrames = new List<TrajectoryPoint>(own);
                        path.Sections[piece.OwnIndex] = drawn;
                        shared = false;
                    }
                    if (!shared)
                        drawn.bodyFixedFrames[i] = sample;
                }
            }
        }

        // The two samples round the head are all that is read while the ship circles.
        private static bool IsAwayFromHead(List<TrajectoryPoint> own, int i, double headUT)
            => (i + 1 < own.Count && own[i + 1].ut < headUT) || (i > 0 && own[i - 1].ut > headUT);

        // untilUT: where the stretch ends inside its section. One sample may lie just outside the section and is
        // still what its first or last instants are drawn from.
        private static List<TrajectoryPoint> Place(
            int index, in GhostPlaybackLogic.LoopUnit unit, Piece piece, in Setting s, List<TrajectoryPoint> own, double untilUT,
            ref Dictionary<double, TrajectoryPoint> flat)
        {
            List<TrajectoryPoint> result = null;
            for (int i = 0; own != null && i < own.Count; i++)
            {
                TrajectoryPoint p = own[i];
                if (s.Circling != null && IsAwayFromHead(own, i, s.HeadUT))
                    continue;
                if (p.ut > untilUT || !TryPlace(index, unit, piece, s, own, ref p))
                    continue;
                result = result ?? new List<TrajectoryPoint>(own);
                result[i] = p;
                if (piece.Absolute)
                    (flat = flat ?? new Dictionary<double, TrajectoryPoint>())[p.ut] = p;
            }
            return result;
        }

        // False for a sample that stays: the ship is on its own path there.
        private static bool TryPlace(
            int index, in GhostPlaybackLogic.LoopUnit unit, Piece piece, in Setting s, List<TrajectoryPoint> own, ref TrajectoryPoint p)
        {
            double liveUT = p.ut + s.OffsetSeconds;
            // On an approach the flight scene draws the ship at the frame's own time, not at the map's.
            double drawnUT = p.ut, besideUT = p.ut, onStation = 0.0;
            LoopStationApproachFrame frame = default(LoopStationApproachFrame);
            if (s.Met.Found && TryReadClock(unit, p.ut, liveUT, out double clockUT, out double loopUT))
            {
                frame = GhostPlaybackEngine.ResolveStationApproachFrame(unit, index, clockUT, loopUT);
                if (frame.IsLiveStretch || frame.Stretch == StationApproachStretch.Docked)
                {
                    drawnUT = frame.PositionUT;
                    besideUT = frame.BesideUT;
                    onStation = frame.IsLiveStretch ? frame.Weight : 1.0;
                }
            }
            if ((!s.Beside.Found && onStation == 0.0) || !string.Equals(p.bodyName, s.Rotation.BodyName, StringComparison.Ordinal))
                return false;

            BodyFixedTurn turn = s.Turn.At(p.ut);
            Vector3d ship = Vector3d.zero;
            if (onStation < 1.0 && !TryStand(piece, s, own, drawnUT, liveUT,
                    s.OwnTurn.WithSeconds(s.OwnTurn.Seconds + p.ut - drawnUT).At(drawnUT), turn, out ship))
                return false;
            if (s.Circling != null && onStation < 1.0)
            {
                if (!TryCarry(s, s.Circling.HoldUT + frame.CoastLeadSeconds, out LoopCirclingCarry round))
                    return false;
                ship = round.Place(Vector3d.zero, ship);
            }
            if (onStation > 0.0)
            {
                Vector3d offset;
                bool have = frame.IsReanchored
                    ? LoopStationAnchor.TryInterpolateRelativeOffset(frame.ReanchoredFrames, besideUT, out offset, out _)
                    : LoopStationAnchor.TryInterpolateRunOffset(piece.Sections, frame.SectionIndex, frame.RunLastSectionIndex, besideUT, out offset, out _);
                if (!have || !IsRotation(s.Met.Attitude) || !PlaceAt(s, s.Met, drawnUT, liveUT, out Vector3d station))
                    return false;
                ship = LoopStationAnchor.BlendPosition(ship,
                    TrajectoryMath.ResolveRelativePlaybackPosition(station, AttitudeAt(s, s.Met, liveUT), offset.x, offset.y, offset.z), onStation);
            }
            if (s.Circling != null)
            {
                if (!TryCarry(s, s.Circling.OrbitUT, out LoopCirclingCarry readers))
                    return false;
                ship = readers.PlaceBack(Vector3d.zero, ship);
            }
            double radius = ship.magnitude;
            if (!(radius > 0.0) || double.IsInfinity(radius))
                return false;
            double lat = Math.Asin(Math.Max(-1.0, Math.Min(1.0, ship.y / radius))) * 180.0 / Math.PI;
            double lon = Math.Atan2(ship.z, ship.x) * 180.0 / Math.PI;
            turn.TurnPlaceBack(ref lat, ref lon, s.Body);
            p.latitude = lat;
            p.longitude = lon;
            p.altitude = radius - s.Rotation.Radius;
            return true;
        }

        // A launch that ends with its dock, as a supply run does, may be followed by the next at that very instant: the clock of
        // the last sample is already the next launch's then.
        private static bool TryReadClock(
            in GhostPlaybackLogic.LoopUnit unit, double recordedUT, double liveUT, out double clockUT, out double loopUT)
        {
            const double justBefore = 1e-3;
            clockUT = liveUT;
            if (!GhostPlaybackLogic.TryComputeUnitLoopUT(unit, liveUT, out loopUT, out long cycle))
                return false;
            if (GhostPlaybackLogic.TryComputeUnitLoopUT(unit, liveUT - justBefore, out double before, out long last) && last != cycle
                && Math.Abs(before - recordedUT) < Math.Abs(loopUT - recordedUT))
            {
                clockUT = liveUT - justBefore;
                loopUT = before;
            }
            return true;
        }

        // The way round the circling orbit from the held instant to orbitUT, in the body's own axes as the ship's
        // samples of the held instant are drawn.
        private static bool TryCarry(in Setting s, double orbitUT, out LoopCirclingCarry carry)
        {
            carry = default(LoopCirclingCarry);
            double at = s.Circling.HoldUT;
            if (!TwoBodyOrbit.TryCreateFromSegmentStoredFrame(s.Circling.Orbit, s.Rotation.GravParameter, out TwoBodyOrbit orbit)
                || !TwoBodyOrbit.TryCreateFromSegmentStoredFrame(s.Circling.DrawnFrom, s.Rotation.GravParameter, out TwoBodyOrbit drawn))
                return false;
            drawn.GetStateAtUT(at, out Vector3d from, out Vector3d along);
            orbit.GetStateAtUT(orbitUT, out Vector3d to, out Vector3d velocity);
            from += s.Circling.PathAside(from, along);
            to += s.Circling.AsideAt(orbitUT, to, velocity);
            BodyFixedTurn turn = s.OwnTurn.At(at);
            return TryLower(from, at, s, turn, out from) && TryLower(along, at, s, turn, out along)
                && TryLower(to, at, s, turn, out to) && TryLower(velocity, at, s, turn, out velocity)
                && LoopCirclingCarry.TryCreate(from, along, to, velocity, out carry);
        }

        private static bool TryLower(Vector3d stored, double ut, in Setting s, BodyFixedTurn turn, out Vector3d local)
        {
            local = Vector3d.zero;
            if (!TrajectoryMath.BoundaryFrame.TryStoredFrameToBodyFixed(stored, s.Rotation, ut, out double lat, out double lon, out double alt))
                return false;
            turn.TurnPlace(ref lat, ref lon, s.Body);
            local = Local(lat, lon, s.Rotation.Radius + alt);
            return true;
        }

        // Where the ship stands at recorded time ut when no approach draws it: beside the station, on its own path,
        // or between the two. False when that is where the reader of the sample puts it by itself.
        private static bool TryStand(
            Piece piece, in Setting s, List<TrajectoryPoint> own, double ut, double liveUT, BodyFixedTurn ownTurn, BodyFixedTurn turn,
            out Vector3d ship)
        {
            ship = Vector3d.zero;
            if (!TryOwnPlace(own, ut, s, ownTurn, out Vector3d ownShip, out Quaternion ownShipAttitude))
                return false;
            if (!s.Beside.Found)
            {
                ship = ownShip;
                return true;
            }
            if (!LoopStationAnchor.TryInterpolateRelativeOffset(piece.Sections[piece.Index].frames, ut, out Vector3d offset, out Quaternion relative)
                || !PlaceAt(s, s.Beside, ut, liveUT, out Vector3d place))
                return false;
            Vector3d ownPlace = AnchorOf(ownShip, ownShipAttitude, offset, relative, out Quaternion ownAttitude);
            Quaternion attitude = IsRotation(s.Beside.Attitude) ? AttitudeAt(s, s.Beside, liveUT) : ownAttitude;
            double weight = s.StaysBeside ? 1.0 : StationLeaveBlend.LiveWeight(ut, piece.HandOverStartUT, piece.HandOverEndUT);
            if (StationLeaveBlend.Settle(weight, s.Visits, ownPlace, ownAttitude, ref place, ref attitude, out _) == StationLeaveBlend.Side.OwnPath
                && turn.Equals(ownTurn))
                return false;
            ship = TrajectoryMath.ResolveRelativePlaybackPosition(place, attitude, offset.x, offset.y, offset.z);
            return true;
        }

        // Where the ship's own path has the station it was recorded beside.
        private static Vector3d AnchorOf(Vector3d ship, Quaternion shipAttitude, Vector3d offset, Quaternion relative, out Quaternion attitude)
        {
            attitude = TrajectoryMath.PureMultiply(shipAttitude, TrajectoryMath.PureInverse(TrajectoryMath.PureNormalize(relative)));
            return TrajectoryMath.ResolveRelativePlaybackPosition(ship, attitude, -offset.x, -offset.y, -offset.z);
        }

        // The ship on its own body-fixed samples at recorded time ut, turned as the flight scene turns them.
        private static bool TryOwnPlace(
            List<TrajectoryPoint> own, double ut, in Setting s, BodyFixedTurn turn, out Vector3d place, out Quaternion attitude)
        {
            place = Vector3d.zero;
            attitude = Quaternion.identity;
            int cached = 0;
            bool between = TrajectoryMath.InterpolatePoints(own, ref cached, ut, out TrajectoryPoint a, out TrajectoryPoint b, out float t);
            if (!string.Equals(a.bodyName, s.Rotation.BodyName, StringComparison.Ordinal))
                return false;
            place = Turned(a, s, turn);
            Quaternion surface = TrajectoryMath.SanitizeQuaternion(a.rotation);
            if (between && t > 0f)
            {
                place = LoopStationAnchor.BlendPosition(place, Turned(b, s, turn), t);
                surface = TrajectoryMath.PureSlerp(a.rotation, b.rotation, t);
            }
            attitude = turn.TurnAttitude(surface, s.Body);
            return true;
        }

        private static Vector3d Turned(TrajectoryPoint p, in Setting s, BodyFixedTurn turn)
        {
            double lat = p.latitude, lon = p.longitude;
            turn.TurnPlace(ref lat, ref lon, s.Body);
            return Local(lat, lon, s.Rotation.Radius + p.altitude);
        }

        private struct PathLine
        {
            internal string Recording;
            internal long Cycle;
            internal Pieces Pieces;
            internal Path Path;
        }

        // Composed only when it prints: every map surface comes by on every frame.
        private static readonly Func<PathLine, string> PathLineFormatter = l =>
        {
            Path path = l.Path;
            int live = 0;
            double apart = double.NaN;
            for (int i = 0; i < path.Settings.Length; i++)
            {
                live += path.Settings[i].IsLive ? 1 : 0;
                Piece piece = l.Pieces.List[i];
                if (path.Settings[i].IsLive && path.Sections != null && path.HeadUT >= piece.StartUT && path.HeadUT <= piece.EndUT)
                    apart = MetersFromStation(piece, path.Settings[i], path.Sections[piece.OwnIndex], path.HeadUT);
            }
            var ic = CultureInfo.InvariantCulture;
            return "map path beside the station: rec=" + l.Recording + " launch=" + l.Cycle.ToString(ic)
                + " ut=" + path.LiveUT.ToString("F2", ic) + " head=" + path.HeadUT.ToString("F2", ic)
                + " stretches=" + l.Pieces.List.Count.ToString(ic) + " live=" + live.ToString(ic)
                + (path.Sections == null ? " drawn as recorded" : " drawn beside it")
                + (double.IsNaN(apart) ? "" : " fromStation=" + apart.ToString("F1", ic) + "m");
        };

        // How far from the live station a reader of the path puts the ship at the sample next to the head. Not a
        // number while it circles: the readers carry it on from there.
        private static double MetersFromStation(Piece piece, in Setting s, TrackSection drawn, double headUT)
        {
            List<TrajectoryPoint> samples = piece.Absolute ? drawn.frames : drawn.bodyFixedFrames;
            LiveStation station = s.Met.Found ? s.Met : s.Beside;
            if (samples == null || samples.Count == 0 || s.Circling != null)
                return double.NaN;
            TrajectoryPoint near = samples[0];
            foreach (TrajectoryPoint p in samples)
                if (Math.Abs(p.ut - headUT) < Math.Abs(near.ut - headUT))
                    near = p;
            return PlaceAt(s, station, near.ut, near.ut + s.OffsetSeconds, out Vector3d place)
                ? (Turned(near, s, s.Turn.At(near.ut)) - place).magnitude : double.NaN;
        }
    }
}
