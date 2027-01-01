using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using BodyRotation = Parsek.TrajectoryMath.BoundaryFrame.BodyRotation;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek
{
    // The first coast after an undock from a real station, for each launch (StationLeaveCoast): read here because the
    // stretches a ship was recorded beside a station, the live station and the turn of the launch are.
    internal sealed partial class BesideStationPaths
    {
        // The clock of the launch may not stand or skip while the ship is beside the station.
        private const double SameClockSeconds = 0.01;
        // A ship that waits goes round the orbit it is on then: that has to be its own again.
        private const double BeforeWaitSeconds = 1.0;
        private const int LeavesKept = 64;

        // The stretch beside a station that a recording starts with.
        private sealed class LeaveStretch
        {
            internal List<TrackSection> Own;
            internal List<Piece> Pieces;
            internal double StartUT, EndUT;
            // Whether the ship is drawn on from the end of its recording (StationLeaveBlend.IsDrawnOn).
            internal bool FliesOn;
        }

        private sealed class AimedLeave
        {
            internal StationLeaveCoast Coast;
            internal LeaveStretch Stretch;
            // The same coast in the recordings the ship goes on in, by row.
            internal Dictionary<int, StationLeaveCoast> Later;
            internal string RecordingId;
            internal uint StationPid;
            internal string StationGuid;
            // The station's orbit as it was last looked at, and the one it was aimed with.
            internal LiveStation Seen, Station;
            internal BodyRotation Rotation;
            // Live times: the undock, the end of the stretch beside the station, and when it was aimed.
            internal double UndockUT = double.NaN, LeaveUT = double.NaN, MadeUT = double.NaN;
            // For a launch that begins to circle while it is beside the station: the recorded time of that wait, and how far
            // from its own orbit the ship is then, along the orbit's axes (LoopCircling). OffsetSeconds: live time less recorded
            // time up to there.
            internal double WaitUT = double.NaN, OffsetSeconds = double.NaN;
            internal Vector3d Aside;
            internal CelestialBody Body;
            internal double BesideMeters;

            internal bool Circles => !double.IsNaN(WaitUT);
            // When the ship is on a way of its own, whatever the station does then.
            internal double OnItsWayUT => Circles ? WaitUT + OffsetSeconds : UndockUT;
        }

        private readonly Dictionary<string, LeaveStretch> leaveStretches = new Dictionary<string, LeaveStretch>(StringComparer.Ordinal);
        private readonly Dictionary<(string id, double launchUT), AimedLeave> leaves = new Dictionary<(string id, double launchUT), AimedLeave>();
        private bool aiming;

        /// <summary>Whether row <paramref name="index"/> starts with a stretch beside a station, or goes on from one that does, so that
        /// a launch may have its first coast after it aimed (<see cref="LeaveOf"/>).</summary>
        internal bool LeavesAStation(in GhostPlaybackLogic.LoopUnit unit, int index) => LeavesAStation(index) || LeftInRow(unit, index) >= 0;

        private bool LeavesAStation(int index)
            => rows != null && index >= 0 && index < rows.Count && rows[index] != null && StretchOf(rows[index]) != null;

        private LeaveStretch StretchOf(Recording rec)
        {
            string id = rec.RecordingId ?? "";
            bool fliesOn = rec.TrackSections?.Count > 0 && rec.TrackSections[rec.TrackSections.Count - 1].referenceFrame == ReferenceFrame.Relative
                && IsDrawnOn(rec);
            if (leaveStretches.TryGetValue(id, out LeaveStretch known) && ReferenceEquals(known.Own, rec.TrackSections) && known.FliesOn == fliesOn)
                return known.Pieces == null ? null : known;
            var stretch = new LeaveStretch { Own = rec.TrackSections, FliesOn = fliesOn };
            leaveStretches[id] = stretch;
            List<Piece> all = Find(new Pieces { Own = rec.TrackSections, FliesOn = fliesOn }, rec, null).List;
            double start = rec.TrackSections != null && rec.TrackSections.Count > 0 ? rec.TrackSections[0].startUT : double.NaN;
            foreach (Piece piece in all ?? new List<Piece>())
                if (piece.Station != null && !double.IsInfinity(piece.HandOverEndUT)
                    && Math.Abs(piece.StretchStartUT - start) <= LoopStationAnchor.RunGapToleranceSeconds)
                {
                    (stretch.Pieces = stretch.Pieces ?? new List<Piece>()).Add(piece);
                    stretch.StartUT = piece.StretchStartUT;
                    stretch.EndUT = piece.HandOverEndUT;
                }
            return stretch.Pieces == null ? null : stretch;
        }

        /// <summary>
        /// How launch <paramref name="copyCycle"/> (or the primary's at <paramref name="liveUT"/>) of row
        /// <paramref name="index"/> leaves the station its recording starts beside, or null when it goes over to its own
        /// path beside it (<see cref="StationLeaveBlend"/>). The same object for the same launch. A copy with a clock of
        /// its own has none.
        /// </summary>
        internal StationLeaveCoast LeaveOf(
            GhostPlaybackLogic.LoopUnitSet units, int index, in GhostPlaybackLogic.LoopUnit unit, double liveUT, long copyCycle)
        {
            StationLeaveCoast own = AimedLeaveOf(units, index, unit, liveUT, copyCycle)?.Coast;
            if (own != null || aiming)
                return own;
            int left = LeftInRow(unit, index);
            StationLeaveCoast coast = null;
            return left >= 0 && AimedLeaveOf(units, left, unit, liveUT, copyCycle)?.Later?.TryGetValue(index, out coast) == true ? coast : null;
        }

        /// <summary>
        /// How far beside the orbit it circles on the ship of row <paramref name="index"/> is when the wait at recorded time
        /// <paramref name="waitUT"/> begins, along that orbit's axes (<see cref="OrbitPointJoin.ToFrame"/>): a wait can begin while
        /// the ship is still drawn beside the real station it left, which is up to a few kilometres from where the launch has
        /// its own path. Zero for any other wait.
        /// </summary>
        internal Vector3d AsideAtWait(
            GhostPlaybackLogic.LoopUnitSet units, int index, in GhostPlaybackLogic.LoopUnit unit, double liveUT, double waitUT)
        {
            AimedLeave leave = AimedLeaveOf(units, index, unit, liveUT, GhostPlaybackLogic.PrimaryCopyCycle);
            return leave != null && leave.WaitUT == waitUT ? leave.Aside : Vector3d.zero;
        }

        private AimedLeave AimedLeaveOf(
            GhostPlaybackLogic.LoopUnitSet units, int index, in GhostPlaybackLogic.LoopUnit unit, double liveUT, long copyCycle)
        {
            // What is asked for while one is aimed is the path without it.
            if (aiming || !LeavesAStation(index) || GhostPlaybackLogic.UnitMemberOverlaps(unit))
                return null;
            long cycle = copyCycle;
            if (cycle == GhostPlaybackLogic.PrimaryCopyCycle
                && (double.IsNaN(liveUT) || !GhostPlaybackLogic.TryComputeUnitLoopUT(unit, liveUT, out _, out cycle)))
                return null;
            double launchUT = unit.Launches.LaunchUT(cycle);
            Recording rec = rows[index];
            if (double.IsNaN(launchUT))
                return null;
            (string, double) key = (rec.RecordingId, launchUT);
            LeaveStretch stretch = StretchOf(rec);
            if (leaves.TryGetValue(key, out AimedLeave leave) && !ReferenceEquals(leave.Stretch, stretch))
                leave = null;
            if (leave != null && !IsDue(leave, liveUT))
                return leave;
            if (leave != null && Stands(leave, liveUT))
            {
                leave.MadeUT = liveUT;
                NoteUnderWay(leave);
                return leave;
            }
            aiming = true;
            try
            {
                leave = Aim(units, index, unit, rec, cycle, launchUT, liveUT);
            }
            finally
            {
                aiming = false;
            }
            if (leaves.Count >= LeavesKept && !leaves.ContainsKey(key))
                leaves.Clear();
            leaves[key] = leave;
            NoteUnderWay(leave);
            return leave;
        }

        // A loaded station's orbit trembles and a player may move or turn one, so a leave ahead is looked at again now and then,
        // and at the undock, or when the ship begins to circle. From there on it is on its way.
        private static bool IsDue(AimedLeave leave, double liveUT)
        {
            if (double.IsNaN(liveUT) || double.IsNaN(leave.UndockUT))
                return false;
            return double.IsNaN(leave.MadeUT) || liveUT < leave.MadeUT || (leave.MadeUT < leave.UndockUT && liveUT >= leave.UndockUT)
                || (liveUT < leave.OnItsWayUT ? liveUT - leave.MadeUT >= RenewSeconds : leave.MadeUT < leave.OnItsWayUT);
        }

        // The station is where it was when the leave was aimed. The line on the map is made anew with every coast.
        private bool Stands(AimedLeave leave, double liveUT)
        {
            // Refused over the recording or the clock, which no station changes.
            if (leave.Rotation.BodyName == null)
                return true;
            LiveStation now = ReadStation(leave.StationPid, leave.StationGuid, leave.Rotation, liveUT, byId: true);
            double kept = liveUT < leave.UndockUT ? KeptMeters : StepMeters;
            return now.Found == leave.Seen.Found && (!now.Found
                || ((now.Orbit.GetPositionAtUT(leave.LeaveUT) - leave.Seen.Orbit.GetPositionAtUT(leave.LeaveUT)).magnitude <= kept
                    && (!leave.Circles || TurnedMeters(leave, now) <= kept)));
        }

        // How far the station's turning since the leave was aimed moves a ship that stands beside it when it begins to circle.
        private static double TurnedMeters(AimedLeave leave, in LiveStation now)
        {
            if (!IsRotation(now.Attitude) || !IsRotation(leave.Seen.Attitude))
                return IsRotation(now.Attitude) == IsRotation(leave.Seen.Attitude) ? 0.0 : double.PositiveInfinity;
            var s = new Setting { Body = leave.Body };
            return RadiansBetween(AttitudeAt(s, leave.Seen, leave.OnItsWayUT), AttitudeAt(s, now, leave.OnItsWayUT)) * leave.BesideMeters;
        }

        // The launch circles before the stretch beside the station ends, so up to there it does not go over to its own path yet.
        private bool StaysBeside(
            GhostPlaybackLogic.LoopUnitSet units, int index, in GhostPlaybackLogic.LoopUnit unit, double liveUT, double offset)
        {
            AimedLeave leave = AimedLeaveOf(units, index, unit, liveUT, GhostPlaybackLogic.PrimaryCopyCycle);
            return leave != null && leave.Circles && Math.Abs(offset - leave.OffsetSeconds) <= SameClockSeconds;
        }

        /// <summary>Whether the ship drawn at recorded time <paramref name="ut"/> begins to circle beside the station it left
        /// (<see cref="StartToCircle"/>), at recorded time <paramref name="waitUT"/>: it stays beside it up to then.</summary>
        internal bool TryGetWaitBeside(
            string recordingId, uint stationPid, double ut, double liveUT, out double undockUT, out double waitUT)
        {
            foreach (AimedLeave leave in leaves.Values)
                if (leave.Circles && leave.StationPid == stationPid && string.Equals(leave.RecordingId, recordingId, StringComparison.Ordinal)
                    && ut <= leave.WaitUT + 1e-6 && Math.Abs(liveUT - ut - leave.OffsetSeconds) <= SameClockSeconds)
                {
                    waitUT = leave.WaitUT;
                    undockUT = leave.UndockUT - leave.OffsetSeconds;
                    return true;
                }
            undockUT = waitUT = double.NaN;
            return false;
        }

        /// <summary>The place, over the turning ground, of the station that the ship drawn at recorded time
        /// <paramref name="ut"/> leaves on an aimed coast: where the launch has the station, so that the ship's own path
        /// starts beside it. False when that launch has none.</summary>
        internal bool TryGetStationLeft(
            string recordingId, uint stationPid, double ut, double liveUT, out string bodyName, out double lat, out double lon, out double alt)
        {
            bodyName = null;
            lat = lon = alt = 0.0;
            foreach (AimedLeave leave in leaves.Values)
                if (leave.Coast != null && leave.StationPid == stationPid && string.Equals(leave.RecordingId, recordingId, StringComparison.Ordinal)
                    && Math.Abs(liveUT - ut - leave.Coast.OffsetSeconds) <= SameClockSeconds
                    && ut >= leave.Coast.StartUT - 1.0 && ut <= leave.Coast.EndUT + 1.0)
                {
                    bodyName = leave.Rotation.BodyName;
                    double lead = leave.Station.Start.IsSet ? leave.Station.Start.LeadSeconds(ut, liveUT) : 0.0;
                    return TrajectoryMath.BoundaryFrame.TryStoredFrameToBodyFixed(leave.Station.Orbit.GetPositionAtUT(liveUT + lead),
                        leave.Rotation, liveUT, out lat, out lon, out alt);
                }
            return false;
        }

        private AimedLeave Aim(
            GhostPlaybackLogic.LoopUnitSet units, int index, in GhostPlaybackLogic.LoopUnit unit, Recording rec, long cycle,
            double launchUT, double liveUT)
        {
            LeaveStretch stretch = StretchOf(rec);
            var leave = new AimedLeave { RecordingId = rec.RecordingId, MadeUT = liveUT, Stretch = stretch };
            Piece last = stretch.Pieces[stretch.Pieces.Count - 1];
            leave.StationPid = last.Station.VesselPersistentId;
            leave.StationGuid = last.Station.RecordedVesselGuid;
            if (!TryReadClock(unit, cycle, launchUT, stretch.StartUT, out double offset) && !TryReadClock(
                    unit, cycle, launchUT, stretch.StartUT + SameClockSeconds, out offset))
                return leave;
            leave.UndockUT = stretch.StartUT + offset;
            leave.LeaveUT = stretch.EndUT + offset;
            string outcome = Solve(units, index, unit, rec, cycle, stretch, last, offset, launchUT, leave);
            Log(leave, launchUT, outcome);
            return leave;
        }

        private string Solve(
            GhostPlaybackLogic.LoopUnitSet units, int index, in GhostPlaybackLogic.LoopUnit unit, Recording rec, long cycle,
            LeaveStretch stretch, Piece last, double offset, double launchUT, AimedLeave leave)
        {
            LoopInsert wait = default(LoopInsert);
            List<double> times = null;
            if (KeepsTheClock(unit, cycle, stretch.EndUT, offset))
            {
                if (!TryReadOwnAnchors(stretch, rec, out times))
                    return "too few samples beside the station";
            }
            else if (TryFindWaitToCircle(unit, cycle, stretch, offset, out wait))
                last = stretch.Pieces.Find(p => wait.AtUT >= p.StartUT && wait.AtUT <= p.EndUT) ?? last;
            else
                return "it waits beside the station";
            // Aimed at the station itself, which it does not have at its recorded place.
            if (unit.PathOf(cycle)?.IsAimedAtStation(last.Sections[last.Index].bodyFixedFrames[0].bodyName, stretch.EndUT) == true)
                return "the launch's own path is beside the station";
            Setting s = Read(units, index, unit, rec, last, liveUT: stretch.EndUT + offset, atUT: times?[1] ?? wait.AtUT - BeforeCirclingSeconds, offset: offset,
                copy: false, before: null);
            leave.Rotation = s.Rotation;
            leave.Body = s.Body;
            leave.Seen = ReadStation(leave.StationPid, leave.StationGuid, s.Rotation, stretch.EndUT + offset, byId: true);
            // A ship under way keeps the coast it left on, or its own path, also when its loop is built anew.
            bool leftAlready = false;
            Vector3d? aside = null;
            if (!(leave.MadeUT > (times == null ? wait.AtUT + offset : leave.UndockUT)))
                StationsLeft.Drop(leave.RecordingId, leave.UndockUT);
            else if (StationsLeft.TryGet(leave.RecordingId, leave.UndockUT, out OrbitSegment? known, out aside))
            {
                if (!known.HasValue || !TwoBodyOrbit.TryCreateFromSegmentStoredFrame(
                        known.Value, s.Rotation.GravParameter, out TwoBodyOrbit atUndock))
                    return "it left on its own path";
                leftAlready = s.Beside.Found = true;
                s.Beside.Elements = known.Value;
                s.Beside.Orbit = atUndock;
            }
            if (!s.Beside.Found || s.Circling != null)
                return "no real station to leave";
            leave.Station = s.Beside;
            if (times == null)
                return StartToCircle(rec, last, s, wait, leave, leftAlready, aside);

            // A part of the flight that the launch hands out turned into the station's orbit (MoonTurn).
            Recording flown = GhostPlaybackLogic.TryGetAimedLaunch(unit, stretch.StartUT + offset, cycle, out IAimedLaunch aim, out double aimedOffset, out _)
                ? aim.DrawnRecording(rec, aimedOffset) : rec;
            TrajectoryMath.AxisTurn asRecorded = StationLeaveCoast.SampleTurnBetween(
                rec.TrackSections, flown.TrackSections, stretch.StartUT, stretch.EndUT, s.Rotation).Inverse();
            var own = new Vector3d[3];
            for (int i = 0; i < 3; i++)
                if (!TryOwnAnchor(stretch, rec, s, times[i], out own[i]))
                    return "too few samples beside the station";
            if (!TryOrbitThrough(times, own, s.Rotation.GravParameter, out TwoBodyOrbit then)
                || !TryStationNow(s, times[1], out Vector3d place, out Vector3d speed)
                || !TwoBodyOrbit.TryCreate(asRecorded.Rotate(place), asRecorded.Rotate(speed), s.Rotation.GravParameter, times[1], out TwoBodyOrbit now))
                return "the station's orbit does not propagate";
            double gap = (now.GetPositionAtUT(stretch.EndUT) - then.GetPositionAtUT(stretch.EndUT)).magnitude;
            if (!leftAlready && s.Visits == false && StationLeaveBlend.IsOutOfDockingRange(gap))
                return "the ship is not at the station on this launch";
            StationLiveOrbit live = source.ReadStationOrbit(last.Station.VesselPersistentId, last.Station.RecordedVesselGuid);
            var ask = new StationLeaveCoast.LeaveAsk
            {
                Ship = rec,
                Orbits = GhostMapPresence.ResolveEffectiveMapOrbitSegments(
                    index, rec.RecordingId, rec.OrbitSegments, stretch.EndUT + offset, units, out _, cycle),
                Body = s.Rotation,
                LowestRadius = s.Rotation.Radius + (live.BodyHasAtmosphere ? live.BodyAtmosphereDepth : 0.0),
                StartUT = stretch.StartUT, EndUT = stretch.EndUT,
                EndsThere = EndsThere(unit, index, rec),
                Now = now, Then = then, OffsetSeconds = offset,
                Limits = unit.Limits, MaySlide = true,
            };
            double gone = Math.Min(rec.EndUT, FirstPartingUT(rec, stretch.EndUT));
            StationLeaveCoast coast = Leave(unit, cycle, launchUT, offset, index, aim, ask, gone, gap, _ => index, out string outcome);
            // Its recording ends beside the station, or too soon to be back on its own path: it goes on in the next one.
            if ((coast == null || coast.Slides) && TryReadPathOn(units, index, unit, cycle, offset, ref ask, out List<PathRow> on, out gone))
            {
                StationLeaveCoast longer = Leave(unit, cycle, launchUT, offset, index, aim, ask, gone, gap,
                    ut => on.FindLast(r => r.Ship.StartUT <= ut).Index, out string how);
                if (longer != null && (coast == null || (coast.Slides && (!longer.Slides || longer.CostMetersPerSecond < coast.CostMetersPerSecond))))
                {
                    coast = longer.In(on[0].Ship, on[0].UntilUT);
                    leave.Later = new Dictionary<int, StationLeaveCoast>();
                    for (int i = 1; i < on.Count && on[i].Ship.StartUT < longer.JoinUT; i++)
                        leave.Later[on[i].Index] = longer.In(on[i].Ship, on[i].UntilUT);
                    outcome = how + ", over " + (leave.Later.Count + 1).ToString(CultureInfo.InvariantCulture) + " recording(s)";
                }
                else if (coast == null)
                    outcome = how;
            }
            leave.Coast = coast;
            return outcome;
        }

        // The leave of ask up to where the ship waits or is not alone any more. rowAt: the row that a recorded time is flown in.
        private StationLeaveCoast Leave(
            in GhostPlaybackLogic.LoopUnit unit, long cycle, double launchUT, double offset, int index, IAimedLaunch aim,
            StationLeaveCoast.LeaveAsk ask, double partsUT, double gap, Func<double, int> rowAt, out string outcome)
        {
            double untilUT = ask.UntilUT = LastOnTheClock(unit, cycle, ask.EndUT, offset, partsUT);
            StationLeaveCoast coast = StationLeaveCoast.TrySolve(ask, out string reason);
            string notAside = "";
            // It circles before it is back on its own path.
            if ((coast == null || (coast.Slides && coast.CostMetersPerSecond > StationApproachCoast.SlideMetersPerSecond))
                && gap > StationApproachCoast.SmallestGapMeters
                && TryReadStand(unit, cycle, launchUT, Math.Max(untilUT, ask.EndUT - BeforeWaitSeconds), partsUT, offset, 0.0, out Stand stand)
                && GhostPlaybackLogic.CirclesNow(unit, stand.AtUT + 0.5 * (offset + stand.Offset), stand.AtUT, out LoopInsert circles)
                && string.Equals(circles.Orbit.bodyName, ask.Body.BodyName, StringComparison.Ordinal)
                // A tour turns that orbit too (LoopCircling.InSpace), and the ship would be told beside the unturned one.
                && !(unit.DrawsEachLaunch && unit.LaunchCutAt(stand.AtUT + 0.5 * (offset + stand.Offset))?.TurnAt(stand.AtUT) != null))
            {
                ask.CirclesOn = circles.Orbit;
                ask.CirclesAside = circles.BeginsAside;
                ask.StandsAtUT = stand.AtUT;
                ask.StandsSeconds = stand.EndLeadSeconds;
                ask.LeftOn = unit.Launches.AimsItsWaysDown ? aim?.OrbitLeftOn(rows[rowAt(stand.AtUT)].RecordingId, stand.AtUT) : null;
                ask.UntilUT = UntilWhen(
                    unit, rowAt(stand.AtUT), cycle, stand.AtUT, stand.Offset, StationApproachCoast.SlideSecondsFor(gap), double.NegativeInfinity, partsUT);
                StationLeaveCoast waits = StationLeaveCoast.TryWaitAside(ask, out string why);
                if (waits != null && (coast == null || waits.CostMetersPerSecond < coast.CostMetersPerSecond))
                    coast = waits;
                notAside = why == null ? "" : ", did not wait aside: " + why;
            }
            outcome = (coast?.Describe() ?? reason) + notAside;
            return coast;
        }

        // ------------------------------------------------------------------ the recordings the ship goes on in

        // More recordings than this in one after a leave are not looked at.
        private const int MostRows = 4;
        // The launch hands every recording of such a path out turned alike.
        private const double TurnedAlikeMeters = 50.0;

        private struct PathRow
        {
            internal int Index;
            // The recording as it is drawn, and until when.
            internal Recording Ship;
            internal double UntilUT;
        }

        // By row: the one the same ship goes on in, and the one it comes from. Read once for each unit.
        private readonly Dictionary<int, int> nextRows = new Dictionary<int, int>(), rowsBefore = new Dictionary<int, int>();
        private readonly HashSet<int> unitsLinked = new HashSet<int>();

        private void LinkRows(in GhostPlaybackLogic.LoopUnit unit)
        {
            if (rows == null || !unitsLinked.Add(unit.OwnerIndex))
                return;
            foreach (int from in unit.MemberIndices)
            {
                Recording rec = from >= 0 && from < rows.Count ? rows[from] : null;
                if (rec == null || rec.IsDebris)
                    continue;
                bool hasTail = unit.TryGetDrawnTail(from, out _, out string nextId);
                foreach (int to in unit.MemberIndices)
                    if (to != from && to >= 0 && to < rows.Count && rows[to] != null
                        && (hasTail ? string.Equals(rows[to].RecordingId, nextId, StringComparison.Ordinal) && rows[to].StartUT >= rec.EndUT
                            : StationLeaveBlend.IsNextOf(rec, rows[to])))
                    {
                        nextRows[from] = to;
                        rowsBefore[to] = from;
                        break;
                    }
            }
        }

        // The row whose launch leaves a station on a coast that row index may be on too; -1 for none.
        private int LeftInRow(in GhostPlaybackLogic.LoopUnit unit, int index)
        {
            LinkRows(unit);
            for (int i = 1; i < MostRows && rowsBefore.TryGetValue(index, out int before); i++)
            {
                if (LeavesAStation(before))
                    return before;
                index = before;
            }
            return -1;
        }

        /// <summary>The path of the ship from the stretch beside the station on, over the recordings it goes on in: up to where something
        /// leaves it, it is beside another ship, or the launch has it turned another way. False when it goes on in none and is not
        /// drawn past its end.</summary>
        private bool TryReadPathOn(
            GhostPlaybackLogic.LoopUnitSet units, int index, in GhostPlaybackLogic.LoopUnit unit, long cycle, double offset,
            ref StationLeaveCoast.LeaveAsk ask, out List<PathRow> on, out double partsUT)
        {
            LinkRows(unit);
            on = new List<PathRow>();
            partsUT = ask.EndUT;
            var recorded = new List<OrbitSegment>();
            var drawn = new List<OrbitSegment>();
            TrajectoryMath.AxisTurn? turn = null;
            bool ends = false;
            for (int i = index; i >= 0 && on.Count < MostRows; )
            {
                Recording ship = PlaybackRows.Drawn(rows[i]);
                double until = unit.TryGetDrawnTail(i, out double tailUntilUT, out _) ? tailUntilUT : rows[i].EndUT;
                List<OrbitSegment> flown = GhostMapPresence.ResolveEffectiveMapOrbitSegments(
                    i, rows[i].RecordingId, ship.OrbitSegments, Math.Max(ask.EndUT, rows[i].StartUT) + offset, units, out _, cycle);
                if (!IsTurnedAlike(ask, ship.OrbitSegments, flown, ref turn))
                    break;
                int next = nextRows.TryGetValue(i, out int then) ? then : -1;
                on.Add(new PathRow { Index = i, Ship = ship, UntilUT = until });
                recorded.AddRange(ship.OrbitSegments);
                drawn.AddRange(flown);
                double parts = FirstPartingUT(rows[i], ask.EndUT, next < 0 ? null : rows[next].RecordingId);
                partsUT = Math.Min(until, parts);
                ends = next < 0 && EndsThere(unit, i, rows[i]);
                i = parts < until ? -1 : next;
            }
            if (on.Count == 0 || (on.Count == 1 && !(on[0].UntilUT > rows[index].EndUT)))
                return false;
            ask.Ship = on[0].Ship;
            ask.Orbits = drawn;
            ask.RecordedOrbits = recorded;
            ask.RecordedUntilUT = on[on.Count - 1].UntilUT;
            ask.EndsThere = ends;
            return true;
        }

        private static bool IsTurnedAlike(
            in StationLeaveCoast.LeaveAsk ask, List<OrbitSegment> recorded, List<OrbitSegment> flown, ref TrajectoryMath.AxisTurn? turn)
        {
            double mu = ask.Body.GravParameter;
            List<ShipCoast> own = ShipCoast.ReadCoasts(recorded, ask.Body.BodyName, mu, ask.EndUT, double.PositiveInfinity);
            List<ShipCoast> theirs = ShipCoast.ReadCoasts(flown, ask.Body.BodyName, mu, ask.EndUT, double.PositiveInfinity);
            if (own.Count == 0 || theirs.Count == 0)
                return own.Count == theirs.Count;
            double at = Math.Max(own[0].StartUT, theirs[0].StartUT);
            own[0].First.GetStateAtUT(at, out Vector3d p, out Vector3d v);
            theirs[0].First.GetStateAtUT(at, out Vector3d q, out Vector3d w);
            if (!turn.HasValue)
                turn = TrajectoryMath.AxisTurn.Onto(p, v, q, w);
            return (turn.Value.Rotate(p) - q).magnitude <= TurnedAlikeMeters;
        }

        // The clock of the launch still runs then.
        private const double BeforeCirclingSeconds = 0.1;

        // The first time the launch circles, when the clock runs up to there from the undock on.
        private static bool TryFindWaitToCircle(
            in GhostPlaybackLogic.LoopUnit unit, long cycle, LeaveStretch stretch, double offset, out LoopInsert wait)
        {
            wait = default(LoopInsert);
            if (!GhostPlaybackLogic.TryGetActiveCoastHolds(unit, stretch.StartUT + offset + SameClockSeconds, out IReadOnlyList<LoopInsert> inserts))
                return false;
            for (int i = 0; i < inserts.Count; i++)
                if (inserts[i].Circling && inserts[i].Holds && inserts[i].Applies && inserts[i].AtUT > stretch.StartUT && inserts[i].AtUT <= stretch.EndUT)
                {
                    wait = inserts[i];
                    return KeepsTheClock(unit, cycle, wait.AtUT - SameClockSeconds, offset);
                }
            return false;
        }

        // The real station is laps away when the ship has gone round, so what it is drawn from beside it is no longer there: the
        // way over to its own orbit is spread over the wait.
        private static string StartToCircle(
            Recording rec, Piece piece, Setting s, in LoopInsert wait, AimedLeave leave, bool leftAlready, Vector3d? asBefore)
        {
            s.StaysBeside = true;
            double ut = wait.AtUT;
            BodyFixedTurn own = s.OwnTurn.At(ut);
            List<TrajectoryPoint> samples = SamplesOf(rec, piece);
            if (!TwoBodyOrbit.TryCreateFromSegmentStoredFrame(wait.Orbit, s.Rotation.GravParameter, out TwoBodyOrbit orbit)
                || !TryOwnPlace(samples, ut, s, own, out Vector3d path, out _))
                return "no place beside the station to circle from";
            // False: it is drawn on its own path there.
            if (!TryStand(piece, s, samples, ut, ut + s.OffsetSeconds, own, s.Turn.At(ut), out Vector3d ship))
                ship = path;
            if (PlaceAt(s, s.Beside, ut, ut + s.OffsetSeconds, out Vector3d station))
            {
                if (!leftAlready && s.Visits == false && StationLeaveBlend.IsOutOfDockingRange((station - path).magnitude))
                    return "the ship is not at the station on this launch";
                leave.BesideMeters = (ship - station).magnitude;
            }
            orbit.GetStateAtUT(ut, out Vector3d at, out Vector3d velocity);
            leave.WaitUT = ut;
            leave.OffsetSeconds = s.OffsetSeconds;
            leave.Aside = asBefore ?? OrbitPointJoin.ToAxes(Lift(ship, ut, s, own) - Lift(path, ut, s, own), at, velocity);
            return string.Format(CultureInfo.InvariantCulture, "it starts to circle beside the station at ut={0:F1}, {1:F0}m from its own path, and moves over in {2:F0}s",
                ut, leave.Aside.magnitude, wait.Seconds);
        }

        // A step no camera sees.
        private const double StepMeters = 1.0;

        private static void NoteUnderWay(AimedLeave leave)
        {
            if (leave.MadeUT >= leave.OnItsWayUT)
                StationsLeft.Note(leave.RecordingId, leave.UndockUT, leave.Coast != null || leave.Circles ? leave.Station.Elements : (OrbitSegment?)null,
                    leave.Circles ? leave.Aside : (Vector3d?)null);
        }

        // ------------------------------------------------------------------ the launch's clock

        // Live time less recorded time when the launch first reaches recorded time ut.
        private static bool TryReadClock(
            in GhostPlaybackLogic.LoopUnit unit, long cycle, double launchUT, double ut, out double offset)
        {
            offset = double.NaN;
            using (ParsekLog.SuppressScope())
            {
                double lo = launchUT, step = Math.Max(1.0, ut - unit.SpanStartUT), hi = EndOfRun(unit, cycle) - SameClockSeconds;
                if (!(hi > launchUT) || double.IsInfinity(hi))
                    hi = launchUT;
                for (int i = 0; !IsReached(unit, cycle, hi, ut); i++)
                {
                    if (i >= 60)
                        return false;
                    lo = hi;
                    hi += step;
                    step *= 2.0;
                }
                for (int i = 0; i < 80 && hi - lo > 1e-6; i++)
                {
                    double mid = lo + (hi - lo) * 0.5;
                    if (IsReached(unit, cycle, mid, ut))
                        hi = mid;
                    else
                        lo = mid;
                }
                if (!GhostPlaybackLogic.TryComputeUnitLoopUT(unit, hi, out double at, out long of) || of != cycle || !(Math.Abs(at - ut) <= SameClockSeconds))
                    return false;
                offset = hi - at;
                return true;
            }
        }

        // A later launch counts as reached, or one with a wait of years would never be.
        private static bool IsReached(in GhostPlaybackLogic.LoopUnit unit, long cycle, double liveUT, double ut)
            => GhostPlaybackLogic.TryComputeUnitLoopUT(unit, liveUT, out double at, out long of) && (of > cycle || (of == cycle && at >= ut));

        // No clock is asked past it for what is in the run: where the launches are searched for, the one after them takes seconds to find.
        private static double EndOfRun(in GhostPlaybackLogic.LoopUnit unit, long cycle)
        {
            double end = unit.Launches.EndUT(cycle), last = unit.Launches.FlightEndUT(cycle);
            return !double.IsInfinity(last) && last > end ? last : end;
        }

        private static bool KeepsTheClock(in GhostPlaybackLogic.LoopUnit unit, long cycle, double ut, double offset)
        {
            if (ut + offset > EndOfRun(unit, cycle) + SameClockSeconds)
                return false;
            using (ParsekLog.SuppressScope())
                return GhostPlaybackLogic.TryComputeUnitLoopUT(unit, ut + offset, out double at, out long of) && of == cycle
                    && Math.Abs(at - ut) <= SameClockSeconds;
        }

        // The last recorded time up to untilUT that the launch reaches without a wait or a cut after fromUT.
        private static double LastOnTheClock(
            in GhostPlaybackLogic.LoopUnit unit, long cycle, double fromUT, double offset, double untilUT)
        {
            // A recording may end at the very instant of a wait: what is flown there goes round its own orbit meanwhile.
            bool waitsAtTheEnd = untilUT < unit.SpanEndUT - 1.0 && !KeepsTheClock(unit, cycle, untilUT + 2.0 * SameClockSeconds, offset);
            if (!(untilUT > fromUT) || (!waitsAtTheEnd && KeepsTheClock(unit, cycle, untilUT, offset)))
                return untilUT;
            double lo = fromUT, hi = untilUT;
            for (int i = 0; i < 60 && hi - lo > SameClockSeconds; i++)
            {
                double mid = lo + (hi - lo) * 0.5;
                if (KeepsTheClock(unit, cycle, mid, offset))
                    lo = mid;
                else
                    hi = mid;
            }
            return lo - BeforeWaitSeconds;
        }

        // The first instant after the stretch at which the path is not the ship's alone: beside another vessel, or where
        // something leaves it.
        private double FirstPartingUT(Recording rec, double afterUT, string goesOnIn = null)
        {
            Recording of = rec.ShipRowOf ?? rec;
            double first = double.PositiveInfinity;
            foreach (TrackSection s in of.TrackSections)
                if (s.referenceFrame == ReferenceFrame.Relative && s.startUT >= afterUT - TrajectoryMath.EdgeHoleSeconds)
                    first = Math.Min(first, s.startUT);
            List<BranchPoint> branches = TreeOf(of.RecordingId)?.BranchPoints;
            for (int i = 0; branches != null && i < branches.Count; i++)
                if (branches[i].UT > afterUT && branches[i].ParentRecordingIds != null && branches[i].ParentRecordingIds.Contains(of.RecordingId)
                    && !(goesOnIn != null && branches[i].Type == BranchPointType.VesselSwitchContinuation
                        && branches[i].ChildRecordingIds?.Contains(ShipRowId.Recorded(goesOnIn)) == true))
                    first = Math.Min(first, branches[i].UT);
            return first;
        }

        private static bool EndsThere(in GhostPlaybackLogic.LoopUnit unit, int index, Recording rec)
            => rec.TerminalStateValue != TerminalState.Docked && rec.TerminalStateValue != TerminalState.Boarded
                && (unit.TryGetDrawnTail(index, out _, out string next) ? next == null : rec.EndUT >= unit.SpanEndUT - 1.0);

        // ------------------------------------------------------------------ the station, about the unturned planet

        // Three sample times at the end of the stretch, a few seconds apart where the recording is that long.
        private static bool TryReadOwnAnchors(LeaveStretch stretch, Recording rec, out List<double> times)
        {
            const double span = 10.0;
            var all = new List<double>();
            foreach (Piece piece in stretch.Pieces)
                foreach (TrajectoryPoint p in SamplesOf(rec, piece))
                    if (p.ut >= Math.Max(piece.StartUT, stretch.StartUT) && p.ut <= piece.EndUT && (all.Count == 0 || p.ut > all[all.Count - 1] + 0.05))
                        all.Add(p.ut);
            times = new List<double>();
            if (all.Count < 3)
                return false;
            double end = all[all.Count - 1];
            int first = Math.Min(all.Count - 3, all.FindIndex(t => t >= end - span)), middle = first + 1;
            for (int i = first + 1; i < all.Count - 1; i++)
                if (Math.Abs(all[i] - 0.5 * (all[first] + end)) < Math.Abs(all[middle] - 0.5 * (all[first] + end)))
                    middle = i;
            times.Add(all[first]);
            times.Add(all[middle]);
            times.Add(end);
            return true;
        }

        private static List<TrajectoryPoint> SamplesOf(Recording rec, Piece piece)
        {
            TrackSection own = rec.TrackSections[piece.OwnIndex];
            return (piece.Absolute ? own.frames : own.bodyFixedFrames) ?? new List<TrajectoryPoint>();
        }

        private static bool TryOwnAnchor(LeaveStretch stretch, Recording rec, in Setting s, double ut, out Vector3d stored)
        {
            stored = Vector3d.zero;
            foreach (Piece piece in stretch.Pieces)
            {
                if (ut < piece.StartUT || ut > piece.EndUT)
                    continue;
                if (!TryOwnPlace(SamplesOf(rec, piece), ut, s, default(BodyFixedTurn), out Vector3d ship, out Quaternion attitude)
                    || !LoopStationAnchor.TryInterpolateRelativeOffset(
                        piece.Sections[piece.Index].frames, ut, out Vector3d offset, out Quaternion relative))
                    return false;
                stored = Lift(AnchorOf(ship, attitude, offset, relative, out _), ut, s, default(BodyFixedTurn));
                return true;
            }
            return false;
        }

        private static bool TryStationNow(in Setting s, double ut, out Vector3d place, out Vector3d speed)
        {
            place = speed = Vector3d.zero;
            if (!PlaceAt(s, s.Beside, ut, ut + s.OffsetSeconds, out Vector3d at)
                || !PlaceAt(s, s.Beside, ut - 0.5, ut - 0.5 + s.OffsetSeconds, out Vector3d before)
                || !PlaceAt(s, s.Beside, ut + 0.5, ut + 0.5 + s.OffsetSeconds, out Vector3d after))
                return false;
            place = Lift(at, ut, s, s.OwnTurn.At(ut));
            speed = Lift(after, ut + 0.5, s, s.OwnTurn.At(ut + 0.5)) - Lift(before, ut - 0.5, s, s.OwnTurn.At(ut - 0.5));
            return true;
        }

        // A place in the body's own axes, turned back to where the recording has it, in the stored element frame.
        private static Vector3d Lift(Vector3d local, double ut, in Setting s, BodyFixedTurn turn)
        {
            double radius = local.magnitude;
            double lat = Math.Asin(Math.Max(-1.0, Math.Min(1.0, local.y / radius))) * 180.0 / Math.PI;
            double lon = Math.Atan2(local.z, local.x) * 180.0 / Math.PI;
            turn.TurnPlaceBack(ref lat, ref lon, s.Body);
            return TrajectoryMath.BoundaryFrame.BodyFixedCartesian(
                lat, lon + TrajectoryMath.BoundaryFrame.RotationAngleDegAt(s.Rotation, ut), radius - s.Rotation.Radius, s.Rotation.Radius);
        }

        private static bool TryOrbitThrough(List<double> t, Vector3d[] p, double mu, out TwoBodyOrbit orbit)
        {
            double a = t[1] - t[0], b = t[2] - t[1];
            Vector3d speed = ((p[2] - p[1]) * (a / b) + (p[1] - p[0]) * (b / a)) / (a + b);
            return TwoBodyOrbit.TryCreate(p[1], speed, mu, t[1], out orbit);
        }

        // Another kind of outcome for the same launch is written at once: a push of the station within the minute changes it. The
        // numbers in it are no part of that.
        internal static string LeaveLogKey(string recordingId, double launchUT, string outcome)
        {
            int kind = 0;
            while (kind < outcome.Length && !char.IsDigit(outcome[kind]))
                kind++;
            return "leave|" + recordingId + "|" + launchUT.ToString("F0", CultureInfo.InvariantCulture) + "|" + outcome.Substring(0, kind);
        }

        private static void Log(AimedLeave leave, double launchUT, string outcome)
        {
            var ic = CultureInfo.InvariantCulture;
            ParsekLog.InfoRateLimited(LoopStationAnchor.Tag, LeaveLogKey(leave.RecordingId, launchUT, outcome),
                $"coast from the station: rec={leave.RecordingId} launch={launchUT.ToString("F1", ic)} undock={leave.UndockUT.ToString("F1", ic)} " +
                $"stationPid={leave.StationPid.ToString(ic)} " +
                (leave.Coast == null ? "" : $"gap={leave.Coast.GapMeters.ToString("F0", ic)}m ") + outcome, 60.0);
        }
    }
}
