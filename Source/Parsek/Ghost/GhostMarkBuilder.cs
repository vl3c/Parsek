using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>Lays Losket's marks over the meshes of a ghost that is being built (<see cref="GhostMarks"/>
    /// shows them). Apart from that component, so the playback state does not lead back to the builder.</summary>
    internal static class GhostMarkBuilder
    {
        private static readonly GhostMarkKind[] Kinds = { GhostMarkKind.Scorch, GhostMarkKind.Soot, GhostMarkKind.Dust };

        /// <summary>Lays the marks a row ever has over the ghost's meshes, unseen until
        /// <see cref="GhostMarks.Advance(double, double)"/>. Called on a ghost that is built but still hidden.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void AttachAll(PendingGhostVisualBuild build, IPlaybackTrajectory traj)
        {
            // The mod draws in flight and in the editor, not at the Space Center or in the Tracking Station.
            if (traj == null || !HighLogic.LoadedSceneIsFlight || !LosketBinding.IsUsable) return;
            try
            {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                GhostMarkPlan plan = GhostMarkSource.For(traj);
                if (plan == null) return;
                GhostMarks ghost = null;
                int meshes = 0, parts = 0;
                foreach (ConfigNode partNode in build.partNodes)
                {
                    if (!uint.TryParse(partNode.GetValue("persistentId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out uint pid)
                        || pid == 0)
                        continue;
                    List<Renderer> hull = null;
                    Transform part = null;
                    AvailablePart info = null;
                    foreach (GhostMarkKind kind in Kinds)
                    {
                        if (!plan.EverDrawn(pid, kind) || (kind == GhostMarkKind.Soot && !LosketBinding.ShowsSoot)) continue;
                        if (hull == null)
                        {
                            part = GhostVisualBuilder.FindGhostPartTransform(build.root, pid);
                            GhostPartTag tag = part != null ? part.GetComponent<GhostPartTag>() : null;
                            info = tag != null ? PartLoader.getPartInfoByName(tag.partName) : null;
                            if (info?.partPrefab == null) break;
                            hull = HullOf(part, info.partPrefab, build.parachuteInfos);
                            parts++;
                        }
                        if (hull.Count == 0) break;
                        LosketMark drawing = LosketBinding.Create(part.gameObject, info, hull, info.name + " (replay)");
                        if (drawing == null)
                        {
                            ParsekLog.WarnRateLimited(GhostMarks.Tag, "no-shader", "Losket's shaders are not loaded; replays show no scorch, soot or dust");
                            return;
                        }
                        if (ghost == null) ghost = build.root.AddComponent<GhostMarks>();
                        ghost.Add(plan, pid, kind, part, drawing, hull.ToArray());
                        foreach (Renderer overlay in drawing.Overlays)
                        {
                            overlay.gameObject.name = GhostNotHull.MarkObjectName;
                            overlay.forceRenderingOff = true;
                            meshes++;
                        }
                        foreach (Material material in drawing.Materials) GhostAssetOwner.Own(material, part);
                    }
                }
                ParsekLog.VerboseRateLimited(GhostMarks.Tag, "attached_" + build.rootName, string.Format(CultureInfo.InvariantCulture,
                    "Marks attached: rec={0} parts={1} marks={2} meshes={3} ms={4:F1}", traj.RecordingId, parts,
                    ghost != null ? ghost.MarkCount : 0, meshes, clock.Elapsed.TotalMilliseconds), 60.0);
            }
            catch (Exception ex)
            {
                GhostMarks.Report("attach", traj.RecordingId, ex);
            }
        }

        // The meshes the mod would cover on the real part: solid surfaces, not light, glass, canopies or cabins.
        private static List<Renderer> HullOf(Transform part, Part prefab, List<ParachuteGhostInfo> parachutes)
        {
            var hull = new List<Renderer>();
            // The part's model is its object's first child, as for GhostDecal.
            Transform model = part.childCount > 0 ? part.GetChild(0) : null;
            if (model == null) return hull;
            var flags = new HashSet<string>(StringComparer.Ordinal);
            foreach (PartModule module in prefab.Modules)
                if (module is FlagDecal flag && !string.IsNullOrEmpty(flag.textureQuadName)) flags.Add(flag.textureQuadName);
            foreach (Renderer renderer in model.GetComponentsInChildren<Renderer>(true))
            {
                Mesh mesh = renderer is SkinnedMeshRenderer skinned ? skinned.sharedMesh
                    : renderer is MeshRenderer ? renderer.GetComponent<MeshFilter>()?.sharedMesh : null;
                Material material = renderer.sharedMaterial;
                if (mesh == null || material == null || material.shader == null
                    || GhostNotHull.IsUnderExtra(renderer.transform, part)
                    || GhostMarkHull.IsLight(renderer.name)
                    || !GhostMarkHull.IsSurface(material.shader.name, material.GetTag("RenderType", true, "Opaque"),
                        material.renderQueue, flags.Contains(renderer.name))
                    || renderer.gameObject.layer == GhostMarkHull.CabinLayer
                    || IsCanopy(renderer.transform, parachutes))
                    continue;
                hull.Add(renderer);
            }
            return hull;
        }

        private static bool IsCanopy(Transform t, List<ParachuteGhostInfo> parachutes)
        {
            for (int i = 0; parachutes != null && i < parachutes.Count; i++)
                if (parachutes[i]?.canopyTransform != null && t.IsChildOf(parachutes[i].canopyTransform)) return true;
            return false;
        }
    }

    /// <summary>
    /// Which meshes Losket marks (<c>LosketOverlayRig.CollectEligible</c> of 1.2.4): solid surfaces. Pure.
    /// </summary>
    internal static class GhostMarkHull
    {
        /// <summary>The layer stock draws cabins in.</summary>
        internal const int CabinLayer = 20;
        private const int TransparentQueue = 3000;

        internal static bool IsLight(string rendererName)
            => Has(rendererName, "flare") || Has(rendererName, "flame") || Has(rendererName, "plume") || Has(rendererName, "glow");

        /// <param name="isFlag">The part's flag: see-through, and marked all the same.</param>
        internal static bool IsSurface(string shader, string renderType, int queue, bool isFlag)
        {
            if (Has(shader, "DepthMask") || Has(shader, "Particle") || Has(shader, "Additive") || Has(shader, "Unlit")
                || Has(shader, "Distortion")
                || shader.StartsWith("ShineFix/Interior", StringComparison.Ordinal)
                || shader.StartsWith("ShineFix/Window", StringComparison.Ordinal))
                return false;
            if (isFlag) return true;
            bool cutout = Has(shader, "Cutoff") || Has(shader, "Cutout") || Has(shader, "Transparent")
                || Has(shader, "Translucent") || Has(shader, "Alpha");
            return (cutout || renderType != "Transparent") && queue < TransparentQueue;
        }

        private static bool Has(string text, string word) => text.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0;
    }
}
