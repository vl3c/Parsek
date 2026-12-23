using System.Collections.Generic;

namespace Parsek
{
    // The import of the rivals' standings (design 7.6), after the export and the copy out: the caller begins
    // it once per look at the shared folder and then gives it a part of every frame (RivalImport.cs).
    internal static partial class RaceSync
    {
        /// <summary>
        /// Nothing of a game that just joined is shared before it knows what the others shared: its first
        /// standing would not say that it had not seen it (design 7.5).
        /// </summary>
        internal const string ReasonFirstImport = "first-import";

        /// <summary>
        /// Whether the shared folder was asked in this tick and not yet about the rivals. False too when it
        /// is away or not known to be this race's, and while this player's own flights are not dealt with.
        /// </summary>
        internal static bool IsImportDue(SyncPorts ports, SyncInputs inputs, SyncResult result)
        {
            SharedOwnFiles shared = inputs.Memory.Shared;
            return ports.Transport != null && shared != null && shared.Answered && shared.IsThisRace && shared.Stop != RaceReadReasons.Offline
                && result.Outcome != SyncOutcome.Asking && result.Outcome != SyncOutcome.Deriving && inputs.Memory.Rivals.Poll != shared;
        }

        internal static void BeginImport(SyncPorts ports, SyncInputs inputs)
        {
            inputs.Memory.Rivals.Begin(ports, inputs.Memory.Shared, new ImportingPlayer
            {
                PlayerId = inputs.PlayerId, RaceId = inputs.RaceId, Look = inputs.Look, IsNewcomer = inputs.FirstImportDone == false,
                EndRealTime = inputs.EndRealTime, Mirror = inputs.Mirror,
                HadShared = new List<int>(inputs.Mirror.Standings.Keys).Exists(seq => inputs.Memory.Files.IsCopiedOut(RaceFileNames.Standing(seq))),
            });
        }

        /// <summary>
        /// A frame's part of the import, after the transport's. True once, when a game that just joined has
        /// all its rivals shared before it: the caller notes that and runs the export again.
        /// </summary>
        internal static bool ImportSome(SyncInputs inputs, SyncResult result)
        {
            RivalImport rivals = inputs.Memory.Rivals;
            rivals.Step(result);
            if (inputs.FirstImportDone != false || !rivals.IsSettled)
                return false;
            inputs.FirstImportDone = true;
            return true;
        }
    }
}
