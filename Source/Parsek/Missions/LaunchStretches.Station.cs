using System;
using System.Collections.Generic;
using System.Globalization;
using Parsek.Reaim;
using UnityEngine;
using BodyRotation = Parsek.TrajectoryMath.BoundaryFrame.BodyRotation;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek
{
    // The ship beside a real station. The game draws three stretches from it: the last part of the way to the dock
    // (LoopStationAnchor), the docked stay (GhostPlaybackLogic.TryGetStationDockedHold) and the way out of a flight that has
    // the station in its own tree (ParsekFlightGhostPositioner.SettleBesideLiveStation). Each is told as the places the ship
    // has beside the station, and everything else as in any other loop. What the clock does for a station, more or less waiting
    // on the way, is told by the dates like any wait; a ship that flies its way faster or slower has a clock of its own
    // (LaunchStretches.Hurry.cs).
    internal sealed partial class LaunchStretchReader
    {
        internal const string Base = "station-on-the-ground";
        internal const string StaysLong = "stays-long-at-its-station";
        internal const string PlaceUnknown = "no-place-beside-the-station";

        // A base may have settled a little since: further than this, or turned by more than this share of the ship's distance, it
        // takes the ship along in its owner's game.
        private const double BaseMovedMeters = 5.0, BaseTurnedShare = 0.01;

        private IStationGeometrySource Stations => bodies as IStationGeometrySource;

        private RecordingTree tree;

        // A side, and how the game reads the ship's place beside the station and the dates of its samples.
        private sealed class ReadSide
        {
            internal LaunchSide AtStation;
            internal List<List<TrajectoryPoint>> Frames;
            internal Func<double, PlaceBeside?> At;
            /// <summary>The way in along the station's orbit; null for none.</summary>
            internal List<TrajectoryPoint> Along;
        }

        private readonly Dictionary<(int, string), ReadSide> sides = new Dictionary<(int, string), ReadSide>();
        private readonly Dictionary<string, StationLeaveStretch> turnedLeaves = new Dictionary<string, StationLeaveStretch>(StringComparer.Ordinal);

        // ------------------------------------------------------------------ on the way to the dock, and docked

        private sealed class StationsThere : IStationApproachLiveQuery
        {
            internal IStationGeometrySource Source;

            public bool IsStationLive(LoopStationApproachPlan plan, double frameUT)
                => Source != null && Source.ReadStationOrbit(plan.StationPid, plan.StationGuid).Found;
        }

        /// <summary>A docked ship, whose recording is over: it stands at its place on the station until it undocks.</summary>
        private bool TryLookDocked(int index, double ut, ref ShownAt look)
        {
            if (unit.StationApproachOf(index) == null || !units.IsMember(index)
                || !GhostPlaybackLogic.TryComputeUnitLoopUT(unit, ut, out double loopUT, out long cycle, out bool waits) || cycle != launch || waits
                || !GhostPlaybackLogic.TryGetStationDockedHold(unit, index, ut, loopUT, new StationsThere { Source = Stations }, out LoopStationApproachPlan plan))
                return false;
            // One that is late still comes in, on the station's side already.
            look.RecordedUT = GhostPlaybackLogic.DockedHoldUT(unit, index, plan, ut, loopUT);
            look.AtStation = SideOf(index, plan, plan.DockUT);
            look.IsDrawn = look.AtStation != null;
            look.IsDocked = look.IsDrawn && look.RecordedUT >= plan.DockUT;
            return true;
        }

        /// <summary>Whether the ship is drawn from the station it flies to at this date.</summary>
        private void LookAtItsApproach(int index, double ut, double at, ref ShownAt look)
        {
            LoopStationApproachPlan plan = unit.StationApproachOf(index);
            if (plan == null || !GhostPlaybackLogic.TryComputeUnitLoopUT(unit, ut, out double loopUT, out _))
                return;
            LoopStationApproachFrame frame = ApproachAt(index, ut, loopUT);
            // The game rounds the date the way over begins at: on the last instant of its orbit the ship is still there.
            if (!frame.IsActive || (look.On.HasValue && at < plan.MeetingUT && plan.MeetingUT - at < SameSeconds))
                return;
            if (frame.IsLiveStretch && Stations?.ReadStationOrbit(plan.StationPid, plan.StationGuid).Found == true)
            {
                look.AtStation = SideOf(index, plan, at);
                look.IsDocked = look.AtStation != null && frame.StandsAtDock && IsHurried(frame);
            }
        }

        private bool TryFindAim(double ut, long cycle, out IAimedLaunch aim)
            => GhostPlaybackLogic.TryGetAimedLaunch(unit, ut, cycle, out aim, out _, out _);

        /// <summary>The coasts before a dock are aimed for each launch, and what is flown between them moves with the station. An
        /// orbit is told as the launch's own; a sample is told to be on it, or to be moved.</summary>
        private void LookWhereItIsAimed(int index, double ut, double at, ref ShownAt look)
        {
            LoopStationApproachPlan plan = unit.StationApproachOf(index);
            // While it comes over to the station from its own path, that path is the aimed one too.
            bool comes = look.AtStation != null;
            if (plan?.Coast == null || look.On.HasValue || refusal != null || (comes && !(at < HandOverEndUT(index, plan) && look.AtStation == SideOf(index, plan, at)))
                || !TryFindAim(ut, GhostPlaybackLogic.PrimaryCopyCycle, out IAimedLaunch aim))
                return;
            StationApproachCoast.AimedApproach aimed = StationApproachCoast.AimedApproach.Of(aim, ShipRowId.Recorded(rows[index].RecordingId));
            if (aimed == null || !aimed.TryTellMove(at, out OrbitSegment? coast, out OrbitSegment then, out Vector3d offset))
                return;
            // The way there is as far from the station as it was from the recorded one with both turned alike.
            if (!LaunchStretch.IsSameTilt(look.Tilt, aimed.Tilt))
            {
                look = Refuse(look, Tilted, rows[index], at);
                return;
            }
            LaunchSide side = SideOf(index, plan, at);
            if (side == null)
                return;
            LaunchSide aimedAt = AimedAt(index, plan, aimed, side, at, ClockUT(ut));
            aimedAt.StationThen = then;
            aimedAt.StationThenOffset = offset;
            aimedAt.SlidesFromUT = aimed.SlidesFromUT;
            aimedAt.SlidesUntilUT = aimed.SlidesUntilUT;
            // At the dock the ship may wait for the station with its own clock standing.
            if (at < plan.DockUT - TrajectoryMath.EdgeHoleSeconds)
                aimedAt.AheadSeconds = AheadOf(aimed.StationAimedAt, aimed.StationUT(at), ClockUT(ut));
            if (comes && aimedAt != side)
                side.From = aimedAt;
            look.AtStation = comes ? side : aimedAt;
            look.On = coast;
        }

        // Further than this from where a ship that flies on is aimed at the station has been pushed since.
        private const double PushedMeters = 5.0;

        /// <summary>The station as the ship is aimed at it. One that was pushed while the ship was on its way is told as that one, which
        /// nobody sees, and the ship comes over from there to the real one.</summary>
        private LaunchSide AimedAt(int index, LoopStationApproachPlan plan, StationApproachCoast.AimedApproach aimed, LaunchSide side, double at, double clockUT)
        {
            (int, string) key = (index, "aimed-at");
            if (sides.TryGetValue(key, out ReadSide known))
                return known.AtStation;
            double mu = bodies.GravParameter(aimed.StationAimedAt.bodyName);
            LaunchSide told = side;
            if (fliesOn && TwoBodyOrbit.TryCreateFromSegmentStoredFrame(aimed.StationAimedAt, mu, out TwoBodyOrbit then) && TwoBodyOrbit.TryCreateFromSegmentStoredFrame(side.StationOrbit, mu, out TwoBodyOrbit now)
                && !((then.GetPositionAtUT(clockUT) - now.GetPositionAtUT(clockUT)).magnitude <= PushedMeters))
            {
                told = MakeSide(0u, null, rows[index], at, aimed.StationAimedAt);
                told.ComesFromUT = plan.DockUT + 1.0;
                told.ComesUntilUT = plan.DockUT + 2.0;
            }
            sides[key] = new ReadSide { AtStation = told, Frames = new List<List<TrajectoryPoint>>() };
            return told;
        }

        /// <summary>After a wait in a tilted or stretched orbit the ship begins its way down beside the recorded one. What is flown
        /// before the coast that takes that up moves along with it: as beside a station that nobody sees, on the orbit it waited in.</summary>
        private void LookOnItsWayDown(int index, double ut, double at, ref ShownAt look)
        {
            Recording rec = rows[index];
            if (refusal != null || look.On.HasValue || !TryTellWayDown(index, ut, at, out OrbitSegment now, out OrbitSegment then, out bool isSpread)
                || (!isSpread && look.AtStation != null && sides.TryGetValue((index, "back, down"), out ReadSide back) && look.AtStation == back.AtStation))
                return;
            if (isSpread || look.AtStation != null || look.Tilt.HasValue)
            {
                look = Refuse(look, isSpread ? SpreadsTheStep : look.AtStation != null ? BesideAnother : Tilted, rec, at);
                return;
            }
            (int, string) key = (index, "down");
            if (!sides.TryGetValue(key, out ReadSide read))
            {
                LaunchSide side = MakeUnseenSide(index, ut, at, look, now);
                side.ByShipsClock = true;
                side.StationThen = then;
                side.ComesFromUT = then.endUT + 1.0;
                side.ComesUntilUT = then.endUT + 2.0;
                sides[key] = read = new ReadSide { AtStation = side, Frames = new List<List<TrajectoryPoint>>() };
            }
            look.AtStation = read.AtStation;
        }

        private bool TryTellWayDown(int index, double ut, double at, out OrbitSegment now, out OrbitSegment then, out bool isSpread)
        {
            now = then = default(OrbitSegment);
            isSpread = false;
            return TryFindAim(ut, GhostPlaybackLogic.PrimaryCopyCycle, out IAimedLaunch aim)
                && WayDownCoast.TryTellMove(aim, ShipRowId.Recorded(rows[index].RecordingId), at, out now, out then, out isSpread);
        }

        // A station that nobody sees, on an orbit at recorded dates, which is turned with the ship.
        private LaunchSide MakeUnseenSide(int index, double ut, double at, in ShownAt look, OrbitSegment orbit)
        {
            orbit.epoch += ClockUT(ut) - at;
            orbit.longitudeOfAscendingNode += look.TurnDegrees;
            return MakeSide(0u, null, rows[index], at, orbit);
        }

        /// <summary>On a coast aimed at a moon that is passed a sample is told to be on it, and one of what the ship lets go there to
        /// move along with the ship, as beside a station that nobody sees, until it is on an orbit of its own. Where the ship itself
        /// was recorded on no orbit it is not shown until then: the recorded place is far from the ship.</summary>
        private void LookPastAMoon(int index, double ut, double at, ref ShownAt look)
        {
            Recording rec = rows[index];
            if (refusal != null || look.On.HasValue || unit.DrawsEachLaunch || !GhostPlaybackLogic.TryGetPassedMoonAim(unit, launch, out IMoonWindowAim aim, out double turnDeg))
                return;
            int s = TrajectoryMath.FindTrackSectionForUT(rec.TrackSections, at);
            bool besideAShip = s >= 0 && rec.TrackSections[s].referenceFrame == ReferenceFrame.Relative;
            if (!(aim is MoonArrivalCoasts coasts) || !coasts.TryTellMove(ShipRowId.Recorded(rec.RecordingId), turnDeg, at, besideAShip,
                    out OrbitSegment? coast, out OrbitSegment? now, out OrbitSegment? then, out double untilUT) || (coast.HasValue && look.AtStation != null))
                return;
            if (look.AtStation != null || (look.Tilt.HasValue && !coast.HasValue))
            {
                look = Refuse(look, look.AtStation != null ? BesideAnother : Tilted, rec, at);
                return;
            }
            if (coast.HasValue)
            {
                look.On = look.Tilt.HasValue ? look.Tilt.Value.Turn(coast.Value) : coast;
                look.Tilt = null;
                return;
            }
            if (!now.HasValue)
            {
                look = new ShownAt { UT = ut };
                ParsekLog.VerboseRateLimited("RaceExport", "let-go-unknown-" + rec.RecordingId, string.Format(CultureInfo.InvariantCulture,
                    "let go past a moon, not shown until on its own orbit: rec={0} launch={1} untilUT={2:F1} reason=ship-on-no-orbit", rec.RecordingId, launch, untilUT));
                return;
            }
            (int, string) key = (index, "let-go-" + then.Value.startUT.ToString("R", CultureInfo.InvariantCulture));
            if (!sides.TryGetValue(key, out ReadSide read))
            {
                OrbitSegment flies = now.Value;
                flies.epoch += ClockUT(ut) - at;
                flies.longitudeOfAscendingNode += look.TurnDegrees;
                LaunchSide side = MakeSide(0u, null, rec, at, flies);
                side.ByShipsClock = true;
                side.StationThen = then;
                // It never comes over to that ship.
                side.ComesFromUT = untilUT + 1.0;
                side.ComesUntilUT = untilUT + 2.0;
                sides[key] = read = new ReadSide { AtStation = side, Frames = new List<List<TrajectoryPoint>>() };
            }
            look.AtStation = read.AtStation;
        }

        private LaunchSide SideOf(int index, LoopStationApproachPlan plan, double at)
        {
            (int, string) key = (index, "dock");
            if (sides.TryGetValue(key, out ReadSide known))
                return known.AtStation;
            Recording rec = rows[index];
            LaunchSide side = MakeSide(plan.StationPid, plan.StationGuid, rec, at);
            if (side == null)
                return null;
            if (plan.HandOverEndUT > plan.MeetingUT)
            {
                side.ComesFromUT = plan.MeetingUT;
                side.ComesUntilUT = HandOverEndUT(index, plan);
            }
            var read = new ReadSide { AtStation = side, Frames = new List<List<TrajectoryPoint>>() };
            if (plan.Mode == StationApproachMode.TimingOnly)
            {
                // It is never beside the station: it stays on its own path up to the dock.
                side.ComesFromUT = plan.DockUT;
                side.ComesUntilUT = plan.DockUT + 1.0;
            }
            else if (plan.IsReanchored)
            {
                List<TrajectoryPoint> beside = plan.FramesAlongOrbit ? plan.BesideFrames : plan.ReanchoredFrames;
                read.Along = plan.FramesAlongOrbit ? plan.ReanchoredFrames : null;
                if (beside != null)
                    read.Frames.Add(beside);
                read.At = date => PlaceOn(beside, date);
            }
            else
            {
                for (int s = plan.SectionIndex; s >= 0 && s <= plan.RunLastSectionIndex && s < rec.TrackSections.Count; s++)
                    read.Frames.Add(rec.TrackSections[s].frames);
                read.At = date => PlaceAt(LoopStationAnchor.TryInterpolateRunOffset(rec.TrackSections, plan.SectionIndex, plan.RunLastSectionIndex, date,
                    out Vector3d offset, out Quaternion rotation), date, offset, rotation);
            }
            sides[key] = read;
            return side;
        }

        private static PlaceBeside? PlaceOn(List<TrajectoryPoint> frames, double date)
            => PlaceAt(LoopStationAnchor.TryInterpolateRelativeOffset(frames, date, out Vector3d offset, out Quaternion rotation), date, offset, rotation);

        private static PlaceBeside? PlaceAt(bool known, double date, Vector3d offset, Quaternion rotation)
            => known ? new PlaceBeside { RecordedUT = date, Offset = offset, Rotation = rotation } : (PlaceBeside?)null;

        // known: the orbit of a station that is not to be looked at again.
        private LaunchSide MakeSide(uint pid, string guid, Recording rec, double at, OrbitSegment? known = null)
        {
            StationLiveOrbit live = known.HasValue ? new StationLiveOrbit { VesselPid = pid, LaunchGuid = guid, Elements = known.Value } : Stations.ReadStationOrbit(pid, guid);
            if (live.OnSurface)
            {
                Refuse(default(ShownAt), Base, rec, at);
                return null;
            }
            OrbitSegment orbit = live.Elements;
            double from = unit.Launches.LaunchUT(launch), wide = Math.Abs(orbit.semiMajorAxis), mean = orbit.meanAnomalyAtEpoch
                + (from - orbit.epoch) * Math.Sqrt(bodies.GravParameter(orbit.bodyName) / (wide * wide * wide));
            orbit.meanAnomalyAtEpoch = orbit.eccentricity < 1.0 ? Math.IEEERemainder(mean, 2.0 * Math.PI) : mean;
            orbit.epoch = from;
            return new LaunchSide { StationPid = live.VesselPid, StationGuid = live.LaunchGuid ?? guid, StationOrbit = orbit };
        }

        // ------------------------------------------------------------------ on the way out

        private readonly Dictionary<int, BesideStationPaths.ToldLeave> leaves = new Dictionary<int, BesideStationPaths.ToldLeave>();

        /// <summary>How this launch of the row leaves the station it was recorded beside; no coast for one that goes over to its own
        /// path there.</summary>
        private BesideStationPaths.ToldLeave LeaveOf(int index)
        {
            if (leaves.TryGetValue(index, out BesideStationPaths.ToldLeave known))
                return known;
            var leave = new BesideStationPaths.ToldLeave { WaitUT = double.NaN };
            if (Stations != null && units.IsMember(index))
                units.BesideStations?.TryTellLeave(units, index, unit, launch, out leave);
            return leaves[index] = leave;
        }

        private void AddLeave(int index, List<double> changes)
        {
            BesideStationPaths.ToldLeave leave = LeaveOf(index);
            StationArriveSlide arrival = ArrivalOf(index);
            if (leave.Coast == null && arrival == null)
                return;
            if (leave.Coast != null)
                changes.AddRange(leave.Coast.Changes(leave.GoesOn));
            if (arrival != null)
                changes.AddRange(arrival.Changes());
            changes.Sort();
        }

        /// <summary>What this launch flies of the row without a way over to a new path (<see cref="CrossOverOf"/>).</summary>
        private IPlaybackTrajectory LeavesAndArrives(int index, IPlaybackTrajectory flown)
        {
            BesideStationPaths.ToldLeave leave = LeaveOf(index);
            LaunchPathChange leaves = leave.GoesOn ?? leave.Coast;
            flown = leaves?.TrajectoryOf(flown) ?? flown;
            return ArrivalOf(index)?.TrajectoryOf(flown) ?? flown;
        }

        private readonly Dictionary<int, StationArriveSlide> arrivals = new Dictionary<int, StationArriveSlide>();

        private StationArriveSlide ArrivalOf(int index)
        {
            if (arrivals.TryGetValue(index, out StationArriveSlide known))
                return known;
            return arrivals[index] = Stations != null && units.IsMember(index) ? units.BesideStations?.TellArrival(units, index, unit, launch) : null;
        }

        private readonly Dictionary<int, List<KeyValuePair<double, LaunchSide>>> waysIn = new Dictionary<int, List<KeyValuePair<double, LaunchSide>>>();

        /// <summary>On a way in to a real station that no coast is aimed at the path of the ship is moved over to it before the dock. What
        /// was flown without time warp is told to be on one of the arcs of that, or to be moved as they are: with a station that nobody
        /// sees, from where it was recorded to where it is.</summary>
        private void LookWhereItArrives(int index, double ut, double at, ref ShownAt look)
        {
            StationArriveSlide arrival = ArrivalOf(index);
            LoopStationApproachPlan plan = unit.StationApproachOf(index);
            // While it comes over to the station from its own path, that path is the moved one.
            bool comes = look.AtStation != null && plan != null && at < HandOverEndUT(index, plan) && look.AtStation == SideOf(index, plan, at);
            if (arrival == null || look.On.HasValue || refusal != null || (look.AtStation != null && !comes)
                || !arrival.TryTellMove(at, out OrbitSegment? arc, out OrbitSegment then, out OrbitSegment now, out StationWayIn wayIn))
                return;
            if (arc.HasValue && !comes)
            {
                look.On = look.Tilt.HasValue ? look.Tilt.Value.Turn(arc.Value) : arc;
                look.Tilt = null;
                return;
            }
            double degrees = look.TurnDegrees;
            if (!waysIn.TryGetValue(index, out List<KeyValuePair<double, LaunchSide>> sidesIn))
                waysIn[index] = sidesIn = new List<KeyValuePair<double, LaunchSide>>();
            LaunchSide side = sidesIn.Find(s => IsSameTurn(s.Key, degrees)).Value;
            if (side == null)
            {
                side = MakeUnseenSide(index, ut, at, look, look.Tilt.HasValue ? look.Tilt.Value.Turn(now) : now);
                side.ByShipsClock = true;
                side.StationThen = then;
                side.SlidesFromUT = arrival.FromUT;
                side.SlidesUntilUT = arrival.ArrivesUT;
                side.WayIn = wayIn;
                // It never comes over to that one.
                side.ComesFromUT = (plan?.DockUT ?? arrival.ArrivesUT) + 1.0;
                side.ComesUntilUT = side.ComesFromUT + 1.0;
                sidesIn.Add(new KeyValuePair<double, LaunchSide>(degrees, side));
                sides[(index, "way in " + sidesIn.Count.ToString(CultureInfo.InvariantCulture))] = new ReadSide { AtStation = side, Frames = new List<List<TrajectoryPoint>>() };
            }
            if (!comes)
            {
                look.AtStation = side;
                return;
            }
            look.AtStation.From = side;
            look.On = arc.HasValue && look.Tilt.HasValue ? look.Tilt.Value.Turn(arc.Value) : arc;
        }

        /// <summary>What is flown from the station to the end of the coast that starts at it moves along with the station, or is on
        /// that coast. An orbit is told as the launch's own; a sample is told to be on it, or to be moved.</summary>
        private void LookWhereItLeaves(int index, double ut, double at, ref ShownAt look)
        {
            BesideStationPaths.ToldLeave leave = LeaveOf(index);
            if (leave.Coast == null || refusal != null || look.AtStation != null || look.On.HasValue || !leave.Coast.TryTellMove(at, out OrbitSegment? coast, out OrbitSegment then, leave.GoesOn))
                return;
            // From where it circled it goes back to its own path, which its way down may have moved (LookOnItsWayDown): the station it left
            // is no more in that.
            bool isBack = leave.Coast.TryTellAside(at, out _, out _, out _, out bool back) && back, isMoved = false;
            OrbitSegment now = then;
            if (isBack && TryTellWayDown(index, ut, at, out OrbitSegment waitsOn, out OrbitSegment waitedOn, out bool isSpread) && !isSpread)
            {
                isMoved = true;
                now = waitsOn;
                then = waitedOn;
            }
            else if (isBack && look.Tilt.HasValue)
                now = look.Tilt.Value.Turn(now);
            (int, string) key = (index, isMoved ? "back, down" : isBack ? "back" : "left");
            if (!sides.TryGetValue(key, out ReadSide read))
            {
                LaunchSide side = isBack ? MakeUnseenSide(index, ut, at, look, now) : MakeSide(leave.StationPid, leave.StationGuid, rows[index], at, leave.StationOrbit);
                // The game moves each sample with the station at that sample's own date, also where the ship hurries.
                side.ByShipsClock = true;
                double ahead = leave.AheadSeconds + leave.Coast.OffsetSeconds - (ClockUT(ut) - at);
                if (!isBack && Math.Abs(ahead) > SameSeconds)
                    SetAhead(side, ahead);
                SetLeave(side, leave.Coast, then, at);
                // It never comes over to the station again.
                side.ComesFromUT = leave.Coast.JoinUT + 1.0;
                side.ComesUntilUT = leave.Coast.JoinUT + 2.0;
                sides[key] = read = new ReadSide { AtStation = side, Frames = new List<List<TrajectoryPoint>>() };
            }
            look.AtStation = read.AtStation;
            look.On = coast.HasValue && look.Tilt.HasValue ? look.Tilt.Value.Turn(coast.Value) : coast;
        }

        // Closer than this nobody sees that the path is not where the station is.
        private const double SamePathMeters = 0.5;

        private double AheadOf(in OrbitSegment orbit, double stationUT, double clockUT)
        {
            double lap = LapSeconds(orbit), ahead = lap > 0.0 ? Math.IEEERemainder(stationUT - clockUT, lap) : stationUT - clockUT;
            return Math.Abs(ahead) * Math.Sqrt(bodies.GravParameter(orbit.bodyName) / Math.Abs(orbit.semiMajorAxis)) > SamePathMeters ? ahead : double.NaN;
        }

        private static void SetLeave(LaunchSide side, StationLeaveCoast coast, in OrbitSegment then, double at)
        {
            side.StationThen = then;
            if (coast.TryTellAside(at, out StationAside aside, out double fromUT, out double untilUT, out bool back))
            {
                side.Aside = aside;
                side.SlidesFromUT = fromUT;
                side.SlidesUntilUT = untilUT;
                side.SlidesBack = back;
                return;
            }
            side.SlidesFromUT = coast.SlidesFromUT;
            side.SlidesUntilUT = coast.SlidesUntilUT;
            side.SlidesBack = !double.IsNaN(coast.SlidesUntilUT);
        }

        // The flight's own ships are told by their recordings. Beside a vessel that a section names by its number alone a ship is
        // drawn on its own samples (ForeignAnchorSection), and beside the real one only where a plan leads it there, which is told
        // apart. A recording looped beside a live vessel is neither.
        private bool IsBesideAKnownShip(in TrackSection section, Recording rec)
        {
            if (Stations == null)
                return false;
            string anchor = GhostPlaybackLogic.NormalizeTurnBackAnchorId(section.anchorRecordingId);
            if (!string.IsNullOrEmpty(anchor))
                return tree != null && tree.Recordings.ContainsKey(anchor);
            return ForeignAnchorSection.IsForeignAnchored(section, rec.LoopAnchorVesselId);
        }

        /// <summary>
        /// Whether a stretch recorded beside a vessel of the flight's own tree is drawn beside the real one now, as
        /// <c>SettleBesideLiveStation</c> has it. False, with nothing said, for one that is drawn on the ship's own path.
        /// </summary>
        private bool TryLookLeaving(int index, IPlaybackTrajectory drawn, double ut, double at, in ShownAt look, out LaunchSide side)
        {
            side = null;
            Recording rec = rows[index], station;
            if (Stations == null || rec.ParentAnchorRecordingId != null || rec.LoopAnchorVesselId != 0u || tree == null
                || GhostPlaybackLogic.DrawsFromOwnSamples(unit, rec, ut, at))
                return false;
            List<TrackSection> sections = drawn.TrackSections;
            int s = sections == null ? -1 : GhostPlaybackEngine.DrawnSectionIndex(drawn, at, false);
            if (s < 0)
                return false;
            if (sections[s].referenceFrame == ReferenceFrame.Relative)
            {
                if (!tree.Recordings.TryGetValue(GhostPlaybackLogic.NormalizeTurnBackAnchorId(sections[s].anchorRecordingId) ?? "", out station)
                    || TurnedLeaveOf(station)?.Station.RecordingId == ShipRowId.Recorded(rec.RecordingId))
                    return false;
            }
            else
            {
                StationLeaveStretch leave = sections[s].referenceFrame == ReferenceFrame.Absolute ? TurnedLeaveOf(rec) : null;
                if (leave == null || !leave.TryFind(at, sections[s].frames, out s))
                    return false;
                sections = leave.Sections;
                station = leave.Station;
            }
            if (station.VesselPersistentId == 0u
                || Array.IndexOf(GhostPlaybackLogic.LoopUnitSet.StationsAsRecordedAt(unit, at) ?? new uint[0], station.VesselPersistentId) >= 0)
                return false;
            StationLiveOrbit live = Stations.ReadStationOrbit(station.VesselPersistentId, station.RecordedVesselGuid);
            if (!live.Found)
                return false;
            if (live.OnSurface)
            {
                // Beside a base that stands where the recording left it the ship is on its own path.
                if (!LoopStationAnchor.TryInterpolateRelativeOffset(sections[s].frames, at, out Vector3d fromIt, out _)
                    || !TryPlacesOverGround(sections, s, at, ut, look, live, out Vector3d ship, out Vector3d itsBase)
                    || !((itsBase + ((Vector3d)TrajectoryMath.PureRotateVector(live.SurfaceAttitude, fromIt)).xzy - ship).magnitude <= BaseMovedMeters + BaseTurnedShare * fromIt.magnitude))
                    Refuse(default(ShownAt), Base, rec, at);
                return false;
            }
            // One that cannot stand where the recording had it is read further along its orbit.
            StartStationPhase phase = GhostPlaybackEngine.ResolveCarrierStartStationPhase(unit, index, ut);
            bool hasPhase = phase.IsSet && phase.Pid == station.VesselPersistentId;
            double lead = hasPhase ? phase.LeadSeconds(at, ut) : 0.0;
            double since = StationLeaveBlend.StretchStartUT(sections, s, tree.Recordings);
            // It stays beside the station up to where it begins to circle; what it does after that goes by another clock.
            bool stays = LeaveOf(index).StaysAt(at, ut);
            (int, string) key = (index, (stays ? "stays " : "leave ") + since.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
            if (!sides.TryGetValue(key, out ReadSide read))
            {
                side = MakeSide(station.VesselPersistentId, station.RecordedVesselGuid, rec, at);
                if (side == null)
                    return false;
                // As the scenes will ask of the rows they draw by then: before the first launch those are not drawn on yet.
                side.ByShipsClock = hasPhase;
                if (hasPhase)
                    SetAhead(side, lead - (ClockUT(ut) - ut));
                bool fliesOn = rec.Tail != null && rec.Tail.FliesOn;
                if (!stays && StationLeaveBlend.TryFindHandOver(sections, s, tree.Recordings, out double startUT, out double endUT, fliesOn))
                {
                    side.LeavesFromUT = startUT;
                    side.LeavesUntilUT = endUT;
                }
                // Its own path there moves along with the station.
                StationLeaveCoast coast = LeaveOf(index).Coast;
                if (coast?.TryTellMove(at, out _, out OrbitSegment then) == true)
                    SetLeave(side, coast, then, at);
                List<TrackSection> of = sections;
                read = new ReadSide { AtStation = side, Frames = new List<List<TrajectoryPoint>>() };
                for (int k = 0; k < of.Count; k++)
                    if (of[k].referenceFrame == ReferenceFrame.Relative && StationLeaveBlend.StretchStartUT(of, k, tree.Recordings) == since)
                        read.Frames.Add(of[k].frames);
                read.At = date =>
                {
                    int k = StationLeaveBlend.DrawnSectionAt(of, date);
                    return k < 0 || of[k].referenceFrame != ReferenceFrame.Relative ? null
                        : PlaceAt(LoopStationAnchor.TryInterpolateRelativeOffset(of[k].frames, date, out Vector3d offset, out Quaternion rotation), date, offset, rotation);
                };
                sides[key] = read;
            }
            side = read.AtStation;
            // A station that is elsewhere takes no part, unless the launch brings its ship there.
            PlaceBeside? place = side.StationThen.HasValue ? null : read.At(at);
            if (place.HasValue && TryPlacesOverGround(sections, s, at, ut, look, new StationLiveOrbit { Elements = side.StationOrbit }, out Vector3d own, out Vector3d there, side.ByShipsClock ? ClockUT(ut) - ut : 0.0)
                && StationLeaveBlend.IsOutOfDockingRange((own - there).magnitude - place.Value.Offset.magnitude)
                && units.VisitsLiveStation(rec.RecordingId, station.VesselPersistentId, station.RecordedVesselGuid, since, ut, rows) != true)
            {
                side = null;
                return false;
            }
            return true;
        }

        private StationLeaveStretch TurnedLeaveOf(Recording rec)
        {
            if (rec == null)
                return null;
            string key = ShipRowId.Recorded(rec.RecordingId);
            if (turnedLeaves.TryGetValue(key, out StationLeaveStretch leave))
                return leave;
            return turnedLeaves[key] = StationLeaveInversion.Derive(tree, rec.ShipRowOf ?? rec, out _);
        }

        // The ship on its own path and the station, both over the ground of the same date.
        private bool TryPlacesOverGround(List<TrackSection> sections, int s, double at, double ut, in ShownAt look, in StationLiveOrbit station, out Vector3d ship, out Vector3d itsStation, double aheadSeconds = 0.0)
        {
            ship = itsStation = default(Vector3d);
            List<TrajectoryPoint> own = StationLeaveBlend.OwnSamplesAt(sections, s, at, new List<TrajectoryPoint>(2));
            BodyRotation? body = own == null ? null : Stations.BodyRotationOf(own[0].bodyName);
            if (!body.HasValue || station.Elements.bodyName != own[0].bodyName)
                return false;
            int next = 1;
            while (next < own.Count - 1 && own[next].ut < at)
                next++;
            TrajectoryPoint a = own[next - 1], b = own[next];
            double t = b.ut > a.ut ? (at - a.ut) / (b.ut - a.ut) : 0.0;
            double shipLatitude = a.latitude + (b.latitude - a.latitude) * t, shipLongitude = TrajectoryMath.LerpLongitudeDegrees(a.longitude, b.longitude, t);
            // Turned into the station's orbit as the ship is, unless the launch hands its samples out turned.
            List<TrajectoryPoint> frames = sections[s].bodyFixedFrames;
            if (look.Tilt.HasValue && ReferenceEquals(TiltedSamples.RecordedOf(frames), frames))
                look.Tilt.Value.InFrameAt(TrajectoryMath.BoundaryFrame.RotationAngleDegAt(body.Value, at)).TurnPlace(ref shipLatitude, ref shipLongitude);
            ship = TrajectoryMath.BoundaryFrame.BodyFixedCartesian(shipLatitude, shipLongitude + look.GroundTurn, a.altitude + (b.altitude - a.altitude) * t, body.Value.Radius);
            OrbitSegment there = station.Elements;
            there.epoch -= aheadSeconds;
            there.startUT = ut - 1.0;
            there.endUT = ut + 1.0;
            double latitude = station.Latitude, longitude = station.Longitude, altitude = station.Altitude;
            if (!station.OnSurface && !TrajectoryMath.BoundaryFrame.TryOrbitSegmentBodyFixedAtUT(new List<OrbitSegment> { there }, ut, name => Stations.BodyRotationOf(name),
                    out _, out latitude, out longitude, out altitude))
                return false;
            itsStation = TrajectoryMath.BoundaryFrame.BodyFixedCartesian(latitude, longitude, altitude, body.Value.Radius);
            return true;
        }

        // ------------------------------------------------------------------ what is written of it

        // Where the ship is beside each station it is drawn from, for all the time that was recorded beside it: every launch
        // tells the same then, wherever it begins.
        private void ReadPlaces(int index, List<LaunchStretch> stretches)
        {
            foreach (KeyValuePair<(int, string), ReadSide> of in sides)
            {
                if (of.Key.Item1 != index || (of.Value.Frames.Count == 0 && of.Value.Along == null) || !stretches.Exists(s => s.AtStation != null && (s.AtStation == of.Value.AtStation || s.AtStation.From == of.Value.AtStation)))
                    continue;
                var dates = new List<double>();
                foreach (List<TrajectoryPoint> frames in of.Value.Frames)
                    foreach (TrajectoryPoint sample in frames ?? new List<TrajectoryPoint>())
                        dates.Add(sample.ut);
                dates.Sort();
                List<TrajectoryPoint> along = of.Value.Along;
                if (along != null && !LaunchSide.TryThin(along.ConvertAll(sample => sample.ut), date => PlaceOn(along, date), of.Value.AtStation.Along, LaunchSide.SameAlongPerMeter))
                    Refuse(default(ShownAt), PlaceUnknown, rows[index], rows[index].StartUT);
                if (of.Value.Frames.Count == 0)
                    continue;
                if (!LaunchSide.TryThin(dates, of.Value.At, of.Value.AtStation.Places))
                    Refuse(default(ShownAt), PlaceUnknown, rows[index], rows[index].StartUT);
            }
            // How long it flies beside a station goes by the launch.
            if (BesideSamples(stretches, bodies.GravParameter) > 0.9 * LoopStationAnchor.MostBesideSamples)
                Refuse(default(ShownAt), StaysLong, rows[index], stretches.FindLast(s => s.AtStation != null).RecordedUT);
        }

        /// <summary>How many samples a rival's game writes the ship out with where it is beside a station: many a second, so that
        /// the two do not shake. On its way there on its own path it has those of its recording, and docked for long those round the
        /// date that is shown.</summary>
        internal static double BesideSamples(List<LaunchStretch> stretches, Func<string, double> gravParameter)
        {
            double samples = 0.0;
            foreach (LaunchStretch stretch in stretches)
                if (stretch.AtStation != null && !stretch.Stands)
                {
                    OrbitSegment orbit = stretch.AtStation.StationOrbit;
                    double ownPath = double.IsNaN(stretch.AtStation.ComesFromUT) ? 0.0 : Math.Max(0.0, stretch.AtStation.ComesFromUT - stretch.RecordedUT);
                    samples += Math.Max(0.0, stretch.Seconds - ownPath) / LoopStationAnchor.BesideStepSeconds(orbit.semiMajorAxis * (1.0 - orbit.eccentricity), gravParameter(orbit.bodyName));
                }
            return samples;
        }
    }
}
