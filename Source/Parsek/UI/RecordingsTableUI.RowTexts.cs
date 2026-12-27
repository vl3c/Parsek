using UnityEngine;

namespace Parsek
{
    // The composed texts of a recording's row, kept between passes.
    internal partial class RecordingsTableUI
    {
        /// <summary>
        /// One row's texts, each kept while every value it is made of stays the same. The values are
        /// read again on every pass, so a rename, an edited recording or a moved clock is on screen
        /// at the next pass. A text that starts to read a further field needs that field in its
        /// snapshot (RecordingRowTextsTests changes each one).
        /// </summary>
        internal sealed class RecordingRowTexts
        {
            internal readonly InputSnapshot NameInputs = new InputSnapshot(1, 1);
            internal readonly InputSnapshot PhaseInputs = new InputSnapshot(4, 4);
            internal readonly InputSnapshot StatusInputs = new InputSnapshot(20, 8);
            internal GUIContent Name;
            internal string Phase;
            internal GUIContent Status;
        }

        internal static GUIContent RowName(RecordingRowTexts texts, Recording rec)
        {
            texts.NameInputs.Begin();
            texts.NameInputs.Text(rec.VesselName);
            if (texts.NameInputs.End())
                texts.Name = new GUIContent(
                    TreeCaret.InlineEmptySlot + MissionPresentation.EscapeRichText(
                        string.IsNullOrEmpty(rec.VesselName) ? "Untitled" : rec.VesselName),
                    "Double-click to rename this recording.");
            return texts.Name;
        }

        internal static string RowPhaseLabel(RecordingRowTexts texts, Recording rec)
        {
            texts.PhaseInputs.Begin();
            ReadPhase(texts.PhaseInputs, rec);
            if (texts.PhaseInputs.End())
                texts.Phase = RecordingSegmentLabels.GetSegmentPhaseLabel(rec);
            return texts.Phase;
        }

        /// <summary>The Status cell: its word and its hover.</summary>
        internal static GUIContent RowStatus(RecordingRowTexts texts, Recording rec,
            string parentVesselName, string statusText, RecordingStats stats, string manifestSummary, string visualStatusTooltip,
            string chainStatusTooltip, string dockPartnerTooltip)
        {
            InputSnapshot inputs = texts.StatusInputs;
            inputs.Begin();
            inputs.Text(statusText);
            inputs.Text(manifestSummary);
            inputs.Text(visualStatusTooltip);
            inputs.Text(chainStatusTooltip);
            inputs.Text(dockPartnerTooltip);
            inputs.Text(parentVesselName);
            inputs.Number(stats.maxAltitude);
            inputs.Number(stats.maxSpeed);
            inputs.Number((long)stats.pointCount);
            inputs.Text(rec.EvaCrewName);
            inputs.Text(rec.LaunchSiteName);
            inputs.Text(rec.StartSituation);
            inputs.Text(rec.StartBiome);
            inputs.Text(rec.StartBodyName);
            inputs.Text(rec.EndBiome);
            inputs.Text(rec.TerminalOrbitBody);
            inputs.Number(rec.TerminalStateValue.HasValue ? (long)rec.TerminalStateValue.Value : -1L);
            inputs.Flag(RecordingChainQueries.EndingWasFlownPast(rec));
            ReadPhase(inputs, rec);
            if (inputs.End())
            {
                string place = BuildStatusPlaceTooltip(
                    FormatStartPosition(rec, parentVesselName),
                    FormatEndPosition(rec, parentVesselName),
                    statusText);
                string figures = BuildStatusStatsTooltip(
                    stats.maxAltitude, stats.maxSpeed, stats.pointCount);
                texts.Status = new GUIContent(statusText, ComposeRecordingStatusTooltip(
                    place, figures, manifestSummary, visualStatusTooltip, chainStatusTooltip,
                    dockPartnerTooltip));
            }
            return texts.Status;
        }

        // What RecordingSegmentLabels.GetSegmentPhaseLabel reads; the body label is kept on the
        // recording with its own check.
        private static void ReadPhase(InputSnapshot inputs, Recording rec)
        {
            inputs.Text(RecordingSegmentLabels.GetSegmentBodyDisplayLabel(rec));
            inputs.Text(rec.SegmentRole);
            inputs.Text(rec.SegmentPhase);
            inputs.Flag(RecordingSegmentLabels.ShouldSuppressEvaBoundaryPhaseLabel(rec));
        }
    }
}
