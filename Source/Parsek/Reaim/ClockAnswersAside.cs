using System.Collections.Generic;

namespace Parsek.Reaim
{
    /// <summary>
    /// The clocks of a unit keep what a window's own arc says of it, and that must go with the arc the game draws. So what one
    /// worked out while somebody asked beside the game (<c>ReaimPlaybackResolver.Ask</c>) is kept here, with the store the arc is
    /// from, and not by the clock.
    /// </summary>
    internal sealed class ClockAnswersAside
    {
        private static ClockAnswersAside current;

        private readonly Dictionary<(object Clock, long Window), object> kept = new Dictionary<(object Clock, long Window), object>();

        /// <param name="answers">Null while the game itself asks.</param>
        internal static void Use(ClockAnswersAside answers) => current = answers;

        /// <summary>What <see cref="Keep"/> kept for a window; false whenever the game itself asks.</summary>
        internal static bool TryGet<T>(object clock, long window, out T answer)
        {
            object known = null;
            bool has = current != null && current.kept.TryGetValue((clock, window), out known);
            answer = has ? (T)known : default(T);
            return has;
        }

        /// <summary>True when it is kept here and the clock must not keep it.</summary>
        internal static bool Keep(object clock, long window, object answer)
        {
            if (current == null)
                return false;
            current.kept[(clock, window)] = answer;
            return true;
        }
    }
}
