using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // The ships that are on their way when their station is moved: the units built since draw them on another path, and they
    // go over to it from where they were drawn (PathCrossOver). Looked at once, as a set is built.
    internal sealed partial class BesideStationPaths
    {
        // A path read twice is the same one up to here: a ship that goes over already keeps doing so.
        private const double SamePathMeters = 5.0;
        // Further round its body than this it is not told which way round the ship goes over.
        private const double MostDegrees = 170.0;

        // With less time than this to where something leaves it, it is not on its new path by then.
        private const double ShortestToAPartingSeconds = 60.0;

        private sealed class CrossOver
        {
            internal double LaunchUT;
            internal PathCrossOver Path;
            internal LaunchPathChange Over, Both;
        }

        private readonly Dictionary<string, CrossOver> crossOvers = new Dictionary<string, CrossOver>(StringComparer.Ordinal);
        private bool readsWithout;

        /// <summary>How the launch in the air at <paramref name="liveUT"/>, or the copy <paramref name="copyCycle"/>, of row
        /// <paramref name="index"/> differs from the path its unit has for it: its coast from a real station
        /// (<see cref="LeaveOf"/>), and its way over from the path it was on when its station was moved. Null for neither.</summary>
        internal LaunchPathChange ChangeOf(
            GhostPlaybackLogic.LoopUnitSet units, int index, in GhostPlaybackLogic.LoopUnit unit, double liveUT, long copyCycle)
        {
            LaunchPathChange leave = LeaveOf(units, index, unit, liveUT, copyCycle);
            if (crossOvers.Count == 0 || aiming || readsWithout || rows == null || index < 0 || index >= rows.Count
                || !crossOvers.TryGetValue(rows[index]?.RecordingId ?? "", out CrossOver over)
                || !IsOnLaunch(unit, liveUT, copyCycle, over.LaunchUT))
                return leave;
            if (leave == null)
                return over.Path;
            if (!ReferenceEquals(over.Over, leave))
            {
                over.Over = leave;
                over.Both = new BothPathChanges(leave, over.Path);
            }
            return over.Both;
        }

        /// <summary>Whether a ship of row <paramref name="index"/> goes over to another path.</summary>
        internal bool GoesOver(int index)
            => crossOvers.Count > 0 && rows != null && index >= 0 && index < rows.Count && crossOvers.ContainsKey(rows[index]?.RecordingId ?? "");

        /// <summary>Whether the ship of recording <paramref name="recordingId"/> is on its way over at the recorded time
        /// <paramref name="atUT"/>.</summary>
        internal bool GoesOverAt(string recordingId, in GhostPlaybackLogic.LoopUnit unit, double liveUT, double atUT)
            => crossOvers.Count > 0 && recordingId != null && crossOvers.TryGetValue(recordingId, out CrossOver over)
                && atUT >= over.Path.StartUT && atUT <= over.Path.UntilUT
                && IsOnLaunch(unit, liveUT, GhostPlaybackLogic.PrimaryCopyCycle, over.LaunchUT);

        private static bool IsOnLaunch(in GhostPlaybackLogic.LoopUnit unit, double liveUT, long copyCycle, double launchUT)
            => !GhostPlaybackLogic.UnitMemberOverlaps(unit)
                && (copyCycle != GhostPlaybackLogic.PrimaryCopyCycle || !double.IsNaN(liveUT))
                && GhostPlaybackLogic.TryResolveCycle(unit, liveUT, copyCycle, out long cycle)
                && Math.Abs(unit.Launches.LaunchUT(cycle) - launchUT) <= SameClockSeconds;

        /// <inheritdoc/>
        public void GoOverFrom(
            GhostPlaybackLogic.LoopUnitSet before, IReadOnlyList<Recording> rowsBefore, Func<string, int> rowBefore,
            GhostPlaybackLogic.LoopUnitSet units, IEnumerable<int> members, double liveUT)
        {
            before = before.TimedAt(liveUT);
            units = units.TimedAt(liveUT);
            BesideStationPaths pathsBefore = before.BesideStations;
            foreach (int index in members)
            {
                string id = rows[index]?.RecordingId;
                int was = id == null ? -1 : rowBefore(id);
                if (was < 0 || !units.TryGetUnitForMember(index, out GhostPlaybackLogic.LoopUnit unit)
                    || !before.TryGetUnitForMember(was, out GhostPlaybackLogic.LoopUnit unitBefore)
                    || GhostPlaybackLogic.UnitMemberOverlaps(unit) || GhostPlaybackLogic.UnitMemberOverlaps(unitBefore)
                    || !GhostMapPresence.TryReadDrawnShip(before, rowsBefore, was, liveUT, null, source, out GhostMapPresence.DrawnShip drawn)
                    || !GhostMapPresence.TryReadDrawnShip(units, rows, index, liveUT, drawn, source, out GhostMapPresence.DrawnShip now)
                    || !string.Equals(drawn.BodyName, now.BodyName, StringComparison.Ordinal)
                    || !GhostPlaybackLogic.TryComputeUnitLoopUT(unit, liveUT, out double loopUT, out long cycle))
                    continue;
                double launchUT = unit.Launches.LaunchUT(cycle), gap = (drawn.Place - now.Place).magnitude;
                CrossOver going = null;
                if (pathsBefore != null && pathsBefore.crossOvers.TryGetValue(id, out going)
                    && !IsOnLaunch(unitBefore, liveUT, GhostPlaybackLogic.PrimaryCopyCycle, going.LaunchUT))
                    going = null;
                if (going != null && now.HeadUT < going.Path.UntilUT && IsUnchanged(pathsBefore, before, rowsBefore, was, liveUT, drawn, now))
                {
                    crossOvers[id] = new CrossOver { LaunchUT = launchUT, Path = going.Path };
                    continue;
                }
                // From a station that was pushed it is drawn where it was all the same.
                if (!(gap > PathCrossOver.SmallestMeters) || (going == null && now.AtItsStation))
                    continue;
                string outcome = Start(units, index, unit, cycle, launchUT, loopUT, liveUT, drawn, now,
                    going == null ? double.NegativeInfinity : going.Path.UntilUT, out PathCrossOver path);
                if (path != null)
                    crossOvers[id] = new CrossOver { LaunchUT = launchUT, Path = path };
                LogCrossOver(id, launchUT, liveUT, gap, drawn, now, outcome);
            }
        }

        /// <summary>The ways over of these paths, for the save. The nodes it wrote.</summary>
        internal List<ConfigNode> SaveCrossOvers(ConfigNode parent, string nodeName, HashSet<string> written)
        {
            var nodes = new List<ConfigNode>();
            foreach (KeyValuePair<string, CrossOver> over in crossOvers)
            {
                if (!written.Add(over.Key))
                    continue;
                ConfigNode node = parent.AddNode(nodeName);
                node.AddValue("recording", over.Key);
                node.AddValue("launchUT", over.Value.LaunchUT.ToString("R", CultureInfo.InvariantCulture));
                over.Value.Path.SaveInto(node);
                nodes.Add(node);
            }
            return nodes;
        }

        /// <inheritdoc/>
        public void TakeUpCrossOver(GhostPlaybackLogic.LoopUnitSet units, int index, ConfigNode node, double liveUT)
        {
            units = units.TimedAt(liveUT);
            string id = rows[index].RecordingId, outcome = "it is on no launch";
            if (double.TryParse(node.GetValue("launchUT"), NumberStyles.Float, CultureInfo.InvariantCulture, out double launchUT)
                && units.TryGetUnitForMember(index, out GhostPlaybackLogic.LoopUnit unit)
                && IsOnLaunch(unit, liveUT, GhostPlaybackLogic.PrimaryCopyCycle, launchUT)
                && GhostMapPresence.TryReadDrawnShip(units, rows, index, liveUT, null, source, out GhostMapPresence.DrawnShip now)
                && string.Equals(now.BodyName, node.GetValue("body"), StringComparison.Ordinal))
            {
                PathCrossOver path = PathCrossOver.TryLoad(node, now.Orbits, source.BodyRotationOf(now.BodyName).Value, out outcome);
                if (path != null)
                {
                    crossOvers[id] = new CrossOver { LaunchUT = launchUT, Path = path };
                    outcome = path.Describe();
                }
            }
            ParsekLog.Info(LoopStationAnchor.Tag, $"path moved under way before the save: rec={id} launch={node.GetValue("launchUT")} {outcome}");
        }

        // The path the ship goes over to is the one it was going over to.
        private static bool IsUnchanged(
            BesideStationPaths pathsBefore, GhostPlaybackLogic.LoopUnitSet before, IReadOnlyList<Recording> rowsBefore, int was,
            double liveUT, in GhostMapPresence.DrawnShip drawn, in GhostMapPresence.DrawnShip now)
        {
            pathsBefore.readsWithout = true;
            try
            {
                return GhostMapPresence.TryReadDrawnShip(before, rowsBefore, was, liveUT, drawn, pathsBefore.source,
                        out GhostMapPresence.DrawnShip without)
                    && (without.Place - now.Place).magnitude <= SamePathMeters && (without.Own - now.Own).magnitude <= SamePathMeters;
            }
            finally
            {
                pathsBefore.readsWithout = false;
            }
        }

        // The recorded time stands from about nearUT on, and the ship flies on along its orbit meanwhile: when it goes on, and by how
        // much farther ahead of it the ship is by then.
        private static bool TryReadStand(
            in GhostPlaybackLogic.LoopUnit unit, long cycle, double launchUT, double nearUT, double untilUT, double offset, ref double standsAtUT,
            out double seconds)
        {
            seconds = 0.0;
            if (!(nearUT < untilUT))
                return false;
            // Nothing is flown between a wait at the edge of a planet's reach and the orbits round it.
            double after = Math.Min(untilUT, nearUT + BeforeWaitSeconds + 5.0 * SameClockSeconds);
            if (!TryReadClock(unit, cycle, launchUT, after, out double offsetAfter) && !TryReadClock(unit, cycle, launchUT, after = untilUT, out offsetAfter))
                return false;
            if (!(offsetAfter - offset > PathCrossOver.ShortestSeconds))
                return false;
            standsAtUT = after;
            seconds = offsetAfter - offset;
            return true;
        }

        private string Start(
            GhostPlaybackLogic.LoopUnitSet units, int index, in GhostPlaybackLogic.LoopUnit unit, long cycle, double launchUT, double loopUT,
            double liveUT, in GhostMapPresence.DrawnShip drawn, in GhostMapPresence.DrawnShip now, double atLeastUntilUT, out PathCrossOver path)
        {
            path = null;
            double degrees = Vector3d.Angle(drawn.Place, now.Place), gap = (drawn.Place - now.Place).magnitude;
            if (degrees > MostDegrees)
                return "too far round the body";
            if (now.Circles)
                return "it waits";
            double offset = liveUT - loopUT;
            if (!KeepsTheClock(unit, cycle, loopUT, offset))
                return "its clock stands";
            // The orbits it is on until it comes to another body, waits, or its recording ends.
            double until = rows[index].EndUT;
            foreach (OrbitSegment s in now.Orbits ?? new List<OrbitSegment>())
                if (s.startUT > now.HeadUT && !string.Equals(s.bodyName, now.BodyName, StringComparison.Ordinal))
                    until = Math.Min(until, s.startUT);
            double takes = StationApproachCoast.SlideSecondsFor(gap), goesOnUT = LastOnTheClock(unit, cycle, now.HeadUT, offset, until), endLead = 0.0;
            if (now.OnSamples || !(goesOnUT - now.HeadUT < takes) || !TryReadStand(unit, cycle, launchUT, goesOnUT, until, offset, ref goesOnUT, out endLead))
            {
                until = Math.Min(goesOnUT, Math.Max(atLeastUntilUT, now.HeadUT + takes));
                // What leaves it on the way, or is beside it, is on the new path at once.
                double partsUT = FirstPartingUT(rows[index], now.HeadUT);
                if (partsUT - now.HeadUT >= ShortestToAPartingSeconds)
                    until = Math.Min(until, partsUT);
            }
            else
                until = goesOnUT;
            TrajectoryMath.AxisTurn back = TrajectoryMath.AxisTurn.Onto(now.Own, now.OwnSpeed, now.Place, now.Speed).Inverse();
            path = PathCrossOver.TryMake(new PathCrossOver.Ask
            {
                Orbits = now.Orbits, Body = source.BodyRotationOf(now.BodyName).Value, FromUT = now.HeadUT, UntilUT = until,
                Now = now.Own, Drawn = back.Rotate(drawn.Place),
                LeadSeconds = now.LeadSeconds, EndLeadSeconds = endLead > 0.0 ? now.LeadSeconds + endLead : 0.0,
            }, out string reason);
            return path?.Describe() ?? reason;
        }

        private static void LogCrossOver(
            string id, double launchUT, double liveUT, double gap, in GhostMapPresence.DrawnShip drawn, in GhostMapPresence.DrawnShip now,
            string outcome)
        {
            var ic = CultureInfo.InvariantCulture;
            ParsekLog.InfoRateLimited(LoopStationAnchor.Tag, "cross-over|" + id + "|" + launchUT.ToString("F0", ic),
                $"path moved under way: rec={id} launch={launchUT.ToString("F1", ic)} ut={liveUT.ToString("F1", ic)} "
                + $"replay={drawn.HeadUT.ToString("F1", ic)}->{now.HeadUT.ToString("F1", ic)} moved={gap.ToString("F0", ic)}m {outcome}", 5.0);
        }
    }
}
