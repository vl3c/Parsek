using System.Collections.Generic;

namespace Parsek.Reaim
{
    /// <summary>The recordings of the ships and stages a flight to another planet left in orbit at home
    /// (<see cref="ReaimMissionPlan.GoOnAtHome"/>), and when the launch under way came to the exit from there: a search over the
    /// loop clock, too long for every frame.</summary>
    internal sealed class LeftAtHome
    {
        internal readonly HashSet<string> Ids;

        /// <summary>Those of <see cref="Ids"/> flown before a wait docked at a station at home (<see cref="ClimbToStation"/>):
        /// they go on by the live time since the launch, through that wait too. Null for none.</summary>
        internal readonly HashSet<string> SinceTheLaunch;

        private long cycle;
        private double launchUT = double.NaN, exitLiveUT;

        internal LeftAtHome(HashSet<string> ids, HashSet<string> sinceTheLaunch = null)
        {
            Ids = ids;
            SinceTheLaunch = sinceTheLaunch;
        }

        internal bool TryGetExit(long ofCycle, double ofLaunchUT, out double liveUT)
        {
            liveUT = exitLiveUT;
            return ofCycle == cycle && ofLaunchUT == launchUT;
        }

        internal void RememberExit(long ofCycle, double ofLaunchUT, double liveUT)
        {
            cycle = ofCycle;
            launchUT = ofLaunchUT;
            exitLiveUT = liveUT;
        }
    }
}
