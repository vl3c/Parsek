using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using Parsek.TestCommands;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Live check of the chain-promotion converter seed (todo
    /// TAIL-TRIM-UNWITNESSED-RESOURCE-CHANGES, promotion residue). A recording started as a
    /// promotion into a fresh branch skips the full seed set; it must still record a
    /// <see cref="PartEventType.ConverterActivated"/> for every converter already running,
    /// or the tail-trim witness never sees the converter. The xUnit cells cover the gate and
    /// the emitter over hand-built tracking sets; this cell runs the real promotion branch of
    /// <see cref="FlightRecorder.ResetPartEventTrackingState"/> over the live active vessel,
    /// so the converter detection reads real stock <c>BaseConverter</c> modules. It uses a
    /// transient recorder and in-memory trees only; nothing reaches the store or the save.
    /// </summary>
    public class PromotionConverterSeedInGameTest
    {
        private const string Tag = "TestRunner";

        [InGameTest(Category = "PromotionConverterSeed", Scene = GameScenes.FLIGHT,
            Description = "A promotion into a fresh branch seeds ConverterActivated for each running converter; a recording that already has a converter edge, or whose start snapshot already shows the vessel as it is, gets no other seed")]
        public void PromotionSeedsRunningConverters()
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null || v.parts == null)
            {
                InGameAssert.Skip("needs an active vessel");
                return;
            }

            var runningPids = new HashSet<uint>();
            for (int i = 0; i < v.parts.Count; i++)
            {
                Part p = v.parts[i];
                if (p != null && FlightRecorder.IsAnyConverterActiveOnPart(p))
                    runningPids.Add(p.persistentId);
            }
            if (runningPids.Count == 0)
            {
                InGameAssert.Skip("needs a running converter on the active vessel (the MINE-15 lane starts the rover's drills and ISRU first)");
                return;
            }

            // Fresh branch: an empty active recording, the shape CreateSplitBranch and the
            // switch-segment bind hand the recorder.
            var fresh = BuildRecorder("promo-seed-fresh", null);
            fresh.ResetPartEventTrackingState(v, emitSeedEvents: false);
            var seeded = new HashSet<uint>();
            int nonConverterSeeds = 0;
            for (int i = 0; i < fresh.PartEvents.Count; i++)
            {
                PartEvent e = fresh.PartEvents[i];
                if (e.eventType == PartEventType.ConverterActivated)
                {
                    seeded.Add(e.partPersistentId);
                    InGameAssert.IsTrue(e.value > 0f, "the seed of " + e.partName + " does not say which converters run");
                }
                else if (e.eventType != PartEventType.EngineIgnited
                    && e.eventType != PartEventType.EngineShutdown)
                    nonConverterSeeds++;
            }
            InGameAssert.AreEqual(runningPids.Count, seeded.Count,
                "every running converter part should get one ConverterActivated seed on a fresh promotion");
            foreach (uint pid in runningPids)
                InGameAssert.IsTrue(seeded.Contains(pid),
                    "running converter part pid=" + pid + " has no ConverterActivated seed");
            InGameAssert.AreEqual(0, nonConverterSeeds,
                "a promotion must not emit the non-engine, non-converter seeds (bug A / #263)");

            // A recording whose start ghost snapshot shows the vessel exactly as it is now (a
            // split child, an unchanged F9 resume): the live readers and the snapshot reader must
            // agree on every part, so the part state reconcile writes nothing.
            var snapshotted = BuildRecorder("promo-seed-snapshot", null);
            ConfigNode startSnapshot = FlightRecorder.TryBackupSnapshot(v);
            InGameAssert.IsNotNull(startSnapshot, "the vessel must back up to a snapshot");
            snapshotted.ActiveTree.Recordings["promo-seed-snapshot"].GhostVisualSnapshot = startSnapshot;
            snapshotted.ResetPartEventTrackingState(v, emitSeedEvents: false);
            for (int i = 0; i < snapshotted.PartEvents.Count; i++)
            {
                PartEvent e = snapshotted.PartEvents[i];
                InGameAssert.IsFalse(PartStateSeeder.IsPromotionStateEvent(e.eventType),
                    "an unchanged vessel got a part state event: " + e.eventType + " part='"
                    + e.partName + "' midx=" + e.moduleIndex.ToString(CultureInfo.InvariantCulture));
            }

            // A recording that already carries a converter edge keeps its own state.
            var edged = BuildRecorder("promo-seed-edged", new PartEvent
            {
                ut = Planetarium.GetUniversalTime() - 1.0,
                partPersistentId = FirstOf(runningPids),
                eventType = PartEventType.ConverterDeactivated,
                partName = "edge"
            });
            edged.ResetPartEventTrackingState(v, emitSeedEvents: false);
            int edgedSeeds = 0;
            for (int i = 0; i < edged.PartEvents.Count; i++)
                if (edged.PartEvents[i].eventType == PartEventType.ConverterActivated)
                    edgedSeeds++;
            InGameAssert.AreEqual(0, edgedSeeds,
                "a recording that already has a converter edge must get no converter seeds");

            int switched = CheckAnotherConverterSwitched(v);

            ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                "PromotionSeedsRunningConverters: vessel='{0}' runningConverterParts={1} freshSeeds={2} edgedSeeds={3} switched={4}",
                v.vesselName, runningPids.Count, seeded.Count, edgedSeeds, switched));
        }

        /// <summary>
        /// On one running part with a converter at rest: the poll writes nothing while nothing changes, one
        /// ConvertersChanged when the other one goes on, and one when it goes off again. The switch is
        /// turned within one frame, so nothing is converted by it.
        /// </summary>
        private static int CheckAnotherConverterSwitched(Vessel v)
        {
            Part part = null;
            BaseConverter atRest = null;
            for (int i = 0; i < v.parts.Count && atRest == null; i++)
            {
                part = v.parts[i];
                if (!FlightRecorder.IsAnyConverterActiveOnPart(part)) continue;
                for (int m = 0; m < part.Modules.Count; m++)
                    if (part.Modules[m] is BaseConverter c && !c.IsActivated) atRest = c;
            }
            InGameAssert.IsNotNull(atRest, "needs a running part with another converter at rest (the rover's ISRU)");

            var sink = new PartParityPollSink();
            var running = new HashSet<uint>();
            var known = new Dictionary<uint, int>();
            double ut = Planetarium.GetUniversalTime();
            PartStatePoller.PollConverters(v, running, known, ut, sink);
            sink.Events.Clear();
            PartStatePoller.PollConverters(v, running, known, ut, sink);
            InGameAssert.AreEqual(0, sink.Events.Count, "nothing changed, so the poll writes nothing");
            int before = known[part.persistentId];
            try
            {
                atRest.IsActivated = true;
                PartStatePoller.PollConverters(v, running, known, ut, sink);
            }
            finally
            {
                atRest.IsActivated = false;
            }
            PartStatePoller.PollConverters(v, running, known, ut, sink);
            InGameAssert.AreEqual(2, sink.Events.Count, "one event for each switch of the other converter");
            for (int i = 0; i < 2; i++)
            {
                InGameAssert.IsTrue(sink.Events[i].eventType == PartEventType.ConvertersChanged
                    && sink.Events[i].partPersistentId == part.persistentId, "event " + i + " is " + sink.Events[i].eventType);
            }
            InGameAssert.IsTrue((int)sink.Events[0].value > before && (int)sink.Events[1].value == before,
                "the events say which converters run");
            return sink.Events.Count;
        }

        [InGameTest(Category = "PromotionConverterSeed", Scene = GameScenes.FLIGHT,
            Description = "A drill that finds too little ore and a converter on an overheated core stop themselves, and the recorder's events say so; a stop pressed by the player is the player's")]
        public IEnumerator AConverterThatStopsItself_IsToldFromAPlayersStop()
        {
            Vessel v = FlightGlobals.ActiveVessel;
            ModuleResourceHarvester drill = null;
            if (v != null)
                foreach (ModuleResourceHarvester h in v.FindPartModulesImplementing<ModuleResourceHarvester>())
                    if (h.IsActivated) drill = h;
            if (drill == null)
            {
                InGameAssert.Skip("needs a running drill on the active vessel (the MINE-15 lane starts the rover's)");
                yield break;
            }

            var sink = new PartParityPollSink();
            var active = new HashSet<uint>();
            var known = new Dictionary<uint, int>();
            Func<PartEvent> next = () =>
            {
                sink.Events.Clear();
                PartStatePoller.PollConverters(v, active, known, Planetarium.GetUniversalTime(), sink);
                List<PartEvent> own = sink.Events.FindAll(e => e.partPersistentId == drill.part.persistentId);
                InGameAssert.AreEqual(1, own.Count, "one converter event of the drill's part");
                return own[0];
            };
            PartStatePoller.PollConverters(v, active, known, Planetarium.GetUniversalTime(), sink);

            // Stock's own check, in the drill's own step: no ground is this rich.
            float threshold = drill.HarvestThreshold;
            try
            {
                drill.HarvestThreshold = 1000f;
                for (int i = 0; i < 20 && drill.IsActivated; i++) yield return new WaitForFixedUpdate();
            }
            finally
            {
                drill.HarvestThreshold = threshold;
            }
            InGameAssert.IsFalse(drill.IsActivated, "the drill did not stop with too little ore");
            float outOfOre = next().value;
            InGameAssert.IsTrue(outOfOre < 0f, "a drill that ran out of ore reads as stopped by the player");

            drill.StartResourceConverter();
            InGameAssert.IsTrue(next().value >= 0f, "the player's start reads as the drill's own");
            for (int i = 0; i < 3; i++) yield return new WaitForFixedUpdate();
            InGameAssert.IsTrue(drill.IsActivated, "the drill runs again");
            drill.StopResourceConverter();
            InGameAssert.IsTrue(next().value >= 0f, "the player's stop reads as the drill's own");
            drill.StartResourceConverter();
            next();
            for (int i = 0; i < 3; i++) yield return new WaitForFixedUpdate();

            // The heat core stops only the converters that do not watch their own heat.
            ModuleCoreHeat core = drill.part.FindModuleImplementing<ModuleCoreHeat>();
            InGameAssert.IsNotNull(core, "the drill has a heat core");
            bool watches = drill.AutoShutdown;
            double limit = core.CoreShutdownTemp;
            try
            {
                drill.AutoShutdown = false;
                core.CoreShutdownTemp = -1.0;
                for (int i = 0; i < 20 && drill.IsActivated; i++) yield return new WaitForFixedUpdate();
            }
            finally
            {
                drill.AutoShutdown = watches;
                core.CoreShutdownTemp = limit;
            }
            InGameAssert.IsFalse(drill.IsActivated, "the hot core did not stop the drill");
            float tooHot = next().value;
            InGameAssert.IsTrue(tooHot < 0f, "a drill stopped by its hot core reads as stopped by the player");
            drill.StartResourceConverter();

            ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                "AConverterThatStopsItself: part='{0}' outOfOre={1} tooHot={2}", drill.part.partInfo.name, outOfOre, tooHot));
        }

        private static FlightRecorder BuildRecorder(string recId, PartEvent? priorEvent)
        {
            var rec = new Recording { RecordingId = recId, VesselName = "promotion seed probe" };
            if (priorEvent.HasValue)
                rec.PartEvents.Add(priorEvent.Value);
            var tree = new RecordingTree { Id = recId + "-tree", TreeName = "promotion seed probe", ActiveRecordingId = recId };
            tree.Recordings[recId] = rec;
            return new FlightRecorder { ActiveTree = tree };
        }

        private static uint FirstOf(HashSet<uint> set)
        {
            foreach (uint pid in set)
                return pid;
            return 0;
        }
    }
}
