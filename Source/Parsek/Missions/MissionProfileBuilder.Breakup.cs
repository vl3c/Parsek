using System;
using System.Collections.Generic;

namespace Parsek
{
    // A ship that comes apart as it is destroyed (design section 3, rule R5). KSP splits each
    // piece off as a vessel of its own, so the recording holds separations; none of them is one
    // the player made, and no piece outlives the ship. The rows are one Breakup and one End.
    internal static partial class MissionProfileBuilder
    {
        // The ship is gone within this of the split: a stage dropped from a ship that then flew
        // on, however shortly, stays a separation.
        internal const double BreakupShipEndSeconds = 1.0;
        // Every piece, and every piece of a piece, is gone within this of the first split.
        internal const double BreakupPiecesEndSeconds = 10.0;

        /// <summary>One break-up: the events its row stands for and the lines it folds.</summary>
        internal sealed class ProfileBreakup
        {
            // The first split: the row's time and place in its phase.
            public ProfileEvent First;
            public readonly HashSet<ProfileEvent> Events = new HashSet<ProfileEvent>();
            public readonly List<string> LineIds = new List<string>();
            public int Pieces;
        }

        /// <summary>
        /// The break-up a destroyed line ends in: its separations of the last
        /// <see cref="BreakupShipEndSeconds"/>, when every vessel they split off was destroyed
        /// within <see cref="BreakupPiecesEndSeconds"/> of the first one. Null when the line
        /// was not destroyed, split nothing off at its end, or a piece survived (or was a
        /// kerbal, flown again, clipped by the include set or docked by another mission): each of
        /// those keeps its rows. Pure.
        /// </summary>
        internal static ProfileBreakup FindBreakup(MissionProfileLine line)
        {
            PhasePlan plan = line?.Plan;
            if (plan == null || plan.Terminal != TerminalState.Destroyed || line.IsPerson
                || line.ExcludedSpans.Count > 0)
                return null;
            double from = plan.EndUT - BreakupShipEndSeconds;
            var events = new List<ProfileEvent>(AllEvents(plan.Phases));
            ProfileEvent first = null;
            foreach (ProfileEvent e in events)
                if ((e.Kind == ProfileEventKind.Separation || e.Kind == ProfileEventKind.Breakup)
                    && e.UT >= from && (first == null || e.UT < first.UT))
                    first = e;
            if (first == null) return null;

            var breakup = new ProfileBreakup { First = first };
            double piecesEnd = first.UT + BreakupPiecesEndSeconds;
            foreach (MissionProfileLine c in line.Children)
            {
                if (c.IsPerson || (c.Plan != null && c.Plan.StartUT < first.UT - SplitToleranceSeconds)) continue;
                if (!AddBreakupPiece(breakup, c, piecesEnd)) return null;
            }
            if (breakup.LineIds.Count == 0) return null;
            foreach (ProfileEvent e in events)
            {
                if (e.UT < first.UT - SplitToleranceSeconds || !IsSplitOff(e)) continue;
                breakup.Events.Add(e);
                breakup.Pieces += DebrisCount(e);
            }
            return breakup;
        }

        // A split and the piece's first sample are the same instant up to rounding.
        private const double SplitToleranceSeconds = 0.05;

        private static bool AddBreakupPiece(ProfileBreakup breakup, MissionProfileLine piece, double endBy)
        {
            // Before the empty plan: a piece the include set drops whole has one, and may have survived.
            if (piece.IsPerson || piece.Reflown || piece.ExcludedSpans.Count > 0 || piece.OtherMissionDocks.Count > 0)
                return false;
            if (piece.Plan == null || piece.Plan.Phases.Count == 0) return !HasDrawnDescendant(piece);
            if (piece.Plan.Terminal != TerminalState.Destroyed || !(piece.Plan.EndUT <= endBy)) return false;
            breakup.LineIds.Add(piece.LineId ?? "");
            breakup.Pieces++;
            foreach (ProfileEvent e in AllEvents(piece.Plan.Phases)) breakup.Pieces += DebrisCount(e);
            foreach (MissionProfileLine c in piece.Children)
                if (!AddBreakupPiece(breakup, c, endBy)) return false;
            return true;
        }

        private static bool IsSplitOff(ProfileEvent e)
            => e.Kind == ProfileEventKind.Separation || e.Kind == ProfileEventKind.Breakup
               || e.Kind == ProfileEventKind.StageSeparation;

        // The pieces an event dropped that have no line of their own.
        private static int DebrisCount(ProfileEvent e)
        {
            if (e.Kind == ProfileEventKind.StageSeparation) return e.Count;
            return e.Kind == ProfileEventKind.Breakup ? Math.Max(0, e.Count - (e.Anchor?.Vessels ?? 0)) : 0;
        }

        // Before any row is drawn, so the Summary leaves the pieces out too. A line comes before
        // its children, so the outermost break-up takes the pieces of its pieces.
        private static void FindBreakups(ProfileRowContext ctx, List<MissionProfileLine> drawn)
        {
            foreach (MissionProfileLine l in drawn)
            {
                if (ctx.EmittedLines.Contains(l.LineId ?? "")) continue;
                ProfileBreakup b = FindBreakup(l);
                if (b == null) continue;
                ctx.Breakups[l] = b;
                foreach (string id in b.LineIds) ctx.EmittedLines.Add(id);
                ctx.Profile.Breakups++;
                ctx.Profile.BreakupLinesFolded += b.LineIds.Count;
            }
        }

        private static void EmitBreakup(ProfileRowContext ctx, MissionProfileLine line, ProfileBreakup b,
            ProfilePhase phase, int depth, string parentKey)
        {
            string label = ProfileLabels.BreakupLabel(b.Pieces);
            var row = new MissionProfileRow
            {
                Kind = MissionProfileRowKind.Event, Depth = depth, ParentKey = parentKey,
                Key = UniqueKey(ctx, "event:" + line.LineId + ":" + ProfileEventKind.Breakup + ":" + b.First.UT.ToString("F2", Ic)),
                LineId = line.LineId, UT = b.First.UT, EventKind = ProfileEventKind.Breakup,
                Time = TimeCell(ctx, b.First.UT),
                Element = label,
                Location = EventLocation(b.First, phase),
                Hover = label + ": " + ProfileLabels.BreakupSentence,
            };
            row.FoldedLineIds.AddRange(b.LineIds);
            ctx.Profile.Rows.Add(row);
        }
    }
}
