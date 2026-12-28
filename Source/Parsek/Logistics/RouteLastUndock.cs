using System;
using System.Collections.Generic;

namespace Parsek.Logistics
{
    /// <summary>
    /// The end of the part of a flight a supply route uses: the last undock of the last stop
    /// (owner ruling 2026-12-27). The run is launch to that undock; what the ship did after it
    /// is not part of the route, so a Re-Fly that starts there changes nothing the route reads
    /// (the ghost is drawn to the last dock, the cargo is counted at the undock). Pure over its
    /// inputs.
    /// </summary>
    internal static class RouteLastUndock
    {
        /// <summary>The undock time of the last stop of an analysed run: the last dock of its
        /// visit, else its one window. NaN when it has none.</summary>
        internal static double OfStop(RouteAnalysisStop stop)
        {
            if (stop == null)
                return double.NaN;
            List<RouteConnectionWindow> members = stop.MemberWindows;
            RouteConnectionWindow last = members != null && members.Count > 0
                ? members[members.Count - 1] : stop.ConnectionWindow;
            return last?.UndockUT ?? double.NaN;
        }

        /// <summary>
        /// The last undock <paramref name="route"/> uses: the stored value, else (a route made
        /// before it was stored) the undock of the flight's window at the route's last dock,
        /// carried on over later docks of the same visit. NaN when neither is known; the caller
        /// then treats the whole flight as used.
        /// </summary>
        internal static double Of(Route route, RecordingTree tree)
        {
            if (route == null)
                return double.NaN;
            if (IsSet(route.LastUsedUndockUT))
                return route.LastUsedUndockUT;
            if (!IsSet(route.RecordedDockUT) || tree?.Recordings == null)
                return double.NaN;

            var windows = new List<RouteConnectionWindow>();
            foreach (Recording rec in tree.Recordings.Values)
            {
                if (rec?.RouteConnectionWindows == null)
                    continue;
                foreach (RouteConnectionWindow w in rec.RouteConnectionWindows)
                    if (w != null && w.IsComplete && !double.IsNaN(w.DockUT))
                        windows.Add(w);
            }
            windows.Sort((a, b) => a.DockUT.CompareTo(b.DockUT));

            RouteConnectionWindow last = null;
            double best = RouteBackingMission.StopDockMatchToleranceSeconds;
            foreach (RouteConnectionWindow w in windows)
            {
                double off = Math.Abs(w.DockUT - route.RecordedDockUT);
                if (off <= best && (last == null || off < best || w.UndockUT > last.UndockUT))
                {
                    last = w;
                    best = off;
                }
            }
            if (last == null)
                return double.NaN;
            // No mining spans: a re-dock after mining then still counts as the same visit, which
            // only keeps more of an old route's flight closed.
            foreach (RouteConnectionWindow w in windows)
                if (w.DockUT > last.DockUT && RouteVisits.FoldRefusal(
                        last, w, null, RouteAnalysisEngine.VisitBodyRadiusMeters) == null)
                    last = w;
            return last.UndockUT;
        }

        private static bool IsSet(double ut) => ut > 0.0 && !double.IsInfinity(ut);
    }
}
