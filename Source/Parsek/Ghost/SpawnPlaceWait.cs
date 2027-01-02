using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// When a ship that waits for its place is asked about again (owner ruling 2027-01-02: it is never put
    /// into another ship and never given up): every <see cref="RetrySeconds"/> of real time, sooner once a
    /// vessel has left the world. One question reads the ground and every ship around the place, so it is
    /// not asked every frame. Keyed by recording id or by a name of the caller's own.
    /// </summary>
    internal static class SpawnPlaceWait
    {
        internal const float RetrySeconds = 5f;
        /// <summary>After a vessel has gone, and never sooner.</summary>
        internal const float SoonSeconds = 1f;

        private struct Ask
        {
            public float At;
            public int Vessels;
        }

        private static readonly Dictionary<string, Ask> asks = new Dictionary<string, Ask>(StringComparer.Ordinal);
        private static readonly HashSet<string> unknownPlacesNamed = new HashSet<string>(StringComparer.Ordinal);

        internal static Func<float> RealTimeOverrideForTesting;
        internal static Func<int> VesselCountOverrideForTesting;

        /// <summary>The place was asked about now and the ship waits.</summary>
        internal static void NoteAsked(string key)
        {
            if (!string.IsNullOrEmpty(key))
                asks[key] = new Ask { At = Now(), Vessels = VesselCount() };
        }

        internal static void Forget(string key)
        {
            if (!string.IsNullOrEmpty(key)) asks.Remove(key);
        }

        /// <summary>May the place be asked about again? Yes when it never was.</summary>
        internal static bool IsDue(string key)
        {
            if (string.IsNullOrEmpty(key) || !asks.TryGetValue(key, out Ask ask)) return true;
            return Now() - ask.At >= (VesselCount() < ask.Vessels ? SoonSeconds : RetrySeconds);
        }

        /// <summary>
        /// Names a ship whose place cannot be told, once in a game session: it waits, because "not known" is
        /// not "free", and nobody else would say why it does not come.
        /// </summary>
        internal static void WarnPlaceUnknown(string key, string shipText, string why)
        {
            if (unknownPlacesNamed.Add(key ?? shipText ?? string.Empty))
                ParsekLog.Warn("Spawner", "Place of " + shipText + " is not known (" + why
                    + "): the ship is not put back while it is not, and is asked about again");
        }

        internal static void ResetForTesting()
        {
            asks.Clear();
            unknownPlacesNamed.Clear();
            RealTimeOverrideForTesting = null;
            VesselCountOverrideForTesting = null;
        }

        private static float Now()
            => RealTimeOverrideForTesting != null ? RealTimeOverrideForTesting() : ReadRealTime();

        private static int VesselCount()
        {
            if (VesselCountOverrideForTesting != null) return VesselCountOverrideForTesting();
            try { return ReadVesselCount(); }
            catch (Exception) { return 0; }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static float ReadRealTime() => Time.realtimeSinceStartup;

        // The saved list counts where the live one is empty (the Space Center); in flight it does not change.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int ReadVesselCount()
            => (FlightGlobals.Vessels?.Count ?? 0) + (HighLogic.CurrentGame?.flightState?.protoVessels?.Count ?? 0);
    }
}
