using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Parsek
{
    /// <summary>What the flight scene shows of one recording the census expected or found drawn.</summary>
    internal enum FlightGhostCensusState : byte
    {
        /// <summary>Not expected and not drawn: no row.</summary>
        None = 0,
        /// <summary>Expected, and at least one mesh with a visible part is up.</summary>
        Drawn = 1,
        /// <summary>Drawn although no clock puts it in a window: an end hold, a pre-start hold, an
        /// older loop copy still flying, or a ghost that should have gone.</summary>
        Extra = 2,
        /// <summary>Expected, and hidden by a rule the engine named (warp, distance, coverage).</summary>
        Hidden = 3,
        /// <summary>Expected, and the host or the engine declined to draw it, with its skip reason.</summary>
        Skipped = 4,
        /// <summary>Expected, not drawn, no reason, for less than
        /// <see cref="FlightGhostCensus.MissingGraceSeconds"/>: a build or a first-frame settle.</summary>
        Pending = 5,
        /// <summary>Expected, not drawn, and nothing says why.</summary>
        Missing = 6,
    }

    /// <summary>One recording's census facts of one pass, read by the engine and judged by
    /// <see cref="FlightGhostCensus.Classify"/>.</summary>
    internal struct FlightGhostCensusInput
    {
        /// <summary>A clock (the recording's own, or the loop's) puts it in its window now.</summary>
        public bool Expected;
        /// <summary>Ghost meshes up with at least one visible part, loop copies included.</summary>
        public int DrawnMeshes;
        /// <summary>A mesh is up but not one of its parts is visible.</summary>
        public bool MeshUpWithoutParts;
        /// <summary>The reason the engine or the host noted for this entry this frame, null for none.</summary>
        public string NotedReason;
        /// <summary>The state <see cref="NotedReason"/> stands for.</summary>
        public FlightGhostCensusState NotedState;
        /// <summary>Real seconds this entry has been undrawn with no reason, 0 on the first pass.</summary>
        public double UnexplainedSeconds;
    }

    /// <summary>One row of the census line.</summary>
    internal struct FlightGhostCensusRow
    {
        public int Index;
        public string RecordingId;
        /// <summary>The 8-character form of <see cref="RecordingId"/> the log lines use.</summary>
        public string ShortId;
        public FlightGhostCensusState State;
        public string Reason;
        /// <summary>Visible parts of the drawn mesh, -1 when none is drawn.</summary>
        public int VisibleParts;
        /// <summary>Parts still on the ship at the replayed moment, by the ghost's own books.</summary>
        public int AttachedParts;
        /// <summary>Parts of the snapshot the ghost was built from.</summary>
        public int SnapshotParts;
        public int DrawnMeshes;
    }

    /// <summary>
    /// The flight-scene ghost census (docs/dev/done/plans/flight-ghost-census.md): one line that puts
    /// what SHOULD be drawn beside what IS drawn, with a reason for every difference, so a ghost
    /// that is never spawned, or is built with half its parts, can be read from the log. This class
    /// is the pure half (state decision, line format); <c>GhostPlaybackEngine.Census.cs</c> reads
    /// the engine. The parser is <c>harness/lib/flightcensus.py</c>: the format is a contract.
    /// </summary>
    internal static class FlightGhostCensus
    {
        internal const string LogTag = "GhostCensus";
        /// <summary>Real seconds between two looks at the scene.</summary>
        internal const double SampleSeconds = 0.25;
        /// <summary>Real seconds after which an unchanged census is written again.</summary>
        internal const double HeartbeatSeconds = 10.0;
        /// <summary>How long an undrawn ghost with no reason counts as still being built.</summary>
        internal const double MissingGraceSeconds = 5.0;

        internal const string ReasonDistance = "distance";
        internal const string ReasonCoverageRetired = "coverage-retired";
        internal const string ReasonAnchorRetired = "anchor-retired";
        internal const string ReasonDestroyedEarly = "destroyed-early";
        internal const string ReasonExploded = "exploded";
        internal const string ReasonLoopPause = "loop-pause";
        internal const string ReasonPlaybackFailed = "playback-failed";
        internal const string ReasonNoVisibleParts = "no-visible-parts";

        /// <summary>
        /// The state a skip reason of the engine stands for: a rule that hides a ghost for the
        /// moment, a build that failed (nothing is drawn and nothing will be: missing), a
        /// bookkeeping count that hides nothing (None), or a skip.
        /// </summary>
        internal static FlightGhostCensusState StateOfSkipReason(GhostPlaybackSkipReason reason)
        {
            switch (reason)
            {
                case GhostPlaybackSkipReason.None:
                case GhostPlaybackSkipReason.ChainBridgeHeld:
                    return FlightGhostCensusState.None;
                case GhostPlaybackSkipReason.WarpHidden:
                case GhostPlaybackSkipReason.ChainShadowed:
                case GhostPlaybackSkipReason.AnchorReFlyUnstable:
                    return FlightGhostCensusState.Hidden;
                case GhostPlaybackSkipReason.VisualLoadFailed:
                    return FlightGhostCensusState.Missing;
                default:
                    return FlightGhostCensusState.Skipped;
            }
        }

        /// <summary>
        /// The verdict for one recording. A drawn mesh wins over any noted reason: an overlapping
        /// loop notes reasons for one copy while another is up. A mesh with no visible part is not
        /// drawn, and with no reason it is missing at the end of the grace like an absent one.
        /// </summary>
        internal static FlightGhostCensusState Classify(in FlightGhostCensusInput input, out string reason)
        {
            reason = null;
            if (input.DrawnMeshes > 0)
                return input.Expected ? FlightGhostCensusState.Drawn : FlightGhostCensusState.Extra;
            if (!input.Expected)
                return FlightGhostCensusState.None;
            if (input.NotedState != FlightGhostCensusState.None)
            {
                reason = input.NotedReason;
                return input.NotedState;
            }
            if (input.MeshUpWithoutParts)
                reason = ReasonNoVisibleParts;
            return input.UnexplainedSeconds >= MissingGraceSeconds
                ? FlightGhostCensusState.Missing
                : FlightGhostCensusState.Pending;
        }

        /// <summary>Whether <see cref="Classify"/> would answer from the grace clock alone.</summary>
        internal static bool IsUnexplained(in FlightGhostCensusInput input)
        {
            return input.Expected && input.DrawnMeshes <= 0
                && input.NotedState == FlightGhostCensusState.None;
        }

        internal static string StateToken(FlightGhostCensusState state)
        {
            switch (state)
            {
                case FlightGhostCensusState.Drawn: return "drawn";
                case FlightGhostCensusState.Extra: return "extra";
                case FlightGhostCensusState.Hidden: return "hidden";
                case FlightGhostCensusState.Skipped: return "skipped";
                case FlightGhostCensusState.Pending: return "pending";
                case FlightGhostCensusState.Missing: return "missing";
                default: return "none";
            }
        }

        /// <summary>
        /// The row list, <c>idx:rec8:state:visible/attached/snapshot[xN][:reason]</c> joined by
        /// <c>;</c>. The parts field is <c>-</c> for a row with nothing drawn; <c>xN</c> is the
        /// number of meshes when a loop draws more than one. This text is also the change key.
        /// </summary>
        internal static string FormatRows(IReadOnlyList<FlightGhostCensusRow> rows)
        {
            if (rows == null || rows.Count == 0)
                return "-";
            var ic = CultureInfo.InvariantCulture;
            var sb = new StringBuilder(rows.Count * 40);
            for (int i = 0; i < rows.Count; i++)
            {
                FlightGhostCensusRow row = rows[i];
                if (i > 0) sb.Append(';');
                sb.Append(row.Index.ToString(ic)).Append(':')
                    .Append(row.ShortId).Append(':')
                    .Append(StateToken(row.State)).Append(':');
                if (row.VisibleParts < 0)
                    sb.Append('-');
                else
                    sb.Append(row.VisibleParts.ToString(ic)).Append('/')
                        .Append(row.AttachedParts.ToString(ic)).Append('/')
                        .Append(row.SnapshotParts.ToString(ic));
                if (row.DrawnMeshes > 1)
                    sb.Append('x').Append(row.DrawnMeshes.ToString(ic));
                if (!string.IsNullOrEmpty(row.Reason))
                    sb.Append(':').Append(row.Reason);
            }
            return sb.ToString();
        }

        /// <summary>
        /// The census line. <c>expected</c> counts every row but the extra ones, so
        /// expected = drawn + hidden + skipped + pending + missing.
        /// </summary>
        internal static string FormatLine(
            double currentUT, float warpRate, IReadOnlyList<FlightGhostCensusRow> rows,
            string rowsText, bool heartbeat)
        {
            var ic = CultureInfo.InvariantCulture;
            int drawn = 0, extra = 0, hidden = 0, skipped = 0, pending = 0, missing = 0;
            for (int i = 0; rows != null && i < rows.Count; i++)
            {
                switch (rows[i].State)
                {
                    case FlightGhostCensusState.Drawn: drawn++; break;
                    case FlightGhostCensusState.Extra: extra++; break;
                    case FlightGhostCensusState.Hidden: hidden++; break;
                    case FlightGhostCensusState.Skipped: skipped++; break;
                    case FlightGhostCensusState.Pending: pending++; break;
                    case FlightGhostCensusState.Missing: missing++; break;
                }
            }
            return "ut=" + currentUT.ToString("F1", ic)
                + " warp=" + warpRate.ToString("F0", ic)
                + " why=" + (heartbeat ? "heartbeat" : "change")
                + " expected=" + (drawn + hidden + skipped + pending + missing).ToString(ic)
                + " drawn=" + drawn.ToString(ic)
                + " hidden=" + hidden.ToString(ic)
                + " skipped=" + skipped.ToString(ic)
                + " pending=" + pending.ToString(ic)
                + " missing=" + missing.ToString(ic)
                + " extra=" + extra.ToString(ic)
                + " rows=" + rowsText;
        }

        /// <summary>
        /// The one-time line that names a row's recording, written before the first census line that
        /// uses the pair. The vessel name is last because it is free text.
        /// </summary>
        internal static string FormatNameLine(FlightGhostCensusRow row, bool isDebris, string vesselName)
        {
            return "name idx=" + row.Index.ToString(CultureInfo.InvariantCulture)
                + " rec=" + row.ShortId
                + " recId=" + (string.IsNullOrEmpty(row.RecordingId) ? "<none>" : row.RecordingId)
                + " debris=" + (isDebris ? "T" : "F")
                + " vessel=" + (vesselName ?? "?");
        }
    }
}
