using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Which parts of a ghost's snapshot its recording has already lost at its first instant, so
    /// the build can leave them out (todo GHOST-BUILD-GONE-PARTS).
    ///
    /// A recording the optimizer cut carries the launch snapshot and seed events at its start that
    /// take away what was dropped before the cut
    /// (<c>RecordingOptimizer.ForwardPermanentStateEvents</c>). A ghost of it built every launch
    /// part and then hid the dropped ones in the same frame. The playback clock of a recording
    /// never reads a UT before its StartUT, and every spawn, loop cycle and scrub replays the
    /// events from the first one, so a removal at or before StartUT holds for every drawn frame.
    ///
    /// Being wrong here is a ghost with a missing part, so a part is left out only when nothing
    /// in the recording can make its ghost part visible, audible or looked up again. Every case
    /// this class does not know is built as before. Nothing is written back: the snapshot and the
    /// recording are only read, and the playback state (part tree, logical part ids, decouple
    /// snapshot) still comes from the whole snapshot.
    /// </summary>
    internal static class GhostGoneParts
    {
        internal const string ReasonSkipping = "skipping";
        internal const string ReasonNoInput = "no-input";
        internal const string ReasonNotARecording = "not-a-recording";
        internal const string ReasonNoRemoval = "no-removal-at-start";
        internal const string ReasonDuplicatePid = "duplicate-pid";
        internal const string ReasonNoEngineEvents = "no-engine-events";
        internal const string ReasonAllKept = "every-gone-part-kept";
        internal const string ReasonNothingLeft = "nothing-left";

        /// <summary>The answer for one snapshot.</summary>
        internal struct Plan
        {
            /// <summary>Per PART index: leave this part out of the build. Null when nothing is
            /// left out.</summary>
            internal bool[] skip;
            /// <summary>How many parts <see cref="skip"/> marks.</summary>
            internal int skipped;
            /// <summary>Parts the start events remove that are still built, with why in
            /// <see cref="reason"/> for the whole recording or the per-part rules.</summary>
            internal int keptGone;
            /// <summary>Why (a <c>Reason*</c> token).</summary>
            internal string reason;
        }

        /// <summary>
        /// Pure: resolves the parts to leave out. Walks the events exactly as
        /// <c>GhostPlaybackLogic.ApplyPartEvents</c> does at <paramref name="startUT"/> (list
        /// order, stop at the first later one). <paramref name="tree"/> is the ghost's own
        /// persistentId tree and <paramref name="heldPid"/> the kerbal a seat exit at the
        /// recording's end keeps on the ghost (0 for none). Asked through
        /// <c>GhostVisualBuilder.ResolvePartsGoneAtStart</c>.
        /// </summary>
        internal static Plan Resolve(List<PartEvent> events, double startUT, uint heldPid,
            Dictionary<uint, List<uint>> tree, ConfigNode[] partNodes)
        {
            if (events == null || events.Count == 0 || tree == null
                || partNodes == null || partNodes.Length == 0)
                return Build(ReasonNoInput);

            int startEvents = 0;
            bool anyRemoval = false;
            while (startEvents < events.Count && events[startEvents].ut <= startUT)
            {
                anyRemoval |= IsRemoval(events[startEvents].eventType);
                startEvents++;
            }
            if (!anyRemoval)
                return Build(ReasonNoRemoval);

            // persistentIds are baked into the craft file. Two parts with one id share one tree
            // node and one ghost part lookup (the first), so what is hidden today depends on
            // which was built first.
            var pids = new uint[partNodes.Length];
            var seen = new HashSet<uint>();
            for (int i = 0; i < partNodes.Length; i++)
            {
                pids[i] = ReadUInt(partNodes[i], "persistentId");
                if (pids[i] != 0u && !seen.Add(pids[i]))
                    return Build(ReasonDuplicatePid);
            }

            HashSet<uint> gone = CollectGonePids(events, startEvents, tree);
            gone.IntersectWith(seen);
            if (gone.Count == 0)
                return Build(ReasonNoRemoval);

            // With no engine event at all the spawn starts every engine's fire and sound, and
            // caps how many sounds run over the whole set (AutoStartOrphanEnginePlayback).
            if (!HasEngineEvent(events))
                return Build(ReasonNoEngineEvents, keptGone: gone.Count);

            HashSet<uint> touched = CollectTouchedPids(events, startEvents);
            if (heldPid != 0u) touched.Add(heldPid);

            var skip = new bool[partNodes.Length];
            for (int i = 0; i < partNodes.Length; i++)
                skip[i] = pids[i] != 0u && gone.Contains(pids[i]) && !touched.Contains(pids[i]);
            KeepAncestorsOfBuiltParts(partNodes, skip);

            int skipped = 0;
            for (int i = 0; i < skip.Length; i++)
                if (skip[i]) skipped++;
            if (skipped == 0)
                return Build(ReasonAllKept, keptGone: gone.Count);
            if (skipped == skip.Length)
                return Build(ReasonNothingLeft, keptGone: gone.Count);
            return new Plan
            {
                skip = skip,
                skipped = skipped,
                keptGone = gone.Count - skipped,
                reason = ReasonSkipping,
            };
        }

        /// <summary>Pure: the persistentIds <paramref name="skip"/> marks; null for none.</summary>
        internal static HashSet<uint> CollectPids(bool[] skip, ConfigNode[] partNodes)
        {
            if (skip == null || partNodes == null) return null;
            var pids = new HashSet<uint>();
            for (int i = 0; i < skip.Length; i++)
                if (skip[i]) pids.Add(ReadUInt(partNodes[i], "persistentId"));
            return pids.Count > 0 ? pids : null;
        }

        internal static Plan Build(string reason, int keptGone = 0)
            => new Plan { reason = reason, keptGone = keptGone };

        /// <summary>Pure: the events that hide a ghost part for good. A jettisoned shroud or
        /// fairing hides panels of a part that stays; a removed inventory part can be placed
        /// again.</summary>
        internal static bool IsRemoval(PartEventType type)
            => type == PartEventType.Decoupled
               || type == PartEventType.Destroyed
               || type == PartEventType.ParachuteDestroyed;

        /// <summary>
        /// Pure: an event at the recording's start that does nothing on a part whose ghost part
        /// does not exist, exactly as it does nothing to be seen or heard on a hidden one: it only
        /// writes into that part's own ghost info (a pose, a panel, an engine at zero). An engine
        /// or RCS level is NOT here: their sound plays from the camera pivot, not from the
        /// hidden part.
        /// </summary>
        internal static bool IsInertOnAGonePart(PartEventType type)
        {
            switch (type)
            {
                case PartEventType.Decoupled:
                case PartEventType.Destroyed:
                case PartEventType.ParachuteDestroyed:
                case PartEventType.ShroudJettisoned:
                case PartEventType.FairingJettisoned:
                case PartEventType.EngineShutdown:
                case PartEventType.DeployableExtended:
                case PartEventType.DeployableRetracted:
                case PartEventType.DeployableBroken:
                case PartEventType.GearDeployed:
                case PartEventType.GearRetracted:
                case PartEventType.CargoBayOpened:
                case PartEventType.CargoBayClosed:
                    return true;
                default:
                    return false;
            }
        }

        private static HashSet<uint> CollectGonePids(
            List<PartEvent> events, int startEvents, Dictionary<uint, List<uint>> tree)
        {
            var gone = new HashSet<uint>();
            var stack = new Stack<uint>();
            for (int e = 0; e < startEvents; e++)
            {
                PartEvent evt = events[e];
                if (!IsRemoval(evt.eventType) || evt.partPersistentId == 0u) continue;
                // A decouple takes the subtree along; a destroyed part only itself.
                if (evt.eventType != PartEventType.Decoupled)
                {
                    gone.Add(evt.partPersistentId);
                    continue;
                }
                var visited = new HashSet<uint>();
                stack.Push(evt.partPersistentId);
                while (stack.Count > 0)
                {
                    uint pid = stack.Pop();
                    if (!visited.Add(pid)) continue;
                    gone.Add(pid);
                    if (!tree.TryGetValue(pid, out List<uint> children)) continue;
                    for (int c = 0; c < children.Count; c++)
                        stack.Push(children[c]);
                }
            }
            return gone;
        }

        // The pids an event can still reach: any event after the start (an EVA kerbal placing the
        // part back, a second break), or one at the start that is not inert on a gone part.
        private static HashSet<uint> CollectTouchedPids(List<PartEvent> events, int startEvents)
        {
            var touched = new HashSet<uint>();
            for (int e = 0; e < events.Count; e++)
                if (e >= startEvents || !IsInertOnAGonePart(events[e].eventType))
                    touched.Add(events[e].partPersistentId);
            return touched;
        }

        private static bool HasEngineEvent(List<PartEvent> events)
        {
            for (int e = 0; e < events.Count; e++)
            {
                PartEventType type = events[e].eventType;
                if (type == PartEventType.EngineIgnited || type == PartEventType.EngineThrottle
                    || type == PartEventType.EngineShutdown)
                    return true;
            }
            return false;
        }

        // A built part reads the servo it rides from its ancestors, so an ancestor of a part that
        // is built is built too (a destroyed servo whose arm stayed on the ship).
        private static void KeepAncestorsOfBuiltParts(ConfigNode[] partNodes, bool[] skip)
        {
            for (int i = 0; i < partNodes.Length; i++)
            {
                if (skip[i]) continue;
                int at = i;
                for (int steps = 0; steps < partNodes.Length; steps++)
                {
                    if (!int.TryParse(partNodes[at].GetValue("parent"), NumberStyles.Integer,
                            CultureInfo.InvariantCulture, out int parent)
                        || parent < 0 || parent >= partNodes.Length || parent == at)
                        break;
                    skip[parent] = false;
                    at = parent;
                }
            }
        }

        private static uint ReadUInt(ConfigNode node, string key)
        {
            uint.TryParse(node?.GetValue(key), NumberStyles.Integer, CultureInfo.InvariantCulture, out uint value);
            return value;
        }

        /// <summary>The one line a build with parts gone at its start writes.</summary>
        internal static string FormatLine(Plan plan, int parts, string vesselName, string recordingId)
            => string.Format(CultureInfo.InvariantCulture,
                "Parts gone at start: skipped={0} keptGone={1} parts={2} reason={3} vessel='{4}' rec={5}",
                plan.skipped, plan.keptGone, parts, plan.reason ?? "none", vesselName ?? "unknown",
                recordingId ?? "(none)");
    }
}
