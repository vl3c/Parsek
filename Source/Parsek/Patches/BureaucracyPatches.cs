using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using HarmonyLib;

namespace Parsek.Patches
{
    /// <summary>
    /// Bureaucracy money that is no payment. <c>BudgetStats.recalcBudgetFigures</c> (every load and
    /// every opening of its window) adds the coming budget to the real funds, reads what a strategy
    /// made of it and sets the three pools back; and the first budget of a career takes the starting
    /// funds and pays them again. Neither changes a pool, so nothing of either is filed.
    /// </summary>
    [HarmonyPatch]
    internal static class BureaucracyProbePatch
    {
        internal const string StatsTypeName = "Bureaucracy.BudgetStats";
        internal const string RecalcMethod = "recalcBudgetFigures";
        internal const string UtilitiesTypeName = "Bureaucracy.Utilities";
        internal const string FirstBudgetField = "IsBootstrapBudgetCycle";

        static bool Prepare()
        {
            return PayingMods.Prepare(nameof(BureaucracyProbePatch), PayingMods.BureaucracyMod,
                PayingMods.BureaucracyAssemblies);
        }

        static IEnumerable<MethodBase> TargetMethods()
        {
            const string consequence = "the mod's trial payments are filed as real ones";
            List<MethodBase> targets = PayingMods.Resolve(StatsTypeName, new[] { RecalcMethod }, consequence);
            targets.AddRange(PayingMods.Resolve(
                PayingMods.BudgetEventType, new[] { PayingMods.BudgetMethod }, consequence));
            return targets;
        }

        static void Prefix(MethodBase __originalMethod, out SuppressionGuard __state)
        {
            __state = default(SuppressionGuard);
            if (__originalMethod.Name != RecalcMethod
                && !IsFirstBudget(AccessTools.TypeByName(UtilitiesTypeName)))
                return;
            ParsekLog.VerboseRateLimited(PayingMods.Tag, "probe-" + __originalMethod.Name,
                "Bureaucracy " + (__originalMethod.Name == RecalcMethod ? "tries out its budget" : "books the starting funds")
                + " - nothing of it is filed", 10.0);
            __state = SuppressionGuard.Resources();
        }

        static void Finalizer(SuppressionGuard __state)
        {
            __state.Dispose();
        }

        /// <summary>True while the mod books the first budget of a career.</summary>
        internal static bool IsFirstBudget(Type utilities)
        {
            FieldInfo instance = utilities != null ? AccessTools.Field(utilities, "Instance") : null;
            object current = instance != null && instance.IsStatic ? instance.GetValue(null) : null;
            return PayingMods.ReadMember(current, FirstBudgetField) is bool first && first;
        }
    }

    /// <summary>
    /// Bureaucracy retires a kerbal by marking them dead. One a flight on the timeline still needs
    /// (<see cref="KerbalsModule.IsManaged"/>) keeps their place: their retirement waits until
    /// the timeline lets them go. Not the wider dismissal block, which holds every kerbal of a past
    /// flight for good: nobody who ever flew could retire. A kerbal who quits leaves through
    /// <c>KerbalRoster.Remove</c>, where that block applies (<see cref="KerbalDismissalPatch"/>).
    /// </summary>
    [HarmonyPatch]
    internal static class BureaucracyRetirementPatch
    {
        internal const string TypeName = "Bureaucracy.CrewManager";
        internal const string RetireMethod = "ProcessRetirees";
        internal const string CrewField = "Kerbals";
        internal const string DateField = "retirementDate";

        static bool Prepare()
        {
            return PayingMods.Prepare(nameof(BureaucracyRetirementPatch), PayingMods.BureaucracyMod,
                PayingMods.BureaucracyAssemblies);
        }

        static IEnumerable<MethodBase> TargetMethods()
        {
            return PayingMods.Resolve(TypeName, new[] { RetireMethod },
                "a kerbal a later flight needs may be retired");
        }

        static void Prefix(object __instance, out List<KeyValuePair<object, double>> __state)
        {
            __state = null;
            if (ParsekGameModeGate.CheckInert("BureaucracyRetirementPatch.Prefix")) return; // S9 game-mode gate
            KerbalsModule kerbals = LedgerOrchestrator.Kerbals;
            if (kerbals != null)
                __state = Defer(PayingMods.ReadMember(__instance, CrewField) as IDictionary, kerbals.IsManaged,
                    Planetarium.GetUniversalTime());
        }

        static void Finalizer(List<KeyValuePair<object, double>> __state)
        {
            Restore(__state);
        }

        /// <summary>Puts the retirement of every due kerbal the timeline holds out of reach;
        /// returns their dates for <see cref="Restore"/>.</summary>
        internal static List<KeyValuePair<object, double>> Defer(IDictionary crew, Func<string, bool> isHeld, double now)
        {
            var deferred = new List<KeyValuePair<object, double>>();
            if (crew == null)
                return deferred;
            foreach (DictionaryEntry entry in crew)
            {
                if (!(PayingMods.ReadMember(entry.Value, DateField) is double date) || date > now
                    || !isHeld(entry.Key as string))
                    continue;
                deferred.Add(new KeyValuePair<object, double>(entry.Value, date));
                AccessTools.Field(entry.Value.GetType(), DateField).SetValue(entry.Value, double.MaxValue);
                ParsekLog.Info(PayingMods.Tag, "Bureaucracy retirement of '" + entry.Key + "' (due "
                    + date.ToString("F0", CultureInfo.InvariantCulture) + ") waits: a flight on the timeline holds them");
            }
            return deferred;
        }

        internal static void Restore(List<KeyValuePair<object, double>> deferred)
        {
            for (int i = 0; deferred != null && i < deferred.Count; i++)
                AccessTools.Field(deferred[i].Key.GetType(), DateField).SetValue(deferred[i].Key, deferred[i].Value);
        }
    }

    /// <summary>
    /// Bureaucracy takes a quarter of the reputation for a kerbal who dies. A status Parsek writes
    /// itself, while it sets the crew back for the timeline, is nobody's death.
    /// </summary>
    [HarmonyPatch]
    internal static class BureaucracyLostCrewPatch
    {
        internal const string LostMethod = "ProcessDeadKerbal";

        static bool Prepare()
        {
            return PayingMods.Prepare(nameof(BureaucracyLostCrewPatch), PayingMods.BureaucracyMod,
                PayingMods.BureaucracyAssemblies);
        }

        static IEnumerable<MethodBase> TargetMethods()
        {
            return PayingMods.Resolve(BureaucracyRetirementPatch.TypeName, new[] { LostMethod },
                "Parsek's own crew changes may cost reputation");
        }

        [HarmonyPriority(Priority.First)]
        static bool Prefix(ProtoCrewMember __0)
        {
            if (!GameStateRecorder.SuppressCrewEvents)
                return true;
            ParsekLog.Info(PayingMods.Tag, "Bureaucracy's penalty for '" + (__0 != null ? __0.name : "(none)")
                + "' skipped: Parsek changed the crew, nobody died");
            return false;
        }
    }
}
