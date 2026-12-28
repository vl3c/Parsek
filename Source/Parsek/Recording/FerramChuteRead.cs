using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// Reads Ferram Aerospace Research's parachute module, <c>RealChuteFAR</c>, which its configs
    /// put in the place of every <c>ModuleParachute</c>, by reflection with no reference to the
    /// mod (github.com/KSPModStewards/Ferram-Aerospace-Research, <c>RealChuteLite/RealChuteFAR.cs</c>).
    /// It is RealChute's canopy cut down to one per part, so it goes through the RealChute paths as
    /// canopy 0: this class turns its state into RealChute's words and its numbers into the node
    /// shape RealChute persists.
    /// <list type="bullet">
    /// <item>The state is the public property <c>DeploymentState</c> (NONE, STOWED, PREDEPLOYED,
    /// DEPLOYED, CUT). The saved <c>depState</c> is the TRANSLATED word of it, so a node's word is
    /// read through the mod's own public static words (<see cref="CanonicalState"/>).</item>
    /// <item>The area opens with the diameter in even steps of time (<c>DragDeployment</c>): from
    /// <c>preDeployedDiameter</c> to <c>deployedDiameter</c> over <c>1 / deploymentSpeed</c>
    /// seconds, and <c>currentArea</c> (saved) is where it is.</item>
    /// <item>The two diameters and the speeds are not saved: the main menu writes the diameters
    /// into the part prefab, so an unloaded part takes them from there.</item>
    /// </list>
    /// An install without the mod has no such module, so nothing here runs there.
    /// </summary>
    internal static class FerramChuteRead
    {
        internal const string ModuleName = "RealChuteFAR";
        internal const string StatePropertyName = "DeploymentState";
        internal const string DeployAltitudeName = "deployAltitude";
        internal const string PreDeployedDiameterName = "preDeployedDiameter";
        internal const string DeployedDiameterName = "deployedDiameter";
        internal const string SemiDeploymentSpeedName = "semiDeploymentSpeed";
        internal const string DeploymentSpeedName = "deploymentSpeed";
        internal const string CurrentAreaName = "currentArea";
        internal const string InvertCanopyName = "invertCanopy";
        internal const string CanopyNameName = "canopyName";
        internal const string CapNameName = "capName";
        internal const string SemiDeployedAnimationName = "semiDeployedAnimation";
        internal const string FullyDeployedAnimationName = "fullyDeployedAnimation";

        // The mod's public static words, in the order of CanonicalWords.
        internal static readonly string[] WordFieldNames = { "stowed", "predeployed", "deployed", "cut" };
        private static readonly string[] CanonicalWords = { "STOWED", "PREDEPLOYED", "DEPLOYED", "CUT" };

        private const BindingFlags InstanceMembers =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        // The game's language is fixed while it runs, so the words are read once per process.
        private static Dictionary<string, string> translatedWords;

        /// <summary>Test seam: the module type the translated words are read from.</summary>
        internal static Func<Type> ModuleTypeForTesting;

        internal static void ResetForTesting()
        {
            ModuleTypeForTesting = null;
            translatedWords = null;
        }

        internal static bool IsModuleName(string moduleName)
            => string.Equals(moduleName, ModuleName, StringComparison.Ordinal);

        /// <summary>Pure: Ferram's chute module, by type name (itself or a base type).</summary>
        internal static bool IsModuleType(Type type)
        {
            for (Type t = type; t != null; t = t.BaseType)
                if (IsModuleName(t.Name))
                    return true;
            return false;
        }

        /// <summary>The live module's state as RealChute's word; null with a reason when unread.</summary>
        internal static string ReadLiveState(object module, out string failure)
        {
            failure = null;
            PropertyInfo p = module?.GetType().GetProperty(StatePropertyName, InstanceMembers);
            if (p == null || !p.CanRead)
            {
                failure = module == null ? "module-null" : "state-property-missing";
                return null;
            }
            try
            {
                return p.GetValue(module, null)?.ToString();
            }
            catch (Exception)
            {
                // The mod's getter throws on a saved word of another language.
                failure = "state-unreadable";
                return null;
            }
        }

        /// <summary>
        /// A live module in the node shape RealChute persists: one canopy with its state, full
        /// deploy height, diameters and opening. False with a reason when the state is unread.
        /// </summary>
        internal static bool TryBuildLiveNode(object module, out ConfigNode node, out string failure)
        {
            node = null;
            string state = ReadLiveState(module, out failure);
            if (state == null)
            {
                failure = failure ?? "state-null";
                return false;
            }
            node = BuildNode(state, ReadNumber(module, DeployAltitudeName), ReadNumber(module, CurrentAreaName), module);
            return true;
        }

        /// <summary>
        /// A saved module (<paramref name="values"/>) in the same shape, with what is not saved
        /// from the part prefab's module (null: the canopy's size stays unread).
        /// </summary>
        internal static ConfigNode BuildSavedNode(ConfigNode values, object prefabModule)
        {
            return BuildNode(CanonicalState(values?.GetValue(RealChuteLiveRead.CanopyStateFieldName)),
                ParseNumber(values?.GetValue(DeployAltitudeName)), ParseNumber(values?.GetValue(CurrentAreaName)),
                prefabModule);
        }

        private static ConfigNode BuildNode(string state, double deployAltitude, double currentArea, object sizes)
        {
            var node = new ConfigNode("MODULE");
            node.AddValue("name", ParachuteProtoModuleRead.RealChuteModuleName);
            ConfigNode c = node.AddNode(ParachuteProtoModuleRead.RealChuteCanopyNodeName);
            if (state != null)
                c.AddValue(RealChuteLiveRead.CanopyStateFieldName, state);
            double pre = ReadNumber(sizes, PreDeployedDiameterName);
            double full = ReadNumber(sizes, DeployedDiameterName);
            double seconds = ClipSeconds(ReadNumber(sizes, DeploymentSpeedName));
            AddNumber(c, RealChuteLiveRead.CanopyDeployAltFieldName, deployAltitude);
            AddNumber(c, RealChuteLiveRead.CanopyPreDeployedDiameterFieldName, pre);
            AddNumber(c, RealChuteLiveRead.CanopyDeployedDiameterFieldName, full);
            AddNumber(c, RealChuteLiveRead.CanopyDeploymentSpeedFieldName, seconds);
            AddNumber(c, RealChuteLiveRead.CanopyTimeFieldName, OpeningElapsed(currentArea, pre, full, seconds));
            c.AddValue(ParachuteProtoModuleRead.EvenDiameterGrowthKey, "True");
            return node;
        }

        /// <summary>
        /// Pure: seconds into the full opening, from the area the canopy has reached. The mod's own
        /// timer is not used: for a frame after the event it still holds the half opening's time.
        /// </summary>
        internal static double OpeningElapsed(double currentArea, double preDiameter, double fullDiameter, double seconds)
        {
            if (!(currentArea >= 0.0) || !(preDiameter > 0.0) || !(fullDiameter > preDiameter) || !(seconds > 0.0))
                return double.NaN;
            double diameter = Math.Sqrt(4.0 * currentArea / Math.PI);
            double share = (diameter - preDiameter) / (fullDiameter - preDiameter);
            // The area is saved as a float: a full canopy may read a hair under full.
            return share <= 0.0 ? 0.0 : share >= 0.9999 ? seconds : share * seconds;
        }

        /// <summary>Pure: the seconds a clip takes, the mod's speed being clips per second.</summary>
        internal static double ClipSeconds(double speed)
            => speed > 0.0 && !double.IsInfinity(speed) ? 1.0 / speed : double.NaN;

        /// <summary>
        /// A saved <c>depState</c> as RealChute's word (upper case): the English word as it is, any
        /// other through the words of the installed mod. Null when neither knows it.
        /// </summary>
        internal static string CanonicalState(string savedWord)
        {
            if (string.IsNullOrEmpty(savedWord))
                return null;
            string word = savedWord.Trim();
            for (int i = 0; i < CanonicalWords.Length; i++)
                if (string.Equals(word, CanonicalWords[i], StringComparison.OrdinalIgnoreCase))
                    return CanonicalWords[i];
            if (translatedWords == null)
                translatedWords = ReadTranslatedWords((ModuleTypeForTesting ?? FindModuleType)());
            if (translatedWords.TryGetValue(word, out string canonical))
                return canonical;
            ParsekLog.WarnRateLimited("GhostVisual", "ferram-chute-word-unknown",
                $"Ferram parachute state '{word}' is in no known language; the chute's saved state is not read", 60.0);
            return null;
        }

        private static Dictionary<string, string> ReadTranslatedWords(Type moduleType)
        {
            var words = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; moduleType != null && i < WordFieldNames.Length; i++)
            {
                try
                {
                    FieldInfo f = moduleType.GetField(WordFieldNames[i], BindingFlags.Static | BindingFlags.Public);
                    if (f?.GetValue(null) is string word && word.Length > 0)
                        words[word.Trim()] = CanonicalWords[i];
                }
                catch (Exception)
                {
                    // Left out: its word then reads as unknown.
                }
            }
            return words;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Type FindModuleType() => AssemblyLoader.GetClassByName(typeof(PartModule), ModuleName);

        /// <summary>A number field of a live or prefab module; NaN when absent or not finite.</summary>
        internal static double ReadNumber(object module, string name)
        {
            object raw = ReadField(module, name);
            double v = raw is float f ? f : raw is double d ? d : double.NaN;
            return double.IsInfinity(v) ? double.NaN : v;
        }

        /// <summary>A field of a live or prefab module; null when absent.</summary>
        internal static object ReadField(object module, string name)
        {
            FieldInfo f = module?.GetType().GetField(name, InstanceMembers);
            return f?.GetValue(module);
        }

        /// <summary>The canopy points along the airflow instead of against it: <c>invertCanopy</c> false.</summary>
        internal static bool IsReversed(object module)
            => ReadField(module, InvertCanopyName) is bool invert && !invert;

        private static double ParseNumber(string raw)
            => double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double v)
                && !double.IsInfinity(v) ? v : double.NaN;

        private static void AddNumber(ConfigNode node, string key, double value)
        {
            if (!double.IsNaN(value))
                node.AddValue(key, value.ToString("R", CultureInfo.InvariantCulture));
        }
    }
}
