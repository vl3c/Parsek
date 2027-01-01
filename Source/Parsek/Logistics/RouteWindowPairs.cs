using System;
using System.Collections.Generic;

namespace Parsek.Logistics
{
    /// <summary>
    /// One dock, two windows. A docked stay whose first recording was saved while docked keeps its
    /// open window there, because a saved recording is never written, and the undock of a later visit
    /// leaves the completed window, with the same <see cref="RouteConnectionWindow.WindowId"/>, on the
    /// recording it ended (<see cref="RouteSplitStay"/>). Every reader that asks whether or when a
    /// dock ended takes a recording's windows from here.
    /// </summary>
    internal static class RouteWindowPairs
    {
        /// <summary>
        /// The connection windows of <paramref name="rec"/> as a reader of docks sees them. A window
        /// left open on a saved recording whose completed copy another recording of
        /// <paramref name="path"/> holds reads as that copy, and the copy is left out where it is
        /// held, so the dock counts once and on its own recording. A copy outside the path (a
        /// Re-Fly replaced the leg that undocked) closes nothing: the window reads open. A null path
        /// takes in every recording. The recording's own list when nothing is paired, never null.
        /// Whether a closed window was closed in this flight is still <see cref="RouteSplitStay.IsClosedOnPath"/>'s
        /// question. Pure.
        /// </summary>
        internal static List<RouteConnectionWindow> WindowsOf(
            IDictionary<string, Recording> recordings, Recording rec, ICollection<string> path)
        {
            List<RouteConnectionWindow> own = rec?.RouteConnectionWindows;
            if (own == null)
                return new List<RouteConnectionWindow>();
            List<RouteConnectionWindow> read = null;
            for (int i = 0; i < own.Count; i++)
            {
                RouteConnectionWindow window = own[i];
                RouteConnectionWindow other = window == null ? null
                    : FindTwin(recordings, path, window.WindowId, wantComplete: !window.IsComplete);
                if (other != null && read == null)
                    read = own.GetRange(0, i);
                if (read != null && !(other != null && window.IsComplete))
                    read.Add(other ?? window);
            }
            return read ?? own;
        }

        // The other window of a pair (see the type's summary); of several completed copies (a stay
        // flown on again from a loaded save) the one undocked last.
        private static RouteConnectionWindow FindTwin(
            IDictionary<string, Recording> recordings, ICollection<string> path, string windowId, bool wantComplete)
        {
            if (recordings == null || string.IsNullOrEmpty(windowId))
                return null;
            RouteConnectionWindow found = null;
            foreach (KeyValuePair<string, Recording> entry in recordings)
            {
                List<RouteConnectionWindow> windows = entry.Value?.RouteConnectionWindows;
                if (windows == null || (path != null && !path.Contains(entry.Key)))
                    continue;
                foreach (RouteConnectionWindow w in windows)
                {
                    if (w != null && w.IsComplete == wantComplete
                        && string.Equals(w.WindowId, windowId, StringComparison.Ordinal)
                        && (found == null || w.UndockUT > found.UndockUT))
                        found = w;
                }
            }
            return found;
        }
    }
}
