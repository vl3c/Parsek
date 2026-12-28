using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using HarmonyLib;
using Strategies;

namespace Parsek
{
    /// <summary>
    /// What Strategia (and its fork ReStrategia) adds to stock's strategy rules, read from the
    /// live strategies by type name so Parsek has no reference to the mod:
    /// <list type="bullet">
    /// <item>Levels. <c>UpgradeableStrategy</c> strategies whose config names differ only in the
    /// last character are one strategy; activating one level switches the other off and takes
    /// its price off the setup cost (<c>OnRegister</c>, <c>OnEffectQuery</c>).</item>
    /// <item>Exclusions. <c>IncompatibleRequirement</c> refuses while a strategy whose title
    /// starts with a text is active, <c>IncompatibleGroupRequirement</c> while another strategy
    /// of a group is.</item>
    /// <item>Slots. <c>StrategiaStrategy.CanActivate</c> allows one strategy less than the
    /// building does, and a level change also at the limit.</item>
    /// <item>Memory. <c>ReputationTicker</c> keeps the reputation it gave and its last tick, and
    /// hands the first over to the level that replaces it; <c>AdvanceEffect</c> remembers that it
    /// paid.</item>
    /// </list>
    /// </summary>
    internal static class StrategiaStrategies
    {
        private const string Tag = "Strategia";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        internal const string StrategyType = "StrategiaStrategy";
        internal const string UpgradeableType = "UpgradeableStrategy";
        internal const string IncompatibleType = "IncompatibleRequirement";
        internal const string IncompatibleGroupType = "IncompatibleGroupRequirement";
        internal const string TickerType = "ReputationTicker";
        internal const string AdvanceType = "AdvanceEffect";

        private static readonly Lazy<bool> loaded = new Lazy<bool>(() =>
            AccessTools.TypeByName("ReStrategia." + StrategyType) != null
            || AccessTools.TypeByName("Strategia." + StrategyType) != null);

        /// <summary>Test seam. Null in production.</summary>
        internal static bool? LoadedForTesting;

        /// <summary>The slots the mod keeps for a level change: 1 with it, else 0.</summary>
        internal static int ReservedSlots()
        {
            return (LoadedForTesting ?? loaded.Value) ? 1 : 0;
        }

        /// <summary>Pure: whether <paramref name="type"/> is or derives from the mod's class
        /// <paramref name="name"/>.</summary>
        internal static bool IsModType(Type type, string name)
        {
            for (Type t = type; t != null; t = t.BaseType)
                if (t.Name == name && (t.Namespace == "ReStrategia" || t.Namespace == "Strategia"))
                    return true;
            return false;
        }

        /// <summary>Pure: the family of a levelled strategy, its config name without the level,
        /// cut the way the mod cuts it (every trailing copy of the last character).</summary>
        internal static string FamilyOf(string configName)
        {
            if (string.IsNullOrEmpty(configName)) return null;
            string family = configName.TrimEnd(configName[configName.Length - 1]);
            return family.Length > 0 ? family : null;
        }

        /// <summary>One stock strategy as the reservation rules see it.</summary>
        internal static StrategyTagInfo Describe(Strategy strategy)
        {
            var info = new StrategyTagInfo(strategy?.Config?.Name, strategy?.Config != null ? strategy.GroupTags : null);
            if (strategy?.Config == null || !IsModType(strategy.GetType(), StrategyType)) return info;
            info.Title = strategy.Config.Title;
            if (IsModType(strategy.GetType(), UpgradeableType)) info.Family = FamilyOf(info.Id);
            var effects = strategy.Effects;
            for (int i = 0; effects != null && i < effects.Count; i++)
            {
                if (effects[i] == null) continue;
                Type type = effects[i].GetType();
                if (IsModType(type, IncompatibleType))
                    AddText(ref info.IncompatibleTitles, Read(effects[i], "strategy") as string);
                else if (IsModType(type, IncompatibleGroupType))
                    AddText(ref info.IncompatibleGroups, Read(effects[i], "group") as string);
            }
            return info;
        }

        private static void AddText(ref List<string> list, string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            if (list == null) list = new List<string>();
            list.Add(text);
        }

        private static object Read(object effect, string field)
        {
            FieldInfo info = AccessTools.Field(effect.GetType(), field);
            if (info != null) return info.GetValue(effect);
            ParsekLog.WarnRateLimited(Tag, "field|" + effect.GetType().Name + "." + field,
                effect.GetType().FullName + "." + field + " not found - this Strategia rule is not applied");
            return null;
        }

        /// <summary>
        /// The active level a new activation of <paramref name="strategy"/> replaces, or null.
        /// </summary>
        internal static Strategy ReplacedLevel(Strategy strategy, IList<Strategy> all)
        {
            if (strategy?.Config == null || all == null || !IsModType(strategy.GetType(), UpgradeableType)) return null;
            string family = FamilyOf(strategy.Config.Name);
            for (int i = 0; i < all.Count; i++)
                if (all[i] != null && !ReferenceEquals(all[i], strategy) && all[i].IsActive && IsLevelOf(all[i], family))
                    return all[i];
            return null;
        }

        private static bool IsLevelOf(Strategy strategy, string family)
        {
            return family != null && strategy.Config != null && IsModType(strategy.GetType(), UpgradeableType)
                && FamilyOf(strategy.Config.Name) == family;
        }

        /// <summary>Pure: a setup cost after the price of the level it replaces
        /// (<c>UpgradeableStrategy.OnEffectQuery</c>).</summary>
        internal static double NetCost(double cost, double replacedCost)
        {
            return cost - Math.Min(cost, replacedCost);
        }

        /// <summary>
        /// Writes into <paramref name="node"/> the effect memory a strategy switched on by the
        /// timeline would have had: an advance reads as paid (its payment is a ledger row), a
        /// monthly effect starts at the activation with nothing given, and a
        /// level that replaced another at that moment takes over the reputation the other gave.
        /// The mod does the second itself only while both levels are on, which a level the
        /// timeline switched off first is not. <paramref name="switchedOffAt"/> answers whether
        /// the timeline switched a strategy off at the activation's moment.
        /// </summary>
        internal static void AddEffectMemory(ConfigNode node, Strategy strategy, IList<Strategy> all,
            double activateUT, Func<string, bool> switchedOffAt)
        {
            if (node == null || strategy?.Config == null || !IsModType(strategy.GetType(), StrategyType)) return;
            var effects = strategy.Effects;
            for (int i = 0; effects != null && i < effects.Count; i++)
            {
                if (effects[i] == null) continue;
                Type type = effects[i].GetType();
                if (IsModType(type, AdvanceType))
                    node.AddNode(AdvanceNode());
                else if (IsModType(type, TickerType))
                {
                    float given;
                    string from;
                    bool handedOver = TryFindHandedOver(strategy, all, switchedOffAt, out given, out from);
                    float limit = Read(effects[i], "reputationLimit") as float? ?? given;
                    // Without a node the effect keeps the date and the reputation of the last time
                    // it was on, and pays every month since at once.
                    node.AddNode(TickerNode(activateUT, handedOver ? given : 0f, limit));
                    if (!handedOver) continue;
                    ParsekLog.Info(Tag, "Strategy " + strategy.Config.Name + " takes over reputation given="
                        + given.ToString("R", IC) + " limit=" + limit.ToString("R", IC) + " from " + from);
                }
            }
        }

        private static bool TryFindHandedOver(Strategy strategy, IList<Strategy> all,
            Func<string, bool> switchedOffAt, out float given, out string from)
        {
            given = 0f;
            from = null;
            if (all == null || switchedOffAt == null || !IsModType(strategy.GetType(), UpgradeableType)) return false;
            string family = FamilyOf(strategy.Config.Name);
            for (int i = 0; i < all.Count; i++)
            {
                Strategy other = all[i];
                if (other == null || ReferenceEquals(other, strategy) || other.IsActive || !IsLevelOf(other, family)
                    || !switchedOffAt(other.Config.Name))
                    continue;
                for (int j = 0; j < other.Effects.Count; j++)
                {
                    if (other.Effects[j] == null || !IsModType(other.Effects[j].GetType(), TickerType)) continue;
                    given = Read(other.Effects[j], "reputationGiven") as float? ?? 0f;
                    from = other.Config.Name;
                    // The mod's own threshold for a hand-over.
                    if (given > 0.01f) return true;
                }
            }
            return false;
        }

        /// <summary>Pure: the EFFECT node of an advance that was paid.</summary>
        internal static ConfigNode AdvanceNode()
        {
            var node = new ConfigNode("EFFECT");
            node.AddValue("name", AdvanceType);
            node.AddValue("isActive", "True");
            return node;
        }

        /// <summary>Pure: the EFFECT node of a monthly effect that starts at
        /// <paramref name="activateUT"/> with what the level before it gave, capped like the mod
        /// caps it.</summary>
        internal static ConfigNode TickerNode(double activateUT, float given, float limit)
        {
            var node = new ConfigNode("EFFECT");
            node.AddValue("name", TickerType);
            node.AddValue("lastCheck", activateUT.ToString("R", IC));
            node.AddValue("reputationGiven", Math.Min(given, limit).ToString("R", IC));
            return node;
        }

        internal static void ResetForTesting()
        {
            LoadedForTesting = null;
        }
    }
}
