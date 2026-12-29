using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Parsek.Logistics;
using Parsek.TestCommands;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Canadarm grapples (IR ConnectionSystem) while a ship is recorded (todo
    /// INFERNAL-ROBOTICS-CONNECTION-PACKS). A latching end that takes hold of a grapple fixture on
    /// another ship docks as a stock port does; an arm docked at both ends of its own ship that lets
    /// go of one hangs by the other from then on. The mod is driven through its own menu buttons.
    /// Skips without the mods.
    /// </summary>
    public sealed partial class RouteDockCaptureInGameTest
    {
        private const string InfernalArmsCategory = "InfernalArms";
        private const string LatchingEndPart = "ircanadarm.C2LEE";
        private const string GrapplePart = "ircanadarm.GF";
        private const string ArmHingePart = "IR.Pivotron.Basic.v3";
        private const string PortTransformName = "dockingNode";
        private const string LeaveNode = "bottomNode";
        // The mod captures within 0.06 m and 5 degrees.
        private const float CaptureGapMeters = 0.03f;
        private const float ArmTurnDegrees = 50f;
        private const float ArmPoseMeters = 0.08f;
        private const float ArmPoseDegrees = 4f;
        private const float ArmStateTimeoutSeconds = 25f;
        private const float ArmMoveTimeoutSeconds = 45f;

        private struct PartPose
        {
            public Vector3 position;
            public Quaternion rotation;
        }

        [InGameTest(Category = InfernalArmsCategory, Scene = GameScenes.FLIGHT,
            RestoreBatchFlightBaselineAfterExecution = true,
            Description = "A Canadarm latching end that docks with a grapple fixture on another ship is a docking port to a recording and a supply route, held it is not, and undocked each ship has its own recording")]
        public IEnumerator ALatchingEndDocksAnotherShip()
        {
            SkipWithoutArmParts(LatchingEndPart, GrapplePart);
            var ctx = new CellContext("ir-dock");
            IEnumerator pre = ctx.Begin(needsCargo: false);
            while (pre.MoveNext()) yield return pre.Current;
            try
            {
                Vessel ours = null, partner = null;
                IEnumerator own = ctx.SpawnRig(AuthorPortRig(LatchingEndPart), "ours", VesselType.Probe, 20.0, v => ours = v);
                while (own.MoveNext()) yield return own.Current;
                Part ourCore = ours.rootPart;
                ctx.CoupleToTransport(ourCore);
                IEnumerator other = ctx.SpawnRig(AuthorPortRig(GrapplePart), "partner", VesselType.Probe, 60.0, v => partner = v);
                while (other.MoveNext()) yield return other.Current;
                Part endPart = HeadsOf(ctx.ActiveVessel, LatchingEndPart).Single();
                Part grapple = HeadsOf(partner, GrapplePart).Single();
                FillElectricCharge(ctx.ActiveVessel);

                IEnumerator rec = ctx.StartRecordingAndWait();
                while (rec.MoveNext()) yield return rec.Current;
                string recordingBefore = ctx.Tree.ActiveRecordingId;
                int branchesBefore = ctx.Tree.BranchPoints.Count;

                // ----- held: a physics joint only -----
                int mark = ctx.CapturedCount;
                IEnumerator hold = LatchOn(endPart, () => PlaceAtPort(partner, grapple, endPart));
                while (hold.MoveNext()) yield return hold.Current;
                InGameAssert.IsTrue(endPart.vessel != grapple.vessel, "a latched grapple leaves two ships");
                InGameAssert.IsFalse(ctx.FindFrom(mark, IsProducerClassifiedLine), "a latched grapple is no dock");
                InGameAssert.IsTrue(ctx.Flight.IsRecording && ctx.Tree.ActiveRecordingId == recordingBefore
                    && ctx.Tree.BranchPoints.Count == branchesBefore, "a latched grapple changes nothing in the recording");

                // ----- docked: one ship -----
                mark = ctx.CapturedCount;
                PressArmButton(endPart, "Dock");
                IEnumerator dock = WaitUntil(() => ctx.Flight.IsRecording && ctx.Tree.BranchPoints.Count > branchesBefore
                    && ctx.FindFrom(mark, IsWindowCapturedLine), CoupleEventTimeoutSeconds, "the grapple dock");
                while (dock.MoveNext()) yield return dock.Current;
                InGameAssert.IsTrue(endPart.vessel == grapple.vessel, "a docked grapple makes one ship");
                InGameAssert.IsTrue(ctx.FindFrom(mark, l => l.Contains(KasProducerLine + RouteConnectionKind.DockingPort)),
                    "a grapple dock is of the docking port kind");
                AssertBranch(ctx, branchesBefore, BranchPointType.Dock, "the docked grapple");
                string merged = ctx.Tree.ActiveRecordingId;
                InGameAssert.IsTrue(merged != recordingBefore, "the docked pair has its own recording");
                List<RouteConnectionWindow> windows = ctx.Tree.Recordings[merged].RouteConnectionWindows;
                InGameAssert.IsTrue(windows != null && windows.Count == 1
                    && windows[0].TransferKind == RouteConnectionKind.DockingPort && !windows[0].IsComplete,
                    "a supply route sees one open docking port connection");
                IEnumerator pause = Wait(KasWatchSeconds);
                while (pause.MoveNext()) yield return pause.Current;

                // ----- undocked: two ships again -----
                int branchesDocked = ctx.Tree.BranchPoints.Count;
                mark = ctx.CapturedCount;
                PressArmButton(endPart, "Undock");
                IEnumerator undock = WaitUntil(() => ctx.Flight.IsRecording && ctx.Tree.BranchPoints.Count > branchesDocked
                    && ctx.FindFrom(mark, IsWindowCompletedLine), UndockEventTimeoutSeconds, "the grapple undock");
                while (undock.MoveNext()) yield return undock.Current;
                InGameAssert.IsTrue(endPart.vessel != grapple.vessel, "an undocked grapple leaves two ships");
                AssertBranch(ctx, branchesDocked, BranchPointType.Undock, "the undocked grapple");
                InGameAssert.AreEqual(2, ctx.Tree.BranchPoints[branchesDocked].ChildRecordingIds.Count,
                    "each ship goes on in its own recording");
                InGameAssert.IsTrue(windows[0].IsComplete, "the supply route connection is complete");

                // The end goes on holding the fixture until it is told to let go.
                PressArmButton(endPart, "Release");
                pause = Wait(KasWatchSeconds);
                while (pause.MoveNext()) yield return pause.Current;
                InGameAssert.AreEqual(branchesDocked + 1, ctx.Tree.BranchPoints.Count, "one undock is one split");
                ParsekLog.Info("TestRunner", "InfernalArms " + ctx.CellName + ": branches="
                    + string.Join(",", ctx.Tree.BranchPoints.Select(b => b.Type.ToString()).ToArray())
                    + " recordings=" + ctx.Tree.Recordings.Count.ToString(IC));
            }
            finally
            {
                ctx.Teardown();
            }
        }

        [InGameTest(Category = InfernalArmsCategory, Scene = GameScenes.FLIGHT,
            RestoreBatchFlightBaselineAfterExecution = true,
            Description = "An arm docked at both ends of its ship lets go of the end it was built on and bends: the ship stays one recording, no part leaves the replay, and the replayed arm stands on its other end like the real one")]
        public IEnumerator AWalkingArmStandsOnItsOtherEnd()
        {
            SkipWithoutArmParts(LatchingEndPart, GrapplePart, ArmHingePart);
            var ctx = new CellContext("ir-walk");
            IEnumerator pre = ctx.Begin(needsCargo: false);
            while (pre.MoveNext()) yield return pre.Current;
            GhostCoOrbitalRig.LiveGhost ghost = null;
            try
            {
                Vessel rig = null;
                IEnumerator own = ctx.SpawnRig(AuthorWalkingArm(), "arm", VesselType.Probe, 20.0, v => rig = v);
                while (own.MoveNext()) yield return own.Current;
                // In the order of AuthorWalkingArm.
                List<Part> arm = rig.parts.ToList();
                InGameAssert.AreEqual(6, arm.Count, "the arm is whole");
                Part core = rig.rootPart;
                Part first = HeadsOf(rig, LatchingEndPart).Single(p => p.parent.partInfo.name == GrapplePart);
                Part second = HeadsOf(rig, LatchingEndPart).Single(p => p != first);
                Part hinge = HeadsOf(rig, ArmHingePart).Single();
                Part farGrapple = HeadsOf(rig, GrapplePart).Single(p => p != first.parent);
                ctx.CoupleToTransport(core);
                Vessel ship = ctx.ActiveVessel;
                FillElectricCharge(ship);
                IEnumerator settle = Wait(3f);
                while (settle.MoveNext()) yield return settle.Current;

                double startUT = Planetarium.GetUniversalTime();
                ConfigNode before = FlightRecorder.TryBackupSnapshot(ship);
                InGameAssert.IsNotNull(before, "no snapshot of the ship");
                IEnumerator rec = ctx.StartRecordingAndWait();
                while (rec.MoveNext()) yield return rec.Current;
                string recordingBefore = ctx.Tree.ActiveRecordingId;
                int branchesBefore = ctx.Tree.BranchPoints.Count;
                Dictionary<string, PartPose> startPoses = PosesFrom(core, arm);

                // ----- the far end docks as well, inside one ship -----
                IEnumerator hold = LatchOn(second, null);
                while (hold.MoveNext()) yield return hold.Current;
                PressArmButton(second, "Dock");
                settle = Wait(1f);
                while (settle.MoveNext()) yield return settle.Current;
                InGameAssert.IsTrue(first.parent != null && hinge.parent == first && second.parent == hinge,
                    "the arm still hangs by its first end");

                // ----- the first end lets go: the arm hangs by the other -----
                int mark = ctx.CapturedCount;
                PressArmButton(first, "Undock");
                PressArmButton(first, "Release");
                settle = Wait(2f);
                while (settle.MoveNext()) yield return settle.Current;
                InGameAssert.IsTrue(second.parent == farGrapple && hinge.parent == second && first.parent == hinge,
                    "the arm hangs by its second end");
                InGameAssert.IsTrue(arm.All(p => p != null && p.vessel == ship), "the ship is still one");
                InGameAssert.IsTrue(IsHeldByMovingHalf(InfernalRoboticsGhostTests.ServoOf(hinge)),
                    "the mod holds the hinge by its other half now");
                InGameAssert.IsTrue(ctx.FindFrom(mark, l => l.Contains("Docked end switched: ") && l.Contains(" recorded (")),
                    "the recording has the arm's new end");

                // ----- bent now, the end that let go swings -----
                PartModule servo = InfernalRoboticsGhostTests.ServoOf(hinge);
                MethodInfo moveTo = servo.GetType().GetMethod("MoveTo", new[] { typeof(float) });
                PropertyInfo isMoving = servo.GetType().GetProperty("IsMoving");
                InGameAssert.IsTrue(moveTo != null && isMoving != null, "the mod's servo has MoveTo and IsMoving");
                moveTo.Invoke(servo, new object[] { ArmTurnDegrees });
                settle = Wait(1f);
                while (settle.MoveNext()) yield return settle.Current;
                IEnumerator moving = WaitUntil(() => !(bool)isMoving.GetValue(servo, null),
                    ArmMoveTimeoutSeconds, "the arm to stop");
                while (moving.MoveNext()) yield return moving.Current;
                InGameAssert.IsFalse((bool)isMoving.GetValue(servo, null), "the arm stopped in time");
                settle = Wait(2f);
                while (settle.MoveNext()) yield return settle.Current;

                InGameAssert.IsTrue(ctx.Flight.IsRecording && ctx.Tree.ActiveRecordingId == recordingBefore
                    && ctx.Tree.BranchPoints.Count == branchesBefore, "the walk is one recording without a split");
                List<PartEvent> events = ctx.Flight.ActiveRecorderForSerialization.PartEvents.ToList();
                var armPids = new HashSet<uint>(arm.Select(p => p.persistentId));
                InGameAssert.AreEqual(1, events.Count(e => e.eventType == PartEventType.DockedEndSwitched),
                    "one change of ends is one event");
                InGameAssert.IsFalse(events.Any(e => armPids.Contains(e.partPersistentId)
                    && (e.eventType == PartEventType.Decoupled || e.eventType == PartEventType.Destroyed
                        || e.eventType == PartEventType.Undocked)), "no part of the arm leaves the replay");

                Dictionary<string, PartPose> endPoses = PosesFrom(core, arm);
                double endUT = Planetarium.GetUniversalTime();
                float swung = Quaternion.Angle(endPoses[PoseKey(first, null)].rotation, startPoses[PoseKey(first, null)].rotation);
                float stayed = Quaternion.Angle(endPoses[PoseKey(second, null)].rotation, startPoses[PoseKey(second, null)].rotation);
                InGameAssert.IsTrue(swung > ArmTurnDegrees * 0.8f && stayed < ArmTurnDegrees * 0.2f, "the first end swings ("
                    + swung.ToString("F1", IC) + " deg) and the second stays (" + stayed.ToString("F1", IC) + " deg)");

                InGameAssert.IsTrue(GhostCoOrbitalRig.TryBuildGhostFromSnapshot(before, "parsektest-ir-walk",
                    "ParsekTest_InfernalWalk", events, ship.vesselName, ship.persistentId, startUT,
                    out ghost, out string fail), "no ghost: " + fail);
                CompareArm(ghost, startUT, core, arm, startPoses, "start");
                PlayArmTo(ghost, endUT);
                PhotographArm(ghost, core, arm, "ir-walk-end");
                CompareArm(ghost, endUT, core, arm, endPoses, "end");
                // A loop starts over: the arm hangs by its first end again.
                GhostPlaybackLogic.ResetForLoopCycle(ghost.State, 1);
                GhostPlaybackLogic.ReapplySpawnTimeModuleBaselinesForLoopCycle(ghost.State, ghost.Recording);
                CompareArm(ghost, startUT, core, arm, startPoses, "start of the next loop");
            }
            finally
            {
                GhostCoOrbitalRig.DestroyLiveGhost(ghost);
                ctx.Teardown();
            }
        }

        private static void SkipWithoutArmParts(params string[] names)
        {
            foreach (string name in names)
                if (PrefabPart(name) == null) InGameAssert.Skip(name + " is not installed");
        }

        // ------------------------------------------------------------------ the mod's own buttons

        private static PartModule PortOf(Part part)
        {
            PartModule port = part.Modules.Cast<PartModule>()
                .FirstOrDefault(m => DockingPortModules.IsConnectionSystemPortName(m.moduleName));
            InGameAssert.IsNotNull(port, part.partInfo.name + " has no latching module");
            return port;
        }

        private static string ArmState(Part part)
            => DockingPortModules.TryReadConnectionSystemState(PortOf(part), out string state) ? state : "(unreadable)";

        private static void PressArmButton(Part part, string button)
        {
            PartModule port = PortOf(part);
            MethodInfo method = port.GetType().GetMethod(button, Type.EmptyTypes);
            InGameAssert.IsNotNull(method, port.moduleName + " has no " + button);
            string before = ArmState(part);
            method.Invoke(port, null);
            ParsekLog.Info("TestRunner", "InfernalArms button " + button + ": " + before + " -> " + ArmState(part));
        }

        /// <summary>
        /// Takes a latching end from idle to holding the fixture in front of it: switched on, Capture,
        /// Latch. The mod gives up when the two move against each other, so it gets three tries;
        /// <paramref name="place"/> puts the other ship back in front of it before each.
        /// </summary>
        private static IEnumerator LatchOn(Part end, Action place)
        {
            if (ArmState(end) == "Inactive") PressArmButton(end, "Enable");
            for (int attempt = 0; attempt < 3; attempt++)
            {
                place?.Invoke();
                IEnumerator wait = WaitUntil(() => ArmState(end) == "Approaching", ArmStateTimeoutSeconds, "the end to see the fixture");
                while (wait.MoveNext()) yield return wait.Current;
                InGameAssert.AreEqual("Approaching", ArmState(end), "the end sees the fixture");
                place?.Invoke();
                PressArmButton(end, "Capture");
                wait = WaitUntil(() => ArmState(end) == "Captured" || ArmState(end) == "Latch Failed",
                    ArmStateTimeoutSeconds, "the capture");
                while (wait.MoveNext()) yield return wait.Current;
                if (ArmState(end) == "Captured")
                {
                    PressArmButton(end, "Latch");
                    wait = WaitUntil(() => ArmState(end) == "Latched" || ArmState(end) == "Latch Failed",
                        ArmStateTimeoutSeconds, "the latches");
                    while (wait.MoveNext()) yield return wait.Current;
                }
                if (ArmState(end) == "Latched") yield break;
                ParsekLog.Info("TestRunner", "InfernalArms: try " + (attempt + 1).ToString(IC) + " ended " + ArmState(end));
            }
            InGameAssert.AreEqual("Latched", ArmState(end), "the end holds the fixture");
        }

        // ------------------------------------------------------------------ where things stand

        /// <summary>
        /// A port on its part: forward is out of the port, up is the mod's docking orientation. Two
        /// ports meet at zero degrees when they face each other with the same up.
        /// </summary>
        private static PartPose PortOnPart(Part part)
        {
            Transform node = part.FindModelTransform(PortTransformName);
            InGameAssert.IsNotNull(node, part.name + " has no " + PortTransformName);
            PartModule port = PortOf(part);
            var up = (Vector3)port.GetType().GetField("dockingOrientation").GetValue(port);
            Transform t = part.transform;
            return new PartPose
            {
                position = Quaternion.Inverse(t.rotation) * (node.position - t.position),
                rotation = Quaternion.Inverse(t.rotation)
                    * Quaternion.LookRotation(node.forward, node.TransformDirection(up)),
            };
        }

        private static PartPose Compose(PartPose outer, PartPose inner) => new PartPose
        {
            position = outer.position + outer.rotation * inner.position,
            rotation = outer.rotation * inner.rotation,
        };

        /// <summary>Where a part goes so that its port faces <paramref name="target"/>.</summary>
        private static PartPose FacingPort(PartPose target, PartPose ownPort, float gap)
        {
            Quaternion rotation = target.rotation * Quaternion.AngleAxis(180f, Vector3.up) * Quaternion.Inverse(ownPort.rotation);
            return new PartPose
            {
                rotation = rotation,
                position = target.position + target.rotation * Vector3.forward * gap - rotation * ownPort.position,
            };
        }

        /// <summary>Where a part goes so that its node sits on the parent's node.</summary>
        private static PartPose OnNode(PartPose parent, Part parentPrefab, string parentNode, Part own, string ownNode)
        {
            NodeOnPart(parentPrefab, parentNode, out Vector3 at, out Vector3 outward);
            NodeOnPart(own, ownNode, out Vector3 ownAt, out Vector3 ownOutward);
            Quaternion rotation = Quaternion.FromToRotation(ownOutward, -(parent.rotation * outward));
            return new PartPose
            {
                rotation = rotation,
                position = parent.position + parent.rotation * at - rotation * ownAt,
            };
        }

        private static void NodeOnPart(Part part, string id, out Vector3 position, out Vector3 outward)
        {
            AttachNode node = part.attachNodes.FirstOrDefault(n => n.id == id);
            InGameAssert.IsNotNull(node, part.name + " has no node " + id);
            position = node.position;
            outward = node.orientation;
            if (node.nodeTransform == null) return;
            // The mod's parts name a model transform for each node (Part.UpdateAttachNodes).
            position = part.transform.InverseTransformPoint(node.nodeTransform.position);
            outward = part.transform.InverseTransformDirection(node.nodeTransform.forward);
        }

        /// <summary>Puts the partner's fixture in front of our latching end, at our speed.</summary>
        private static void PlaceAtPort(Vessel partner, Part fixture, Part end)
        {
            var endPose = new PartPose { position = end.transform.position, rotation = end.transform.rotation };
            PartPose wanted = FacingPort(Compose(endPose, PortOnPart(end)), PortOnPart(fixture), CaptureGapMeters);
            Quaternion turn = wanted.rotation * Quaternion.Inverse(fixture.transform.rotation);
            partner.SetRotation(turn * partner.transform.rotation);
            Physics.SyncTransforms();
            partner.SetPosition(partner.transform.position + (wanted.position - fixture.transform.position));
            foreach (Part part in partner.parts)
            {
                if (part.rb == null) continue;
                part.rb.velocity = end.rb.velocity;
                part.rb.angularVelocity = Vector3.zero;
            }
            Physics.SyncTransforms();
        }

        /// <summary>
        /// Where the parts stand, seen from the core. A servo is looked at by the two halves of its
        /// mesh, which are all that is drawn of it: the part itself goes with the half it is not held
        /// by, so it changes sides when the arm changes the end it hangs by (the mod's "swap"), while
        /// the ghost keeps the part on its snapshot's side.
        /// </summary>
        private static Dictionary<string, PartPose> PosesFrom(Part core, List<Part> parts)
        {
            var poses = new Dictionary<string, PartPose>();
            foreach (Part part in parts)
            {
                poses[PoseKey(part, null)] = SeenFrom(core.transform, part.transform);
                PartModule servo = InfernalRoboticsGhostTests.ServoOf(part);
                if (servo == null) continue;
                bool swapped = IsHeldByMovingHalf(servo);
                // The mod exchanges these two fields when it swaps.
                poses[PoseKey(part, swapped ? MovingHalf : FixedHalf)] = SeenFrom(core.transform,
                    InfernalRoboticsGhostTests.MeshOf(servo, "fixedMeshTransform"));
                poses[PoseKey(part, swapped ? FixedHalf : MovingHalf)] = SeenFrom(core.transform,
                    InfernalRoboticsGhostTests.MeshOf(servo, "movingMeshTransform"));
            }
            return poses;
        }

        private const string FixedHalf = "fixed half";
        private const string MovingHalf = "moving half";

        private static string PoseKey(Part part, string half)
            => part.partInfo.name + " pid=" + part.persistentId.ToString(IC) + (half == null ? "" : " " + half);

        private static bool IsHeldByMovingHalf(PartModule servo)
        {
            FieldInfo swap = servo.GetType().GetField(InfernalRoboticsServo.SwapKey);
            InGameAssert.IsNotNull(swap, servo.moduleName + " has no " + InfernalRoboticsServo.SwapKey);
            return (bool)swap.GetValue(servo);
        }

        private static PartPose SeenFrom(Transform core, Transform t)
        {
            Quaternion inverse = Quaternion.Inverse(core.rotation);
            return new PartPose { position = inverse * (t.position - core.position), rotation = inverse * t.rotation };
        }

        private static void PlayArmTo(GhostCoOrbitalRig.LiveGhost ghost, double ut)
        {
            GhostPlaybackLogic.ApplyPartEvents(-1, ghost.Recording, ut, ghost.State);
            GhostPlaybackLogic.UpdateActiveRobotics(ghost.State, ut, null);
        }

        private static void CompareArm(GhostCoOrbitalRig.LiveGhost ghost, double ut, Part core, List<Part> arm,
            Dictionary<string, PartPose> live, string what)
        {
            PlayArmTo(ghost, ut);
            Transform ghostCore = GhostVisualBuilder.FindGhostPartTransform(ghost.State.ghost, core.persistentId);
            InGameAssert.IsNotNull(ghostCore, what + ": the ghost has the arm's core");
            var misses = new List<string>();
            float worstMetres = 0f, worstDegrees = 0f;
            foreach (Part part in arm)
            {
                Transform drawn = GhostVisualBuilder.FindGhostPartTransform(ghost.State.ghost, part.persistentId);
                InGameAssert.IsTrue(drawn != null && drawn.gameObject.activeSelf, what + ": the ghost shows " + part.partInfo.name);
                var pairs = new List<KeyValuePair<string, Transform>>();
                if (InfernalRoboticsGhostTests.ServoOf(part) == null)
                    pairs.Add(new KeyValuePair<string, Transform>(PoseKey(part, null), drawn));
                else
                {
                    InfernalJointGhostInfo joint = InfernalRoboticsGhostTests.JointOf(ghost, part, what);
                    bool swapped = joint.snapshot.swap;
                    pairs.Add(new KeyValuePair<string, Transform>(
                        PoseKey(part, swapped ? MovingHalf : FixedHalf), joint.parentHalf.mesh));
                    pairs.Add(new KeyValuePair<string, Transform>(
                        PoseKey(part, swapped ? FixedHalf : MovingHalf), joint.ownHalf.mesh));
                }
                foreach (KeyValuePair<string, Transform> pair in pairs)
                {
                    PartPose shown = SeenFrom(ghostCore, pair.Value), expected = live[pair.Key];
                    float off = (shown.position - expected.position).magnitude;
                    float turned = Quaternion.Angle(shown.rotation, expected.rotation);
                    worstMetres = Mathf.Max(worstMetres, off);
                    worstDegrees = Mathf.Max(worstDegrees, turned);
                    if (off > ArmPoseMeters || turned > ArmPoseDegrees)
                        misses.Add(string.Format(IC, "{0} off {1:F3} m {2:F1} deg", pair.Key, off, turned));
                }
            }
            ParsekLog.Info("TestRunner", string.Format(IC, "InfernalArms walking arm, {0}: worst {1:F3} m {2:F2} deg, misses={3} {4}",
                what, worstMetres, worstDegrees, misses.Count, string.Join("; ", misses.ToArray())));
            InGameAssert.IsTrue(misses.Count == 0, what + ": " + string.Join("; ", misses.ToArray()));
        }

        // ------------------------------------------------------------------ pictures

        /// <summary>
        /// One picture per view, the real arm left and the ghost right, through one camera that
        /// stands the same way to both cores: <c>Screenshots/&lt;label&gt;-&lt;view&gt;.png</c>, which
        /// the harness keeps with the run. For a reader: the pictures decide nothing.
        /// </summary>
        private static void PhotographArm(GhostCoOrbitalRig.LiveGhost ghost, Part core, List<Part> arm, string label)
        {
            const int Tile = 640;
            GameObject root = ghost.State.ghost;
            Transform ghostCore = GhostVisualBuilder.FindGhostPartTransform(root, core.persistentId);
            InGameAssert.IsNotNull(ghostCore, "the ghost has the arm's core");
            Vector3 rootPosition = root.transform.position;
            Quaternion rootRotation = root.transform.rotation;
            bool rootActive = root.activeSelf;
            int written = 0;
            string error = null;
            PartParityCapture capture = null;
            try
            {
                root.SetActive(true);
                Quaternion turn = core.transform.rotation * Quaternion.Inverse(ghostCore.rotation);
                root.transform.rotation = turn * root.transform.rotation;
                root.transform.position += core.transform.position - ghostCore.position;

                List<Renderer> ghostSide = DrawnMeshes(root);
                List<Renderer> realSide = arm.SelectMany(p => DrawnMeshes(p.gameObject)).Distinct().Except(ghostSide).ToList();
                var box = new PartParityAabb();
                int mask = 0;
                foreach (Renderer r in realSide.Concat(ghostSide))
                {
                    mask |= 1 << r.gameObject.layer;
                    Bounds b = r.bounds;
                    for (int corner = 0; corner < 8; corner++)
                    {
                        Vector3 at = core.transform.InverseTransformPoint(b.center + Vector3.Scale(b.extents, new Vector3(
                            (corner & 1) == 0 ? -1f : 1f, (corner & 2) == 0 ? -1f : 1f, (corner & 4) == 0 ? -1f : 1f)));
                        var point = new double[] { at.x, at.y, at.z };
                        box.Encapsulate(PartParityAabb.FromMinMax(point, point));
                    }
                }
                InGameAssert.IsFalse(box.IsEmpty, "the arm is drawn");

                capture = PartParityCapture.Create(Tile);
                List<Renderer> all = UnityEngine.Object.FindObjectsOfType<Renderer>().ToList();
                string dir = Path.Combine(KSPUtil.ApplicationRootPath ?? string.Empty, TestCommandCaptureScreenshot.ScreenshotsDirName);
                Directory.CreateDirectory(dir);
                foreach (string view in ArmViews)
                {
                    PartParityViewShot shot = capture.CaptureView(core.transform, box,
                        PartParityCaptureMath.OrthoSize(box.Extents()), view, all, realSide, ghostSide, mask);
                    if (shot.Error != null)
                    {
                        error = view + ": " + shot.Error;
                        continue;
                    }
                    FileIOUtils.SafeWriteBytes(PartParityPng.EncodeRgba(Tile * 2, Tile, SideBySide(shot.Real, shot.Ghost, Tile)),
                        Path.Combine(dir, TestCommandCaptureScreenshot.FileNameFor(label + "-" + view)), "TestRunner");
                    written++;
                }
                ParsekLog.Info("TestRunner", string.Format(IC, "InfernalArms pictures: label={0} written={1} realMeshes={2} ghostMeshes={3} {4}",
                    label, written, realSide.Count, ghostSide.Count, error ?? ""));
            }
            finally
            {
                capture?.Dispose();
                root.transform.SetPositionAndRotation(rootPosition, rootRotation);
                root.SetActive(rootActive);
            }
        }

        private static readonly string[] ArmViews =
        {
            TestCommandPartParitySweep.ViewSideA, TestCommandPartParitySweep.ViewSideB, TestCommandPartParitySweep.ViewHero,
        };

        private static List<Renderer> DrawnMeshes(GameObject root)
            => root.GetComponentsInChildren<Renderer>(false)
                .Where(r => r.enabled && (r is MeshRenderer || r is SkinnedMeshRenderer)).ToList();

        /// <summary>Two square RGBA tiles over a grey ground, the second right of the first.</summary>
        private static byte[] SideBySide(byte[] left, byte[] right, int tile)
        {
            const int Ground = 60;
            var image = new byte[tile * tile * 8];
            for (int side = 0; side < 2; side++)
            {
                byte[] from = side == 0 ? left : right;
                for (int y = 0; y < tile; y++)
                    for (int x = 0; x < tile; x++)
                    {
                        int i = (y * tile + x) * 4, o = (y * tile * 2 + side * tile + x) * 4;
                        int alpha = side == 1 && x < 2 ? 0 : from[i + 3];
                        for (int c = 0; c < 3; c++)
                            image[o + c] = (byte)((from[i + c] * alpha + Ground * (255 - alpha)) / 255);
                        image[o + 3] = 255;
                    }
            }
            return image;
        }

        // ------------------------------------------------------------------ the craft

        private static void FillElectricCharge(Vessel vessel)
        {
            foreach (Part part in vessel.parts)
                foreach (PartResource r in part.Resources)
                    if (r.resourceName == "ElectricCharge") r.amount = r.maxAmount;
        }

        private static ConfigNode PartNodeAt(
            string name, uint id, int parent, PartPose pose, Dictionary<string, int> stack)
        {
            ConfigNode node = GhostCoOrbitalRig.AuthorPartNode(
                PartLoader.getPartInfoByName(name), id, parent, pose.position, stack, null, null);
            node.SetValue("rotation", KSPUtil.WriteQuaternion(pose.rotation), true);
            return node;
        }

        /// <summary>A probe core with one latching end or grapple fixture on top.</summary>
        private static ConfigNode[] AuthorPortRig(string portPart)
        {
            List<uint> ids = GhostCoOrbitalRig.UniqueFlightIds(2);
            var core = new PartPose { rotation = Quaternion.identity };
            PartPose port = OnNode(core, PrefabPart(CommandPartName), "top", PrefabPart(portPart), LeaveNode);
            return new[]
            {
                PartNodeAt(CommandPartName, ids[0], 0, core, new Dictionary<string, int> { { "top", 1 } }),
                PartNodeAt(portPart, ids[1], 0, port, new Dictionary<string, int> { { LeaveNode, 0 } }),
            };
        }

        /// <summary>
        /// Probe core, grapple fixture on top, and on it an arm built docked in the editor: latching
        /// end, hinge, latching end. The second fixture is held out in front of the far end by the
        /// core, so that the end can take hold of it without moving.
        /// </summary>
        private static ConfigNode[] AuthorWalkingArm()
        {
            List<uint> ids = GhostCoOrbitalRig.UniqueFlightIds(6);
            Part end = PrefabPart(LatchingEndPart), fixture = PrefabPart(GrapplePart), hinge = PrefabPart(ArmHingePart);
            var core = new PartPose { rotation = Quaternion.identity };
            PartPose near = OnNode(core, PrefabPart(CommandPartName), "top", fixture, LeaveNode);
            PartPose first = FacingPort(Compose(near, PortOnPart(fixture)), PortOnPart(end), 0f);
            PartPose joint = OnNode(first, end, LeaveNode, hinge, "bottom");
            PartPose second = OnNode(joint, hinge, "top", end, LeaveNode);
            PartPose far = FacingPort(Compose(second, PortOnPart(end)), PortOnPart(fixture), 0f);
            var nodes = new[]
            {
                PartNodeAt(CommandPartName, ids[0], 0, core, new Dictionary<string, int> { { "top", 1 } }),
                PartNodeAt(GrapplePart, ids[1], 0, near,
                    new Dictionary<string, int> { { LeaveNode, 0 }, { PortTransformName, 2 } }),
                PartNodeAt(LatchingEndPart, ids[2], 1, first,
                    new Dictionary<string, int> { { PortTransformName, 1 }, { LeaveNode, 3 } }),
                PartNodeAt(ArmHingePart, ids[3], 2, joint, new Dictionary<string, int> { { "bottom", 2 }, { "top", 4 } }),
                PartNodeAt(LatchingEndPart, ids[4], 3, second, new Dictionary<string, int> { { LeaveNode, 3 } }),
                PartNodeAt(GrapplePart, ids[5], 0, far, null),
            };
            nodes[5].SetValue("srfN", "srfAttach, 0", true);
            nodes[5].SetValue("attm", "1", true);
            return nodes;
        }
    }
}
