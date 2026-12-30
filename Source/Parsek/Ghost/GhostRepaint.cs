using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>One ghost part that is painted during the flight: the looks made for it so far.</summary>
    internal sealed class GhostRepaintInfo
    {
        /// <summary>The part as the ghost was built from it.</summary>
        internal ConfigNode partNode;
        internal string partName;

        /// <summary>The paint on the ghost now; null for the one it was built with.</summary>
        internal string shownPaint;

        /// <summary>The materials of each look by the mesh's place in the part; the key of the built look is
        /// empty, and a null value is a look that could not be made.</summary>
        internal readonly Dictionary<string, Dictionary<string, Material[]>> looks =
            new Dictionary<string, Dictionary<string, Material[]>>(StringComparer.Ordinal);
    }

    /// <summary>
    /// Paint that changes in flight (<see cref="PartEventType.PartRepainted"/>). For each look the part's
    /// meshes are built once more in that paint, through the same rules as the ghost itself, only for their
    /// materials (<see cref="GhostVisualBuilder.BuildPaintLook"/>). A mesh that wears a shared material of the
    /// old look takes the new look's. One with a copy of its own (a glow, a lamp, a flag) keeps that copy, and
    /// only what the old paint had set on it changes. So a repaint is right forwards, on a jump and back at a
    /// loop's start, and costs nothing per frame.
    /// </summary>
    internal static partial class GhostPlaybackLogic
    {
        internal static GhostPartEventOutcome ApplyRepaintEvent(GhostPlaybackState state, PartEvent evt)
        {
            uint pid = evt.partPersistentId;
            GhostRepaintInfo info = null;
            state?.repaints?.TryGetValue(pid, out info);
            if (info == null)
            {
                if (state?.decoupleSnapshot == null) return GhostPartEventOutcome.NoFamilyState;
                info = RepaintInfoOf(state.decoupleSnapshot, pid);
                if (info == null) return GhostPartEventOutcome.NoInfoForPart;
                if (state.repaints == null) state.repaints = new Dictionary<uint, GhostRepaintInfo>();
                state.repaints[pid] = info;
            }
            if (PartPaint.Same(info.shownPaint ?? PartPaint.TextOf(info.partNode), evt.partName))
                return GhostPartEventOutcome.AlreadyInState;
            if (!ShowPaint(state, pid, info, evt.partName)) return GhostPartEventOutcome.NoResolvedVisual;
            return GhostPartEventOutcome.Applied;
        }

        /// <summary>Pure: the entry of a part the ghost was built with; null for one its snapshot does not hold.</summary>
        internal static GhostRepaintInfo RepaintInfoOf(ConfigNode snapshot, uint pid)
        {
            string id = pid.ToString(CultureInfo.InvariantCulture);
            foreach (ConfigNode part in snapshot.GetNodes("PART"))
                if (part.GetValue("persistentId") == id)
                    return new GhostRepaintInfo
                    {
                        partNode = part,
                        partName = GhostVisualBuilder.TryExtractPartName(part.GetValue("name") ?? part.GetValue("part")),
                    };
            return null;
        }

        /// <summary>Every repainted part back in the paint the ghost was built with: a loop starts again, or the
        /// events are walked from the start.</summary>
        internal static void RestoreBuiltPaint(GhostPlaybackState state)
        {
            if (state?.repaints == null) return;
            foreach (KeyValuePair<uint, GhostRepaintInfo> repaint in state.repaints)
                if (repaint.Value.shownPaint != null) ShowPaint(state, repaint.Key, repaint.Value, null);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool ShowPaint(GhostPlaybackState state, uint pid, GhostRepaintInfo info, string paint)
        {
            Transform part = GhostVisualBuilder.FindGhostPartTransform(state.ghost, pid);
            if (part == null) return false;
            Dictionary<string, Material[]> from = LookOf(part, pid, info, info.shownPaint);
            Dictionary<string, Material[]> to = LookOf(part, pid, info, paint);
            if (from == null || to == null) return false;

            int meshes = 0, own = 0;
            foreach (KeyValuePair<string, Renderer> mesh in GhostVisualBuilder.RenderersByPlace(part))
            {
                if (!from.TryGetValue(mesh.Key, out Material[] old) || !to.TryGetValue(mesh.Key, out Material[] now)) continue;
                Material[] slots = mesh.Value.sharedMaterials;
                if (slots.Length != old.Length || slots.Length != now.Length) continue;
                bool swapped = false, changed = false;
                for (int s = 0; s < slots.Length; s++)
                {
                    if (slots[s] == null || old[s] == null || now[s] == null || old[s] == now[s]) continue;
                    if (slots[s] == old[s])
                    {
                        slots[s] = now[s];
                        swapped = true;
                    }
                    else if (GhostVisualBuilder.CarryPaint(slots[s], old[s], now[s]))
                    {
                        own++;
                        changed = true;
                    }
                }
                if (swapped) mesh.Value.sharedMaterials = slots;
                if (swapped || changed) meshes++;
            }
            info.shownPaint = paint;
            ParsekLog.Verbose("GhostVisual", $"GhostPaint repainted part='{info.partName}' " +
                $"pid={pid.ToString(CultureInfo.InvariantCulture)} meshes={meshes.ToString(CultureInfo.InvariantCulture)} " +
                $"ownMaterials={own.ToString(CultureInfo.InvariantCulture)} paint={paint ?? "(as built)"}");
            return true;
        }

        private static Dictionary<string, Material[]> LookOf(Transform part, uint pid, GhostRepaintInfo info, string paint)
        {
            string key = paint ?? string.Empty;
            if (info.looks.TryGetValue(key, out Dictionary<string, Material[]> look)) return look;
            ConfigNode painted = paint == null ? info.partNode : PartPaint.Painted(info.partNode, paint);
            if (painted != null) look = GhostVisualBuilder.BuildPaintLook(part, painted, pid, info.partName);
            info.looks[key] = look;
            if (look == null)
                ParsekLog.Warn("GhostVisual", $"GhostPaint not repainted part='{info.partName}' " +
                    $"pid={pid.ToString(CultureInfo.InvariantCulture)}: " +
                    (painted == null ? "the part saves no such paint" : "its meshes could not be built") +
                    $"; it keeps the paint it has ({key})");
            return look;
        }
    }
}
