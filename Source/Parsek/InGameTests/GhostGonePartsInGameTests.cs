using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// A ghost built without the parts its recording lost before its first instant looks exactly
    /// like the whole build after the start seeds hid them (todo GHOST-BUILD-GONE-PARTS). The
    /// xUnit sweep (GhostGonePartsTests) proves which parts may be left out over every fixture
    /// recording; this cell builds real prefab meshes both ways, which no headless test can.
    /// </summary>
    public class GhostGonePartsInGameTests
    {
        private readonly InGameTestRunner runner;
        public GhostGonePartsInGameTests(InGameTestRunner runner) { this.runner = runner; }

        private const int MaxCommittedRecordings = 4;
        private const float PivotToleranceMeters = 0.001f;

        // Root pod with a chute on top; under it a decoupler, a tank and an engine, dropped.
        private static readonly string[] ShipParts =
            { "mk1pod.v2", "parachuteSingle", "Decoupler.1", "fuelTank", "liquidEngine2.v2" };
        private static readonly string[] ShipPositions =
            { "0,0,0", "0,0.8,0", "0,-0.6,0", "0,-1.6,0", "0,-3,0" };
        private static readonly int[] ShipParents = { 0, 0, 0, 2, 3 };
        private const uint FirstPid = 100000u;

        [InGameTest(Category = "GhostVisuals", Scene = GameScenes.FLIGHT,
            Description = "A ghost built without the parts its recording lost before its start draws the same parts, "
                + "renderers and camera pivot as the whole build after the start events")]
        public void GhostWithoutItsGonePartsLooksLikeTheWholeBuild()
        {
            foreach (string name in ShipParts)
                if (PartLoader.getPartInfoByName(name) == null)
                {
                    InGameAssert.Skip($"stock part '{name}' is not installed");
                    return;
                }

            var recordings = new List<Recording> { BuildShip() };
            recordings.AddRange(EffectiveState.ComputeERS()
                .Where(r => Plan(r).skipped > 0).Take(MaxCommittedRecordings));

            int leftOut = 0;
            for (int i = 0; i < recordings.Count; i++)
            {
                Recording rec = recordings[i];
                GhostPlaybackState whole = Build(rec, i, false, out int wholeParts);
                GhostPlaybackState reduced = Build(rec, i, true, out int reducedParts);
                string id = $"'{rec.VesselName}' ({rec.RecordingId})";
                InGameAssert.IsTrue(whole != null && reduced != null, $"{id} should build both ways");
                InGameAssert.IsTrue(reducedParts < wholeParts,
                    $"{id} should build fewer parts: {reducedParts} of {wholeParts}");
                leftOut += wholeParts - reducedParts;
                InGameAssert.AreEqual(Drawn(whole), Drawn(reduced), $"{id} draws different parts");
                float pivotOff = (whole.cameraPivot.localPosition - reduced.cameraPivot.localPosition).magnitude;
                InGameAssert.IsTrue(pivotOff <= PivotToleranceMeters, $"{id} camera pivot is off by {pivotOff} m");
            }
            ParsekLog.Info("InGameTest", string.Format(CultureInfo.InvariantCulture,
                "GhostGoneParts: compared={0} committed={1} partsLeftOut={2}",
                recordings.Count, recordings.Count - 1, leftOut));
        }

        private static GhostGoneParts.Plan Plan(Recording rec)
        {
            ConfigNode snapshot = GhostVisualBuilder.GetGhostSnapshot(rec);
            return GhostVisualBuilder.ResolvePartsGoneAtStart(rec, snapshot, snapshot?.GetNodes("PART"));
        }

        private static Recording BuildShip()
        {
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("name", "ParsekTest_GoneParts");
            for (int i = 0; i < ShipParts.Length; i++)
            {
                ConfigNode part = snapshot.AddNode("PART");
                part.AddValue("name", ShipParts[i]);
                part.AddValue("persistentId", (FirstPid + (uint)i).ToString(CultureInfo.InvariantCulture));
                part.AddValue("parent", ShipParents[i].ToString(CultureInfo.InvariantCulture));
                part.AddValue("position", ShipPositions[i]);
                part.AddValue("rotation", "0,0,0,1");
            }
            double t0 = Planetarium.GetUniversalTime();
            var rec = new Recording
            {
                RecordingId = "parsektest-gone-parts",
                VesselName = "ParsekTest_GoneParts",
                ExplicitStartUT = t0,
                ExplicitEndUT = t0 + 100.0,
                GhostVisualSnapshot = snapshot,
            };
            // The order a cut piece carries: the permanent seeds, then the state seeds.
            rec.PartEvents.Add(Event(t0, 4, PartEventType.ShroudJettisoned));
            rec.PartEvents.Add(Event(t0, 2, PartEventType.Decoupled));
            rec.PartEvents.Add(Event(t0, 4, PartEventType.EngineShutdown));
            return rec;
        }

        private static PartEvent Event(double ut, int part, PartEventType type)
            => new PartEvent
            {
                ut = ut, partPersistentId = FirstPid + (uint)part, eventType = type, partName = ShipParts[part],
            };

        /// <summary>The engine's own spawn steps: build, ghost info, events up to the start.</summary>
        private GhostPlaybackState Build(Recording rec, int index, bool skipGone, out int builtParts)
        {
            builtParts = 0;
            ConfigNode snapshot = GhostVisualBuilder.GetGhostSnapshot(rec);
            PendingGhostVisualBuild build = GhostVisualBuilder.TryBeginTimelineGhostBuild(
                rec, snapshot, $"ParsekTest_Gone_{index}_{skipGone}", HeaviestSpawnBuildType.RecordingStartSnapshot,
                skipPartsGoneAtStart: skipGone);
            if (build == null) return null;
            runner.TrackForCleanup(build.root);
            GhostVisualBuilder.AdvanceTimelineGhostBuild(build, long.MaxValue);
            GhostBuildResult result = GhostVisualBuilder.CompleteTimelineGhostBuild(build, rec);
            if (result?.root == null) return null;

            var pivot = new GameObject("cameraPivot");
            pivot.transform.SetParent(result.root.transform, false);
            var state = new GhostPlaybackState
            {
                vesselName = rec.VesselName,
                ghost = result.root,
                cameraPivot = pivot.transform,
                partTree = GhostVisualBuilder.BuildPartSubtreeMap(snapshot),
                logicalPartIds = GhostVisualBuilder.BuildSnapshotPartIdSet(snapshot),
            };
            builtParts = PartChildren(state).Count();
            GhostPlaybackLogic.PopulateGhostInfoDictionaries(state, result, rec);
            GhostPlaybackLogic.ApplyPartEvents(index, rec, rec.StartUT, state, allowTransientEffects: false);
            GhostPlaybackLogic.RecalculateCameraPivot(state);
            return state;
        }

        private static IEnumerable<Transform> PartChildren(GhostPlaybackState state)
            => GhostVisualBuilder.GetGhostPartContainer(state.ghost.transform).Cast<Transform>()
                .Where(t => t.name.StartsWith("ghost_part_", System.StringComparison.Ordinal));

        // Every drawn part with its place and how many of its renderers draw.
        private static string Drawn(GhostPlaybackState state)
            => string.Join(";", PartChildren(state).Where(t => t.gameObject.activeInHierarchy)
                .Select(t => string.Format(CultureInfo.InvariantCulture, "{0}@{1:F3},{2:F3},{3:F3}x{4}", t.name,
                    t.localPosition.x, t.localPosition.y, t.localPosition.z,
                    t.GetComponentsInChildren<Renderer>(false).Count(r => r.enabled)))
                .OrderBy(s => s, System.StringComparer.Ordinal).ToArray());
    }
}
