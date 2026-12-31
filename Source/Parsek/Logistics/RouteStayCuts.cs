using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Parsek.Logistics
{
    /// <summary>One stretch of docked time left out of a supply route's run.</summary>
    internal struct RouteStayCut
    {
        public double StartUT;
        public double EndUT;

        public double LengthSeconds => EndUT - StartUT;
    }

    /// <summary>A docked stay that stays in the run as recorded, and why.</summary>
    internal struct RouteKeptStay
    {
        public RouteDockedStay Stay;

        /// <summary>A <see cref="RouteStayCuts"/> <c>Kept*</c> token, or the reader's own
        /// <see cref="RouteDockedStay.Reason"/>.</summary>
        public string Reason;
    }

    /// <summary>What <see cref="RouteStayCuts.Plan"/> decides for one route.</summary>
    internal sealed class RouteStayCutPlan
    {
        /// <summary>Sorted by start, never overlapping, all inside the run.</summary>
        public readonly List<RouteStayCut> Cuts = new List<RouteStayCut>();

        /// <summary>The stay each cut is taken from, in step with <see cref="Cuts"/>.</summary>
        public readonly List<RouteDockedStay> CutStays = new List<RouteDockedStay>();

        public readonly List<RouteKeptStay> Kept = new List<RouteKeptStay>();

        /// <summary>The plan with the whole pause at every dock of a stop, as routes switched to a
        /// shorter run before 2026-12-24 play it; null when it leaves out the same time. A route on it
        /// ends its run that way before it switches (<see cref="RouteStaySwitch"/>).</summary>
        public RouteStayCutPlan PausingAtEveryDock;

        /// <summary>How many of <see cref="Cuts"/>, from the first on, lie before the run leaves the
        /// ground: the loop starts that much later, so the flight keeps its times. The rest lie after
        /// everything that is timed and only end the run sooner.</summary>
        public int LeadCuts;

        /// <summary>The seconds of those cuts.</summary>
        public double LeadSeconds
        {
            get
            {
                double total = 0.0;
                for (int i = 0; i < LeadCuts && i < Cuts.Count; i++)
                    total += Cuts[i].LengthSeconds;
                return total;
            }
        }

        /// <summary>The run waits at the station it is timed to and then goes back to its start
        /// station (<see cref="RouteDockedStay.ReturnsToStart"/>): every launch picks its own
        /// waits.</summary>
        public bool ReturnsToStart;

        /// <summary>The stay of those with the most whole laps on rails, null when none has one.</summary>
        public RouteDockedStay ReturnStay;

        /// <summary>The run waits at the station it is timed to and then flies on to this one
        /// other station (<see cref="RouteDockedStay.NextStation"/>): every launch picks its own
        /// waits. Null for every other run.</summary>
        public RouteDockedNext NextStation;

        /// <summary>Why the run does not wait at the station it is timed to for the one after it, null
        /// when it does or flies on to none. For the log.</summary>
        public string NextUntoldReason;

        /// <summary>The stay of those with the most whole laps on rails, or with none the one with
        /// the longest stretch on rails; null when none has a stretch.</summary>
        public RouteDockedStay NextStay;

        public double CutSeconds
        {
            get
            {
                double total = 0.0;
                for (int i = 0; i < Cuts.Count; i++)
                    total += Cuts[i].LengthSeconds;
                return total;
            }
        }
    }

    /// <summary>
    /// Turns the docked stays of a supply route's run into the stretches its loop leaves out
    /// (plan-route-instant-docks.md step 2, owner rulings O1, O5, O7, O10). Pure. Only a landed
    /// stay is cut, and only when the run before it or the run after it stays on the ground
    /// (plan-one-wait-schedule.md 4.5); every other row keeps the stay as recorded, with a reason. Fail closed: a stay the reader could not tell, or whose docked pair
    /// drove or cannot be shown to have stood still, is kept, and so is one during which another ship of the
    /// launch moves, flies, comes or goes (<see cref="MissionStayCuts.AnotherShip"/>).
    /// </summary>
    internal static class RouteStayCuts
    {
        /// <summary>How long the ghost stays docked at each stop on the ground (O5, 2026-12-19),
        /// however many docks the stop has.</summary>
        internal const double GroundPauseSecondsPerStop = GroundDockPause.SecondsPerStop;

        // A stay this close to the pause is the pause: 10 s at a game time of years is not 10.0
        // to the bit.
        private const double MinCutSeconds = GroundDockPause.MinCutSeconds;

        // A window and a stop name the same dock.
        private const double SameDockSeconds = 1.0;

        // Two run lengths this close are the same run.
        private const double SameRunSeconds = 1e-6;

        /// <summary>A docked pair that got farther than this from where it docked, in metres, was
        /// driven while docked, and its stay is kept as recorded: the drive is part of the run, and
        /// the ghost would jump over it. A parked pair settles up to half a metre
        /// (the committed rover fixtures).</summary>
        internal const double MaxDockedMovementMeters = GroundDockPause.MaxMovementMeters;

        /// <summary>A docked pair that turned farther than this from its rotation at the dock, in
        /// degrees, was turned while docked, and its stay is kept as recorded: the ghost would snap
        /// to the new heading over the cut. A parked pair settles by about 1.5 degrees (the relay
        /// rover fixture).</summary>
        internal const double MaxDockedTurnDegrees = GroundDockPause.MaxTurnDegrees;

        internal const string KeptShort = "short-stay";
        internal const string KeptRowNotCut = "row-not-cut";
        internal const string KeptOutsideRun = "outside-run";
        internal const string KeptOverlap = "overlaps-another-stay";
        internal const string KeptMoved = "moved-while-docked";
        internal const string KeptMovementUnread = "movement-unread";
        // A loop plays such a stay as recorded too: the kerbal or the other ship is seen in it.
        internal const string KeptSplit = "split-stay";
        internal const string KeptPerLaunch = "timed-per-launch";
        internal const string KeptOtherStation = "not-the-timed-station";
        internal const string KeptFlightAround = "flight-before-and-after";
        internal const string KeptBeforeUnread = "run-before-unread";

        /// <summary>The cuts and the kept stays of a run [<paramref name="spanStartUT"/>,
        /// <paramref name="spanEndUT"/>] with these docked stays. <paramref name="timedDockUT"/> is
        /// the recorded dock at the station the run is timed to, not a number for none. A run on to
        /// one other station waits for it only with <paramref name="nextStationWaits"/> (the caller passes
        /// StationLadder.NextStationWaitsEnabled; naming it here would pull this type into the knot). Never
        /// null.</summary>
        internal static RouteStayCutPlan Plan(
            IReadOnlyList<RouteDockedStay> stays, double spanStartUT, double spanEndUT,
            double timedDockUT = double.NaN, bool nextStationWaits = false)
        {
            RouteStayCutPlan plan = Plan(stays, spanStartUT, spanEndUT, timedDockUT, nextStationWaits, false);
            RouteStayCutPlan everyDock = Plan(stays, spanStartUT, spanEndUT, timedDockUT, nextStationWaits, true);
            if (Math.Abs(everyDock.CutSeconds - plan.CutSeconds) > SameRunSeconds)
                plan.PausingAtEveryDock = everyDock;
            return plan;
        }

        /// <summary>The plan a route plays while its run takes <paramref name="runSeconds"/>. Pure.</summary>
        internal static RouteStayCutPlan PlayedBy(RouteStayCutPlan plan, double recordedSeconds, double runSeconds)
        {
            RouteStayCutPlan everyDock = plan?.PausingAtEveryDock;
            return everyDock != null
                && Math.Abs(recordedSeconds - everyDock.CutSeconds - runSeconds) <= SameRunSeconds ? everyDock : plan;
        }

        private static RouteStayCutPlan Plan(
            IReadOnlyList<RouteDockedStay> stays, double spanStartUT, double spanEndUT,
            double timedDockUT, bool nextStationWaits, bool pauseAtEveryDock)
        {
            var plan = new RouteStayCutPlan();
            if (stays == null)
                return plan;
            var stops = new GroundDockPause.Stops();
            var ordered = new List<RouteDockedStay>();
            for (int i = 0; i < stays.Count; i++)
            {
                if (stays[i] != null)
                    ordered.Add(stays[i]);
            }
            ordered.Sort((a, b) => a.DockUT.CompareTo(b.DockUT));
            double freeFromUT = spanStartUT;
            uint timedStation = 0; // by its recorded pid, from its first dock on
            for (int i = 0; i < ordered.Count; i++)
            {
                RouteDockedStay stay = ordered[i];
                if (Math.Abs(stay.DockUT - timedDockUT) <= SameDockSeconds)
                    timedStation = stay.StationPid;
                bool timed = stay.ReturnsToStart && timedStation != 0 && stay.StationPid == timedStation;
                if (timed)
                {
                    plan.ReturnsToStart = true;
                    if (stay.WholeLaps > (plan.ReturnStay?.WholeLaps ?? 0))
                        plan.ReturnStay = stay;
                }
                bool waitsForNext = nextStationWaits && !timed && timedStation != 0 && stay.StationPid == timedStation
                    && stay.NextStation != null && stay.NextStation.IsTold;
                if (nextStationWaits && timedStation != 0 && stay.StationPid == timedStation && stay.NextStation?.Reason != null)
                    plan.NextUntoldReason = stay.NextStation.Reason;
                // The run waits for the first station it flies on to; a later visit there starts another leg,
                // which the loop build reads.
                waitsForNext = waitsForNext && (plan.NextStation == null || plan.NextStation.DockUT == stay.NextStation.DockUT);
                if (waitsForNext)
                {
                    plan.NextStation = stay.NextStation;
                    if (IsBetterWait(stay, plan.NextStay))
                        plan.NextStay = stay;
                }
                int stop = pauseAtEveryDock ? i : stay.GroundStop;
                string kept = Decide(stay, stops.KeepSeconds(stop), spanStartUT, spanEndUT, freeFromUT, timed, out RouteStayCut cut);
                stops.Stood(stop, stay.UndockUT - stay.DockUT - cut.LengthSeconds);
                // The stay before the next station, and every one after it in orbit.
                if (plan.NextStation != null && (string.Equals(kept, RouteDockedStays.ReasonOtherStationSearch, StringComparison.Ordinal)
                        || (plan.NextStation.LandsAfter && string.Equals(kept, RouteDockedStays.ReasonLandingAfterOrbit, StringComparison.Ordinal))
                        || string.Equals(kept, KeptOtherStation, StringComparison.Ordinal)))
                    kept = KeptPerLaunch;
                if (kept == null)
                {
                    plan.Cuts.Add(cut);
                    plan.CutStays.Add(stay);
                    // Everything before a lead stay is on the ground, so the lead cuts come first.
                    if (IsLead(stay))
                        plan.LeadCuts = plan.Cuts.Count;
                    freeFromUT = stay.UndockUT;
                }
                else
                {
                    plan.Kept.Add(new RouteKeptStay { Stay = stay, Reason = kept });
                }
            }
            return plan;
        }

        private static bool IsBetterWait(RouteDockedStay stay, RouteDockedStay best)
        {
            double onRails = stay.OnRailsEndUT - stay.OnRailsStartUT;
            if (!(onRails > 0.0))
                return false;
            if (best == null || stay.WholeLaps != best.WholeLaps)
                return best == null || stay.WholeLaps > best.WholeLaps;
            return onRails > best.OnRailsEndUT - best.OnRailsStartUT;
        }

        private static bool IsLead(RouteDockedStay stay)
        {
            return string.Equals(stay.Row, RouteDockedStays.RowLandedLead, StringComparison.Ordinal);
        }

        // Null with the cut set, or the reason the stay is kept.
        private static string Decide(
            RouteDockedStay stay, double keepSeconds, double spanStartUT, double spanEndUT, double freeFromUT, bool timed,
            out RouteStayCut cut)
        {
            cut = default(RouteStayCut);
            if (stay.FliesOn && stay.Before != RouteDockedStayBefore.Ground)
                return stay.Before == RouteDockedStayBefore.Flight ? KeptFlightAround : KeptBeforeUnread;
            if (!stay.IsTold)
                return stay.Reason;
            if (stay.ReturnsToStart)
                return timed ? KeptPerLaunch : KeptOtherStation;
            if (!IsLead(stay) && !string.Equals(stay.Row, RouteDockedStays.RowLandedGround, StringComparison.Ordinal))
                return KeptRowNotCut;
            // Half of what is kept follows the dock and half precedes the undock, so the ghost is seen
            // docking and undocking as recorded and the cut never touches a dock instant.
            double start = stay.DockUT + keepSeconds / 2.0;
            double end = stay.UndockUT - keepSeconds / 2.0;
            if (!(end - start > MinCutSeconds))
                return KeptShort;
            // Written so that an unknown end of the run (NaN) keeps the stay.
            if (!(start > spanStartUT && end < spanEndUT))
                return KeptOutsideRun;
            if (stay.DockUT < freeFromUT)
                return KeptOverlap;
            if (stay.Split)
                return KeptSplit;
            if (stay.OtherShip != null)
                return stay.OtherShip;
            if (double.IsNaN(stay.MovedMeters) || double.IsNaN(stay.TurnedDegrees))
                return KeptMovementUnread;
            if (stay.MovedMeters > MaxDockedMovementMeters || stay.TurnedDegrees > MaxDockedTurnDegrees)
                return KeptMoved;
            cut = new RouteStayCut { StartUT = start, EndUT = end };
            return null;
        }

        /// <summary>
        /// One line: <c>Docked stay cuts: id=... run=... cuts=N cut=... shortRun=...
        /// [start..end] ... kept=K [window=... reason]</c>, at most
        /// <see cref="RouteDockedStays.MaxLoggedStays"/> of each. InvariantCulture.
        /// </summary>
        internal static string FormatLogLine(
            string routeId, double spanStartUT, double spanEndUT, RouteStayCutPlan plan)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            double run = spanEndUT - spanStartUT;
            var sb = new StringBuilder();
            sb.Append("Docked stay cuts: id=").Append(routeId ?? "<none>")
                .Append(" run=").Append(run.ToString("0.###", ic))
                .Append(" cuts=").Append(plan.Cuts.Count.ToString(ic))
                .Append(" cut=").Append(plan.CutSeconds.ToString("0.###", ic))
                .Append(" shortRun=").Append((run - plan.CutSeconds).ToString("0.###", ic));
            if (plan.LeadCuts > 0)
                sb.Append(" lead=").Append(plan.LeadCuts.ToString(ic))
                    .Append(" startsLater=").Append(plan.LeadSeconds.ToString("0.###", ic));
            for (int i = 0; i < plan.Cuts.Count && i < RouteDockedStays.MaxLoggedStays; i++)
            {
                sb.Append(" [").Append(plan.Cuts[i].StartUT.ToString("0.###", ic))
                    .Append("..").Append(plan.Cuts[i].EndUT.ToString("0.###", ic)).Append(']');
            }
            if (plan.NextStation != null)
                sb.Append(" next=").Append(plan.NextStation.StationPid.ToString(ic))
                    .Append('@').Append(plan.NextStation.DockUT.ToString("0.###", ic))
                    .Append(plan.NextStation.MoreStopsAfter ? " " + RouteDockedStays.MoreStops : "")
                    .Append(" waitsAt=").Append(plan.NextStay?.WindowId ?? "<none>");
            sb.Append(" kept=").Append(plan.Kept.Count.ToString(ic));
            for (int i = 0; i < plan.Kept.Count && i < RouteDockedStays.MaxLoggedStays; i++)
            {
                sb.Append(" [window=").Append(plan.Kept[i].Stay.WindowId ?? "<none>")
                    .Append(' ').Append(plan.Kept[i].Reason);
                if (string.Equals(plan.Kept[i].Reason, KeptMoved, StringComparison.Ordinal))
                    sb.Append(" moved=").Append(plan.Kept[i].Stay.MovedMeters.ToString("0.##", ic)).Append('m')
                        .Append(" turned=").Append(plan.Kept[i].Stay.TurnedDegrees.ToString("0.##", ic)).Append("deg");
                if (plan.Kept[i].Stay.OtherShip != null && string.Equals(plan.Kept[i].Reason, plan.Kept[i].Stay.OtherShip, StringComparison.Ordinal))
                    sb.Append(" ship=").Append(plan.Kept[i].Stay.OtherShipRecordingId ?? "<none>");
                sb.Append(']');
            }
            if (plan.NextStation == null && plan.NextUntoldReason != null)
                sb.Append(" next=cannot-tell:").Append(plan.NextUntoldReason);
            return sb.ToString();
        }
    }
}
