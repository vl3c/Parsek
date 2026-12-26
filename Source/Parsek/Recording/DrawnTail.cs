using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// What a row of a looped or route flight draws past the end of its recording (<c>LoopTails</c> makes it): the ship on
    /// the orbit it was left on, or standing. It belongs to a view, <see cref="Recording.Tail"/>, never to a recording.
    /// </summary>
    internal sealed class DrawnTail
    {
        internal readonly Recording Of;
        internal readonly double FromUT, UntilUT;
        /// <summary>The orbits added behind the recorded ones, predicted all; empty for a ship that stands.</summary>
        internal readonly IReadOnlyList<OrbitSegment> Orbits;

        internal DrawnTail(Recording of, double fromUT, double untilUT, IReadOnlyList<OrbitSegment> orbits)
        {
            Of = of;
            FromUT = fromUT;
            UntilUT = untilUT;
            Orbits = orbits;
        }

        /// <summary>Whether the ship leaves its recording's end on an orbit. One that ends docked stays at its port.</summary>
        internal bool FliesOn => Orbits.Count > 0 && Of.TerminalStateValue != TerminalState.Docked;

        // Readers of a launch that is aimed again have only the list of orbits in hand.
        private static readonly ConditionalWeakTable<object, DrawnTail> ByOrbits = new ConditionalWeakTable<object, DrawnTail>();

        internal static void Name(List<OrbitSegment> drawn, DrawnTail tail) => ByOrbits.Add(drawn, tail);

        /// <summary>The tail in a view's list of orbits, null for every other list.</summary>
        internal static DrawnTail In(IReadOnlyList<OrbitSegment> drawn)
            => drawn != null && ByOrbits.TryGetValue(drawn, out DrawnTail tail) ? tail : null;

        /// <summary>The recorded orbits alone: what a launch is planned from.</summary>
        internal static IReadOnlyList<OrbitSegment> RecordedOnly(IReadOnlyList<OrbitSegment> drawn)
            => In(drawn)?.Of.OrbitSegments ?? drawn;
    }
}
