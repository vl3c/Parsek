using System;
using System.Collections.Generic;
using System.Globalization;
using Parsek.Reaim;

namespace Parsek
{
    // A landing on a planet whose way in passes a moon of it (docs/dev/route-and-loop-rules.md, "A turned way in"). It
    // turns like every other landing, the orbits round the moon with those round the planet, and lands on its recorded
    // place. Where that leaves the moon beside the path the ships are aimed at it with a small burn on the way to it and
    // one on the way from it (MoonArrivalAim), on the windows that can have both in place (PassedMoonClock).
    internal static partial class MissionLoopUnitBuilder
    {
        /// <summary>Why the unit's landing cannot be turned (<see cref="OrbitArrivalTurn.DecideLandingEligibility(in OrbitArrivalTurn.LandingEligibilityInputs)"/>);
        /// null when it can, with the moons it passes in <paramref name="plan"/>.</summary>
        private static string DecideLanding(
            in LaunchPlanRequest request, in OrbitArrivalTurn.LandingEligibilityInputs unit,
            IReadOnlyList<GhostPlaybackLogic.LoopCut> cuts, OrbitArrivalTurn.LandingRiderOutcome outcome, ref ReaimMissionPlan plan,
            ref ArrivalHoldPlanner.ArrivalHoldResult hold, out ClockOfTheTurn clock)
        {
            clock = default(ClockOfTheTurn);
            string decline = OrbitArrivalTurn.DecideLandingEligibility(unit, outcome);
            List<string> moons = decline != null || !unit.TurnsPastMoons ? null : OrbitArrivalTurn.MoonsAfterArrival(unit);
            if (moons == null || moons.Count == 0)
                return decline;
            plan.PassedMoons = moons.ToArray();
            string notMet = AimAtThePassedMoon(request, unit, cuts, ref plan, ref hold, ref clock);
            if (!SuppressLogging)
                ParsekLog.Info("Reaim", $"MissionLoopUnit: mission='{request.Mission.Name}' lands on {unit.TargetBody} past "
                    + string.Join(",", plan.PassedMoons) + ": " + (notMet == null
                        ? $"the ships are aimed at {plan.MoonAim}, " + (clock.LandsEverySeconds > 0.0
                            ? "which windows meet within " + hold.AlignPeriodSeconds.ToString("F0", CultureInfo.InvariantCulture) + "s"
                            : "which comes round with the landing place")
                        : "turned for the landing place alone, the moon is where it is reason=" + notMet));
            return null;
        }

        /// <summary>
        /// The wait for the target's day alone, for a landing on its way past several moons: they and the landing place are
        /// never all back together, so the unit has no wait to turn (<see cref="ArrivalHoldPlanner"/>'s configuration
        /// hold). <paramref name="hold"/> itself for every other flight.
        /// </summary>
        private static ArrivalHoldPlanner.ArrivalHoldResult HoldForTheGroundPastMoons(
            in ArrivalHoldPlanner.ArrivalHoldResult hold, in DestinationConstraintExtractor.DestinationConstraintSet destination,
            bool turnsPastMoons, IReadOnlyList<GhostPlaybackLogic.LoopCut> cuts, in ReaimMissionPlan plan, double arrivalShiftSeconds, IBodyInfo bodies)
        {
            if (!turnsPastMoons || !destination.HasLandingRotation || destination.HasStation || destination.ConstrainedMoonCount < 2)
                return hold;
            // The ship lands sooner by the time left out after the arrival.
            for (int c = 0; cuts != null && c < cuts.Count; c++)
                if (cuts[c].EndUT > plan.RecordedArrivalUT)
                    arrivalShiftSeconds -= cuts[c].LengthSeconds;
            ArrivalHoldPlanner.ArrivalHoldResult ground = ArrivalHoldPlanner.HoldForOneMoon(
                plan.RecordedArrivalUT, arrivalShiftSeconds, bodies.RotationPeriod(plan.TargetBody));
            ground.IsConfigHold = false;
            ground.ConfigMoonCount = 0;
            return ground.Applied ? ground : hold;
        }

        // Why no window of the landing meets the moon; null when they are aimed at it.
        private static string AimAtThePassedMoon(
            in LaunchPlanRequest request, in OrbitArrivalTurn.LandingEligibilityInputs unit,
            IReadOnlyList<GhostPlaybackLogic.LoopCut> cuts, ref ReaimMissionPlan plan, ref ArrivalHoldPlanner.ArrivalHoldResult hold, ref ClockOfTheTurn clock)
        {
            string moon = plan.PassedMoons[0], target = unit.TargetBody;
            IBodyInfo bodies = request.Bodies;
            if (plan.PassedMoons.Length > 1 || !OrbitArrivalTurn.IsMoonOf(moon, target, unit.ReferenceBodyOf))
                return OrbitArrivalTurn.ReasonSeveralMoons;
            double day = unit.TargetRotationPeriodSeconds, lap = bodies.OrbitPeriod(moon);
            bool comesWithTheGround = OrbitArrivalTurn.KeepsItsSide(lap, day);
            HashSet<string> touched = SurfaceCoupledBodiesOf(unit.Members, unit.LoopRiders, request.MemberIndices, request.Committed);
            MoonArrivalAim aim = null;
            IMoonAim turnedAfterTheCut = null;
            string reason = null;
            for (int with = request.Settings.RidesPastMoons ? 1 : 0; with >= 0 && aim == null; with--)
            {
                if (reason != null && !SuppressLogging)
                    ParsekLog.Verbose("Reaim", $"MissionLoopUnit: mission='{request.Mission.Name}' what is let go on the way from {moon} "
                        + "holds the ship to its recorded path until they part reason=" + reason);
                aim = MoonArrivalAim.AimAtTheMoon(target, moon, unit.RecordedArrivalUT,
                    touched.Contains(moon) && !comesWithTheGround && OrbitArrivalTurn.KeepsItsSide(lap, bodies.RotationPeriod(moon))
                        ? MoonArrivalAim.MoonPart.TurnsWithGround : MoonArrivalAim.MoonPart.TurnsWithPath,
                    request.MemberWindowByIndex, request.Committed, unit.LoopRiders, request.MemberIndices, bodies, request.Limits, out reason,
                    passesWithThePlanet: comesWithTheGround, takesRiders: with == 1);
            }
            if (aim == null)
                return reason;
            // The ship is on its recorded orbit again before any time is left out. The clock never notices laps left out as the
            // ground sees them.
            double cut = 0.0;
            if (plan.CutOverTheGround is GhostPlaybackLogic.LoopCut laps)
            {
                if (WhyLapsStay(request, unit, laps, aim) is string stay)
                    return stay;
                turnedAfterTheCut = new LevelOrbitAim(aim, target, laps.EndUT, LevelOrbitLaps.TurnedFurtherDegrees(laps, day), plan.CoastAfterTheCut);
            }
            else for (int c = 0; cuts != null && c < cuts.Count; c++)
            {
                if (cuts[c].EndUT <= unit.RecordedArrivalUT)
                    continue;
                if (aim.AimsBetween(cuts[c].StartUT, double.PositiveInfinity))
                    return OrbitArrivalTurn.ReasonCutAtTarget;
                cut += cuts[c].LengthSeconds;
            }
            PassedMoonClock timed;
            if (comesWithTheGround)
                timed = new PassedMoonClock(day, cut);
            else
            {
                // A window waits for one lap of the moon at most, as far as the time between two launches allows.
                double within = Math.Min(lap, OrbitArrivalTurn.RoomToWaitSeconds(unit) - LandingTurnHold.HoldSnapSeconds);
                if (!(lap > 0.0) || double.IsInfinity(lap) || !(within >= day))
                    return OrbitArrivalTurn.ReasonNoRoom;
                timed = new PassedMoonClock(day, cut, lap, within, aim.ClockDegrees, aim.PathDegrees);
                hold.HoldSeconds = hold.AlignPeriodSeconds = within;
                clock.WaitSecondsOf = timed.WaitSeconds;
                clock.LandsEverySeconds = day;
                clock.Place.AheadSeconds = -cut;
            }
            aim.MetLaterBy = (shift, psi) => shift + timed.WaitSeconds(shift, psi);
            aim.PassedWithTurns = comesWithTheGround ? null : (Func<double, IReadOnlyList<double>>)timed.Turns;
            plan.MoonAim = turnedAfterTheCut ?? aim;
            return null;
        }

        // Why laps cannot be left out as the ground sees them (LevelOrbitLaps); null when they can. Another ship in orbit then
        // would need laps of its own.
        private static string WhyLapsStay(
            in LaunchPlanRequest request, in OrbitArrivalTurn.LandingEligibilityInputs unit,
            in GhostPlaybackLogic.LoopCut cut, MoonArrivalAim aim)
        {
            if (aim.AimsBetween(cut.StartUT, double.PositiveInfinity))
                return OrbitArrivalTurn.ReasonCutAtTarget;
            uint? ship = null;
            foreach (MoonTrip.Piece piece in MoonTripPieces.DrawnFrom(
                cut.StartUT, request.MemberWindowByIndex, request.Committed, unit.LoopRiders, request.MemberIndices))
            {
                Recording rec = piece.Recording;
                if (!(Math.Max(piece.FromUT, rec.StartUT) < cut.EndUT))
                    continue;
                if (ship.HasValue && rec.VesselPersistentId != ship)
                    return "something else of the flight is in that orbit too";
                ship = rec.VesselPersistentId;
            }
            return null;
        }
    }
}
