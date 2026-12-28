using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Strategies;

namespace Parsek.Patches
{
    /// <summary>
    /// Strategia hooks (career strategies that pay on events), resolved by type name so Parsek
    /// has no compile-time reference to the mod. The original (namespace <c>Strategia</c>) and
    /// its KSP 1.12 fork ReStrategia (namespace <c>ReStrategia</c>, 2.0.0) carry the same effect
    /// classes; they never load together. Shapes read from both sources
    /// (docs/dev/mod-compatibility-notes.md, "Strategia").
    ///
    /// <para>Seven effects pay or charge directly under <c>TransactionReasons.Strategies</c>, a
    /// reason that names three stock channels at once, so the ledger cannot file them by it.
    /// Each paying method gets a <see cref="ModMoneyScope"/> naming the strategy and what it paid
    /// for, so a repeat after a rewind is counted once and two different payments are both kept.
    /// The effects that change a stock payment go through stock's currency query and are ordinary
    /// strategy conversion legs.</para>
    /// </summary>
    internal static class StrategiaCompat
    {
        internal const string Tag = "Strategia";

        /// <summary>The name on the player's timeline, for the original and the fork alike.</summary>
        internal const string ModName = "Strategia";

        /// <summary>The namespaces the effect classes live in, the maintained fork first.</summary>
        internal static readonly string[] Namespaces = { "ReStrategia", "Strategia" };

        internal const string OrbitBonusType = "OrbitWeightBonus";
        internal const string ExplorationType = "ExplorationFundingEffect";
        internal const string ScienceBoosterType = "ScienceBooster";
        internal const string RecoveryType = "CurrencyOperationKerbalRecovery";
        internal const string DestructionType = "CurrencyOperationFacilityDestruction";
        internal const string TickerType = "ReputationTicker";
        internal const string ProgramType = "ContractEffect";

        internal const string CancelMethod = "OnDeactivate";

        /// <summary>The paying methods whose first argument is the ship, kerbal or building.</summary>
        internal static readonly KeyValuePair<string, string>[] SubjectMethods =
        {
            new KeyValuePair<string, string>(OrbitBonusType, "HandleVessel"),
            new KeyValuePair<string, string>(RecoveryType, "OnKerbalStatusChange"),
            new KeyValuePair<string, string>(DestructionType, "OnKSCStructureCollapsing"),
        };

        /// <summary>The paying methods whose second argument is the science subject.</summary>
        internal static readonly KeyValuePair<string, string>[] ScienceMethods =
        {
            new KeyValuePair<string, string>(ExplorationType, "OnScienceReceived"),
            new KeyValuePair<string, string>(ScienceBoosterType, "OnScienceReceived"),
        };

        /// <summary>The paying methods without an argument: the monthly tick, its take-back when
        /// the strategy ends, and a cancelled program's penalty.</summary>
        internal static readonly KeyValuePair<string, string>[] PlainMethods =
        {
            new KeyValuePair<string, string>(TickerType, "DoCheck"),
            new KeyValuePair<string, string>(TickerType, "OnUnregister"),
            new KeyValuePair<string, string>(ProgramType, CancelMethod),
        };

        /// <summary>The Prepare answer: one of the two mods is there. Says once why it is not.</summary>
        internal static bool IsLoaded(string patchName)
        {
            for (int i = 0; i < Namespaces.Length; i++)
                if (AccessTools.TypeByName(Namespaces[i] + "." + TickerType) != null)
                    return true;
            ParsekLog.VerboseRateLimited(Tag, "absent",
                LoadedMods.DescribeMissingType(ModName, Namespaces[0] + "." + TickerType, Namespaces) + " - "
                + patchName + " and the other Strategia hooks are skipped", 60.0);
            return false;
        }

        /// <summary>The declared methods <paramref name="wanted"/> names, on the classes
        /// <paramref name="resolveType"/> finds by full name; <paramref name="missing"/> gets the
        /// names it has a class for but no method.</summary>
        internal static List<MethodBase> FindMethods(
            KeyValuePair<string, string>[] wanted, Func<string, Type> resolveType, List<string> missing)
        {
            var found = new List<MethodBase>();
            for (int n = 0; n < Namespaces.Length; n++)
            {
                if (resolveType(Namespaces[n] + "." + TickerType) == null)
                    continue;
                for (int i = 0; i < wanted.Length; i++)
                {
                    string typeName = Namespaces[n] + "." + wanted[i].Key;
                    Type type = resolveType(typeName);
                    MethodInfo method = type != null ? AccessTools.DeclaredMethod(type, wanted[i].Value) : null;
                    if (method != null)
                        found.Add(method);
                    else if (missing != null)
                        missing.Add(typeName + "." + wanted[i].Value);
                }
            }
            return found;
        }

        /// <summary><see cref="FindMethods"/> on the loaded mod, with its log lines.</summary>
        internal static List<MethodBase> ResolveTargets(KeyValuePair<string, string>[] wanted)
        {
            var missing = new List<string>();
            List<MethodBase> found = FindMethods(wanted, AccessTools.TypeByName, missing);
            if (missing.Count > 0)
                ParsekLog.Warn(Tag, "Strategia is loaded but these methods were not found: "
                    + string.Join(", ", missing.ToArray()) + " - money they move may be counted twice after a rewind");
            ParsekLog.Info(Tag, "Money scope resolved on " + found.Count + " of " + wanted.Length + " method(s)");
            return found;
        }

        // ---- the reason ----

        /// <summary>Pure: a strategy's title without its level: "Massive Launches II" and
        /// "Massive Launches III" are one strategy, and an upgrade does not make its payments new
        /// ones.</summary>
        internal static string FamilyTitle(string title)
        {
            if (string.IsNullOrEmpty(title))
                return null;
            string text = title.Trim();
            int space = text.LastIndexOf(' ');
            if (space <= 0)
                return text;
            string last = text.Substring(space + 1);
            return last == "I" || last == "II" || last == "III" ? text.Substring(0, space).TrimEnd() : text;
        }

        /// <summary>
        /// Pure: the ledger reason of money a strategy moves. <paramref name="subject"/> is what
        /// it was paid for (a ship, a kerbal, a biome); it keeps two payments apart and is not
        /// shown to the player. Null without a title.
        /// </summary>
        internal static string ReasonFor(string strategyTitle, string methodName, string subject)
        {
            string family = FamilyTitle(strategyTitle);
            if (family == null)
                return null;
            string reason = ModMoneyScope.BuildReason(ModName, family, false);
            if (methodName == CancelMethod)
                reason += ", cancelled";
            return ModMoneyScope.WithSubject(reason, subject);
        }

        /// <summary>Pure: the subject of an exploration reward: the planet or moon for a "new
        /// celestial body" reward, else the biome. Another experiment there is the same one.</summary>
        internal static string ExplorationSubject(bool perBody, string body, string biome)
        {
            if (string.IsNullOrEmpty(body))
                return null;
            return perBody ? "body " + body : "biome " + body + " " + biome;
        }

        /// <summary>The subject of an argument the mod's event handler was given.</summary>
        internal static string SubjectOf(object argument)
        {
            var vessel = argument as Vessel;
            if (!ReferenceEquals(vessel, null))
                return "ship " + vessel.id.ToString("N");
            var kerbal = argument as ProtoCrewMember;
            if (kerbal != null)
                return CrewRecoveryScope.SubjectOf(kerbal.name);
            var building = argument as DestructibleBuilding;
            if (!ReferenceEquals(building, null))
                return "building " + building.id;
            return null;
        }

        /// <summary>The subject of a science handler's call.</summary>
        internal static string ScienceSubjectOf(object effect, ScienceSubject subject)
        {
            if (effect == null || subject == null || string.IsNullOrEmpty(subject.id))
                return null;
            if (effect.GetType().Name != ExplorationType)
                return "science " + subject.id;
            string body, situation, biome;
            ScienceUtil.GetExperimentFieldsFromScienceID(subject.id, out body, out situation, out biome);
            FieldInfo kind = AccessTools.Field(effect.GetType(), "explorationType");
            object value = kind != null ? kind.GetValue(effect) : null;
            return ExplorationSubject(value != null && value.ToString() == "CelestialBody", body, biome);
        }

        // ---- the scope ----

        // DoCheck runs every frame for every active strategy, so its reason is built once per
        // effect; a load makes new effect objects and the weak table lets the old ones go.
        private static readonly ConditionalWeakTable<object, string> plainReasons =
            new ConditionalWeakTable<object, string>();

        /// <summary>Opens the scope of a method without a subject.</summary>
        internal static int OpenPlain(object effect, MethodBase method)
        {
            if (ParsekGameModeGate.CheckInert("Strategia.OpenPlain")) return 0; // S9 game-mode gate
            if (effect == null || method == null)
                return 0;
            if (method.Name == CancelMethod)
                return OpenReason(ReasonFor(TitleOf(effect), method.Name, null));
            string reason;
            if (!plainReasons.TryGetValue(effect, out reason))
            {
                reason = ReasonFor(TitleOf(effect), method.Name, null);
                if (reason != null)
                    plainReasons.Add(effect, reason);
            }
            return OpenReason(reason);
        }

        /// <summary>Opens the scope of a method that pays for <paramref name="subject"/>.</summary>
        internal static int OpenFor(object effect, MethodBase method, string subject)
        {
            if (ParsekGameModeGate.CheckInert("Strategia.OpenFor")) return 0; // S9 game-mode gate
            if (effect == null || method == null)
                return 0;
            return OpenReason(ReasonFor(TitleOf(effect), method.Name, subject));
        }

        private static int OpenReason(string reason)
        {
            return reason == null ? 0 : ModMoneyScope.Open(reason) + 1;
        }

        /// <summary>Closes what an Open answered; 0 is nothing.</summary>
        internal static void Close(int state)
        {
            if (state > 0)
                ModMoneyScope.CloseTo(state - 1);
        }

        private static string TitleOf(object effect)
        {
            var strategyEffect = effect as StrategyEffect;
            return strategyEffect != null && strategyEffect.Parent != null ? strategyEffect.Parent.Title : null;
        }
    }

    /// <summary>The money scope of the effects that pay for a ship reaching orbit, a kerbal coming
    /// home or a building falling. The finalizer closes it also when the mod throws.</summary>
    [HarmonyPatch]
    internal static class StrategiaSubjectMoneyScopePatch
    {
        static bool Prepare()
        {
            return StrategiaCompat.IsLoaded(nameof(StrategiaSubjectMoneyScopePatch));
        }

        static IEnumerable<MethodBase> TargetMethods()
        {
            return StrategiaCompat.ResolveTargets(StrategiaCompat.SubjectMethods);
        }

        static void Prefix(object __instance, object __0, MethodBase __originalMethod, out int __state)
        {
            __state = StrategiaCompat.OpenFor(__instance, __originalMethod, StrategiaCompat.SubjectOf(__0));
        }

        static void Finalizer(int __state)
        {
            StrategiaCompat.Close(__state);
        }
    }

    /// <summary>The same scope for the effects that pay when science arrives.</summary>
    [HarmonyPatch]
    internal static class StrategiaScienceMoneyScopePatch
    {
        static bool Prepare()
        {
            return StrategiaCompat.IsLoaded(nameof(StrategiaScienceMoneyScopePatch));
        }

        static IEnumerable<MethodBase> TargetMethods()
        {
            return StrategiaCompat.ResolveTargets(StrategiaCompat.ScienceMethods);
        }

        static void Prefix(object __instance, ScienceSubject __1, MethodBase __originalMethod, out int __state)
        {
            __state = StrategiaCompat.OpenFor(__instance, __originalMethod,
                StrategiaCompat.ScienceSubjectOf(__instance, __1));
        }

        static void Finalizer(int __state)
        {
            StrategiaCompat.Close(__state);
        }
    }

    /// <summary>The same scope for the monthly tick, its take-back and a cancelled program.</summary>
    [HarmonyPatch]
    internal static class StrategiaPlainMoneyScopePatch
    {
        static bool Prepare()
        {
            return StrategiaCompat.IsLoaded(nameof(StrategiaPlainMoneyScopePatch));
        }

        static IEnumerable<MethodBase> TargetMethods()
        {
            return StrategiaCompat.ResolveTargets(StrategiaCompat.PlainMethods);
        }

        static void Prefix(object __instance, MethodBase __originalMethod, out int __state)
        {
            __state = StrategiaCompat.OpenPlain(__instance, __originalMethod);
        }

        static void Finalizer(int __state)
        {
            StrategiaCompat.Close(__state);
        }
    }
}
