using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using KSP.UI.Screens;
using PreFlightTests;

namespace Parsek.Patches
{
    /// <summary>
    /// The live half of <see cref="StockUiMissingParts"/>: the purchase button on stock's
    /// "Unavailable Experimental Parts" launch window (owner ruling 2026-12-30).
    ///
    /// <para>Stock ground truth (decompiled KSP 1.12.5). Both launch paths, the editor's
    /// <c>EditorLogic.GetStockPreFlightCheck</c> and the Space Center picker's
    /// <c>LaunchSiteFacility.launchChecks</c>, run <c>PreFlightTests.ExperimentalPartsAvailable</c>
    /// inside a <c>PreFlightCheck</c>. Its <c>expPartsOnShip</c> holds every part type whose tech
    /// is not <c>Available</c> or that is missing from the tech's <c>partsPurchased</c>;
    /// <c>GetProceedOption</c> returns null, so <c>PreFlightCheck.runNextTest</c> builds an
    /// abort-only window. With a proceed option it lays that button ABOVE the abort one, and
    /// the button's callback is <c>runNextTest</c> itself.</para>
    ///
    /// <para>So the button is stock's own proceed button: the <c>GetProceedOption</c> postfix
    /// gives it its label, <c>GetWarningDescription</c>'s postfix adds the reason or the note,
    /// the <c>runNextTest</c> postfix greys it through stock's
    /// <c>DialogGUIBase.OptionInteractableCondition</c>, and the <c>runNextTest</c> prefix turns
    /// the click into the purchase. The parts are bought as the editor's
    /// <c>PartListTooltipController.onPurchaseProceed</c> buys one (add to
    /// <c>partsPurchased</c>, fire <c>OnPartPurchased</c>, the same for its free identical
    /// parts), because <c>RDTech.PurchasePart</c> needs the R&amp;D screen open. Then the same
    /// test runs again: with every part owned the launch checks go on, with some still locked
    /// the window comes back listing only those.</para>
    /// </summary>
    internal static class MissingPartsPurchase
    {
        private const string Tag = StockUiMissingParts.Tag;

        // Frames between the purchase and the next launch check: OnKscSpending defers its
        // recalculation one frame per purchase, and until it ran the funds may still hold back
        // the later purchase this one replaces.
        private const int SettleFrames = 2;

        private sealed class Memo
        {
            internal StockUiMissingParts.Offer Offer;
            /// <summary>True once stock asked for the button's label, so the window is up.</summary>
            internal bool Shown;
            /// <summary>True from the click until the checks run again.</summary>
            internal bool Buying;
        }

        private static ConditionalWeakTable<ExperimentalPartsAvailable, Memo> memos =
            new ConditionalWeakTable<ExperimentalPartsAvailable, Memo>();

        private static readonly AccessTools.FieldRef<ExperimentalPartsAvailable, Dictionary<AvailablePart, int>> PartsRef =
            AccessTools.FieldRefAccess<ExperimentalPartsAvailable, Dictionary<AvailablePart, int>>("expPartsOnShip");
        private static readonly AccessTools.FieldRef<PreFlightCheck, List<IPreFlightTest>> TestsRef =
            AccessTools.FieldRefAccess<PreFlightCheck, List<IPreFlightTest>>("tests");
        private static readonly AccessTools.FieldRef<PreFlightCheck, int> CurrentTestRef =
            AccessTools.FieldRefAccess<PreFlightCheck, int>("currentTest");
        private static readonly AccessTools.FieldRef<PreFlightCheck, MultiOptionDialog> DialogRef =
            AccessTools.FieldRefAccess<PreFlightCheck, MultiOptionDialog>("warningDialog");
        private static readonly AccessTools.FieldRef<CanAffordLaunchTest, double> FundsAvailableRef =
            AccessTools.FieldRefAccess<CanAffordLaunchTest, double>("fundsAvailable");

        internal static readonly MethodInfo RunNextTestMethod = AccessTools.Method(typeof(PreFlightCheck), "runNextTest");
        private static readonly MethodInfo AbortMethod = AccessTools.Method(typeof(PreFlightCheck), "Abort");

        // ---------------- the offer ----------------

        /// <summary>The offer over the test's own list, read now.</summary>
        private static StockUiMissingParts.Offer ReadOffer(ExperimentalPartsAvailable test)
        {
            var listed = new List<StockUiMissingParts.ListedPart>();
            Dictionary<AvailablePart, int> parts = PartsRef(test);
            bool bypass = GameStateRecorder.IsBypassEntryPurchaseAfterResearch();
            double nowUT = CommittedFutureIndexCache.CurrentUT();
            CommittedFutureIndex index = CommittedFutureIndexCache.Current;
            if (parts != null)
            {
                foreach (AvailablePart ap in parts.Keys)
                {
                    // Stock's window skips the experimental parts too.
                    if (ap == null || ResearchAndDevelopment.IsExperimentalPart(ap)) continue;
                    listed.Add(Describe(ap, index, nowUT, bypass));
                }
            }
            return StockUiMissingParts.Build(listed,
                Funding.Instance != null ? Funding.Instance.Funds : double.NaN,
                total => ClickReservationGate.EvaluatePurchaseNow(StockPool.Funds, total, "missing parts purchase"),
                !new FacilityOperational("RnD", "Research & Development").Test(),
                ReservationExplanation.DefaultDateFormatter);
        }

        private static StockUiMissingParts.ListedPart Describe(
            AvailablePart ap, CommittedFutureIndex index, double nowUT, bool bypass)
        {
            var part = new StockUiMissingParts.ListedPart
            {
                Name = ap.name,
                Title = string.IsNullOrEmpty(ap.title) ? ap.name : ap.title,
                Unlocked = ResearchedNode(ap) != null
            };
            if (!part.Unlocked) return part;
            part.Cost = PriceNow(ap, bypass);
            part.FreeWithIt = StockUiMissingParts.FreeTwins(ap.identicalParts, ap.TechRequired,
                name => PartLoader.getPartInfoByName(name)?.TechRequired);
            StockUiPartPurchase.Decision d = StockUiPartPurchase.Decide(
                index, ap.name, nowUT, bypass, false, ReservationExplanation.DefaultDateFormatter);
            if (d.Blocked) part.HeldWhy = d.Why;
            else if (d.Note != null)
                part.LaterPurchase = StockUiReservationPredicates.PurchasesLeftToPurchaseRule(
                    index, CommittedFutureKind.PartPurchase, ap.name, nowUT)[0];
            return part;
        }

        /// <summary>The part's tech node when it is researched, else null (stock's own test).</summary>
        private static ProtoTechNode ResearchedNode(AvailablePart ap)
        {
            if (ResearchAndDevelopment.Instance == null || string.IsNullOrEmpty(ap.TechRequired)) return null;
            ProtoTechNode node = ResearchAndDevelopment.Instance.GetTechState(ap.TechRequired);
            return node != null && node.state == RDTech.State.Available ? node : null;
        }

        /// <summary>What stock's own purchase button shows for the part: the entry cost with
        /// the active strategies' change, nothing with entry purchases bypassed.</summary>
        private static double PriceNow(AvailablePart ap, bool bypass)
        {
            if (bypass || Funding.Instance == null || !(ap.entryCost > 0)) return 0.0;
            float change = CurrencyModifierQuery.RunQuery(
                TransactionReasons.RnDPartPurchase, -ap.entryCost, 0f, 0f).GetTotal(Currency.Funds);
            return change < 0f ? -change : 0.0;
        }

        // ---------------- the window ----------------

        /// <summary><c>Test()</c> postfix: a failed test reads the offer its window will show.</summary>
        internal static void OnTested(ExperimentalPartsAvailable test, bool passed)
        {
            memos.Remove(test);
            if (passed || GameStateRecorder.IsReplayingActions) return;
            StockUiMissingParts.Offer offer = ReadOffer(test);
            ParsekLog.Info(Tag, "Launch window for missing parts: " + StockUiMissingParts.Describe(offer));
            memos.Add(test, new Memo { Offer = offer });
        }

        /// <summary>The button's label, or null for stock's abort-only window.</summary>
        internal static string LabelFor(ExperimentalPartsAvailable test)
        {
            // Without the runNextTest patch the button would launch the ship as it is.
            if (RunNextTestMethod == null) return null;
            Memo memo;
            if (test == null || !memos.TryGetValue(test, out memo) || !memo.Offer.HasButton) return null;
            memo.Shown = true;
            return memo.Offer.Label;
        }

        internal static string NoteFor(ExperimentalPartsAvailable test)
        {
            Memo memo;
            return test != null && memos.TryGetValue(test, out memo) ? memo.Offer.Note : null;
        }

        private static ExperimentalPartsAvailable CurrentShownTest(PreFlightCheck check, out Memo memo)
        {
            memo = null;
            List<IPreFlightTest> tests = TestsRef(check);
            int current = CurrentTestRef(check);
            if (tests == null || current < 0 || current >= tests.Count) return null;
            var test = tests[current] as ExperimentalPartsAvailable;
            return test != null && memos.TryGetValue(test, out memo) && memo.Shown ? test : null;
        }

        /// <summary><c>runNextTest</c> postfix: greys the button of the window just opened.</summary>
        internal static void GreyIfRefused(PreFlightCheck check)
        {
            Memo memo;
            if (CurrentShownTest(check, out memo) == null || memo.Offer.CanClick) return;
            MultiOptionDialog dialog = DialogRef(check);
            if (dialog == null || dialog.Options == null) return;
            for (int i = 0; i < dialog.Options.Length; i++)
            {
                var button = dialog.Options[i] as DialogGUIButton;
                if (button == null || button.OptionText != memo.Offer.Label) continue;
                button.OptionInteractableCondition = () => false;
            }
        }

        // ---------------- the click ----------------

        /// <summary>
        /// <c>runNextTest</c> prefix: true lets stock run its next check. False when the call is
        /// the click on this window's button: the parts are bought and the checks go on from
        /// this same test once the ledger has settled.
        /// </summary>
        internal static bool OnRunNextTest(PreFlightCheck check)
        {
            Memo memo;
            ExperimentalPartsAvailable test = CurrentShownTest(check, out memo);
            if (test == null) return true;
            if (memo.Buying) return false;
            memo.Buying = true;
            try
            {
                Click(check, test, memo);
            }
            catch (Exception ex)
            {
                AbortLaunch(check, "Missing parts purchase failed", ex);
            }
            return false;
        }

        private static void Click(PreFlightCheck check, ExperimentalPartsAvailable test, Memo memo)
        {
            StockUiMissingParts.Offer now = ReadOffer(test);
            if (!StockUiMissingParts.ClickMatches(memo.Offer, now))
            {
                ParsekLog.Info(Tag, "Missing parts not bought, the window is shown again: it offered "
                    + StockUiMissingParts.Describe(memo.Offer) + ", now " + StockUiMissingParts.Describe(now));
                RunSameTestAgain(check);
                return;
            }

            Buy(test, now);
            GameScenes scene = HighLogic.LoadedScene;
            AfterFrames(SettleFrames, () => Continue(check, scene));
        }

        // Never lets the launch go on: the ship may still have parts the player does not own.
        // The launch sequence holds the scene's control lock until a check ends it.
        private static void AbortLaunch(PreFlightCheck check, string what, Exception ex)
        {
            ParsekLog.Error(Tag, what + ", launch aborted: " + ex.GetType().Name + ": " + ex.Message);
            AbortMethod.Invoke(check, null);
        }

        private static void Buy(ExperimentalPartsAvailable test, StockUiMissingParts.Offer offer)
        {
            var byName = new Dictionary<string, AvailablePart>(StringComparer.Ordinal);
            foreach (AvailablePart ap in PartsRef(test).Keys)
                if (ap != null) byName[ap.name] = ap;
            double before = Funding.Instance != null ? Funding.Instance.Funds : double.NaN;
            int bought = 0, freeWith = 0;
            for (int i = 0; i < offer.Buy.Count; i++)
            {
                AvailablePart ap = byName[offer.Buy[i].Name];
                ProtoTechNode node = ResearchedNode(ap);
                if (node == null || !AddPurchased(node, ap)) continue;
                GameEvents.OnPartPurchased.Fire(ap);
                bought++;
                IList<string> free = offer.Buy[i].FreeWithIt;
                for (int j = 0; j < free.Count; j++)
                {
                    AvailablePart twin = PartLoader.getPartInfoByName(free[j]);
                    if (twin == null || twin.TechRequired != ap.TechRequired || !AddPurchased(node, twin)) continue;
                    twin.costsFunds = false;
                    try { GameEvents.OnPartPurchased.Fire(twin); }
                    finally { twin.costsFunds = true; }
                    freeWith++;
                }
            }
            CultureInfo ic = CultureInfo.InvariantCulture;
            ParsekLog.Info(Tag, "Bought missing parts: bought=" + bought.ToString(ic)
                + " freeWithThem=" + freeWith.ToString(ic) + " of listed=" + offer.Listed.ToString(ic)
                + " price=" + offer.Total.ToString("R", ic)
                + " fundsBefore=" + before.ToString("R", ic)
                + " fundsAfter=" + (Funding.Instance != null ? Funding.Instance.Funds : double.NaN).ToString("R", ic));
        }

        private static bool AddPurchased(ProtoTechNode node, AvailablePart ap)
        {
            if (node.partsPurchased == null) node.partsPurchased = new List<AvailablePart>();
            for (int i = 0; i < node.partsPurchased.Count; i++)
                if (node.partsPurchased[i] != null && node.partsPurchased[i].name == ap.name) return false;
            node.partsPurchased.Add(ap);
            return true;
        }

        private static void Continue(PreFlightCheck check, GameScenes scene)
        {
            if (HighLogic.LoadedScene != scene)
            {
                ParsekLog.Warn(Tag, "Launch checks not resumed after the purchase - the scene changed from " + scene
                    + " to " + HighLogic.LoadedScene);
                return;
            }
            try
            {
                // Stock's own purchase does both.
                if (EditorPartList.Instance != null) EditorPartList.Instance.Refresh();
                GamePersistence.SaveGame("persistent", HighLogic.SaveFolder, SaveMode.OVERWRITE);

                List<IPreFlightTest> tests = TestsRef(check);
                int left = DropOwned(tests[CurrentTestRef(check)] as ExperimentalPartsAvailable);
                // Stock read the funds when it built the checks, before the purchase.
                for (int i = 0; i < tests.Count; i++)
                {
                    var afford = tests[i] as CanAffordLaunchTest;
                    if (afford != null && Funding.Instance != null) FundsAvailableRef(afford) = Funding.Instance.Funds;
                }
                ParsekLog.Info(Tag, "Resuming the launch checks after the purchase: partTypesStillMissing="
                    + left.ToString(CultureInfo.InvariantCulture));
                RunSameTestAgain(check);
            }
            catch (Exception ex)
            {
                AbortLaunch(check, "Launch checks failed to resume after the purchase", ex);
            }
        }

        /// <summary>Takes the parts now owned off the test's list; returns how many are left.</summary>
        private static int DropOwned(ExperimentalPartsAvailable test)
        {
            Dictionary<AvailablePart, int> parts = PartsRef(test);
            var owned = new List<AvailablePart>();
            foreach (AvailablePart ap in parts.Keys)
            {
                ProtoTechNode node = ap != null ? ResearchedNode(ap) : null;
                if (node == null || node.partsPurchased == null) continue;
                if (node.partsPurchased.Exists(p => p != null && p.name == ap.name)) owned.Add(ap);
            }
            for (int i = 0; i < owned.Count; i++) parts.Remove(owned[i]);
            return parts.Count;
        }

        private static void RunSameTestAgain(PreFlightCheck check)
        {
            Memo memo;
            ExperimentalPartsAvailable test = CurrentShownTest(check, out memo);
            if (test != null) memos.Remove(test);
            CurrentTestRef(check) = CurrentTestRef(check) - 1;
            RunNextTestMethod.Invoke(check, null);
        }

        private static void AfterFrames(int frames, Action action)
        {
            if (frames <= 0) { action(); return; }
            WarpToTimeConsumer.RunNextFrame(() => AfterFrames(frames - 1, action));
        }

        internal static void ResetForTesting()
        {
            memos = new ConditionalWeakTable<ExperimentalPartsAvailable, Memo>();
        }
    }

    /// <summary>Stock found missing parts: read what the window will offer.</summary>
    [HarmonyPatch(typeof(ExperimentalPartsAvailable), nameof(ExperimentalPartsAvailable.Test))]
    internal static class MissingPartsTestPatch
    {
        static void Postfix(ExperimentalPartsAvailable __instance, bool __result)
        {
            if (ParsekGameModeGate.CheckInert("MissingPartsTestPatch.Postfix")) return; // S9 game-mode gate
            try
            {
                MissingPartsPurchase.OnTested(__instance, __result);
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited(StockUiMissingParts.Tag, "missing-parts-offer-failed",
                    "Missing parts offer failed (" + ex.GetType().Name + ": " + ex.Message + ") - stock's window kept");
            }
        }
    }

    /// <summary>The button and its label.</summary>
    [HarmonyPatch(typeof(ExperimentalPartsAvailable), nameof(ExperimentalPartsAvailable.GetProceedOption))]
    internal static class MissingPartsProceedOptionPatch
    {
        static void Postfix(ExperimentalPartsAvailable __instance, ref string __result)
        {
            __result = MissingPartsPurchase.LabelFor(__instance) ?? __result;
        }
    }

    /// <summary>The reason or the note under stock's list.</summary>
    [HarmonyPatch(typeof(ExperimentalPartsAvailable), nameof(ExperimentalPartsAvailable.GetWarningDescription))]
    internal static class MissingPartsDescriptionPatch
    {
        static void Postfix(ExperimentalPartsAvailable __instance, ref string __result)
        {
            __result = StockUiText.AppendReason(__result, MissingPartsPurchase.NoteFor(__instance), "missing parts window");
        }
    }

    /// <summary>The click (prefix) and the greyed state (postfix).</summary>
    [HarmonyPatch]
    internal static class MissingPartsRunNextTestPatch
    {
        static bool Prepare()
        {
            if (MissingPartsPurchase.RunNextTestMethod != null) return true;
            ParsekLog.Warn(StockUiMissingParts.Tag, "PreFlightCheck.runNextTest not found - patch skipped");
            return false;
        }

        static MethodBase TargetMethod()
        {
            return MissingPartsPurchase.RunNextTestMethod;
        }

        static bool Prefix(PreFlightCheck __instance)
        {
            return MissingPartsPurchase.OnRunNextTest(__instance);
        }

        static void Postfix(PreFlightCheck __instance)
        {
            MissingPartsPurchase.GreyIfRefused(__instance);
        }
    }
}
