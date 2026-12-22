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
        /// <summary>How many levels each stock building has; the ledger's tiers are these.</summary>
        internal const int StockLevelCount = 3;

        /// <summary>
        /// Pure: the ledger tier (1 = basic, 2 = upgraded, 3 = fully upgraded) of a stock
        /// normalized facility level (0, 0.5, 1 for stock's three tiers), the same mapping
        /// the upgrade row converter uses, clamped to 1..3.
        /// </summary>
        internal static int LedgerLevelFromNormalized(float normalizedLevel)
        {
            if (float.IsNaN(normalizedLevel) || float.IsInfinity(normalizedLevel))
                return 1;
            return ClampLedgerLevel((int)Math.Round(normalizedLevel * 2) + 1);
        }

        /// <summary>
        /// Pure: the stock normalized level (0, 0.5, 1) of a ledger tier (1..3, clamped); the
        /// inverse of <see cref="LedgerLevelFromNormalized"/>.
        /// </summary>
        internal static float NormalizedFromLedgerLevel(int ledgerLevel)
        {
            return (ClampLedgerLevel(ledgerLevel) - 1) / 2f;
        }

        private static int ClampLedgerLevel(int level)
        {
            if (level < 1) return 1;
            if (level > 3) return 3;
            return level;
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
                    result[p.Id] = LedgerLevelFromNormalized(norm);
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
                into[kvp.Key] = NormalizedFromLedgerLevel(kvp.Value);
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
                    int ledgerLevel = LedgerLevelFromNormalized(kvp.Value);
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
