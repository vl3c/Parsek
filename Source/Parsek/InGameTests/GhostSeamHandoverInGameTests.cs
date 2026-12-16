using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The seam hand-over (todo SEAM-GHOST-HANDOVER) on real meshes. Two engines play the same two
    /// chain pieces over their seam: one hands the built ghost on, the other builds the second
    /// piece as every seam did before. What each shows afterwards must be the same: parts and
    /// hidden meshes, transforms and poses, material colours (nozzle and heat glow), lamps,
    /// particle emission, sounds, and every number the ghost state and its part infos hold
    /// (<see cref="GhostLookComparer"/>). A model of the rules cannot see state nobody thought of;
    /// this compares what is there.
    /// </summary>
    public sealed class GhostSeamHandoverInGameTests
    {
        private const uint PidBase = 100000;
        private const uint PidStep = 1111;
        private const int MaxReportedDifferences = 25;
        // The save cell ends inside the command seam's cap for one batch (540 s).
        private const float SaveCellSeconds = 450f;

        #region Cells

        [InGameTest(Category = "GhostSeamHandover", Scene = GameScenes.FLIGHT,
            Description = "A handed-over ghost whose next piece carries the flight on (engines, lamps, panels, gear, RCS, a dropped stage) looks exactly like one built for that piece")]
        public IEnumerator HandedOver_FlightGoesOn_MatchesAFreshBuild()
            => RunSynthetic(successorGoesOn: true);

        [InGameTest(Category = "GhostSeamHandover", Scene = GameScenes.FLIGHT,
            Description = "A handed-over ghost whose next piece starts with everything off and stowed keeps nothing of the piece before")]
        public IEnumerator HandedOver_EverythingOff_MatchesAFreshBuild()
            => RunSynthetic(successorGoesOn: false);

        private static IEnumerator RunSynthetic(bool successorGoesOn)
        {
            if (!TryMakePieces(successorGoesOn, out Recording a, out Recording b, out string parts))
            {
                InGameAssert.Skip("fewer than 6 of the stock parts of the test ship are loaded: " + parts);
                yield break;
            }
            var result = new PairResult();
            IEnumerator run = ComparePair(a, b, result);
            while (run.MoveNext()) yield return run.Current;
            ParsekLog.Info("TestRunner", "GhostSeamHandover: synthetic goesOn=" + successorGoesOn
                + " parts=" + parts + " handedOver=" + result.handedOver + " differences=" + result.differences.Count
                + " ownedAssets=" + result.assetsAtSeam + "->" + result.assetsAfterSeam + " freed=" + result.assetsChecked);
            InGameAssert.IsTrue(result.drawn, "the first piece's ghost was never built");
            InGameAssert.IsTrue(result.handedOver, "the seam built a new ghost instead of handing the old one on");
            AssertSame(result, "synthetic pair");
            InGameAssert.AreEqual(0, result.blinks, "the handed-over ghost was switched off at the seam");
            InGameAssert.IsTrue(result.samePivot, "the camera pivot is another object after the seam");
            InGameAssert.IsLessThan(result.pivotMoved, 0.02,
                "the camera pivot moved " + result.pivotMoved.ToString("F3", CultureInfo.InvariantCulture) + " m at the seam");
        }

        [InGameTest(Category = "GhostSeamHandover", Scene = GameScenes.FLIGHT,
            Description = "A transfer that fails halfway ends in one built ghost: none lost, none drawn twice")]
        public IEnumerator FailureHalfway_BuildsTheNextGhost_AndFreesTheOldOne()
        {
            if (!TryMakePieces(true, out Recording a, out Recording b, out string parts))
            {
                InGameAssert.Skip("fewer than 6 of the stock parts of the test ship are loaded: " + parts);
                yield break;
            }
            var rig = new Rig(a, b, handOver: true);
            try
            {
                for (int i = 0; i < Rig.MaxBuildFrames && !rig.FirstIsBuilt; i++)
                {
                    rig.Frame(a.EndUT - 1.0);
                    yield return null;
                }
                GameObject old = rig.First?.ghost;
                InGameAssert.IsTrue(old != null, "the first piece's ghost was never built");
                rig.Engine.ReplayHandedOverGhostOverrideForTesting = (i, t, s, ut) =>
                    throw new InvalidOperationException("test: failure halfway");
                rig.Frame(b.StartUT + 0.02);
                GameObject fresh = rig.Second?.ghost;
                yield return null;
                InGameAssert.IsTrue(fresh != null, "no ghost is drawn for the next piece");
                InGameAssert.IsTrue(fresh != null && fresh.activeInHierarchy, "the next piece's ghost is hidden");
                InGameAssert.IsTrue(old == null, "the old ghost is still there: the ship is drawn twice");
            }
            finally { rig.Dispose(); }
        }

        [InGameTest(Category = "GhostSeamHandover", Scene = GameScenes.FLIGHT,
            Description = "Every seam of the loaded save that hands its ghost over: the ghost matches a fresh build of the next piece")]
        public IEnumerator EveryQualifyingSeamOfThisSave_MatchesAFreshBuild()
        {
            ParsekFlight flight = ParsekFlight.Instance;
            IReadOnlyList<Recording> committed = RecordingStore.CommittedRecordings;
            if (flight == null || committed == null)
            {
                InGameAssert.Skip("needs a FLIGHT scene with a ParsekFlight instance");
                yield break;
            }
            flight.PlaybackHost.CompareSeamSnapshotsAhead(committed, RecordingStore.StateVersion);
            var pairs = new List<KeyValuePair<Recording, Recording>>();
            int refused = 0;
            for (int i = 0; i < committed.Count; i++)
            {
                GhostSeamPair pair = flight.PlaybackHost.ResolveSeamHandoverPair(i);
                if (pair.refusal == GhostSeamRefusal.None)
                    pairs.Add(new KeyValuePair<Recording, Recording>(committed[pair.predecessorIndex], committed[i]));
                else if (pair.refusal != GhostSeamRefusal.NoDirectPredecessor) refused++;
            }
            if (pairs.Count == 0)
            {
                InGameAssert.Skip("the loaded save has no chain seam whose two pieces share their launch snapshot");
                yield break;
            }

            int handed = 0, built = 0, notDrawn = 0, different = 0, notReached = 0;
            var firstDifferences = new List<string>();
            float startedAt = Time.realtimeSinceStartup;
            foreach (KeyValuePair<Recording, Recording> pair in pairs)
            {
                if (Time.realtimeSinceStartup - startedAt > SaveCellSeconds) { notReached++; continue; }
                var result = new PairResult();
                IEnumerator run = ComparePair(pair.Key, pair.Value, result);
                while (run.MoveNext()) yield return run.Current;
                if (!result.drawn) { notDrawn++; continue; }
                if (!result.handedOver) { built++; continue; }
                handed++;
                if (result.differences.Count == 0) continue;
                different++;
                string id = GhostPlaybackEngine.FormatRecordingIdShort(pair.Value.RecordingId);
                for (int d = 0; d < result.differences.Count && d < MaxReportedDifferences; d++)
                    ParsekLog.Info("TestRunner", "GhostSeamHandover difference rec=" + id + ": " + result.differences[d]);
                if (firstDifferences.Count < MaxReportedDifferences)
                    firstDifferences.Add(id + " (" + result.differences.Count + "): " + result.differences[0]);
            }
            ParsekLog.Info("TestRunner", "GhostSeamHandover: save pairs=" + pairs.Count + " handedOver=" + handed
                + " built=" + built + " notDrawn=" + notDrawn + " refused=" + refused + " notReached=" + notReached
                + " seconds=" + (Time.realtimeSinceStartup - startedAt).ToString("F0", CultureInfo.InvariantCulture)
                + " different=" + different);
            InGameAssert.IsTrue(handed > 0, "no qualifying seam of the save handed its ghost over");
            InGameAssert.AreEqual(0, different, different + " of " + handed
                + " handed-over ghosts differ from a fresh build:\n" + string.Join("\n", firstDifferences));
        }

        private static void AssertSame(PairResult result, string what)
        {
            if (result.differences.Count == 0) return;
            List<string> shown = result.differences.GetRange(0, Math.Min(MaxReportedDifferences, result.differences.Count));
            InGameAssert.Fail(what + ": the handed-over ghost differs from a fresh build in "
                + result.differences.Count + " place(s):\n" + string.Join("\n", shown));
        }

        #endregion

        #region The pair

        private sealed class PairResult
        {
            public bool drawn;
            public bool handedOver;
            public bool samePivot;
            public double pivotMoved;
            public int blinks;
            public int assetsAtSeam;
            public int assetsAfterSeam;
            public int assetsChecked;
            public readonly List<string> differences = new List<string>();
        }

        /// <summary>Both engines over one seam, compared in the frame after it and a second later.</summary>
        private static IEnumerator ComparePair(Recording a, Recording b, PairResult result)
        {
            double seam = PlaybackTrajectoryBoundsResolver.ResolveGhostActivationStartUT(b);
            double before = Math.Max(a.StartUT, seam - 1.0);
            double after = Math.Min(b.EndUT, seam + 1.0);
            double first = Math.Min(after, seam + 0.02);
            Rig handed = null, built = null;
            var owned = new List<UnityEngine.Object>();
            try
            {
                handed = new Rig(a, b, handOver: true);
                built = new Rig(a, b, handOver: false);
                for (int i = 0; i < Rig.MaxBuildFrames && !(handed.FirstIsBuilt && built.FirstIsBuilt); i++)
                {
                    handed.Frame(before);
                    built.Frame(before);
                    yield return null;
                }
                if (!handed.FirstIsBuilt || !built.FirstIsBuilt) yield break;
                result.drawn = true;
                double last = Math.Max(before, seam - 0.02);
                handed.Frame(last);
                built.Frame(last);
                yield return null;

                GameObject old = handed.First.ghost;
                Transform pivot = handed.First.cameraPivot;
                Vector3 pivotAt = pivot != null ? pivot.localPosition : Vector3.zero;
                SeamBlinkProbe probe = old.AddComponent<SeamBlinkProbe>();
                GhostAssetOwner owner = old.GetComponent<GhostAssetOwner>();
                CollectOwned(old, owned);
                result.assetsAtSeam = owned.Count;
                handed.Frame(first);
                built.Frame(first);
                result.handedOver = handed.Second != null && ReferenceEquals(handed.Second.ghost, old);
                if (!result.handedOver) yield break;
                result.samePivot = ReferenceEquals(handed.Second.cameraPivot, pivot);
                result.pivotMoved = pivot != null ? (pivot.localPosition - pivotAt).magnitude : 0.0;
                // An object destroyed this frame is still in the hierarchy until the next.
                yield return null;
                if (owner == null || !ReferenceEquals(old.GetComponent<GhostAssetOwner>(), owner))
                    result.differences.Add("the asset owner of the ghost root did not cross the seam with it");
                var ownedNow = new List<UnityEngine.Object>();
                CollectOwned(old, ownedNow);
                result.assetsAfterSeam = ownedNow.Count;
                owned.AddRange(ownedNow);
                GhostLookComparer.Compare(handed.Second, built.Second, "seam", result.differences);

                double middle = first + (after - first) * 0.5;
                handed.Frame(middle);
                built.Frame(middle);
                yield return null;
                handed.Frame(after);
                built.Frame(after);
                yield return null;
                GhostLookComparer.Compare(handed.Second, built.Second, "later", result.differences);
                result.blinks = probe != null ? probe.disabled : -1;
                // An asset freed while the ghost still owns it was freed by somebody else, and the
                // owner would free it a second time.
                ownedNow.Clear();
                CollectOwned(old, ownedNow);
                int gone = ownedNow.FindAll(asset => asset == null).Count;
                if (gone > 0)
                    result.differences.Add(gone + " of " + ownedNow.Count + " assets were freed while the ghost still owned them");
                owned.AddRange(ownedNow);
            }
            finally
            {
                handed?.Dispose();
                built?.Dispose();
            }
            // The ghost is gone: every copy it ever owned is freed, or went with smoke that lingers.
            yield return null;
            GhostAssetOwner[] living = UnityEngine.Object.FindObjectsOfType<GhostAssetOwner>();
            var leaked = new HashSet<UnityEngine.Object>();
            foreach (UnityEngine.Object asset in owned)
                if (asset != null && !Array.Exists(living, o => o.Holds(asset))) leaked.Add(asset);
            result.assetsChecked = new HashSet<UnityEngine.Object>(owned).Count;
            if (leaked.Count > 0)
                result.differences.Add(leaked.Count + " of " + result.assetsChecked
                    + " material, mesh and texture copies outlived the handed-over ghost with no owner");
        }

        private static void CollectOwned(GameObject root, List<UnityEngine.Object> into)
        {
            foreach (GhostAssetOwner owner in root.GetComponentsInChildren<GhostAssetOwner>(true))
                owner.CopyOwnedTo(into);
        }

        private sealed class SeamBlinkProbe : MonoBehaviour
        {
            public int disabled;
            public void OnDisable() { disabled++; }
        }

        /// <summary>One engine over the two pieces, with the ghost root held in one place.</summary>
        private sealed class Rig : IDisposable
        {
            public const int MaxBuildFrames = 240;
            public readonly GhostPlaybackEngine Engine;
            private readonly Recording a, b;
            private readonly IPlaybackTrajectory[] trajectories;
            private readonly double seam;

            public Rig(Recording a, Recording b, bool handOver)
            {
                this.a = a;
                this.b = b;
                trajectories = new IPlaybackTrajectory[] { a, b };
                seam = PlaybackTrajectoryBoundsResolver.ResolveGhostActivationStartUT(b);
                Engine = new GhostPlaybackEngine(new FixedPositioner()) { ResolveChainNextIndex = i => i == 0 ? 1 : -1 };
                if (handOver)
                    Engine.ResolveSeamHandoverPair = i => i == 1
                        ? new GhostSeamPair { predecessorIndex = 0, predecessorSnapshot = GhostVisualBuilder.GetGhostSnapshot(a) }
                        : GhostSeamPair.Refused(GhostSeamRefusal.NoDirectPredecessor);
            }

            public GhostPlaybackState First => Engine.ghostStates.TryGetValue(0, out GhostPlaybackState s) ? s : null;
            public GhostPlaybackState Second => Engine.ghostStates.TryGetValue(1, out GhostPlaybackState s) ? s : null;
            public bool FirstIsBuilt => First != null && First.ghost != null && First.ghost.activeSelf;

            public void Frame(double ut)
            {
                double chainEnd = Math.Max(a.EndUT, b.EndUT);
                var flags = new[]
                {
                    new TrajectoryPlaybackFlags
                    {
                        recordingId = a.RecordingId, isMidChain = true, chainEndUT = chainEnd,
                        vesselPersistentId = a.VesselPersistentId,
                    },
                    new TrajectoryPlaybackFlags
                    {
                        recordingId = b.RecordingId, chainEndUT = chainEnd,
                        vesselPersistentId = b.VesselPersistentId,
                        isChainSeamSuccessor = ut >= seam - 1e-6 && Engine.ghostStates.ContainsKey(0),
                    },
                };
                Engine.UpdatePlayback(trajectories, flags, new FrameContext
                {
                    currentUT = ut,
                    warpRate = 1f,
                    warpRateIndex = 0,
                    activeVesselPos = Vector3d.zero,
                    protectedIndex = -1,
                    protectedLoopCycleIndex = -1,
                    autoLoopIntervalSeconds = 120.0,
                });
            }

            public void Dispose()
            {
                Engine.DestroyAllGhosts();
                Engine.Dispose();
            }
        }

        private sealed class FixedPositioner : IGhostPositioner
        {
            private static void Place(GhostPlaybackState state)
            {
                if (state?.ghost == null) return;
                Vessel active = FlightGlobals.ActiveVessel;
                Vector3 at = active != null
                    ? active.transform.position + (Vector3)FlightGlobals.getUpAxis() * 400f : Vector3.zero;
                state.ghost.transform.position = at;
                state.ghost.transform.rotation = Quaternion.identity;
                string body = active != null && active.mainBody != null ? active.mainBody.name : "Kerbin";
                state.SetInterpolated(new InterpolationResult(
                    Vector3.zero, body, active != null ? active.altitude + 400.0 : 400.0));
            }

            public void InterpolateAndPosition(int index, IPlaybackTrajectory traj,
                GhostPlaybackState state, double ut, bool suppressFx) => Place(state);

            public void InterpolateAndPositionRelative(int index, IPlaybackTrajectory traj,
                GhostPlaybackState state, double ut, bool suppressFx,
                RelativeSectionPlaybackTarget target) => Place(state);

            public bool TryPositionFromBodyFixedPrimary(int index, IPlaybackTrajectory traj,
                GhostPlaybackState state, double playbackUT, RelativeSectionPlaybackTarget target,
                out double bracketBeforeUT, out double bracketAfterUT)
            {
                bracketBeforeUT = double.NaN;
                bracketAfterUT = double.NaN;
                Place(state);
                return true;
            }

            public void PositionAtPoint(int index, IPlaybackTrajectory traj,
                GhostPlaybackState state, TrajectoryPoint point) => Place(state);

            public void PositionAtSurface(int index, IPlaybackTrajectory traj,
                GhostPlaybackState state) => Place(state);

            public void PositionFromOrbit(int index, IPlaybackTrajectory traj,
                GhostPlaybackState state, double ut) => Place(state);

            public void PositionLoop(int index, IPlaybackTrajectory traj,
                GhostPlaybackState state, double ut, bool suppressFx) => Place(state);

            public bool TryResolveExplosionAnchorPosition(int index,
                IPlaybackTrajectory traj, GhostPlaybackState state, out Vector3 worldPosition)
            {
                worldPosition = Vector3.zero;
                return false;
            }

            public ZoneRenderingResult ApplyZoneRendering(int index, GhostPlaybackState state,
                IPlaybackTrajectory traj, double distance, double playbackUT, int protectedIndex)
                => new ZoneRenderingResult();
        }

        #endregion

        #region The test ship

        // A pod and the parts whose look the events move. Alternatives are the names one part has
        // in different stock versions.
        private static readonly string[][] ShipParts =
        {
            new[] { "mk1pod.v2", "mk1pod" },
            new[] { "fuelTank" },
            new[] { "liquidEngine2.v2", "liquidEngine2" },
            new[] { "solarPanels4" },
            new[] { "spotLight1.v2", "spotLight1" },
            new[] { "RCSBlock.v2", "RCSBlock" },
            new[] { "landingLeg1" },
            new[] { "parachuteSingle" },
            new[] { "Decoupler.1" },
            new[] { "solidBooster.v2", "solidBooster" },
            new[] { "R8winglet" },
        };

        private const int EnginePart = 2, Panel = 3, Lamp = 4, Rcs = 5, Leg = 6, Chute = 7, Decoupler = 8, Booster = 9;

        private static uint Pid(int part) => PidBase + (uint)part * PidStep;

        private static bool TryMakePieces(bool successorGoesOn, out Recording a, out Recording b, out string parts)
        {
            a = b = null;
            var names = new List<string>();
            int found = 0;
            for (int i = 0; i < ShipParts.Length; i++)
            {
                string name = null;
                foreach (string candidate in ShipParts[i])
                {
                    if (PartLoader.getPartInfoByName(candidate) == null) continue;
                    name = candidate;
                    break;
                }
                // A missing part keeps its index: the pod takes its place.
                if (name != null) found++;
                names.Add(name ?? ShipParts[0][0]);
            }
            parts = string.Join(",", names);
            if (found < 6) return false;

            const double start = 1000.0, seam = 1010.0, end = 1020.0;
            var first = new List<PartEvent>
            {
                Event(start, PartEventType.EngineIgnited, EnginePart, names, 1f),
                Event(start, PartEventType.EngineIgnited, Booster, names, 1f),
                Event(start + 2.0, PartEventType.LightOn, Lamp, names),
                Event(start + 3.0, PartEventType.DeployableExtended, Panel, names),
                Event(start + 3.0, PartEventType.GearDeployed, Leg, names),
                Event(start + 4.0, PartEventType.RCSActivated, Rcs, names, 0.8f),
                Event(start + 5.0, PartEventType.EngineShutdown, Booster, names),
                Event(start + 6.0, PartEventType.Decoupled, Decoupler, names),
                Event(start + 7.0, PartEventType.ParachuteSemiDeployed, Chute, names),
                Event(start + 8.0, PartEventType.LightBlinkEnabled, Lamp, names, 2f),
                Event(start + 8.0, PartEventType.ThermalAnimationHot, EnginePart, names, 1f),
            };
            // The seeds a piece starts with. In the second cell they contradict the first piece on
            // purpose: whatever it left behind has no event that would cover it up.
            List<PartEvent> second = successorGoesOn
                ? new List<PartEvent>
                {
                    Event(seam, PartEventType.Decoupled, Decoupler, names),
                    Event(seam, PartEventType.EngineIgnited, EnginePart, names, 0.6f),
                    Event(seam, PartEventType.LightOn, Lamp, names),
                    Event(seam, PartEventType.DeployableExtended, Panel, names),
                    Event(seam, PartEventType.GearDeployed, Leg, names),
                    Event(seam, PartEventType.RCSActivated, Rcs, names, 0.4f),
                    Event(seam + 0.5, PartEventType.EngineShutdown, EnginePart, names),
                }
                : new List<PartEvent>
                {
                    Event(seam, PartEventType.Decoupled, Decoupler, names),
                    Event(seam, PartEventType.EngineShutdown, EnginePart, names),
                };
            a = Piece("ingame-seam-a", 0, start, seam, names, first);
            b = Piece("ingame-seam-b", 1, seam, end, names, second);
            return true;
        }

        private static PartEvent Event(double ut, PartEventType type, int part, List<string> names, float value = 0f)
            => new PartEvent { ut = ut, eventType = type, partPersistentId = Pid(part), partName = names[part], value = value };

        private static Recording Piece(
            string id, int chainIndex, double startUT, double endUT, List<string> names, List<PartEvent> events)
        {
            var vessel = new ConfigNode("VESSEL");
            vessel.AddValue("name", "ParsekTest_Seam");
            vessel.AddValue("persistentId", "999001");
            vessel.AddValue("root", "0");
            for (int i = 0; i < names.Count; i++)
            {
                ConfigNode part = vessel.AddNode("PART");
                part.AddValue("name", names[i]);
                part.AddValue("persistentId", Pid(i).ToString(CultureInfo.InvariantCulture));
                part.AddValue("parent", i == Booster ? Decoupler.ToString(CultureInfo.InvariantCulture) : "0");
                part.AddValue("position", (i * 3).ToString(CultureInfo.InvariantCulture) + ",0,0");
                part.AddValue("rotation", "0,0,0,1");
            }
            string body = FlightGlobals.ActiveVessel != null && FlightGlobals.ActiveVessel.mainBody != null
                ? FlightGlobals.ActiveVessel.mainBody.name : "Kerbin";
            return new Recording
            {
                RecordingId = id,
                VesselName = "Seam test ship",
                VesselPersistentId = 999001,
                ChainId = "ingame-seam-chain",
                ChainIndex = chainIndex,
                PlaybackEnabled = true,
                GhostVisualSnapshot = vessel,
                PartEvents = events,
                Points = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = startUT, bodyName = body, altitude = 1000.0, rotation = Quaternion.identity },
                    new TrajectoryPoint { ut = endUT, bodyName = body, altitude = 1000.0, rotation = Quaternion.identity },
                },
            };
        }

        #endregion
    }
}
