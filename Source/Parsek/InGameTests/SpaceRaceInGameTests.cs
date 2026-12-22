using System.Collections.Generic;
using KSPAchievements;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Category <c>SpaceRace</c>: the race's board against the live game. The ladder names stock's
    /// milestones by text, and only a running game holds the tree they come from: a misspelt one would
    /// score nothing and say nothing. Needs no race save.
    /// </summary>
    public class SpaceRaceInGameTests
    {
        [InGameTest(Category = "SpaceRace", Scene = GameScenes.SPACECENTER,
            Description = "R4-02: every milestone id of the ladder standard-1 is one stock's progress tree gives a body of this game, under the id the ledger records it by")]
        public void LadderMembersExistInStock()
        {
            InGameAssert.IsTrue(RaceLadder.IsKnown(RaceFormat.LadderStandard1), "the ladder new races get is not known");
            if (ProgressTracking.Instance == null)
            {
                InGameAssert.Skip("requires a save with stock's progress tracking");
                return;
            }

            var bodies = new HashSet<string>();
            var stock = new HashSet<string>();
            foreach (ProgressNode node in ProgressTracking.Instance.achievementTree)
            {
                stock.Add(GameStateRecorder.QualifyMilestoneId(node));
                var body = node as CelestialBodySubtree;
                if (body == null)
                    continue;
                bodies.Add(body.Body.name);
                foreach (ProgressNode step in body.Subtree)
                    stock.Add(GameStateRecorder.QualifyMilestoneId(step));
            }

            var wrong = new List<string>();
            var absent = new SortedSet<string>(System.StringComparer.Ordinal);
            int found = 0;
            foreach (LadderMilestone row in LadderStandard1.Rows)
            {
                foreach (string id in row.StockIds)
                {
                    int slash = id.IndexOf('/');
                    if (stock.Contains(id))
                        found++;
                    else if (slash > 0 && !bodies.Contains(id.Substring(0, slash)))
                        absent.Add(id.Substring(0, slash));
                    else
                        wrong.Add(id);
                }
            }
            ParsekLog.Info("SpaceRaceInGame", "LadderMembersExistInStock: rows=" + LadderStandard1.Rows.Count
                + " found=" + found + " wrong=" + wrong.Count + " absentBodies=" + absent.Count);
            InGameAssert.AreEqual(0, wrong.Count, "ids stock does not have: " + string.Join(", ", wrong));
            // A planet pack may leave a body out; stock's own system has all of them.
            if (absent.Count > 0)
                InGameAssert.Skip("requires every body of the ladder; not in this game: " + string.Join(", ", absent));
        }
    }
}
