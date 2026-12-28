using System;
using System.Globalization;

namespace Parsek
{
    /// <summary>Where the pieces of one lengthened tank stand, along its own model's long axis.</summary>
    internal sealed class ConfigurableTankPlan
    {
        internal string BottomTransform = "tankBottom", TopTransform = "tankTop", TemplateTransform = "extensionTemplate";
        internal float SegmentLength, BottomCapHeight, MainBodyHeight, BaseHeight, OriginFraction;
        internal int Segments;

        /// <summary>The part's cap and engine end moves down, the upper end up; the odd segment goes below.</summary>
        internal float BottomOffset => -((Segments + 1) / 2) * SegmentLength;
        internal float TopOffset => Segments / 2 * SegmentLength;

        /// <summary>The height of one added segment: they are put below and above the body in turn.</summary>
        internal float SegmentHeight(int i)
        {
            float bodyBottom = -BaseHeight * OriginFraction + BottomCapHeight;
            return i % 2 == 0
                ? bodyBottom - (i / 2 + 1) * SegmentLength
                : bodyBottom + MainBodyHeight + i / 2 * SegmentLength;
        }
    }

    /// <summary>
    /// Pure rules for the KIU Pack's <c>ConfigurableTank</c> (source read, commit 7466cc9): a tank the
    /// player lengthens in the hangar. The module moves the two ends of the model apart and fills the gap
    /// with copies of a template when the part starts, so the prefab a ghost is cloned from always has the
    /// shortest tank with the template still in it.
    /// </summary>
    internal static class GhostConfigurableTank
    {
        internal const string ModuleName = "ConfigurableTank";
        internal const string SegmentsKey = "segments";
        private const int DefaultMaxSegments = 30;

        /// <summary>The part's tank at its saved length; null for a part without the module or with
        /// sizes the module refuses.</summary>
        internal static ConfigurableTankPlan Resolve(ConfigNode partConfig, ConfigNode snapshotPart)
        {
            ConfigNode module = FindModule(partConfig, ModuleName);
            if (module == null) return null;
            var plan = new ConfigurableTankPlan
            {
                SegmentLength = Number(module.GetValue("segmentLength"), 0f),
                BaseHeight = Number(module.GetValue("baseHeight"), 0f),
                BottomCapHeight = Number(module.GetValue("bottomCapHeight"), 0f),
                MainBodyHeight = Number(module.GetValue("mainBodyHeight"), 0f),
                OriginFraction = Number(module.GetValue("originFraction"), 0f),
            };
            if (!(plan.SegmentLength > 0f && plan.BaseHeight > 0f
                && plan.BottomCapHeight > 0f && plan.MainBodyHeight > 0f)) return null;
            plan.BottomTransform = Name(module.GetValue("bottomTransform"), plan.BottomTransform);
            plan.TopTransform = Name(module.GetValue("topTransform"), plan.TopTransform);
            plan.TemplateTransform = Name(module.GetValue("templateTransform"), plan.TemplateTransform);

            int most = Whole(module.GetValue("maxSegments"), DefaultMaxSegments);
            int authored = Whole(module.GetValue(SegmentsKey), 0);
            int saved = Whole(FindModule(snapshotPart, ModuleName)?.GetValue(SegmentsKey), authored);
            plan.Segments = Math.Max(0, Math.Min(most, saved));
            return plan;
        }

        internal static ConfigNode FindModule(ConfigNode part, string moduleName)
        {
            if (part == null) return null;
            foreach (ConfigNode module in part.GetNodes("MODULE"))
                if (module.GetValue("name") == moduleName) return module;
            return null;
        }

        private static string Name(string text, string fallback)
            => string.IsNullOrEmpty(text?.Trim()) ? fallback : text.Trim();

        internal static int Whole(string text, int fallback)
            => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : fallback;

        internal static float Number(string text, float fallback)
            => float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float value)
                && !float.IsNaN(value) && !float.IsInfinity(value) ? value : fallback;
    }
}
