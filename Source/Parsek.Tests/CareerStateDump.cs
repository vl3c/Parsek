using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Parsek.Tests
{
    /// <summary>
    /// Every piece of state a ledger recalculation leaves behind, as sorted text lines
    /// (<c>path = value</c>): the private fields of every module, the ledger rows with their
    /// derived fields, the orchestrator's own statics and the committed science cache. Read
    /// by reflection, so a field added later is compared without anyone naming it here. Two
    /// recalculations with equal lines hand the KSP patchers the same input.
    /// </summary>
    internal static class CareerStateDump
    {
        private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Static
            | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        internal static List<string> Capture()
        {
            var lines = new List<string>();
            var seen = new HashSet<object>(new ByReference());
            foreach (FieldInfo field in typeof(LedgerOrchestrator).GetFields(Fields).OrderBy(f => f.Name, StringComparer.Ordinal))
                if (!field.IsLiteral)
                    Write(lines, seen, "orchestrator." + field.Name, field.GetValue(null));
            Write(lines, seen, "science", typeof(GameStateStore)
                .GetField("committedScienceSubjects", Fields).GetValue(null));
            Write(lines, seen, "ledger", Ledger.Actions);
            lines.Sort(StringComparer.Ordinal);
            return lines;
        }

        /// <summary>The crew module's part of <see cref="Capture"/>: what a recalculation left
        /// in the kerbals module, as sorted lines.</summary>
        internal static List<string> CaptureKerbals()
        {
            var lines = new List<string>();
            Write(lines, new HashSet<object>(new ByReference()), "kerbals", LedgerOrchestrator.Kerbals);
            lines.Sort(StringComparer.Ordinal);
            return lines;
        }

        /// <summary>The lines only one side has, "- " for before and "+ " for after.</summary>
        internal static List<string> Diff(IReadOnlyCollection<string> before, IReadOnlyCollection<string> after)
        {
            var left = new HashSet<string>(before, StringComparer.Ordinal);
            var right = new HashSet<string>(after, StringComparer.Ordinal);
            return before.Where(l => !right.Contains(l)).Select(l => "- " + l)
                .Concat(after.Where(l => !left.Contains(l)).Select(l => "+ " + l)).ToList();
        }

        private static void Write(List<string> lines, HashSet<object> seen, string path, object value)
        {
            if (value == null || value is Delegate || value is Type) return;
            Type type = value.GetType();
            if (value is string || type.IsPrimitive || type.IsEnum || value is decimal || value is Guid)
            {
                string text = value is double d ? d.ToString("R", CultureInfo.InvariantCulture)
                    : value is float f ? f.ToString("R", CultureInfo.InvariantCulture)
                    : Convert.ToString(value, CultureInfo.InvariantCulture);
                lines.Add(path + " = " + text);
                return;
            }
            if (value is Recording rec)
            {
                lines.Add(path + " = recording " + rec.RecordingId);
                return;
            }
            // A memo of what the snapshots say, checked on every read: no answer depends on
            // what it holds, and its weak table's layout follows object hash codes.
            if (value is RecordingCrewNameCache)
            {
                lines.Add(path + " = crew name cache");
                return;
            }
            if (value is ConfigNode node)
            {
                lines.Add(path + " = node " + node);
                return;
            }
            if (value is GameAction row && !path.StartsWith("ledger[", StringComparison.Ordinal))
            {
                lines.Add(path + " = row " + row.ActionId);
                return;
            }
            if (!type.IsValueType && !seen.Add(value))
            {
                lines.Add(path + " = (already listed)");
                return;
            }
            if (value is IDictionary map)
            {
                foreach (DictionaryEntry entry in map)
                    Write(lines, seen, path + "{" + Convert.ToString(entry.Key, CultureInfo.InvariantCulture) + "}", entry.Value);
                lines.Add(path + ".Count = " + map.Count);
                return;
            }
            if (value is IEnumerable items)
            {
                // A set has no order of its own; a list does.
                bool ordered = value is IList;
                int index = 0;
                foreach (object item in items)
                {
                    Write(lines, seen, ordered
                        ? path + "[" + index.ToString("D5", CultureInfo.InvariantCulture) + "]" : path + "[]", item);
                    index++;
                }
                lines.Add(path + ".Count = " + index);
                return;
            }
            foreach (KeyValuePair<string, FieldInfo> field in InstanceFields(type))
            {
                // Write skips a null, so its path is not built.
                object held = field.Value.GetValue(value);
                if (held != null) Write(lines, seen, path + field.Key, held);
            }
        }

        // The instance fields of a type and its bases, each with its ".name" suffix, found once.
        private static readonly Dictionary<Type, KeyValuePair<string, FieldInfo>[]> FieldsByType =
            new Dictionary<Type, KeyValuePair<string, FieldInfo>[]>();

        private static KeyValuePair<string, FieldInfo>[] InstanceFields(Type type)
        {
            lock (FieldsByType)
            {
                if (FieldsByType.TryGetValue(type, out KeyValuePair<string, FieldInfo>[] known)) return known;
                var found = new List<KeyValuePair<string, FieldInfo>>();
                for (Type t = type; t != null && t != typeof(object) && t != typeof(ValueType); t = t.BaseType)
                    foreach (FieldInfo field in t.GetFields(Fields).OrderBy(f => f.Name, StringComparer.Ordinal))
                        if (!field.IsStatic)
                            found.Add(new KeyValuePair<string, FieldInfo>("." + field.Name, field));
                return FieldsByType[type] = found.ToArray();
            }
        }

        private sealed class ByReference : IEqualityComparer<object>
        {
            bool IEqualityComparer<object>.Equals(object x, object y) => ReferenceEquals(x, y);
            int IEqualityComparer<object>.GetHashCode(object obj) => RuntimeHelpers.GetHashCode(obj);
        }
    }
}
