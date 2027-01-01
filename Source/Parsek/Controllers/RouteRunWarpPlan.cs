using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>Why a warp to a route's next run ends where it does.</summary>
    internal enum RouteRunWarpEnd
    {
        /// <summary>Just before the run starts.</summary>
        Launch,
        /// <summary>Just before an alarm that stops time warp.</summary>
        Alarm,
        /// <summary>The player's own ship has a maneuver to fly.</summary>
        Maneuver,
        /// <summary>The player's own ship meets air or ground.</summary>
        Danger,
        /// <summary>The player's own ship's path is not worked out further: it is looked at again there.</summary>
        PathEnd,
    }

    /// <summary>The player's own ship as the warp reads it.</summary>
    internal sealed class RouteRunWarpShip
    {
        /// <summary>A flight scene with a ship of the player's in it.</summary>
        internal bool HasShip;
        /// <summary>Stock lets no time warp run with the ship as it is now; null when it does.</summary>
        internal string StockBlock;
        internal List<double> NodeUTs = new List<double>();
        /// <summary>When the ship meets air or ground; positive infinity for never.</summary>
        internal double DangerUT = double.PositiveInfinity;
        /// <summary>How far ahead the path is known; positive infinity for all of it.</summary>
        internal double PathKnownUntilUT = double.PositiveInfinity;
    }

    /// <summary>Where a warp to a route's next run stops, and why.</summary>
    internal struct RouteRunWarpPlan
    {
        internal double TargetUT;
        internal RouteRunWarpEnd End;
        /// <summary>The instant <see cref="TargetUT"/> stops ahead of: the launch, the alarm, the maneuver,
        /// the meeting with air or ground.</summary>
        internal double CauseUT;
        internal JumpEnd Alarm;
    }

    /// <summary>
    /// Where a warp to a supply route's next run stops, pure (owner request 2027-01-01: "a soft time warp
    /// like we use for Rewatch, stopping at 1x right before the route run starts"). The run start, less the
    /// lead a rewatch jump has; earlier for an alarm that stops warp, as every jump of Parsek's does
    /// (<see cref="JumpAlarmStop"/>), and for the player's own ship, with the leads a far watch hands it back
    /// at (<see cref="FarWatchShipSafety"/>).
    /// </summary>
    internal static class RouteRunWarpPlanner
    {
        /// <summary>A launch worked out again that is no more than this off is the same launch.</summary>
        internal const double SameLaunchSeconds = 0.5;

        /// <summary>The plan for a launch at <paramref name="launchUT"/>. A cause already closer than its
        /// lead gives a target at or before <paramref name="nowUT"/>: see <see cref="CanStart"/>.</summary>
        internal static RouteRunWarpPlan Make(double nowUT, double launchUT, RouteRunWarpShip ship,
            Func<double, double, JumpEnd> alarmOnTheWay)
        {
            var plan = new RouteRunWarpPlan
            {
                TargetUT = launchUT - RewatchJumpRows.LeadSeconds,
                End = RouteRunWarpEnd.Launch,
                CauseUT = launchUT,
            };
            if (ship != null && ship.HasShip)
            {
                for (int i = 0; i < ship.NodeUTs.Count; i++)
                    if (ship.NodeUTs[i] > nowUT)
                        StopAhead(ref plan, ship.NodeUTs[i], FarWatchShipSafety.NodeLeadSeconds, RouteRunWarpEnd.Maneuver);
                StopAhead(ref plan, ship.DangerUT, FarWatchShipSafety.DangerLeadSeconds, RouteRunWarpEnd.Danger);
                StopAhead(ref plan, ship.PathKnownUntilUT, FarWatchShipSafety.DangerLeadSeconds, RouteRunWarpEnd.PathEnd);
            }
            if (alarmOnTheWay != null && plan.TargetUT > nowUT)
            {
                JumpEnd alarm = alarmOnTheWay(nowUT, plan.TargetUT);
                if (!alarm.Arrives)
                {
                    plan.TargetUT = alarm.UT;
                    plan.End = RouteRunWarpEnd.Alarm;
                    plan.CauseUT = alarm.AlarmUT;
                    plan.Alarm = alarm;
                }
            }
            return plan;
        }

        private static void StopAhead(ref RouteRunWarpPlan plan, double causeUT, double leadSeconds, RouteRunWarpEnd end)
        {
            if (!(causeUT - leadSeconds < plan.TargetUT))
                return;
            plan.TargetUT = causeUT - leadSeconds;
            plan.CauseUT = causeUT;
            plan.End = end;
        }

        /// <summary>A warp to <paramref name="plan"/>'s target is worth starting: far enough ahead, as a
        /// rewatch jump's moment must be (<see cref="RewatchJumpRows.IsAhead"/>).</summary>
        internal static bool CanStart(RouteRunWarpPlan plan, double nowUT)
        {
            return RewatchJumpRows.IsAhead(plan.TargetUT, nowUT);
        }

        /// <summary>Why no warp starts although the next run is ahead, null when the run's own start is the
        /// reason (the window says that one) or there is none.</summary>
        internal static string BlockedReason(RouteRunWarpPlan plan, RouteRunWarpShip ship, double nowUT)
        {
            if (ship != null && ship.HasShip && ship.StockBlock != null)
                return ship.StockBlock;
            if (CanStart(plan, nowUT))
                return null;
            switch (plan.End)
            {
                case RouteRunWarpEnd.Alarm: return "An alarm is about to ring";
                case RouteRunWarpEnd.Maneuver: return "Your ship's next maneuver is too close";
                case RouteRunWarpEnd.Danger: return "Your ship is too close to air or ground to warp";
                case RouteRunWarpEnd.PathEnd: return "Your ship's path is not known far enough ahead to warp";
                default: return null;
            }
        }

        /// <summary>What stock's own clear-to-save answer means for time warp: the cases stock also refuses
        /// high warp in (decompiled <c>TimeWarp.getMaxOnRailsRateIdx</c>). Throttled up is none of them.</summary>
        internal static string StockBlockText(FarWatchRefusal stock)
        {
            switch (stock)
            {
                case FarWatchRefusal.NotInAtmosphere: return "No time warp while your ship is in the atmosphere";
                case FarWatchRefusal.NotUnderAcceleration: return "No time warp while your ship accelerates";
                case FarWatchRefusal.NotWhileMovingOverSurface: return "No time warp while your ship moves over the ground";
                case FarWatchRefusal.NotWhileAboutToCrash: return "No time warp while your ship is about to crash";
                case FarWatchRefusal.NotWhileOnALadder: return "No time warp while your kerbal is on a ladder";
                default: return null;
            }
        }

        /// <summary>
        /// When the ship on <paramref name="path"/> meets air or ground: the first time it is below the top of a
        /// body's atmosphere, or the impact the walk ended in. Unlike the far watch's check it takes no margin:
        /// the ship stays the active one, so stock's own warp limits still hold. Also how far the path is known.
        /// </summary>
        internal static void ReadPath(FarWatchSafetyPath path, IDictionary<string, double> atmosphereTopRadius,
            double nowUT, out double dangerUT, out double knownUntilUT)
        {
            dangerUT = double.PositiveInfinity;
            knownUntilUT = double.PositiveInfinity;
            if (path == null || path.Ending == FarWatchPathEnding.Failed)
                return;
            int count = path.Segments != null ? path.Segments.Count : 0;
            for (int i = 0; i < count; i++)
            {
                FarWatchConic c = path.Segments[i];
                if (c.BodyName == null || !FarWatchConicMath.IsUsable(c)
                    || !atmosphereTopRadius.TryGetValue(c.BodyName, out double top))
                    continue;
                double end = i == count - 1 && path.Ending == FarWatchPathEnding.Final
                    ? double.PositiveInfinity : c.EndUT;
                double from = Math.Max(nowUT, c.StartUT);
                if (from <= end && FarWatchConicMath.TryFirstTimeBelowRadius(c, top, from, end, out double t))
                {
                    dangerUT = t;
                    break;
                }
            }
            if (double.IsNaN(path.EndUT))
                return;
            if (path.Ending == FarWatchPathEnding.Impact)
                dangerUT = Math.Min(dangerUT, path.EndUT);
            else if (path.Ending == FarWatchPathEnding.Truncated)
                knownUntilUT = path.EndUT;
        }

        /// <summary>The one message of a warp that starts.</summary>
        internal static string StartMessage(string routeName, string span)
        {
            return "Warping to the next run of " + (string.IsNullOrEmpty(routeName) ? "the route" : routeName)
                + ", in " + span;
        }

        /// <summary>The message of a warp that stopped for the player's own ship; null for any other end.
        /// An alarm has its own (<see cref="JumpAlarmStop.AnnounceStop"/>).</summary>
        internal static string StopMessage(RouteRunWarpEnd end, string span)
        {
            switch (end)
            {
                case RouteRunWarpEnd.Maneuver: return "Warp stopped: your ship's maneuver is in " + span;
                case RouteRunWarpEnd.Danger: return "Warp stopped: your ship meets air or ground in " + span;
                case RouteRunWarpEnd.PathEnd: return "Warp stopped: your ship's path is not known further ahead";
                default: return null;
            }
        }

        internal const string NoNextRunMessage = "Warp stopped: the route has no next run any more";

        internal const string StockRefusedMessage = "Warp stopped: KSP allows no time warp right now";
    }
}
