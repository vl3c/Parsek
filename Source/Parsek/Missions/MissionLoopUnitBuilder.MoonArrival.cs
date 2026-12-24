using System;
using System.Collections.Generic;
using Parsek.Reaim;

namespace Parsek
{
    // A flight round the Sun that ends at a moon of its target, or visits several (OrbitArrivalTurn.MoonArrival.cs):
    // what the rule reads of the unit.
    internal static partial class MissionLoopUnitBuilder
    {
        /// <summary>True for the hold that waits at the target's edge for one moon to stand as recorded.</summary>
        private static bool IsHeldForOneMoon(in ArrivalHoldPlanner.ArrivalHoldResult hold)
            => hold.Applied && hold.IsConfigHold && hold.ConfigMoonCount == 1;

        private static string DecideMoonArrival(
            in OrbitArrivalTurn.LandingEligibilityInputs unit, in ArrivalHoldPlanner.ArrivalHoldResult hold,
            IReadOnlyCollection<int> memberIndices, IReadOnlyList<Recording> committed, IBodyInfo bodies,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindows,
            OrbitArrivalTurn.LandingRiderOutcome outcome, out string moon, out MoonArrivalAim aim)
        {
            MoonArrivalAim aimed = null;
            string target = unit.TargetBody;
            double arrivalUT = unit.RecordedArrivalUT;
            HashSet<string> touched = SurfaceCoupledBodiesOf(unit.Members, unit.LoopRiders, memberIndices, committed);
            IReadOnlyList<Recording> riders = unit.LoopRiders;
            string decline = OrbitArrivalTurn.DecideMoonArrival(new OrbitArrivalTurn.MoonArrivalInputs
            {
                Unit = unit,
                HoldIsForOneMoon = IsHeldForOneMoon(hold),
                OrbitPeriodOf = bodies.OrbitPeriod,
                RotationPeriodOf = bodies.RotationPeriod,
                OffTheTurnOf = m => ReaimPlaybackResolver.MoonOffPoleTurn(m, arrivalUT, bodies.OrbitPeriod(m)),
                AimAt = m => (aimed = AimAtTheMoon(
                    target, m, arrivalUT, touched.Contains(m), memberWindows, committed, riders, memberIndices, bodies,
                    out string why)) != null ? null : why,
                Touched = touched,
            }, outcome, out moon);
            if (decline != null)
            {
                moon = null;
                aimed = null;
                outcome.TurnedCompanions.Clear();
            }
            aim = aimed;
            if (aim != null && !SuppressLogging)
                ParsekLog.Info("Reaim", $"MissionLoopUnit: the ships are aimed at {aim} of {target} on their last coast");
            return decline;
        }

        // Everything the unit draws from the arrival on, read for its ships' ways to and from the moon.
        private static MoonArrivalAim AimAtTheMoon(
            string planet, string moon, double arrivalUT, bool touchesMoon,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindows,
            IReadOnlyList<Recording> committed, IReadOnlyList<Recording> riders, IReadOnlyCollection<int> memberIndices,
            IBodyInfo bodies, out string reason)
        {
            TrajectoryMath.BoundaryFrame.BodyRotation? planetBody = (bodies as IStationGeometrySource)?.BodyRotationOf(planet);
            if (!(bodies is IMoonOrbitSource orbits) || !planetBody.HasValue)
            {
                reason = "the moons' orbits are not known";
                return null;
            }
            List<MoonTrip.Piece> pieces = DrawnFrom(arrivalUT, memberWindows, committed, riders, memberIndices);
            return MoonArrivalAim.TryRead(
                MoonTrip.ReadNear(pieces, planet, moon), pieces, orbits.ReadBodyOrbit(moon), planetBody.Value,
                bodies.GravParameter(moon), bodies.SoiRadius(moon), touchesMoon, out reason);
        }

        private static List<MoonTrip.Piece> DrawnFrom(
            double fromUT, IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindows,
            IReadOnlyList<Recording> committed, IReadOnlyList<Recording> riders, IReadOnlyCollection<int> memberIndices)
        {
            var pieces = new List<MoonTrip.Piece>();
            foreach (MoonTrip.Piece whole in DrawnPieces(memberWindows, committed, new List<Recording>()))
                Add(whole);
            foreach (Recording rider in riders)
                if (OrbitArrivalTurn.RidesUnitClock(rider, memberIndices))
                    Add(DrawnPiece(rider, double.NegativeInfinity, double.PositiveInfinity));
            return pieces;

            void Add(MoonTrip.Piece piece)
            {
                piece.FromUT = Math.Max(piece.FromUT, fromUT);
                if (piece.Recording != null && Math.Min(piece.ToUT, piece.Recording.EndUT) > piece.FromUT)
                    pieces.Add(piece);
            }
        }

        // The orbit round the Sun ends in the very instant of the arrival: read from a second later it is no part of
        // the way round the moons.
        private const double PastArrivalSeconds = 1.0;

        /// <summary>
        /// The hold of a flight to several moons of its target: its windows arrive at most this much later, up to
        /// <see cref="MoonsArrivalAim.LongestWaitLaps"/> laps of the slowest one as far as the time between two
        /// launches allows. False when the flight is none, or when not even one lap fits. <paramref name="unit"/> is
        /// read for its rooms and recordings alone. Pure.
        /// </summary>
        private static bool TryHoldForSeveralMoons(
            in OrbitArrivalTurn.LandingEligibilityInputs unit, IBodyInfo bodies, out ArrivalHoldPlanner.ArrivalHoldResult hold)
        {
            hold = ArrivalHoldPlanner.ArrivalHoldResult.None;
            List<string> moons = OrbitArrivalTurn.MoonsAfterArrival(unit);
            if (moons.Count < 2)
                return false;
            double slowest = 0.0;
            foreach (string moon in moons)
                slowest = Math.Max(slowest, bodies.OrbitPeriod(moon));
            double room = unit.CadenceSeconds - unit.CompressedSpanSeconds
                - (unit.LaunchHoldPeriodSeconds > 0.0 ? unit.LaunchHoldPeriodSeconds : 0.0) - LandingTurnHold.HoldSnapSeconds;
            double within = Math.Min(MoonsArrivalAim.LongestWaitLaps * slowest, room);
            if (!(slowest > 0.0) || !(within >= slowest) || double.IsInfinity(within))
                return false;
            hold.Applied = true;
            hold.HoldSeconds = within;
            hold.HoldAtUT = unit.RecordedArrivalUT;
            hold.AlignPeriodSeconds = within;
            hold.IsConfigHold = true;
            hold.ConfigMoonCount = moons.Count;
            return true;
        }

        /// <summary>The same decision for a flight to several moons, on the hold of
        /// <see cref="TryHoldForSeveralMoons"/>. Window N arrives <paramref name="firstOffsetSeconds"/> + N *
        /// <paramref name="cadenceSeconds"/> after the recorded flight did when nothing waits; one that cannot be aimed
        /// waits as the unit did before, by <paramref name="before"/>.</summary>
        private static string DecideMoonsArrival(
            in OrbitArrivalTurn.LandingEligibilityInputs unit, ArrivalHoldPlanner.ArrivalHoldResult before,
            double firstOffsetSeconds, double cadenceSeconds, IReadOnlyCollection<int> memberIndices,
            IReadOnlyList<Recording> committed, IBodyInfo bodies,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindows,
            OrbitArrivalTurn.LandingRiderOutcome outcome, out string lastMoon, out MoonsArrivalAim aim)
        {
            MoonsArrivalAim aimed = null;
            OrbitArrivalTurn.LandingEligibilityInputs at = unit;
            HashSet<string> touched = SurfaceCoupledBodiesOf(unit.Members, unit.LoopRiders, memberIndices, committed);
            string decline = OrbitArrivalTurn.DecideMoonArrival(new OrbitArrivalTurn.MoonArrivalInputs
            {
                Unit = unit,
                OrbitPeriodOf = bodies.OrbitPeriod,
                RotationPeriodOf = bodies.RotationPeriod,
                Touched = touched,
                AimAtAll = moons =>
                {
                    List<MoonTrip.Piece> pieces = DrawnFrom(
                        at.RecordedArrivalUT + PastArrivalSeconds, memberWindows, committed, at.LoopRiders, memberIndices);
                    // Without the ground the flight started from.
                    var touchedMoons = new HashSet<string>(touched, StringComparer.Ordinal);
                    touchedMoons.IntersectWith(moons);
                    if (!MoonTrip.TryRead(pieces, touchedMoons, bodies, out MoonTrip trip, out string why))
                        return why;
                    aimed = MoonsArrivalAim.TryRead(trip, pieces, bodies as IMoonOrbitSource, bodies as IStationGeometrySource,
                        bodies, firstOffsetSeconds, cadenceSeconds, at.HoldAlignPeriodSeconds,
                        window => before.Applied
                            ? LandingTurnHold.PerLoopHoldSeconds(before.HoldSeconds, window, cadenceSeconds, before.AlignPeriodSeconds) : 0.0,
                        out why);
                    return aimed == null ? why : null;
                },
            }, outcome, out lastMoon);
            if (decline != null)
            {
                lastMoon = null;
                aimed = null;
                outcome.TurnedCompanions.Clear();
            }
            aim = aimed;
            if (!SuppressLogging)
                ParsekLog.Info("Reaim", "MissionLoopUnit: " + (aim != null
                    ? $"launches arrive when all moons of {unit.TargetBody} can be flown to: {aim}"
                    : $"the moons of {unit.TargetBody} are not aimed at reason={decline}"));
            return decline;
        }

        // The set the playback's loop turn-back reads (GhostPlaybackLogic.CollectLoopReplayedSet).
        private static HashSet<string> SurfaceCoupledBodiesOf(
            IReadOnlyList<Recording> members, IReadOnlyList<Recording> riders, IReadOnlyCollection<int> memberIndices,
            IReadOnlyList<Recording> committed)
        {
            var coupled = new HashSet<string>(StringComparer.Ordinal);
            foreach (Recording r in members)
                GhostPlaybackLogic.CollectSurfaceCoupledBodies(r, coupled, committed);
            foreach (Recording r in riders)
                if (OrbitArrivalTurn.RidesUnitClock(r, memberIndices))
                    GhostPlaybackLogic.CollectSurfaceCoupledBodies(r, coupled, committed);
            return coupled;
        }
    }
}
