using System.Globalization;
using Parsek.Logistics;

namespace Parsek
{
    /// <summary>
    /// Pure presentation helper for live route hold reasons (M6 hold reasons):
    /// maps the persisted <c>Route.LastHold*</c> fields (the
    /// <see cref="RouteDispatchEvaluator.EligibilityFailureKind"/> plus the raw
    /// evaluator reason token) to plain-ASCII player language for the Logistics
    /// window's detail panel and status-cell tooltip. TOTAL over both token
    /// shapes - the loop path stores bare tokens ("LiquidFuel",
    /// "stop-0-no-live-vessels") while the legacy self-timer path stores
    /// prefixed decision tokens ("origin-lacks-X", "destination-full-X") - and
    /// over unknown future kinds/tokens via the
    /// "route is blocked (kind: token)" fallback: never throws, never returns
    /// blank for a real hold. Unity-free and side-effect-free so it is unit
    /// tested directly off the IMGUI path (mirrors
    /// <see cref="LogisticsRejectPresentation"/> and the other
    /// Logistics*Presentation siblings). InvariantCulture for the shortfall.
    /// </summary>
    internal static class LogisticsHoldPresentation
    {
        /// <summary>
        /// One-clause player-language description of a hold, used verbatim as
        /// the status-cell tooltip augmentation and as the body of the detail
        /// line (<see cref="FormatHoldDetailLine"/>). Returns null ONLY for
        /// <see cref="RouteDispatchEvaluator.EligibilityFailureKind.None"/>
        /// (no hold recorded); every real hold maps to non-empty text.
        /// <paramref name="partTitle"/> maps a stored part's name to its player-facing
        /// title (null, or a null answer, keeps the name). <paramref name="formatDate"/>
        /// prints the date a held end is back (null = the live game calendar).
        /// </summary>
        internal static string DescribeHold(
            RouteDispatchEvaluator.EligibilityFailureKind kind,
            string detail,
            double shortfall,
            System.Func<string, string> partTitle = null,
            System.Func<double, string> formatDate = null)
        {
            switch (kind)
            {
                case RouteDispatchEvaluator.EligibilityFailureKind.None:
                    return null;

                case RouteDispatchEvaluator.EligibilityFailureKind.OriginLacksCargo:
                    return DescribeOriginLacksCargo(detail, shortfall, partTitle);

                case RouteDispatchEvaluator.EligibilityFailureKind.FundsShort:
                    // Only an old save carries this hold (supply routes carry no money
                    // any more); it reads as the past fact it was, without an amount.
                    return LogisticsHoldClauses.FundsShortGeneric;

                case RouteDispatchEvaluator.EligibilityFailureKind.DestinationFull:
                {
                    string resource = StripPrefix(detail, "destination-full-");
                    string onTheWay = TryStripPrefix(resource, RouteDestinationCapacityCheck.OnTheWayTokenPrefix);
                    if (onTheWay != null)
                        return Fmt(LogisticsHoldClauses.DestinationFilledByShipsOnTheWay, CargoLabel(onTheWay, partTitle));
                    if (resource == RouteDestinationCapacityCheck.AllLeftOutToken)
                        return LogisticsHoldClauses.AllCargoLeftOut;
                    string atNumber = TryStripPrefix(resource, RouteDestinationCapacityCheck.AtNumberTokenPrefix);
                    if (atNumber != null)
                        return Fmt(LogisticsHoldClauses.DestinationHasPartNumber, PartLabel(atNumber, partTitle));
                    // Destination-capacity gate: an inventory-slot shortfall
                    // names the stored part ("stored-part:<partName>"); a bare
                    // token is a resource name.
                    string storedPart = TryStripPrefix(resource, RouteDestinationCapacityCheck.StoredPartTokenPrefix);
                    if (storedPart != null)
                    {
                        return storedPart.Length == 0
                            ? LogisticsHoldClauses.DestinationNoInventorySlot
                            : Fmt(LogisticsHoldClauses.DestinationNoInventorySlotForNamedPart,
                                PartLabel(storedPart, partTitle));
                    }
                    return string.IsNullOrEmpty(resource)
                        ? LogisticsHoldClauses.DestinationNoRoomForDelivery
                        : Fmt(LogisticsHoldClauses.DestinationNoRoomForResource, resource);
                }

                case RouteDispatchEvaluator.EligibilityFailureKind.EndpointLost:
                {
                    // "origin-*" names the origin resolver; everything else
                    // ("stop-N-*", "endpoint-destroyed-at-delivery:*", unknown)
                    // is a destination loss. An end held back for a saved flight is not
                    // lost: it comes back by itself, so the line says until when instead
                    // of pointing at Re-scan or Delete.
                    bool origin = detail != null
                        && detail.StartsWith("origin-", System.StringComparison.Ordinal);
                    if (Logistics.RouteStationOrbitGate.IsStationOffOrbitHold(detail))
                        return StationHoldClause(detail, compact: false);
                    if (Logistics.RouteEndpointChainHold.IsHold(detail))
                        return SavedFlightHoldClause(detail, origin, compact: false, formatDate: formatDate);
                    return LostEndClause(detail, origin);
                }

                case RouteDispatchEvaluator.EligibilityFailureKind.SourcesStale:
                    return LogisticsHoldClauses.SourceRecordingsUnavailable;

                case RouteDispatchEvaluator.EligibilityFailureKind.WaitingForPartner:
                {
                    // Round-trip linking (M4c Phase C1): the gate token is
                    // "partner:<partnerName-or-id>". Name the linked route so the
                    // player knows which run this one is waiting on. The route keeps
                    // flying its loop (GhostDriving) while it waits.
                    string partner = StripPrefix(detail, "partner:");
                    return string.IsNullOrEmpty(partner)
                        ? LogisticsHoldClauses.WaitingForLinkedRoute
                        : Fmt(LogisticsHoldClauses.WaitingForNamedLinkedRoute, partner);
                }

                default:
                    return Fallback(kind, detail);
            }
        }

        /// <summary>
        /// The detail-panel held line and the Status-cell hover: "Last run held on
        /// Y1, D06, 14:05: {describe}." <paramref name="lastHoldUT"/> is
        /// <c>Route.LastHoldUT</c>, which is the LAST check (every refused run moves it
        /// forward), so the line names the last held run rather than claiming when the
        /// hold began; a reason held across a long warp still reads as dated fact, not a
        /// live claim. A negative UT drops the date. Returns null when
        /// <paramref name="describe"/> is null/empty (no hold to render). The date comes
        /// through <paramref name="formatDate"/>
        /// (<see cref="ReservationExplanation.FormatDate"/>: invariant "UT n" when null).
        /// </summary>
        internal static string FormatHoldDetailLine(
            string describe, double lastHoldUT, System.Func<double, string> formatDate)
        {
            if (string.IsNullOrEmpty(describe))
                return null;
            string body = TrimFinalStop(describe);
            if (lastHoldUT < 0.0 || double.IsNaN(lastHoldUT) || double.IsInfinity(lastHoldUT))
                return Fmt(LogisticsHoldClauses.HoldDetailLine, body);
            return Fmt(LogisticsHoldClauses.HoldDetailLineOnDate, body,
                ReservationExplanation.FormatDate(lastHoldUT, formatDate));
        }

        /// <summary>
        /// The detail-panel line and the Status hover for a hold that stands NOW rather than one
        /// a past run recorded (the looped station dock's off-orbit hold, read live before the
        /// next crossing records it): "Held: {describe}." Returns null when
        /// <paramref name="describe"/> is null/empty. Pure.
        /// </summary>
        internal static string FormatStandingHoldLine(string describe)
        {
            if (string.IsNullOrEmpty(describe))
                return null;
            return Fmt(LogisticsHoldClauses.StatusCellHeld, TrimFinalStop(describe)) + ".";
        }

        // A frame supplies the closing full stop, so a clause that already ends in one
        // must not print two.
        private static string TrimFinalStop(string text)
        {
            return !string.IsNullOrEmpty(text) && text[text.Length - 1] == '.'
                ? text.Substring(0, text.Length - 1)
                : text;
        }

        /// <summary>
        /// Display gate for the hold text (plan-review MAJOR 2): no hold
        /// renders when none is recorded, and
        /// <see cref="RouteStatus.MissingSourceRecording"/> /
        /// <see cref="RouteStatus.SourceChanged"/> rows suppress the hold
        /// because those statuses already explain themselves and a persisted
        /// OLDER hold (e.g. an OriginLacksCargo from before the source changed)
        /// would actively mislead. Persistence stays unconditional - this gates
        /// DISPLAY only (mirrors the M4 CapacityContext status gate). Holds DO
        /// display for Active, the three wait states, EndpointLost, InTransit,
        /// and Paused (keep-on-Pause answers "why wasn't this delivering").
        /// </summary>
        internal static bool ShouldDisplayHold(
            RouteStatus status,
            RouteDispatchEvaluator.EligibilityFailureKind kind)
        {
            if (kind == RouteDispatchEvaluator.EligibilityFailureKind.None)
                return false;
            if (status == RouteStatus.MissingSourceRecording
                || status == RouteStatus.SourceChanged)
                return false;
            return true;
        }

        // The OriginLacksCargo token family: the special markers first
        // (inventory-unsupported, origin-unresolved), then the resource name -
        // bare on the loop path, "origin-lacks-" prefixed on the legacy path.
        // <paramref name="shortfall"/> is the missing AMOUNT of the named
        // resource, threaded from the gate through the evaluator, because the
        // token is a legibility string and must never be parsed for a magnitude. 0 is
        // "unknown / not a resource shortfall" (inventory shorts, unresolved
        // endpoints, legacy persisted holds) and renders the pre-existing text.
        private static string DescribeOriginLacksCargo(
            string detail, double shortfall, System.Func<string, string> partTitle)
        {
            // Strip the legacy "origin-lacks-" wrapper FIRST: the legacy
            // WaitResources factory wraps whatever OriginHasCargo returned,
            // including the special markers below, so checking markers on the
            // wrapped token would render "origin is out of
            // origin-unresolved:..." (post-implementation review NIT 2).
            string token = StripPrefix(detail, "origin-lacks-");
            // M4b Phase B1 (plan D10 / OQ5): the per-PICKUP-SOURCE all-or-nothing
            // gate names the SHORT source vessel, not just the resource. Token shape:
            // "source:<pid>:<name>:<resource-or-inventory-token>". Render the source
            // vessel name so the hold reads "X cannot supply Y" rather than naming
            // only the resource (the player has several depots; which one is short
            // matters). The unresolved-source variant ("pickup-source-unresolved:*")
            // is a missing source vessel.
            if (token != null
                && token.StartsWith("pickup-source-unresolved:", System.StringComparison.Ordinal))
            {
                return LogisticsHoldClauses.PickupSourceNotFound;
            }
            // M6 escrow-hold legibility: an ESCROW-caused pickup-source short -
            // the source physically holds the cargo but a competing route's
            // escrow reservation explains the shortfall. Token shape:
            // "source-reserved:<pid>:<name>:<resource>:<reservingRouteName>"
            // (both names sanitized of ':' at the emit site). Renders the
            // reserving route so the hold does not read as an empty depot.
            // Checked before the plain "source:" family for clarity (the
            // prefixes cannot collide - the char after "source" differs).
            if (token != null
                && token.StartsWith("source-reserved:", System.StringComparison.Ordinal))
            {
                return DescribeReservedPickupSource(token);
            }
            if (RouteKeptCargo.IsToken(token))
                return DescribeKeptLoad(token, partTitle, compact: false);
            if (token != null
                && token.StartsWith("source:", System.StringComparison.Ordinal))
            {
                return DescribePickupSourceShort(token, shortfall, partTitle);
            }
            // Inventory shortfalls: the emit sites now name the PART
            // ("inventory:<partName>"), with the raw identity hash only as a
            // fallback for unresolvable markers; pre-existing persisted holds
            // may still carry a hash, so a hash-shaped tail renders the generic
            // category text. The "inventory-state:<partName>" variant is the
            // near-miss: the origin physically holds the part but its state
            // (charge, fuel, contents) differs from the recorded cargo.
            string stateName = TryStripPrefix(token, "inventory-state:");
            if (stateName != null)
            {
                return stateName.Length == 0
                    ? LogisticsHoldClauses.OriginStoredPartStateChanged
                    : Fmt(LogisticsHoldClauses.OriginNamedStoredPartStateChanged,
                        PartLabel(stateName, partTitle));
            }
            string inventoryName = TryStripPrefix(token, "inventory:");
            if (inventoryName != null)
            {
                return inventoryName.Length == 0 || IsOpaqueInventoryTail(inventoryName)
                    ? LogisticsHoldClauses.OriginMissingStoredPart
                    : Fmt(LogisticsHoldClauses.OriginMissingNamedStoredPart,
                        PartLabel(inventoryName, partTitle));
            }
            if (token != null
                && token.StartsWith("origin-unresolved:", System.StringComparison.Ordinal))
            {
                // The raw token is a log handle (Route.RecordHold logs it), not player text.
                return LogisticsHoldClauses.OriginVesselGone;
            }
            if (string.IsNullOrEmpty(token))
                return Fallback(RouteDispatchEvaluator.EligibilityFailureKind.OriginLacksCargo, detail);
            return shortfall > 0.0
                ? Fmt(LogisticsHoldClauses.OriginShortOfResource,
                    FormatShortfallAmount(shortfall), token)
                : Fmt(LogisticsHoldClauses.OriginOutOfResource, token);
        }

        // M4b Phase B1: parse the "source:<pid>:<name>:<short>" pickup-source token
        // and name the short source vessel. The name was sanitized of ':' at the
        // emit site (RoutePickupSourceGate.BuildHoldToken), so the first three ':'
        // delimit pid / name / short cleanly. Degrades to the generic origin text
        // if the shape is unexpected (never throws, never blank).
        private static string DescribePickupSourceShort(
            string token, double shortfall, System.Func<string, string> partTitle)
        {
            // token = "source:<pid>:<name>:<short...>"; split into at most 4 parts so
            // a short token that itself contains ':' (e.g. "inventory:<hash>") keeps
            // its colon in the tail.
            string body = token.Substring("source:".Length);
            string[] parts = body.Split(new[] { ':' }, 3);
            if (parts.Length < 3)
                return LogisticsHoldClauses.PickupSourceMissingCargo;
            string name = string.IsNullOrEmpty(parts[1]) ? "a pickup source" : parts[1];
            string shortToken = parts[2];
            string inventoryName = TryStripPrefix(shortToken, "inventory:");
            if (inventoryName != null)
            {
                return inventoryName.Length == 0 || IsOpaqueInventoryTail(inventoryName)
                    ? Fmt(LogisticsHoldClauses.NamedSourceMissingStoredPart, name)
                    : Fmt(LogisticsHoldClauses.NamedSourceMissingNamedStoredPart,
                        name, PartLabel(inventoryName, partTitle));
            }
            if (string.IsNullOrEmpty(shortToken))
                return Fmt(LogisticsHoldClauses.NamedSourceMissingCargo, name);
            // A PARTIALLY short source held with "is out of X" and no number, which
            // read as an empty depot when it held most of the manifest
            // (ROUTE-HOLD-SHORTFALL-DROPPED). Name the missing amount whenever the
            // gate measured one.
            return shortfall > 0.0
                ? Fmt(LogisticsHoldClauses.NamedSourceShortOfResource,
                    name, FormatShortfallAmount(shortfall), shortToken)
                : Fmt(LogisticsHoldClauses.NamedSourceOutOfResource, name, shortToken);
        }

        /// <summary>
        /// A moved station's or base's clause with how far off it is
        /// (<see cref="StationLoopReading.HowFarOff"/>) in brackets before the clause's " - "
        /// guidance (owner, 2026-12-29); unchanged when that is not known.
        /// </summary>
        internal static string WithHowFarOff(string clause, string howFarOff)
        {
            if (string.IsNullOrEmpty(clause) || string.IsNullOrEmpty(howFarOff))
                return clause;
            string bracket = Fmt(LogisticsHoldClauses.HowFarOff, howFarOff);
            int guidance = clause.IndexOf(" - ", System.StringComparison.Ordinal);
            return guidance < 0 ? clause + bracket : clause.Insert(guidance, bracket);
        }

        /// <summary>
        /// The Status hover of a route that waits for a station off its orbit (owner, 2027-01-01): the cell's short
        /// reason, how far off the station is, the orbit the route expects it on and the one it is on, the last left
        /// to the detail lines when the line would pass <paramref name="maxChars"/>. Null without an expected orbit
        /// (a station that is gone, a base on the ground): the hover is the detail line then. Pure.
        /// </summary>
        internal static string StationOrbitHover(string heldShort, in StationLoopReading reading, string orbitNow, int maxChars)
        {
            if (string.IsNullOrEmpty(heldShort) || !reading.Expected.Known)
                return null;
            string text = WithHowFarOff(heldShort, reading.HowFarOff) + "."
                + Fmt(LogisticsHoldClauses.HoverExpectedOrbit, reading.ExpectedOrbit);
            string now = string.IsNullOrEmpty(orbitNow) ? "" : Fmt(LogisticsHoldClauses.HoverOrbitNow, orbitNow);
            return text.Length + now.Length <= maxChars ? text + now : text;
        }

        /// <summary>The detail panel's two lines under that hold: the orbit the route expects the station on and the
        /// one it is on; null for each that is not known. Pure.</summary>
        internal static void StationOrbitLines(in StationLoopReading reading, string orbitNow, out string expected, out string now)
        {
            expected = now = null;
            if (!reading.Expected.Known)
                return;
            expected = Fmt(LogisticsHoldClauses.ExpectedOrbitLine,
                string.IsNullOrEmpty(reading.StationName) ? StationLoopCancel.StationFallbackName : reading.StationName,
                reading.ExpectedOrbit);
            if (!string.IsNullOrEmpty(orbitNow))
                now = Fmt(LogisticsHoldClauses.OrbitNowLine, orbitNow);
        }

        /// <summary>
        /// The clause of a hold <see cref="RouteDispatchEvaluator.TryGetShortResource"/> reads,
        /// when a closed tank is the reason
        /// (<see cref="RouteOrchestrator.TryFindClosedTankLive"/>): the tank's part title and how
        /// many more there are (owner, 2026-12-29). Null for any other hold.
        /// </summary>
        internal static string DescribeClosedTank(
            RouteDispatchEvaluator.EligibilityFailureKind kind, string detail,
            RouteClosedTank closedTank, bool compact)
        {
            if (!RouteDispatchEvaluator.TryGetShortResource(
                    kind, detail, out bool delivery, out uint sourcePid, out string resource))
                return null;
            string tank = string.IsNullOrEmpty(closedTank.Title) ? string.Empty
                : closedTank.Others > 0
                    ? Fmt(LogisticsHoldClauses.ClosedTankNameAndOthers, closedTank.Title, closedTank.Others)
                    : Fmt(LogisticsHoldClauses.ClosedTankName, closedTank.Title);
            if (delivery)
                return compact
                    ? Fmt(LogisticsHoldClauses.CompactDestinationTankClosed, resource)
                    : Fmt(LogisticsHoldClauses.DestinationRoomInClosedTank, resource, tank);
            if (sourcePid == 0u)
                return compact
                    ? Fmt(LogisticsHoldClauses.CompactOriginTankClosed, resource)
                    : Fmt(LogisticsHoldClauses.OriginResourceInClosedTank, resource, tank);
            string name = detail.Substring(detail.IndexOf("source:", System.StringComparison.Ordinal)).Split(':')[2];
            if (name.Length == 0) name = "pickup source";
            return compact
                ? Fmt(LogisticsHoldClauses.CompactNamedSourceTankClosed, name, resource)
                : Fmt(LogisticsHoldClauses.NamedSourceResourceInClosedTank, name, resource, tank);
        }

        // A depot that keeps a load for a more important route (RouteKeptCargo.BuildToken). A stored part is quoted
        // like a route, a resource is not.
        private static string DescribeKeptLoad(string token, System.Func<string, string> partTitle, bool compact)
        {
            if (!RouteKeptCargo.TryReadToken(token, out RouteKeptCargo.KeptToken told))
                return compact ? LogisticsHoldClauses.CompactPickupSourceShortOfCargo : LogisticsHoldClauses.PickupSourceMissingCargo;
            string cargo = !told.IsPart ? told.Cargo
                : IsOpaqueInventoryTail(told.Cargo) ? "a stored part" : "'" + PartLabel(told.Cargo, partTitle) + "'";
            return compact
                ? Fmt(LogisticsHoldClauses.CompactLoadKeptForRoute, cargo, told.Route)
                : Fmt(LogisticsHoldClauses.DepotKeepsLoadForRoute, told.Depot, cargo, told.Route);
        }

        // M6 escrow-hold legibility: parse
        // "source-reserved:<pid>:<name>:<resource>:<reservingRouteName>" and name
        // both the reserved source vessel and the competing route holding the
        // reservation. Both names were sanitized of ':' at the emit site
        // (RoutePickupSourceGate.BuildReservedHoldToken) and the resource slot is
        // always a bare resource name (inventory shorts never take the escrow
        // path), so a 4-way split delimits pid / name / resource / route cleanly.
        // Degrades to a generic reserved-cargo clause on an unexpected shape
        // (never throws, never blank).
        private static string DescribeReservedPickupSource(string token)
        {
            string body = token.Substring("source-reserved:".Length);
            string[] parts = body.Split(new[] { ':' }, 4);
            if (parts.Length < 4)
                return LogisticsHoldClauses.ReservedPickupSourceCargo;
            string name = string.IsNullOrEmpty(parts[1]) ? "a pickup source" : parts[1];
            string resource = parts[2];
            // An unresolved reserving route gets its own unquoted clause: quoting a
            // fallback noun would read as a route actually named "another route".
            string routeName = parts[3];
            if (string.IsNullOrEmpty(routeName))
            {
                return string.IsNullOrEmpty(resource)
                    ? Fmt(LogisticsHoldClauses.NamedSourceCargoReservedByAnotherRoute, name)
                    : Fmt(LogisticsHoldClauses.NamedSourceResourceReservedByAnotherRoute, name, resource);
            }
            if (string.IsNullOrEmpty(resource))
            {
                return Fmt(LogisticsHoldClauses.NamedSourceCargoReserved, name, routeName);
            }
            return Fmt(LogisticsHoldClauses.NamedSourceResourceReserved, name, resource, routeName);
        }

        // ------------------------------------------------------------------
        // M6 closeout: row-level hold treatment (Status cell)
        // ------------------------------------------------------------------

        /// <summary>
        /// Hard cap on the visible Status-cell hold text. The cell is 240 px
        /// and wraps, so this bounds the row to roughly two wrapped lines even
        /// with long vessel / route names; the FULL clause always survives in
        /// the Status hover (<c>LogisticsRoutePresentation.StatusTooltip</c>).
        /// </summary>
        internal const int StatusCellMaxChars = 60;

        /// <summary>
        /// The visible Status-cell text for a held route (M6 closeout: the
        /// row-level treatment - the cell carries the compact SPECIFIC reason,
        /// not the generic per-status sentence). "Held: " marker plus
        /// <see cref="CompactHold"/>, truncated to
        /// <see cref="StatusCellMaxChars"/> via <see cref="TruncateForCell"/>.
        /// Returns null ONLY for kind None (no hold recorded) - the draw path
        /// then falls back to the generic StatusReason text. Callers gate on
        /// <see cref="ShouldDisplayHold"/> first, same as the tooltip/detail.
        /// <paramref name="partTitle"/> names a stored part by its title, as in
        /// <see cref="DescribeHold"/> (null, or a null answer, keeps the name), and
        /// <paramref name="formatDate"/> prints a held end's date as there.
        /// </summary>
        internal static string StatusCellText(
            RouteDispatchEvaluator.EligibilityFailureKind kind,
            string detail,
            double shortfall,
            System.Func<string, string> partTitle = null,
            System.Func<double, string> formatDate = null)
        {
            return StatusCellOf(CompactHold(kind, detail, shortfall, partTitle, formatDate));
        }

        /// <summary>The Status cell around a compact clause; null for none.</summary>
        internal static string StatusCellOf(string compact)
        {
            if (string.IsNullOrEmpty(compact))
                return null;
            return TruncateForCell(
                Fmt(LogisticsHoldClauses.StatusCellHeld, compact), StatusCellMaxChars);
        }

        /// <summary>
        /// One compact clause naming the specific blocker, for the Status cell
        /// (the row, not the tooltip). Same total kind+token table as
        /// <see cref="DescribeHold"/> - both token shapes, never throws, never
        /// blank for a real hold, unknown kinds/tokens degrade to
        /// "blocked ({kind})" - but drops the "delivers when ..." guidance
        /// suffixes so the cell stays short; the full clause lives in the
        /// tooltip. Returns null only for kind None.
        /// </summary>
        internal static string CompactHold(
            RouteDispatchEvaluator.EligibilityFailureKind kind,
            string detail,
            double shortfall,
            System.Func<string, string> partTitle = null,
            System.Func<double, string> formatDate = null)
        {
            switch (kind)
            {
                case RouteDispatchEvaluator.EligibilityFailureKind.None:
                    return null;

                case RouteDispatchEvaluator.EligibilityFailureKind.OriginLacksCargo:
                    return CompactOriginLacksCargo(detail, shortfall, partTitle);

                case RouteDispatchEvaluator.EligibilityFailureKind.FundsShort:
                    return LogisticsHoldClauses.CompactFundsShortGeneric;

                case RouteDispatchEvaluator.EligibilityFailureKind.DestinationFull:
                {
                    string resource = StripPrefix(detail, "destination-full-");
                    string onTheWay = TryStripPrefix(resource, RouteDestinationCapacityCheck.OnTheWayTokenPrefix);
                    if (onTheWay != null)
                        return Fmt(LogisticsHoldClauses.CompactShipsOnTheWay, CargoLabel(onTheWay, partTitle));
                    if (resource == RouteDestinationCapacityCheck.AllLeftOutToken)
                        return LogisticsHoldClauses.CompactAllCargoLeftOut;
                    string atNumber = TryStripPrefix(resource, RouteDestinationCapacityCheck.AtNumberTokenPrefix);
                    if (atNumber != null)
                        return Fmt(LogisticsHoldClauses.CompactHasPartNumber, PartLabel(atNumber, partTitle));
                    string storedPart = TryStripPrefix(resource, RouteDestinationCapacityCheck.StoredPartTokenPrefix);
                    if (storedPart != null)
                    {
                        return storedPart.Length == 0
                            ? LogisticsHoldClauses.CompactNoFreeInventorySlot
                            : Fmt(LogisticsHoldClauses.CompactNoSlotForNamedPart, PartLabel(storedPart, partTitle));
                    }
                    return string.IsNullOrEmpty(resource)
                        ? LogisticsHoldClauses.CompactDestinationFull
                        : Fmt(LogisticsHoldClauses.CompactNoRoomForResource, resource);
                }

                case RouteDispatchEvaluator.EligibilityFailureKind.EndpointLost:
                {
                    bool origin = detail != null
                        && detail.StartsWith("origin-", System.StringComparison.Ordinal);
                    if (Logistics.RouteStationOrbitGate.IsStationOffOrbitHold(detail))
                        return StationHoldClause(detail, compact: true);
                    if (Logistics.RouteEndpointChainHold.IsHold(detail))
                        return SavedFlightHoldClause(detail, origin, compact: true, formatDate: formatDate);
                    return origin
                        ? LogisticsHoldClauses.CompactOriginVesselLost
                        : LogisticsHoldClauses.CompactDestinationVesselLost;
                }

                case RouteDispatchEvaluator.EligibilityFailureKind.SourcesStale:
                    return LogisticsHoldClauses.CompactSourceRecordingsUnavailable;

                case RouteDispatchEvaluator.EligibilityFailureKind.WaitingForPartner:
                {
                    string partner = StripPrefix(detail, "partner:");
                    return string.IsNullOrEmpty(partner)
                        ? LogisticsHoldClauses.CompactWaitingForLinkedRoute
                        : Fmt(LogisticsHoldClauses.CompactWaitingForNamedRoute, partner);
                }

                default:
                    return Fmt(LogisticsHoldClauses.CompactBlockedUnknownKind, kind);
            }
        }

        // Compact variant of DescribeOriginLacksCargo: same token family, same
        // strip-the-legacy-wrapper-first order, same shortfall > 0.0 conditional,
        // short phrasing.
        private static string CompactOriginLacksCargo(
            string detail, double shortfall, System.Func<string, string> partTitle)
        {
            string token = StripPrefix(detail, "origin-lacks-");
            if (token != null
                && token.StartsWith("pickup-source-unresolved:", System.StringComparison.Ordinal))
            {
                return LogisticsHoldClauses.CompactPickupSourceVesselLost;
            }
            if (token != null
                && token.StartsWith("source-reserved:", System.StringComparison.Ordinal))
            {
                // "source-reserved:<pid>:<name>:<resource>:<reservingRouteName>"
                string body = token.Substring("source-reserved:".Length);
                string[] parts = body.Split(new[] { ':' }, 4);
                if (parts.Length < 4)
                    return LogisticsHoldClauses.CompactCargoReservedByAnotherRoute;
                string resource = parts[2];
                string routeName = parts[3];
                if (string.IsNullOrEmpty(routeName))
                {
                    return string.IsNullOrEmpty(resource)
                        ? LogisticsHoldClauses.CompactCargoReservedByAnotherRoute
                        : Fmt(LogisticsHoldClauses.CompactResourceReservedByAnotherRoute, resource);
                }
                return string.IsNullOrEmpty(resource)
                    ? Fmt(LogisticsHoldClauses.CompactCargoReservedByNamedRoute, routeName)
                    : Fmt(LogisticsHoldClauses.CompactResourceReservedByNamedRoute, resource, routeName);
            }
            if (RouteKeptCargo.IsToken(token))
                return DescribeKeptLoad(token, partTitle, compact: true);
            if (token != null
                && token.StartsWith("source:", System.StringComparison.Ordinal))
            {
                // "source:<pid>:<name>:<short...>" - same 3-way split as
                // DescribePickupSourceShort so an "inventory:<hash>" short
                // keeps its colon in the tail.
                string body = token.Substring("source:".Length);
                string[] parts = body.Split(new[] { ':' }, 3);
                if (parts.Length < 3)
                    return LogisticsHoldClauses.CompactPickupSourceShortOfCargo;
                string name = string.IsNullOrEmpty(parts[1]) ? "pickup source" : parts[1];
                string shortToken = parts[2];
                string sourceInventoryName = TryStripPrefix(shortToken, "inventory:");
                if (sourceInventoryName != null)
                {
                    return sourceInventoryName.Length == 0 || IsOpaqueInventoryTail(sourceInventoryName)
                        ? Fmt(LogisticsHoldClauses.CompactNamedSourceMissingStoredPart, name)
                        : Fmt(LogisticsHoldClauses.CompactNamedSourceMissingNamedPart,
                            name, PartLabel(sourceInventoryName, partTitle));
                }
                if (string.IsNullOrEmpty(shortToken))
                    return Fmt(LogisticsHoldClauses.CompactNamedSourceShortOfCargo, name);
                return shortfall > 0.0
                    ? Fmt(LogisticsHoldClauses.CompactNamedSourceShortOfResource,
                        name, FormatShortfallAmount(shortfall), shortToken)
                    : Fmt(LogisticsHoldClauses.CompactNamedSourceOutOfResource, name, shortToken);
            }
            string stateName = TryStripPrefix(token, "inventory-state:");
            if (stateName != null)
            {
                return stateName.Length == 0
                    ? LogisticsHoldClauses.CompactOriginStoredPartStateDiffers
                    : Fmt(LogisticsHoldClauses.CompactOriginNamedStoredPartStateDiffers,
                        PartLabel(stateName, partTitle));
            }
            string inventoryName = TryStripPrefix(token, "inventory:");
            if (inventoryName != null)
            {
                return inventoryName.Length == 0 || IsOpaqueInventoryTail(inventoryName)
                    ? LogisticsHoldClauses.CompactOriginMissingStoredPart
                    : Fmt(LogisticsHoldClauses.CompactOriginMissingNamedStoredPart,
                        PartLabel(inventoryName, partTitle));
            }
            if (token != null
                && token.StartsWith("origin-unresolved:", System.StringComparison.Ordinal))
            {
                return LogisticsHoldClauses.CompactOriginVesselLost;
            }
            if (string.IsNullOrEmpty(token))
                return LogisticsHoldClauses.CompactOriginShortOfCargo;
            return shortfall > 0.0
                ? Fmt(LogisticsHoldClauses.CompactOriginShortOfResource,
                    FormatShortfallAmount(shortfall), token)
                : Fmt(LogisticsHoldClauses.CompactOriginOutOfResource, token);
        }

        /// <summary>
        /// The station hold's clause (looped station dock, owner request 2026-12-12: say what
        /// changed, so the player learns that moving the station stopped the route): the cause
        /// the detail carries (<see cref="Logistics.RouteStationOrbitGate.TryParseStationCause"/>),
        /// long or compact, for the route's origin station
        /// (<see cref="Logistics.RouteStationOrbitGate.IsOriginStationHold"/>) or a stop station;
        /// the generic off-orbit clause when the cause does not parse.
        /// </summary>
        private static string StationHoldClause(string detail, bool compact)
        {
            bool origin = Logistics.RouteStationOrbitGate.IsOriginStationHold(detail);
            if (!Logistics.RouteStationOrbitGate.TryParseStationCause(detail, out StationOrbitClass cls, out bool bySpeed))
                return origin
                    ? (compact ? LogisticsHoldClauses.CompactOriginStationOffOrbit : LogisticsHoldClauses.OriginStationOffOrbit)
                    : (compact ? LogisticsHoldClauses.CompactDestinationStationOffOrbit : LogisticsHoldClauses.DestinationStationOffOrbit);
            switch (cls)
            {
                case StationOrbitClass.Gone:
                    return origin
                        ? (compact ? LogisticsHoldClauses.CompactOriginStationGone : LogisticsHoldClauses.OriginStationGone)
                        : (compact ? LogisticsHoldClauses.CompactDestinationStationGone : LogisticsHoldClauses.DestinationStationGone);
                case StationOrbitClass.LeftItsPlace:
                    return origin
                        ? (compact ? LogisticsHoldClauses.CompactOriginBaseMoved : LogisticsHoldClauses.OriginBaseMoved)
                        : (compact ? LogisticsHoldClauses.CompactDestinationBaseMoved : LogisticsHoldClauses.DestinationBaseMoved);
                case StationOrbitClass.NotAnOrbit:
                    return origin
                        ? (compact ? LogisticsHoldClauses.CompactOriginStationNotInStableOrbit
                            : LogisticsHoldClauses.OriginStationNotInStableOrbit)
                        : (compact ? LogisticsHoldClauses.CompactDestinationStationNotInStableOrbit
                            : LogisticsHoldClauses.DestinationStationNotInStableOrbit);
                case StationOrbitClass.OtherBody:
                    return origin
                        ? (compact ? LogisticsHoldClauses.CompactOriginStationOrbitsOtherBody
                            : LogisticsHoldClauses.OriginStationOrbitsOtherBody)
                        : (compact ? LogisticsHoldClauses.CompactDestinationStationOrbitsOtherBody
                            : LogisticsHoldClauses.DestinationStationOrbitsOtherBody);
                default:
                    if (bySpeed)
                        return origin
                            ? (compact ? LogisticsHoldClauses.CompactOriginStationAtDifferentSpeed
                                : LogisticsHoldClauses.OriginStationAtDifferentSpeed)
                            : (compact ? LogisticsHoldClauses.CompactDestinationStationAtDifferentSpeed
                                : LogisticsHoldClauses.DestinationStationAtDifferentSpeed);
                    return origin
                        ? (compact ? LogisticsHoldClauses.CompactOriginStationMoved : LogisticsHoldClauses.OriginStationMovedOffOrbit)
                        : (compact ? LogisticsHoldClauses.CompactDestinationStationMoved : LogisticsHoldClauses.DestinationStationMovedOffOrbit);
            }
        }

        /// <summary>
        /// The advice tails a long-form clause carries for the LIVE route ("- delivers
        /// when ...", "- use Re-scan ...", "- it may have moved ...", "- deliveries
        /// resume when ...", "- the route resumes when ...", "- the route cannot deliver ..."). A Route History
        /// row is past fact, so <see cref="DescribeHoldForHistory"/> cuts the clause at
        /// the first of these.
        /// </summary>
        private static readonly string[] HistoryAdviceMarkers =
        {
            " - delivers when ",
            " - use Re-scan ",
            " - each run looks again ",
            " - create the route again ",
            " - it may have moved,",
            " - deliveries resume when ",
            " - the route resumes when ",
            " - the route cannot deliver ",
        };

        /// <summary>
        /// The hold sentence a Route History row shows: <see cref="DescribeHold"/>
        /// (stored parts named by <paramref name="partTitle"/>) with the live-route
        /// advice tail removed, e.g. "origin is short 108.8 LiquidFuel" or "destination
        /// has no room for LiquidFuel". Null only for kind None.
        /// </summary>
        internal static string DescribeHoldForHistory(
            RouteDispatchEvaluator.EligibilityFailureKind kind,
            string detail,
            double shortfall,
            System.Func<string, string> partTitle,
            System.Func<double, string> formatDate = null)
        {
            string text = DescribeHold(kind, detail, shortfall, partTitle, formatDate);
            if (string.IsNullOrEmpty(text))
                return null;
            int cut = -1;
            for (int i = 0; i < HistoryAdviceMarkers.Length; i++)
            {
                int at = text.IndexOf(HistoryAdviceMarkers[i], System.StringComparison.Ordinal);
                if (at > 0 && (cut < 0 || at < cut))
                    cut = at;
            }
            return cut > 0 ? text.Substring(0, cut) : text;
        }

        /// <summary>
        /// A Route History held row: "Held: {sentence}" from
        /// <see cref="DescribeHoldForHistory"/>, or plain "Held" when the row's kind did
        /// not read back (an unknown kind from a newer build).
        /// </summary>
        internal static string FormatHistoryHeldRow(string sentence)
        {
            return string.IsNullOrEmpty(sentence)
                ? LogisticsHoldClauses.HistoryHeldRowBare
                : Fmt(LogisticsHoldClauses.HistoryHeldRow, sentence);
        }

        // A destination token's cargo: a resource name, or a stored part's label.
        private static string CargoLabel(string token, System.Func<string, string> partTitle)
        {
            string storedPart = TryStripPrefix(token, RouteDestinationCapacityCheck.StoredPartTokenPrefix);
            if (storedPart != null)
                return PartLabel(storedPart, partTitle);
            return string.IsNullOrEmpty(token) ? "cargo" : token;
        }

        // A stored part's player-facing label: its title when the resolver knows one,
        // else the name the token carried.
        private static string PartLabel(string partName, System.Func<string, string> partTitle)
        {
            if (partTitle == null || string.IsNullOrEmpty(partName))
                return partName;
            string title = partTitle(partName);
            return string.IsNullOrEmpty(title) ? partName : title;
        }

        /// <summary>
        /// One-decimal InvariantCulture rendering of a resource shortfall for the
        /// player-facing hold text. Invariant because the xUnit host runs under the
        /// OS culture and these strings are asserted directly; one decimal because
        /// the raw double is a float-accumulated tank total
        /// (108.79999999999706 reads as "108.8").
        /// </summary>
        internal static string FormatShortfallAmount(double shortfall)
        {
            return shortfall.ToString("F1", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Plain-ASCII hard truncation for the Status cell: text at or under
        /// <paramref name="maxChars"/> passes through unchanged; longer text is
        /// cut to <c>maxChars - 3</c> plus "...". Null/empty passes through.
        /// </summary>
        internal static string TruncateForCell(string text, int maxChars)
        {
            if (string.IsNullOrEmpty(text) || maxChars <= 3 || text.Length <= maxChars)
                return text;
            return text.Substring(0, maxChars - 3) + "...";
        }

        /// <summary>
        /// The long clause of a lost end: what brings it back, or what to do. On the ground a run
        /// that comes due looks again within the re-match radius; in orbit nothing takes its place
        /// (<see cref="Logistics.RouteEndpointResolver.NoSurfaceFallbackReason"/>). Re-scan is
        /// named only for a route the loss stopped, the one whose detail block draws the button.
        /// </summary>
        private static string LostEndClause(string detail, bool origin)
        {
            if (detail != null && detail.EndsWith(
                    Logistics.RouteEndpointResolver.NoSurfaceFallbackReason, System.StringComparison.Ordinal))
                return origin ? LogisticsHoldClauses.OriginLostInOrbit : LogisticsHoldClauses.DestinationLostInOrbit;
            if (detail != null && detail.StartsWith(
                    RouteOrchestrator.LostAtDeliveryPrefix, System.StringComparison.Ordinal))
                return LogisticsHoldClauses.DestinationVesselNotFound;
            return Fmt(
                origin ? LogisticsHoldClauses.OriginLostOnGround : LogisticsHoldClauses.DestinationLostOnGround,
                RouteOrchestrator.SurfaceProximityRadiusMeters.ToString("F0", CultureInfo.InvariantCulture));
        }

        /// <summary>
        /// The clause of an end held back for a saved flight
        /// (<see cref="Logistics.RouteEndpointChainHold"/>), long or compact, with the date it is
        /// back when the detail names one.
        /// </summary>
        private static string SavedFlightHoldClause(
            string detail, bool origin, bool compact, System.Func<double, string> formatDate)
        {
            if (!Logistics.RouteEndpointChainHold.TryParseUntil(detail, out double untilUT))
                return origin
                    ? (compact ? LogisticsHoldClauses.CompactOriginHeld : LogisticsHoldClauses.OriginHeld)
                    : (compact ? LogisticsHoldClauses.CompactDestinationHeld : LogisticsHoldClauses.DestinationHeld);
            string date = ReservationExplanation.FormatDate(
                untilUT, formatDate ?? ReservationExplanation.DefaultDateFormatter);
            return Fmt(origin
                ? (compact ? LogisticsHoldClauses.CompactOriginHeldUntil : LogisticsHoldClauses.OriginHeldUntil)
                : (compact ? LogisticsHoldClauses.CompactDestinationHeldUntil : LogisticsHoldClauses.DestinationHeldUntil),
                date);
        }

        // Total fallback row: readable, never blank, never throws - new tokens
        // or future kinds degrade here instead of rendering nothing.
        private static string Fallback(
            RouteDispatchEvaluator.EligibilityFailureKind kind, string detail)
        {
            return Fmt(LogisticsHoldClauses.BlockedUnknownKind,
                kind, string.IsNullOrEmpty(detail) ? "<none>" : detail);
        }

        /// <summary>
        /// The one substitution site for every clause in
        /// <see cref="LogisticsHoldClauses"/>. InvariantCulture because a clause
        /// can carry a numeric hole (the already-invariant
        /// <see cref="FormatShortfallAmount"/> string) and the xUnit host runs
        /// under the OS culture.
        /// </summary>
        private static string Fmt(string clause, params object[] args)
        {
            return string.Format(CultureInfo.InvariantCulture, clause, args);
        }

        private static string StripPrefix(string token, string prefix)
        {
            if (string.IsNullOrEmpty(token))
                return token;
            return token.StartsWith(prefix, System.StringComparison.Ordinal)
                ? token.Substring(prefix.Length)
                : token;
        }

        // Prefix-DETECTING sibling of StripPrefix: null when the token does not
        // carry the prefix (so callers can branch on the family), the stripped
        // tail (possibly empty) when it does.
        private static string TryStripPrefix(string token, string prefix)
        {
            if (string.IsNullOrEmpty(token))
                return null;
            return token.StartsWith(prefix, System.StringComparison.Ordinal)
                ? token.Substring(prefix.Length)
                : null;
        }

        /// <summary>
        /// True when <paramref name="value"/> is shaped like a canonical
        /// inventory payload kind key (64 lowercase-hex chars, the SHA256
        /// form <c>VesselSnapshotOps.ComputeInventoryPayloadKindKey</c> emits).
        /// Pre-legibility persisted holds carry the raw hash in their
        /// <c>inventory:</c> token; rendering a hash as a "part name" would be
        /// worse than the generic text, so the describe paths fall back on it.
        /// </summary>
        internal static bool LooksLikeIdentityHash(string value)
        {
            if (value == null || value.Length != 64)
                return false;
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                bool hex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f');
                if (!hex)
                    return false;
            }
            return true;
        }

        /// <summary>
        /// True when an <c>inventory:</c> token tail is NOT a part name and
        /// must render the generic category text instead of being quoted as
        /// one: a canonical identity hash (pre-legibility persisted holds) or
        /// an internal gate marker (<c>null-stored-counter</c>, the defensive
        /// null-reader branch of <c>RouteOriginCargoCheck.HasRequiredInventory</c>).
        /// Quoting either as a "part name" would show the player an internal
        /// code - the exact failure the legible tokens exist to remove.
        /// </summary>
        internal static bool IsOpaqueInventoryTail(string tail)
        {
            return LooksLikeIdentityHash(tail)
                || string.Equals(tail, "null-stored-counter", System.StringComparison.Ordinal);
        }

        /// <summary>
        /// The detail-panel line for a partial delivery
        /// (<c>Route.LastPartialDeliverySummary</c>): "Last delivery on Y1, D05, 22:40 was
        /// partial: {summary}." - the last run brought less than its recorded cargo, because the
        /// station had no room for the rest or its source ran short. Same date contract as
        /// <see cref="FormatHoldDetailLine"/>. Returns null when no summary is recorded.
        /// </summary>
        internal static string FormatPartialDeliveryLine(
            string summary, double partialUT, System.Func<double, string> formatDate)
        {
            if (string.IsNullOrEmpty(summary))
                return null;
            string body = TrimFinalStop(summary);
            if (partialUT < 0.0 || double.IsNaN(partialUT) || double.IsInfinity(partialUT))
                return Fmt(LogisticsHoldClauses.PartialDeliveryLine, body);
            return Fmt(LogisticsHoldClauses.PartialDeliveryLineOnDate, body,
                ReservationExplanation.FormatDate(partialUT, formatDate));
        }
    }
}
