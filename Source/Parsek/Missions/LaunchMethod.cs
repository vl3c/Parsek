using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// Times the launches of <paramref name="request"/> by writing them into <paramref name="launch"/>.
    /// Null when it did; else why the method is not for this flight, as one of
    /// <see cref="LaunchRefusals"/>. A refused <paramref name="launch"/> is thrown away.
    /// </summary>
    internal delegate string LaunchMethodFunction(in LaunchPlanRequest request, LaunchPlan launch);

    /// <summary>One row of <see cref="MissionLoopUnitBuilder.LaunchMethods"/>: a way to time launches.</summary>
    internal sealed class LaunchMethod
    {
        internal LaunchMethod(string name, LaunchMethodFunction apply, params string[] situations)
        {
            Name = name;
            Apply = apply;
            Situations = situations;
        }

        /// <summary>The name in the <c>Launch plan:</c> log line.</summary>
        internal string Name { get; }
        internal LaunchMethodFunction Apply { get; }
        /// <summary>The situations of docs/dev/route-and-loop-rules.md it serves, by their keys
        /// there.</summary>
        internal IReadOnlyList<string> Situations { get; }
    }
}
