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
        /// is away or not known to be this race's.
        /// </summary>
        private static bool IsImportDue(SyncInputs inputs)
        {
            SharedOwnFiles shared = inputs.Memory.Shared;
            return shared != null && shared.Answered && shared.IsThisRace && shared.Stop != RaceReadReasons.Offline
                && inputs.Memory.Rivals.Poll != shared;
        }

        /// <summary>Whether <see cref="ImportSome"/> can come by something now, apart from what the transport brings.</summary>
        internal static bool HasImportWork(SyncPorts ports, SyncInputs inputs, SyncResult result)
        {
            return ports.Transport != null && result.ImportHold == null && (IsImportDue(inputs) || inputs.Memory.Rivals.HasWork);
        }

        private static ImportingPlayer PlayerOf(SyncInputs inputs)
        {
            return new ImportingPlayer
            {
                PlayerId = inputs.PlayerId, RaceId = inputs.RaceId, Look = inputs.Look, IsNewcomer = inputs.FirstImportDone == false,
                HasRules = inputs.Race != null, NoRetakes = inputs.Race?.NoRetakes == true, RaceEnd = inputs.Race?.EndRealTime, Mirror = inputs.Mirror,
                HadShared = new List<int>(inputs.Mirror.Standings.Keys).Exists(seq => inputs.Memory.Files.IsCopiedOut(RaceFileNames.Standing(seq))),
            };
        }

        /// <summary>
        /// A frame's part of the import, after the transport's; nothing while <see cref="SyncResult.ImportHold"/>
        /// says no. True when the result has a new board, and what is news in it: once per look at the shared
        /// folder, when every rival's newest results are in, and again for each older one that comes later.
        /// </summary>
        internal static bool ImportSome(SyncPorts ports, SyncInputs inputs, SyncResult result)
        {
            if (ports.Transport == null || result.ImportHold != null)
                return false;
            RivalImport rivals = inputs.Memory.Rivals;
            if (IsImportDue(inputs))
                rivals.Begin(ports, inputs.Memory.Shared, PlayerOf(inputs));
            bool wasConcluded = rivals.IsConcludedAt(inputs.Memory.Shared);
            rivals.Step(result);
            if (!rivals.IsConcludedAt(inputs.Memory.Shared) || !rivals.TakeFirstOnesAnswered() && wasConcluded)
                return false;
            inputs.Memory.RivalsSeen = true;
            FillBoard(ports, inputs, result);
            return true;
        }
    }
}
