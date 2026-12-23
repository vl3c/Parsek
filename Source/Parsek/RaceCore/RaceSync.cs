namespace Parsek
{
    /// <summary>
    /// One run of the exchange (design 7.5, 7.6), on the caller's thread and in one piece. It holds no
    /// state: what it must remember is in <see cref="SyncInputs"/>. The copy to the shared folder follows
    /// the export and takes more than a call: the caller lets the transport work and goes on with
    /// <see cref="CopyOut"/>, and then with the import (<see cref="BeginImport"/>), as long as
    /// <see cref="SyncResult.ImportHold"/> is null. The board comes last, over all that is known by then: a
    /// run that shares nothing has one too.
    /// </summary>
    internal static partial class RaceSync
    {
        internal static SyncResult Run(SyncPorts ports, SyncInputs inputs)
        {
            var result = new SyncResult();
            if (IsAsking(ports, inputs))
            {
                result.Outcome = SyncOutcome.Asking;
                result.ImportHold = HoldAsking;
                return result;
            }
            result.Reason = Export(ports, inputs, result);
            CopyOut(ports, inputs, result);
            result.ImportHold = HoldImport(ports, inputs, result);
            inputs.Memory.Rivals.FillKnown(result);
            ComputeBoard(inputs, result);
            return result;
        }

        /// <summary>Again when the import has changed the verdicts of <paramref name="result"/>.</summary>
        internal static void ComputeBoard(SyncInputs inputs, SyncResult result)
        {
            if (inputs.Race != null)
            {
                result.Board = RaceBoard.Compute(inputs.Race.LadderId,
                    RacePlayerRecords.Build(result.Verdicts, inputs.PlayerId, inputs.Look, inputs.Mirror.Latest),
                    inputs.KnownBodies);
            }
        }
    }
}
