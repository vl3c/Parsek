using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using HarmonyLib;

namespace Parsek.Patches
{
    /// <summary>One method of a mod that pays or charges, and what its money is for.</summary>
    internal sealed class PayingMethod
    {
        internal string Mod;
        /// <summary>Every name its DLL goes by (<see cref="LoadedMods"/>).</summary>
        internal string[] Assemblies;
        internal string TypeName;
        internal string MethodName;
        /// <summary>What the money is for, as the player reads it on the timeline.</summary>
        internal string Money;
        /// <summary>What keeps two payments apart (a period, a kerbal), from the instance and the
        /// arguments of the call; not shown to the player. Null for one running total.</summary>
        internal Func<object, object[], string> Subject;

        internal string FullName => TypeName + "." + MethodName;
    }

    /// <summary>
    /// The mods that pay and charge on their own calendar: State Funding, Bureaucracy and Mission
    /// Controller 3 (todo CALENDAR-MODS-MONEY; docs/dev/mod-compatibility-notes.md). They book
    /// their money under <c>None</c> or a reason of stock's own channels, and their state goes back
    /// with a rewind, so they pay the same period again. Each method in <see cref="Methods"/> gets a
    /// <see cref="ModMoneyScope"/> named after the mod, the kind of money and its subject: a repeat
    /// of a period is counted once, and two periods are two payments. A further mod of this kind is
    /// a row in the table. Types and methods are resolved by name; Parsek references none of them.
    /// </summary>
    internal static class PayingMods
    {
        internal const string Tag = "PayingMods";

        internal const string StateFundingMod = "State Funding";
        internal static readonly string[] StateFundingAssemblies = { "StateFundingContinued", "StateFunding" };
        internal const string ReviewMoney = "review";

        internal const string BureaucracyMod = "Bureaucracy";
        internal static readonly string[] BureaucracyAssemblies = { "Bureaucracy" };
        internal const string BudgetEventType = "Bureaucracy.BudgetEvent";
        internal const string BudgetMethod = "OnEventCompleted";

        internal const string MissionControllerMod = "Mission Controller";
        internal static readonly string[] MissionControllerAssemblies = { StageRecoveryCompat.MissionControllerAssembly };

        internal static readonly PayingMethod[] Methods =
        {
            // The period is only known once the review is closed (StateFundingReviewPeriodPatch).
            Row(StateFundingMod, StateFundingAssemblies, "StateFunding.ReviewManager", "CompleteReview", ReviewMoney, null),

            Row(BureaucracyMod, BureaucracyAssemblies, BudgetEventType, BudgetMethod, "budget",
                (self, args) => DueSubject(ReadMember(self, "CompletionTime"))),
            Row(BureaucracyMod, BureaucracyAssemblies, "Bureaucracy.CurrencyEvent", "OnEventAccepted", "event",
                (self, args) => ReadMember(self, "Name") as string),
            Row(BureaucracyMod, BureaucracyAssemblies, "Bureaucracy.UiController", "TrainKerbal", "crew training",
                (self, args) => ReadMember(Argument(args, 0), "Name") as string),
            Row(BureaucracyMod, BureaucracyAssemblies, "Bureaucracy.CrewManager", "ProcessDeadKerbal", "lost crew",
                (self, args) => KerbalName(Argument(args, 0))),
            Row(BureaucracyMod, BureaucracyAssemblies, "Bureaucracy.ExternalListeners", "OnCrewMemberHired", "refused hire",
                (self, args) => KerbalName(Argument(args, 0))),
            // The science the mod holds back for its laboratory, and what the laboratory finishes.
            Row(BureaucracyMod, BureaucracyAssemblies, "Bureaucracy.ExternalListeners", "OnScienceReceived", "research",
                (self, args) => ScienceId(Argument(args, 1))),
            Row(BureaucracyMod, BureaucracyAssemblies, "Bureaucracy.ScienceEvent", "ProgressResearch", "research",
                (self, args) => ReadMember(self, "ScienceSubject") as string),

            Row(MissionControllerMod, MissionControllerAssemblies, "MissionControllerEC.RevertWindow",
                "ApplyPendingChargeIfNeeded", "revert fee", null),
            Row(MissionControllerMod, MissionControllerAssemblies, "MissionControllerEC.MCEContracts.CustomBuildStation",
                "OnCompleted", "seat bonus", (self, args) => ContractId(self)),
            Row(MissionControllerMod, MissionControllerAssemblies, "MissionControllerEC.MCEContracts.CustomModularMission",
                "OnCompleted", "seat bonus", (self, args) => ContractId(self)),
        };

        private static PayingMethod Row(string mod, string[] assemblies, string type, string method, string money,
            Func<object, object[], string> subject)
            => new PayingMethod
            {
                Mod = mod, Assemblies = assemblies, TypeName = type, MethodName = method, Money = money, Subject = subject,
            };

        // ---- finding the methods ----

        /// <summary>The declared methods of the table whose mod <paramref name="isLoaded"/> finds;
        /// <paramref name="missing"/> gets the ones the mod no longer has.</summary>
        internal static List<MethodBase> FindMethods(
            Func<string[], bool> isLoaded, Func<string, Type> resolveType, List<string> missing)
        {
            var found = new List<MethodBase>();
            for (int i = 0; i < Methods.Length; i++)
            {
                PayingMethod row = Methods[i];
                if (!isLoaded(row.Assemblies))
                    continue;
                Type type = resolveType(row.TypeName);
                MethodInfo method = type != null ? AccessTools.DeclaredMethod(type, row.MethodName) : null;
                if (method != null)
                    found.Add(method);
                else
                    missing.Add(row.FullName);
            }
            return found;
        }

        internal static bool IsLoaded(string[] assemblies) => LoadedMods.IsLoaded(assemblies);

        /// <summary>The Prepare answer of a hook on one mod. Says once when it is not there.</summary>
        internal static bool Prepare(string patchName, string mod, string[] assemblies)
        {
            if (IsLoaded(assemblies))
                return true;
            ParsekLog.VerboseRateLimited(Tag, "absent-" + mod,
                mod + " not loaded - " + patchName + " and its other hooks are skipped", 60.0);
            return false;
        }

        /// <summary>The methods <paramref name="names"/> of <paramref name="typeName"/>, with a
        /// line for those the mod no longer has and what that costs the player.</summary>
        internal static List<MethodBase> Resolve(
            string typeName, string[] names, string consequence, Func<string, Type> resolveType = null)
        {
            Type type = (resolveType ?? AccessTools.TypeByName)(typeName);
            var found = new List<MethodBase>();
            for (int i = 0; i < names.Length; i++)
            {
                MethodInfo method = type != null ? AccessTools.DeclaredMethod(type, names[i]) : null;
                if (method != null)
                    found.Add(method);
                else
                    ParsekLog.Warn(Tag, typeName + "." + names[i] + " was not found - " + consequence);
            }
            ParsekLog.Info(Tag, "Resolved " + found.Count.ToString(CultureInfo.InvariantCulture) + " of "
                + names.Length.ToString(CultureInfo.InvariantCulture) + " method(s) on " + typeName);
            return found;
        }

        // ---- the reason ----

        /// <summary>Pure: the row of a method by its declaring type's full name and its own.</summary>
        internal static PayingMethod Find(string typeName, string methodName)
        {
            for (int i = 0; i < Methods.Length; i++)
                if (Methods[i].TypeName == typeName && Methods[i].MethodName == methodName)
                    return Methods[i];
            return null;
        }

        /// <summary>The ledger reason of the money one call moves.</summary>
        internal static string ReasonFor(PayingMethod row, object instance, object[] args)
        {
            if (row == null)
                return null;
            return ModMoneyScope.WithSubject(ModMoneyScope.BuildReason(row.Mod, row.Money, false),
                row.Subject != null ? row.Subject(instance, args) : null);
        }

        /// <summary>Pure: the subject of a payment due at one time. Rounded: a due time saved and
        /// loaded again is the same one.</summary>
        internal static string DueSubject(object dueUT)
        {
            return dueUT is double ut && !double.IsNaN(ut) && !double.IsInfinity(ut)
                ? "due " + Math.Round(ut).ToString("0", CultureInfo.InvariantCulture)
                : null;
        }

        /// <summary>Pure: the reason of a State Funding review of one budget period.</summary>
        internal static string ReviewReason(object period)
        {
            return ModMoneyScope.WithSubject(
                ModMoneyScope.BuildReason(StateFundingMod, ReviewMoney, false),
                period is int number ? "period " + number.ToString(CultureInfo.InvariantCulture) : null);
        }

        private static object Argument(object[] args, int index)
            => args != null && args.Length > index ? args[index] : null;

        private static string KerbalName(object kerbal) => (kerbal as ProtoCrewMember)?.name;

        private static string ScienceId(object subject) => (subject as ScienceSubject)?.id;

        private static string ContractId(object contract)
            => contract is Contracts.Contract c ? c.ContractGuid.ToString("N") : null;

        /// <summary>A field or property of a mod's object by name, or null.</summary>
        internal static object ReadMember(object instance, string name)
        {
            if (instance == null)
                return null;
            FieldInfo field = AccessTools.Field(instance.GetType(), name);
            if (field != null)
                return field.GetValue(instance);
            PropertyInfo property = AccessTools.Property(instance.GetType(), name);
            return property != null ? property.GetValue(instance, null) : null;
        }

        // ---- the scope ----

        /// <summary>Opens the scope of one call; the answer goes to <see cref="Close"/>.</summary>
        internal static int Open(PayingMethod row, object instance, object[] args)
        {
            if (ParsekGameModeGate.CheckInert("PayingMods.Open")) return 0; // S9 game-mode gate
            string reason = ReasonFor(row, instance, args);
            return reason == null ? 0 : ModMoneyScope.Open(reason) + 1;
        }

        /// <summary>Closes what <see cref="Open"/> answered, with every scope opened inside it.</summary>
        internal static void Close(int state)
        {
            if (state > 0)
                ModMoneyScope.CloseTo(state - 1);
        }

        // ---- replayed vessels ----

        /// <summary>Pure: the vessels of a mod's list that are the player's own. A replayed flight's
        /// map vessel is no satellite, station or debris the mod may pay or ask for.</summary>
        internal static List<T> WithoutReplays<T>(IList<T> vessels, Func<T, bool> isReplay)
        {
            var kept = new List<T>(vessels.Count);
            for (int i = 0; i < vessels.Count; i++)
                if (!isReplay(vessels[i]))
                    kept.Add(vessels[i]);
            return kept;
        }

        /// <summary>The mod's list without replays, or null when it holds none.</summary>
        internal static List<Vessel> DropReplays(IList<Vessel> vessels, string mod)
        {
            if (vessels == null || vessels.Count == 0 || ParsekGameModeGate.CheckInert("PayingMods.DropReplays"))
                return null;
            List<Vessel> kept = WithoutReplays(vessels,
                v => !ReferenceEquals(v, null) && GhostMapPresence.IsGhostOrDroneVessel(v.persistentId));
            if (kept.Count == vessels.Count)
                return null;
            ParsekLog.VerboseRateLimited(Tag, "replays-" + mod,
                mod + " counts " + kept.Count.ToString(CultureInfo.InvariantCulture) + " vessel(s): "
                + (vessels.Count - kept.Count).ToString(CultureInfo.InvariantCulture) + " replay(s) left out", 10.0);
            return kept;
        }
    }

    /// <summary>The money scope of every method in <see cref="PayingMods.Methods"/>. The finalizer
    /// closes it also when the mod throws.</summary>
    [HarmonyPatch]
    internal static class PayingModMoneyScopePatch
    {
        static bool Prepare()
        {
            for (int i = 0; i < PayingMods.Methods.Length; i++)
                if (PayingMods.IsLoaded(PayingMods.Methods[i].Assemblies))
                    return true;
            ParsekLog.Verbose(PayingMods.Tag, "No mod with a calendar of its own is loaded - "
                + nameof(PayingModMoneyScopePatch) + " is skipped");
            return false;
        }

        static IEnumerable<MethodBase> TargetMethods()
        {
            var missing = new List<string>();
            List<MethodBase> found = PayingMods.FindMethods(PayingMods.IsLoaded, AccessTools.TypeByName, missing);
            if (missing.Count > 0)
                ParsekLog.Warn(PayingMods.Tag, "These methods were not found: " + string.Join(", ", missing.ToArray())
                    + " - money they move may be counted twice after a rewind");
            ParsekLog.Info(PayingMods.Tag, "Money scope resolved on "
                + found.Count.ToString(CultureInfo.InvariantCulture) + " method(s)");
            return found;
        }

        static void Prefix(object __instance, object[] __args, MethodBase __originalMethod, out int __state)
        {
            PayingMethod row = PayingMods.Find(__originalMethod.DeclaringType.FullName, __originalMethod.Name);
            __state = PayingMods.Open(row, __instance, __args);
        }

        static void Finalizer(int __state)
        {
            PayingMods.Close(__state);
        }
    }
}
