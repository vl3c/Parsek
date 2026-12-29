using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Parsek.Logistics;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// How a KAS (Kerbal Attachment System) link between two ships reads while one of them is being
    /// recorded (todo KAS-LINK-READS-AS-DOCK). A link in the default "attached" mode is a physics
    /// joint and nothing else; in "docked" mode KAS calls stock's <c>Part.Couple</c>, so the two
    /// ships are one until the mode is switched back (<c>Part.Undock</c>). Skips without the mod.
    /// </summary>
    public sealed partial class RouteDockCaptureInGameTest
    {
        private const string KasCategory = "KasLinks";
        private const string KasSourcePart = "KAS.TJ1";
        private const string KasTargetPart = "KAS.JS1";
        private const string KasLinkType = "MdStrut";
        private const string KasProducerLine = "OnPartCouple producer classified: kind=";
        // The two link heads stand on the sides of a probe core, both pointing along its up axis.
        private const float KasHeadSide = 0.6f;
        private const float KasHeadHeight = 0.3f;
        // TJ1 takes 0.80 to 2.16 m between its anchors; the cores then stand this far apart
        // (two heads of 0.30 + 0.036 node + 0.125 anchor each, and 1.5 m of pipe).
        private const float KasCoreDistance = 2.42f;
        private const float KasWatchSeconds = 2f;

        [InGameTest(Category = KasCategory, Scene = GameScenes.FLIGHT,
            RestoreBatchFlightBaselineAfterExecution = true,
            Description = "A KAS pipe to a probe is no dock while it is only attached; docked it is one merge of unknown kind, and undocked the probe gets its own recording")]
        public IEnumerator AKasPipeToASmallerShip() => KasLinkCell("kas-small", VesselType.Probe, false);

        [InGameTest(Category = KasCategory, Scene = GameScenes.FLIGHT,
            RestoreBatchFlightBaselineAfterExecution = true,
            Description = "The same pipe to a station, which KAS makes the owner of the docked pair: the recorded ship is the one absorbed")]
        public IEnumerator AKasPipeToAStation() => KasLinkCell("kas-station", VesselType.Station, false);

        [InGameTest(Category = KasCategory, Scene = GameScenes.FLIGHT,
            RestoreBatchFlightBaselineAfterExecution = true,
            Description = "A second pipe set to docked does not hold the ships together when the player undocks the first: one split, as with one pipe")]
        public IEnumerator UndockingOneOfTwoKasPipesPartsTheShips() => KasLinkCell("kas-two-undock", VesselType.Probe, true);

        [InGameTest(Category = KasCategory, Scene = GameScenes.FLIGHT,
            RestoreBatchFlightBaselineAfterExecution = true,
            Description = "When the docked pipe breaks off, KAS joins the ships again through the second one in the same frame: they stay one recorded ship")]
        public IEnumerator ASecondKasPipeHoldsWhenTheFirstBreaks() => KasLinkCell("kas-two-break", VesselType.Probe, true, true);

        private static IEnumerator KasLinkCell(string name, VesselType partnerType, bool secondPipe, bool breakFirst = false)
        {
            if (PrefabPart(KasSourcePart) == null || PrefabPart(KasTargetPart) == null)
                InGameAssert.Skip("KAS is not installed");
            var ctx = new CellContext(name);
            IEnumerator pre = ctx.Begin(needsCargo: false);
            while (pre.MoveNext()) yield return pre.Current;
            try
            {
                Vessel ours = null, partner = null;
                IEnumerator own = ctx.SpawnTwoPartRig(KasSourcePart, "ours", VesselType.Probe, 20.0, v => ours = v);
                while (own.MoveNext()) yield return own.Current;
                Part ourCore = ours.rootPart;
                ctx.CoupleToTransport(ourCore);
                IEnumerator other = ctx.SpawnTwoPartRig(KasTargetPart, "partner", partnerType, 60.0, v => partner = v);
                while (other.MoveNext()) yield return other.Current;
                Part partnerCore = partner.rootPart;
                List<Part> sources = HeadsOf(ctx.ActiveVessel, KasSourcePart), targets = HeadsOf(partner, KasTargetPart);
                InGameAssert.IsTrue(sources.Count == 2 && targets.Count == 2, "both rigs have their two pipe heads");

                IEnumerator rec = ctx.StartRecordingAndWait();
                while (rec.MoveNext()) yield return rec.Current;
                string recordingBefore = ctx.Tree.ActiveRecordingId;
                int branchesBefore = ctx.Tree.BranchPoints.Count;

                // ----- attached: a physics joint only -----
                int mark = ctx.CapturedCount;
                PlaceFacing(partner, ourCore);
                PartModule first = LinkKasPipe(sources[0], targets);
                IEnumerator pause = Wait(KasWatchSeconds);
                while (pause.MoveNext()) yield return pause.Current;
                InGameAssert.IsTrue(KasBool(first, "isLinked"), "the pipe holds");
                InGameAssert.IsTrue(sources[0].vessel != targets[0].vessel, "an attached pipe leaves two ships");
                InGameAssert.IsFalse(ctx.FindFrom(mark, l => l.Contains(KasProducerLine)), "an attached pipe is no dock");
                InGameAssert.IsTrue(ctx.Flight.IsRecording && ctx.Tree.ActiveRecordingId == recordingBefore
                    && ctx.Tree.BranchPoints.Count == branchesBefore, "an attached pipe changes nothing in the recording");

                // ----- docked: one ship -----
                mark = ctx.CapturedCount;
                SetKasDocked(first, true);
                IEnumerator dock = WaitUntil(() => ctx.Flight.IsRecording && ctx.Tree.BranchPoints.Count > branchesBefore,
                    CoupleEventTimeoutSeconds, "the KAS dock merge");
                while (dock.MoveNext()) yield return dock.Current;
                InGameAssert.IsTrue(sources[0].vessel == targets[0].vessel, "a docked pipe makes one ship");
                InGameAssert.IsTrue(ctx.FindFrom(mark, l => l.Contains(KasProducerLine + RouteConnectionKind.Unknown)),
                    "a KAS dock is of unknown kind");
                AssertBranch(ctx, branchesBefore, BranchPointType.Dock, "the docked pipe");
                string merged = ctx.Tree.ActiveRecordingId;
                InGameAssert.IsTrue(merged != recordingBefore, "the docked pair has its own recording");
                List<RouteConnectionWindow> windows = ctx.Tree.Recordings[merged].RouteConnectionWindows;
                InGameAssert.IsTrue(windows == null || windows.All(w => w.TransferKind == RouteConnectionKind.Unknown),
                    "no supply route may take a KAS pipe for a docking port");
                pause = Wait(KasWatchSeconds);
                while (pause.MoveNext()) yield return pause.Current;

                if (secondPipe)
                {
                    PartModule second = LinkKasPipe(sources[1], targets, docked: true);
                    pause = Wait(1f);
                    while (pause.MoveNext()) yield return pause.Current;
                    InGameAssert.IsTrue(KasBool(second, "isLinked"), "the second pipe holds");
                }

                int branchesDocked = ctx.Tree.BranchPoints.Count;
                mark = ctx.CapturedCount;
                if (breakFirst)
                {
                    // KAS looks for another docked link on onPartDeCoupleNewVesselComplete, which stock
                    // fires from Part.decouple and never from the Part.Undock of the menu button.
                    // The far head is whichever target the pipe took, on either side of the coupling.
                    Part child = targets.Contains(sources[0].parent) ? sources[0]
                        : sources[0].children.FirstOrDefault(targets.Contains);
                    InGameAssert.IsNotNull(child, "the first pipe couples the ships");
                    child.decouple();
                    pause = Wait(KasWatchSeconds);
                    while (pause.MoveNext()) yield return pause.Current;
                    InGameAssert.IsTrue(sources[0].vessel == targets[0].vessel, "the second pipe keeps one ship");
                    InGameAssert.IsTrue(ctx.FindFrom(mark, l => l.Contains(KasProducerLine)), "KAS joined the ships again");
                    List<BranchPoint> added = ctx.Tree.BranchPoints.Skip(branchesDocked).ToList();
                    InGameAssert.IsTrue(ctx.Flight.IsRecording && ctx.Tree.ActiveRecordingId != null
                        && ctx.Tree.Recordings[ctx.Tree.ActiveRecordingId].VesselPersistentId == ctx.ActiveVessel.persistentId
                        && (added.Count == 0 || added[added.Count - 1].Type == BranchPointType.Dock),
                        "the joined ship is still recorded: recording=" + ctx.Flight.IsRecording
                        + " same=" + (ctx.Tree.ActiveRecordingId == merged)
                        + " new branches=" + string.Join(",", added.Select(b => b.Type.ToString()).ToArray()));
                    Pass(ctx, partnerType, secondPipe);
                    yield break;
                }
                // ----- undocked: KAS keeps the joint, the ships are two again -----
                SetKasDocked(first, false);
                IEnumerator undock = WaitUntil(() => ctx.Flight.IsRecording && ctx.Tree.BranchPoints.Count > branchesDocked,
                    UndockEventTimeoutSeconds, "the KAS undock split");
                while (undock.MoveNext()) yield return undock.Current;
                InGameAssert.IsTrue(sources[0].vessel != targets[0].vessel, "an undocked pipe leaves two ships");
                AssertBranch(ctx, branchesDocked, BranchPointType.Undock, "the undocked pipe");
                InGameAssert.AreEqual(2, ctx.Tree.BranchPoints[branchesDocked].ChildRecordingIds.Count,
                    "each ship goes on in its own recording");
                InGameAssert.IsTrue(KasBool(first, "isLinked"), "the pipe itself still holds");
                InGameAssert.IsTrue(FlightGlobals.ActiveVessel == ourCore.vessel || FlightGlobals.ActiveVessel == partnerCore.vessel,
                    "the player is on one of the two");
                pause = Wait(KasWatchSeconds);
                while (pause.MoveNext()) yield return pause.Current;
                InGameAssert.AreEqual(branchesDocked + 1, ctx.Tree.BranchPoints.Count, "one undock is one split");
                Pass(ctx, partnerType, secondPipe);
            }
            finally
            {
                ctx.Teardown();
            }
        }

        private static void Pass(CellContext ctx, VesselType partnerType, bool secondPipe)
            => ParsekLog.Info("TestRunner", "KasLinks " + ctx.CellName + ": partner=" + partnerType
                + " secondPipe=" + secondPipe + " branches=" + string.Join(",", ctx.Tree.BranchPoints
                    .Select(b => b.Type.ToString()).ToArray()) + " recordings=" + ctx.Tree.Recordings.Count.ToString(IC));

        private static void AssertBranch(CellContext ctx, int index, BranchPointType type, string what)
        {
            InGameAssert.IsTrue(ctx.Tree.BranchPoints.Count == index + 1, what + ": exactly one new branch, got "
                + (ctx.Tree.BranchPoints.Count - index).ToString(IC));
            InGameAssert.AreEqual(type, ctx.Tree.BranchPoints[index].Type, what);
        }

        private static IEnumerator Wait(float seconds)
        {
            for (float until = Time.time + seconds; Time.time < until;) yield return null;
        }

        private static List<Part> HeadsOf(Vessel vessel, string partName)
            => vessel.parts.Where(p => p.partInfo.name == partName).ToList();

        /// <summary>Puts the partner in front of our core, upside down, at our speed.</summary>
        private static void PlaceFacing(Vessel partner, Part ourCore)
        {
            Transform ours = ourCore.transform;
            partner.SetRotation(ours.rotation * Quaternion.AngleAxis(180f, Vector3.forward));
            partner.SetPosition(ours.position + ours.up * KasCoreDistance);
            foreach (Part part in partner.parts)
            {
                if (part.rb == null) continue;
                part.rb.velocity = ourCore.rb.velocity;
                part.rb.angularVelocity = Vector3.zero;
            }
            Physics.SyncTransforms();
        }

        /// <summary>Links the source head to the target head nearest to it and returns the source module.</summary>
        private static PartModule LinkKasPipe(Part source, List<Part> targets, bool docked = false,
            string sourceModule = "KASLinkSourceInteractive", string linkType = KasLinkType)
        {
            PartModule from = KasModule(source, sourceModule, linkType);
            Part nearest = targets.OrderBy(t => (t.transform.position - source.transform.position).sqrMagnitude).First();
            PartModule to = KasModule(nearest, "KASLinkTargetBase", linkType);
            if (docked) SetKasDocked(from, true);
            MethodInfo link = from.GetType().GetMethods().First(m => m.Name == "LinkToTarget" && m.GetParameters().Length == 2);
            object actor = Enum.Parse(link.GetParameters()[0].ParameterType, "API");
            InGameAssert.IsTrue((bool)link.Invoke(from, new object[] { actor, to }),
                "KAS refused the link (its reason is in the log), heads "
                + (nearest.transform.position - source.transform.position).magnitude.ToString("F2", IC) + " m apart");
            return from;
        }

        private static PartModule KasModule(Part part, string moduleName, string linkType)
        {
            PartModule module = part.Modules.Cast<PartModule>().FirstOrDefault(m => m.moduleName == moduleName
                && (string)KasValue(m, "cfgLinkType") == linkType);
            InGameAssert.IsNotNull(module, part.partInfo.name + " has no " + moduleName + " for " + linkType);
            return module;
        }

        private static object KasValue(object owner, string property)
        {
            PropertyInfo info = owner.GetType().GetProperty(property);
            InGameAssert.IsNotNull(info, owner.GetType().Name + " has no " + property);
            return info.GetValue(owner, null);
        }

        private static bool KasBool(object owner, string property) => (bool)KasValue(owner, property);

        /// <summary>The "docked mode" button of the pipe's menu.</summary>
        private static void SetKasDocked(PartModule source, bool docked)
        {
            object joint = KasValue(source, "linkJoint");
            MethodInfo set = joint.GetType().GetMethod("SetCoupleOnLinkMode");
            InGameAssert.IsNotNull(set, "the KAS joint has SetCoupleOnLinkMode");
            InGameAssert.IsTrue((bool)set.Invoke(joint, new object[] { docked }), "KAS refused the docked mode " + docked);
        }

        private sealed partial class CellContext
        {
            /// <summary>A probe core with two of one part on its sides, such as two pipe heads.</summary>
            internal IEnumerator SpawnTwoPartRig(string headPart, string label, VesselType type, double offset,
                Action<Vessel> onLive, Action<ConfigNode, string> customize = null)
            {
                List<uint> ids = GhostCoOrbitalRig.UniqueFlightIds(3);
                var nodes = new ConfigNode[3];
                nodes[0] = GhostCoOrbitalRig.AuthorPartNode(PartLoader.getPartInfoByName(CommandPartName), ids[0], 0,
                    Vector3.zero, null, null, null);
                for (int i = 1; i < nodes.Length; i++)
                {
                    nodes[i] = GhostCoOrbitalRig.AuthorPartNode(PartLoader.getPartInfoByName(headPart), ids[i], 0,
                        new Vector3(i == 1 ? KasHeadSide : -KasHeadSide, KasHeadHeight, 0f), null, null, customize);
                    nodes[i].SetValue("srfN", "srfAttach, 0", true);
                    nodes[i].SetValue("attm", "1", true);
                }
                return SpawnRig(nodes, label, type, offset, onLive);
            }

            /// <summary>Spawns the authored parts near the recorded ship and waits until they are live.</summary>
            internal IEnumerator SpawnRig(
                ConfigNode[] nodes, string label, VesselType type, double offset, Action<Vessel> onLive)
            {
                Orbit o = ActiveVessel.orbit;
                ConfigNode vessel = ProtoVessel.CreateVesselNode(RunId + "-" + label, type,
                    new Orbit(o.inclination, o.eccentricity, o.semiMajorAxis, o.LAN, o.argumentOfPeriapsis,
                        o.meanAnomalyAtEpoch, o.epoch, o.referenceBody), 0, nodes);
                uint pid = GhostCoOrbitalRig.SpawnCoOrbital(vessel, ActiveVessel, offset, RunId + "-" + label, "TestRunner");
                if (pid == 0) InGameAssert.Skip("the " + label + " rig could not be spawned");
                Vessel live = null;
                IEnumerator wait = WaitForSpawnedVesselLive(pid, label, v => live = v);
                while (wait.MoveNext()) yield return wait.Current;
                if (live == null) InGameAssert.Skip("the " + label + " rig never loaded");
                spawnedVessels.Add(live);
                // KAS, Infernal Robotics and Impact! set their modules up in the first frames.
                for (int i = 0; i < 10; i++) yield return null;
                onLive(live);
            }

            internal void CoupleToTransport(Part root)
            {
                root.Couple(ActiveVessel.rootPart);
                InGameAssert.AreEqual(ActiveVessel, root.vessel, "the rig belongs to the recorded ship");
                attachedRoots.Add(root);
            }
        }
    }
}
