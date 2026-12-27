using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using UnityEngine;

namespace Parsek
{
    // A Destroyed ending's explosion, the way stock's vessel crash makes it: one Part.explode per
    // part still on the ghost, merged by FXMonger (design-part-ghost-parity.md G.8 item 5, fix Y7).
    internal static partial class GhostPlaybackLogic
    {
        /// <summary>How many planned blasts the end-explosion summary line lists one by one.</summary>
        internal const int VesselEndBlastLogLimit = 20;

        /// <summary>
        /// The parts a Destroyed ending explodes, in the snapshot's PART order: every part still on
        /// the ghost (<paramref name="logicalPartIds"/>) whose position resolves, each with stock's
        /// power (its prefab potential plus the speed term at <paramref name="surfaceSpeedMps"/>,
        /// <see cref="StockPartExplosionPower"/>). Pure: positions and potentials come from the
        /// delegates. A part of <paramref name="carriedOnPids"/> flies on in another recording
        /// (<see cref="BreakupCarriedParts"/>) and is left out. Returns the number of present parts
        /// skipped for having no position.
        /// </summary>
        internal static int CollectVesselEndBlastParts(
            ConfigNode snapshot,
            HashSet<uint> logicalPartIds,
            Func<uint, Vector3d?> positionOf,
            ExplosionPotentialLookup lookup,
            double surfaceSpeedMps,
            List<uint> pids,
            List<Vector3d> positions,
            List<double> powers,
            ICollection<uint> waterDeathPids = null,
            List<uint> inWaterPids = null,
            ICollection<uint> carriedOnPids = null)
        {
            int skipped = 0;
            if (snapshot == null || logicalPartIds == null || logicalPartIds.Count == 0 || positionOf == null)
                return skipped;
            ConfigNode[] partNodes = snapshot.GetNodes("PART");
            if (partNodes == null) return skipped;
            var potentialByName = new Dictionary<string, float>(StringComparer.Ordinal);
            var seen = new HashSet<uint>();
            for (int i = 0; i < partNodes.Length; i++)
            {
                string pidStr = partNodes[i].GetValue("persistentId");
                if (pidStr == null
                    || !uint.TryParse(pidStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint pid)
                    || pid == 0 || !logicalPartIds.Contains(pid) || !seen.Add(pid))
                    continue;
                if (carriedOnPids != null && carriedOnPids.Contains(pid))
                    continue;
                Vector3d? pos = positionOf(pid);
                if (!pos.HasValue)
                {
                    skipped++;
                    continue;
                }
                // Owner ruling Q1 (b): a part in the water at the ending draws its splash, no blast.
                if (waterDeathPids != null && ShouldReplaceExplosionWithSplash(waterDeathPids.Contains(pid)))
                {
                    inWaterPids?.Add(pid);
                    continue;
                }
                string name = GhostVisualBuilder.TryExtractPartName(
                    partNodes[i].GetValue("name") ?? partNodes[i].GetValue("part")) ?? string.Empty;
                if (!potentialByName.TryGetValue(name, out float potential))
                {
                    potential = ResolvePartExplosionPotential(name.Length > 0 ? name : null, lookup);
                    potentialByName[name] = potential;
                }
                pids.Add(pid);
                positions.Add(pos.Value);
                powers.Add(StockPartExplosionPower(potential, surfaceSpeedMps));
            }
            return skipped;
        }

        /// <summary>
        /// The power of the strongest planned blast (0 for none, at most 1). FXMonger plays one
        /// sound per blast at that blast's power; a caller that plays a single sound of its own
        /// when FXMonger did not sizes it by the loudest.
        /// </summary>
        internal static double VesselEndBlastLoudestPower(IList<FxMongerPlannedBlast> plan)
        {
            double loudest = 0.0;
            if (plan == null) return loudest;
            for (int i = 0; i < plan.Count; i++)
            {
                double p = plan[i].Power;
                if (!double.IsNaN(p) && p > loudest) loudest = p;
            }
            return loudest > 1.0 ? 1.0 : loudest;
        }

        /// <summary>
        /// The grep-stable summary of an end explosion: the inputs, then each planned blast (at most
        /// <see cref="VesselEndBlastLogLimit"/>) as <c>[i] power= prefabIndex= sources=</c>.
        /// </summary>
        internal static string FormatVesselEndBlastPlan(
            int parts, int skipped, double surfaceSpeedMps, string speedSource, string route,
            IList<FxMongerPlannedBlast> blasts)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            int count = blasts != null ? blasts.Count : 0;
            sb.Append("parts=").Append(parts.ToString(ic))
                .Append(" skipped=").Append(skipped.ToString(ic))
                .Append(" srfSpeed=").Append(surfaceSpeedMps.ToString("F1", ic))
                .Append(" speedSource=").Append(speedSource ?? "none")
                .Append(" speedOffset=").Append(StockPartExplosionSpeedOffset(surfaceSpeedMps).ToString("0.##", ic))
                .Append(" route=").Append(route ?? "-")
                .Append(" blasts=").Append(count.ToString(ic));
            for (int i = 0; i < count && i < VesselEndBlastLogLimit; i++)
            {
                FxMongerPlannedBlast b = blasts[i];
                sb.Append(" [").Append(i.ToString(ic)).Append("] power=").Append(b.Power.ToString("0.###", ic))
                    .Append(" prefabIndex=")
                    .Append(StockExplosionPrefabCache.ResolvePrefabIndex(b.Power, FallbackExplosionLook.StockPrefabCount).ToString(ic))
                    .Append(" sources=").Append(b.Sources.ToString(ic));
            }
            if (count > VesselEndBlastLogLimit)
                sb.Append(" ... ").Append((count - VesselEndBlastLogLimit).ToString(ic)).Append(" more");
            return sb.ToString();
        }

        /// <summary>
        /// Plays a Destroyed ending as stock's crash would: <c>Part.explode</c> for every part still
        /// on the ghost, at the part, in one frame, so FXMonger's own merge combines them. Under the
        /// pause menu, or with no live FXMonger, each part's blast is drawn as a silent stock copy
        /// (<see cref="GhostVisualBuilder.SpawnFallbackExplosionFx"/>), which merges the same way,
        /// or, before the session's first flight, the planned (merged) blasts hand-built. False, with nothing
        /// drawn, when no part resolves; the caller then plays its single length-sized blast.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool TryPlayVesselEndBlasts(
            GhostPlaybackState state, ConfigNode snapshot, float vesselLength, bool audioPaused, string context,
            HashSet<uint> carriedOnPids = null)
        {
            return TryPlayVesselEndBlasts(state, snapshot, vesselLength, audioPaused, context,
                out bool _, out double _, out bool _, carriedOnPids);
        }

        /// <summary>
        /// <see cref="TryPlayVesselEndBlasts(GhostPlaybackState, ConfigNode, float, bool, string)"/>
        /// for a caller that plays its own explosion sound when FXMonger did not (the Space
        /// Center): <paramref name="fxMongerQueued"/> says whether FXMonger took at least one part
        /// blast (it then plays stock's sound), <paramref name="loudestPower"/> is the strongest
        /// planned blast (<see cref="VesselEndBlastLoudestPower"/>), 0 when nothing was drawn.
        /// <paramref name="onlyWater"/>: no blast and no sound, every part left is in the water or
        /// flies on in a piece of the breakup (<paramref name="carriedOnPids"/>).
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool TryPlayVesselEndBlasts(
            GhostPlaybackState state, ConfigNode snapshot, float vesselLength, bool audioPaused, string context,
            out bool fxMongerQueued, out double loudestPower, out bool onlyWater,
            HashSet<uint> carriedOnPids = null)
        {
            fxMongerQueued = false;
            loudestPower = 0.0;
            onlyWater = false;
            if (state == null || state.ghost == null) return false;
            GameObject ghost = state.ghost;
            double speed = PartExplosionSurfaceSpeed(state, out string speedSource);
            var pids = new List<uint>();
            var positions = new List<Vector3d>();
            var powers = new List<double>();
            var inWater = new List<uint>();
            int skipped = CollectVesselEndBlastParts(snapshot, state.logicalPartIds,
                pid => ResolveVisibleGhostPartPosition(ghost, pid), null, speed, pids, positions, powers,
                state.splashWaterDeathPids, inWater, carriedOnPids);
            if (inWater.Count > 0)
                ParsekLog.Info("SplashFx", FormatVesselEndWaterDeathLine(context, inWater, positions.Count));
            if (positions.Count == 0 && inWater.Count > 0)
            {
                // Every part left is in the water: the ending is the splash alone, never the
                // caller's single length-sized blast, nor its explosion sound.
                onlyWater = true;
                return true;
            }
            if (positions.Count == 0 && carriedOnPids != null && carriedOnPids.Count > 0)
            {
                // The pieces have every part that was left: the ship fell apart and lost nothing
                // here, so not the caller's single length-sized blast either.
                onlyWater = true;
                ParsekLog.VerboseRateLimited("ExplosionFx", $"vessel-end-all-carried-{context}",
                    $"End explosion for {context}: none, every part left flies on in a piece " +
                    $"(carriedParts={carriedOnPids.Count.ToString(CultureInfo.InvariantCulture)})", 10.0);
                return true;
            }
            if (positions.Count == 0)
            {
                ParsekLog.VerboseRateLimited("ExplosionFx", $"vessel-end-no-parts-{context}",
                    $"End explosion for {context}: no ghost part to explode (snapshot={(snapshot != null)} " +
                    $"logicalParts={(state.logicalPartIds?.Count ?? 0).ToString(CultureInfo.InvariantCulture)} " +
                    $"skipped={skipped.ToString(CultureInfo.InvariantCulture)}); playing the length-sized blast", 10.0);
                return false;
            }

            List<FxMongerPlannedBlast> plan = FxMongerBlastMerge.Plan(positions, powers);
            loudestPower = VesselEndBlastLoudestPower(plan);
            string route;
            if (!audioPaused && GhostVisualBuilder.IsFxMongerLive())
            {
                int queued = 0;
                string failure = null;
                for (int i = 0; i < positions.Count; i++)
                {
                    if (GhostVisualBuilder.TryTriggerStockExplosionFx((Vector3)positions[i], powers[i], out failure))
                        queued++;
                    else if (queued == 0)
                        break;
                }
                if (queued > 0)
                {
                    fxMongerQueued = true;
                    route = queued == positions.Count ? "fxmonger" : "fxmonger-partial";
                    if (queued < positions.Count)
                        ParsekLog.Warn("ExplosionFx",
                            $"End explosion for {context}: FXMonger queued {queued.ToString(CultureInfo.InvariantCulture)}/" +
                            $"{positions.Count.ToString(CultureInfo.InvariantCulture)} part blasts: {failure}");
                }
                else
                {
                    ParsekLog.Warn("ExplosionFx",
                        $"FXMonger.Explode did not queue the end explosion for {context}; drawing stock copies: {failure}");
                    route = "copy-after-failure";
                    route += SpawnFallbackBlasts(positions, powers, plan, vesselLength);
                }
            }
            else
            {
                route = audioPaused ? "copy-paused" : "copy-no-fxmonger";
                route += SpawnFallbackBlasts(positions, powers, plan, vesselLength);
            }

            ParsekLog.VerboseRateLimited("ExplosionFx", $"vessel-end-blasts-{context}",
                $"End explosion for {context}: " +
                FormatVesselEndBlastPlan(positions.Count, skipped, speed, speedSource, route, plan), 10.0);
            return true;
        }

        /// <summary>
        /// The one line of a Destroyed ending whose parts in the water play no blast (owner ruling
        /// Q1 b): how many, their pids (at most <see cref="VesselEndBlastLogLimit"/>), and how many
        /// parts above the water still explode.
        /// </summary>
        internal static string FormatVesselEndWaterDeathLine(string context, IList<uint> inWaterPids, int exploding)
        {
            var ic = CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            sb.Append("Ghost explosion suppressed: end of ").Append(context ?? "?")
                .Append(" inWater=").Append((inWaterPids?.Count ?? 0).ToString(ic))
                .Append(" exploding=").Append(exploding.ToString(ic))
                .Append(" pids=[");
            int n = inWaterPids == null ? 0 : Math.Min(inWaterPids.Count, VesselEndBlastLogLimit);
            for (int i = 0; i < n; i++)
            {
                if (i > 0) sb.Append(",");
                sb.Append(inWaterPids[i].ToString(ic));
            }
            if (inWaterPids != null && inWaterPids.Count > n) sb.Append(",...");
            sb.Append("] reason=destroyed-in-water (stock shows only the splash, owner ruling Q1 2026-11-28)");
            return sb.ToString();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Vector3d? ResolveVisibleGhostPartPosition(GameObject ghost, uint pid)
        {
            Transform t = GhostVisualBuilder.FindGhostPartTransform(ghost, pid);
            if (t == null || !t.gameObject.activeSelf) return null;
            return (Vector3d)t.position;
        }

        // With stock copies kept, one copy per part, which the copy path merges as FXMonger does;
        // without them (no flight yet this session) the hand-built explosion per planned blast,
        // since it does not merge. Returns the route suffix.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string SpawnFallbackBlasts(List<Vector3d> positions, List<double> powers,
            List<FxMongerPlannedBlast> plan, float vesselLength)
        {
            if (StockExplosionPrefabCache.HasCopies)
            {
                for (int i = 0; i < positions.Count; i++)
                    GhostVisualBuilder.SpawnFallbackExplosionFx((Vector3)positions[i], powers[i], vesselLength);
                return "";
            }
            for (int i = 0; i < plan.Count; i++)
            {
                double p = plan[i].Power;
                GhostVisualBuilder.SpawnFallbackExplosionFx((Vector3)plan[i].Position,
                    p < 0.0 ? 0.0 : (p > 1.0 ? 1.0 : p), vesselLength);
            }
            return "-handbuilt";
        }
    }
}
