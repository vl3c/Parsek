using System;
using System.Collections.Generic;
using Parsek.Reaim;

namespace Parsek
{
    // A flight round the Sun that ends at a moon of its target (OrbitArrivalTurn.MoonArrival.cs): what the rule
    // reads of the unit.
    internal static partial class MissionLoopUnitBuilder
    {
        /// <summary>True for the hold that waits at the target's edge for one moon to stand as recorded.</summary>
        private static bool IsHeldForOneMoon(in ArrivalHoldPlanner.ArrivalHoldResult hold)
            => hold.Applied && hold.IsConfigHold && hold.ConfigMoonCount == 1;

        private static string DecideMoonArrival(
            in OrbitArrivalTurn.LandingEligibilityInputs unit, in ArrivalHoldPlanner.ArrivalHoldResult hold,
            IReadOnlyCollection<int> memberIndices, IReadOnlyList<Recording> committed, IBodyInfo bodies,
            OrbitArrivalTurn.LandingRiderOutcome outcome, out string moon)
        {
            string target = unit.TargetBody;
            double arrivalUT = unit.RecordedArrivalUT;
            string decline = OrbitArrivalTurn.DecideMoonArrival(new OrbitArrivalTurn.MoonArrivalInputs
            {
                Unit = unit,
                HoldIsForOneMoon = IsHeldForOneMoon(hold),
                OrbitPeriodOf = bodies.OrbitPeriod,
                RotationPeriodOf = bodies.RotationPeriod,
                OffTheTurnOf = m => ReaimPlaybackResolver.MoonOffPoleTurn(m, arrivalUT, bodies.OrbitPeriod(m)),
                Touched = SurfaceCoupledBodiesOf(unit.Members, unit.LoopRiders, memberIndices, committed),
            }, outcome, out moon);
            if (decline != null)
            {
                moon = null;
                outcome.TurnedCompanions.Clear();
            }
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
