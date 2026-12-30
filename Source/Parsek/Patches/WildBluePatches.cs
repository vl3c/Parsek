using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace Parsek.Patches
{
    /// <summary>
    /// Wild Blue Industries hooks (MOLE, Pathfinder, Psi Wedge), resolved by type name so Parsek has
    /// no compile-time reference to the mods. The classes ship twice: in WBIResources and WBIScience
    /// (MOLE, Pathfinder) and, older, in WildBlueTools (Psi Wedge). Shapes read from the sources of
    /// 2026-12 (docs/dev/mod-compatibility-notes.md, "Mk-33, MOLE, Pathfinder and the Wild Blue plugins").
    ///
    /// <para>Three methods pay science under a stock reason but with no subject, so the ledger
    /// cannot file it by its reason. Each gets a <see cref="ModMoneyScope"/>, so that what a station
    /// earns again after a rewind is counted once. A laboratory's payments are kept apart by its
    /// part, which stays the same part through docking, a separation and Parsek putting the ship
    /// back; a biome analysis, which the game allows once, by planet and biome.</para>
    ///
    /// <para>A time jump is working time for them (<c>ConverterJumpPolicy</c>); only a ship put back
    /// after one has its parts' clocks moved (<c>ModClockKey</c>), and the scenario for ships out of
    /// range is run at the new time (<c>ModScenarioType</c>).</para>
    /// </summary>
    internal static class WildBlueCompat
    {
        internal const string Tag = "WildBlue";
        internal const string ModName = "Wild Blue";

        internal const string YieldMethod = "produceYieldResources";
        internal const string TransmitMethod = "OnTransmitComplete";
        internal const string BiomeMethod = "perfomBiomeAnalysys";
        internal const string TransmitPartField = "part";

        /// <summary>A laboratory's science waiting to be sent, and the method its Transmit button calls.</summary>
        internal const string LaboratoryScienceField = "scienceAdded";
        internal const string LaboratoryTransmitMethod = "TransmitResults";

        /// <summary>The saved UT a Wild Blue converter or laboratory counts its cycle from.</summary>
        internal const string ClockField = "cycleStartTime";

        /// <summary>The paying methods: full type name, method.</summary>
        internal static readonly KeyValuePair<string, string>[] PayingMethods =
        {
            new KeyValuePair<string, string>("WBIResources.WBIOmniConverter", YieldMethod),
            new KeyValuePair<string, string>("WBIScience.TransmitHelper", TransmitMethod),
            new KeyValuePair<string, string>("WBIResources.WBIGeoLab", BiomeMethod),
            new KeyValuePair<string, string>("WildBlueIndustries.WBIOmniConverter", YieldMethod),
            new KeyValuePair<string, string>("WildBlueIndustries.TransmitHelper", TransmitMethod),
            new KeyValuePair<string, string>("WildBlueIndustries.WBIGeoLab", BiomeMethod),
        };

        /// <summary>The paying methods on the classes <paramref name="resolveType"/> finds by full
        /// name; <paramref name="missing"/> gets the names it has a class for but no method.</summary>
        internal static List<MethodBase> FindMethods(Func<string, Type> resolveType, List<string> missing)
        {
            var found = new List<MethodBase>();
            for (int i = 0; i < PayingMethods.Length; i++)
            {
                Type type = resolveType(PayingMethods[i].Key);
                if (type == null)
                    continue;
                MethodInfo method = AccessTools.DeclaredMethod(type, PayingMethods[i].Value);
                if (method != null)
                    found.Add(method);
                else
                    missing.Add(PayingMethods[i].Key + "." + PayingMethods[i].Value);
            }
            return found;
        }

        /// <summary><see cref="FindMethods"/> on the loaded mods, with its log lines.</summary>
        internal static List<MethodBase> ResolveTargets()
        {
            var missing = new List<string>();
            List<MethodBase> found = FindMethods(AccessTools.TypeByName, missing);
            if (missing.Count > 0)
                ParsekLog.Warn(Tag, "A Wild Blue plugin is loaded but these methods were not found: "
                    + string.Join(", ", missing.ToArray())
                    + " - science they pay may be counted twice after a rewind");
            if (found.Count > 0)
                ParsekLog.Info(Tag, "Money scope resolved on "
                    + found.Count.ToString(CultureInfo.InvariantCulture) + " method(s)");
            else
                ParsekLog.VerboseRateLimited(Tag, "absent",
                    "No Wild Blue plugin with a laboratory is loaded - its hook is skipped", 60.0);
            return found;
        }

        // ---- the reason ----

        /// <summary>Pure: the ledger reason of a laboratory's payment. The part is named by the
        /// flightID it was launched with (<see cref="SpawnIdentityMap.OriginalPartUid"/>), because a
        /// ship Parsek puts back gets new ones. Null for a part without an id.</summary>
        internal static string LaboratoryReason(uint partFlightId)
        {
            return partFlightId == 0u ? null : ModMoneyScope.WithSubject(
                ModMoneyScope.BuildReason(ModName, "laboratory science", false),
                "part " + SpawnIdentityMap.OriginalPartUid(partFlightId).ToString(CultureInfo.InvariantCulture));
        }

        /// <summary>Pure: the ledger reason of a biome analysis.</summary>
        internal static string BiomeReason(string bodyName, string biome)
        {
            return string.IsNullOrEmpty(bodyName) ? null : ModMoneyScope.WithSubject(
                ModMoneyScope.BuildReason(ModName, "biome analysis", false), "biome " + bodyName + " " + biome);
        }

        /// <summary>The part of a module, or of the transmission helper (a plain object that holds
        /// its part in a field).</summary>
        internal static Part PartOf(object payer)
        {
            var module = payer as PartModule;
            if (!ReferenceEquals(module, null))
                return module.part;
            FieldInfo field = payer != null ? AccessTools.Field(payer.GetType(), TransmitPartField) : null;
            return field != null ? field.GetValue(payer) as Part : null;
        }

        /// <summary>The biome stock's <c>ModuleBiomeScanner.RunAnalysis</c>, which the method calls
        /// after it paid, unlocks for this vessel.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string BiomeReasonOf(Vessel vessel)
        {
            if (vessel == null || vessel.mainBody == null)
                return null;
            CBAttributeMapSO.MapAttribute biome = ResourceUtilities.GetBiome(
                ResourceUtilities.Deg2Rad(vessel.latitude),
                ResourceUtilities.Deg2Rad(UtilMath.ClampDegrees180(vessel.longitude)), vessel.mainBody);
            return BiomeReason(vessel.mainBody.bodyName, biome != null ? biome.name : vessel.SituationString);
        }

        /// <summary>Reads a laboratory: its science waiting to be sent and the UT its cycle counts
        /// from. False for any other module.</summary>
        internal static bool TryReadLaboratory(object module, out float science, out double cycleStartUT)
        {
            science = 0f;
            cycleStartUT = 0.0;
            Type type = module != null ? module.GetType() : null;
            if (type == null || type.Assembly == typeof(Part).Assembly
                || !(type.GetField(LaboratoryScienceField)?.GetValue(module) is float waiting)
                || !(type.GetField(ClockField)?.GetValue(module) is double clock)
                || type.GetMethod(LaboratoryTransmitMethod, Type.EmptyTypes) == null)
                return false;
            science = waiting;
            cycleStartUT = clock;
            return true;
        }

        /// <summary>Presses a laboratory's Transmit button.</summary>
        internal static void TransmitLaboratory(object module)
        {
            module.GetType().GetMethod(LaboratoryTransmitMethod, Type.EmptyTypes).Invoke(module, null);
        }

        // ---- the scope ----

        /// <summary>Opens the scope of one call of a paying method; hand the answer to
        /// <see cref="Close"/>.</summary>
        internal static int Open(object payer, MethodBase method)
        {
            if (ParsekGameModeGate.CheckInert("WildBlue.Open")) return 0; // S9 game-mode gate
            Part part = PartOf(payer);
            if (ReferenceEquals(part, null) || method == null)
                return 0;
            return method.Name == BiomeMethod ? OpenScope(BiomeReasonOf(part.vessel), 0u)
                : OpenScope(LaboratoryReason(part.flightID), part.flightID);
        }

        /// <summary>A laboratory's payment names its part: a saved flight that ended with it holds the
        /// payment, so what the laboratory pays after Parsek put the ship back is new science.</summary>
        internal static int OpenScope(string reason, uint laboratoryPart)
        {
            if (reason == null)
                return 0;
            return ModMoneyScope.Open(reason, paidFor: laboratoryPart == 0u ? null : new[]
            {
                new ModMoneyScope.Payer
                {
                    PartId = SpawnIdentityMap.OriginalPartUid(laboratoryPart), EarnedUT = double.NaN,
                },
            }) + 1;
        }

        /// <summary>Closes what <see cref="Open"/> answered; 0 is nothing.</summary>
        internal static void Close(int state)
        {
            if (state > 0)
                ModMoneyScope.CloseTo(state - 1);
        }
    }

    /// <summary>The money scope of the Wild Blue methods that pay science. The finalizer closes it
    /// also when the mod throws.</summary>
    [HarmonyPatch]
    internal static class WildBlueMoneyScopePatch
    {
        static bool Prepare(MethodBase original)
        {
            return original != null || WildBlueCompat.FindMethods(AccessTools.TypeByName, new List<string>()).Count > 0;
        }

        static IEnumerable<MethodBase> TargetMethods()
        {
            return WildBlueCompat.ResolveTargets();
        }

        static void Prefix(object __instance, MethodBase __originalMethod, out int __state)
        {
            __state = WildBlueCompat.Open(__instance, __originalMethod);
        }

        static void Finalizer(int __state)
        {
            WildBlueCompat.Close(__state);
        }
    }
}
