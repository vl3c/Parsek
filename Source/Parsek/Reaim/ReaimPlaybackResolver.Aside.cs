using System;
using System.Collections.Generic;

namespace Parsek.Reaim
{
    // Asking for windows the game does not fly yet, without the game noticing. Every clock and every trajectory of a unit
    // reads Shared, so for as long as somebody asks aside, Shared is a store of his own. It answers what the game has
    // worked out already with the game's own entry, and works out and keeps everything else itself: a window worked out
    // earlier than the game would have agrees with the game's only up to the last digits, and a store has room for so many
    // windows of a flight and no more.
    internal sealed partial class ReaimPlaybackResolver
    {
        private static ReaimPlaybackResolver aside;

        // The game's store, read and never written; null on that one itself.
        private readonly ReaimPlaybackResolver under;

        internal ReaimPlaybackResolver() { }

        private ReaimPlaybackResolver(ReaimPlaybackResolver under)
        {
            this.under = under;
        }

        /// <summary>A store beside the game's, for <see cref="Ask"/>.</summary>
        internal static ReaimPlaybackResolver Beside() => new ReaimPlaybackResolver(game);

        /// <summary>Until it is disposed of, <see cref="Shared"/> is <paramref name="store"/>. Never across a frame.</summary>
        internal static Asking Ask(ReaimPlaybackResolver store)
        {
            var asking = new Asking(aside);
            aside = store;
            return asking;
        }

        internal readonly struct Asking : IDisposable
        {
            private readonly ReaimPlaybackResolver before;

            internal Asking(ReaimPlaybackResolver before)
            {
                this.before = before;
            }

            public void Dispose() => aside = before;
        }

        // What a clock of the game's units would have kept for itself, by the clock and its window.
        private readonly Dictionary<(object Clock, long Window), object> keptForClocks = new Dictionary<(object Clock, long Window), object>();

        /// <summary>What <see cref="KeepsAside"/> kept for a window; false whenever the game itself asks.</summary>
        internal static bool TryKeptAside<T>(object clock, long window, out T kept)
        {
            object known = null;
            bool has = aside != null && aside.keptForClocks.TryGetValue((clock, window), out known);
            kept = has ? (T)known : default(T);
            return has;
        }

        /// <summary>
        /// The clocks of a unit keep what a window's own arc says of it, and that must go with the arc the game draws. So
        /// what one worked out from the store beside the game's is kept there: true then, and the clock does not keep it.
        /// </summary>
        internal static bool KeepsAside(object clock, long window, object answer)
        {
            if (aside == null)
                return false;
            aside.keptForClocks[(clock, window)] = answer;
            return true;
        }

        private bool TryTakeFromTheGame((string memberId, ulong digest, long window) key, out CacheEntry entry)
        {
            entry = default(CacheEntry);
            if (under == null)
                return false;
            if (under.failedBuilds.Contains(key))
            {
                failedBuilds.Add(key);
                return false;
            }
            if (!under.cacheByKey.TryGetValue(key, out entry) || !entry.Resolved)
                return false;
            Keep(key, ref entry);
            return true;
        }

        private void Keep((string memberId, ulong digest, long window) key, ref CacheEntry entry)
        {
            entry.LastUse = ++useClock;
            cacheByKey[key] = entry;
            entryCountByMember.TryGetValue(key.memberId, out int count);
            entryCountByMember[key.memberId] = count + 1;
            EvictOverflow(key.memberId);
        }
    }
}
