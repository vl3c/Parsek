using System;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// Repairs FlightGlobals' persistentId tables when KSP emptied or overwrote them for a scene
    /// load that then did not happen, so lookups by id go on working in the scene that stays.
    /// </summary>
    internal static class VesselIdTables
    {
        private const string Tag = "SceneExit";

        /// <summary>Test seam: replaces the live refill in <see cref="Refill"/>.</summary>
        internal static Action<string> RefillForTesting;

        internal static void ResetForTesting()
        {
            RefillForTesting = null;
            ClearForTesting = null;
        }

        /// <summary>
        /// Puts every vessel and part of the running flight back into FlightGlobals'
        /// persistentId tables (<c>FindVessel</c>, <c>FindLoadedPart</c>,
        /// <c>FindUnloadedPart</c>), by the rule stock's <c>AddVessel</c> fills them. Rows
        /// already there are left alone, so a second call adds nothing.
        /// </summary>
        internal static void Refill(string why)
        {
            if (RefillForTesting != null)
            {
                RefillForTesting(why);
                return;
            }
            try
            {
                RefillCore(out int vessels, out int loadedParts, out int unloadedParts);
                ParsekLog.Info(Tag, "KSP's vessel id tables refilled, the flight goes on: " +
                    $"why={why} vessels={vessels} loadedParts={loadedParts} unloadedParts={unloadedParts}");
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag,
                    $"KSP's vessel id tables were not refilled why={why}: {ex.GetType().Name}: {ex.Message}");
            }
        }

        /// <summary>Test seam: replaces the live clear in <see cref="Rebuild"/>.</summary>
        internal static Action ClearForTesting;

        /// <summary>
        /// Empties the id tables and fills them from the running flight. For a save that was
        /// parsed and then not loaded: the parse leaves rows whose vessel is null, and
        /// <see cref="Refill"/> alone keeps a row that is there.
        /// </summary>
        internal static void Rebuild(string why)
        {
            try
            {
                if (ClearForTesting != null)
                    ClearForTesting();
                else
                    ClearCore();
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag,
                    $"KSP's vessel id tables were not emptied why={why}: {ex.GetType().Name}: {ex.Message}");
            }
            Refill(why);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ClearCore()
        {
            if (FlightGlobals.fetch == null) return;
            FlightGlobals.PersistentVesselIds.Clear();
            FlightGlobals.PersistentLoadedPartIds.Clear();
            FlightGlobals.PersistentUnloadedPartIds.Clear();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RefillCore(out int vessels, out int loadedParts, out int unloadedParts)
        {
            vessels = loadedParts = unloadedParts = 0;
            if (FlightGlobals.fetch == null) return;
            foreach (Vessel vessel in FlightGlobals.Vessels)
            {
                if (vessel == null) continue;
                if (AddIfMissing(FlightGlobals.PersistentVesselIds, vessel.persistentId, vessel)) vessels++;
                if (vessel.loaded)
                {
                    foreach (Part part in vessel.parts)
                        if (part != null && AddIfMissing(FlightGlobals.PersistentLoadedPartIds, part.persistentId, part))
                            loadedParts++;
                }
                else if (vessel.protoVessel != null)
                {
                    foreach (ProtoPartSnapshot part in vessel.protoVessel.protoPartSnapshots)
                        if (part != null && AddIfMissing(FlightGlobals.PersistentUnloadedPartIds, part.persistentId, part))
                            unloadedParts++;
                }
            }
        }

        /// <summary>Adds a row for <paramref name="id"/> unless it is 0 or already has one.</summary>
        internal static bool AddIfMissing<T>(DictionaryValueList<uint, T> table, uint id, T value)
        {
            if (id == 0 || table.ContainsKey(id)) return false;
            table.Add(id, value);
            return true;
        }
    }
}
