using System;
using System.Collections.Generic;
using System.Threading;

namespace Parsek
{
    /// <summary>
    /// The composed rate-limit or on-change key of one keyed log line (a ghost pid, a recording
    /// id), built once per key with <see cref="ParsekLog.ComposeKey"/> so a call on a per-frame,
    /// per-ghost path builds no key string. The cached text is exactly what the call site used to
    /// build every frame, so the log state it names is the same entry.
    ///
    /// <para>Every entry is a pure function of its key (plus, for <see cref="Memo{TInputs}"/>, of the
    /// inputs it stores beside the text), so dropping one only costs a rebuild. An owner drops
    /// entries with its own state (<see cref="Forget"/>, <see cref="Clear"/>); the per-pid tables
    /// also drop a removed ghost map vessel's pid with its other log keys
    /// (<see cref="ForgetAll"/>, from <c>GhostMapPresence.ForgetGhostPidLogKeys</c>); and a table
    /// that reaches <see cref="Capacity"/> empties itself, so no table grows without bound.</para>
    ///
    /// <para>Each thread keeps its own tables, as <see cref="ParsekLog"/> keeps its key state: the
    /// game calls these from the main thread only, and parallel xUnit collections must not share a
    /// dictionary.</para>
    /// </summary>
    internal sealed class LogKeyCache<TKey>
    {
        /// <summary>The entry count at which a table empties itself before adding a key.</summary>
        internal const int Capacity = 4096;

        private sealed class Entry
        {
            internal string Key;
            internal object MemoInputs;
            internal string MemoValue;
        }

        private readonly string subsystem;
        private readonly Func<TKey, string> keyText;
        private readonly int slot;

        /// <param name="subsystem">The log tag the key is composed under.</param>
        /// <param name="keyText">The caller key for one key value, exactly as the call site
        /// spelled it (a lambda that captures nothing).</param>
        internal LogKeyCache(string subsystem, Func<TKey, string> keyText)
        {
            this.subsystem = subsystem;
            this.keyText = keyText;
            slot = LogKeyCacheSlots.Next();
        }

        /// <summary>The composed key for <paramref name="key"/>; a null key is composed every call.</summary>
        internal string Get(TKey key)
        {
            if (key == null)
                return Compose(key);
            return EntryFor(key).Key;
        }

        /// <summary>
        /// The text <paramref name="build"/> makes of <paramref name="inputs"/>, rebuilt only when
        /// the inputs differ from the ones last stored for <paramref name="key"/>: a per-frame
        /// on-change state key costs one equality test while its decision holds. The inputs are
        /// boxed once per change. A null key builds every call.
        /// </summary>
        internal string Memo<TInputs>(TKey key, TInputs inputs, Func<TInputs, string> build)
            where TInputs : struct, IEquatable<TInputs>
        {
            if (key == null)
                return build(inputs);
            Entry entry = EntryFor(key);
            if (entry.MemoInputs is TInputs last && last.Equals(inputs))
                return entry.MemoValue;
            string value = build(inputs);
            entry.MemoInputs = inputs;
            entry.MemoValue = value;
            return value;
        }

        /// <summary>Drops one key; true when it was cached on this thread.</summary>
        internal bool Forget(TKey key)
        {
            Dictionary<TKey, Entry> table = Table(create: false);
            return key != null && table != null && table.Remove(key);
        }

        /// <summary>Drops every key this cache holds on this thread.</summary>
        internal void Clear()
        {
            Table(create: false)?.Clear();
        }

        /// <summary>The keys this cache holds on this thread.</summary>
        internal int Count => Table(create: false)?.Count ?? 0;

        /// <summary>
        /// Drops <paramref name="keys"/> from every cache of this key type on this thread (the
        /// ghost pid forget). Returns the entries removed.
        /// </summary>
        internal static int ForgetAll(ICollection<TKey> keys)
        {
            object[] tables = LogKeyCacheSlots.Tables;
            if (tables == null || keys == null || keys.Count == 0)
                return 0;
            int removed = 0;
            for (int i = 0; i < tables.Length; i++)
            {
                var table = tables[i] as Dictionary<TKey, Entry>;
                if (table == null || table.Count == 0)
                    continue;
                foreach (TKey key in keys)
                {
                    if (key != null && table.Remove(key))
                        removed++;
                }
            }
            return removed;
        }

        private Entry EntryFor(TKey key)
        {
            Dictionary<TKey, Entry> table = Table(create: true);
            if (table.TryGetValue(key, out Entry entry))
                return entry;
            if (table.Count >= Capacity)
                table.Clear();
            entry = new Entry { Key = Compose(key) };
            table[key] = entry;
            return entry;
        }

        private string Compose(TKey key) => ParsekLog.ComposeKey(subsystem, keyText(key));

        private Dictionary<TKey, Entry> Table(bool create)
        {
            var table = LogKeyCacheSlots.Get(slot) as Dictionary<TKey, Entry>;
            if (table == null && create)
            {
                table = new Dictionary<TKey, Entry>();
                LogKeyCacheSlots.Set(slot, table);
            }
            return table;
        }
    }

    /// <summary>
    /// Hands each <see cref="LogKeyCache{TKey}"/> instance its table slot and holds this thread's
    /// tables, one per slot (a generic type keeps no statics of its own).
    /// </summary>
    internal static class LogKeyCacheSlots
    {
        private static int count;

        [ThreadStatic]
        private static object[] t_tables;

        internal static int Count => Volatile.Read(ref count);

        internal static int Next() => Interlocked.Increment(ref count) - 1;

        /// <summary>This thread's tables, indexed by slot; null before the first table is made.</summary>
        internal static object[] Tables => t_tables;

        internal static object Get(int slot)
        {
            object[] tables = t_tables;
            return tables != null && slot < tables.Length ? tables[slot] : null;
        }

        internal static void Set(int slot, object table)
        {
            object[] tables = t_tables;
            if (tables == null || tables.Length <= slot)
            {
                var grown = new object[Math.Max(slot + 1, Count)];
                if (tables != null)
                    Array.Copy(tables, grown, tables.Length);
                t_tables = tables = grown;
            }
            tables[slot] = table;
        }
    }
}
