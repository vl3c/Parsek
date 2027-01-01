using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// Which converters switched themselves off (or on) instead of being switched. Stock does it only in the
    /// module's own step (KSP 1.12.5, decompiled): <c>BaseConverter.FixedUpdate</c> runs
    /// <c>PrepareRecipe</c> (a drill off the ground, over 10 m/s, with no ore, an asteroid drill without
    /// power), <c>PostProcess</c> (a drill without power, a lab without a scientist),
    /// <c>CheckForShutdown</c> (too hot) and <c>AlwaysActive</c> (on again), and
    /// <c>ModuleCoreHeat.CheckCoreShutdown</c> stops them on a core that is too hot. A full tank or an ISRU
    /// without power stops nothing: it stays switched on. The part window, an action group and folding the
    /// drill act outside these steps, so they never make a note here.
    ///
    /// <para>A note holds only while the converter stands as its own step left it: one that somebody
    /// switched since is forgotten at its next step. A mod's converter that replaces the step makes no note
    /// and its events count as the player's.</para>
    /// </summary>
    internal static class ConverterOwnSwitch
    {
        /// <summary>The state the converter's own step last put it in. Goes away with the module.</summary>
        private static readonly ConditionalWeakTable<BaseConverter, Note> notes =
            new ConditionalWeakTable<BaseConverter, Note>();

        private sealed class Note
        {
            internal bool running;
            /// <summary>The status line the converter showed then, e.g. that it has no ground contact.</summary>
            internal string status;
        }

        /// <summary>Before the converter's own step: what stands differently now was switched by somebody.
        /// Returns whether it runs, for <see cref="AfterOwnStep"/>.</summary>
        internal static bool BeforeOwnStep(BaseConverter converter)
        {
            if (ReferenceEquals(converter, null)) return false;
            bool running = converter.IsActivated;
            if (notes.TryGetValue(converter, out Note note) && note.running != running)
                notes.Remove(converter);
            return running;
        }

        /// <summary>After the converter's own step, or another step that switches converters by itself.</summary>
        internal static void AfterOwnStep(BaseConverter converter, bool ranBefore)
        {
            if (ReferenceEquals(converter, null) || converter.IsActivated == ranBefore) return;
            Note note = notes.GetOrCreateValue(converter);
            note.running = converter.IsActivated;
            note.status = converter.status;
        }

        /// <summary>For the log: what the converter's status line said when it last switched itself (stock
        /// writes the reason there before it stops a drill), or null.</summary>
        internal static string StatusWhenSwitched(BaseConverter converter)
            => StandsByItself(converter) && notes.TryGetValue(converter, out Note note) ? note.status : null;

        /// <summary>The converter is on, or off, because its own step made it so.</summary>
        internal static bool StandsByItself(BaseConverter converter)
            => !ReferenceEquals(converter, null)
                && notes.TryGetValue(converter, out Note note) && note.running == converter.IsActivated;
    }
}
