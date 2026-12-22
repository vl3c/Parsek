using System.Collections.Generic;
using Parsek.Logistics;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// The near-miss half of <c>RouteCandidateFinder.DeriveCandidatesAndNearMisses</c>, for
    /// the cells that read only that list.
    /// </summary>
    internal static class NearMissDerivation
    {
        internal static List<RouteNearMiss> Derive(
            IReadOnlyList<RecordingTree> trees, ICollection<string> dismissedTreeIds = null)
        {
            RouteCandidateFinder.DeriveCandidatesAndNearMisses(
                trees, new List<Route>(), dismissedTreeIds, out _, out List<RouteNearMiss> nearMisses);
            return nearMisses;
        }
    }
}
