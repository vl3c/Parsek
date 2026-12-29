using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Losket's marks on a ghost: scorch, soot and dust that grow along the replay as they did on the real
    /// ship. The mod's own drawing lies over each hull mesh (<see cref="LosketBinding"/>), as a child of it, so
    /// a mark moves, hides, separates and dies with its part. <see cref="Advance"/> is a pure function of the
    /// recorded time, so a loop, a jump or a rewatch needs no state of its own.
    /// </summary>
    internal sealed class GhostMarks : MonoBehaviour
    {
        internal const string Tag = "GhostMarks";

        /// <summary>A real ship's marks are never seen from further away: the game unloads it about here.</summary>
        internal const double MaxDistanceMeters = 2500.0;

        // Marks set anew in one frame: a jump sets them all, and one costs about as much as a small mesh.
        private const int NewLooksPerFrame = 24;
        // The seams of a tiled part are read off its texture, one texture a frame.
        private const int SeamTries = 120;

        private static readonly int BurnMagId = Shader.PropertyToID("_BurnMag");
        private static readonly int PeakTempId = Shader.PropertyToID("_PeakTemp");
        private static readonly int RestOnId = Shader.PropertyToID("_RestOn");
        private static readonly int WorldToRestId = Shader.PropertyToID("_WorldToRest");
        private static readonly int DirectionId = Shader.PropertyToID("_BurnDirW");
        private static readonly int ObjToPatternId = Shader.PropertyToID("_ObjToPattern");
        private static readonly int SeamOnId = Shader.PropertyToID("_SeamOn");

        private sealed class Mark
        {
            internal uint pid;
            internal GhostMarkKind kind;
            internal Transform part;
            internal LosketMark drawing;
            internal Renderer[] hull;
            internal GhostMarkPart setUp;
            internal GhostMarkShown drawn;
            internal bool visible;
            internal int seamTries;
        }

        private GhostMarkPlan plan;
        private readonly List<Mark> marks = new List<Mark>();
        private double shownUT = double.NaN;
        private bool settled, failed;
        private int checkedMark;

        /// <summary>The renderers of the marks seen now.</summary>
        internal IEnumerable<Renderer> VisibleOverlays()
        {
            foreach (Mark mark in marks)
                if (mark.visible)
                    foreach (Renderer overlay in mark.drawing.Overlays)
                        if (overlay != null) yield return overlay;
        }

        internal int MarkCount => marks.Count;

        /// <summary>What is drawn now of one kind of mark on a part; false when it shows none.</summary>
        internal bool TryGetDrawn(uint pid, GhostMarkKind kind, out GhostMarkShown shown)
        {
            foreach (Mark mark in marks)
                if (mark.pid == pid && mark.kind == kind && mark.visible)
                {
                    shown = mark.drawn;
                    return true;
                }
            shown = default(GhostMarkShown);
            return false;
        }

        /// <summary>The drawing of one kind of mark on a part, seen or not; null when it never has any.</summary>
        internal LosketMark DrawingOf(uint pid, GhostMarkKind kind)
        {
            foreach (Mark mark in marks)
                if (mark.pid == pid && mark.kind == kind) return mark.drawing;
            return null;
        }

        /// <summary>Adds a kind of mark on a part, unseen until <see cref="Advance(double, double)"/>.</summary>
        internal void Add(GhostMarkPlan rowPlan, uint pid, GhostMarkKind kind, Transform part, LosketMark drawing, Renderer[] hull)
        {
            plan = rowPlan;
            marks.Add(new Mark { pid = pid, kind = kind, part = part, drawing = drawing, hull = hull });
        }

        /// <summary>Shows the marks of the replay's moment. <paramref name="found"/> keeps the ghost's marks
        /// between frames; null looks them up again.</summary>
        internal static void Apply(GameObject ghost, ref GhostMarks[] found, double ut, double distance)
        {
            if (ghost == null) return;
            if (found == null) found = ghost.GetComponents<GhostMarks>();
            for (int i = 0; i < found.Length; i++)
                if (found[i] != null) found[i].Advance(ut, distance);
        }

        internal void Advance(double ut, double distance)
        {
            if (failed) return;
            if (distance > MaxDistanceMeters)
            {
                if (!double.IsNaN(shownUT)) HideAll();
                return;
            }
            try
            {
                CheckOneHull();
                if (settled && ut == shownUT) return;
                shownUT = ut;
                settled = true;
                int left = NewLooksPerFrame;
                for (int i = 0; i < marks.Count; i++) Advance(marks[i], ut, ref left);
            }
            catch (Exception ex)
            {
                failed = true;
                HideAll();
                Report("draw", name, ex);
            }
        }

        private void Advance(Mark mark, double ut, ref int left)
        {
            if (!plan.TryGet(mark.pid, mark.kind, ut, out GhostMarkTotals totals, out GhostMarkPart setUp))
            {
                Show(mark, false);
                return;
            }
            GhostMarkShown now = GhostMarkLook.Show(mark.kind, totals);
            if (!now.IsDrawn)
            {
                Show(mark, false);
                return;
            }
            if (!mark.part.gameObject.activeInHierarchy)
            {
                // Gone with its stage, or not shown yet.
                settled = false;
                return;
            }
            bool seams = GhostMarkLook.ReadsSeams(mark.kind, setUp) && mark.seamTries < SeamTries;
            if (!ReferenceEquals(mark.setUp, setUp) || now.HasAnotherShape(mark.drawn) || seams)
            {
                if (left <= 0)
                {
                    settled = false;
                    return;
                }
                left--;
                Draw(mark, setUp, now);
                if (seams)
                {
                    mark.seamTries = HasSeams(mark) ? SeamTries : mark.seamTries + 1;
                    settled = false;
                }
            }
            else if (now.HasGrown(mark.drawn))
            {
                foreach (Material material in mark.drawing.Materials)
                {
                    if (material == null) continue;
                    material.SetFloat(BurnMagId, now.cover);
                    material.SetFloat(PeakTempId, now.heat);
                }
                mark.drawn.cover = now.cover;
                mark.drawn.heat = now.heat;
            }
            Show(mark, true);
        }

        private static void Draw(Mark mark, GhostMarkPart setUp, in GhostMarkShown now)
        {
            setUp.unfolds = Unfolds(mark.part);
            LosketBinding.Apply(mark.drawing, mark.kind, setUp, now, mark.part);
            mark.setUp = setUp;
            mark.drawn = now;
            // The mod gives the flow in world axes and sets it again every frame. Its shader also takes the
            // surface normals from a rest pose; with the part as that pose both are in the part's own axes,
            // and a turning ghost needs no more writes.
            Matrix4x4 patternToPart = (setUp.frameSet ? GhostMarkLook.Rigid(setUp.framePos, setUp.frameRot)
                : GhostMarkLook.Rigid(setUp.position, setUp.rotation)).inverse;
            foreach (Material material in mark.drawing.Materials)
            {
                if (material == null) continue;
                Matrix4x4 meshToPart = patternToPart * material.GetMatrix(ObjToPatternId);
                material.SetFloat(RestOnId, 1f);
                material.SetMatrix(WorldToRestId, meshToPart.inverse);
                material.SetVector(DirectionId, now.from);
            }
        }

        private static bool Unfolds(Transform part)
        {
            GhostPartTag tag = part.GetComponent<GhostPartTag>();
            Part prefab = tag != null ? PartLoader.getPartInfoByName(tag.partName)?.partPrefab : null;
            return prefab != null && (prefab.FindModuleImplementing<ModuleDeployablePart>() != null
                || prefab.FindModuleImplementing<ModuleParachute>() != null);
        }

        private static bool HasSeams(Mark mark)
        {
            foreach (Material material in mark.drawing.Materials)
                if (material != null && material.GetFloat(SeamOnId) > 0.5f) return true;
            return false;
        }

        // A mesh playback has switched on or off since its mark was set: the mod's drawing skips one that is
        // off, so its mark is set anew. One a frame is plenty.
        private void CheckOneHull()
        {
            if (marks.Count == 0) return;
            checkedMark = (checkedMark + 1) % marks.Count;
            Mark mark = marks[checkedMark];
            if (!mark.visible) return;
            for (int i = 0; i < mark.hull.Length && i < mark.drawing.Overlays.Count; i++)
            {
                Renderer overlay = mark.drawing.Overlays[i];
                if (mark.hull[i] == null || overlay == null || mark.hull[i].enabled == overlay.enabled) continue;
                mark.setUp = null;
                settled = false;
                return;
            }
        }

        private void HideAll()
        {
            for (int i = 0; i < marks.Count; i++) Show(marks[i], false);
            shownUT = double.NaN;
            settled = false;
        }

        // Not Renderer.enabled, which follows the hull mesh and the reduced look of a far ghost.
        private static void Show(Mark mark, bool visible)
        {
            if (mark.visible == visible) return;
            mark.visible = visible;
            foreach (Renderer overlay in mark.drawing.Overlays)
                if (overlay != null) overlay.forceRenderingOff = !visible;
        }

        internal static void Report(string doing, string who, Exception ex)
        {
            Exception cause = ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;
            ParsekLog.WarnRateLimited(Tag, "failed|" + doing,
                $"Marks failed to {doing} on '{who}': {cause.GetType().Name}: {cause.Message}; it shows none");
        }
    }
}
