using System;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace Parsek.Patches
{
    /// <summary>
    /// The price of a KRASH practice flight (<see cref="KrashPractice"/>), read by type name from
    /// KRASH 0.5.34.2. KRASH adds the price up while the practice flies and takes it in its own
    /// <c>Update</c> after it has loaded the career back, in two <c>AddFunds</c> calls (the setup
    /// price, then the flight's) under stock's <c>Any</c> reason, which names nothing. The scope
    /// opened around that one call files both as one cost of this practice.
    ///
    /// <para>KRASH charges only while the funds still equal, exactly, what it noted at the start,
    /// so Parsek must not touch the funds between the load and that call; its own patch of the
    /// pools runs frames later. Without the mod <c>Prepare</c> answers false and Harmony skips the
    /// patch.</para>
    /// </summary>
    internal static class KrashCompat
    {
        internal const string Tag = "Krash";
        internal const string MainTypeName = "KRASH.KRASH";
        internal const string UpdateMethod = "Update";
        internal const string StateTypeName = "KRASH.KRASHShelter";
        internal const string FlightPriceProperty = "simCost";
        internal const string SetupPriceProperty = "simSetupCost";
        internal const string FundsAtStartProperty = "startingFunds";
        internal const string PersistentField = "persistent";

        /// <summary>What KRASH holds about a practice's price, read before its own Update.</summary>
        internal struct Price
        {
            internal double flight;
            internal double setup;
            internal double fundsAtStart;
            internal bool practiceRunning;

            internal double Total => flight + setup;
        }

        /// <summary>An open charge: the scope's depth, and the price it was opened for.</summary>
        internal struct Charge
        {
            internal bool open;
            internal int depth;
            internal double total;
            internal string reason;
        }

        private static PropertyInfo flightPrice;
        private static PropertyInfo setupPrice;
        private static PropertyInfo fundsAtStart;
        private static FieldInfo persistent;
        private static FieldInfo practiceFlag;

        /// <summary>The Prepare answer: the mod is there. Says once why it is not.</summary>
        internal static bool IsLoaded(string patchName)
        {
            if (AccessTools.TypeByName(MainTypeName) != null)
                return true;
            ParsekLog.VerboseRateLimited(Tag, "absent",
                LoadedMods.DescribeMissingType(KrashPractice.ModName, MainTypeName, KrashPractice.AssemblyName)
                + " - " + patchName + " is skipped", 60.0);
            return false;
        }

        /// <summary>Finds what the charge is read from. False, with a Warn, when this KRASH has a
        /// shape Parsek does not know: its price then stays on the pool adjustment path.</summary>
        internal static bool Resolve(Type state)
        {
            flightPrice = StaticProperty(state, FlightPriceProperty, typeof(double));
            setupPrice = StaticProperty(state, SetupPriceProperty, typeof(float));
            fundsAtStart = StaticProperty(state, FundsAtStartProperty, typeof(double));
            persistent = state != null ? AccessTools.Field(state, PersistentField) : null;
            practiceFlag = persistent != null
                ? AccessTools.Field(persistent.FieldType, KrashPractice.ActiveKey) : null;
            bool ok = flightPrice != null && setupPrice != null && fundsAtStart != null
                && practiceFlag != null && practiceFlag.FieldType == typeof(bool);
            if (ok)
                ParsekLog.Info(Tag, "KRASH found: the price of a practice flight is filed under its own name");
            else
                ParsekLog.Warn(Tag, "KRASH is loaded but " + StateTypeName + " has no longer the shape Parsek reads"
                    + " - the price of a practice flight is not named in the ledger");
            return ok;
        }

        private static PropertyInfo StaticProperty(Type type, string name, Type of)
        {
            PropertyInfo p = type != null ? AccessTools.Property(type, name) : null;
            return p != null && p.PropertyType == of && p.GetGetMethod(true) != null && p.GetGetMethod(true).IsStatic
                ? p : null;
        }

        /// <summary>The price KRASH holds now. The setup price moves every frame its window is
        /// open, so this is read once per frame, the running flag only when there is a price.</summary>
        internal static Price ReadPrice()
        {
            var price = new Price();
            if (practiceFlag == null)
                return price;
            price.flight = (double)flightPrice.GetValue(null, null);
            price.setup = (float)setupPrice.GetValue(null, null);
            if (price.Total == 0.0)
                return price;
            price.fundsAtStart = (double)fundsAtStart.GetValue(null, null);
            object holder = persistent.GetValue(null);
            price.practiceRunning = holder == null || (bool)practiceFlag.GetValue(holder);
            return price;
        }

        /// <summary>Pure: KRASH's own condition for taking the price in this Update.</summary>
        internal static bool WillCharge(Price price, double fundsNow)
        {
            return price.Total != 0.0 && !price.practiceRunning && price.fundsAtStart == fundsNow;
        }

        /// <summary>Pure: the ledger reason of one practice's price. Each practice has its own id,
        /// so two that cost the same are two costs, also after a rewind.</summary>
        internal static string PriceReason(string practiceId)
        {
            return ModMoneyScope.WithSubject(
                ModMoneyScope.BuildReason(KrashPractice.ModName, "practice flight", false), practiceId);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool TryReadFunds(out double funds)
        {
            bool there = Funding.Instance != null;
            funds = there ? Funding.Instance.Funds : 0.0;
            return there;
        }

        /// <summary>Runs before KRASH's Update: opens the scope when that call takes the price.</summary>
        internal static Charge Open()
        {
            var charge = new Charge();
            Price price = ReadPrice();
            double funds;
            if (price.Total == 0.0 || price.practiceRunning || !TryReadFunds(out funds) || !WillCharge(price, funds))
                return charge;
            if (ParsekGameModeGate.CheckInert("KrashPriceScopePatch.Prefix")) return charge; // S9 game-mode gate
            return OpenFor(price.Total, Guid.NewGuid().ToString("N"));
        }

        /// <summary>Opens the scope of one charge.</summary>
        internal static Charge OpenFor(double total, string practiceId)
        {
            string reason = PriceReason(practiceId);
            return new Charge { open = true, depth = ModMoneyScope.Open(reason), total = total, reason = reason };
        }

        /// <summary>Closes the scope, also after KRASH threw, and says what was filed.</summary>
        internal static void Close(Charge charge)
        {
            if (!charge.open)
                return;
            ModMoneyScope.CloseTo(charge.depth);
            ParsekLog.Info(Tag, "A practice flight ended: KRASH takes its price "
                + charge.total.ToString("R", CultureInfo.InvariantCulture) + ", filed as '" + charge.reason + "'");
        }

        internal static void ResetForTesting()
        {
            flightPrice = setupPrice = fundsAtStart = null;
            persistent = practiceFlag = null;
        }
    }

    /// <summary>The money scope around the frame in which KRASH takes a practice's price.</summary>
    [HarmonyPatch]
    internal static class KrashPriceScopePatch
    {
        static bool Prepare()
        {
            return KrashCompat.IsLoaded(nameof(KrashPriceScopePatch));
        }

        static MethodBase TargetMethod()
        {
            KrashCompat.Resolve(AccessTools.TypeByName(KrashCompat.StateTypeName));
            return AccessTools.DeclaredMethod(AccessTools.TypeByName(KrashCompat.MainTypeName), KrashCompat.UpdateMethod);
        }

        static void Prefix(out KrashCompat.Charge __state)
        {
            __state = KrashCompat.Open();
        }

        static void Finalizer(KrashCompat.Charge __state)
        {
            KrashCompat.Close(__state);
        }
    }
}
