using System;
using System.Collections.Generic;
using HarmonyLib;

namespace Parsek
{
    /// <summary>
    /// Reads the change counter every <see cref="List{T}"/> keeps for its enumerators
    /// (<c>_version</c>: it moves on Add, Insert, Remove, Clear, Reverse and on every write through
    /// the indexer). For a list of structs, the same list object with the same counter holds the
    /// same content, so a fact worked out from the list can be kept without a rule about who
    /// changes it.
    ///
    /// <para><b>One change does not move it:</b> <c>List.Sort(Comparison)</c>, in the game's
    /// mscorlib and in .NET Framework (the mono the cloud tests run on does move it). A list of
    /// points, segments or sections is therefore sorted with <see cref="SortCounted"/>;
    /// <c>ListSortGateTests</c> reads the built assembly for any other sort.</para>
    /// </summary>
    internal static class ListVersion
    {
        /// <summary>The reader of the counter, or null when the runtime's list has none that moves
        /// on every kind of change; a caller then keeps nothing.</summary>
        internal static AccessTools.FieldRef<List<T>, int> Bind<T>() where T : struct
        {
            try
            {
                AccessTools.FieldRef<List<T>, int> versionOf = AccessTools.FieldRefAccess<List<T>, int>("_version");
                return MovesOnEveryChange(versionOf) ? versionOf : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary><c>List.Sort(Comparison)</c>, same order for equal items, and the counter
        /// moves.</summary>
        internal static void SortCounted<T>(this List<T> list, Comparison<T> comparison) where T : struct
        {
            list.Sort(comparison);
            if (list.Count > 0)
                list[0] = list[0];
        }

        private static bool MovesOnEveryChange<T>(AccessTools.FieldRef<List<T>, int> versionOf) where T : struct
        {
            var list = new List<T>();
            int last = versionOf(list);
            bool Moved()
            {
                int now = versionOf(list);
                bool moved = now != last;
                last = now;
                return moved;
            }

            list.Add(default(T));
            if (!Moved()) return false;
            list[0] = default(T);
            if (!Moved()) return false;
            list.Insert(0, default(T));
            if (!Moved()) return false;
            list.AddRange(new T[2]);
            if (!Moved()) return false;
            list.InsertRange(0, new T[1]);
            if (!Moved()) return false;
            list.Reverse();
            if (!Moved()) return false;
            list.SortCounted((a, b) => 0);
            if (!Moved()) return false;
            list.RemoveAt(0);
            if (!Moved()) return false;
            list.RemoveRange(0, 1);
            if (!Moved()) return false;
            list.RemoveAll(t => true);
            if (!Moved()) return false;
            list.Clear();
            return Moved();
        }
    }
}
