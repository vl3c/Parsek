namespace Parsek
{
    /// <summary>
    /// One run of the exchange (design 7.5, 7.6), on the caller's thread and in one piece. It holds no
    /// state: what it must remember is in <see cref="SyncInputs"/>. The later stages (the copy to the
    /// shared folder, the import) follow the export here, each in a file of its own. The board comes
    /// last, over all that is known by then: a run that shares nothing has one too.
    /// </summary>
    internal static partial class RaceSync
    {
        internal static SyncResult Run(SyncPorts ports, SyncInputs inputs)
        {
            var result = new SyncResult();
            result.Reason = Export(ports, inputs, result);
            if (inputs.Race != null)
            {
                result.Board = RaceBoard.Compute(inputs.Race.LadderId,
                    RacePlayerRecords.Build(result.Verdicts, inputs.PlayerId, inputs.Look.DisplayName, inputs.Mirror.Latest),
                    inputs.KnownBodies);
            }
            return result;
        }
    }
}
