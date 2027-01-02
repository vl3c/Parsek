using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Parsek
{
    /// <summary>
    /// One run of the exchange (design 7.5, 7.6), on the caller's thread and in one piece. It holds no
    /// state: what it must remember is in <see cref="SyncInputs"/>. The copy to the shared folder follows
    /// the export and takes more than a call: the caller lets the transport work and goes on with
    /// <see cref="CopyOut"/>, and with the import (<see cref="ImportSome"/>) while <see cref="SyncResult.ImportHold"/>
    /// is null. The board comes last, over all that is known by then: a run that shares nothing has
    /// one too.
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
            MakeRoom(ports, inputs);
            result.Reason = Export(ports, inputs, result);
            if (NeedsAnother(ports, inputs, result))
                result.Reason = Export(ports, inputs, result);
            TellWhatLeft(inputs, result);
            CopyOut(ports, inputs, result);
            result.ImportHold = HoldImport(ports, inputs, result);
            if (result.ImportHold != null)
                inputs.Memory.Rivals.Pause();
            inputs.Memory.Rivals.Report(ports, PlayerOf(inputs), result);
            result.NeverOut = CountNeverOut(inputs, result.PublicState);
            FillBoard(ports, inputs, result);
            return result;
        }

        /// <summary>
        /// The board over the verdicts of <paramref name="result"/>, and what is news in it: only once the
        /// rivals' results were taken in after the last look at the shared folder, or there is no folder.
        /// Before that a rival's newer result would make old news, and one of their older ones a wrong one.
        /// </summary>
        private static void FillBoard(SyncPorts ports, SyncInputs inputs, SyncResult result)
        {
            if (inputs.Race == null)
                return;
            List<RacePlayerRecord> players = RacePlayerRecords.Build(result.Verdicts, inputs.PlayerId, inputs.Look, inputs.Mirror.Latest,
                KeptOwn(ports, inputs, LastCounted(inputs)), seq => KeptOwn(ports, inputs, seq),
                seq => inputs.Mirror.Standings.TryGetValue(seq, out string proof) ? proof : null);
            RaceStages stages = result.Stages = inputs.Memory.Rivals.Stages;
            DateTime now = GameTime(ports.Clock, inputs);
            result.Board = RaceBoard.Compute(inputs.Race, players, inputs.KnownBodies);
            result.Stats = StatBoard.Next(inputs.Memory.Stats, inputs.Race, players);
            result.Finals = RaceFinal.ComputeAll(inputs.Race, stages, players, inputs.KnownBodies, now);
            result.Final = result.Finals.Count == stages.CurrentStage ? result.Finals[result.Finals.Count - 1] : null;
            result.WaitsFor = result.Final?.WaitsFor;
            result.CanChoose = result.WaitsFor != null && !result.WaitsFor.Contains(inputs.PlayerId) && inputs.Memory.Extension == null
                && stages.HasSaid(players.Find(p => p.PlayerId == inputs.PlayerId));
            if (result.Final != null)
                RaceFinal.NoteShares(result.Board, stages.CurrentEnd);
            if (result.Board != null && result.ImportHold == null
                && (ports.Transport == null || inputs.Memory.Rivals.IsConcludedAt(inputs.Memory.Shared) && !inputs.Memory.Rivals.AwaitsFirstOnes
                    && !IsOwnEndOnItsWay(inputs, result)))
            {
                if (result.CanChoose)
                    StartStage(inputs, stages, players, now);
                result.CanChoose &= inputs.Memory.Extension == null;
                Tell(inputs, result, now);
            }
        }

        /// <summary>
        /// The race is over, and a standing of this player from before the end is still to go out: the final board
        /// will be another one in a moment. Not while something stops it from going out, which can be for good.
        /// </summary>
        private static bool IsOwnEndOnItsWay(SyncInputs inputs, SyncResult result)
        {
            int counted = LastCounted(inputs);
            return result.Final != null && inputs.Memory.Shared.Stop == null && inputs.Mirror.Stamps.Any(s => s.Key > counted
                && !KeepRule.IsAfterEnd(s.Value, EndOf(inputs)) && !inputs.Memory.Shared.PassedOver.Contains(s.Key));
        }

        private static void Tell(SyncInputs inputs, SyncResult result, DateTime now)
        {
            GameCalendar calendar;
            RaceCalendar.TryRead(inputs.Race.Calendar, out calendar);
            RaceNews news = RaceMessages.Since(inputs.Memory.Told ?? inputs.Told, result.Board, inputs.PlayerId, calendar,
                inputs.Memory.Told == null, result.Final, new RaceMessages.StageNews
                {
                    Stages = result.Stages,
                    Finals = result.Stages.Extensions.All(e => inputs.Mirror.Latest != null && inputs.Mirror.Latest.Stages.Exists(r => r.From == e.From))
                        ? result.Finals : new List<RaceFinal>(),
                    // Who chose the same already reads that it starts.
                    Offered = result.Final != null && OwnChoice(inputs, result.Stages) == null
                        ? result.Stages.OfferTo(inputs.PlayerId, result.Board.Players, now) : null,
                });
            result.Told = news.Told;
            result.Messages.AddRange(news.Messages);
            LogSome(news.Changes, "Holder changed: ");
            LogSome(news.Reached, "First reached: ");
        }

        private static void LogSome(List<string> lines, string what)
        {
            for (int i = 0; i < Math.Min(lines.Count, MostChangesLogged); i++)
                ParsekLog.Info("RaceBoard", lines[i]);
            if (lines.Count > MostChangesLogged)
                ParsekLog.Info("RaceBoard", what + (lines.Count - MostChangesLogged).ToString(CultureInfo.InvariantCulture) + " more");
        }
    }
}
