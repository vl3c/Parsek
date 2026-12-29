using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>One player as the board sees them, this PC's own included.</summary>
    internal sealed class RacePlayerRecord
    {
        internal string PlayerId;
        internal string DisplayName;
        /// <summary>The place of the player's look in <see cref="RaceLookTable"/>; -1 when nothing says it.</summary>
        internal int Look;
        /// <summary>The player's space center in the race's <see cref="SiteTable"/>; -1 when nothing says it.</summary>
        internal int SiteSlot;
        /// <summary>The standing the board reads; null for a player who has shared none that can be used.</summary>
        internal Standing Applied;
        /// <summary>The last standing stamped before the race's end, which can be <see cref="Applied"/>; null with none, or without an end.</summary>
        internal Standing BeforeEnd;
        /// <summary>One of the player's older standings by its number; null when it is not here. The field is null without any.</summary>
        internal Func<int, Standing> Kept;
        /// <summary>The SHA-256 of one of the player's standings by its number; null when it is not known here.</summary>
        internal Func<int, string> ProofOf;
        /// <summary><see cref="RivalStandingVerdict.SeenFrom"/>; null for this PC's own player.</summary>
        internal Func<int, DateTime?> SeenFrom;
        /// <summary><see cref="RivalStandingVerdict.Marks"/>; never null, and empty for this PC's own player.</summary>
        internal List<string> Marks = new List<string>();
        /// <summary><see cref="RivalStandingVerdict.Disagreements"/>, likewise.</summary>
        internal List<string> Disagreements = new List<string>();
        /// <summary>There is a newer share in a race format that this build does not read.</summary>
        internal bool HasNewerShare;
        /// <summary>
        /// False when a newer Parsek wrote <see cref="Applied"/>. Its milestones were read, and count as
        /// they are stated; what else it says of a flight may mean something this build does not know.
        /// </summary>
        internal bool CheckedHere => Applied != null && Applied.FormatClass != RaceFormatClass.Newer;

        /// <summary>The player's standing of a number; null when it is not here.</summary>
        internal Standing StandingOf(int seq)
        {
            return Applied != null && Applied.Seq == seq ? Applied
                : BeforeEnd != null && BeforeEnd.Seq == seq ? BeforeEnd : Kept?.Invoke(seq);
        }

        /// <summary>The player as the board of an end sees them: what came after <paramref name="counting"/> is not there.</summary>
        internal RacePlayerRecord At(Standing counting)
        {
            var then = (RacePlayerRecord)MemberwiseClone();
            then.Applied = then.BeforeEnd = counting;
            return then;
        }
    }

    internal static class RacePlayerRecords
    {
        /// <summary>
        /// In the order of the player ids, which is the same on every PC of the race.
        /// </summary>
        /// <param name="rivals">Of the players with a seat, this PC's own not among them.</param>
        /// <param name="ownLook">This player's name, look and site as they are now.</param>
        /// <param name="own">This player's newest standing; null before the first share.</param>
        /// <param name="ownBeforeEnd"><see cref="RacePlayerRecord.BeforeEnd"/>.</param>
        /// <param name="ownKept"><see cref="RacePlayerRecord.Kept"/>.</param>
        /// <param name="ownProof"><see cref="RacePlayerRecord.ProofOf"/>.</param>
        internal static List<RacePlayerRecord> Build(IEnumerable<RivalStandingVerdict> rivals, string ownPlayerId,
            StandingLook ownLook, Standing own, Standing ownBeforeEnd = null, Func<int, Standing> ownKept = null,
            Func<int, string> ownProof = null)
        {
            var players = new List<RacePlayerRecord> { Of(ownPlayerId, ownLook, own, ownBeforeEnd, ownKept) };
            players[0].ProofOf = ownProof;
            foreach (RivalStandingVerdict rival in rivals)
            {
                RacePlayerRecord player = Of(rival.PlayerId, rival.Shared?.Look ?? AtJoin(rival.Manifest), rival.Shared, rival.BeforeEnd, rival.Kept);
                player.SeenFrom = rival.SeenFrom;
                player.ProofOf = rival.ProofOf;
                player.Marks = rival.Marks ?? player.Marks;
                player.Disagreements = rival.Disagreements ?? player.Disagreements;
                player.HasNewerShare = rival.Outcome == RivalStandingOutcome.NewerFormat;
                players.Add(player);
            }
            players.Sort((a, b) => string.CompareOrdinal(a.PlayerId, b.PlayerId));
            return players;
        }

        private static StandingLook AtJoin(PlayerManifest record)
        {
            return record != null
                ? new StandingLook { DisplayName = record.DisplayName, Look = record.Look, Suit = record.Suit, SiteSlot = record.SiteSlot }
                : new StandingLook { Look = -1, SiteSlot = -1 };
        }

        private static RacePlayerRecord Of(string playerId, StandingLook look, Standing applied, Standing beforeEnd, Func<int, Standing> kept)
        {
            return new RacePlayerRecord
            {
                PlayerId = playerId,
                DisplayName = look.DisplayName ?? "",
                Look = look.Look,
                SiteSlot = look.SiteSlot,
                Applied = applied,
                BeforeEnd = beforeEnd,
                Kept = kept,
            };
        }
    }
}
