using System;
using System.Collections.Generic;

namespace Parsek
{
    // A flight between the ground of a planet and that of one of its moons which turns under its ships (Minmus, Gilly), with no
    // station in orbit (rules file section 6). MoonTurn launches it when the planet's ground and the moon stand as recorded, and
    // the moon's own ground then fits by chance. Here each ground is waited for where the ship can wait: the arrival
    // is timed to one of them, and a low orbit or the length of a coast does the rest (MoonMeeting).
    internal static partial class MissionLoopUnitBuilder
    {
        // Such a flight goes on as it was flown unless the waits bring its launches so much closer together.
        private const double SoonerShare = 0.9;

        private static MoonMeeting ReadMeetingOfTwoGrounds(
            in LaunchPlanRequest request, in MoonTrip trip, List<MoonTrip.Piece> pieces, List<Recording> riders, out PhaseConstraint timing,
            ref string refusal, ref string reason)
        {
            timing = default;
            if (trip.VisitsSeveralMoons || trip.ComesBackToTheMoon || !trip.TouchesPlanet || !trip.TouchesMoon)
                return null;
            MoonTrip aboutTheMoon = trip;
            aboutTheMoon.TouchesPlanet = false;
            if (TurnToMoon(aboutTheMoon, pieces, request.Bodies, out _, out _, limits: request.Limits)?.AnyTime == true)
            {
                reason = "the moon takes its ground along";
                return null;
            }
            var ends = new MeetingEnds { Trip = trip, Pieces = pieces, Riders = riders, LaterDocks = new MoonDock[0], MeetsGroundsAlone = true };
            MoonMeeting best = null;
            MissionRelaunchSchedule.StayCuts leftOut = null;
            double soonest = double.PositiveInfinity;
            foreach (bool tilted in new[] { false, true })
            {
                ends.WaitsInTiltedOrbits = tilted;
                MoonMeeting meeting = TryMeet(request, ends, false, false, out string refused, out string why);
                if (request.Settings.KeepsEarlyBurns && MakesAnEarlyBurn(request, trip, pieces))
                    meeting = AfterItsBurnIfSooner(request, trip, meeting, TryMeet(request, ends, false, true, out _, out _));
                MissionRelaunchSchedule.StayCuts cuts = null;
                if (meeting != null)
                {
                    meeting.MeetsGroundsAlone = true;
                    cuts = StayCutsAfter(request, meeting.LastTimedUT);
                }
                double gap = meeting == null ? double.PositiveInfinity
                    : MeanGapSeconds(meeting, step => meeting.TryReadLaunch(step, out LowOrbitMeeting.Launch at) ? at.LeavesAfterSeconds : double.NaN, PlayedSpan(cuts, request.Span));
                if (gap < soonest)
                {
                    best = meeting;
                    leftOut = cuts;
                    soonest = gap;
                }
                else if (best == null)
                {
                    refusal = refused;
                    reason = why;
                }
            }
            if (best == null)
                return null;
            MoonTurn turned = ReadMoonTurn(request, out MoonTrip asRead, out _, out _, out _);
            MissionRelaunchSchedule.StayCuts leftOutAsFlown = turned == null ? null : StayCutsAfter(request, LastTimedOf(turned, asRead));
            if (leftOutAsFlown != null && leftOut == null)
            {
                refusal = LaunchRefusals.EndsDoNotMeet;
                reason = $"it would play the docked time in full [{best}]";
                return null;
            }
            double asFlown = turned == null ? double.PositiveInfinity
                : MeanGapSeconds(turned, step => turned.LeftoverOrNaN(step * turned.PeriodSeconds) + step * turned.PeriodSeconds, PlayedSpan(leftOutAsFlown, request.Span));
            if (!(soonest < SoonerShare * asFlown))
            {
                refusal = LaunchRefusals.EndsDoNotMeet;
                reason = $"it leaves as often as it was flown [{best}]";
                return null;
            }
            refusal = reason = null;
            timing = TimedByTheMoon(best.Moon, trip, request);
            return best;
        }

        /// <summary>
        /// The mean time between the launches of <paramref name="grid"/>, one ship of <paramref name="spanSeconds"/> at a time;
        /// infinite for none within <paramref name="spansLookedAt"/> flights. <paramref name="leavesAfter"/> is how long after the recorded launch the one of a step leaves, not a number for
        /// one that is not flown. Pure.
        /// </summary>
        internal static double MeanGapSeconds(ITurnedLaunchGrid grid, Func<long, double> leavesAfter, double spanSeconds, int spansLookedAt = 100)
        {
            const int launches = 12;
            double last = 0.0, period = grid.PeriodSeconds, end = spansLookedAt * spanSeconds;
            int count = 0;
            for (long step = 1; count < launches && step * period <= end; step++)
            {
                double leaves = leavesAfter(step);
                if (!(leaves >= last + spanSeconds))
                    continue;
                last = leaves;
                count++;
                // No arrival before the next ship has left can be flown.
                step = Math.Max(step, (long)Math.Floor((last + spanSeconds) / period) - 1);
            }
            return count == 0 ? double.PositiveInfinity : (count < launches ? end : last) / count;
        }
    }
}
