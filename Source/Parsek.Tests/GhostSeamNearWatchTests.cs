using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Serialization;
using HarmonyLib;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A near watch over a chain seam the ghost is handed over at (todo SEAM-HANDOVER-NEAR-WATCH):
    /// the real engine loop, the real hand-over, the real <see cref="ParsekFlightGhostPositioner"/>
    /// distance and zone decision and the real <see cref="WatchModeController"/>, over a flight whose
    /// active vessel stands at the origin. Stand-ins, because no Unity scene runs here: where a
    /// transform is, whether an object is switched on, which vessel is active and where a recording
    /// is at a UT (body lookups). The frame of a piece that stays shown ends where it would be placed.
    /// </summary>
    [Collection("Sequential")]
    public class GhostSeamNearWatchTests : IDisposable
    {
        private const string Owner = "parsek.tests.seam-near-watch";
        private readonly List<string> logLines = new List<string>();
        private readonly Harmony harmony = new Harmony(Owner);

        public GhostSeamNearWatchTests()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            World.Reset();
        }

        public void Dispose()
        {
            harmony.UnpatchAll(Owner);
            World.Reset();
            RecordingStore.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        /// <summary>The scene the patched methods read instead of Unity's.</summary>
        private static class World
        {
            public static Vessel Active;
            public static readonly Dictionary<UnityEngine.Object, Vector3> At =
                new Dictionary<UnityEngine.Object, Vector3>(new SameObject());
            public static readonly Dictionary<string, Vector3d> Recorded = new Dictionary<string, Vector3d>();

            public static void Reset()
            {
                Active = null;
                At.Clear();
                Recorded.Clear();
            }

            public static Vessel ActiveVessel() => Active;
            public static Vector3 PositionOf(Transform t) => At[t];
            public static Transform TransformOfComponent(Component c) => Transforms(c);
            public static Transform TransformOfGameObject(GameObject g) => Transforms(g);
            public static bool IsOn(GameObject g) => true;
            public static void Switch(GameObject g, bool on) { }

            public static bool RecordedPlace(IPlaybackTrajectory traj, ref Vector3d worldPos, ref bool __result)
            {
                worldPos = Recorded[traj.RecordingId];
                __result = true;
                return false;
            }

            private static readonly Dictionary<UnityEngine.Object, Transform> TransformByOwner =
                new Dictionary<UnityEngine.Object, Transform>(new SameObject());
            private static Transform Transforms(UnityEngine.Object owner) => TransformByOwner[owner];

            public static Transform Place(UnityEngine.Object owner, Vector3 at)
            {
                var t = owner as Transform ?? GhostSeamHandoverTests.Uninitialized<Transform>();
                TransformByOwner[owner] = t;
                At[t] = at;
                return t;
            }

            private sealed class SameObject : IEqualityComparer<UnityEngine.Object>
            {
                public bool Equals(UnityEngine.Object a, UnityEngine.Object b) => ReferenceEquals(a, b);
                public int GetHashCode(UnityEngine.Object o) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o);
            }

            public static IEnumerable<CodeInstruction> Transpile(IEnumerable<CodeInstruction> instructions)
            {
                foreach (CodeInstruction instruction in instructions)
                {
                    var callee = instruction.operand as MethodInfo;
                    string stand = null;
                    if ((callee?.DeclaringType == typeof(FlightGlobals) && callee.Name == "get_ActiveVessel")
                        || (callee?.DeclaringType == typeof(BorrowedFocus) && callee.Name == nameof(BorrowedFocus.FlownVessel))) stand = nameof(ActiveVessel);
                    else if (callee?.DeclaringType == typeof(Transform) && callee.Name == "get_position") stand = nameof(PositionOf);
                    else if (callee?.DeclaringType == typeof(Component) && callee.Name == "get_transform") stand = nameof(TransformOfComponent);
                    else if (callee?.DeclaringType == typeof(GameObject))
                    {
                        if (callee.Name == "get_transform") stand = nameof(TransformOfGameObject);
                        else if (callee.Name == "get_activeSelf" || callee.Name == "get_activeInHierarchy") stand = nameof(IsOn);
                        else if (callee.Name == "SetActive") stand = nameof(Switch);
                    }
                    if (stand != null)
                    {
                        instruction.opcode = OpCodes.Call;
                        instruction.operand = AccessTools.Method(typeof(World), stand);
                    }
                    yield return instruction;
                }
            }
        }

        /// <summary>The flight's own positioner up to the zone decision; a piece it leaves shown ends
        /// the frame there.</summary>
        private sealed class RealZone : IGhostPositioner
        {
            public IGhostPositioner Real;
            public readonly Dictionary<int, double> Distance = new Dictionary<int, double>();
            public readonly Dictionary<int, bool> Hidden = new Dictionary<int, bool>();

            public ZoneRenderingResult ApplyZoneRendering(int index, GhostPlaybackState state, IPlaybackTrajectory traj, double distance, double playbackUT, int protectedIndex)
            {
                ZoneRenderingResult result = Real.ApplyZoneRendering(index, state, traj, distance, playbackUT, protectedIndex);
                Distance[index] = distance;
                Hidden[index] = result.hiddenByZone;
                // The watch entry's body term reads the state's copy of this decision.
                Assert.Equal(result.hiddenByZone, state.hiddenByZone);
                if (!result.hiddenByZone) throw new OperationCanceledException();
                return result;
            }
            public void InterpolateAndPosition(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut, bool suppressFx) { }
            public void InterpolateAndPositionRelative(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut, bool suppressFx, RelativeSectionPlaybackTarget target) { }
            public bool TryPositionFromBodyFixedPrimary(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double playbackUT, RelativeSectionPlaybackTarget target, out double a, out double b) { a = b = double.NaN; return false; }
            public void PositionAtPoint(int index, IPlaybackTrajectory traj, GhostPlaybackState state, TrajectoryPoint point) { }
            public void PositionAtSurface(int index, IPlaybackTrajectory traj, GhostPlaybackState state) { }
            public void PositionFromOrbit(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut) { }
            public void PositionLoop(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut, bool suppressFx) { }
            public bool TryResolveExplosionAnchorPosition(int index, IPlaybackTrajectory traj, GhostPlaybackState state, out Vector3 world) { world = default(Vector3); return false; }
        }

        private sealed class Frame
        {
            public GhostSeamHandoverTests.Seam Seam;
            public GhostPlaybackEngine Engine;
            public ParsekFlight Flight;
            public WatchModeController Watch;
            public RealZone Zone;
            public List<IPlaybackTrajectory> Trajectories;

            /// <summary>One slot's turn in the engine's loop of the frame at <paramref name="ut"/>.</summary>
            public void Run(int index, double ut)
            {
                var ctx = new FrameContext
                {
                    currentUT = ut,
                    warpRate = 1f,
                    protectedIndex = Watch.WatchProtectionRecordingIndex,
                    protectedLoopCycleIndex = -1,
                };
                int processed = 0;
                try
                {
                    Engine.UpdatePlaybackEntry(index, Trajectories[index],
                        new TrajectoryPlaybackFlags
                        {
                            recordingId = Trajectories[index].RecordingId,
                            chainEndUT = 300.0,
                            isChainSeamSuccessor = index == 1,
                        },
                        Trajectories, ctx, suppressGhosts: false, suppressVisualFx: true, ref processed);
                }
                catch (OperationCanceledException) { }
            }
        }

        private static void Set(object target, string field, object value)
            => target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
                .SetValue(target, value);

        private void StandIns()
        {
            var transpile = new HarmonyMethod(typeof(World), nameof(World.Transpile));
            const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
            foreach (MethodInfo m in new[]
                {
                    (typeof(ParsekFlightGhostPositioner), "ResolveCameraAnchorWorldPosition"),
                    (typeof(ParsekFlightGhostPositioner), "ResolvePlaybackActiveVesselDistanceForEngine"),
                    (typeof(WatchModeController), "TryGetWatchedGhostAnchorWorldPosition"),
                    (typeof(ParsekFlight), "ApplyZoneRenderingImpl"),
                    (typeof(GhostPlaybackEngine), "FormatGhostWorldPosForLog"),
                    (typeof(GhostPlaybackEngine), "FormatActiveVesselWorldPosForLog"),
                }.SelectMany(p => p.Item1.GetMethods(all).Where(m => m.Name == p.Item2)))
                harmony.Patch(m, transpiler: transpile);
            harmony.Patch(AccessTools.Method(typeof(ParsekFlightGhostPositioner), "TryResolvePlaybackWorldPosition"),
                prefix: new HarmonyMethod(typeof(World), nameof(World.RecordedPlace)));
        }

        /// <summary>Piece a (slot 0) is drawn <paramref name="metersFromShip"/> from the parked ship and
        /// watched; piece b (slot 1) goes on from where it ends at UT 200.</summary>
        private Frame NearWatch(float metersFromShip, int watched = 0)
        {
            StandIns();
            GhostSeamHandoverTests.Seam s = GhostSeamHandoverTests.MakeSeam(predecessorEnded: false);
            RecordingStore.AddRecordingWithTreeForTesting(s.A, "t");
            RecordingStore.AddRecordingWithTreeForTesting(s.B, "t");

            var f = new Frame { Seam = s, Zone = new RealZone() };
            // Alive to Unity's null check, as the flight is in the game (the watch reads it through one).
            f.Flight = GhostSeamHandoverTests.Uninitialized<ParsekFlight>();
            f.Watch = new WatchModeController(f.Flight);
            Set(f.Flight, "watchMode", f.Watch);
            f.Zone.Real = f.Flight.Positioner;
            f.Engine = new GhostPlaybackEngine(f.Zone)
            {
                DestroyGhostResourcesOverrideForTesting = s.Engine.DestroyGhostResourcesOverrideForTesting,
                ResolveSeamHandoverPair = s.Engine.ResolveSeamHandoverPair,
                ReplayHandedOverGhostOverrideForTesting = (i, t, st, ut) => { },
                ResolveChainNextIndex = i => i == 0 ? 1 : -1,
                IsGhostHeld = i => i == watched,
                IsWatchedGhostStateResolver = f.Watch.IsWatchedGhostState,
                ResolvePlaybackDistanceOverride = f.Flight.Positioner.ResolvePlaybackDistanceForEngine,
                ResolvePlaybackActiveVesselDistanceOverride = f.Flight.Positioner.ResolvePlaybackActiveVesselDistanceForEngine,
            };
            Set(f.Flight, "engine", f.Engine);
            f.Engine.ghostStates[0] = s.Old;
            f.Trajectories = new List<IPlaybackTrajectory> { s.A, s.B };
            Set(f.Watch, "watchedRecordingIndex", watched);
            Set(f.Watch, "watchedRecordingId", f.Trajectories[watched].RecordingId);

            var ship = GhostSeamHandoverTests.Uninitialized<Vessel>();
            World.Active = ship;
            World.Place(ship, Vector3.zero);
            var ghostAt = new Vector3(metersFromShip, 0f, 0f);
            World.Place(s.Ghost, ghostAt);
            World.Place(s.Old.cameraPivot, ghostAt);
            World.Recorded["a"] = World.Recorded["b"] = new Vector3d(metersFromShip, 0.0, 0.0);
            return f;
        }

        /// <summary>The seam frame: the watched piece ends, the next piece takes its ghost, and the
        /// distance it is shown or hidden by is still measured from the watched ghost, not from the
        /// parked ship. The watch moves on only after the loop.</summary>
        [UnityEntryFact]
        public void SeamFrame_TheHandedOverGhost_IsMeasuredFromTheWatchedGhost_AndStaysShown()
        {
            Frame f = NearWatch(70_000f);
            f.Run(0, 200.02);
            f.Run(1, 200.02);

            Assert.Contains(logLines, l => l.Contains("Ghost seam #0->#1") && l.Contains("handed over"));
            Assert.Equal(0, f.Watch.WatchedRecordingIndex);
            string frame = $"renderDist={f.Zone.Distance[1]} hidden={f.Zone.Hidden[1]} destroyed={f.Seam.Destroyed} "
                + $"ghostGone={f.Engine.ghostStates[1].ghost is null}";
            Assert.True(frame == "renderDist=0 hidden=False destroyed=0 ghostGone=False", frame + "\n"
                + string.Join("\n", logLines.Where(l => l.Contains("#1")).Select(l => l)));
        }
    }
}
