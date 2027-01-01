using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// The vessel type filter of the map view and the Tracking Station, asked for a replayed ship.
    /// The icon and the list row of its map vessel are stock's and follow the filter by themselves;
    /// what Parsek draws for it (flight path, orbits ahead, bridges, plain marker) asks here, so that
    /// a replay is hidden whole, as a real ship is (owner ruling 2026-11-29).
    /// </summary>
    internal static class GhostMapFilter
    {
        private const string Tag = "GhostMap";

        /// <summary>The line decision's reason in the log while the filter hides the ship.</summary>
        internal const string Reason = "map-filter";

        // The ships whose lines the filter keeps off now, by recording and map vessel (two launches
        // of one recording can be under way): read only to log a change once.
        private static readonly HashSet<string> linesHidden = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>
        /// Does the map filter hide this replayed ship now? Stock's own answer for its map vessel,
        /// which lets the active vessel and the flight target through whatever their type
        /// (<c>MapViewFiltering.checkAgainstFilter</c>, KSP 1.12.5); a ship with no map vessel is
        /// judged by <paramref name="shownType"/>, the type it is drawn with
        /// (<see cref="GhostMapPresence.ResolveShownType"/>).
        /// </summary>
        internal static bool Hides(uint ghostPid, Recording rec, VesselType shownType)
        {
            if (ghostPid != 0u && TryAskStock(ghostPid, out bool hidden))
                return hidden;
            return rec != null && TryReadFilter(out int filter) && HidesType(filter, shownType);
        }

        /// <summary>PURE: does a filter with these type bits hide a ship of <paramref name="type"/>?</summary>
        internal static bool HidesType(int filter, VesselType type)
            => (filter & GhostIconCarrier.ResolveFilterBucket((int)type, typeKnown: true)) == 0;

        // Reads the live game: kept out of its caller (outside Unity the JIT refuses the method).
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool TryAskStock(uint ghostPid, out bool hidden)
        {
            hidden = false;
            if (!FlightGlobals.FindVessel(ghostPid, out Vessel v) || v == null)
                return false;
            hidden = !MapViewFiltering.CheckAgainstFilter(v);
            return true;
        }

        // Stock hides nothing before its filter bar exists.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool TryReadFilter(out int filter)
        {
            filter = (int)MapViewFiltering.vesselTypeFilter;
            return MapViewFiltering.Instance != null;
        }

        /// <summary>Logs once when the filter takes a recording's lines off the map and once when it
        /// lets them back. Returns true when it changed.</summary>
        internal static bool NoteLines(string recordingId, uint ghostPid, bool hidden)
        {
            if (string.IsNullOrEmpty(recordingId))
                return false;
            string key = recordingId + "#" + ghostPid.ToString(CultureInfo.InvariantCulture);
            if (!(hidden ? linesHidden.Add(key) : linesHidden.Remove(key)))
                return false;
            ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                "Map filter: lines {0} rec={1} pid={2}", hidden ? "off" : "on", recordingId, ghostPid));
            return true;
        }

        internal static void ForgetLines() => linesHidden.Clear();

        /// <summary>Has stock count the ships on its filter buttons again, for a change it fires no event for.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void RefreshCounts(string reason)
        {
            try
            {
                MapViewFiltering filtering = MapViewFiltering.Instance;
                if (filtering == null)
                    return;
                HarmonyLib.AccessTools.Method(typeof(MapViewFiltering), "RefreshCounts")?.Invoke(filtering, null);
                ParsekLog.VerboseRateLimited(Tag, "filter-refresh-" + reason,
                    "Map filter counts refreshed: " + reason, 5.0);
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited(Tag, "filter-refresh-error",
                    "Map filter count refresh failed: " + ex.GetType().Name + ": " + ex.Message, 30.0);
            }
        }
    }
}
