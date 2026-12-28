using System;

namespace Parsek
{
    /// <summary>The words for a milestone, the same wherever a player reads one: the Space Race window and the messages.</summary>
    internal static class MilestoneWords
    {
        private const string KerbinName = "Kerbin";

        /// <summary>Under its world's heading: <c>Home from orbit</c>.</summary>
        internal static string Step(string milestoneId)
        {
            string step = StepOf(milestoneId);
            switch (step)
            {
                case "ReachedSpace": return "Reach space";
                case "Flyby": return "Fly-by";
                case "SurfaceEVA": return "Surface walk";
                case "ReturnFromOrbit": return "Home from orbit";
                case "ReturnFromSurface": return "Home from surface";
                case LadderAchievements.AtHome: return "Space center landing";
                case LadderAchievements.OnRunway: return "Runway landing";
                case LadderAchievements.OnPad: return "Launch pad landing";
                case LadderAchievements.AllMoons: return "All moons";
                default: return step.StartsWith(LadderAchievements.Flags, StringComparison.Ordinal)
                    ? "Flags on " + step.Substring(LadderAchievements.Flags.Length) + " worlds" : step;
            }
        }

        /// <summary>
        /// Away from a heading: <c>Mun landing</c>, <c>Home from Mun orbit</c>, and of the home world <c>Kerbin orbit</c>, <c>Docking</c>.
        /// An anomaly is <c>Mun anomaly</c>, whichever it was: the others may go and look (owner, 2026-12-28).
        /// </summary>
        internal static string WithWorld(string milestoneId)
        {
            string step = Step(milestoneId), world = RaceLadder.BodyOf(milestoneId);
            const string home = "Home from ";
            if (StepOf(milestoneId) == LadderAchievements.AllMoons)
                return step + " of " + world;
            if (world == null || (world == KerbinName && step != "Orbit" && step != LadderAchievements.Anomaly))
                return step;
            return step.StartsWith(home, StringComparison.Ordinal) ? home + world + " " + step.Substring(home.Length)
                : world + " " + char.ToLowerInvariant(step[0]) + step.Substring(1);
        }

        /// <summary>Inside the sentence of a message, where <c>took Reach space</c> would not read.</summary>
        internal static string InSentence(string milestoneId)
        {
            return StepOf(milestoneId) == "ReachedSpace" ? "Space" : WithWorld(milestoneId);
        }

        /// <summary>The part behind the world, as stock spells it.</summary>
        internal static string StepOf(string milestoneId)
        {
            return milestoneId.Substring(milestoneId.IndexOf('/') + 1);
        }
    }
}
