using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>What a mast of the player's chosen height changes on the shortest model.</summary>
    internal sealed class ExtensibleMastPlan
    {
        internal string ModuleName;
        internal int Segments;
        /// <summary>The upper assembly, and how far it goes up from <see cref="OriginTransform"/>'s place
        /// (its own where that is missing), or from zero when <see cref="UpperFromZero"/>.</summary>
        internal string UpperTransform, OriginTransform;
        internal bool UpperFromZero;
        internal float UpperRise;
        /// <summary>The templates, none of which shows itself.</summary>
        internal string[] Templates;
        /// <summary>The copies: a template and its height above the template's own place.</summary>
        internal readonly List<KeyValuePair<string, float>> Copies = new List<KeyValuePair<string, float>>();
        /// <summary>The stays, stretched along their height. Null for none.</summary>
        internal string StretchedTransform;
        internal float Stretch = 1f;
        /// <summary>The helpers and unchosen variants the module hides.</summary>
        internal string[] Hidden = new string[0];
    }

    /// <summary>
    /// Pure rules for the KIU Pack's two masts of a chosen height (source read, commit 7466cc9): the
    /// CZ-10B launch tower (<c>CZ10BLaunchErector.SetHeightSegments</c>) and the recovery ship's net
    /// (<c>LHZNetController.SetHeightSegments</c>). Both build their height when the part starts, so a
    /// ghost cloned from the prefab has the shortest one with the templates still in it.
    /// </summary>
    internal static class GhostExtensibleMast
    {
        internal const string SegmentsKey = "heightSegments";
        internal const string VariantSwitcherModule = "ModuleB9PartSwitch";
        internal const int NetMostSegments = 15;
        /// <summary>The height of the net's stays at no segment, in metres of its own model.</summary>
        internal const float NetStayHeight = 48f;
        private const int BayUnits = 6;

        /// <summary>The part's mast at its saved height; null for a part without one.</summary>
        internal static ExtensibleMastPlan Resolve(ConfigNode partConfig, ConfigNode snapshotPart)
        {
            ConfigNode tower = GhostConfigurableTank.FindModule(partConfig, ModPartModuleTable.LaunchErectorModuleName);
            if (tower != null) return ResolveTower(tower, partConfig, snapshotPart);
            ConfigNode net = GhostConfigurableTank.FindModule(partConfig, ModPartModuleTable.RecoveryNetModuleName);
            return net != null ? ResolveNet(net, snapshotPart) : null;
        }

        private static ExtensibleMastPlan ResolveTower(ConfigNode module, ConfigNode partConfig, ConfigNode snapshotPart)
        {
            // The defaults are the fields' own.
            float length = Math.Max(0.01f, GhostConfigurableTank.Number(module.GetValue("heightSegmentLength"), 0.5f));
            int most = Math.Max(0, GhostConfigurableTank.Whole(module.GetValue("maxHeightSegments"), 90));
            int inModel = GhostConfigurableTank.Whole(module.GetValue("modelHeightSegments"), 2);
            var plan = new ExtensibleMastPlan
            {
                ModuleName = ModPartModuleTable.LaunchErectorModuleName,
                Segments = Segments(module, snapshotPart, ModPartModuleTable.LaunchErectorModuleName, 2, most),
                UpperTransform = "HeightAdjustableUpper", OriginTransform = "HeightUpperOrigin",
                Templates = new string[BayUnits],
            };
            for (int units = 1; units <= BayUnits; units++) plan.Templates[units - 1] = TowerTemplate(units);
            plan.UpperRise = (plan.Segments - inModel) * length;
            int bays = plan.Segments / BayUnits, rest = plan.Segments % BayUnits;
            for (int i = 0; i < bays; i++) Add(plan, BayUnits, i * BayUnits * length);
            if (rest > 0) Add(plan, rest, bays * BayUnits * length);
            // Without the switcher that picks one, the module shows neither of the two variants.
            plan.Hidden = GhostConfigurableTank.FindModule(partConfig, VariantSwitcherModule) != null
                ? new[] { "NativeStretch" } : new[] { "NativeStretch", "Fairing75", "LowerLegR7" };
            return plan;
        }

        private static ExtensibleMastPlan ResolveNet(ConfigNode module, ConfigNode snapshotPart)
        {
            var plan = new ExtensibleMastPlan
            {
                ModuleName = ModPartModuleTable.RecoveryNetModuleName,
                Segments = Segments(module, snapshotPart, ModPartModuleTable.RecoveryNetModuleName, 0, NetMostSegments),
                UpperTransform = "LHZHeightUpper", UpperFromZero = true,
                Templates = new[] { "LHZHeightTemplate" }, StretchedTransform = "LHZHeightStays",
            };
            plan.UpperRise = plan.Segments;
            plan.Stretch = (NetStayHeight + plan.Segments) / NetStayHeight;
            for (int i = 0; i < plan.Segments; i++)
                plan.Copies.Add(new KeyValuePair<string, float>(plan.Templates[0], i));
            return plan;
        }

        private static void Add(ExtensibleMastPlan plan, int units, float height)
            => plan.Copies.Add(new KeyValuePair<string, float>(TowerTemplate(units), height));

        private static string TowerTemplate(int units)
            => units == 1 ? "HeightExtensionTemplate" : units == BayUnits ? "HeightBayTemplate" : "HeightRemainder" + units;

        private static int Segments(ConfigNode module, ConfigNode snapshotPart, string moduleName, int fallback, int most)
        {
            int authored = GhostConfigurableTank.Whole(module.GetValue(SegmentsKey), fallback);
            int saved = GhostConfigurableTank.Whole(
                GhostConfigurableTank.FindModule(snapshotPart, moduleName)?.GetValue(SegmentsKey), authored);
            return Math.Max(0, Math.Min(most, saved));
        }
    }
}
