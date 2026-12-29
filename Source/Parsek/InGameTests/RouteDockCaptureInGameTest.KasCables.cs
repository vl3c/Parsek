using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// A link of the mod KAS between the recorded ship and another one: written when made and when
    /// broken, and the replayed picture of it, made from what was written, stands exactly on the mod's
    /// own (design docs/parsek-flight-recorder-design.md section 4.17). Skips without the mod.
    /// </summary>
    public sealed partial class RouteDockCaptureInGameTest
    {
        private const string KasCableCategory = "GhostKasLinks";
        private const float KasPlaceTolerance = 0.01f;
        private const float KasAngleTolerance = 1f;

        [InGameTest(Category = KasCableCategory, Scene = GameScenes.FLIGHT,
            RestoreBatchFlightBaselineAfterExecution = true,
            Description = "A KAS telescopic pipe is recorded when linked and unlinked, and drawn joint for joint as the mod draws it")]
        public IEnumerator AKasPipeIsRecordedAndDrawnAsItIs()
            => KasCableCell("kas-pipe", KasSourcePart, "KASLinkSourceInteractive", KasLinkType, "telescopicPipe");

        [InGameTest(Category = KasCableCategory, Scene = GameScenes.FLIGHT,
            RestoreBatchFlightBaselineAfterExecution = true,
            Description = "The same for the steel cable of a KAS winch, with its connector on the far part")]
        public IEnumerator AKasWinchCableIsRecordedAndDrawnAsItIs()
            => KasCableCell("kas-winch", "KAS.W1", "KASLinkWinch", "MdCable", "mediumCableRenderer");

        [InGameTest(Category = KasCableCategory, Scene = GameScenes.FLIGHT,
            RestoreBatchFlightBaselineAfterExecution = true,
            Description = "The same for the hose of a KAS resource station")]
        public IEnumerator AKasHoseIsRecordedAndDrawnAsItIs()
            => KasCableCell("kas-hose", "KAS.RTS1", "KASLinkResourceConnector", "MdHose", "mediumCableRenderer");

        private static IEnumerator KasCableCell(string name, string sourcePart, string sourceModule, string linkType, string renderer)
        {
            if (PrefabPart(sourcePart) == null || PrefabPart(KasTargetPart) == null) InGameAssert.Skip("KAS is not installed");
            var ctx = new CellContext(name);
            IEnumerator step = ctx.Begin(needsCargo: false);
            while (step.MoveNext()) yield return step.Current;
            KasLinkVisual drawn = null;
            try
            {
                Vessel ours = null, partner = null;
                step = ctx.SpawnTwoPartRig(sourcePart, "ours", VesselType.Probe, 20.0, v => ours = v);
                while (step.MoveNext()) yield return step.Current;
                Part ourCore = ours.rootPart;
                ctx.CoupleToTransport(ourCore);
                step = ctx.SpawnTwoPartRig(KasTargetPart, "partner", VesselType.Probe, 60.0, v => partner = v);
                while (step.MoveNext()) yield return step.Current;
                List<Part> sources = HeadsOf(ctx.ActiveVessel, sourcePart), targets = HeadsOf(partner, KasTargetPart);
                InGameAssert.IsTrue(sources.Count == 2 && targets.Count == 2, "both rigs have their two heads");
                step = ctx.StartRecordingAndWait();
                while (step.MoveNext()) yield return step.Current;
                // The recorder's first look says what is linked already; the link comes after it.
                step = Wait(1f);
                while (step.MoveNext()) yield return step.Current;

                int mark = ctx.CapturedCount;
                PlaceFacing(partner, ourCore);
                // Aside, so the joints of the pipe have to turn: straight ahead their twist is left to rounding.
                partner.SetPosition(partner.transform.position + ourCore.transform.right * 0.3f);
                Physics.SyncTransforms();
                PartModule link = LinkKasPipe(sources[0], targets, false, sourceModule, linkType);
                string look = sourcePart + "/" + renderer;
                step = WaitForLine(ctx, mark, l => l.Contains("Cable: CableHeld") && l.Contains(" mod=kas;")
                    && l.Contains(";farShip=" + partner.persistentId.ToString(IC) + ":") && l.Contains(";look=" + look + ";new=1"),
                    "the link in the recording");
                while (step.MoveNext()) yield return step.Current;

                yield return new WaitForEndOfFrame();
                CableState state = LiveCables.At(Planetarium.GetUniversalTime() + 1.0, out _)
                    .Single(c => c.mod == CableTrack.Kas && c.look == look).SeenFrom(true);
                InGameAssert.IsTrue(CableTrack.TryParse(CableTrack.Format(state), out CableState written), "it reads back");
                Part far = targets.Single(t => t.persistentId == written.far.partPid);
                object live = KasValue(link, "linkRenderer");
                live.GetType().GetMethod("UpdateLink").Invoke(live, null);
                drawn = KasLinkVisual.Build(written.look);
                InGameAssert.IsNotNull(drawn, "nothing built for " + written.look);
                drawn.Show(sources[0].transform, false, KasNodePose.Of(written.near, sources[0].transform, null),
                    KasNodePose.Of(written.far, far.transform, null));
                if (linkType == KasLinkType)
                    CompareKasPieces(name, GhostKerbalRig.FindBelow(sources[0].transform, "srcPartJoint"), KasDrawn("srcPartJoint"));
                else
                {
                    MethodInfo meshOf = live.GetType().GetMethod("GetMeshByName");
                    var connector = (Transform)meshOf.Invoke(live, new object[] { "targetNodeModel" });
                    CompareKasPieces(name, connector, KasDrawn(connector.name));
                    CompareKasTube(name, (Transform)meshOf.Invoke(live, new object[] { "pipeModel" }));
                }
                drawn.Destroy();
                drawn = null;

                mark = ctx.CapturedCount;
                MethodInfo unlink = link.GetType().GetMethod("BreakCurrentLink");
                unlink.Invoke(link, new[] { Enum.Parse(unlink.GetParameters()[0].ParameterType, "API") });
                step = WaitForLine(ctx, mark, l => l.Contains("Cable: CableReleased") && l.Contains("cable=kas|"), "the end of the link in the recording");
                while (step.MoveNext()) yield return step.Current;
                ParsekLog.Info("TestRunner", "KAS link recorded and drawn: " + look);
            }
            finally
            {
                drawn?.Destroy();
                ctx.Teardown();
            }
        }

        private static Transform KasDrawn(string piece)
        {
            GameObject root = GameObject.Find("Parsek_GhostKasLink");
            Transform found = root != null ? GhostKerbalRig.FindBelow(root.transform, piece) : null;
            InGameAssert.IsNotNull(found, "not drawn: " + piece);
            return found;
        }

        /// <summary>Every piece of the drawn copy against the same piece of the real one.</summary>
        private static void CompareKasPieces(string name, Transform real, Transform copy)
        {
            Transform[] was = real.GetComponentsInChildren<MeshRenderer>(true).Select(r => r.transform).ToArray();
            Transform[] now = copy.GetComponentsInChildren<MeshRenderer>(true).Select(r => r.transform).ToArray();
            float off = 0f, turned = 0f;
            int compared = 0;
            foreach (Transform piece in was)
            {
                // The mod adds a ball at the joint of a tube only while it is linked.
                Transform same = now.FirstOrDefault(t => PathTo(t, copy) == PathTo(piece, real));
                if (same == null && piece.name == "pipeSphere") continue;
                InGameAssert.IsNotNull(same, "the copy has no " + PathTo(piece, real));
                off = Math.Max(off, (same.position - piece.position).magnitude);
                turned = Math.Max(turned, Quaternion.Angle(same.rotation, piece.rotation));
                InGameAssert.IsTrue((same.lossyScale - piece.lossyScale).magnitude < 0.01f, "another size: " + PathTo(piece, real));
                compared++;
            }
            ParsekLog.Info("TestRunner", string.Format(IC, "KasLinks {0}: pieces={1} off={2:F4} turned={3:F2}", name, compared, off, turned));
            InGameAssert.IsTrue(compared > 0 && off < KasPlaceTolerance && turned < KasAngleTolerance,
                string.Format(IC, "pieces={0} off={1:F3} m, turned={2:F1} deg", compared, off, turned));
        }

        private static string PathTo(Transform piece, Transform from)
        {
            string path = "";
            for (Transform t = piece; t != null && t != from; t = t.parent) path = "/" + t.name + path;
            return path;
        }

        private static void CompareKasTube(string name, Transform pipe)
        {
            GameObject tube = GameObject.Find("Parsek_GhostKasTube");
            InGameAssert.IsNotNull(tube, "no tube drawn");
            // The ends and the thickness, not the boxes around them: those depend on how each mesh is turned.
            Bounds real = pipe.GetComponent<MeshFilter>().sharedMesh.bounds;
            Vector3 realA = pipe.TransformPoint(new Vector3(0f, 0f, -real.extents.z)), realB = pipe.TransformPoint(new Vector3(0f, 0f, real.extents.z));
            Vector3[] rings = tube.GetComponent<MeshFilter>().sharedMesh.vertices;
            int sides = rings.Length / 2 - 1;
            Vector3 a = Vector3.zero, b = Vector3.zero;
            for (int i = 0; i < sides; i++)
            {
                a += tube.transform.TransformPoint(rings[i]) / sides;
                b += tube.transform.TransformPoint(rings[sides + 1 + i]) / sides;
            }
            float off = Math.Min(Math.Max((a - realA).magnitude, (b - realB).magnitude), Math.Max((a - realB).magnitude, (b - realA).magnitude));
            float thick = 2f * (tube.transform.TransformPoint(rings[0]) - a).magnitude, realThick = 2f * real.extents.x * pipe.lossyScale.x;
            Material was = pipe.GetComponent<MeshRenderer>().sharedMaterial, now = tube.GetComponent<MeshRenderer>().sharedMaterial;
            ParsekLog.Info("TestRunner", string.Format(IC, "KasLinks {0}: tube off={1:F4} thick={2:F4}/{3:F4} length={4:F3} repeats={5:F2}",
                name, off, thick, realThick, (b - a).magnitude, was.mainTextureScale.y));
            InGameAssert.IsTrue(off < KasPlaceTolerance && Math.Abs(thick - realThick) < 0.002f, "the tube is elsewhere or of another thickness");
            InGameAssert.IsTrue(was.mainTexture != null && now.mainTexture == was.mainTexture && now.shader == was.shader, "the tube looks different");
        }
    }
}
