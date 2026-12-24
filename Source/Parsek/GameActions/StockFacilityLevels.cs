using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// One stock facility as Parsek reads its level: its id, how many live buildings stock
    /// registered for it (<c>ProtoUpgradeable.facilityRefs</c>), the first one's 0-based level
    /// (-1 when that reference is null) and the <c>lvl</c> value of the save's
    /// <c>ScenarioUpgradeableFacilities</c> node stock keeps (<c>ProtoUpgradeable.configNode</c>).
    /// </summary>
    internal struct StockFacilityProbe
    {
        public string Id;
        public int RefCount;
        public int RefLevelIndex;
        public string SavedLvl;
    }

    /// <summary>
    /// Reads stock's facility levels the way stock's own <c>ProtoUpgradeable.GetLevel</c> does
    /// (decompiled KSP 1.12.5): the first registered building's level, else the <c>lvl</c> the
    /// save's facility node holds. The buildings register in
    /// <c>ScenarioUpgradeableFacilities.RegisterUpgradeable</c> only once the scene's facility
    /// objects start, after the scenario modules loaded (<c>OnAwake</c> clears
    /// <c>protoUpgradeables</c> and <c>OnLoad</c> rebuilds it from the save's nodes with
    /// <c>configNode</c> only), so in <c>ParsekScenario.OnLoad</c> and the load's first walks no
    /// building is registered in any scene and the saved level is the answer. Read by the
    /// uninstall gap takeover and by the install baseline's capture. References no Parsek type
    /// beyond this file.
    /// </summary>
    internal static class StockFacilityLevels
    {
        /// <summary>How many levels every stock facility has.</summary>
        internal const int StockLevelCount = 3;

        /// <summary>The 0-based level and the number of levels of a building another mod gave a
        /// different number of levels: detail names of the upgrade event and sparse keys of its
        /// ledger row (<c>GameAction.FacilityLevelIndex</c>, <c>FacilityLevelCount</c>).</summary>
        internal const string OwnLevelIndexKey = "levelIndex";
        internal const string OwnLevelCountKey = "levelCount";

        /// <summary>
        /// Facilities a supported mod adds that have another number of levels. ResearchBodies'
        /// Observatory has two (its <c>UpgradeLevels</c> array), so stock's normalized 1.0 is
        /// its level 2. The table and not the live building answers: levels are read while a
        /// save loads, before any building exists.
        /// </summary>
        private static readonly IReadOnlyDictionary<string, int> ModLevelCounts =
            new Dictionary<string, int>(StringComparer.Ordinal)
            {
                ["SpaceCenter/Observatory"] = 2,
            };

        /// <summary>Pure: how many levels the facility <paramref name="facilityId"/> has.</summary>
        internal static int LevelCountOf(string facilityId)
        {
            int count;
            return facilityId != null && ModLevelCounts.TryGetValue(facilityId, out count)
                ? count : StockLevelCount;
        }

        /// <summary>
        /// Pure: true when a live building with top level <paramref name="maxLevelIndex"/>
        /// (0-based, stock's <c>MaxLevel</c>; 0 = not loaded) has another number of levels than
        /// <see cref="LevelCountOf"/>, so a ledger tier does not name one of its levels.
        /// </summary>
        internal static bool HasOwnLevelCount(string facilityId, int maxLevelIndex)
        {
            return maxLevelIndex > 0 && maxLevelIndex + 1 != LevelCountOf(facilityId);
        }

        /// <summary>
        /// Pure: the event detail part naming level <paramref name="levelIndex"/> of a building
        /// that <see cref="HasOwnLevelCount"/>, else null.
        /// </summary>
        internal static string BuildOwnLevelDetail(string facilityId, int levelIndex, int maxLevelIndex)
        {
            if (!HasOwnLevelCount(facilityId, maxLevelIndex))
                return null;
            return OwnLevelIndexKey + "=" + levelIndex.ToString(CultureInfo.InvariantCulture)
                + ";" + OwnLevelCountKey + "=" + (maxLevelIndex + 1).ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Pure: reads a building's own level index and count. False, with both 0, when either
        /// is missing, unreadable or impossible (fewer than two levels, a negative index).
        /// </summary>
        internal static bool TryParseOwnLevel(string indexText, string countText, out int index, out int count)
        {
            if (int.TryParse(indexText, NumberStyles.Integer, CultureInfo.InvariantCulture, out index)
                && int.TryParse(countText, NumberStyles.Integer, CultureInfo.InvariantCulture, out count)
                && count > 1 && index >= 0)
                return true;
            index = 0;
            count = 0;
            return false;
        }

        /// <summary>
        /// Pure: the 1-based level, not clamped, of a normalized level as stock computes it
        /// (<c>UpgradeableObject.GetNormLevel</c>: 0-based level / highest level).
        /// </summary>
        internal static int LevelFromNormalized(string facilityId, double normalizedLevel)
        {
            return (int)Math.Round(normalizedLevel * (LevelCountOf(facilityId) - 1)) + 1;
        }

        /// <summary>
        /// Pure: the ledger tier (1 = basic, 2 = upgraded, 3 = fully upgraded) of a stock
        /// normalized facility level (0, 0.5, 1 for stock's three tiers), the same mapping
        /// the upgrade row converter uses, clamped to 1..3 (1..2 for a two-level facility,
        /// <see cref="LevelCountOf"/>).
        /// </summary>
        internal static int LedgerLevelFromNormalized(string facilityId, float normalizedLevel)
        {
            if (float.IsNaN(normalizedLevel) || float.IsInfinity(normalizedLevel))
                return 1;
            return ClampLedgerLevel(facilityId, LevelFromNormalized(facilityId, normalizedLevel));
        }

        /// <summary>
        /// Pure: the stock normalized level (0, 0.5, 1) of a ledger tier (1..3, clamped); the
        /// inverse of <see cref="LedgerLevelFromNormalized"/>.
        /// </summary>
        internal static float NormalizedFromLedgerLevel(string facilityId, int ledgerLevel)
        {
            return (ClampLedgerLevel(facilityId, ledgerLevel) - 1) / (float)(LevelCountOf(facilityId) - 1);
        }

        private static int ClampLedgerLevel(string facilityId, int level)
        {
            if (level < 1) return 1;
            int top = LevelCountOf(facilityId);
            return level > top ? top : level;
        }

        /// <summary>
        /// Pure: the ledger level (1..3) of every stock facility, or null with
        /// <paramref name="deferral"/> naming why the levels are not readable yet. A facility
        /// with a registered building reads that building's level; one without reads the
        /// saved <c>lvl</c> (<paramref name="fromSave"/> counts those). No facility at all
        /// (stock's facility scenario has not loaded, or the game mode has none) or one with
        /// neither reading defers.
        /// </summary>
        internal static Dictionary<string, int> ResolveLedgerLevels(
            IReadOnlyList<StockFacilityProbe> probes, out int fromSave, out string deferral)
        {
            fromSave = 0;
            deferral = null;
            if (probes == null || probes.Count == 0)
            {
                deferral = "stock's facility scenario holds no facility yet";
                return null;
            }
            var result = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < probes.Count; i++)
            {
                StockFacilityProbe p = probes[i];
                if (string.IsNullOrEmpty(p.Id))
                    continue;
                if (p.RefCount > 0)
                {
                    if (p.RefLevelIndex < 0)
                    {
                        deferral = "facility " + p.Id + " has a null building reference";
                        return null;
                    }
                    // Ledger levels are 1..3; stock's are 0-based.
                    result[p.Id] = p.RefLevelIndex + 1;
                    continue;
                }
                float norm;
                if (p.SavedLvl != null
                    && float.TryParse(p.SavedLvl, NumberStyles.Float, CultureInfo.InvariantCulture, out norm)
                    && !float.IsNaN(norm) && !float.IsInfinity(norm))
                {
                    result[p.Id] = LedgerLevelFromNormalized(p.Id, norm);
                    fromSave++;
                    continue;
                }
                deferral = "facility " + p.Id + " has neither a building nor a saved level";
                return null;
            }
            if (result.Count == 0)
            {
                deferral = "stock's facility scenario names no facility";
                return null;
            }
            return result;
        }

        /// <summary>
        /// Pure: fills <paramref name="into"/> with every stock facility's normalized level
        /// (0, 0.5, 1), resolved as <see cref="ResolveLedgerLevels"/> does. On a deferral
        /// <paramref name="into"/> is left unchanged and false comes back with the reason.
        /// </summary>
        internal static bool TryReadNormalized(
            IReadOnlyList<StockFacilityProbe> probes,
            Dictionary<string, float> into,
            out int fromSave,
            out string deferral)
        {
            Dictionary<string, int> levels = ResolveLedgerLevels(probes, out fromSave, out deferral);
            if (levels == null || into == null)
                return false;
            into.Clear();
            foreach (var kvp in levels)
                into[kvp.Key] = NormalizedFromLedgerLevel(kvp.Key, kvp.Value);
            return true;
        }

        /// <summary>
        /// Pure: the facility clause of a baseline capture line: how many levels were read, how
        /// many came from the save's facility node and which facilities are above level 1, or
        /// the deferral reason.
        /// </summary>
        internal static string FormatReadLevels(
            IReadOnlyDictionary<string, float> levels, int fromSave, string deferral)
        {
            if (deferral != null)
                return "facility levels deferred: " + deferral;
            int count = levels != null ? levels.Count : 0;
            var names = new List<string>();
            if (levels != null)
            {
                foreach (var kvp in levels)
                {
                    int ledgerLevel = LedgerLevelFromNormalized(kvp.Key, kvp.Value);
                    if (ledgerLevel > 1)
                        names.Add(kvp.Key + ":" + ledgerLevel.ToString(CultureInfo.InvariantCulture));
                }
            }
            names.Sort(StringComparer.Ordinal);
            return "facility levels: " + count.ToString(CultureInfo.InvariantCulture) + " read, "
                + fromSave.ToString(CultureInfo.InvariantCulture)
                + " from the save's facility node, " + names.Count.ToString(CultureInfo.InvariantCulture)
                + " above level 1 [" + string.Join(",", names.ToArray()) + "]";
        }

        /// <summary>One <see cref="StockFacilityProbe"/> per facility stock's scenario holds.</summary>
        [System.Runtime.CompilerServices.MethodImpl(
            System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        internal static List<StockFacilityProbe> ReadLive()
        {
            var result = new List<StockFacilityProbe>();
            var protos = ScenarioUpgradeableFacilities.protoUpgradeables;
            if (protos == null)
                return result;
            foreach (var kv in protos)
            {
                var proto = kv.Value;
                var probe = new StockFacilityProbe { Id = kv.Key, RefLevelIndex = -1 };
                if (proto != null)
                {
                    if (proto.facilityRefs != null && proto.facilityRefs.Count > 0)
                    {
                        probe.RefCount = proto.facilityRefs.Count;
                        if (proto.facilityRefs[0] != null)
                            probe.RefLevelIndex = proto.facilityRefs[0].FacilityLevel;
                    }
                    if (proto.configNode != null)
                        probe.SavedLvl = proto.configNode.GetValue("lvl");
                }
                result.Add(probe);
            }
            return result;
        }
    }
}
