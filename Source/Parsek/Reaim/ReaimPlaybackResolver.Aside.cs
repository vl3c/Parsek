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
        internal static AskedAside Ask(ReaimPlaybackResolver store)
        {
            var asked = new AskedAside(aside);
            Set(store);
            return asked;
        }

        private static void Set(ReaimPlaybackResolver store)
        {
            aside = store;
            ClockAnswersAside.Use(store?.clockAnswers);
        }

        internal readonly struct AskedAside : IDisposable
        {
            private readonly ReaimPlaybackResolver before;

            internal AskedAside(ReaimPlaybackResolver before)
            {
                this.before = before;
            }

            public void Dispose() => Set(before);
        }

        private readonly ClockAnswersAside clockAnswers = new ClockAnswersAside();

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
