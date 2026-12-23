namespace Parsek
{
    /// <summary>
    /// One run of the exchange (design 7.5, 7.6), on the caller's thread and in one piece. It holds no
    /// state: what it must remember is in <see cref="SyncInputs"/>. The copy to the shared folder follows
    /// the export and takes more than a call: the caller lets the transport work and goes on with
    /// <see cref="CopyOut"/>. The import comes here too, in a file of its own, and only while
    /// <see cref="SyncResult.ImportHold"/> is null.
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
            return result;
        }
    }
}
