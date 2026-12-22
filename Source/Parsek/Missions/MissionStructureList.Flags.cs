using System;
using System.Collections.Generic;

namespace Parsek
{
    internal static partial class MissionStructureListBuilder
    {
        /// <summary>The Event text of a flag row whose flag has no name.</summary>
        internal const string FlagPlantedBare = "Flag planted";

        /// <summary>The Event head of a named flag row: <c>"Flag planted: Mun Base"</c>.</summary>
        internal const string FlagPlantedHead = "Flag planted: ";

        /// <summary>
        /// The Event text of a flag plant: <c>"Flag planted: Mun Base"</c>, or
        /// <see cref="FlagPlantedBare"/> when the flag has no name. Pure.
        /// </summary>
        internal static string FlagPlantedLabel(string siteName)
        {
            string name = siteName?.Trim();
            return string.IsNullOrEmpty(name) ? FlagPlantedBare : FlagPlantedHead + name;
        }

        /// <summary>
        /// Where a flag stands, as a Location cell: the body the flag recorded, else the body
        /// its recording was at then, else the recording's start body. Never a biome: none is
        /// recorded with a flag. Pure.
        /// </summary>
        internal static string FlagLocation(Recording rec, FlagEvent flag)
        {
            string body = flag.bodyName;
            if (string.IsNullOrEmpty(body)) body = StructureLocationFormatter.BodyAtUT(rec, flag.ut);
            if (string.IsNullOrEmpty(body)) body = rec?.StartBodyName;
            return StructureLocationFormatter.BodyBiome(body, null);
        }

        /// <summary>True when two recorded flags are one plant seen on two recordings: the
        /// same name and body within <see cref="ActionDedupToleranceSeconds"/>. Pure.</summary>
        internal static bool IsSameFlagPlant(FlagEvent a, FlagEvent b)
            => Math.Abs(a.ut - b.ut) <= ActionDedupToleranceSeconds
               && string.Equals(a.flagSiteName ?? "", b.flagSiteName ?? "", StringComparison.Ordinal)
               && string.Equals(a.bodyName ?? "", b.bodyName ?? "", StringComparison.Ordinal);

        // One row per flag a kerbal of the mission planted (Recording.FlagEvents; the flag is
        // captured on the recording that was flying, the kerbal's during an EVA). Debris
        // carries no flags. A flag recorded on two recordings of the tree is one row, on the
        // recording read first (ordinal id order, deterministic).
        private static void AddFlagSteps(List<StructureStep> steps, BuildContext ctx)
        {
            if (ctx.Tree.Recordings == null) return;
            var orderedRecs = new List<Recording>(ctx.Tree.Recordings.Values);
            orderedRecs.Sort((a, b) => string.CompareOrdinal(a?.RecordingId, b?.RecordingId));
            var shown = new List<FlagEvent>();
            foreach (Recording rec in orderedRecs)
            {
                if (rec?.FlagEvents == null || rec.FlagEvents.Count == 0 || rec.IsDebris) continue;
                foreach (FlagEvent flag in rec.FlagEvents)
                {
                    bool duplicate = false;
                    for (int i = 0; i < shown.Count; i++)
                    {
                        if (!IsSameFlagPlant(shown[i], flag)) continue;
                        duplicate = true;
                        break;
                    }
                    if (duplicate)
                    {
                        ctx.SkippedFlagDuplicates++;
                        continue;
                    }
                    shown.Add(flag);
                    string full = FlagPlantedLabel(flag.flagSiteName);
                    string label = full.Length <= EventCellCharBudget
                        ? full
                        : full.Substring(0, EventCellCharBudget - 3) + "...";
                    steps.Add(new StructureStep
                    {
                        UT = flag.ut,
                        Kind = StructureStepKind.Flag,
                        Label = label,
                        Tooltip = label == full ? null : full,
                        Location = FlagLocation(rec, flag),
                        VesselName = ctx.VesselOf(rec.RecordingId),
                        RecordingId = rec.RecordingId,
                    });
                }
            }
        }
    }
}
