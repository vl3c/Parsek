namespace Parsek
{
    /// <summary>
    /// One run of the exchange (design 7.5, 7.6), on the caller's thread and in one piece. It holds no
    /// state: what it must remember is in <see cref="SyncInputs"/>. The later stages (the copy to the
    /// shared folder, the import) follow the export here, each in a file of its own.
    /// </summary>
    internal static partial class RaceSync
    {
        internal static SyncResult Run(SyncPorts ports, SyncInputs inputs)
        {
            var result = new SyncResult();
            result.Reason = Export(ports, inputs, result);
            return result;
        }
    }
}
