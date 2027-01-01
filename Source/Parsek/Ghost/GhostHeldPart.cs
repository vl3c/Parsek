using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Draws the part a ghost EVA kerbal holds while placing it (design:
    /// docs/parsek-flight-recorder-design.md section 4.14). Each visible frame the recorded
    /// held-part samples (<see cref="HeldPartTrack"/>) say whether the kerbal holds a part at the
    /// playback UT and where, in the kerbal's own frame; the part's mesh is built once per hold
    /// under the ghost's visuals root (so it moves with the ghost kerbal) and shown at that pose,
    /// then hidden at the release. A pure function of the UT, so a loop, a seek, a rewatch or a
    /// rebuilt ghost needs no replay state. Visual only: nothing here touches the game.
    /// </summary>
    internal static class GhostHeldPart
    {
        internal const string Tag = "GhostHeldPart";

        /// <summary>Builds the held part's meshes under the ghost root's visuals root and
        /// returns its object (null when the part cannot be drawn). The engine hands in the
        /// ghost visual builder's method, so this type stays a leaf of the ghost playback.</summary>
        internal delegate GameObject VisualBuilder(Transform ghostRoot, string partName, string variant, out int meshCount);

        internal static void Apply(GhostPlaybackState state, IPlaybackTrajectory traj, double ut, VisualBuilder build)
        {
            if (state == null || state.ghost == null || build == null) return;
            List<SegmentEvent> events = (traj as Recording)?.SegmentEvents;
            if (events == null || events.Count == 0)
            {
                if (state.heldPartVisual != null) Hide(state, traj, ut, "no-events");
                return;
            }

            if (!ReferenceEquals(state.heldPartSamplesSource, events)
                || state.heldPartSamplesSourceCount != events.Count)
            {
                state.heldPartSamples = HeldPartTrack.ReadSamples(events, out int unreadable, out int outOfReach);
                state.heldPartSamplesSource = events;
                state.heldPartSamplesSourceCount = events.Count;
                if (unreadable > 0)
                    ParsekLog.Warn(Tag, $"rec={traj?.RecordingId ?? "?"} {unreadable} held-part sample(s) unreadable; skipped");
                if (outOfReach > 0)
                    ParsekLog.Verbose(Tag, $"rec={traj?.RecordingId ?? "?"} {outOfReach} held-part sample(s) out of the kerbal's reach; skipped");
            }
            if (state.heldPartSamples == null)
                return;

            HeldPartAtUT at = HeldPartTrack.Evaluate(state.heldPartSamples, ut);
            if (!at.held)
            {
                if (state.heldPartVisual != null && state.heldPartVisual.activeSelf)
                    Hide(state, traj, ut, "released");
                return;
            }

            bool samePart = string.Equals(state.heldPartVisualPart, at.part, System.StringComparison.Ordinal)
                && string.Equals(state.heldPartVisualVariant ?? "", at.variant ?? "", System.StringComparison.Ordinal);
            if (samePart && state.heldPartBuildFailed)
                return;
            if (state.heldPartVisual == null || !samePart)
            {
                if (state.heldPartVisual != null)
                    Object.Destroy(state.heldPartVisual);
                state.heldPartVisual = null;
                state.heldPartVisualPart = at.part;
                state.heldPartVisualVariant = at.variant;
                state.heldPartBuildFailed = false;
                state.heldPartVisual = build(state.ghost.transform, at.part, at.variant, out int meshes);
                if (state.heldPartVisual == null)
                {
                    state.heldPartBuildFailed = true;
                    ParsekLog.Verbose(Tag,
                        $"Held part not drawn: rec={traj?.RecordingId ?? "?"} part='{at.part}' " +
                        $"variant='{at.variant ?? ""}' (part not in this install or no mesh); not retried for this part");
                    return;
                }
                ParsekLog.Verbose(Tag, $"Held part built: rec={traj?.RecordingId ?? "?"} part='{at.part}' " +
                    $"variant='{at.variant ?? ""}' meshes={meshes}");
            }

            Transform t = state.heldPartVisual.transform;
            t.localPosition = at.pos;
            t.localRotation = at.rot;
            if (!state.heldPartVisual.activeSelf)
                state.heldPartVisual.SetActive(true);

            if (double.IsNaN(state.heldPartShownSampleUT))
            {
                state.heldPartShownSampleUT = at.sampleUT;
                ParsekLog.Verbose(Tag, string.Format(CultureInfo.InvariantCulture,
                    "Held part shown: rec={0} part='{1}' src={2} ut={3:F2} {4}",
                    traj?.RecordingId ?? "?", at.part, at.source ?? "?", ut,
                    HeldPartTrack.FormatPoseForLog(at.pos, at.rot)));
            }
        }

        private static void Hide(GhostPlaybackState state, IPlaybackTrajectory traj, double ut, string reason)
        {
            state.heldPartVisual.SetActive(false);
            if (!double.IsNaN(state.heldPartShownSampleUT))
            {
                ParsekLog.Verbose(Tag, string.Format(CultureInfo.InvariantCulture,
                    "Held part hidden: rec={0} reason={1} ut={2:F2}", traj?.RecordingId ?? "?", reason, ut));
            }
            state.heldPartShownSampleUT = double.NaN;
        }
    }
}
