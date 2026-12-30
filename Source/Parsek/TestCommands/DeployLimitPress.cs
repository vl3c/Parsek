using System.Globalization;

namespace Parsek.TestCommands
{
    /// <summary>
    /// Drags the Deploy Limit slider of a live part in one step: <c>PartAction button=deploylimit</c>. The
    /// slider only writes <c>ModuleAnimateGeneric.deployPercent</c>; stock's FixedUpdate compares that field
    /// with its last value and moves the clip (KSP 1.12.5, decompiled).
    /// </summary>
    internal static class DeployLimitPress
    {
        internal const string EventName = "deployPercent";

        /// <summary>Pure: from any limit to 100 percent, from there to 20, then to 0 (shut), then to 100.</summary>
        internal static float NextPercent(float percent)
            => percent > 99.5f ? 20f : percent > 19.5f && percent < 20.5f ? 0f : 100f;

        internal static void Press(Part part, ModuleAnimateGeneric slider)
        {
            float before = slider.deployPercent;
            slider.deployPercent = NextPercent(before);
            ParsekLog.Info("TestCommands", string.Format(CultureInfo.InvariantCulture,
                "partaction deploy limit: part='{0}' pid={1} percent={2:F1}->{3:F1}",
                part.partInfo?.name, part.persistentId, before, slider.deployPercent));
        }
    }
}
