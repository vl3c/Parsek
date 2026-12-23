namespace Parsek
{
    internal static partial class LedgerOrchestrator
    {
        /// <summary>
        /// Writes one <see cref="GameActionType.VesselEnded"/> row. It moves no pool, so nothing is
        /// recalculated. <c>VesselEndCapture.OnVesselEnded</c> decides whether there is one.
        /// </summary>
        internal static void AddVesselEndedRow(
            double ut, string recordingId, string vesselName, VesselEndCause cause)
        {
            var row = new GameAction
            {
                UT = ut,
                Type = GameActionType.VesselEnded,
                RecordingId = recordingId,
                EndedVesselName = vesselName,
                EndCause = cause,
            };
            row.Sequence = AllocateKscSequence();
            Ledger.AddAction(row, LedgerRowWriter.StockApplied);
        }
    }
}
