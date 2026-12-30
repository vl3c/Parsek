using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// The ladder <c>standard-1</c> (design 7.9): 93 rows, 4560 points, and behind each world's steps its extra
    /// entries (<see cref="LadderAchievements"/>), 116 rows and 5243 points in all. In the order the board lists them:
    /// Kerbin and its moons, then the planets outward from the Sun, each before its moons.
    /// <para>
    /// A row is worth one point for each 1,000 funds stock pays for it in a Career game on Normal
    /// (<c>ProgressUtilities.WorldFirstStandardReward</c>), rounded. The numbers are written here and not
    /// asked of the running game, so a mod that changes what stock pays changes no board.
    /// </para>
    /// <para>
    /// Every id is a once-ever stock progress node, which the ledger records at its first completion in
    /// all three game modes. Stock 1.12.5 completes them (decompiled <c>KSPAchievements</c>): ReachedSpace
    /// when a flying vessel turns sub-orbital; Flyby on entering the sphere of influence; Orbit when the
    /// vessel's situation turns to orbiting; Landing and Splashdown on touching down from flight, from a
    /// sub-orbital path or from the other of the two; SurfaceEVA when a kerbal leaves a landed or splashed
    /// vessel; FlagPlant on a planted flag; Spacewalk when a kerbal leaves an orbiting or sub-orbital vessel;
    /// Rendezvous when an orbiting vessel of another launch is loaded near the flown one and moves within
    /// 50 m/s of it; Docking when two vessels of different launches couple, wherever they are;
    /// ReturnFromOrbit and ReturnFromSurface when a vessel touches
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
                new LadderMilestone(16, "ReachedSpace"),
                new LadderMilestone(24, "Kerbin/Orbit"),
                new LadderMilestone(12, "Kerbin/Spacewalk"),
                new LadderMilestone(24, "Kerbin/Rendezvous"),
                // Stock takes two vessels coupled on the ground as well.
                LadderMilestone.InOrbitOnly(5, "Kerbin/Docking"),
                new LadderMilestone(24, "Kerbin/ReturnFromOrbit"),
            };
            rows.AddRange(LadderAchievements.Of("Kerbin"));
            AddBody(rows, "Mun", 26, 25, 31, 12, 25, 31);
            AddBody(rows, "Minmus", 29, 28, 35, 14, 28, 35);
            AddBody(rows, "Moho", 56, 54, 67, 27, 54, 67);
            AddBody(rows, "Eve", 44, 42, 53, 21, 42, 79);
            AddBody(rows, "Gilly", 50, 48, 60, 24, 48, 60);
            AddBody(rows, "Duna", 44, 42, 53, 21, 42, 79);
            AddBody(rows, "Ike", 44, 42, 53, 21, 42, 53);
            AddBody(rows, "Dres", 50, 48, 60, 24, 48, 60);
            // No surface by choice, though stock has its landing nodes.
            AddBody(rows, "Jool", 50, 48, 0, 0, 48, 0);
            AddBody(rows, "Laythe", 62, 60, 74, 30, 60, 112);
            AddBody(rows, "Vall", 62, 60, 74, 30, 60, 74);
            AddBody(rows, "Tylo", 62, 60, 74, 30, 60, 74);
            AddBody(rows, "Bop", 62, 60, 74, 30, 60, 74);
            AddBody(rows, "Pol", 62, 60, 74, 30, 60, 74);
            AddBody(rows, "Eeloo", 74, 71, 89, 36, 71, 89);
            return rows;
        }

        /// <summary>A body's steps in the order of the board; one of 0 points is not on the ladder.</summary>
        internal static void AddBody(List<LadderMilestone> rows, string body, int flyby, int orbit, int landing, int kerbal,
            int orbitReturn, int surfaceReturn)
        {
            rows.Add(new LadderMilestone(flyby, body + "/Flyby"));
            rows.Add(new LadderMilestone(orbit, body + "/Orbit"));
            if (landing > 0)
                rows.Add(new LadderMilestone(landing, body + "/Landing", body + "/Splashdown"));
            if (kerbal > 0)
                rows.Add(new LadderMilestone(kerbal, body + "/SurfaceEVA", body + "/FlagPlant"));
            rows.Add(new LadderMilestone(orbitReturn, body + "/ReturnFromOrbit"));
            if (surfaceReturn > 0)
                rows.Add(new LadderMilestone(surfaceReturn, body + "/ReturnFromSurface"));
            rows.AddRange(LadderAchievements.Of(body));
        }
    }
}
