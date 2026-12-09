using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.TestCommands
{
    /// <summary>
    /// Pure half of the automation-only <c>RenameVessel</c> verb (vessel names, design
    /// <c>design-vessel-and-mission-names.md</c> section 15.3): a player's accept in the stock
    /// rename dialog, for one live vessel in FLIGHT or the Tracking Station.
    ///
    /// <para><b>Why the stock accept and not a name write.</b> Parsek captures a stock rename
    /// ONLY through its Harmony Prefix / Postfix pair on the private
    /// <c>Vessel.onVesselRenameAccept(string, VesselType)</c> (the dialog's accept callback;
    /// <c>VesselRenameAcceptCapturePatch</c>), never through <c>onVesselRename</c>. So the
    /// applier invokes that method by reflection with the vessel's CURRENT type: stock renames
    /// the vessel, updates <c>vesselNamedBy</c>, fires <c>onVesselRename</c>, and the capture
    /// pair records the decision exactly as for a player. Writing <c>vesselName</c> directly
    /// would rename the vessel and record nothing.</para>
    ///
    /// <para><b>Grammar.</b> <c>cmd=RenameVessel name=&lt;new name&gt; [pid=&lt;persistentId&gt;]</c>.
    /// <c>name=</c> is REQUIRED and must not be blank (the stock dialog accepts any non-empty
    /// name; Parsek refuses a blank one). <c>pid=</c> names a live non-ghost vessel by its
    /// persistentId; absent, the ACTIVE vessel. Issued in FLIGHT or the Tracking Station
    /// (<c>RequiresVesselScene</c>; the TS vessel info header renames an UNLOADED vessel, whose
    /// naming part the capture writes on its proto part snapshots, and has no active vessel, so
    /// a TS rename names its <c>pid=</c>).
    /// SINGLE-PHASE on the default budget: the accept runs synchronously and the capture runs
    /// inside it.</para>
    ///
    /// <para><b>Answer.</b> OK payload <c>pid= old= new= type= active= changed= legs= decision=
    /// decisionName=</c>: <c>old</c> is the name the vessel carried just before the accept (so
    /// a rename doubles as a read of the live stock name), <c>legs</c> the recorded legs of the
    /// vessel's identity (0 for a vessel Parsek never recorded), and <c>decision</c> /
    /// <c>decisionName</c> the source and name of the decision the store holds for the identity
    /// after the call (<c>none</c> / empty when it holds none). Line:
    /// <c>renamevessel applied pid= old='..' new='..' type= active= changed= legs= decision=
    /// decisionName='..'</c>.</para>
    ///
    /// <para><b>Part naming</b> (<c>part=&lt;part name&gt; priority=&lt;n&gt;</c>, both or
    /// neither): the accept of the stock part naming dialog instead (the PAW "Name Vessel" on a
    /// command part, <c>Part.SetVesselNaming</c>), the private
    /// <c>Part.onVesselNamingAccept(string, VesselType, int)</c> that
    /// <c>PartVesselNamingAcceptCapturePatch</c> wraps, invoked with the type the dialog opens
    /// on (the part's own naming type, else the vessel's) and the slider's priority
    /// (0..<c>GameSettings.VESSEL_NAMING_PRIORTY_LEVEL_MAX</c>). Stock renames the vessel only
    /// when the part becomes its strictly highest-priority naming part (a capture with source
    /// <c>StockPartNaming</c>); a lower priority only pre-sets the name a future split gives the
    /// part's side, and the vessel keeps its name (no decision). <c>part=</c> is the runtime
    /// part name (dot form, PartAction's rule) and must name exactly one part of a LOADED
    /// vessel whose PAW shows the naming button. The answer adds <c>part= partId= priority=
    /// requested=</c>; <c>new</c> is the VESSEL's name after the accept, so <c>changed=false</c>
    /// is the pre-set case. Line: <c>renamevessel applied part='..' partId= priority=
    /// requested='..' pid= old='..' new='..' ...</c> (the vessel line's tail).</para>
    ///
    /// <para><b>Ghost rename</b> (<c>rec=&lt;recording id&gt; [type=&lt;type&gt;]</c>, design
    /// vessel names 7.12, ruling 11): the STOCK path a player takes to rename a ghost, on the
    /// ghost map ProtoVessel of the committed recording <c>rec=</c>, in FLIGHT with the map view
    /// open or in the Tracking Station. The applier focuses the ghost as the player does
    /// (FLIGHT: <c>PlanetariumCamera.SetTarget</c> on its map object; Tracking Station:
    /// <c>SpaceTracking.SetVessel</c>, which Parsek's selection block turns into a focus with
    /// the stock actions locked), checks that stock's Vessel Info app now holds the ghost,
    /// double-clicks its header (<c>KbAppVessel.OnPanelHeaderTap</c>, which runs
    /// <c>Vessel.RenameVessel</c>) and reads what the dialog was seeded with. TWO-PHASE: once
    /// the dialog's <c>Start</c> built its controls, the completion checks the seed (the bare
    /// name and the ship's type), clicks the <c>type=</c> button when given, types the name
    /// into the name field and presses the dialog's own Accept button, then reads back the
    /// ghost accept's outcome, the rename dialog lock, the refreshed ghost proto, the
    /// decision and (Tracking Station) the Fly / Recover / Delete buttons. <c>rec=</c> excludes
    /// <c>pid=</c>, <c>part=</c> and <c>priority=</c>; <c>type=</c> needs <c>rec=</c> and names
    /// one of <see cref="GhostTypeValues"/> (the type buttons a ghost's dialog may show).</para>
    /// </summary>
    internal static class TestCommandRenameVessel
    {
        internal const string Verb = "RenameVessel";
        internal const string NameKey = "name";
        internal const string PidKey = "pid";
        internal const string PartKey = "part";
        internal const string PriorityKey = "priority";
        internal const string RecKey = "rec";
        internal const string TypeKey = "type";

        internal const string NameArgMissingReason = "renamevessel-name-arg-missing";
        internal const string NameArgInvalidReason = "renamevessel-name-arg-invalid";
        internal const string PidArgInvalidReason = "renamevessel-pid-arg-invalid";
        internal const string PriorityArgMissingReason = "renamevessel-priority-arg-missing";
        internal const string PriorityArgInvalidReason = "renamevessel-priority-arg-invalid";
        internal const string PriorityWithoutPartReason = "renamevessel-priority-without-part";
        internal const string NoActiveVesselReason = "renamevessel-no-active-vessel";
        internal const string VesselNotFoundReason = "renamevessel-vessel-not-found";
        internal const string TargetIsGhostReason = "renamevessel-target-is-ghost";
        internal const string VesselUnloadedReason = "renamevessel-vessel-unloaded";
        internal const string PartNotFoundReason = "renamevessel-part-not-found";
        internal const string PartAmbiguousReason = "renamevessel-part-ambiguous";
        internal const string PartNamingUnavailableReason = "renamevessel-part-naming-unavailable";
        internal const string AcceptUnavailableReason = "renamevessel-accept-unavailable";
        internal const string RecWithPidReason = "renamevessel-rec-with-pid";
        internal const string RecWithPartReason = "renamevessel-rec-with-part";
        internal const string TypeWithoutRecReason = "renamevessel-type-without-rec";
        internal const string TypeArgInvalidReason = "renamevessel-type-arg-invalid";
        internal const string GhostMapClosedReason = "renamevessel-ghost-map-closed";
        internal const string GhostNotFoundReason = "renamevessel-ghost-not-found";
        internal const string GhostPanelUnavailableReason = "renamevessel-ghost-panel-unavailable";

        // Post-call ERROR terminals: the accept ran (or was attempted) and did not rename.
        internal const string AcceptThrewReason = "renamevessel-accept-threw";
        internal const string NotAppliedReason = "renamevessel-not-applied";

        // Ghost rename ERROR terminals: the focus (and maybe the dialog) already happened.
        internal const string GhostPanelNotShowingReason = "renamevessel-ghost-panel-not-showing";
        internal const string GhostDialogNotOpenedReason = "renamevessel-ghost-dialog-not-opened";
        internal const string GhostDialogLostReason = "renamevessel-ghost-dialog-lost";
        internal const string GhostTimeoutReason = "renamevessel-ghost-timeout";
        internal const string GhostSeedMismatchReason = "renamevessel-ghost-seed-mismatch";
        internal const string GhostTypeUnavailableReason = "renamevessel-ghost-type-unavailable";
        internal const string GhostNotRecordedReason = "renamevessel-ghost-not-recorded";
        internal const string GhostLockHeldReason = "renamevessel-ghost-lock-held";
        internal const string GhostStockActionsUnlockedReason = "renamevessel-ghost-stock-actions-unlocked";

        /// <summary>The REJECTED vocabulary, in gate order. hlib.RENAMEVESSEL_REASONS mirrors
        /// it (RenameVesselSourceSyncTests).</summary>
        internal static readonly string[] Reasons =
        {
            "renamevessel-name-arg-missing",
            "renamevessel-name-arg-invalid",
            "renamevessel-pid-arg-invalid",
            "renamevessel-priority-arg-missing",
            "renamevessel-priority-arg-invalid",
            "renamevessel-priority-without-part",
            "renamevessel-no-active-vessel",
            "renamevessel-vessel-not-found",
            "renamevessel-target-is-ghost",
            "renamevessel-vessel-unloaded",
            "renamevessel-part-not-found",
            "renamevessel-part-ambiguous",
            "renamevessel-part-naming-unavailable",
            "renamevessel-accept-unavailable",
            "renamevessel-rec-with-pid",
            "renamevessel-rec-with-part",
            "renamevessel-type-without-rec",
            "renamevessel-type-arg-invalid",
            "renamevessel-ghost-map-closed",
            "renamevessel-ghost-not-found",
            "renamevessel-ghost-panel-unavailable",
        };

        /// <summary>The part event whose dialog the part naming accept belongs to: the PAW
        /// "Name Vessel" button (<c>Part.SetVesselNaming</c>, decompiled KSP 1.12.5). Shown in
        /// flight when the part's <c>AvailablePart.showVesselNaming</c> (a command part or a
        /// seat by default) and <c>GameSettings.SHOW_VESSEL_NAMING_IN_FLIGHT</c>.</summary>
        internal const string PartNamingEventName = "SetVesselNaming";

        /// <summary>The post-call ERROR vocabulary.</summary>
        internal static readonly string[] ErrorReasons =
        {
            "renamevessel-accept-threw",
            "renamevessel-not-applied",
            "renamevessel-ghost-panel-not-showing",
            "renamevessel-ghost-dialog-not-opened",
            "renamevessel-ghost-dialog-lost",
            "renamevessel-ghost-timeout",
            "renamevessel-ghost-seed-mismatch",
            "renamevessel-ghost-type-unavailable",
            "renamevessel-ghost-not-recorded",
            "renamevessel-ghost-lock-held",
            "renamevessel-ghost-stock-actions-unlocked",
        };

        /// <summary>The <c>decision=</c> value when the store holds no decision for the
        /// vessel's identity (or the vessel has no identity).</summary>
        internal const string NoDecisionToken = "none";

        /// <summary>Parses <c>name=</c>; returns null on success or the refusal reason.
        /// Absent or empty is missing; whitespace-only is invalid (Parsek's own rename refuses
        /// a blank name). The name is passed to stock VERBATIM, never trimmed: the stock
        /// dialog does not trim either.</summary>
        internal static string ParseName(string raw, out string name)
        {
            name = null;
            if (string.IsNullOrEmpty(raw))
                return NameArgMissingReason;
            if (string.IsNullOrWhiteSpace(raw))
                return NameArgInvalidReason;
            name = raw;
            return null;
        }

        /// <summary>Parses the OPTIONAL <c>pid=</c> (invariant, decimal uint, nonzero, the
        /// Recover grammar). Returns null on success (with <paramref name="hasPid"/> false when
        /// the arg is absent or empty) or the refusal reason.</summary>
        internal static string ParsePid(string raw, out uint pid, out bool hasPid)
        {
            pid = 0;
            hasPid = false;
            if (string.IsNullOrEmpty(raw))
                return null;
            if (!uint.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out uint parsed)
                || parsed == 0)
                return PidArgInvalidReason;
            pid = parsed;
            hasPid = true;
            return null;
        }

        /// <summary>
        /// Parses the OPTIONAL part-naming pair. Both absent (or empty): the vessel accept,
        /// <paramref name="hasPart"/> false. <c>priority=</c> without <c>part=</c> is refused (the
        /// slider exists only in the part dialog); <c>part=</c> without <c>priority=</c> is
        /// missing; the priority is a decimal int from 0 to <paramref name="priorityMax"/> (the
        /// dialog slider's range, <c>GameSettings.VESSEL_NAMING_PRIORTY_LEVEL_MAX</c>). The part
        /// name is kept verbatim. Returns null on success or the refusal reason.
        /// </summary>
        internal static string ParsePartNaming(string rawPart, string rawPriority, int priorityMax,
            out string partName, out int priority, out bool hasPart)
        {
            partName = null;
            priority = 0;
            hasPart = !string.IsNullOrEmpty(rawPart);
            bool hasPriority = !string.IsNullOrEmpty(rawPriority);
            if (!hasPart)
                return hasPriority ? PriorityWithoutPartReason : null;
            if (!hasPriority)
                return PriorityArgMissingReason;
            if (!int.TryParse(rawPriority, NumberStyles.None, CultureInfo.InvariantCulture, out int parsed)
                || parsed < 0 || parsed > priorityMax)
                return PriorityArgInvalidReason;
            partName = rawPart;
            priority = parsed;
            return null;
        }

        /// <summary>
        /// The part gate of the part-naming accept, after <see cref="DecideTarget"/>'s vessel
        /// half: the vessel must be loaded (a part menu exists only on a loaded vessel's parts),
        /// exactly one part must carry the name (<paramref name="namedParts"/> none: not found;
        /// several: ambiguous, never a silent first pick), that part's PAW must show the naming
        /// button, and the stock part accept method must resolve. Returns null to proceed.
        /// </summary>
        internal static string DecidePartTarget(bool vesselLoaded, int namedParts, bool namingButtonShown,
            bool acceptAvailable)
        {
            if (!vesselLoaded) return VesselUnloadedReason;
            if (namedParts == 0) return PartNotFoundReason;
            if (namedParts > 1) return PartAmbiguousReason;
            if (!namingButtonShown) return PartNamingUnavailableReason;
            if (!acceptAvailable) return AcceptUnavailableReason;
            return null;
        }

        /// <summary>True when the part accept did what it was asked: the part now carries a
        /// naming with the requested name (ordinal) and priority.</summary>
        internal static bool WasPartNamingApplied(string requested, int requestedPriority,
            bool hasNaming, string namingName, int namingPriority)
            => hasNaming && string.Equals(requested, namingName, StringComparison.Ordinal)
               && requestedPriority == namingPriority;

        /// <summary>
        /// The target gate, in the order the applier meets it: the vessel (named by pid, else
        /// the active one) must exist, must not be a ghost map vessel (its name is Parsek's,
        /// and the capture ignores it), and the stock accept method must resolve. Returns null
        /// to proceed.
        /// </summary>
        internal static string DecideTarget(bool hasPid, bool vesselFound, bool isGhostMapVessel,
            bool acceptAvailable)
        {
            if (!vesselFound) return hasPid ? VesselNotFoundReason : NoActiveVesselReason;
            if (isGhostMapVessel) return TargetIsGhostReason;
            if (!acceptAvailable) return AcceptUnavailableReason;
            return null;
        }

        /// <summary>True when the accept did what it was asked: the vessel now carries the
        /// requested name (ordinal).</summary>
        internal static bool WasApplied(string requested, string after)
            => string.Equals(requested, after, StringComparison.Ordinal);

        /// <summary>
        /// The decision the store holds for an identity, read without side effects: the
        /// highest-seq decision indexed under any of <paramref name="guids"/> (the rule
        /// <c>VesselNameStore.ResolveDecision</c> applies, minus its fold). Null when none.
        /// </summary>
        internal static VesselNameDecision PickDecision(IEnumerable<string> guids,
            Func<string, VesselNameDecision> findByGuid)
        {
            if (guids == null || findByGuid == null) return null;
            VesselNameDecision best = null;
            foreach (string g in guids)
            {
                VesselNameDecision d = findByGuid(g);
                if (d != null && (best == null || d.Seq > best.Seq)) best = d;
            }
            return best;
        }

        /// <summary>The OK payload, in wire order.</summary>
        internal static List<KeyValuePair<string, string>> BuildOkPayload(
            uint pid, string oldName, string newName, string vesselType, bool active,
            int legs, VesselNameDecision decision)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            return new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("pid", pid.ToString(ic)),
                new KeyValuePair<string, string>("old", oldName ?? string.Empty),
                new KeyValuePair<string, string>("new", newName ?? string.Empty),
                new KeyValuePair<string, string>("type", vesselType ?? string.Empty),
                new KeyValuePair<string, string>("active", active ? "true" : "false"),
                new KeyValuePair<string, string>("changed",
                    !string.Equals(oldName, newName, StringComparison.Ordinal) ? "true" : "false"),
                new KeyValuePair<string, string>("legs", legs.ToString(ic)),
                new KeyValuePair<string, string>("decision",
                    decision != null ? decision.Source.ToString() : NoDecisionToken),
                new KeyValuePair<string, string>("decisionName",
                    decision != null ? decision.Name ?? string.Empty : string.Empty),
            };
        }

        /// <summary>The part-naming OK payload: the vessel payload, then <c>part= partId=
        /// priority= requested=</c>.</summary>
        internal static List<KeyValuePair<string, string>> BuildPartOkPayload(
            string partName, uint partId, int priority, string requested,
            uint pid, string oldName, string newName, string vesselType, bool active,
            int legs, VesselNameDecision decision)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            List<KeyValuePair<string, string>> p = BuildOkPayload(
                pid, oldName, newName, vesselType, active, legs, decision);
            p.Add(new KeyValuePair<string, string>("part", partName ?? string.Empty));
            p.Add(new KeyValuePair<string, string>("partId", partId.ToString(ic)));
            p.Add(new KeyValuePair<string, string>("priority", priority.ToString(ic)));
            p.Add(new KeyValuePair<string, string>("requested", requested ?? string.Empty));
            return p;
        }

        /// <summary>The grep-stable part-naming success line: the part fields, then the vessel
        /// line's tail from <c>pid=</c> on, so a pattern anchored on
        /// <c>renamevessel applied pid=</c> (a vessel accept) never matches a part accept.</summary>
        internal static string FormatPartAppliedLine(
            string partName, uint partId, int priority, string requested,
            uint pid, string oldName, string newName, string vesselType, bool active,
            int legs, VesselNameDecision decision)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            const string Prefix = "renamevessel applied ";
            string vesselLine = FormatAppliedLine(pid, oldName, newName, vesselType, active, legs, decision);
            return Prefix
                + "part='" + (partName ?? string.Empty) + "'"
                + " partId=" + partId.ToString(ic)
                + " priority=" + priority.ToString(ic)
                + " requested='" + (requested ?? string.Empty) + "' "
                + vesselLine.Substring(Prefix.Length);
        }

        /// <summary>The grep-stable success line. Names are single-quoted so a spec can anchor
        /// a name containing spaces.</summary>
        internal static string FormatAppliedLine(
            uint pid, string oldName, string newName, string vesselType, bool active,
            int legs, VesselNameDecision decision)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            return "renamevessel applied pid=" + pid.ToString(ic)
                + " old='" + (oldName ?? string.Empty) + "'"
                + " new='" + (newName ?? string.Empty) + "'"
                + " type=" + (vesselType ?? string.Empty)
                + " active=" + (active ? "true" : "false")
                + " changed=" + (!string.Equals(oldName, newName, StringComparison.Ordinal) ? "true" : "false")
                + " legs=" + legs.ToString(ic)
                + " decision=" + (decision != null ? decision.Source.ToString() : NoDecisionToken)
                + " decisionName='" + (decision != null ? decision.Name ?? string.Empty : string.Empty) + "'";
        }

        // ------------------------------------------------------------------ ghost rename

        /// <summary>The <c>type=</c> values of a ghost rename: the types whose button a ghost's
        /// rename dialog may show (stock's toggles minus the refused kinds the dialog hides on a
        /// ghost: debris, space object, deployed science). Mirrored by
        /// hlib.RENAMEVESSEL_GHOST_TYPES.</summary>
        internal static readonly string[] GhostTypeValues =
        {
            "Ship", "Plane", "Lander", "Probe", "Relay", "Rover", "Station", "Base",
        };

        /// <summary>The token for a value a scene does not have (the Tracking Station buttons
        /// in FLIGHT, a type the dialog did not ask for).</summary>
        internal const string NotApplicableToken = "n/a";

        /// <summary>
        /// Parses the ghost pair after the vessel args: <c>rec=</c> (any non-empty id) selects the
        /// ghost path and excludes <c>pid=</c> and the part-naming pair; <c>type=</c> needs
        /// <c>rec=</c> and must be one of <see cref="GhostTypeValues"/> (ordinal). Returns null on
        /// success (<paramref name="hasRec"/> false when <c>rec=</c> is absent or empty, the
        /// vessel path) or the refusal reason.
        /// </summary>
        internal static string ParseGhostArgs(string rawRec, string rawType, bool hasPid, bool hasPartArgs,
            out string recId, out VesselType? type, out bool hasRec)
        {
            recId = null;
            type = null;
            hasRec = !string.IsNullOrEmpty(rawRec);
            bool hasType = !string.IsNullOrEmpty(rawType);
            if (!hasRec)
                return hasType ? TypeWithoutRecReason : null;
            if (hasPid) return RecWithPidReason;
            if (hasPartArgs) return RecWithPartReason;
            if (hasType)
            {
                if (Array.IndexOf(GhostTypeValues, rawType) < 0) return TypeArgInvalidReason;
                type = (VesselType)Enum.Parse(typeof(VesselType), rawType);
            }
            recId = rawRec;
            return null;
        }

        /// <summary>
        /// The ghost path's target gate, before any side effect: FLIGHT needs the map view open
        /// (the Vessel Info panel lives there); the recording must have a ghost map ProtoVessel in
        /// this scene; stock's Vessel Info app must exist; the stock accept the ghost route
        /// patches must resolve (without its Prefix stock's body would rename the ghost
        /// ProtoVessel itself). Returns null to proceed.
        /// </summary>
        internal static string DecideGhostTarget(bool inFlight, bool mapOpen, bool ghostFound,
            bool panelAppFound, bool acceptAvailable)
        {
            if (inFlight && !mapOpen) return GhostMapClosedReason;
            if (!ghostFound) return GhostNotFoundReason;
            if (!panelAppFound) return GhostPanelUnavailableReason;
            if (!acceptAvailable) return AcceptUnavailableReason;
            return null;
        }

        /// <summary>
        /// After the focus and the header double-click: the Vessel Info app must hold the ghost,
        /// and the double-click must have opened stock's rename dialog on it. Returns null to
        /// proceed or the ERROR reason.
        /// </summary>
        internal static string DecideGhostOpen(bool panelShowsGhost, bool dialogOpened)
        {
            if (!panelShowsGhost) return GhostPanelNotShowingReason;
            if (!dialogOpened) return GhostDialogNotOpenedReason;
            return null;
        }

        /// <summary>
        /// Whether the dialog opened on the SHIP (ruling 11): its name is the recording's display
        /// name and carries no ghost prefix, and when the ship's type is known the dialog's type is
        /// that type. Ordinal. Pure.
        /// </summary>
        internal static bool IsGhostSeedOk(string dialogName, VesselType dialogType,
            string expectedName, bool typeKnown, VesselType expectedType, string ghostPrefix)
        {
            if (dialogName == null) return false;
            if (!string.IsNullOrEmpty(ghostPrefix)
                && dialogName.StartsWith(ghostPrefix.Trim(), StringComparison.Ordinal))
                return false;
            if (!string.Equals(dialogName, expectedName, StringComparison.Ordinal)) return false;
            return !typeKnown || dialogType == expectedType;
        }

        /// <summary>What the ghost rename's completion does on one poll.</summary>
        internal enum GhostPressStep
        {
            KeepWaiting,
            Press,
            DialogLost,
            Timeout,
        }

        /// <summary>
        /// The completion poll: a destroyed dialog is lost; the press waits until the dialog's
        /// <c>Start</c> built its controls (<paramref name="started"/>: its name field shows the
        /// seeded name) on a frame after the one that opened it; past the budget it times out.
        /// Pure.
        /// </summary>
        internal static GhostPressStep DecideGhostPress(bool dialogAlive, bool started, int framesSinceOpen,
            double elapsedSeconds, double budgetSeconds)
        {
            if (!dialogAlive) return GhostPressStep.DialogLost;
            if (started && framesSinceOpen >= 1) return GhostPressStep.Press;
            return elapsedSeconds >= budgetSeconds ? GhostPressStep.Timeout : GhostPressStep.KeepWaiting;
        }

        /// <summary>
        /// The ghost rename's verdict after the press: the ghost accept must report
        /// <c>recorded</c>, stock's <c>vesselRenameDialog</c> lock must be gone, and in the Tracking
        /// Station Fly, Recover and Delete must still be locked (a ghost stays unflyable). Null is
        /// OK, else the ERROR reason.
        /// </summary>
        internal static string DecideGhostResult(string acceptOutcome, bool lockHeld, bool stockActionUnlocked)
        {
            if (!string.Equals(acceptOutcome, VesselNameGhostRename.OutcomeRecorded, StringComparison.Ordinal))
                return GhostNotRecordedReason;
            if (lockHeld) return GhostLockHeldReason;
            if (stockActionUnlocked) return GhostStockActionsUnlockedReason;
            return null;
        }

        /// <summary>A Tracking Station button's state token: <c>locked</c> / <c>unlocked</c>, or
        /// <see cref="NotApplicableToken"/> outside the Tracking Station (null).</summary>
        internal static string FormatButtonState(bool? interactable)
            => interactable.HasValue ? (interactable.Value ? "unlocked" : "locked") : NotApplicableToken;

        /// <summary>The log line of the ghost path's first phase: the dialog stock opened and what
        /// it was seeded with.</summary>
        internal static string FormatGhostOpenedLine(string recId, uint pid, string scene, string ghostName,
            bool panelLive, string seedName, VesselType seedType, bool allowTypeChange)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            return "renamevessel ghost dialog opened rec=" + (recId ?? string.Empty)
                + " pid=" + pid.ToString(ic)
                + " scene=" + (scene ?? string.Empty)
                + " ghost='" + (ghostName ?? string.Empty) + "'"
                + " panelLive=" + (panelLive ? "true" : "false")
                + " seedName='" + (seedName ?? string.Empty) + "'"
                + " seedType=" + seedType
                + " allowType=" + (allowTypeChange ? "true" : "false");
        }

        /// <summary>The ghost path's result, as the OK payload and the success line carry it.</summary>
        internal sealed class GhostRenameResult
        {
            internal string RecId;
            internal uint Pid;
            internal string Scene;
            internal string SeedName;
            internal VesselType SeedType;
            internal bool TypeButtonsShown;
            internal string NewName;
            internal VesselType? RequestedType;
            internal string Outcome;
            internal string ProtoName;
            internal VesselType ProtoType;
            internal bool LockHeld;
            internal VesselNameDecision Decision;
            internal bool? FlyInteractable;
            internal bool? RecoverInteractable;
            internal bool? DeleteInteractable;
        }

        /// <summary>The ghost path's OK payload, in wire order.</summary>
        internal static List<KeyValuePair<string, string>> BuildGhostOkPayload(GhostRenameResult r)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            VesselNameDecision d = r.Decision;
            return new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("rec", r.RecId ?? string.Empty),
                new KeyValuePair<string, string>("pid", r.Pid.ToString(ic)),
                new KeyValuePair<string, string>("scene", r.Scene ?? string.Empty),
                new KeyValuePair<string, string>("seedName", r.SeedName ?? string.Empty),
                new KeyValuePair<string, string>("seedType", r.SeedType.ToString()),
                new KeyValuePair<string, string>("typeButtons", r.TypeButtonsShown ? "shown" : "hidden"),
                new KeyValuePair<string, string>("new", r.NewName ?? string.Empty),
                new KeyValuePair<string, string>("type",
                    r.RequestedType.HasValue ? r.RequestedType.Value.ToString() : NotApplicableToken),
                new KeyValuePair<string, string>("outcome", r.Outcome ?? string.Empty),
                new KeyValuePair<string, string>("proto", r.ProtoName ?? string.Empty),
                new KeyValuePair<string, string>("protoType", r.ProtoType.ToString()),
                new KeyValuePair<string, string>("lockHeld", r.LockHeld ? "true" : "false"),
                new KeyValuePair<string, string>("decision", d != null ? d.Source.ToString() : NoDecisionToken),
                new KeyValuePair<string, string>("decisionName", d != null ? d.Name ?? string.Empty : string.Empty),
                new KeyValuePair<string, string>("decisionType",
                    d != null && d.TypeRow != null ? d.TypeRow.Type.ToString() : NoDecisionToken),
                new KeyValuePair<string, string>("fly", FormatButtonState(r.FlyInteractable)),
                new KeyValuePair<string, string>("recover", FormatButtonState(r.RecoverInteractable)),
                new KeyValuePair<string, string>("delete", FormatButtonState(r.DeleteInteractable)),
            };
        }

        /// <summary>The grep-stable line of the ghost path's result (OK and ERROR alike); names are
        /// single-quoted.</summary>
        internal static string FormatGhostResultLine(string head, GhostRenameResult r)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            VesselNameDecision d = r.Decision;
            return head + " rec=" + (r.RecId ?? string.Empty)
                + " pid=" + r.Pid.ToString(ic)
                + " scene=" + (r.Scene ?? string.Empty)
                + " seedName='" + (r.SeedName ?? string.Empty) + "'"
                + " seedType=" + r.SeedType
                + " typeButtons=" + (r.TypeButtonsShown ? "shown" : "hidden")
                + " new='" + (r.NewName ?? string.Empty) + "'"
                + " type=" + (r.RequestedType.HasValue ? r.RequestedType.Value.ToString() : NotApplicableToken)
                + " outcome=" + (r.Outcome ?? string.Empty)
                + " proto='" + (r.ProtoName ?? string.Empty) + "'"
                + " protoType=" + r.ProtoType
                + " lockHeld=" + (r.LockHeld ? "true" : "false")
                + " decision=" + (d != null ? d.Source.ToString() : NoDecisionToken)
                + " decisionName='" + (d != null ? d.Name ?? string.Empty : string.Empty) + "'"
                + " decisionType=" + (d != null && d.TypeRow != null ? d.TypeRow.Type.ToString() : NoDecisionToken)
                + " fly=" + FormatButtonState(r.FlyInteractable)
                + " recover=" + FormatButtonState(r.RecoverInteractable)
                + " delete=" + FormatButtonState(r.DeleteInteractable);
        }

        /// <summary>The success head of <see cref="FormatGhostResultLine"/>.</summary>
        internal const string GhostAppliedHead = "renamevessel ghost applied";
    }
}
