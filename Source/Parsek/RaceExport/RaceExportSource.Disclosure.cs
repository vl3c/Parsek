using System;
using System.Collections.Generic;

namespace Parsek
{
    internal sealed partial class RaceExportSource
    {
        /// <summary>
        /// The dated marks of the whole save (design 7.12): the kept ones, and one for each currency the debug
        /// menu changed. The latter is read from the ledger row the cheat left, so a rewind that brings the money
        /// back later brings the mark back with it, and a save from before the cheat has neither.
        /// </summary>
        internal static List<StandingMark> SaveMarks(IEnumerable<GameAction> effective)
        {
            var firsts = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (GameAction row in effective)
            {
                // A kerbal the debug menu made scores nothing by itself: the flight it was made in has a tool use.
                if (!LiveOnlyIncome.IsCheatRow(row) || row.Type == GameActionType.KerbalHire)
                    continue;
                // When it was done: right after a Rewind to Launch the row itself is dated up to 15 s later (LedgerHeldWindow).
                double done = LedgerHeldWindow.CaptureMomentUT(row), first;
                if (double.IsNaN(done) || double.IsInfinity(done))
                    continue;
                string what = CheatDetail(row.Type);
                if (!firsts.TryGetValue(what, out first) || done < first)
                    firsts[what] = done;
            }
            List<StandingMark> marks = KeptSaveMarks();
            foreach (KeyValuePair<string, double> first in firsts)
                marks.Add(new StandingMark { MarkKind = FactCapture.DebugProgression, Detail = first.Key, UT = first.Value });
            marks.Sort((a, b) =>
            {
                int c = a.UT.CompareTo(b.UT);
                if (c == 0)
                    c = string.CompareOrdinal(a.MarkKind, b.MarkKind);
                return c != 0 ? c : string.CompareOrdinal(a.Detail, b.Detail);
            });
            return marks;
        }

        private static string CheatDetail(GameActionType type)
        {
            switch (type)
            {
                case GameActionType.FundsEarning:
                case GameActionType.FundsSpending: return ToolUseDecision.FundsDetail;
                case GameActionType.ScienceEarning:
                case GameActionType.ScienceLabEarning:
                case GameActionType.ScienceSpending: return ToolUseDecision.ScienceDetail;
                case GameActionType.ReputationEarning:
                case GameActionType.ReputationPenalty: return ToolUseDecision.ReputationDetail;
                // A contract's completion and what a strategy makes of its reward.
                default: return RaceDisclosure.CheatedContract;
            }
        }

        /// <summary>The marks no ledger row carries, as a race file holds them.</summary>
        internal static List<StandingMark> KeptSaveMarks()
        {
            return FactCapture.SaveMarks().ConvertAll(m => new StandingMark { MarkKind = m.Kind, Detail = m.Detail, UT = m.UT });
        }

        private static int KeptFacts => FactCapture.KeptCount;

        /// <summary>The milestones a debug button completed, as a race file holds them.</summary>
        internal static List<StandingDebugCompletion> DebugCompletions()
        {
            return FactCapture.DebugCompletions().ConvertAll(d => new StandingDebugCompletion { MilestoneId = d.MilestoneId, UT = d.UT });
        }

        /// <summary>The ships that reached a body first.</summary>
        internal static List<FlybyFact> KeptFlybys()
        {
            return FactCapture.Flybys();
        }
    }
}
