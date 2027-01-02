using System;
using System.Collections.Generic;
using System.Globalization;
using Parsek.Reaim;

namespace Parsek
{
    // What the launches of a running flight that waits docked for a moon are counted by, from one build to the next and over a
    // save and a load: a pushed station would change how many of its ships fly and which window is its first.
    internal static partial class StationLaunchCommitment
    {
        private const string WindowsNode = "FLIGHT_WINDOWS";

        /// <summary>In place of a flight: whatever is built next under that id.</summary>
        internal const ulong NextFlight = 0UL;

        private sealed class WindowsOfFlight
        {
            /// <summary>The settings and drawn recordings they are of, as a saved run names them.</summary>
            public ulong Flight;
            public KeptWindows Windows;
            /// <summary>Until then no ship has left, and there is none to lose.</summary>
            public double FirstLaunchUT;
            /// <summary>When these were saved, until the first build since the load; not a number after it.</summary>
            public double SavedUT = double.NaN;
            /// <summary>Of a supply route: the first window of each further ship, from the second on, and since when they count
            /// (<see cref="Mission.RouteShipsFromUT"/>). The windows are numbered from the first one of the flight.</summary>
            public long[] FurtherFirst;
            public double FurtherFromUT = double.NaN;
        }

        // By the id of the mission, for all of its ships.
        private static readonly Dictionary<string, WindowsOfFlight> windowsOf = new Dictionary<string, WindowsOfFlight>(StringComparer.Ordinal);

        /// <summary>What the launches of <paramref name="missionId"/> are counted by at <paramref name="nowUT"/>; nothing before its
        /// first ship has left.</summary>
        internal static KeptWindows WindowsOf(string missionId, double nowUT)
            => !string.IsNullOrEmpty(missionId) && windowsOf.TryGetValue(missionId, out WindowsOfFlight kept) && nowUT >= kept.FirstLaunchUT
                // Loaded with the clock further back, they are another timeline's.
                && !(nowUT < kept.SavedUT - ClockSlackSeconds) ? kept.Windows : default;

        /// <summary>False where the kept ones are of another flight or other settings: switched on anew, trimmed.</summary>
        internal static bool AreWindowsOf(string missionId, ulong flight)
            => windowsOf.TryGetValue(missionId, out WindowsOfFlight kept) && (kept.Flight == flight || kept.Flight == NextFlight);

        internal static void KeepWindows(string missionId, ulong flight, in KeptWindows windows, double firstLaunchUT)
        {
            if (!string.IsNullOrEmpty(missionId))
            {
                windowsOf.TryGetValue(missionId, out WindowsOfFlight before);
                bool same = before != null && before.Flight == flight && windows.Count >= before.Windows.Count;
                windowsOf[missionId] = new WindowsOfFlight
                {
                    Flight = flight, Windows = windows, FirstLaunchUT = firstLaunchUT,
                    FurtherFirst = same ? before.FurtherFirst : null, FurtherFromUT = same ? before.FurtherFromUT : double.NaN,
                };
            }
        }

        /// <summary>The further ships of a route as they were built. Nothing for a flight <see cref="KeepWindows"/> does not know.</summary>
        internal static void KeepFurtherShips(string missionId, double fromUT, long[] firstWindows)
        {
            if (!string.IsNullOrEmpty(missionId) && windowsOf.TryGetValue(missionId, out WindowsOfFlight kept))
                (kept.FurtherFirst, kept.FurtherFromUT) = (firstWindows, fromUT);
        }

        /// <summary>The first window of ship <paramref name="ship"/> of <paramref name="ships"/>, which had as many or fewer when a
        /// launch of every window was flown or not: a push of a station moves the launches within their windows, and one that has
        /// left stays flown. False where the ships have yet to begin.</summary>
        internal static bool TryGetFirstWindowOf(string missionId, double fromUT, int ship, int ships, out long window)
        {
            window = ship;
            if (string.IsNullOrEmpty(missionId) || !windowsOf.TryGetValue(missionId, out WindowsOfFlight kept) || kept.FurtherFirst == null || !kept.FurtherFromUT.Equals(fromUT))
                return false;
            int had = kept.FurtherFirst.Length + 1;
            while (window % had != 0 && window < kept.FurtherFirst[window % had - 1])
                window += ships;
            return true;
        }

        internal static int SaveWindowsOfFlights(ConfigNode parent, double nowUT)
        {
            var ic = CultureInfo.InvariantCulture;
            foreach (KeyValuePair<string, WindowsOfFlight> of in windowsOf)
            {
                ConfigNode node = parent.AddNode(WindowsNode);
                node.AddValue("mission", of.Key);
                node.AddValue("flight", of.Value.Flight.ToString("x16", ic));
                SaveWindows(node, of.Value.Windows);
                node.AddValue("firstLaunchUT", of.Value.FirstLaunchUT.ToString("R", ic));
                if (of.Value.FurtherFirst != null)
                {
                    node.AddValue("furtherFromUT", of.Value.FurtherFromUT.ToString("R", ic));
                    node.AddValue("furtherFirst", string.Join(",", Array.ConvertAll(of.Value.FurtherFirst, w => w.ToString(ic))));
                }
                node.AddValue("savedUT", (double.IsNaN(of.Value.SavedUT) ? nowUT : of.Value.SavedUT).ToString("R", ic));
            }
            return windowsOf.Count;
        }

        internal static void LoadWindowsOfFlights(ConfigNode parent)
        {
            windowsOf.Clear();
            foreach (ConfigNode node in parent?.GetNodes(WindowsNode) ?? new ConfigNode[0])
            {
                string mission = node.GetValue("mission");
                var kept = new WindowsOfFlight { Windows = LoadWindows(node) };
                if (!string.IsNullOrEmpty(mission) && kept.Windows.Count > 0
                    && ulong.TryParse(node.GetValue("flight"), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out kept.Flight)
                    && Number(node.GetValue("firstLaunchUT"), out kept.FirstLaunchUT) && Number(node.GetValue("savedUT"), out kept.SavedUT))
                {
                    if (Number(node.GetValue("furtherFromUT"), out kept.FurtherFromUT) && Numbers(node.GetValue("furtherFirst"), out double[] first)
                        && Array.TrueForAll(first, w => w >= 0.0 && w < 1e6))
                        kept.FurtherFirst = Array.ConvertAll(first, w => (long)w);
                    windowsOf[mission] = kept;
                }
            }
        }

        internal static void SaveWindows(ConfigNode node, in KeptWindows windows)
        {
            if (windows.Count <= 0)
                return;
            node.SetValue("windows", windows.Count.ToString(CultureInfo.InvariantCulture), true);
            if (windows.FirstDepartureUT > 0.0)
                node.SetValue("firstWindowUT", windows.FirstDepartureUT.ToString("R", CultureInfo.InvariantCulture), true);
            if (windows.IsAsked)
                node.SetValue("windowAsked", "True", true);
        }

        internal static KeptWindows LoadWindows(ConfigNode node)
        {
            var windows = new KeptWindows();
            if (int.TryParse(node.GetValue("windows"), NumberStyles.Integer, CultureInfo.InvariantCulture, out windows.Count))
                Number(node.GetValue("firstWindowUT"), out windows.FirstDepartureUT);
            windows.IsAsked = node.GetValue("windowAsked") == "True";
            return windows;
        }
    }
}
