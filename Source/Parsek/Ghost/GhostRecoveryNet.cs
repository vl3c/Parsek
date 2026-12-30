using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>What hangs in a recovery ship's net, read from one snapshot.</summary>
    internal sealed class RecoveryNetPlan
    {
        /// <summary>The height of the cables over the ship's own origin.</summary>
        internal float Plane;
        /// <summary>How far each cable stands off the middle, along its rail.</summary>
        internal float[] Rails;
        /// <summary>The caught booster's parts, by snapshot index; empty for an empty net.</summary>
        internal List<int> CaughtParts = new List<int>();
        /// <summary>The hooks that fold: part index and cable, -1 for one that holds none.</summary>
        internal List<KeyValuePair<int, int>> Hooks = new List<KeyValuePair<int, int>>();
        internal float FoldDegrees, GuideDrop;
        /// <summary>How far the cables come down at the hooks, and how deep the booster hangs for that:
        /// deeper, because folding lifts a hook's mouth (<see cref="GhostRecoveryNet.SinkFor"/>).</summary>
        internal float CableDrop, Sink;

        internal bool Holds => CaughtParts.Count > 0;
    }

    /// <summary>
    /// Pure rules for the look of the KIU Pack's recovery ship (<c>LHZNetController</c>, source read,
    /// commit 7466cc9). The module draws its four cables by code, and sinks a caught booster's models into
    /// them while the parts stay where they were caught, so a ghost cloned from the prefabs has no cables
    /// and its booster hangs too high with its hooks out.
    /// </summary>
    internal static class GhostRecoveryNet
    {
        internal const string HookClipName = "DeployHook";
        internal const string HookHingeName = "MainHinge";
        internal const string HookTipName = "HookTipMarker";
        internal const string CarriagePrefix = "RopeCarriage_";
        /// <summary>Where the cable lies in a hook, off its tip marker in the part's own axes.</summary>
        internal static readonly Vector3 MouthOffset = new Vector3(-0.16f, -0.12f, 0f);
        internal const int CableCount = 4;
        internal const int CablePoints = 33;
        internal const float CableWidth = 0.06f;
        internal const float Span = 22f;
        internal const float CenterZ = 1.02f;
        /// <summary>Where the carriages stand on the model.</summary>
        internal const float CarriageGap = 5.451439f;
        private const float BasePlane = 62.5f;
        private const float RailLimit = 20f;
        private const float LeastAperture = 5.4f;

        /// <summary>The first two cables run along X and stand off in Z, the other two the other way round.</summary>
        internal static bool RunsAlongX(int cable) => cable < 2;

        /// <param name="children">What <see cref="ChildrenOf"/> says of the parts, for a caller that asks for more than one net.</param>
        internal static RecoveryNetPlan Resolve(ConfigNode[] parts, int netIndex, ConfigNode netConfig,
            Dictionary<int, List<int>> children = null)
        {
            ConfigNode module = GhostConfigurableTank.FindModule(netConfig, ModPartModuleTable.RecoveryNetModuleName);
            if (module == null || parts == null || netIndex < 0 || netIndex >= parts.Length) return null;
            ConfigNode saved = GhostConfigurableTank.FindModule(parts[netIndex], ModPartModuleTable.RecoveryNetModuleName);
            var plan = new RecoveryNetPlan
            {
                Plane = BasePlane + GhostExtensibleMast.Resolve(netConfig, parts[netIndex]).Segments,
                Rails = ParseRails(saved?.GetValue("railPositions"),
                    GhostConfigurableTank.Number(module.GetValue("minimumAperture"), 5.6f)),
                FoldDegrees = GhostConfigurableTank.Number(module.GetValue("hookRetractionDegrees"), 50f),
                CableDrop = GhostConfigurableTank.Number(module.GetValue("cableCenterDrop"), 8f),
                GuideDrop = GhostConfigurableTank.Number(module.GetValue("guideDropDistance"), 0.5f),
            };
            plan.Sink = plan.CableDrop;
            Dictionary<uint, int> pairs = ParsePairs(saved?.GetValue("hookRopePairs"));
            if (pairs == null) return plan;
            var extra = new HashSet<string>((saved.GetValue("animatedExtraHookIds") ?? "").Split(','));
            children = children ?? ChildrenOf(parts);
            if (!children.TryGetValue(netIndex, out List<int> held)) return plan;
            foreach (int i in held)
            {
                if (i == netIndex || !IsHook(parts[i])) continue;
                List<int> caught = Subtree(children, i);
                List<KeyValuePair<int, int>> hooks = HooksOf(parts, caught, pairs, extra);
                if (hooks == null) continue;
                plan.CaughtParts = caught;
                plan.Hooks = hooks;
                break;
            }
            return plan;
        }

        /// <summary>The caught hooks, or null unless all four paired ones are there: the module then leaves
        /// the booster as it is.</summary>
        private static List<KeyValuePair<int, int>> HooksOf(
            ConfigNode[] parts, List<int> caught, Dictionary<uint, int> pairs, HashSet<string> extra)
        {
            var hooks = new List<KeyValuePair<int, int>>();
            int paired = 0;
            foreach (int i in caught)
            {
                if (!IsHook(parts[i])) continue;
                string id = parts[i].GetValue("persistentId");
                bool holds = uint.TryParse(id, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint pid)
                    && pairs.ContainsKey(pid);
                if (holds) paired++;
                else if (!extra.Contains(id) && !StandsOut(parts[i])) continue;
                hooks.Add(new KeyValuePair<int, int>(i, holds ? pairs[pid] : -1));
            }
            return paired == CableCount ? hooks : null;
        }

        private static bool IsHook(ConfigNode part)
            => GhostConfigurableTank.FindModule(part, VesselSnapshotOps.NetHookModuleName) != null;

        private static bool StandsOut(ConfigNode part)
            => GhostConfigurableTank.Number(
                GhostConfigurableTank.FindModule(part, "ModuleAnimateGeneric")?.GetValue("animTime"), 0f) > 0.99f;

        /// <summary>The parts that hang on each part, read once: a rival's file may name very many.</summary>
        internal static Dictionary<int, List<int>> ChildrenOf(ConfigNode[] parts)
        {
            var children = new Dictionary<int, List<int>>();
            for (int i = 0; i < parts.Length; i++)
            {
                int parent = GhostConfigurableTank.Whole(parts[i].GetValue("parent"), -1);
                if (!children.TryGetValue(parent, out List<int> of))
                    children.Add(parent, of = new List<int>());
                of.Add(i);
            }
            return children;
        }

        /// <summary>A part and everything that hangs on it, itself first.</summary>
        private static List<int> Subtree(Dictionary<int, List<int>> children, int root)
        {
            var result = new List<int> { root };
            var seen = new HashSet<int> { root };
            for (int at = 0; at < result.Count; at++)
                if (children.TryGetValue(result[at], out List<int> of))
                    foreach (int i in of)
                        if (seen.Add(i)) result.Add(i);
            return result;
        }

        /// <summary>"id:cable" four times, each cable once; null for anything else.</summary>
        internal static Dictionary<uint, int> ParsePairs(string text)
        {
            var pairs = new Dictionary<uint, int>();
            foreach (string entry in (text ?? "").Split(','))
            {
                string[] halves = entry.Split(':');
                if (halves.Length != 2
                    || !uint.TryParse(halves[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out uint id)
                    || !int.TryParse(halves[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int cable)
                    || cable < 0 || cable >= CableCount || pairs.ContainsKey(id) || pairs.ContainsValue(cable)) return null;
                pairs.Add(id, cable);
            }
            return pairs.Count == CableCount ? pairs : null;
        }

        /// <summary>The saved places of the four cables; the two of a pair stand apart by the aperture
        /// where nothing usable is saved.</summary>
        internal static float[] ParseRails(string text, float aperture)
        {
            var rails = new float[CableCount];
            string[] saved = (text ?? "").Split(',');
            for (int i = 0; i < CableCount; i++)
            {
                float home = (i % 2 == 0 ? -0.5f : 0.5f) * Math.Max(LeastAperture, aperture);
                float at = saved.Length == CableCount
                    ? GhostConfigurableTank.Number(saved[i], float.PositiveInfinity) : float.PositiveInfinity;
                rails[i] = Math.Abs(at) <= RailLimit ? at : home;
            }
            return rails;
        }

        private static float Smooth(float share)
        {
            share = Math.Min(Math.Max(share, 0f), 1f);
            return share * share * (3f - 2f * share);
        }

        /// <summary>The sinking that brings the mouth of every hook down by the cables' drop: the mouth that
        /// rises most as its hook folds sets it, and none makes it less.</summary>
        internal static float SinkFor(float sink, float cableDrop, float mouthRise)
            => Math.Max(sink, cableDrop + mouthRise);

        /// <summary>How deep the booster hangs: a yield, one rebound, then still.</summary>
        internal static float SinkAt(float seconds, float hold)
        {
            float low = hold + 0.45f, high = hold - 0.25f;
            if (seconds < 0.65f) return low * Smooth(seconds / 0.65f);
            if (seconds < 1.25f) return low + (high - low) * Smooth((seconds - 0.65f) / 0.6f);
            if (seconds < 2.1f) return high + (hold - high) * Smooth((seconds - 1.25f) / 0.85f);
            return hold;
        }

        /// <summary>How far the hooks have folded, 0 to 1.</summary>
        internal static float FoldAt(float seconds) => Smooth(seconds / 0.9f);

        /// <summary>How far the ends of the cables have come down, 0 to 1.</summary>
        internal static float GuideAt(float seconds) => Smooth(seconds / 0.8f);

        /// <summary>The two pairs part a little in height under load, so the cables do not cross in one point.</summary>
        internal static float LayerAt(int cable, float seconds) => (RunsAlongX(cable) ? 0.3f : -0.3f) * GuideAt(seconds);

        /// <summary>A point of a taut span, with the bow of its own weight.</summary>
        internal static Vector3 LoadedPoint(Vector3 from, Vector3 to, float share)
        {
            float slack = Math.Min(0.12f, Math.Abs(to.y - from.y) * 0.08f);
            Vector3 at = from + (to - from) * share;
            return new Vector3(at.x, at.y - 4f * slack * share * (1f - share), at.z);
        }

        /// <summary>One cable in the ship's own axes: straight, or by way of the hook that hangs in it.</summary>
        internal static void FillCable(Vector3[] points, int cable, float offset, float height, Vector3? hook)
        {
            bool alongX = RunsAlongX(cable);
            Vector3 start = alongX ? new Vector3(-Span, height, CenterZ + offset) : new Vector3(offset, height, CenterZ - Span);
            Vector3 end = alongX ? new Vector3(Span, height, CenterZ + offset) : new Vector3(offset, height, CenterZ + Span);
            int middle = (points.Length - 1) / 2;
            for (int j = 0; j < points.Length; j++)
                points[j] = !hook.HasValue ? start + (end - start) * (j / (float)(points.Length - 1))
                    : j <= middle ? LoadedPoint(start, hook.Value, j / (float)middle)
                    : LoadedPoint(hook.Value, end, (j - middle) / (float)middle);
        }

        /// <summary>The cable a carriage of the model guides: the nearest cable end.</summary>
        internal static int CableOfCarriage(Vector3 center, float plane)
        {
            int nearest = 0;
            float best = float.MaxValue;
            for (int i = 0; i < CableCount; i++)
                for (int side = -1; side <= 1; side += 2)
                {
                    float offset = (i % 2 == 0 ? -1 : 1) * CarriageGap;
                    Vector3 end = RunsAlongX(i) ? new Vector3(side * Span, plane, CenterZ + offset)
                        : new Vector3(offset, plane, CenterZ + side * Span);
                    float distance = (center - end).sqrMagnitude;
                    if (distance >= best) continue;
                    best = distance;
                    nearest = i;
                }
            return nearest;
        }

        /// <summary>
        /// The clip position (1 = out) at which the hinge stands <paramref name="degrees"/> from its place
        /// at the end; null when the clip never turns it so far. <paramref name="angles"/> are the
        /// hinge's degrees from that place, evenly over the clip.
        /// </summary>
        internal static float? FoldPosition(float[] angles, float degrees)
        {
            for (int i = (angles?.Length ?? 0) - 2; i >= 0; i--)
            {
                if (angles[i] < degrees) continue;
                float share = (degrees - angles[i + 1]) / (angles[i] - angles[i + 1]);
                return (i + 1 - share) / (angles.Length - 1);
            }
            return null;
        }
    }
}
