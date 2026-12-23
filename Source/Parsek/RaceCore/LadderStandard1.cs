using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// The ladder <c>standard-1</c> (design 7.9): 89 rows, 488 points. In the order the board lists them:
    /// Kerbin and its moons, then the planets outward from the Sun, each before its moons.
    /// <para>
    /// Every id is a once-ever stock progress node, which the ledger records at its first completion in
    /// all three game modes. Stock 1.12.5 completes them (decompiled <c>KSPAchievements</c>): ReachedSpace
    /// when a flying vessel turns sub-orbital; Flyby on entering the sphere of influence; Orbit when the
    /// vessel's situation turns to orbiting; Landing and Splashdown on touching down from flight, from a
    /// sub-orbital path or from the other of the two; SurfaceEVA when a kerbal leaves a landed or splashed
    /// vessel; FlagPlant on a planted flag; ReturnFromOrbit and ReturnFromSurface when a vessel touches
    /// down on the home world and one of ITS parts logged the orbit or the landing. A lander left behind
    /// keeps its log, so a crew that changed ships in orbit brings home the return from orbit only.
    /// </para>
    /// </summary>
    internal static class LadderStandard1
    {
        internal static readonly IReadOnlyList<LadderMilestone> Rows = Build().AsReadOnly();

        private static List<LadderMilestone> Build()
        {
            var rows = new List<LadderMilestone>
            {
                new LadderMilestone(1, "ReachedSpace"),
                new LadderMilestone(1, "Kerbin/Orbit"),
            };
            AddBody(rows, "Mun", 1);
            AddBody(rows, "Minmus", 1);
            AddBody(rows, "Moho", 3);
            AddBody(rows, "Eve", 2, surfaceReturnTimes: 6);
            AddBody(rows, "Gilly", 2);
            AddBody(rows, "Duna", 2);
            AddBody(rows, "Ike", 2);
            AddBody(rows, "Dres", 3);
            // By choice, though stock has its landing nodes.
            AddBody(rows, "Jool", 3, surface: false);
            AddBody(rows, "Laythe", 3);
            AddBody(rows, "Vall", 3);
            AddBody(rows, "Tylo", 3);
            AddBody(rows, "Bop", 3);
            AddBody(rows, "Pol", 3);
            AddBody(rows, "Eeloo", 4);
            return rows;
        }

        /// <summary>A body's steps, each step's points times <paramref name="times"/>.</summary>
        private static void AddBody(List<LadderMilestone> rows, string body, int times,
            bool surface = true, int surfaceReturnTimes = 0)
        {
            rows.Add(new LadderMilestone(1 * times, body + "/Flyby"));
            rows.Add(new LadderMilestone(2 * times, body + "/Orbit"));
            if (surface)
            {
                rows.Add(new LadderMilestone(3 * times, body + "/Landing", body + "/Splashdown"));
                rows.Add(new LadderMilestone(1 * times, body + "/SurfaceEVA", body + "/FlagPlant"));
            }
            rows.Add(new LadderMilestone(2 * times, body + "/ReturnFromOrbit"));
            if (surface)
                rows.Add(new LadderMilestone(4 * (surfaceReturnTimes > 0 ? surfaceReturnTimes : times), body + "/ReturnFromSurface"));
        }
    }
}
