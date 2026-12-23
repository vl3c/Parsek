using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// One run of the exchange (design 7.5, 7.6), on the caller's thread and in one piece. It holds no
    /// state: what it must remember is in <see cref="SyncInputs"/>. The copy to the shared folder follows
    /// the export and takes more than a call: the caller lets the transport work and goes on with
    /// <see cref="CopyOut"/>. The import comes here too, in a file of its own, and only while
    /// <see cref="SyncResult.ImportHold"/> is null. The board comes last, over all that is
    /// known by then: a run that shares nothing has one too.
    /// </summary>
    internal static partial class RaceSync
    {
        private const int MostChangesLogged = 20;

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
            if (inputs.Race != null)
            {
                OwnMirrorState mirror = inputs.Mirror;
                List<RacePlayerRecord> players = RacePlayerRecords.Build(result.Verdicts, inputs.PlayerId, inputs.Look, mirror.Latest,
                    KeptOwn(ports, inputs, KeepRule.LastBeforeEnd(mirror.Stamps, inputs.Race.EndRealTime)), seq => KeptOwn(ports, inputs, seq));
                result.Board = RaceBoard.Compute(inputs.Race, players, inputs.KnownBodies);
                result.Final = RaceFinal.Compute(inputs.Race, players, inputs.KnownBodies, ports.Clock.UtcNow);
                if (result.Final != null)
                    RaceFinal.NoteAfterTheEnd(result.Board);
                if (result.Board != null && result.ImportHold == null)
                    Tell(inputs, result);
            }
            return result;
        }

        /// <summary>
        /// Only after a run that could take the rivals' results in: without them they would seem to have lost
        /// their firsts.
        /// </summary>
        private static void Tell(SyncInputs inputs, SyncResult result)
        {
            GameCalendar calendar;
            RaceCalendar.TryRead(inputs.Race.Calendar, out calendar);
            RaceNews news = RaceMessages.Since(inputs.Memory.Told ?? inputs.Told, result.Board, inputs.PlayerId, calendar,
                inputs.Memory.Told == null, result.Final);
            result.Told = news.Told;
            result.Messages.AddRange(news.Messages);
            for (int i = 0; i < Math.Min(news.Changes.Count, MostChangesLogged); i++)
                ParsekLog.Info("RaceBoard", news.Changes[i]);
            if (news.Changes.Count > MostChangesLogged)
            {
                ParsekLog.Info("RaceBoard", "Holder changed: " + (news.Changes.Count - MostChangesLogged).ToString(CultureInfo.InvariantCulture)
                    + " more");
            }
        }
    }
}
