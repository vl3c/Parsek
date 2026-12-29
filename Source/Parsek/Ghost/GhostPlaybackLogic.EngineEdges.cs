using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>When an engine last started or stopped, in recorded time.</summary>
    internal struct GhostEngineEdge
    {
        /// <summary>A recorded event has told whether the engine runs.</summary>
        public bool known;
        public bool lit;
        /// <summary>The recorded UT of the last change; NaN when the recording does not hold it (an
        /// engine that ran already when its first row began).</summary>
        public double ut;

        internal static readonly GhostEngineEdge Unknown = new GhostEngineEdge { ut = double.NaN };

        /// <summary>
        /// Pure: seconds since the engine started (<paramref name="ignition"/>) or stopped, as the
        /// recording tells it; NaN when it does not, or when the engine's drawn state is another one
        /// (a part that left the ghost, an engine lit without an event).
        /// </summary>
        internal double SecondsSince(bool ignition, bool drawnLit, double atUT)
            => known && lit == ignition && drawnLit == ignition ? atUT - ut : double.NaN;
    }

    // The last start or stop of every engine that plays a Waterfall ignition or flameout curve (todo
    // WATERFALL-CURVE-AT-SEPARATION). The curve is read at the seconds since then, never counted up:
    // a loop cycle, a hidden stretch, a scrub or a watch entered in the middle show what the recorded
    // moment shows, and no engine flashes twice.
    internal static partial class GhostPlaybackLogic
    {
        #region Engine start and stop times

        /// <summary>
        /// Reads what the rows before the recording tell of the engines and steps the events its walk
        /// has already consumed. A recording that begins at a separation starts with a seed for each
        /// engine, which says that it burns and not since when: the ship it came off holds that.
        /// </summary>
        internal static void BindEngineEdges(GhostPlaybackState state, IPlaybackTrajectory traj)
            => BindEngineEdges(state, traj, RecordingChainQueries.GetChainPredecessor, GetNozzleGlowSplitParent);

        internal static void BindEngineEdges(
            GhostPlaybackState state, IPlaybackTrajectory traj, Func<Recording, Recording> predecessorOf,
            Func<Recording, Recording> splitParentOf)
        {
            if (!UsesEngineEdges(state)) return;
            foreach (EngineGhostInfo info in state.engineInfos.Values)
                if (info != null) info.startEdge = GhostEngineEdge.Unknown;

            Recording rec = ResolveNozzleGlowHistoryRecording(traj);
            double startUT = rec != null ? rec.StartUT : double.NaN;
            List<Recording> rows = CollectEngineEdgeRows(rec, predecessorOf, splitParentOf, out List<bool> atSplit);
            state.waterfallPlumes.startsAtSplit = atSplit[rows.Count];
            for (int r = 0; r < rows.Count; r++)
            {
                List<PartEvent> events = rows[r].PartEvents;
                double rowStartUT = rows[r].StartUT;
                for (int e = 0; events != null && e < events.Count && events[e].ut <= startUT; e++)
                    if (TryGetEdgeEngine(state, events[e], out EngineGhostInfo info, out bool lit))
                        info.startEdge = StepEngineEdge(info.startEdge, lit, events[e].ut, rowStartUT, atSplit[r]);
            }
            RestartEngineEdges(state);
            List<PartEvent> own = traj?.PartEvents;
            double ownStartUT = traj != null ? traj.StartUT : double.NaN;
            for (int e = 0; own != null && e < state.partEventIndex && e < own.Count; e++)
                ApplyEngineEdgeEvent(state, own[e], ownStartUT);
            if (rows.Count > 0)
                ParsekLog.VerboseRateLimited("GhostWaterfallPlume", "engine-edges-" + (state.recordingId ?? string.Empty),
                    $"Engine start times from {rows.Count} earlier row(s): ghost \"{state.vesselName}\" " +
                    $"atSplit={state.waterfallPlumes.startsAtSplit} [{DescribeStartEdges(state)}]", 5.0);
        }

        /// <summary>Every engine back to what was known when the recording starts: the part event walk
        /// starts over (a new loop cycle, a scrub), and its events step them again.</summary>
        internal static void RestartEngineEdges(GhostPlaybackState state)
        {
            if (!UsesEngineEdges(state)) return;
            foreach (EngineGhostInfo info in state.engineInfos.Values)
                if (info != null) info.edge = info.startEdge;
        }

        /// <summary>The part event walk's half: every consumed event goes through here.</summary>
        internal static void ApplyEngineEdgeEvent(GhostPlaybackState state, PartEvent evt, double rowStartUT)
        {
            if (UsesEngineEdges(state) && TryGetEdgeEngine(state, evt, out EngineGhostInfo info, out bool lit))
                info.edge = StepEngineEdge(info.edge, lit, evt.ut, rowStartUT, state.waterfallPlumes.startsAtSplit);
        }

        private static bool UsesEngineEdges(GhostPlaybackState state)
            => state?.waterfallPlumes != null && state.waterfallPlumes.usesEngineEvents && state.engineInfos != null;

        private static bool TryGetEdgeEngine(
            GhostPlaybackState state, PartEvent evt, out EngineGhostInfo info, out bool lit)
        {
            info = null;
            lit = false;
            if (!TryReadGlowPower(evt, out float power, out bool rcs) || rcs) return false;
            lit = power > 0f;
            return state.engineInfos.TryGetValue(
                FlightRecorder.EncodeEngineKey(evt.partPersistentId, evt.moduleIndex), out info) && info != null;
        }

        /// <summary>
        /// Pure: the edge after one engine event. A change is dated by its event. The first thing a line
        /// of rows tells of an engine is no change when it is the seed of a row's start: that engine
        /// burned already, or never did. One exception: a row that begins at a split whose earlier rows
        /// say nothing of the engine, which therefore did not burn there and starts with the split.
        /// </summary>
        internal static GhostEngineEdge StepEngineEdge(
            GhostEngineEdge edge, bool lit, double eventUT, double rowStartUT, bool rowAtSplit)
        {
            if (edge.known && edge.lit == lit) return edge;
            bool seed = !edge.known && !(eventUT > rowStartUT + NozzleGlowSeedSlackSeconds);
            return new GhostEngineEdge
            {
                known = true,
                lit = lit,
                ut = seed && !(rowAtSplit && lit) ? double.NaN : eventUT,
            };
        }

        /// <summary>
        /// Pure: the recorded rows the vessel's engines were in before <paramref name="rec"/>, oldest
        /// first: along its chain, and at a split into the row it came off. <paramref name="atSplit"/>
        /// tells for each row, and last for <paramref name="rec"/> itself, whether it began at a split.
        /// </summary>
        internal static List<Recording> CollectEngineEdgeRows(
            Recording rec, Func<Recording, Recording> predecessorOf, Func<Recording, Recording> splitParentOf,
            out List<bool> atSplit)
        {
            var rows = new List<Recording>();
            atSplit = new List<bool>();
            Recording row = rec;
            while (row != null && rows.Count < NozzleGlowHistoryMaxRows)
            {
                Recording before = predecessorOf?.Invoke(row);
                bool split = before == null;
                if (split) before = splitParentOf?.Invoke(row);
                if (before == null || before == rec || rows.Contains(before)) break;
                atSplit.Add(split);
                rows.Add(before);
                row = before;
            }
            atSplit.Add(false);
            rows.Reverse();
            atSplit.Reverse();
            return rows;
        }

        private static string DescribeStartEdges(GhostPlaybackState state)
        {
            var parts = new List<string>();
            foreach (KeyValuePair<ulong, EngineGhostInfo> kvp in state.engineInfos)
                if (kvp.Value != null && kvp.Value.startEdge.known && parts.Count < 8)
                    parts.Add(kvp.Value.partPersistentId.ToString(CultureInfo.InvariantCulture) + ":"
                        + (kvp.Value.startEdge.lit ? "lit@" : "off@")
                        + kvp.Value.startEdge.ut.ToString("0.00", CultureInfo.InvariantCulture));
            return string.Join(",", parts.ToArray());
        }

        #endregion
    }
}
