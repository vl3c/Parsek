using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using HarmonyLib;
using KSP.UI.Screens;
using KSP.UI.TooltipTypes;
using UnityEngine;
using UnityEngine.UI;

namespace Parsek
{
    /// <summary>
    /// KSC facility context menu annotation on stock mechanisms (docs/dev/research/
    /// stock-ui-reservation-overlays-2026-09-25.md, section 5, the KSC facility row): a
    /// facility a committed Rebuild or an unnumbered committed upgrade changes level later
    /// (an ordinary committed upgrade ahead leaves Upgrade to stock, owner ruling
    /// 2026-12-06), or whose current destruction a paid committed row repairs later (the
    /// upgrade's free <c>ResetStructures</c> would repair it now; a free covering repair
    /// leaves Upgrade to stock, owner ruling 2026-12-08), gets a non-interactable
    /// Upgrade button (block at the control) carrying a stock
    /// <see cref="TooltipController_Text"/> with the explanation (why). The mark and the
    /// block read the rows the <c>FacilityUpgradeSpendPatch</c> refusal reads, over the menu
    /// host's buildings, through <see cref="StockUiDecorationQuery.ForFacilityMenu"/>, with
    /// the same text.
    ///
    /// Stock instantiates a fresh menu per right-click (<c>KSCFacilityContextMenu.Create</c>)
    /// and destroys it on dismiss, so a menu's state never reaches another facility's menu.
    /// Inside one menu, stock's <c>OnFacilityValuesModified</c> re-sets the Upgrade button's
    /// interactable state on every run (open, structure collapse / repair, and the timeline
    /// refresh this class drives), so the block is re-applied after it and "lifting" only
    /// needs the reason removed.
    ///
    /// <para>The Repair button is never held by a committed repair (owner ruling 2026-12-06:
    /// a repair is allowed earlier than the timeline's, paid or free). A facility whose
    /// destroyed building's destruction a committed row repairs later keeps Repair clickable
    /// with the allowed-earlier note in its stock tooltip
    /// (<see cref="StockUiDecorationQuery.ForFacilityMenuRepair"/>); only the click reservation
    /// (<see cref="LayerRepairReserve"/>, the decision the <c>RepairFacility</c> prefix refuses
    /// on) greys it. Stock re-sets Repair's interactable state last in the same
    /// <c>OnFacilityValuesModified</c>, so the postfix runs after it. The Repair state is kept
    /// apart from the Upgrade state (<see cref="RepairStateOf"/>), so each button restores only
    /// what Parsek changed on it.</para>
    ///
    /// <para>The "Rebuild lvl N" button (stock's private <c>DowngradeButton</c>, shown with Left
    /// Ctrl held on an out-of-service facility above level 1) gets it too (owner ruling
    /// 2026-10-07): greyed with the explanation while a committed level change of the facility
    /// is ahead, or a committed repair covers its current destruction, through
    /// <see cref="StockUiDecorationQuery.ForFacilityMenuRebuild"/>, the predicate the
    /// <c>DowngradeFacility</c> refusal (<see cref="Patches.FacilityRebuildBlock"/>) reads. Only
    /// a SHOWN Rebuild is decorated (<see cref="DecideRebuild"/>), so the menu's description
    /// never explains a button the player cannot see. The buttons share the description, and
    /// the Upgrade, Repair and Rebuild reasons are often the same sentence: a line is appended
    /// once and removed only when no other button of the menu still shows it
    /// (<see cref="RemoveReasonUnlessHeld"/>).</para>
    /// </summary>
    internal static class StockUiFacilityDecoration
    {
        private const string Tag = "StockUiOverlay";

        internal const string UpgradeButtonFieldName = "UpgradeButton";
        /// <summary>Stock's protected <c>RepairButton</c> field.</summary>
        internal const string RepairButtonFieldName = "RepairButton";
        internal const string HostFieldName = "host";
        /// <summary>Stock's private <c>DowngradeButton</c>: the "Rebuild lvl N" control
        /// (<c>#autoLOC_6002251</c>), which dismisses the menu with
        /// <c>DismissAction.Downgrade</c> -> <c>SpaceCenterBuilding.DowngradeFacility</c>.</summary>
        internal const string DowngradeButtonFieldName = "DowngradeButton";
        /// <summary>The fallback reason field: the building description, which stock writes
        /// once in <c>CreateWindowContent</c>. The level text (<c>levelStatsText</c>) is not
        /// used because hovering Upgrade rewrites it (<c>PreviewNextLevel</c>).</summary>
        internal const string DescriptionFieldName = "descriptionText";

        /// <summary>What the menu does with its Upgrade button for one decoration.</summary>
        internal struct UpgradeButtonDecision
        {
            internal bool DisableUpgrade;
            /// <summary>The explanation shown on the disabled button, or the allowed-earlier
            /// note on a live one (<see cref="NoteOnly"/>), or null.</summary>
            internal string Reason;
            /// <summary>True when <see cref="Reason"/> is an allowed-earlier note on a button
            /// left clickable (owner ruling 2026-12-06): text only, no greyed state.</summary>
            internal bool NoteOnly;
        }

        /// <summary>
        /// The facility menu decision: Upgrade is disabled, with the explanation, exactly
        /// when the decoration is blocked (the refusal set). An unblocked decoration leaves
        /// the button to stock, carrying its allowed-earlier note
        /// (<see cref="StockUiDecoration.Note"/>) in the same slot when it has one.
        /// </summary>
        internal static UpgradeButtonDecision Decide(StockUiDecoration d)
        {
            if (!d.Blocked)
                return d.Note != null
                    ? new UpgradeButtonDecision { Reason = d.Note, NoteOnly = true }
                    : default(UpgradeButtonDecision);
            return new UpgradeButtonDecision { DisableUpgrade = true, Reason = d.Why };
        }

        /// <summary>
        /// The Rebuild decision: disabled, with the explanation, exactly when the decoration is
        /// blocked AND stock shows the button (<paramref name="buttonShown"/>; stock hides it
        /// without Left Ctrl, on an operational facility and at level 1). A hidden Rebuild is
        /// left to stock, so no reason for it reaches the menu's description. The refusal does
        /// not read <paramref name="buttonShown"/>: a hidden button cannot be clicked.
        /// </summary>
        internal static UpgradeButtonDecision DecideRebuild(StockUiDecoration d, bool buttonShown)
        {
            if (!buttonShown) return default(UpgradeButtonDecision);
            return Decide(d);
        }

        /// <summary>
        /// The widest tooltip line, in characters. The stock <c>Tooltip_Text</c> prefab the
        /// Upgrade tooltip borrows sizes itself to its text with no maximum width, and
        /// neither <c>TooltipController_Text</c> nor <c>Tooltip_Text</c> exposes one (KSP
        /// 1.12.5, decompiled), so a one-paragraph explanation drew as a single ~1170 px
        /// line far to the left of the menu (first in-game census, 2026-09-25). Breaking
        /// the text into lines is the one layout the prefab honours whatever its settings.
        /// </summary>
        internal const int TooltipLineChars = 60;

        /// <summary>
        /// Greedy word wrap at <paramref name="maxChars"/> per line: existing line breaks
        /// are kept, words are never split (a longer word gets a line of its own), and the
        /// break replaces the space. Pure.
        /// </summary>
        internal static string WrapTooltipText(string text, int maxChars = TooltipLineChars)
        {
            if (string.IsNullOrEmpty(text) || maxChars <= 0 || text.Length <= maxChars) return text;
            var sb = new StringBuilder(text.Length + 8);
            string[] paragraphs = text.Split('\n');
            for (int p = 0; p < paragraphs.Length; p++)
            {
                if (p > 0) sb.Append('\n');
                string[] words = paragraphs[p].Split(' ');
                int lineLength = 0;
                for (int w = 0; w < words.Length; w++)
                {
                    string word = words[w];
                    if (lineLength == 0)
                    {
                        sb.Append(word);
                        lineLength = word.Length;
                    }
                    else if (lineLength + 1 + word.Length <= maxChars)
                    {
                        sb.Append(' ').Append(word);
                        lineLength += 1 + word.Length;
                    }
                    else
                    {
                        sb.Append('\n').Append(word);
                        lineLength = word.Length;
                    }
                }
            }
            return sb.ToString();
        }

        /// <summary>
        /// The tooltip text on the Upgrade button: the explanation alone on a controller
        /// Parsek added, else the stock text with the explanation appended on its own line.
        /// </summary>
        internal static string ComposeTooltipText(bool parsekOwned, string stockText, string why, string site = null)
        {
            return parsekOwned ? (why ?? "") : StockUiText.AppendReason(stockText, why, site);
        }

        /// <summary>
        /// <see cref="RemoveReason"/>, unless another button of the same menu still shows the
        /// same sentence (<paramref name="heldElsewhere"/>): the Upgrade, Repair and Rebuild
        /// buttons share the description, and one reason line serves every button it explains.
        /// </summary>
        internal static string RemoveReasonUnlessHeld(string text, string why, IEnumerable<string> heldElsewhere)
        {
            if (heldElsewhere != null)
                foreach (string held in heldElsewhere)
                    if (held != null && string.Equals(held, why, StringComparison.Ordinal)) return text;
            return RemoveReason(text, why);
        }

        /// <summary>Removes a line <see cref="StockUiText.AppendReason"/> added.
        /// Text without it is returned unchanged.</summary>
        internal static string RemoveReason(string text, string why)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(why)) return text;
            string line = "<color=" + StockUiText.ReasonColorHex + ">" + why + "</color>";
            string withBreak = "\n" + line;
            if (text.Contains(withBreak)) return text.Replace(withBreak, "");
            return text == line ? "" : text.Replace(line, "");
        }

        // ---------------- stock member access ----------------

        private static AccessTools.FieldRef<KSCFacilityContextMenu, Button> upgradeButtonRef;
        private static AccessTools.FieldRef<KSCFacilityContextMenu, SpaceCenterBuilding> hostRef;
        private static bool fieldRefsResolved;
        private static bool fieldRefsFailed;
        private static AccessTools.FieldRef<KSCFacilityContextMenu, Button> repairButtonRef;
        private static bool repairRefResolved;
        private static bool repairRefFailed;
        private static AccessTools.FieldRef<KSCFacilityContextMenu, Button> downgradeButtonRef;
        private static bool downgradeRefResolved;
        private static bool downgradeRefFailed;

        /// <summary>The private <c>DowngradeButton</c> (Rebuild) accessor.</summary>
        internal static AccessTools.FieldRef<KSCFacilityContextMenu, Button> ResolveDowngradeButtonRefForTesting()
        {
            return AccessTools.FieldRefAccess<KSCFacilityContextMenu, Button>(DowngradeButtonFieldName);
        }

        private static bool TryResolveDowngradeRef()
        {
            if (downgradeRefResolved) return true;
            if (downgradeRefFailed) return false;
            try
            {
                downgradeButtonRef = ResolveDowngradeButtonRefForTesting();
                downgradeRefResolved = downgradeButtonRef != null;
            }
            catch (Exception ex)
            {
                downgradeRefResolved = false;
                ParsekLog.Warn(Tag, "KSCFacilityContextMenu." + DowngradeButtonFieldName + " not accessible ("
                    + ex.GetType().Name + ": " + ex.Message + ") - the facility menu Rebuild button will not be "
                    + "disabled (the DowngradeFacility prefix still refuses the click)");
            }
            if (!downgradeRefResolved) downgradeRefFailed = true;
            return downgradeRefResolved;
        }

        /// <summary>The menu's stock Rebuild ("Rebuild lvl N") button, or null.</summary>
        internal static Button RebuildButtonOf(KSCFacilityContextMenu menu)
        {
            if (menu == null || !TryResolveDowngradeRef()) return null;
            return downgradeButtonRef(menu);
        }

        /// <summary>The protected <c>RepairButton</c> accessor.</summary>
        internal static AccessTools.FieldRef<KSCFacilityContextMenu, Button> ResolveRepairButtonRefForTesting()
        {
            return AccessTools.FieldRefAccess<KSCFacilityContextMenu, Button>(RepairButtonFieldName);
        }

        private static bool TryResolveRepairRef()
        {
            if (repairRefResolved) return true;
            if (repairRefFailed) return false;
            try
            {
                repairButtonRef = ResolveRepairButtonRefForTesting();
                repairRefResolved = repairButtonRef != null;
            }
            catch (Exception ex)
            {
                repairRefResolved = false;
                ParsekLog.Warn(Tag, "KSCFacilityContextMenu." + RepairButtonFieldName + " not accessible ("
                    + ex.GetType().Name + ": " + ex.Message + ") - the facility menu Repair button will not be "
                    + "disabled (the RepairFacility prefix still refuses the click)");
            }
            if (!repairRefResolved) repairRefFailed = true;
            return repairRefResolved;
        }

        /// <summary>The menu's stock Repair button, or null.</summary>
        internal static Button RepairButtonOf(KSCFacilityContextMenu menu)
        {
            if (menu == null || !TryResolveRepairRef()) return null;
            return repairButtonRef(menu);
        }

        /// <summary>The menu's building, or null.</summary>
        internal static SpaceCenterBuilding HostOf(KSCFacilityContextMenu menu)
        {
            if (menu == null || !TryResolveFieldRefs()) return null;
            return hostRef(menu);
        }

        /// <summary>The private <c>UpgradeButton</c> accessor, or null when stock renamed it.</summary>
        internal static AccessTools.FieldRef<KSCFacilityContextMenu, Button> ResolveUpgradeButtonRefForTesting()
        {
            return AccessTools.FieldRefAccess<KSCFacilityContextMenu, Button>(UpgradeButtonFieldName);
        }

        /// <summary>The protected <c>host</c> accessor.</summary>
        internal static AccessTools.FieldRef<KSCFacilityContextMenu, SpaceCenterBuilding> ResolveHostRefForTesting()
        {
            return AccessTools.FieldRefAccess<KSCFacilityContextMenu, SpaceCenterBuilding>(HostFieldName);
        }

        private static bool TryResolveFieldRefs()
        {
            if (fieldRefsResolved) return true;
            if (fieldRefsFailed) return false;
            try
            {
                upgradeButtonRef = ResolveUpgradeButtonRefForTesting();
                hostRef = ResolveHostRefForTesting();
                fieldRefsResolved = upgradeButtonRef != null && hostRef != null;
            }
            catch (Exception ex)
            {
                fieldRefsResolved = false;
                ParsekLog.Warn(Tag, "KSCFacilityContextMenu." + UpgradeButtonFieldName + " / ." + HostFieldName
                    + " not accessible (" + ex.GetType().Name + ": " + ex.Message + ") - the facility menu Upgrade "
                    + "button will not be disabled (FacilityUpgradeSpendPatch still refuses the click)");
            }
            if (!fieldRefsResolved) fieldRefsFailed = true;
            return fieldRefsResolved;
        }

        /// <summary>The menu's upgradeable facility id (<c>SpaceCenter/LaunchPad</c>), or null.</summary>
        internal static string FacilityIdOf(KSCFacilityContextMenu menu)
        {
            if (menu == null || !TryResolveFieldRefs()) return null;
            SpaceCenterBuilding host = hostRef(menu);
            if (host == null) return null;
            var facility = host.Facility;
            if (facility == null) return null;
            return facility.id;
        }

        /// <summary>The menu's stock Upgrade button, or null.</summary>
        internal static Button UpgradeButtonOf(KSCFacilityContextMenu menu)
        {
            if (menu == null || !TryResolveFieldRefs()) return null;
            return upgradeButtonRef(menu);
        }

        // ---------------- per-menu state ----------------

        /// <summary>What Parsek changed on one open menu, so a lifted block restores it.</summary>
        internal sealed class MenuState
        {
            internal TooltipController_Text Tooltip;
            internal bool TooltipOwned;
            internal string StockTooltipText;
            internal bool StockRequireInteractable;
            internal bool StockTooltipEnabled;
            /// <summary>The explanation appended to the description (the fallback), or null.</summary>
            internal string DescriptionReason;
        }

        private static ConditionalWeakTable<KSCFacilityContextMenu, MenuState> menuStates =
            new ConditionalWeakTable<KSCFacilityContextMenu, MenuState>();

        /// <summary>The Repair button's state, kept apart from the Upgrade one.</summary>
        private static ConditionalWeakTable<KSCFacilityContextMenu, MenuState> repairStates =
            new ConditionalWeakTable<KSCFacilityContextMenu, MenuState>();

        /// <summary>The Rebuild button's state, kept apart from the other two.</summary>
        private static ConditionalWeakTable<KSCFacilityContextMenu, MenuState> rebuildStates =
            new ConditionalWeakTable<KSCFacilityContextMenu, MenuState>();

        /// <summary>The Parsek state of an open menu's Rebuild button, or null when Parsek
        /// never decorated it.</summary>
        internal static MenuState RebuildStateOf(KSCFacilityContextMenu menu)
        {
            if (menu == null) return null;
            MenuState state;
            return rebuildStates.TryGetValue(menu, out state) ? state : null;
        }

        /// <summary>The description reasons the menu's OTHER buttons still show.</summary>
        private static List<string> DescriptionReasonsBesides(KSCFacilityContextMenu menu, MenuState state)
        {
            var held = new List<string>(2);
            var states = new[] { StateOf(menu), RepairStateOf(menu), RebuildStateOf(menu) };
            for (int i = 0; i < states.Length; i++)
                if (states[i] != null && !ReferenceEquals(states[i], state) && states[i].DescriptionReason != null)
                    held.Add(states[i].DescriptionReason);
            return held;
        }

        /// <summary>The Parsek state of an open menu's Repair button, or null when Parsek never
        /// decorated it.</summary>
        internal static MenuState RepairStateOf(KSCFacilityContextMenu menu)
        {
            if (menu == null) return null;
            MenuState state;
            return repairStates.TryGetValue(menu, out state) ? state : null;
        }

        /// <summary>The Parsek state of an open menu, or null when Parsek never decorated it.</summary>
        internal static MenuState StateOf(KSCFacilityContextMenu menu)
        {
            if (menu == null) return null;
            MenuState state;
            return menuStates.TryGetValue(menu, out state) ? state : null;
        }

        // ---------------- tooltip prefab ----------------

        private static Tooltip_Text cachedTooltipPrefab;
        private static bool tooltipPrefabMissingLogged;

        /// <summary>
        /// A stock <see cref="Tooltip_Text"/> prefab to give an added controller (a
        /// <see cref="TooltipController_Text"/> added from code has none and draws nothing):
        /// copied from a stock controller in the menu, else in the scene, else among the
        /// loaded UI assets. Cached once found; logged once when none exists.
        /// </summary>
        internal static Tooltip_Text FindTooltipPrefab(Component scope, string surface = "FacilityMenu")
        {
            if (cachedTooltipPrefab != null) return cachedTooltipPrefab;

            string source = null;
            Tooltip_Text found = null;
            if (scope != null)
            {
                found = FirstPrefab(scope.GetComponentsInChildren<TooltipController_Text>(true));
                if (found != null) source = "the " + surface + " scope";
            }
            if (found == null)
            {
                found = FirstPrefab(UnityEngine.Object.FindObjectsOfType<TooltipController_Text>());
                if (found != null) source = "the scene";
            }
            if (found == null)
            {
                found = FirstPrefab(Resources.FindObjectsOfTypeAll<TooltipController_Text>());
                if (found != null) source = "the loaded UI assets";
            }

            if (found != null)
            {
                cachedTooltipPrefab = found;
                ParsekLog.Info(Tag, surface + " tooltip prefab copied from a stock TooltipController_Text in "
                    + source + " (prefab '" + found.name + "'; cached for every added reason tooltip)");
                return found;
            }

            if (!tooltipPrefabMissingLogged)
            {
                tooltipPrefabMissingLogged = true;
                ParsekLog.Warn(Tag, surface + ": no stock TooltipController_Text with a prefab found - an added "
                    + "reason tooltip draws nothing (the facility menu falls back to its description text)");
            }
            return null;
        }

        private static Tooltip_Text FirstPrefab(TooltipController_Text[] controllers)
        {
            if (controllers == null) return null;
            for (int i = 0; i < controllers.Length; i++)
            {
                var c = controllers[i];
                if (c != null && c.prefab != null) return c.prefab;
            }
            return null;
        }

        // ---------------- the click reservation (committed-value rule 3) ----------------

        /// <summary>
        /// The Upgrade decoration with the click reservation layered on: a facility no
        /// committed row blocks is refused while its upgrade cost is above the spendable
        /// funds (<see cref="ClickReservationGate.LayerPurchase(StockUiDecoration, StockPool, double, string)"/>),
        /// the decision the <c>UpgradeFacility</c> backstop reads over the same cost.
        /// </summary>
        internal static StockUiDecoration LayerUpgradeReserve(StockUiDecoration d, SpaceCenterBuilding host)
        {
            if (host == null || host.Facility == null || string.IsNullOrEmpty(d.Id)) return d;
            return ClickReservationGate.LayerPurchase(d, StockPool.Funds, host.Facility.GetUpgradeCost(),
                "facility upgrade " + d.Id);
        }

        /// <summary>The Rebuild decoration with the click reservation layered on (the
        /// <c>DowngradeFacility</c> backstop's decision over <c>GetDowngradeCost</c>).</summary>
        internal static StockUiDecoration LayerRebuildReserve(StockUiDecoration d, SpaceCenterBuilding host)
        {
            if (host == null || host.Facility == null || string.IsNullOrEmpty(d.Id)) return d;
            return ClickReservationGate.LayerPurchase(d, StockPool.Funds, host.Facility.GetDowngradeCost(),
                "facility rebuild " + d.Id);
        }

        /// <summary>The Repair decoration with the click reservation layered on (the
        /// <c>RepairFacility</c> backstop's decision over <c>GetRepairsCost</c>), for a facility
        /// with a destroyed building.</summary>
        internal static StockUiDecoration LayerRepairReserve(StockUiDecoration d, SpaceCenterBuilding host)
        {
            if (host == null || string.IsNullOrEmpty(d.Id)) return d;
            var buildings = Patches.FacilityRepairCapturePatchHelpers.ReadBuildings(host);
            bool anyDestroyed = false;
            for (int i = 0; i < buildings.Count; i++)
                if (buildings[i].IsDestroyed) anyDestroyed = true;
            if (!anyDestroyed) return d;
            return ClickReservationGate.LayerPurchase(d, StockPool.Funds, Math.Abs(host.GetRepairsCost()),
                "facility repair " + d.Id);
        }

        // ---------------- live applicator (Harmony postfix body) ----------------

        /// <summary>
        /// <c>KSCFacilityContextMenu.OnFacilityValuesModified</c> postfix: stock has just set
        /// the Upgrade button from the facility level; disable it with the reason while a
        /// committed level change of this facility is ahead or a committed repair covers its
        /// current destruction, else clear any reason Parsek left on this menu.
        /// </summary>
        internal static void Apply(KSCFacilityContextMenu menu, string reason)
        {
            if (menu == null || !TryResolveFieldRefs()) return;
            ApplyUpgrade(menu, reason);
            try
            {
                ApplyRebuild(menu, reason);
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited(Tag, "facility-menu-rebuild-block-failed",
                    "Facility menu Rebuild block failed (" + ex.GetType().Name + ": " + ex.Message + ")");
            }
            try
            {
                ApplyRepair(menu, reason);
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited(Tag, "facility-menu-repair-block-failed",
                    "Facility menu Repair block failed (" + ex.GetType().Name + ": " + ex.Message + ")");
            }
        }

        private static void ApplyUpgrade(KSCFacilityContextMenu menu, string reason)
        {
            string facilityId = FacilityIdOf(menu);
            var buildings = Patches.FacilityRepairCapturePatchHelpers.ReadBuildings(hostRef(menu));
            bool replaying = GameStateRecorder.IsReplayingActions;
            var snapshot = StockUiLiveSnapshot.Current;
            var d = StockUiDecorationQuery.ForFacilityMenu(snapshot.Index, snapshot.UT, facilityId, buildings,
                replaying, ReservationExplanation.DefaultDateFormatter);
            d = LayerUpgradeReserve(d, hostRef(menu));
            StockUiDecorationQuery.LogFacilityMenu(d, replaying, reason);

            var decision = Decide(d);
            MenuState state = StateOf(menu);
            if (decision.DisableUpgrade)
            {
                Button upgrade = upgradeButtonRef(menu);
                if (upgrade == null)
                {
                    ParsekLog.Verbose(Tag, "FacilityMenu " + facilityId + ": no Upgrade button on the menu - nothing to disable");
                    return;
                }
                if (state == null) state = menuStates.GetValue(menu, _ => new MenuState());
                upgrade.interactable = false;
                string where = ShowReason(menu, upgrade, state, decision.Reason);
                ParsekLog.Verbose(Tag, "FacilityMenu " + facilityId + ": Upgrade disabled, reason on the " + where);
                return;
            }

            if (decision.NoteOnly)
            {
                Button upgrade = upgradeButtonRef(menu);
                if (upgrade != null)
                {
                    if (state == null) state = menuStates.GetValue(menu, _ => new MenuState());
                    string where = ShowReason(menu, upgrade, state, decision.Reason);
                    ParsekLog.Verbose(Tag, "FacilityMenu " + facilityId
                        + ": Upgrade left clickable (allowed earlier), note on the " + where);
                    return;
                }
            }

            if (state != null && ClearReason(menu, state))
                ParsekLog.Verbose(Tag, "FacilityMenu " + (facilityId ?? "<none>")
                    + ": block lifted - Upgrade left to stock, Parsek reason removed");
        }

        /// <summary>
        /// The Rebuild part of the postfix: stock has just shown or hidden "Rebuild lvl N" and
        /// set it interactable when the player can afford it; disable a SHOWN Rebuild with the
        /// reason while a committed level change of the facility is ahead or a committed
        /// repair covers its destruction, else clear any reason Parsek left on it. The id is
        /// read as the <c>DowngradeFacility</c> refusal reads it, so both see the same rows.
        /// </summary>
        private static void ApplyRebuild(KSCFacilityContextMenu menu, string reason)
        {
            SpaceCenterBuilding host = hostRef(menu);
            if (host == null) return;
            string facilityId = host.Facility != null ? host.Facility.id : host.facilityName;
            var buildings = Patches.FacilityRepairCapturePatchHelpers.ReadBuildings(host);
            bool replaying = GameStateRecorder.IsReplayingActions;
            var snapshot = StockUiLiveSnapshot.Current;
            var d = StockUiDecorationQuery.ForFacilityMenuRebuild(snapshot.Index, snapshot.UT, facilityId, buildings,
                replaying, ReservationExplanation.DefaultDateFormatter);
            d = LayerRebuildReserve(d, host);
            StockUiDecorationQuery.LogFacilityMenuRebuild(d, replaying, reason);

            Button rebuild = RebuildButtonOf(menu);
            bool shown = rebuild != null && rebuild.gameObject.activeSelf;
            var decision = DecideRebuild(d, shown);
            MenuState state = RebuildStateOf(menu);
            if (decision.DisableUpgrade)
            {
                if (state == null) state = rebuildStates.GetValue(menu, _ => new MenuState());
                rebuild.interactable = false;
                string where = ShowReason(menu, rebuild, state, decision.Reason);
                ParsekLog.Verbose(Tag, "FacilityMenu " + facilityId + ": Rebuild disabled, reason on the " + where);
                return;
            }

            if (d.Blocked && !shown)
                ParsekLog.Verbose(Tag, "FacilityMenu " + (facilityId ?? "<none>")
                    + ": Rebuild not shown by stock - nothing to disable (the DowngradeFacility prefix still refuses)");
            if (state != null && ClearReason(menu, state))
                ParsekLog.Verbose(Tag, "FacilityMenu " + (facilityId ?? "<none>")
                    + ": rebuild block lifted - Rebuild left to stock, Parsek reason removed");
        }

        /// <summary>
        /// The Repair half of the postfix: stock has just set Repair from the facility's
        /// damage and repair cost; disable it with the reason when the click reservation
        /// refuses the repair (free funds), show the allowed-earlier note when a committed
        /// repair covers a destroyed building's destruction, else clear any reason Parsek
        /// left on this menu's Repair button.
        /// </summary>
        private static void ApplyRepair(KSCFacilityContextMenu menu, string reason)
        {
            SpaceCenterBuilding host = hostRef(menu);
            if (host == null) return;
            string facilityId = host.Facility != null ? host.Facility.id : host.facilityName;
            var buildings = Patches.FacilityRepairCapturePatchHelpers.ReadBuildings(host);
            bool anyDestroyed = false;
            for (int i = 0; i < buildings.Count; i++)
                if (buildings[i].IsDestroyed) anyDestroyed = true;
            bool replaying = GameStateRecorder.IsReplayingActions;
            var snapshot = StockUiLiveSnapshot.Current;
            var d = StockUiDecorationQuery.ForFacilityMenuRepair(snapshot.Index, snapshot.UT, facilityId, buildings,
                replaying, ReservationExplanation.DefaultDateFormatter);
            d = LayerRepairReserve(d, host);
            StockUiDecorationQuery.LogFacilityMenuRepair(d, replaying, anyDestroyed, reason);

            var decision = Decide(d);
            MenuState state = RepairStateOf(menu);
            if (decision.DisableUpgrade)
            {
                Button repair = RepairButtonOf(menu);
                if (repair == null)
                {
                    ParsekLog.Verbose(Tag, "FacilityMenu " + facilityId + ": no Repair button on the menu - nothing to disable");
                    return;
                }
                if (state == null) state = repairStates.GetValue(menu, _ => new MenuState());
                repair.interactable = false;
                string where = ShowReason(menu, repair, state, decision.Reason);
                ParsekLog.Verbose(Tag, "FacilityMenu " + facilityId + ": Repair disabled, reason on the " + where);
                return;
            }

            if (decision.NoteOnly && anyDestroyed)
            {
                Button repair = RepairButtonOf(menu);
                if (repair != null)
                {
                    if (state == null) state = repairStates.GetValue(menu, _ => new MenuState());
                    string where = ShowReason(menu, repair, state, decision.Reason);
                    ParsekLog.Verbose(Tag, "FacilityMenu " + facilityId
                        + ": Repair left clickable (allowed earlier), note on the " + where);
                    return;
                }
            }

            if (state != null && ClearReason(menu, state))
                ParsekLog.Verbose(Tag, "FacilityMenu " + (facilityId ?? "<none>")
                    + ": repair block lifted - Repair left to stock, Parsek reason removed");
        }

        private static string ShowReason(KSCFacilityContextMenu menu, Button upgrade, MenuState state, string why)
        {
            if (state.Tooltip == null)
            {
                var existing = upgrade.GetComponent<TooltipController_Text>();
                if (existing != null)
                {
                    state.Tooltip = existing;
                    state.TooltipOwned = false;
                    state.StockTooltipText = existing.textString;
                    state.StockRequireInteractable = existing.RequireInteractable;
                    state.StockTooltipEnabled = existing.enabled;
                }
                else
                {
                    var prefab = FindTooltipPrefab(menu);
                    if (prefab != null)
                    {
                        var added = upgrade.gameObject.AddComponent<TooltipController_Text>();
                        added.prefab = prefab;
                        state.Tooltip = added;
                        state.TooltipOwned = true;
                    }
                }
            }

            var tip = state.Tooltip;
            if (tip != null && tip.prefab == null)
            {
                var prefab = FindTooltipPrefab(menu);
                if (prefab != null) tip.prefab = prefab;
            }

            if (tip != null && tip.prefab != null)
            {
                tip.RequireInteractable = false;
                tip.SetText(ComposeTooltipText(state.TooltipOwned, state.StockTooltipText, WrapTooltipText(why),
                    "facility menu button tooltip"));
                tip.enabled = true;
                // The facility's own state sentence in the menu's stock description too
                // (owner coverage rule 2026-09-27: element and button both carry it).
                AppendDescriptionReason(menu, state, why);
                return "stock tooltip and description text";
            }

            AppendDescriptionReason(menu, state, why);
            return "description text (no stock tooltip prefab)";
        }

        private static bool ClearReason(KSCFacilityContextMenu menu, MenuState state)
        {
            bool changed = false;
            var tip = state.Tooltip;
            if (tip != null)
            {
                if (state.TooltipOwned)
                {
                    if (tip.enabled || !string.IsNullOrEmpty(tip.textString))
                    {
                        tip.SetText("");
                        tip.enabled = false;
                        changed = true;
                    }
                }
                else if (tip.textString != state.StockTooltipText
                         || tip.RequireInteractable != state.StockRequireInteractable
                         || tip.enabled != state.StockTooltipEnabled)
                {
                    tip.SetText(state.StockTooltipText);
                    tip.RequireInteractable = state.StockRequireInteractable;
                    tip.enabled = state.StockTooltipEnabled;
                    changed = true;
                }
            }
            if (RemoveDescriptionReason(menu, state)) changed = true;
            return changed;
        }

        private static void AppendDescriptionReason(KSCFacilityContextMenu menu, MenuState state, string why)
        {
            object label = StockUiText.LabelField(menu, typeof(KSCFacilityContextMenu), DescriptionFieldName);
            string text = StockUiText.Get(label);
            if (text == null) return;
            if (state.DescriptionReason != null && state.DescriptionReason != why)
                text = RemoveReasonUnlessHeld(text, state.DescriptionReason, DescriptionReasonsBesides(menu, state));
            StockUiText.Set(label, StockUiText.AppendReason(text, why, "facility menu description"));
            state.DescriptionReason = why;
        }

        private static bool RemoveDescriptionReason(KSCFacilityContextMenu menu, MenuState state)
        {
            if (state.DescriptionReason == null) return false;
            object label = StockUiText.LabelField(menu, typeof(KSCFacilityContextMenu), DescriptionFieldName);
            string text = StockUiText.Get(label);
            if (text != null)
                StockUiText.Set(label, RemoveReasonUnlessHeld(text, state.DescriptionReason,
                    DescriptionReasonsBesides(menu, state)));
            state.DescriptionReason = null;
            return true;
        }

        // ---------------- open menus (timeline refresh) ----------------

        private static readonly List<KSCFacilityContextMenu> openMenus = new List<KSCFacilityContextMenu>();
        private static MethodInfo valuesModifiedMethod;

        /// <summary><c>GameEvents.onFacilityContextMenuSpawn</c>: track the menu so a timeline
        /// change can re-run its stock refresh. The buttons are not filled yet here, so
        /// nothing is decorated.</summary>
        internal static void OnMenuSpawned(KSCFacilityContextMenu menu)
        {
            PruneClosedMenus();
            if (menu != null && !openMenus.Contains(menu)) openMenus.Add(menu);
        }

        /// <summary><c>GameEvents.onFacilityContextMenuDespawn</c>.</summary>
        internal static void OnMenuDespawned(KSCFacilityContextMenu menu)
        {
            openMenus.Remove(menu);
            PruneClosedMenus();
        }

        /// <summary>The number of facility menus still open.</summary>
        internal static int OpenMenuCount
        {
            get
            {
                PruneClosedMenus();
                return openMenus.Count;
            }
        }

        private static void PruneClosedMenus()
        {
            // A menu terminated by a scene change is destroyed without a despawn event.
            openMenus.RemoveAll(m => m == null);
        }

        /// <summary>
        /// Re-runs stock's <c>OnFacilityValuesModified</c> on every open facility menu (its
        /// postfix re-decorates), so a committed-timeline change while a menu is open greys
        /// or restores Upgrade at once. A clock that passes the committed UT while the menu
        /// stays open is picked up on the next stock refresh or the next open; the click
        /// refusal reads the live clock either way.
        /// </summary>
        internal static void RefreshOpenMenus(string reason)
        {
            PruneClosedMenus();
            if (openMenus.Count == 0) return;
            if (valuesModifiedMethod == null)
                valuesModifiedMethod = Patches.FacilityMenuUpgradeBlockPatch.ResolveTargetMethodForTesting() as MethodInfo;
            if (valuesModifiedMethod == null) return;
            var menus = openMenus.ToArray();
            for (int i = 0; i < menus.Length; i++)
            {
                try
                {
                    valuesModifiedMethod.Invoke(menus[i], null);
                }
                catch (Exception ex)
                {
                    Exception inner = ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;
                    ParsekLog.WarnRateLimited(Tag, "facility-menu-refresh-failed",
                        "FacilityMenu refresh (" + (reason ?? "refresh") + ") failed (" + inner.GetType().Name + ": "
                        + inner.Message + ")");
                }
            }
            ParsekLog.Verbose(Tag, "FacilityMenu: re-ran the stock refresh on " + menus.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + " open menu(s) (" + (reason ?? "refresh") + ")");
        }

        internal static void ResetForTesting()
        {
            menuStates = new ConditionalWeakTable<KSCFacilityContextMenu, MenuState>();
            repairStates = new ConditionalWeakTable<KSCFacilityContextMenu, MenuState>();
            rebuildStates = new ConditionalWeakTable<KSCFacilityContextMenu, MenuState>();
            openMenus.Clear();
            cachedTooltipPrefab = null;
            tooltipPrefabMissingLogged = false;
            fieldRefsResolved = false;
            fieldRefsFailed = false;
            upgradeButtonRef = null;
            hostRef = null;
            repairRefResolved = false;
            repairRefFailed = false;
            repairButtonRef = null;
            downgradeRefResolved = false;
            downgradeRefFailed = false;
            downgradeButtonRef = null;
            valuesModifiedMethod = null;
        }
    }
}
