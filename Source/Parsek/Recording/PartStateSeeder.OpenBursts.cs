using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // Promotion reconcile: momentary-input bursts a resumed recording left open.
    internal static partial class PartStateSeeder
    {
        /// <summary>
        /// Emits the stop of every jetpack or RCS burst the resumed recording left open that the
        /// live vessel is not firing now. Both are held input, which no save carries: a quicksave
        /// taken mid-burst holds the start with no stop, and after the load nothing fires, so the
        /// new recorder starts with empty thrust sets and no poll would ever write the stop (the
        /// ghost's plume would run until the next burst of that part ended). A recording committed
        /// with a burst open and resumed later has the same hole, across the gap.
        ///
        /// Open is the part's (RCS: the module's) last thrust edge in UT order: a jetpack
        /// <c>EvaJetpackThrustStarted</c>, an <c>RCSActivated</c>, or an <c>RCSThrottle</c> with
        /// power. A module in <paramref name="liveFiringRcsKeys"/> keeps its burst: it is still
        /// firing, and the recorder that seeded it writes its stop. A jetpack's thrust is never
        /// seeded (<see cref="SeedEvaState"/>), so an open jetpack burst always closes.
        ///
        /// Engines, robotics, lights, converters and deployables are not closed: a save carries
        /// their state, so an interval open at the cut genuinely runs on past the load.
        ///
        /// Each stop is stamped at <paramref name="stopUT"/>
        /// (<see cref="ResolveOpenBurstStopUT"/>), never before its own start.
        /// </summary>
        /// <param name="recordedEvents">The resumed recording's own events (may be null).</param>
        internal static int EmitOpenBurstStops(
            List<PartEvent> recordedEvents,
            HashSet<ulong> liveFiringRcsKeys,
            HashSet<uint> liveThrustingJetpackParts,
            List<PartEvent> events,
            double stopUT,
            string logTag)
        {
            if (recordedEvents == null || recordedEvents.Count == 0 || events == null)
                return 0;

            // Last thrust edge per jetpack pid and per RCS module key, in first-seen order so
            // the emitted stops are deterministic.
            var lastJetpack = new Dictionary<uint, PartEvent>();
            var jetpackOrder = new List<uint>();
            var lastRcs = new Dictionary<ulong, PartEvent>();
            var rcsOrder = new List<ulong>();
            List<PartEvent> ordered = FlightRecorder.StableSortPartEventsByUT(recordedEvents);
            for (int i = 0; i < ordered.Count; i++)
            {
                PartEvent evt = ordered[i];
                switch (evt.eventType)
                {
                    case PartEventType.EvaJetpackThrustStarted:
                    case PartEventType.EvaJetpackThrustStopped:
                        if (!lastJetpack.ContainsKey(evt.partPersistentId))
                            jetpackOrder.Add(evt.partPersistentId);
                        lastJetpack[evt.partPersistentId] = evt;
                        break;
                    case PartEventType.RCSActivated:
                    case PartEventType.RCSThrottle:
                    case PartEventType.RCSStopped:
                        ulong key = FlightRecorder.EncodeEngineKey(evt.partPersistentId, evt.moduleIndex);
                        if (!lastRcs.ContainsKey(key))
                            rcsOrder.Add(key);
                        lastRcs[key] = evt;
                        break;
                }
            }

            int emitted = 0;
            int stillFiring = 0;
            for (int i = 0; i < jetpackOrder.Count; i++)
            {
                PartEvent last = lastJetpack[jetpackOrder[i]];
                if (last.eventType != PartEventType.EvaJetpackThrustStarted)
                    continue;
                if (liveThrustingJetpackParts != null
                    && liveThrustingJetpackParts.Contains(last.partPersistentId))
                {
                    stillFiring++;
                    continue;
                }
                Emit(last, PartEventType.EvaJetpackThrustStopped);
            }
            for (int i = 0; i < rcsOrder.Count; i++)
            {
                PartEvent last = lastRcs[rcsOrder[i]];
                bool open = last.eventType == PartEventType.RCSActivated
                    || (last.eventType == PartEventType.RCSThrottle && last.value > 0f);
                if (!open)
                    continue;
                if (liveFiringRcsKeys != null && liveFiringRcsKeys.Contains(rcsOrder[i]))
                {
                    stillFiring++;
                    continue;
                }
                Emit(last, PartEventType.RCSStopped);
            }

            if (emitted > 0 || stillFiring > 0)
            {
                ParsekLog.Info(logTag,
                    $"Open burst reconcile: closed={emitted} stillFiring={stillFiring} " +
                    $"jetpackParts={jetpackOrder.Count} rcsModules={rcsOrder.Count} " +
                    $"stopUT={stopUT.ToString("F2", CultureInfo.InvariantCulture)}");
            }
            return emitted;

            void Emit(PartEvent open, PartEventType stopType)
            {
                double ut = stopUT < open.ut ? open.ut : stopUT;
                events.Add(new PartEvent
                {
                    ut = ut,
                    partPersistentId = open.partPersistentId,
                    eventType = stopType,
                    partName = open.partName ?? "unknown",
                    value = 0f,
                    moduleIndex = open.moduleIndex
                });
                emitted++;
                ParsekLog.Verbose(logTag,
                    $"Seed event: {stopType} pid={open.partPersistentId} midx={open.moduleIndex} " +
                    $"part='{open.partName ?? "unknown"}' " +
                    $"openedUT={open.ut.ToString("F2", CultureInfo.InvariantCulture)} " +
                    $"ut={ut.ToString("F2", CultureInfo.InvariantCulture)} (open burst closed at resume)");
            }
        }

        /// <summary>
        /// The UT an open burst's stop is stamped at when its recording resumes: the quickload
        /// resume UT when this start ran the quickload resume prep, trimmed or not (the burst
        /// ended at the load, which is the quicksave's moment), else the recording's own end
        /// when that lies before now (a committed recording resumed later: no plume across the
        /// gap), else now.
        /// </summary>
        internal static double ResolveOpenBurstStopUT(
            double quickloadCutUT, double recordingEndUT, double currentUT)
        {
            if (!double.IsNaN(quickloadCutUT) && !double.IsInfinity(quickloadCutUT))
                return quickloadCutUT;
            if (!double.IsNaN(recordingEndUT) && !double.IsInfinity(recordingEndUT)
                && recordingEndUT < currentUT)
                return recordingEndUT;
            return currentUT;
        }
    }
}
