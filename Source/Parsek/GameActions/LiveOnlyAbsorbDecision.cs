namespace Parsek
{
    /// <summary>The walk's decision for one mission or mod income row (<see cref="LiveOnlyIncome.DecideAbsorb"/>).</summary>
    internal struct LiveOnlyAbsorbDecision
    {
        internal GameAction Row;
        /// <summary>The captured amount (funds, science, or nominal reputation).</summary>
        internal double Amount;
        /// <summary>What the walk credits it: the rise of the largest timeline total.</summary>
        internal double Credited;
        /// <summary><see cref="Amount"/> less <see cref="Credited"/>.</summary>
        internal double Absorbed;
        /// <summary>The absorbed part stock paid on the current timeline, taken back by the
        /// next update (design 3.15 step 5); 0 for a row stock's state does not hold.</summary>
        internal double TakeBack;
        /// <summary>The timeline the row was captured on (breaks captured before it).</summary>
        internal int Timeline;
        /// <summary>True when the row belongs to the current timeline (a repeat paid live, or
        /// history the current timeline shares); false for a kept row of an abandoned future.</summary>
        internal bool OnCurrentTimeline;
        /// <summary>The row's own timeline total of its group, this row included.</summary>
        internal double OwnTimelineTotal;
        /// <summary>The largest total of the group over the other timelines still open at this
        /// row's moment (<see cref="LiveOnlyIncome.IsOpenAt"/>), before this row.</summary>
        internal double OtherTimelineTotal;
    }
}
