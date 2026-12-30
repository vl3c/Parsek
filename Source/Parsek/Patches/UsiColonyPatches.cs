using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace Parsek.Patches
{
    /// <summary>
    /// The rewards of USI's MKS colonies and of WOLF (todo USI-KONSTRUCTION-AND-MKS), resolved by
    /// name so Parsek has no compile-time reference to the mods. Shapes read from the source of
    /// github.com/UmbraSpaceIndustries/MKS (docs/dev/mod-compatibility-notes.md, "Umbra Space
    /// Industries").
    ///
    /// <para>Both pay under stock's <c>ContractReward</c> with nothing that says what for, and both keep
    /// what they still owe in the save, which goes back with a rewind. A <see cref="ModMoneyScope"/>
    /// names each payment, so that one earned again is counted once.</para>
    ///
    /// <para>MKS: "Check Kolony Rewards" pays what all colonies of the planet earned in one sum. Each
    /// colony gets a row of its own, known by the root part of its ship, because the mod's own key,
    /// the vessel's id, changes when Parsek puts a ship back. What the mod still owes under the old id
    /// is told from new earnings by the UT it was last added to (<see cref="GameAction.EarnedUT"/>).</para>
    ///
    /// <para>WOLF: a biome is surveyed once and gets one depot, so those two are known by the biome;
    /// the crew a ship brings and a transport run, by the ship. The scope is opened around the payment
    /// alone: the same button makes the ship vanish, and stock takes reputation for that.</para>
    /// </summary>
    internal static class UsiColonies
    {
        internal const string Tag = "UsiColonies";

        internal const string MksMod = "MKS";
        internal static readonly string[] MksAssemblies = { "KolonyTools" };
        internal const string RewardsType = "KolonyTools.ModuleColonyRewards";
        internal const string RewardsMethod = "CheckRewards";
        internal const string ManagerType = "KolonyTools.KolonizationManager";
        internal const string EntriesMethod = "FetchEntriesForPlanet";

        internal const string WolfMod = "WOLF";
        internal static readonly string[] WolfAssemblies = { "USI_WOLF" };
        internal const string DepotType = "WOLF.WOLF_DepotModule";
        internal const string DepotMethod = "EstablishDepot";
        internal const string ConverterType = "WOLF.WOLF_ConverterModule";
        internal const string TransporterType = "WOLF.WOLF_TransporterModule";
        internal const string CrewTransporterType = "WOLF.WOLF_CrewTransporterModule";
        internal const string ConnectMethod = "ConnectToDepot";
        internal const string PayingType = "WOLF.RewardsManager";
        internal static readonly string[] PayMethods =
            { "AddTransportFunds", "AddDepotFunds", "AddReputation", "AddScience" };
        internal const string BiomeType = "WOLF.WOLF_AbstractPartModule";
        internal const string BiomeMethod = "GetVesselBiome";

        private const string Consequence = "what it pays may be earned again after a rewind";

        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        // ---- MKS ----

        /// <summary>Pure: what each colony in <paramref name="entries"/> (the mod's
        /// <c>KolonizationEntry</c>) is owed. The mod pays an amount only above 1.
        /// <paramref name="shipPart"/>: the part a vessel id's ship is known by, 0 for an unknown
        /// ship, which is then known by that id.</summary>
        internal static List<ModMoneyScope.Payer> ColoniesOwed(IEnumerable entries, Func<string, uint> shipPart)
        {
            var owed = new List<ModMoneyScope.Payer>();
            foreach (object entry in entries)
            {
                var colony = new ModMoneyScope.Payer
                {
                    Science = Payable(entry, "Science"),
                    Reputation = Payable(entry, "Rep"),
                    Funds = Payable(entry, "Funds"),
                    EarnedUT = PayingMods.ReadMember(entry, "LastUpdate") is double ut ? ut : double.NaN,
                };
                if (!(colony.Science + colony.Reputation + colony.Funds > 0.0))
                    continue;
                string vesselId = PayingMods.ReadMember(entry, "VesselId") as string;
                colony.PartId = shipPart(vesselId);
                colony.Subject = "colony " + (colony.PartId != 0u ? colony.PartId.ToString(IC) : vesselId);
                owed.Add(colony);
            }
            return owed;
        }

        private static double Payable(object entry, string name)
            => PayingMods.ReadMember(entry, name) is double amount && amount > 1.0 ? amount : 0.0;

        /// <summary>Pure: the launch id of the root part of the ship <paramref name="vesselId"/>
        /// names: from the ship in the world, else from a flight recorded under that id (Parsek put
        /// its ship back under another one), else 0.</summary>
        internal static uint ShipPart(
            string vesselId, Func<string, uint> rootPartInWorld, Func<IReadOnlyList<Recording>> flights)
        {
            string guid = VesselLaunchIdentity.KnownGuidOrNull(vesselId);
            if (guid == null)
                return 0u;
            uint part = rootPartInWorld(guid);
            IReadOnlyList<Recording> recordings = part == 0u ? flights() : null;
            for (int i = 0; part == 0u && recordings != null && i < recordings.Count; i++)
            {
                Recording rec = recordings[i];
                if (rec != null && string.Equals(guid,
                        VesselLaunchIdentity.KnownGuidOrNull(rec.RecordedVesselGuid), StringComparison.OrdinalIgnoreCase)
                    && !VesselSnapshotOps.TryReadRootPartFlightId(rec.VesselSnapshot, out part))
                    VesselSnapshotOps.TryReadRootPartFlightId(rec.GhostVisualSnapshot, out part);
            }
            return part == 0u ? 0u : SpawnIdentityMap.OriginalPartUid(part);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static uint RootPartInWorld(string guid)
        {
            List<Vessel> vessels = FlightGlobals.Vessels;
            for (int i = 0; vessels != null && i < vessels.Count; i++)
                if (vessels[i] != null && string.Equals(
                        VesselLaunchIdentity.LaunchGuidToText(vessels[i].id), guid, StringComparison.OrdinalIgnoreCase))
                    return RootPart(vessels[i]);
            return 0u;
        }

        private static uint RootPart(Vessel vessel)
            => vessel.rootPart != null ? vessel.rootPart.flightID
                : RecoveryDispatchScope.ReadRootFlightId(vessel.protoVessel);

        /// <summary>Opens the scope of one press of "Check Kolony Rewards"; the answer goes to
        /// <see cref="PayingMods.Close"/>.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static int OpenColonies(PartModule rewards)
        {
            if (ParsekGameModeGate.CheckInert("UsiColonies.OpenColonies")) return 0; // S9 game-mode gate
            CelestialBody body = rewards != null && rewards.vessel != null ? rewards.vessel.mainBody : null;
            if (body == null)
                return 0;
            IEnumerable entries;
            try
            {
                Type type = AccessTools.TypeByName(ManagerType);
                object manager = AccessTools.Property(type, "Instance").GetValue(null, null);
                entries = (IEnumerable)AccessTools.Method(type, EntriesMethod)
                    .Invoke(manager, new object[] { body.flightGlobalsIndex });
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, "The colonies of " + body.bodyName + " could not be read ("
                    + ex.GetType().Name + ": " + ex.Message + ") - " + Consequence);
                return 0;
            }
            List<ModMoneyScope.Payer> owed = ColoniesOwed(
                entries, id => ShipPart(id, RootPartInWorld, EffectiveState.ComputeERS));
            return OpenFor(ModMoneyScope.BuildReason(MksMod, body.bodyName + " colony", false), owed);
        }

        internal static int OpenFor(string reason, List<ModMoneyScope.Payer> owed)
        {
            if (owed.Count == 0)
            {
                ParsekLog.Verbose(Tag, reason + ": no colony is owed anything - no scope opened");
                return 0;
            }
            var names = new List<string>();
            for (int i = 0; i < owed.Count; i++)
                names.Add(string.Format(IC, "{0} science={1:R} funds={2:R} rep={3:R} earnedBy={4:R}",
                    owed[i].Subject, owed[i].Science, owed[i].Funds, owed[i].Reputation, owed[i].EarnedUT));
            ParsekLog.Info(Tag, reason + " pays: " + string.Join("; ", names.ToArray()));
            return ModMoneyScope.Open(reason, paidFor: owed) + 1;
        }

        // ---- WOLF ----

        /// <summary>What the WOLF method now running would be paid for.</summary>
        internal sealed class Payment
        {
            internal string Reason;
            internal List<ModMoneyScope.Payer> For;
        }

        private static Payment running;

        /// <summary>Pure: what a survey or a new depot of a biome is paid for, null without one.</summary>
        internal static Payment BiomePayment(bool survey, string body, string biome)
        {
            return string.IsNullOrEmpty(body) || string.IsNullOrEmpty(biome) ? null : new Payment
            {
                Reason = ModMoneyScope.WithSubject(
                    ModMoneyScope.BuildReason(WolfMod, survey ? "biome survey" : "new depot", false), body + " " + biome),
            };
        }

        /// <summary>Pure: what a ship is paid for: its transport run, or the crew it brings a depot.</summary>
        internal static Payment ShipPayment(bool transport, uint rootPart)
        {
            uint part = rootPart == 0u ? 0u : SpawnIdentityMap.OriginalPartUid(rootPart);
            return part == 0u ? null : new Payment
            {
                Reason = ModMoneyScope.BuildReason(WolfMod, transport ? "transport" : "depot crew", false),
                For = new List<ModMoneyScope.Payer>
                {
                    new ModMoneyScope.Payer { Subject = "ship " + part.ToString(IC), PartId = part, EarnedUT = double.NaN },
                },
            };
        }

        /// <summary>Notes what the module's method would be paid for, before it makes the ship
        /// vanish. Answers the note to put back.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static Payment Begin(PartModule module, MethodBase method, object[] args)
        {
            Payment before = running;
            if (ParsekGameModeGate.CheckInert("UsiColonies.Begin")) return before; // S9 game-mode gate
            Vessel vessel = module != null ? module.vessel : null;
            if (vessel == null || method == null)
                running = null;
            else if (method.Name == DepotMethod)
                running = BiomePayment(args != null && args.Length > 0 && args[0] is bool survey && survey,
                    vessel.mainBody != null ? vessel.mainBody.bodyName : null, Biome(vessel));
            else
                running = ShipPayment(method.DeclaringType != null && method.DeclaringType.FullName != ConverterType,
                    RootPart(vessel));
            return before;
        }

        private static string Biome(Vessel vessel)
        {
            Type type = AccessTools.TypeByName(BiomeType);
            MethodInfo method = type != null ? AccessTools.Method(type, BiomeMethod, new[] { typeof(Vessel) }) : null;
            if (method == null)
                ParsekLog.WarnRateLimited(Tag, "no-biome", BiomeType + "." + BiomeMethod + " was not found - " + Consequence);
            return method?.Invoke(null, new object[] { vessel }) as string;
        }

        internal static void End(Payment before) => running = before;

        /// <summary>Opens the scope of one payment of the running method.</summary>
        internal static int OpenRunning(string payMethod)
        {
            if (ParsekGameModeGate.CheckInert("UsiColonies.OpenRunning")) return 0; // S9 game-mode gate
            if (running == null)
            {
                ParsekLog.WarnRateLimited(Tag, "unnamed-" + payMethod,
                    "WOLF paid through " + payMethod + " outside the methods Parsek knows - " + Consequence);
                return 0;
            }
            return ModMoneyScope.Open(running.Reason, paidFor: running.For) + 1;
        }

        internal static void ResetForTesting() => running = null;

        internal static List<MethodBase> WolfMethods(Func<string, Type> resolveType = null)
        {
            var found = new List<MethodBase>();
            found.AddRange(PayingMods.Resolve(DepotType, new[] { DepotMethod }, Consequence, resolveType));
            foreach (string type in new[] { ConverterType, TransporterType, CrewTransporterType })
                found.AddRange(PayingMods.Resolve(type, new[] { ConnectMethod }, Consequence, resolveType));
            return found;
        }

        internal static List<MethodBase> WolfPayMethods(Func<string, Type> resolveType = null)
            => PayingMods.Resolve(PayingType, PayMethods, Consequence, resolveType);

        internal static List<MethodBase> MksMethods(Func<string, Type> resolveType = null)
            => PayingMods.Resolve(RewardsType, new[] { RewardsMethod }, Consequence, resolveType);
    }

    /// <summary>The money scope of MKS's "Check Kolony Rewards".</summary>
    [HarmonyPatch]
    internal static class MksColonyRewardsPatch
    {
        static bool Prepare() => PayingMods.Prepare(
            nameof(MksColonyRewardsPatch), UsiColonies.MksMod, UsiColonies.MksAssemblies);

        static IEnumerable<MethodBase> TargetMethods() => UsiColonies.MksMethods();

        static void Prefix(PartModule __instance, out int __state) => __state = UsiColonies.OpenColonies(__instance);

        static void Finalizer(int __state) => PayingMods.Close(__state);
    }

    /// <summary>What the WOLF methods that lead to a payment are paid for.</summary>
    [HarmonyPatch]
    internal static class WolfPaymentPatch
    {
        static bool Prepare() => PayingMods.Prepare(
            nameof(WolfPaymentPatch), UsiColonies.WolfMod, UsiColonies.WolfAssemblies);

        static IEnumerable<MethodBase> TargetMethods() => UsiColonies.WolfMethods();

        static void Prefix(PartModule __instance, MethodBase __originalMethod, object[] __args,
            out UsiColonies.Payment __state)
            => __state = UsiColonies.Begin(__instance, __originalMethod, __args);

        static void Finalizer(UsiColonies.Payment __state) => UsiColonies.End(__state);
    }

    /// <summary>The money scope of WOLF's payments.</summary>
    [HarmonyPatch]
    internal static class WolfMoneyScopePatch
    {
        static bool Prepare() => PayingMods.Prepare(
            nameof(WolfMoneyScopePatch), UsiColonies.WolfMod, UsiColonies.WolfAssemblies);

        static IEnumerable<MethodBase> TargetMethods() => UsiColonies.WolfPayMethods();

        static void Prefix(MethodBase __originalMethod, out int __state)
            => __state = UsiColonies.OpenRunning(__originalMethod.Name);

        static void Finalizer(int __state) => PayingMods.Close(__state);
    }
}
