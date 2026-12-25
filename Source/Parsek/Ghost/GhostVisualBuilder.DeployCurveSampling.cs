using System.Collections.Generic;
using UnityEngine;

namespace Parsek
{
    // Build side of the deploy clip shape (GhostPlaybackLogic.DeployCurve.cs holds the contract).
    internal static partial class GhostVisualBuilder
    {
        /// <summary>One transform's sampled clip shape at the shared keys.</summary>
        private sealed class DeployPoseTrackEntry
        {
            public Vector3[] pos;
            public Quaternion[] rot;
            public Vector3[] scale;
        }

        /// <summary>
        /// A transform the clip moves only in between its ends (out and back: an airlock's inner
        /// scale, a leg foot, a claw arm): the two-pose sampling drops it, so it is added with its
        /// rest pose as both ends.
        /// </summary>
        private sealed class DeployPoseMidOnlyEntry
        {
            public string path;
            public Vector3 restPos;
            public Quaternion restRot;
            public Vector3 restScale;
            public DeployPoseTrackEntry track;
        }

        /// <summary>The clip shape of one sampled clip, shared by every ghost of the part.</summary>
        private sealed class DeployPoseTrack
        {
            public float[] keyFractions;
            public Dictionary<string, DeployPoseTrackEntry> byPath = new Dictionary<string, DeployPoseTrackEntry>();
            public List<DeployPoseMidOnlyEntry> midOnly = new List<DeployPoseMidOnlyEntry>();
        }

        /// <summary>
        /// One animation's rows in a sample list: its clip shape (null for a straight blend) and the
        /// part of the motion it runs in, when a longer animation runs beside it.
        /// </summary>
        private struct SampledDeployAnimation
        {
            public int rows;
            public DeployPoseTrack track;
            public DeployClipSpan span;
        }

        /// <summary>
        /// The two-pose sample list with what each animation it was sampled from adds. Kept a List
        /// subtype so the six sampler signatures and every cache keep their shape.
        /// </summary>
        private sealed class SampledDeployPoseList
            : List<(string path, Vector3 sPos, Quaternion sRot, Vector3 sScale,
                Vector3 dPos, Quaternion dRot, Vector3 dScale)>
        {
            public readonly List<SampledDeployAnimation> animations = new List<SampledDeployAnimation>();

            public SampledDeployPoseList(
                IEnumerable<(string path, Vector3 sPos, Quaternion sRot, Vector3 sScale,
                    Vector3 dPos, Quaternion dRot, Vector3 dScale)> items)
                : base(items)
            {
            }
        }

        /// <summary>Rest-pose match a mid-only transform's two clip ends must meet (0.1 mm, 0.05 deg).</summary>
        private const float MidOnlyRestPositionSqr = 1e-8f;
        private const float MidOnlyRestRotationDeg = 0.05f;
        private const float MidOnlyRestScaleSqr = 1e-8f;

        /// <summary>
        /// Samples the clip densely between its stowed and deployed normalized times on the
        /// temporary clone and attaches the reduced clip shape to <paramref name="result"/>. The
        /// two end poses in <paramref name="result"/> are never changed; the shape's first and
        /// last keys are set to them so the in-between blend meets the ends exactly. Returns
        /// <paramref name="result"/> untouched when the clip is a straight blend already.
        /// </summary>
        private static List<(string path, Vector3 sPos, Quaternion sRot, Vector3 sScale,
            Vector3 dPos, Quaternion dRot, Vector3 dScale)> AttachDeployPoseTrack(
            Animation anim, AnimationState state, Transform[] allTransforms, Transform root,
            List<(string path, Vector3 sPos, Quaternion sRot, Vector3 sScale,
                Vector3 dPos, Quaternion dRot, Vector3 dScale)> result,
            Dictionary<string, (Vector3 pos, Quaternion rot, Vector3 scale)> defaultStates,
            float stowedTime, float deployedTime, string label, string partKey)
        {
            if (anim == null || state == null || result == null || result.Count == 0) return result;

            string[] paths = GetTransformPaths(allTransforms, root);
            bool[] first = MarkFirstPathOccurrences(paths);
            int n = allTransforms.Length;
            int intervals = GhostPlaybackLogic.ResolveDeployCurveDenseIntervals(state.length);

            var densePos = new Vector3[n][];
            var denseRot = new Quaternion[n][];
            var denseScale = new Vector3[n][];
            var parentScale = new float[n];
            for (int i = 0; i < n; i++)
            {
                if (!first[i]) continue;
                densePos[i] = new Vector3[intervals + 1];
                denseRot[i] = new Quaternion[intervals + 1];
                denseScale[i] = new Vector3[intervals + 1];
            }

            for (int k = 0; k <= intervals; k++)
            {
                float f = (float)k / intervals;
                state.normalizedTime = stowedTime + f * (deployedTime - stowedTime);
                anim.Sample();
                for (int i = 0; i < n; i++)
                {
                    if (!first[i]) continue;
                    Transform t = allTransforms[i];
                    densePos[i][k] = t.localPosition;
                    denseRot[i][k] = t.localRotation;
                    denseScale[i][k] = t.localScale;
                    Transform parent = t.parent;
                    if (parent != null && t != root)
                    {
                        float s = root.InverseTransformVector(parent.TransformVector(Vector3.one)).magnitude
                            * 0.57735027f;
                        if (s > parentScale[i]) parentScale[i] = s;
                    }
                }
            }

            var resultPaths = new Dictionary<string, int>();
            for (int r = 0; r < result.Count; r++)
                resultPaths[result[r].path] = r;

            var trackIndex = new List<int>();
            var trackPos = new List<Vector3[]>();
            var trackRot = new List<Quaternion[]>();
            var trackScale = new List<Vector3[]>();
            var trackTol = new List<float>();
            var trackResultRow = new List<int>();
            int midOnlySkippedOffRest = 0;
            for (int i = 0; i < n; i++)
            {
                if (!first[i]) continue;
                Vector3[] p = (Vector3[])densePos[i].Clone();
                Quaternion[] q = (Quaternion[])denseRot[i].Clone();
                Vector3[] s = (Vector3[])denseScale[i].Clone();
                int row;
                if (resultPaths.TryGetValue(paths[i], out row))
                {
                    var e = result[row];
                    p[0] = e.sPos; q[0] = e.sRot; s[0] = e.sScale;
                    p[intervals] = e.dPos; q[intervals] = e.dRot; s[intervals] = e.dScale;
                }
                else
                {
                    if (!MovesBetweenEnds(p, q, s)) continue;
                    if (!defaultStates.TryGetValue(paths[i], out var rest)
                        || !PoseMatchesRest(p[0], q[0], s[0], rest)
                        || !PoseMatchesRest(p[intervals], q[intervals], s[intervals], rest))
                    {
                        midOnlySkippedOffRest++;
                        continue;
                    }
                    row = -1;
                    p[0] = rest.pos; q[0] = rest.rot; s[0] = rest.scale;
                    p[intervals] = rest.pos; q[intervals] = rest.rot; s[intervals] = rest.scale;
                }
                trackIndex.Add(i);
                trackPos.Add(p);
                trackRot.Add(q);
                trackScale.Add(s);
                trackTol.Add(GhostPlaybackLogic.DeployCurvePositionToleranceMeters
                    / Mathf.Max(parentScale[i] > 0f ? parentScale[i] : 1f, 1e-3f));
                trackResultRow.Add(row);
            }

            int[] keys = GhostPlaybackLogic.SelectDeployCurveKeys(
                trackPos.ToArray(), trackRot.ToArray(), trackScale.ToArray(), trackTol.ToArray(),
                GhostPlaybackLogic.DeployCurveRotationToleranceDeg, GhostPlaybackLogic.DeployCurveScaleTolerance,
                GhostPlaybackLogic.MaxDeployCurveKeySpan);

            int midOnlyCount = 0;
            for (int j = 0; j < trackResultRow.Count; j++)
                if (trackResultRow[j] < 0) midOnlyCount++;

            if (keys.Length <= 2 && midOnlyCount == 0)
            {
                ParsekLog.Verbose("GhostVisual",
                    $"  {label} '{partKey}': clip shape sampled dense={intervals} keys={keys.Length} " +
                    $"(a straight blend, no shape kept) midOnlySkippedOffRest={midOnlySkippedOffRest}");
                return result;
            }

            var track = new DeployPoseTrack { keyFractions = new float[keys.Length] };
            for (int k = 0; k < keys.Length; k++)
                track.keyFractions[k] = (float)keys[k] / intervals;
            track.keyFractions[0] = 0f;
            track.keyFractions[keys.Length - 1] = 1f;

            for (int j = 0; j < trackIndex.Count; j++)
            {
                var entry = new DeployPoseTrackEntry
                {
                    pos = new Vector3[keys.Length],
                    rot = new Quaternion[keys.Length],
                    scale = new Vector3[keys.Length]
                };
                for (int k = 0; k < keys.Length; k++)
                {
                    entry.pos[k] = trackPos[j][keys[k]];
                    entry.rot[k] = trackRot[j][keys[k]];
                    entry.scale[k] = trackScale[j][keys[k]];
                }
                string path = paths[trackIndex[j]];
                if (trackResultRow[j] >= 0)
                {
                    track.byPath[path] = entry;
                }
                else
                {
                    track.midOnly.Add(new DeployPoseMidOnlyEntry
                    {
                        path = path,
                        restPos = entry.pos[0],
                        restRot = entry.rot[0],
                        restScale = entry.scale[0],
                        track = entry
                    });
                }
            }

            ParsekLog.Verbose("GhostVisual",
                $"  {label} '{partKey}': clip shape sampled dense={intervals} keys={keys.Length} " +
                $"tracked={trackIndex.Count} midOnly={midOnlyCount} midOnlySkippedOffRest={midOnlySkippedOffRest}");
            var shaped = new SampledDeployPoseList(result);
            shaped.animations.Add(new SampledDeployAnimation { rows = result.Count, track = track });
            return shaped;
        }

        /// <summary>
        /// Appends one animation's samples to a part's list with its clip shape: a plain AddRange
        /// copies the two end poses alone, and a clip that ends where it began then moves nothing.
        /// An animation shorter than <paramref name="motionSeconds"/>, the part's longest, runs at its
        /// own pace and waits, both ways (USAnimateGeneric starts all of them on one press).
        /// </summary>
        private static void AddSampledAnimation(
            SampledDeployPoseList all,
            List<(string path, Vector3 sPos, Quaternion sRot, Vector3 sScale,
                Vector3 dPos, Quaternion dRot, Vector3 dScale)> states,
            float seconds, float motionSeconds)
        {
            var shaped = states as SampledDeployPoseList;
            all.AddRange(states);
            all.animations.Add(new SampledDeployAnimation
            {
                rows = states.Count,
                track = shaped != null && shaped.animations.Count > 0 ? shaped.animations[0].track : null,
                span = GhostPlaybackLogic.SpanInMotion(seconds, motionSeconds),
            });
        }

        private static bool MovesBetweenEnds(Vector3[] p, Quaternion[] q, Vector3[] s)
        {
            for (int k = 1; k < p.Length - 1; k++)
            {
                if ((p[k] - p[0]).sqrMagnitude > PoseDeltaPositionSqrThreshold
                    || GhostPlaybackLogic.QuaternionAngleDeg(q[k], q[0]) > PoseDeltaRotationDegThreshold
                    || (s[k] - s[0]).sqrMagnitude > PoseDeltaScaleSqrThreshold)
                    return true;
            }
            return false;
        }

        private static bool PoseMatchesRest(Vector3 pos, Quaternion rot, Vector3 scale,
            (Vector3 pos, Quaternion rot, Vector3 scale) rest)
        {
            return (pos - rest.pos).sqrMagnitude <= MidOnlyRestPositionSqr
                && GhostPlaybackLogic.QuaternionAngleDeg(rot, rest.rot) <= MidOnlyRestRotationDeg
                && (scale - rest.scale).sqrMagnitude <= MidOnlyRestScaleSqr;
        }

        /// <summary>
        /// Copies a sampled clip shape onto the resolved ghost transforms of one info and adds the
        /// mid-only transforms. A no-op for a list with no shape.
        /// </summary>
        private static void ApplyDeployPoseTrack(
            List<(string path, Vector3 sPos, Quaternion sRot, Vector3 sScale,
                Vector3 dPos, Quaternion dRot, Vector3 dScale)> sampledStates,
            List<DeployableTransformState> resolved, List<int> resolvedRows,
            Transform modelNodeTransform, string partName, uint persistentId, string moduleLabel)
        {
            if (!(sampledStates is SampledDeployPoseList list)) return;
            int firstRow = 0;
            for (int a = 0; a < list.animations.Count; a++)
            {
                SampledDeployAnimation animation = list.animations[a];
                // The mid-only transforms of an earlier animation stand after the resolved rows.
                for (int i = 0; i < resolvedRows.Count; i++)
                {
                    if (resolvedRows[i] < firstRow || resolvedRows[i] >= firstRow + animation.rows) continue;
                    DeployableTransformState ts = resolved[i];
                    ts.span = animation.span;
                    resolved[i] = ts;
                }
                if (animation.track != null)
                    ApplyDeployPoseTrack(sampledStates, animation, firstRow, resolved, resolvedRows,
                        modelNodeTransform, partName, persistentId, moduleLabel);
                firstRow += animation.rows;
            }
        }

        private static void ApplyDeployPoseTrack(
            List<(string path, Vector3 sPos, Quaternion sRot, Vector3 sScale,
                Vector3 dPos, Quaternion dRot, Vector3 dScale)> sampledStates,
            SampledDeployAnimation animation, int firstRow,
            List<DeployableTransformState> resolved, List<int> resolvedRows,
            Transform modelNodeTransform, string partName, uint persistentId, string moduleLabel)
        {
            DeployPoseTrack track = animation.track;
            int shaped = 0;
            for (int i = 0; i < resolvedRows.Count; i++)
            {
                int row = resolvedRows[i];
                if (row < firstRow || row >= firstRow + animation.rows) continue;
                if (!track.byPath.TryGetValue(sampledStates[row].path, out DeployPoseTrackEntry entry)) continue;
                DeployableTransformState ts = resolved[i];
                ts.curveFractions = track.keyFractions;
                ts.curvePos = entry.pos;
                ts.curveRot = entry.rot;
                ts.curveScale = entry.scale;
                resolved[i] = ts;
                shaped++;
            }

            int midOnlyAdded = 0;
            for (int m = 0; m < track.midOnly.Count; m++)
            {
                DeployPoseMidOnlyEntry mid = track.midOnly[m];
                Transform ghostT = FindTransformByPath(modelNodeTransform, mid.path);
                if (ghostT == null) continue;
                resolved.Add(new DeployableTransformState
                {
                    t = ghostT,
                    stowedPos = mid.restPos,
                    stowedRot = mid.restRot,
                    stowedScale = mid.restScale,
                    deployedPos = mid.restPos,
                    deployedRot = mid.restRot,
                    deployedScale = mid.restScale,
                    curveFractions = track.keyFractions,
                    curvePos = mid.track.pos,
                    curveRot = mid.track.rot,
                    curveScale = mid.track.scale,
                    span = animation.span
                });
                midOnlyAdded++;
            }

            ParsekLog.VerboseRateLimited("GhostVisual", $"deploy-clip-shape-{partName}",
                $"    {moduleLabel} '{partName}' pid={persistentId}: clip shape keys={track.keyFractions.Length} " +
                $"shaped={shaped} midOnlyAdded={midOnlyAdded}", 60.0);
        }
    }
}
