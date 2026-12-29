using System;
using System.Globalization;
using System.Reflection;

namespace Parsek.TestCommands
{
    /// <summary>
    /// SmokeScreen's particle limit out of the way while a sweep step runs (design-part-ghost-parity.md,
    /// "SmokeScreen's particle limit"). A wave burns several real engines at once, which together pass a
    /// limit that one ship in play does not, and a thinned plume is no picture to compare with. Ghosts
    /// built meanwhile read the lifted value too.
    /// </summary>
    internal static class PartParitySmokeScreenLimit
    {
        internal const int Lifted = 1000000;
        private const string Tag = "PartParity";
        private const BindingFlags Own = BindingFlags.Instance | BindingFlags.NonPublic;

        /// <summary>
        /// Writes the limit into the mod's live settings and returns the one it had; null when there is
        /// no SmokeScreen or it cannot be done. The mod saves changed settings to its folder; marking
        /// them as saved keeps the test value out of that file.
        /// </summary>
        internal static int? Set(int limit)
        {
            try
            {
                object config = GhostSmokeScreenSettings.LiveConfig();
                if (config == null) return null;
                Type type = config.GetType();
                FieldInfo field = type.GetField(GhostSmokeScreenSettings.LimitField);
                FieldInfo saved = type.GetField("saved", Own);
                PropertyInfo current = type.GetProperty("Current", Own);
                if (field == null || saved == null || current == null)
                {
                    ParsekLog.Warn(Tag, "smokescreen limit left alone: the mod's settings have changed their members");
                    return null;
                }
                int before = (int)field.GetValue(config);
                field.SetValue(config, limit);
                saved.SetValue(config, current.GetValue(config, null));
                ParsekLog.Info(Tag, "smokescreen limit " + before.ToString(CultureInfo.InvariantCulture)
                    + " -> " + limit.ToString(CultureInfo.InvariantCulture));
                return before;
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, $"smokescreen limit left alone: {ex.GetType().Name}: {ex.Message}");
                return null;
            }
        }
    }
}
