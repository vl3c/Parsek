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
    /// hidden meshes, transforms and poses, meshes, materials, textures and property blocks, lamps,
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
            Description = "A handed-over ghost whose next piece carries the flight on (engines, lamps, panels, gear, RCS, servo, fairing, a dropped stage) looks exactly like one built for that piece")]
        public IEnumerator HandedOver_FlightGoesOn_MatchesAFreshBuild()
            => RunSynthetic(NextPiece.FlightGoesOn);

        [InGameTest(Category = "GhostSeamHandover", Scene = GameScenes.FLIGHT,
            Description = "A handed-over ghost whose next piece starts with everything off and stowed, or with no seed at all, keeps nothing of the piece before")]
        public IEnumerator HandedOver_EverythingOff_MatchesAFreshBuild()
            => RunSynthetic(NextPiece.EverythingOff, NextPiece.NoSeeds);

        /// <summary>One pair of pieces after the other; what differs in any of them is written out
        /// in full before the cell fails, so that one run shows every fault there is.</summary>
        private static IEnumerator RunSynthetic(params NextPiece[] nextPieces)
        {
            var faults = new List<string>();
            foreach (NextPiece next in nextPieces)
            {
                if (!TryMakePieces(next, out Recording a, out Recording b, out string parts))
                {
                    InGameAssert.Skip("fewer than 6 of the stock parts of the test ship are loaded: " + parts);
                    yield break;
                }
                var result = new PairResult();
                IEnumerator run = ComparePair(a, b, result, next == NextPiece.NoSeeds ? DismountTree(b) : null, UseUpTheFirstGhost);
                while (run.MoveNext()) yield return run.Current;
                ParsekLog.Info("TestRunner", "GhostSeamHandover: synthetic next=" + next
                    + " parts=" + parts + " untouched=" + result.untouched
                    + " handedOver=" + result.handedOver + " differences=" + result.differences.Count
                    + " drawnBehind=" + result.drawnBehind.ToString("F3", CultureInfo.InvariantCulture)
                    + " plumes=" + result.plumes
                    + " ownedAssets=" + result.assetsAtSeam + "->" + result.assetsAfterSeam + " freed=" + result.assetsChecked);
                foreach (string difference in result.differences)
                    ParsekLog.Info("TestRunner", "GhostSeamHandover difference next=" + next + ": " + difference);
                if (!result.drawn) faults.Add(next + ": the first piece's ghost was never built");
                else if (!result.handedOver) faults.Add(next + ": the seam built a new ghost instead of handing the old one on");
                if (!result.drawn || !result.handedOver) continue;
                if (result.differences.Count > 0)
                    faults.Add(next + ": the handed-over ghost differs from a fresh build in " + result.differences.Count
                        + " place(s):\n" + string.Join("\n", result.differences.GetRange(0,
                            Math.Min(MaxReportedDifferences, result.differences.Count))));
                if (result.blinks != 0) faults.Add(next + ": the handed-over ghost was switched off at the seam");
                if (!result.samePivot) faults.Add(next + ": the camera pivot is another object after the seam");
                // Without seeds the dropped booster is drawn again, so the centre is another one.
                if (next != NextPiece.NoSeeds && !(result.pivotMoved < 0.02))
                    faults.Add(next + ": the camera pivot moved "
                        + result.pivotMoved.ToString("F3", CultureInfo.InvariantCulture) + " m at the seam");
            }
            if (faults.Count > 0) InGameAssert.Fail(string.Join("\n", faults));
        }

        [InGameTest(Category = "GhostSeamHandover", Scene = GameScenes.FLIGHT,
            Description = "A transfer that fails halfway ends in one built ghost: none lost, none drawn twice")]
        public IEnumerator FailureHalfway_BuildsTheNextGhost_AndFreesTheOldOne()
        {
            if (!TryMakePieces(NextPiece.FlightGoesOn, out Recording a, out Recording b, out string parts))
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
            int timed = 0, plumes = 0;
            double worstBehind = 0.0;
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
                if (result.plumes > 0) plumes++;
                if (!double.IsNaN(result.drawnBehind)) timed++;
                if (Math.Abs(result.drawnBehind) > Math.Abs(worstBehind)) worstBehind = result.drawnBehind;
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
                + " different=" + different + " timed=" + timed + " worstBehind=" + worstBehind.ToString("F3", CultureInfo.InvariantCulture)
                + " plumes=" + plumes);
            InGameAssert.IsTrue(handed > 0, "no qualifying seam of the save handed its ghost over");
            InGameAssert.AreEqual(0, different, different + " of " + handed
                + " handed-over ghosts differ from a fresh build:\n" + string.Join("\n", firstDifferences));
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
            /// <summary>Seconds the handed-over ghost's first frame was drawn before the clock; NaN for a ship that
            /// stands at one recorded point.</summary>
            public double drawnBehind;
            /// <summary>Modules of the ship with Waterfall plumes, which run on over the seam.</summary>
            public int plumes;
            public int assetsAtSeam;
            public int assetsAfterSeam;
            public int assetsChecked;
            public string untouched = "-";
            public readonly List<string> differences = new List<string>();
        }

        /// <summary>Both engines over one seam, compared in the frame after it and a second later,
        /// or just before the second piece ends. <paramref name="committed"/> stands among the
        /// committed trees for the seam frame, the only one that reads it.
        /// <paramref name="beforeSeam"/> gets the ghost about to be handed over.</summary>
        private static IEnumerator ComparePair(Recording a, Recording b, PairResult result,
            RecordingTree committed = null, Func<GhostPlaybackState, string> beforeSeam = null)
        {
            double seam = PlaybackTrajectoryBoundsResolver.ResolveGhostActivationStartUT(b);
            double before = Math.Max(a.StartUT, seam - 1.0);
            double after = Math.Max(Math.Min(b.EndUT, seam + 0.02), Math.Min(b.EndUT - 0.05, seam + 1.0));
            // Inside the 0.02 s in which a new ghost is drawn at its first sample (InitialVisibleFrameClampWindowSeconds).
            double first = Math.Min(after, seam + 0.01);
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

                if (beforeSeam != null) result.untouched = beforeSeam(handed.First);
                GameObject old = handed.First.ghost;
                Transform pivot = handed.First.cameraPivot;
                Vector3 pivotAt = pivot != null ? pivot.localPosition : Vector3.zero;
                SeamBlinkProbe probe = old.AddComponent<SeamBlinkProbe>();
                GhostAssetOwner owner = old.GetComponent<GhostAssetOwner>();
                CollectOwned(old, owned);
                result.assetsAtSeam = owned.Count;
                GhostPlumeSeamCheck.Inputs plumesBefore = GhostPlumeSeamCheck.Read(handed.First);
                SeamFrame(handed, built, first, committed);
                result.handedOver = handed.Second != null && ReferenceEquals(handed.Second.ghost, old);
                if (!result.handedOver) yield break;
                result.drawnBehind = first - handed.SecondDrawnUT;
                if (Math.Abs(result.drawnBehind) >= 1e-6)
                    result.differences.Add("the ship stepped back: its first frame past the seam was drawn "
                        + result.drawnBehind.ToString("F4", CultureInfo.InvariantCulture) + " s before the clock");
                GhostPlumeSeamCheck.CheckRunsOn(plumesBefore, handed.Second, TimeWarp.deltaTime, result.differences);
                GhostPlumeSeamCheck.CheckMoves(plumesBefore, "seam", result.differences);
                result.plumes = plumesBefore.plumes != null ? plumesBefore.plumes.sets.Count : 0;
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
                GhostPlumeSeamCheck.Settle(handed.Second, built.Second, "seam", result.differences);
                GhostLookComparer.Compare(handed.Second, built.Second, "seam", result.differences);

                plumesBefore = GhostPlumeSeamCheck.Read(handed.Second);
                double middle = first + (after - first) * 0.5;
                handed.Frame(middle);
                built.Frame(middle);
                yield return null;
                handed.Frame(after);
                built.Frame(after);
                yield return null;
                GhostPlumeSeamCheck.CheckMoves(plumesBefore, "later", result.differences);
                GhostPlumeSeamCheck.Settle(handed.Second, built.Second, "later", result.differences);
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

        private static void SeamFrame(Rig handed, Rig built, double ut, RecordingTree committed)
        {
            if (committed != null) RecordingStore.AddCommittedTreeForTesting(committed);
            try
            {
                handed.Frame(ut);
                built.Frame(ut);
            }
            finally
            {
                if (committed != null) RecordingStore.CommittedTrees.Remove(committed);
            }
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
            private readonly FixedPositioner positioner = new FixedPositioner();

            public Rig(Recording a, Recording b, bool handOver)
            {
                this.a = a;
                this.b = b;
                trajectories = new IPlaybackTrajectory[] { a, b };
                seam = PlaybackTrajectoryBoundsResolver.ResolveGhostActivationStartUT(b);
                Engine = new GhostPlaybackEngine(positioner) { ResolveChainNextIndex = i => i == 0 ? 1 : -1 };
                if (handOver)
                    Engine.ResolveSeamHandoverPair = i => i == 1
                        ? new GhostSeamPair { predecessorIndex = 0, predecessorSnapshot = GhostVisualBuilder.GetGhostSnapshot(a) }
                        : GhostSeamPair.Refused(GhostSeamRefusal.NoDirectPredecessor);
            }

            public GhostPlaybackState First => Engine.ghostStates.TryGetValue(0, out GhostPlaybackState s) ? s : null;
            public GhostPlaybackState Second => Engine.ghostStates.TryGetValue(1, out GhostPlaybackState s) ? s : null;
            /// <summary>The moment the second piece's ghost was last placed at.</summary>
            public double SecondDrawnUT => positioner.SecondDrawnUT;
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

        // Also the positioner of the RaceRivalLane cells.
        internal sealed class FixedPositioner : IGhostPositioner
        {
            public double SecondDrawnUT = double.NaN;

            private void Place(int index, GhostPlaybackState state, double ut)
            {
                if (index == 1) SecondDrawnUT = ut;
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
                GhostPlaybackState state, double ut, bool suppressFx) => Place(index, state, ut);

            public void InterpolateAndPositionRelative(int index, IPlaybackTrajectory traj,
                GhostPlaybackState state, double ut, bool suppressFx,
                RelativeSectionPlaybackTarget target) => Place(index, state, ut);

            public bool TryPositionFromBodyFixedPrimary(int index, IPlaybackTrajectory traj,
                GhostPlaybackState state, double playbackUT, RelativeSectionPlaybackTarget target,
                out double bracketBeforeUT, out double bracketAfterUT)
            {
                bracketBeforeUT = double.NaN;
                bracketAfterUT = double.NaN;
                Place(index, state, playbackUT);
                return true;
            }

            public void PositionAtPoint(int index, IPlaybackTrajectory traj,
                GhostPlaybackState state, TrajectoryPoint point) => Place(index, state, double.NaN);

            public void PositionAtSurface(int index, IPlaybackTrajectory traj,
                GhostPlaybackState state) => Place(index, state, double.NaN);

            public void PositionFromOrbit(int index, IPlaybackTrajectory traj,
                GhostPlaybackState state, double ut) => Place(index, state, ut);

            public void PositionLoop(int index, IPlaybackTrajectory traj,
                GhostPlaybackState state, double ut, bool suppressFx) => Place(index, state, ut);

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
            new[] { "hinge.01" },
            new[] { "roverWheel1" },
            new[] { "fairingSize1" },
            new[] { "HeatShield1" },
        };

        // The pod carries the cabin light. The tank has no chute, so a chute event gives it the
        // stand-in canopy of a part whose own could not be resolved.
        private const int Pod = 0, Tank = 1, EnginePart = 2, Panel = 3, Lamp = 4, Rcs = 5, Leg = 6, Chute = 7,
            Decoupler = 8, Booster = 9, Winglet = 10, Hinge = 11, Wheel = 12, Fairing = 13, Shield = 14;

        private enum NextPiece
        {
            /// <summary>Seeds that carry the flight on, as a recorder writes them.</summary>
            FlightGoesOn,
            /// <summary>Seeds that name neither the burning engine nor anything opened, lit or
            /// broken: whatever the first piece left behind has no event that would cover it up.</summary>
            EverythingOff,
            /// <summary>No seed at all. No engine event means a booster that burns on, no drop means
            /// the whole ship is drawn again, and the piece ends on a kerbal leaving his seat.</summary>
            NoSeeds,
        }

        private static uint Pid(int part) => PidBase + (uint)part * PidStep;

        private static bool TryMakePieces(NextPiece next, out Recording a, out Recording b, out string parts)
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

            const double start = 1000.0, seam = 1010.0;
            double end = next == NextPiece.NoSeeds ? seam + 1.0 : seam + 10.0;
            var first = new List<PartEvent>
            {
                Event(start, PartEventType.EngineIgnited, EnginePart, names, 1f),
                Event(start, PartEventType.EngineIgnited, Booster, names, 1f),
                Event(start + 2.0, PartEventType.LightOn, Lamp, names),
                Event(start + 2.0, PartEventType.LightOn, Pod, names),
                Event(start + 2.5, PartEventType.FairingJettisoned, Fairing, names),
                Event(start + 3.0, PartEventType.DeployableExtended, Panel, names),
                Event(start + 3.0, PartEventType.GearDeployed, Leg, names),
                Event(start + 3.0, PartEventType.RoboticPositionSample, Hinge, names, 45f),
                Event(start + 4.0, PartEventType.RCSActivated, Rcs, names, 0.8f),
                Event(start + 4.0, PartEventType.WheelBroken, Wheel, names),
                Event(start + 5.0, PartEventType.EngineShutdown, Booster, names),
                Event(start + 6.0, PartEventType.Decoupled, Decoupler, names),
                Event(start + 7.0, PartEventType.ParachuteSemiDeployed, Chute, names),
                Event(start + 7.0, PartEventType.ParachuteDeployed, Tank, names),
                Event(start + 8.0, PartEventType.LightBlinkEnabled, Lamp, names, 2f),
                Event(start + 8.0, PartEventType.ThermalAnimationHot, EnginePart, names, 1f),
            };
            List<PartEvent> second;
            if (next == NextPiece.FlightGoesOn)
                second = new List<PartEvent>
                {
                    Event(seam, PartEventType.Decoupled, Decoupler, names),
                    Event(seam, PartEventType.EngineIgnited, EnginePart, names, 0.6f),
                    Event(seam, PartEventType.LightOn, Lamp, names),
                    Event(seam, PartEventType.DeployableExtended, Panel, names),
                    Event(seam, PartEventType.GearDeployed, Leg, names),
                    Event(seam, PartEventType.RoboticPositionSample, Hinge, names, 30f),
                    Event(seam, PartEventType.FairingJettisoned, Fairing, names),
                    Event(seam, PartEventType.RCSActivated, Rcs, names, 0.4f),
                    Event(seam + 0.5, PartEventType.EngineShutdown, EnginePart, names),
                };
            else if (next == NextPiece.EverythingOff)
                second = new List<PartEvent>
                {
                    Event(seam, PartEventType.Decoupled, Decoupler, names),
                    Event(seam, PartEventType.EngineShutdown, Booster, names),
                };
            else
                // Only the part's name makes the event a kerbal's; the winglet stands in for him.
                second = new List<PartEvent>
                {
                    new PartEvent
                    {
                        ut = end - 0.1, eventType = PartEventType.Decoupled,
                        partPersistentId = Pid(Winglet), partName = "kerbalEVA",
                    },
                };
            a = Piece("ingame-seam-a", 0, start, seam, names, first);
            b = Piece("ingame-seam-b", 1, seam, end, names, second);
            return true;
        }

        /// <summary>The tree that says the piece ends on a kerbal leaving his seat, so its ghost
        /// keeps him drawn to the end.</summary>
        private static RecordingTree DismountTree(Recording piece)
        {
            var split = new BranchPoint { Id = "ingame-seam-eva", UT = piece.EndUT, Type = BranchPointType.EVA };
            split.ParentRecordingIds.Add(piece.RecordingId);
            var kerbal = new Recording
            {
                RecordingId = "ingame-seam-kerbal", ParentBranchPointId = split.Id, EvaCrewName = "Seam Kerman",
            };
            split.ChildRecordingIds.Add(kerbal.RecordingId);
            var tree = new RecordingTree { Id = "ingame-seam-tree", TreeName = "Seam test ship", RootRecordingId = piece.RecordingId };
            piece.TreeId = kerbal.TreeId = tree.Id;
            piece.ChildBranchPointId = split.Id;
            tree.Recordings[piece.RecordingId] = piece;
            tree.Recordings[kerbal.RecordingId] = kerbal;
            tree.BranchPoints.Add(split);
            return tree;
        }

        /// <summary>Chars the heat shield, which no event does (entry heat drives it), and names
        /// what the first piece left unchanged on its ghost: those the seam has nothing to undo
        /// of, so the comparison says nothing about them.</summary>
        private static string UseUpTheFirstGhost(GhostPlaybackState s)
        {
            GhostPlaybackLogic.ApplyColorChangerCharState(s, 0.7f);
            var untouched = new List<string>();
            if (s.fakeCanopies == null || !s.fakeCanopies.ContainsKey(Pid(Tank))) untouched.Add("canopy");
            if (!AnyColorChanger(s, Pod, c => c.isCabinLight && !ShowsItsOffColor(c))) untouched.Add("cabin-light");
            if (!AnyColorChanger(s, Shield, c => c.isAblationChar && !ShowsItsOffColor(c))) untouched.Add("heat-shield");
            if (s.nozzleGlows == null || !s.nozzleGlows.Exists(g => g.partPersistentId == Pid(EnginePart)))
                untouched.Add("nozzle-glow");
            bool turned = false;
            if (s.roboticInfos != null)
                foreach (RoboticGhostInfo servo in s.roboticInfos.Values)
                    turned |= servo.partPersistentId == Pid(Hinge) && servo.currentValue != servo.spawnValue;
            if (!turned) untouched.Add("servo");
            if (!GhostPlaybackLogic.IsGhostWheelDamaged(s, Pid(Wheel))) untouched.Add("wheel");
            if (s.fairingInfos == null || !s.fairingInfos.TryGetValue(Pid(Fairing), out FairingGhostInfo fairing)
                || fairing.fairingMeshObject == null || fairing.fairingMeshObject.activeSelf)
                untouched.Add("fairing");
            return untouched.Count == 0 ? "none" : string.Join(",", untouched);
        }

        private static bool ShowsItsOffColor(ColorChangerGhostInfo info)
            => info.materials.TrueForAll(m => m.material == null || m.material.GetColor(info.shaderProperty) == m.offColor);

        private static bool AnyColorChanger(GhostPlaybackState s, int part, Predicate<ColorChangerGhostInfo> match)
            => s.colorChangerInfos != null
                && s.colorChangerInfos.TryGetValue(Pid(part), out List<ColorChangerGhostInfo> infos)
                && infos != null && infos.Exists(c => c != null && c.materials != null && c.materials.Count > 0 && match(c));

        private static PartEvent Event(double ut, PartEventType type, int part, List<string> names, float value = 0f)
            => new PartEvent { ut = ut, eventType = type, partPersistentId = Pid(part), partName = names[part], value = value };

        private static void AddClosedFairing(ConfigNode part)
        {
            ConfigNode module = part.AddNode("MODULE");
            module.AddValue("name", "ModuleProceduralFairing");
            module.AddValue("nArcs", "2");
            module.AddValue("fsm", "st_idle");
            foreach (string[] ring in new[] { new[] { "0", "0.625" }, new[] { "2", "0.9" } })
            {
                ConfigNode section = module.AddNode("XSECTION");
                section.AddValue("h", ring[0]);
                section.AddValue("r", ring[1]);
            }
        }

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
                // The booster stands last, so that dropping it moves the centre of the ship.
                int place = i == Booster ? names.Count : i;
                part.AddValue("position", (place * 3).ToString(CultureInfo.InvariantCulture) + ",0,0");
                part.AddValue("rotation", "0,0,0,1");
                if (i == Fairing) AddClosedFairing(part);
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
