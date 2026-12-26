using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// KSP's cheat switches as they were when the teleport test mode began (multiplayer design 7.12: practice does
    /// not count against you). They are plain static fields that no load resets (decompiled, KSP 1.12.5: only the
    /// toggles of the debug menu write <c>CheatOptions</c>), so one switched on for the practice would still be on
    /// afterwards. In a race save alone: the caller asks. The heat switch of the debug menu's Resources page lasts as long and goes with them.
    /// </summary>
    internal static class CheatSwitchMemory
    {
        internal const string HeatOff = "HeatOff";

        internal static Func<Dictionary<string, bool>> ReadForTesting;
        internal static Action<string, bool> WriteForTesting;

        private static Dictionary<string, bool> before;

        /// <summary>The test mode begins. Nothing while it goes on: the switches are the practice's then.</summary>
        internal static void Remember()
        {
            if (before == null)
                before = ReadForTesting != null ? ReadForTesting() : Read();
        }

        /// <summary>The test mode ended in this process: what the practice changed goes back.</summary>
        internal static void PutBack(string site)
        {
            if (before == null)
                return;
            Dictionary<string, bool> was = before, now = ReadForTesting != null ? ReadForTesting() : Read();
            before = null;
            var changed = new List<string>();
            foreach (KeyValuePair<string, bool> value in was)
            {
                bool current;
                if (!now.TryGetValue(value.Key, out current) || current == value.Value)
                    continue;
                if (WriteForTesting != null)
                    WriteForTesting(value.Key, value.Value);
                else
                    Write(value.Key, value.Value);
                changed.Add(value.Key + "=" + value.Value);
            }
            if (changed.Count > 0)
                ParsekLog.Info(OffTimelineMode.Tag, "Cheat switches put back as before the test mode: " + string.Join(",", changed) + " at=" + site);
        }

        private static Dictionary<string, bool> Read()
        {
            var values = new Dictionary<string, bool>(StringComparer.Ordinal);
            foreach (FieldInfo field in typeof(CheatOptions).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (field.FieldType == typeof(bool))
                    values[field.Name] = (bool)field.GetValue(null);
            }
            values[HeatOff] = DebugActions.HeatOff;
            return values;
        }

        private static void Write(string name, bool value)
        {
            if (name != HeatOff)
            {
                typeof(CheatOptions).GetField(name).SetValue(null, value);
                return;
            }
            DebugActions.ForgetHeatPress(value);
            WriteHeat(!value);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void WriteHeat(bool on)
        {
            if (ResourceSetup.Instance != null)
                ResourceSetup.Instance.ResConfig.HeatEnabled = on;
        }

        internal static void ResetForTesting()
        {
            before = null;
            ReadForTesting = null;
            WriteForTesting = null;
        }
    }
}
