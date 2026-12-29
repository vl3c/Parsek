using System;
using System.Collections.Generic;

namespace Parsek
{
    // The ends of the game as the players' newest standings have them (design 7.10, "Stages"). Which standing of a rival
    // is the last before the end hangs on them, so when one of them says of a new end, the rivals are gone through again.
    internal sealed partial class RivalImport
    {
        /// <summary>Null before the cache was read in this visit of the save.</summary>
        internal RaceStages Stages { get; private set; }

        /// <summary>The same after what this player shared since the last call, and with the cache read if it was not yet.</summary>
        internal RaceStages StagesNow(SyncPorts syncPorts, ImportingPlayer player)
        {
            if (ports == null || self.RaceEnd != player.RaceEnd)
                ReadKnown(syncPorts, player);
            else
            {
                self.Mirror = player.Mirror;
                FindStages();
            }
            return Stages;
        }

        /// <summary>
        /// The latest date on a rival's newest standing that came from the clock of their PC and not from
        /// <see cref="RaceSync.GameTime"/>; null when there is none.
        /// </summary>
        internal DateTime? NewestStampByClock()
        {
            DateTime? newest = null;
            foreach (RivalState rival in rivals.Values)
            {
                if (HasPart(rival) && rival.Shared != null && rival.Shared.LastByClock == null && !(newest >= rival.Shared.ExportedRealTime))
                    newest = rival.Shared.ExportedRealTime;
            }
            return newest;
        }

        /// <summary>True when the current end is another one than before.</summary>
        private bool FindStages()
        {
            var newest = new List<Standing> { self.Mirror.Latest };
            foreach (RivalState rival in rivals.Values)
            {
                if (HasPart(rival))
                    newest.Add(rival.Shared);
            }
            // In the first look of a visit the rivals' cached standings were gone through with the end in the game's file.
            DateTime? before = Stages != null ? Stages.CurrentEnd : self.RaceEnd;
            Stages = RaceStages.Of(self.RaceEnd, newest);
            if (before == Stages.CurrentEnd)
                return false;
            ParsekLog.Info("RaceSync", "the game's end is now " + RaceTimestamp.Format(Stages.CurrentEnd.Value) + ", stage="
                + Stages.CurrentStage.ToString(System.Globalization.CultureInfo.InvariantCulture));
            foreach (RivalState rival in rivals.Values)
            {
                rival.AfterEnd.Clear();
                FindBeforeEnd(rival);
                rival.NamedBy = null;
            }
            isChanged = true;
            return true;
        }

        /// <summary>Once the rivals were gone through: whether that has to be done again for a new end.</summary>
        private bool GoesThroughAgain()
        {
            string counted = Counted();
            if (!FindStages())
            {
                // A player named another standing for an end that is over: it is asked for now, not a poll later.
                if (Counted() != counted)
                {
                    foreach (RivalState rival in rivals.Values)
                        AskFirstOnes(rival);
                }
                return false;
            }
            foreach (RivalState rival in rivals.Values)
            {
                rival.Tried.Clear();
                WalkAgain(rival);
            }
            return true;
        }

        /// <summary>The numbers of all standings that count at the ends that were gone on from.</summary>
        private string Counted()
        {
            var all = new List<string>();
            foreach (string player in rivals.Keys)
                all.Add(string.Join(" ", Stages.CountedOf(player)));
            return string.Join(",", all);
        }

        /// <summary>What the rival's own newest standing says to count at the current end.</summary>
        private bool IsNamedByCounts(RivalState rival, int seq)
        {
            StandingCounts counts = rival.Shared?.Counts;
            return counts != null && counts.At == Stages.CurrentEnd && counts.Share.Seq == seq;
        }

        private bool IsCounted(RivalState rival, int seq)
        {
            foreach (int counted in Stages.CountedOf(rival.PlayerId))
            {
                if (counted == seq)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Whether the standing is wanted although it is older than the one in effect and not the last before the end: it
        /// counts at an end the game went on from, or "no retakes" asks what it says was seen. A PC that never had it would
        /// come to another board than the others. The rival's folder keeps it for that (<see cref="KeepRule"/>).
        /// </summary>
        private bool IsWantedOld(RivalState rival, int seq)
        {
            if (seq >= rival.AppliedSeq)
                return false;
            if (IsCounted(rival, seq))
                return true;
            if (!self.NoRetakes)
                return false;
            if (IsSince(rival.Shared, seq) || IsSince(rival.BeforeEnd, seq))
                return true;
            foreach (int counted in Stages.CountedOf(rival.PlayerId))
            {
                if (IsSince(KeptOf(rival, counted), seq))
                    return true;
            }
            return false;
        }

        private static bool IsSince(Standing standing, int seq)
        {
            return standing != null && standing.Milestones.Exists(m => m.Since == seq);
        }
    }
}
