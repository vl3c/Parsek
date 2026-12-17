using System;
using System.Collections.Concurrent;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The spawn decision's reason strings that carry a value. The flags pass asks that decision
    /// for every committed recording every frame and tallies the reason by its text, so each text is
    /// built once and handed out again. A text depends on its key alone, so an entry never goes stale.
    /// </summary>
    internal static class SpawnRejectReasonText
    {
        /// <summary>Entries one keyed memo holds before it starts over.</summary>
        internal const int MaxEntries = 4096;

        private static readonly ConcurrentDictionary<string, string> SupersededByText =
            new ConcurrentDictionary<string, string>(StringComparer.Ordinal);
        private static readonly ConcurrentDictionary<uint, string> AlreadySpawnedText =
            new ConcurrentDictionary<uint, string>();

        private static readonly int StateCount = CountStates();
        private static readonly string[] TerminalStateText = PerState("terminal state ", "");
        private static readonly string[] RecoveredText =
            PerState("recovered after commit (recovery ledger row, terminal ", ")");
        private static readonly string[] TerminatedText =
            PerState("terminated by the player after commit (termination ledger row, terminal ", ")");
        private static readonly string[] UnfinalizedText =
            PerState("unfinalized recording, snapshot situation maps to terminal ", "");

        internal static string TerminalState(TerminalState state) => Of(TerminalStateText, state);

        internal static string RecoveredAfterCommit(TerminalState? state) => Of(RecoveredText, state);

        internal static string TerminatedAfterCommit(TerminalState? state) => Of(TerminatedText, state);

        internal static string UnfinalizedSituation(TerminalState state) => Of(UnfinalizedText, state);

        internal static string SupersededBy(string recordingId)
        {
            if (SupersededByText.TryGetValue(recordingId, out string text))
                return text;
            if (SupersededByText.Count >= MaxEntries)
                SupersededByText.Clear();
            text = "terminal spawn superseded by recording " + recordingId;
            SupersededByText[recordingId] = text;
            return text;
        }

        internal static string AlreadySpawned(uint vesselPersistentId)
        {
            if (AlreadySpawnedText.TryGetValue(vesselPersistentId, out string text))
                return text;
            if (AlreadySpawnedText.Count >= MaxEntries)
                AlreadySpawnedText.Clear();
            text = "already spawned (pid="
                + vesselPersistentId.ToString(CultureInfo.InvariantCulture) + ")";
            AlreadySpawnedText[vesselPersistentId] = text;
            return text;
        }

        // Slot 0 and 1 hold the prefix and suffix, slot 2 the recording with no terminal state,
        // then one text per enum value.
        private const int NoStateSlot = 2;
        private const int FirstStateSlot = 3;

        private static string Of(string[] table, TerminalState? state)
        {
            if (!state.HasValue)
                return table[NoStateSlot];
            int value = (int)state.Value;
            // A number a newer build wrote has no name here and prints as the number.
            return value >= 0 && value < StateCount
                ? table[FirstStateSlot + value]
                : table[0] + state.Value + table[1];
        }

        private static string[] PerState(string prefix, string suffix)
        {
            var table = new string[FirstStateSlot + StateCount];
            table[0] = prefix;
            table[1] = suffix;
            table[NoStateSlot] = prefix + "<none>" + suffix;
            for (int i = 0; i < StateCount; i++)
                table[FirstStateSlot + i] = prefix + (TerminalState)i + suffix;
            return table;
        }

        private static int CountStates()
        {
            int max = -1;
            foreach (TerminalState state in Enum.GetValues(typeof(TerminalState)))
                max = Math.Max(max, (int)state);
            return max + 1;
        }
    }
}
