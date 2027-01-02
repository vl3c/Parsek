using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// Every player-facing HOLD clause the Logistics window can render, as
    /// named composite format strings. One constant per rendered sentence;
    /// <see cref="LogisticsHoldPresentation"/> holds the branching that picks
    /// one and supplies its arguments, and nothing else in the program writes
    /// a hold sentence.
    ///
    /// Three groups, in the order they appear here:
    /// LONG FORM - the detail panel's blocked line and the Status-cell tooltip
    /// (<see cref="LogisticsHoldPresentation.DescribeHold"/>), which carry the
    /// "delivers when ..." guidance; COMPACT FORM - the Status cell itself
    /// (<see cref="LogisticsHoldPresentation.CompactHold"/>), which drops the
    /// guidance so the 240 px cell stays about two wrapped lines; FRAMES - the
    /// lines a clause is rendered INSIDE.
    ///
    /// NOT here, deliberately: the argument VALUES a clause substitutes when
    /// the token cannot name a thing ("a pickup source", "pickup source",
    /// "&lt;none&gt;"). Those are fallback nouns dropped into a
    /// hole, not sentences the vocabulary needs to claim; the sentence around
    /// them is what a catalogue state has to be able to produce. An unnamed
    /// reserving route is NOT such a hole: it has its own unquoted clauses,
    /// because a quoted fallback read as a route named "another route".
    ///
    /// Extracted with NO behavior change (the clause text, argument order,
    /// spacing, punctuation and number formatting are byte-identical to what
    /// shipped) so the GUI state gallery's completeness guard can enumerate the
    /// vocabulary instead of scraping literals - see
    /// <c>docs/dev/design-gui-state-gallery.md</c> section 11.
    /// </summary>
    internal static class LogisticsHoldClauses
    {
        // ==================================================================
        // LONG FORM - detail panel + status-cell tooltip (DescribeHold)
        // ==================================================================

        /// <summary>A FundsShort hold kept by an old save. Supply routes carry no money any
        /// more (todo LOGISTICS-WITHOUT-MONEY), so this only renders that past hold.</summary>
        internal const string FundsShortGeneric =
            "not enough funds at KSC for this run";

        /// <summary>DestinationFull, inventory-slot shortfall whose stored part cannot be named.</summary>
        internal const string DestinationNoInventorySlot =
            "destination has no free inventory slot for a stored part"
            + " - delivers when it has room";

        /// <summary>DestinationFull, inventory-slot shortfall naming the stored part.</summary>
        internal const string DestinationNoInventorySlotForNamedPart =
            "destination has no free inventory slot for stored part '{0}'"
            + " - delivers when it has room";

        /// <summary>DestinationFull with no resource named in the token.</summary>
        internal const string DestinationNoRoomForDelivery =
            "destination has no room for the delivery"
            + " - delivers when it has room";

        /// <summary>DestinationFull naming the resource the destination cannot take.</summary>
        internal const string DestinationNoRoomForResource =
            "destination has no room for {0}"
            + " - delivers when it has room";

        /// <summary>DestinationFull whose only room is in a closed tank, which a route leaves
        /// alone: the resource and the tank ({1}, <see cref="ClosedTankName"/>).</summary>
        internal const string DestinationRoomInClosedTank =
            "destination's room for {0} is in a closed tank{1}"
            + " - delivers when you open it";

        /// <summary>DestinationFull at a launch: the station has room for the cargo now, and ships that
        /// left earlier will fill it.</summary>
        internal const string DestinationFilledByShipsOnTheWay =
            "ships on the way will fill the destination's room for {0}"
            + " - delivers when there is more";

        /// <summary>DestinationFull, a stored part whose type already fills the player's number of
        /// inventory slots there (the route's cargo settings).</summary>
        internal const string DestinationHasPartNumber =
            "destination already has its set number of '{0}'"
            + " - delivers when some are used, or raise its Slots";

        /// <summary>DestinationFull, every recorded item left out by the player.</summary>
        internal const string AllCargoLeftOut =
            "all of this route's cargo is left out"
            + " - delivers when you tick an item again";

        /// <summary>EndpointLost on an "origin-*" token, an origin on the ground: every run looks
        /// again within the radius ({0}, metres).</summary>
        internal const string OriginLostOnGround =
            "origin vessel could not be found"
            + " - each run looks again within {0} m of its place; delete this route if it is gone for good";

        /// <summary>EndpointLost on an "origin-*" token, an origin in orbit, where nothing takes
        /// its place.</summary>
        internal const string OriginLostInOrbit =
            "origin vessel could not be found"
            + " - create the route again from a new flight";

        /// <summary>EndpointLost on a "stop-N-*" token (a running route), a stop on the ground.
        /// It names no Re-scan: the button is drawn only for a stopped route.</summary>
        internal const string DestinationLostOnGround =
            "destination vessel could not be found"
            + " - each run looks again within {0} m of its place; delete this route if it is gone for good";

        /// <summary>EndpointLost on any destination token, a stop in orbit.</summary>
        internal const string DestinationLostInOrbit =
            "destination vessel could not be found"
            + " - create the route again from a new flight";

        /// <summary>EndpointLost recorded inside a delivery ("endpoint-destroyed-at-delivery:*"):
        /// the route stopped and its detail block draws Re-scan.</summary>
        internal const string DestinationVesselNotFound =
            "destination vessel could not be found - use Re-scan to find it, or delete this route";

        /// <summary>EndpointLost because the destination is held back for a saved flight (the
        /// resolver's <c>endpoint-chain-ghosted:&lt;UT&gt;</c> hold), naming when it is back.</summary>
        internal const string DestinationHeldUntil =
            "destination is used by a later flight until {0}"
            + " - deliveries resume when it is back";

        /// <summary>The same hold with no date to name: the return is due, or an older save's
        /// row.</summary>
        internal const string DestinationHeld =
            "destination is used by a later flight"
            + " - deliveries resume when it is back";

        /// <summary>The saved-flight hold on an "origin-*" token, naming when the origin is back.</summary>
        internal const string OriginHeldUntil =
            "origin vessel is used by a later flight until {0}"
            + " - the route resumes when it is back";

        /// <summary>The saved-flight hold on an "origin-*" token with no date to name.</summary>
        internal const string OriginHeld =
            "origin vessel is used by a later flight"
            + " - the route resumes when it is back";

        /// <summary>EndpointLost because the destination station no longer passes the meeting
        /// point the route's flight recorded (looped station dock, the
        /// <c>endpoint-station-off-orbit</c> hold) for a cause the detail does not name (an
        /// older or newer build's word): it comes back by itself.</summary>
        internal const string DestinationStationOffOrbit =
            "destination station is no longer on the orbit this route was recorded to"
            + " - deliveries resume when it is back";

        /// <summary>How far off a moved station or base is, inside its hold clause:
        /// <see cref="StationLoopReading.HowFarOff"/>.</summary>
        internal const string HowFarOff = " ({0})";

        /// <summary>The station hold, Moved past the distance limit: the station's orbit was
        /// changed.</summary>
        internal const string DestinationStationMovedOffOrbit =
            "destination station was moved off the orbit this route was recorded to"
            + " - deliveries resume when it is back on it";

        /// <summary>The station hold, Moved by the speed check alone: its path still passes
        /// the docking point, at a different speed.</summary>
        internal const string DestinationStationAtDifferentSpeed =
            "destination station now passes the docking point at a different speed"
            + " - deliveries resume when it is back on its recorded orbit";

        /// <summary>The station hold, OtherBody.</summary>
        internal const string DestinationStationOrbitsOtherBody =
            "destination station now orbits another body"
            + " - deliveries resume when it is back on its recorded orbit";

        /// <summary>The station hold, NotAnOrbit (landed, or an orbit in the air).</summary>
        internal const string DestinationStationNotInStableOrbit =
            "destination station is no longer in a stable orbit"
            + " - deliveries resume when it is back on its recorded orbit";

        /// <summary>The station hold, Gone: no live vessel is the station.</summary>
        internal const string DestinationStationGone =
            "destination station is gone - the route cannot deliver without it";

        /// <summary>A stop's base on the ground stands more than 100 m from its place.</summary>
        internal const string DestinationBaseMoved =
            "destination base was moved away from its place on this route"
            + " - deliveries resume when it is back within 100 m of it";

        /// <summary>The same for the base the route starts at.</summary>
        internal const string OriginBaseMoved =
            "origin base was moved away from its place on this route"
            + " - deliveries resume when it is back within 100 m of it";

        /// <summary>EndpointLost because the station the route starts docked at is no longer on
        /// the orbit it was on at the recorded undock (the origin station hold,
        /// <c>origin-endpoint-station-off-orbit</c>) for a cause the detail does not name: it
        /// comes back by itself.</summary>
        internal const string OriginStationOffOrbit =
            "origin station is no longer on the orbit this route was recorded to"
            + " - deliveries resume when it is back";

        /// <summary>The origin station hold, Moved past the distance limit.</summary>
        internal const string OriginStationMovedOffOrbit =
            "origin station was moved off the orbit this route was recorded to"
            + " - deliveries resume when it is back on it";

        /// <summary>The origin station hold, Moved by the speed check alone: its path still
        /// passes the undocking point, at a different speed.</summary>
        internal const string OriginStationAtDifferentSpeed =
            "origin station now passes the undocking point at a different speed"
            + " - deliveries resume when it is back on its recorded orbit";

        /// <summary>The origin station hold, OtherBody.</summary>
        internal const string OriginStationOrbitsOtherBody =
            "origin station now orbits another body"
            + " - deliveries resume when it is back on its recorded orbit";

        /// <summary>The origin station hold, NotAnOrbit (landed, or an orbit in the air).</summary>
        internal const string OriginStationNotInStableOrbit =
            "origin station is no longer in a stable orbit"
            + " - deliveries resume when it is back on its recorded orbit";

        /// <summary>The origin station hold, Gone: no live vessel is the station.</summary>
        internal const string OriginStationGone =
            "origin station is gone - the route cannot deliver without it";

        /// <summary>SourcesStale: the flights the route copies did not resolve this run.</summary>
        internal const string SourceRecordingsUnavailable =
            "a flight this route copies is unavailable right now";

        /// <summary>WaitingForPartner with no partner name in the token.</summary>
        internal const string WaitingForLinkedRoute =
            "waiting for the linked route to complete its run";

        /// <summary>WaitingForPartner naming the linked round-trip route.</summary>
        internal const string WaitingForNamedLinkedRoute =
            "waiting for the linked route '{0}' to complete its run";

        /// <summary>Total fallback: an unknown failure kind, or a token no arm recognized.</summary>
        internal const string BlockedUnknownKind =
            "route is blocked ({0}: {1})";

        /// <summary>OriginLacksCargo, "pickup-source-unresolved:*": the source vessel is gone.
        /// The raw token stays in the log (the route's "hold recorded" line), not on screen.</summary>
        internal const string PickupSourceNotFound =
            "a pickup source vessel could not be found - it may have moved,"
            + " been recovered, or been destroyed";

        /// <summary>OriginLacksCargo, "inventory-state:" with no part name.</summary>
        internal const string OriginStoredPartStateChanged =
            "a stored part at the origin does not match the recorded cargo"
            + " - its charge, fuel, or contents changed";

        /// <summary>OriginLacksCargo, "inventory-state:&lt;partName&gt;".</summary>
        internal const string OriginNamedStoredPartStateChanged =
            "stored part '{0}' at the origin does not match the recorded cargo"
            + " - its charge, fuel, or contents changed";

        /// <summary>OriginLacksCargo, "inventory:" with an empty or opaque tail (hash / gate marker).</summary>
        internal const string OriginMissingStoredPart =
            "origin is missing a required stored part - delivers when the origin holds it";

        /// <summary>OriginLacksCargo, "inventory:&lt;partName&gt;".</summary>
        internal const string OriginMissingNamedStoredPart =
            "origin is missing stored part '{0}' - delivers when the origin holds it";

        /// <summary>OriginLacksCargo, "origin-unresolved:*". The raw token stays in the log
        /// (the route's "hold recorded" line), not on screen.</summary>
        internal const string OriginVesselGone =
            "origin vessel could not be found - it may have moved,"
            + " been recovered, or been destroyed";

        /// <summary>OriginLacksCargo, resource short by a measured amount.</summary>
        internal const string OriginShortOfResource =
            "origin is short {0} {1} - delivers when the origin has enough";

        /// <summary>OriginLacksCargo, resource short with no measured amount.</summary>
        internal const string OriginOutOfResource =
            "origin is out of {0} - delivers when the origin has enough";

        /// <summary>OriginLacksCargo, a resource the origin holds in a closed tank, which a route
        /// leaves alone: the resource and the tank ({1}, <see cref="ClosedTankName"/>).</summary>
        internal const string OriginResourceInClosedTank =
            "origin's {0} is in a closed tank{1} - delivers when you open it";

        /// <summary>The same for a per-pickup source: its name, the resource and the tank.</summary>
        internal const string NamedSourceResourceInClosedTank =
            "{0}'s {1} is in a closed tank{2} - delivers when you open it";

        /// <summary>The tank inside a closed-tank clause: its part title.</summary>
        internal const string ClosedTankName = " ('{0}')";

        /// <summary>The same with more closed tanks beside it.</summary>
        internal const string ClosedTankNameAndOthers = " ('{0}' and {1} more)";

        /// <summary>OriginLacksCargo, "source:*" whose shape did not parse into pid / name / short.</summary>
        internal const string PickupSourceMissingCargo =
            "a pickup source is missing required cargo"
            + " - delivers when the source has enough";

        /// <summary>Per-pickup-source inventory short with an empty or opaque part tail.</summary>
        internal const string NamedSourceMissingStoredPart =
            "{0} is missing a required stored part - delivers when it holds it";

        /// <summary>Per-pickup-source inventory short naming the part.</summary>
        internal const string NamedSourceMissingNamedStoredPart =
            "{0} is missing stored part '{1}' - delivers when it holds it";

        /// <summary>Per-pickup-source short whose token named no resource.</summary>
        internal const string NamedSourceMissingCargo =
            "{0} is missing required cargo - delivers when it has enough";

        /// <summary>Per-pickup-source resource short by a measured amount.</summary>
        internal const string NamedSourceShortOfResource =
            "{0} is short {1} {2} - delivers when it has enough";

        /// <summary>Per-pickup-source resource short with no measured amount.</summary>
        internal const string NamedSourceOutOfResource =
            "{0} is out of {1} - delivers when it has enough";

        /// <summary>Escrow hold, "source-reserved:*" whose shape did not parse into four fields.</summary>
        internal const string ReservedPickupSourceCargo =
            "a pickup source has cargo reserved by another route"
            + " - delivers when the reservation clears";

        /// <summary>Escrow hold naming the source and the reserving route, but no resource.</summary>
        internal const string NamedSourceCargoReserved =
            "{0} has cargo reserved by route '{1}' - delivers when the reservation clears";

        /// <summary>Escrow hold naming the source, the reserved resource and the reserving route.</summary>
        internal const string NamedSourceResourceReserved =
            "{0} has {1} reserved by route '{2}' - delivers when the reservation clears";

        /// <summary>OriginLacksCargo on a "source-kept:*" token: the depot ({0}) has the cargo and keeps a
        /// load ({1}) for a route with a higher priority ({2}).</summary>
        internal const string DepotKeepsLoadForRoute =
            "{0} keeps one load of {1} for '{2}', the more important route"
            + " - delivers when it holds more than that";

        /// <summary>Escrow hold naming the source but no resource, the reserving route unnamed.</summary>
        internal const string NamedSourceCargoReservedByAnotherRoute =
            "{0} has cargo reserved by another route - delivers when the reservation clears";

        /// <summary>Escrow hold naming the source and the resource, the reserving route unnamed.</summary>
        internal const string NamedSourceResourceReservedByAnotherRoute =
            "{0} has {1} reserved by another route - delivers when the reservation clears";

        // ==================================================================
        // COMPACT FORM - the Status cell (CompactHold). Same kind+token table
        // as the long form, guidance suffixes dropped.
        // ==================================================================

        /// <summary>Compact form of an old save's FundsShort hold.</summary>
        internal const string CompactFundsShortGeneric = "insufficient funds";

        /// <summary>Compact DestinationFull inventory-slot short, part unnamed.</summary>
        internal const string CompactNoFreeInventorySlot = "no free inventory slot";

        /// <summary>Compact DestinationFull inventory-slot short, part named.</summary>
        internal const string CompactNoSlotForNamedPart = "no slot for '{0}'";

        /// <summary>Compact DestinationFull with no resource named.</summary>
        internal const string CompactDestinationFull = "destination full";

        /// <summary>Compact DestinationFull naming the resource.</summary>
        internal const string CompactNoRoomForResource = "no room for {0}";

        /// <summary>Compact form of <see cref="DestinationRoomInClosedTank"/>.</summary>
        internal const string CompactDestinationTankClosed = "{0} tank is closed";

        /// <summary>Compact form of <see cref="DestinationFilledByShipsOnTheWay"/>.</summary>
        internal const string CompactShipsOnTheWay = "{0} on the way";

        /// <summary>Compact form of <see cref="DestinationHasPartNumber"/>.</summary>
        internal const string CompactHasPartNumber = "has its number of '{0}'";

        /// <summary>Compact form of <see cref="AllCargoLeftOut"/>.</summary>
        internal const string CompactAllCargoLeftOut = "all cargo left out";

        /// <summary>
        /// Compact "the origin vessel is gone". TWO arms render it: EndpointLost
        /// on an "origin-*" token, and OriginLacksCargo on "origin-unresolved:*"
        /// (whose long form keeps the raw token, which the cell has no room for).
        /// </summary>
        internal const string CompactOriginVesselLost = "origin vessel lost";

        /// <summary>Compact EndpointLost on a destination token.</summary>
        internal const string CompactDestinationVesselLost = "destination vessel lost";

        /// <summary>Compact saved-flight hold on a destination token, naming when it is back.</summary>
        internal const string CompactDestinationHeldUntil = "destination back on {0}";

        /// <summary>Compact saved-flight hold on a destination token, no date to name.</summary>
        internal const string CompactDestinationHeld = "destination used by a later flight";

        /// <summary>Compact saved-flight hold on an "origin-*" token, naming when it is back.</summary>
        internal const string CompactOriginHeldUntil = "origin back on {0}";

        /// <summary>Compact saved-flight hold on an "origin-*" token, no date to name.</summary>
        internal const string CompactOriginHeld = "origin used by a later flight";

        /// <summary>Compact hold of a stop's base that left its place.</summary>
        internal const string CompactDestinationBaseMoved = "base moved from its place";

        /// <summary>Compact hold of the start base that left its place.</summary>
        internal const string CompactOriginBaseMoved = "origin moved from its place";

        /// <summary>Compact station-off-orbit hold on a destination token (cause not named).</summary>
        internal const string CompactDestinationStationOffOrbit = "station off its recorded orbit";

        /// <summary>Compact station hold, Moved past the distance limit.</summary>
        internal const string CompactDestinationStationMoved = "station moved off its orbit";

        /// <summary>Compact station hold, Moved by the speed check alone.</summary>
        internal const string CompactDestinationStationAtDifferentSpeed = "station at a different speed";

        /// <summary>Compact station hold, OtherBody.</summary>
        internal const string CompactDestinationStationOrbitsOtherBody = "station orbits another body";

        /// <summary>Compact station hold, NotAnOrbit.</summary>
        internal const string CompactDestinationStationNotInStableOrbit = "station not in a stable orbit";

        /// <summary>Compact station hold, Gone.</summary>
        internal const string CompactDestinationStationGone = "station gone";

        /// <summary>Compact origin station hold (cause not named).</summary>
        internal const string CompactOriginStationOffOrbit = "origin off its recorded orbit";

        /// <summary>Compact origin station hold, Moved past the distance limit.</summary>
        internal const string CompactOriginStationMoved = "origin moved off its orbit";

        /// <summary>Compact origin station hold, Moved by the speed check alone.</summary>
        internal const string CompactOriginStationAtDifferentSpeed = "origin at a different speed";

        /// <summary>Compact origin station hold, OtherBody.</summary>
        internal const string CompactOriginStationOrbitsOtherBody = "origin orbits another body";

        /// <summary>Compact origin station hold, NotAnOrbit.</summary>
        internal const string CompactOriginStationNotInStableOrbit = "origin not in a stable orbit";

        /// <summary>Compact origin station hold, Gone.</summary>
        internal const string CompactOriginStationGone = "origin station gone";

        /// <summary>Compact SourcesStale.</summary>
        internal const string CompactSourceRecordingsUnavailable = "flight unavailable";

        /// <summary>Compact WaitingForPartner with no partner name.</summary>
        internal const string CompactWaitingForLinkedRoute = "waiting for linked route";

        /// <summary>Compact WaitingForPartner naming the linked route.</summary>
        internal const string CompactWaitingForNamedRoute = "waiting for '{0}'";

        /// <summary>Compact total fallback: an unknown failure kind.</summary>
        internal const string CompactBlockedUnknownKind = "blocked ({0})";

        /// <summary>Compact "pickup-source-unresolved:*".</summary>
        internal const string CompactPickupSourceVesselLost = "pickup source vessel lost";

        /// <summary>Compact escrow hold whose token did not parse into four fields.</summary>
        internal const string CompactCargoReservedByAnotherRoute = "cargo reserved by another route";

        /// <summary>Compact escrow hold naming the reserving route but no resource.</summary>
        internal const string CompactCargoReservedByNamedRoute = "cargo reserved by '{0}'";

        /// <summary>Compact escrow hold naming the resource and the reserving route.</summary>
        internal const string CompactResourceReservedByNamedRoute = "{0} reserved by '{1}'";

        /// <summary>Compact escrow hold naming the resource, the reserving route unnamed.</summary>
        internal const string CompactResourceReservedByAnotherRoute = "{0} reserved by another route";

        /// <summary>Compact "source-kept:*": the cargo and the more important route.</summary>
        internal const string CompactLoadKeptForRoute = "{0} kept for '{1}'";

        /// <summary>Compact "source:*" whose shape did not parse.</summary>
        internal const string CompactPickupSourceShortOfCargo = "pickup source short of cargo";

        /// <summary>Compact per-pickup-source inventory short, part unnamed.</summary>
        internal const string CompactNamedSourceMissingStoredPart = "{0} missing a stored part";

        /// <summary>Compact per-pickup-source inventory short, part named.</summary>
        internal const string CompactNamedSourceMissingNamedPart = "{0} missing '{1}'";

        /// <summary>Compact per-pickup-source short whose token named no resource.</summary>
        internal const string CompactNamedSourceShortOfCargo = "{0} short of cargo";

        /// <summary>Compact per-pickup-source resource short by a measured amount.</summary>
        internal const string CompactNamedSourceShortOfResource = "{0} short {1} {2}";

        /// <summary>Compact per-pickup-source resource short with no measured amount.</summary>
        internal const string CompactNamedSourceOutOfResource = "{0} out of {1}";

        /// <summary>Compact form of <see cref="NamedSourceResourceInClosedTank"/>.</summary>
        internal const string CompactNamedSourceTankClosed = "{0}: {1} tank is closed";

        /// <summary>Compact "inventory-state:" with no part name.</summary>
        internal const string CompactOriginStoredPartStateDiffers = "stored part state differs at origin";

        /// <summary>Compact "inventory-state:&lt;partName&gt;".</summary>
        internal const string CompactOriginNamedStoredPartStateDiffers = "'{0}' state differs at origin";

        /// <summary>Compact "inventory:" with an empty or opaque tail.</summary>
        internal const string CompactOriginMissingStoredPart = "origin missing a stored part";

        /// <summary>Compact "inventory:&lt;partName&gt;".</summary>
        internal const string CompactOriginMissingNamedStoredPart = "origin missing '{0}'";

        /// <summary>Compact OriginLacksCargo whose token was empty (no resource to name).</summary>
        internal const string CompactOriginShortOfCargo = "origin short of cargo";

        /// <summary>Compact origin resource short by a measured amount.</summary>
        internal const string CompactOriginShortOfResource = "origin short {0} {1}";

        /// <summary>Compact origin resource short with no measured amount.</summary>
        internal const string CompactOriginOutOfResource = "origin out of {0}";

        /// <summary>Compact form of <see cref="OriginResourceInClosedTank"/>.</summary>
        internal const string CompactOriginTankClosed = "origin's {0} tank is closed";

        // ==================================================================
        // FRAMES - the lines a clause is rendered INSIDE
        // ==================================================================

        /// <summary>Detail-panel held line when the hold's date is unknown.</summary>
        internal const string HoldDetailLine = "Last run held: {0}.";

        /// <summary>
        /// Detail-panel held line with its exact date. The date is <c>Route.LastHoldUT</c>,
        /// the LAST check (it moves forward on every refused run), so the line names the
        /// last held run and never claims when the hold began. A reason held across a long
        /// warp still reads as historical fact, not a live claim.
        /// </summary>
        internal const string HoldDetailLineOnDate = "Last run held on {1}: {0}.";

        /// <summary>Detail-panel line under the hold of a station off its orbit: the orbit the route expects it on
        /// (<see cref="StationLoopReading.ExpectedOrbit"/>).</summary>
        internal const string ExpectedOrbitLine = "Expected orbit of {0}: {1}.";

        /// <summary>The line under that one: the orbit the station is on, read when the row is refreshed.</summary>
        internal const string OrbitNowLine = "Its orbit now: {0}.";

        /// <summary>The same two in the Status hover, which is one line.</summary>
        internal const string HoverExpectedOrbit = " Expected orbit: {0}.";

        /// <summary>See <see cref="HoverExpectedOrbit"/>.</summary>
        internal const string HoverOrbitNow = " Now: {0}.";

        /// <summary>Detail-panel partial-delivery report when its date is unknown.</summary>
        internal const string PartialDeliveryLine = "Last delivery was partial: {0}.";

        /// <summary>Detail-panel partial-delivery report with its exact date.</summary>
        internal const string PartialDeliveryLineOnDate = "Last delivery on {1} was partial: {0}.";

        /// <summary>The Status cell's held marker, wrapped around a compact clause before truncation.</summary>
        internal const string StatusCellHeld = "Held: {0}";

        /// <summary>
        /// A Route History held row, wrapped around the long clause with its live-route
        /// advice removed (<see cref="LogisticsHoldPresentation.DescribeHoldForHistory"/>).
        /// The row's Time column carries the date, so the frame carries none.
        /// </summary>
        internal const string HistoryHeldRow = "Held: {0}";

        /// <summary>A Route History held row whose failure kind did not read back.</summary>
        internal const string HistoryHeldRowBare = "Held";

        /// <summary>
        /// The Send toast's belt-and-braces clause when a held run somehow
        /// carried no failure kind (<c>RouteSendOncePresentation</c>).
        /// </summary>
        internal const string SendOnceNotEligible = "the route could not make a run";

        // ==================================================================

        private static readonly IReadOnlyList<LogisticsClause> all = BuildAll();

        /// <summary>Every hold clause above, in declaration order.</summary>
        internal static IReadOnlyList<LogisticsClause> All
        {
            get { return all; }
        }

        private static IReadOnlyList<LogisticsClause> BuildAll()
        {
            var list = new List<LogisticsClause>
            {
                Hold("FundsShortGeneric", FundsShortGeneric),
                Hold("DestinationNoInventorySlot", DestinationNoInventorySlot),
                Hold("DestinationNoInventorySlotForNamedPart", DestinationNoInventorySlotForNamedPart),
                Hold("DestinationNoRoomForDelivery", DestinationNoRoomForDelivery),
                Hold("DestinationNoRoomForResource", DestinationNoRoomForResource),
                Hold("DestinationRoomInClosedTank", DestinationRoomInClosedTank),
                Hold("DestinationFilledByShipsOnTheWay", DestinationFilledByShipsOnTheWay),
                Hold("DestinationHasPartNumber", DestinationHasPartNumber),
                Hold("AllCargoLeftOut", AllCargoLeftOut),
                Hold("OriginLostOnGround", OriginLostOnGround),
                Hold("OriginLostInOrbit", OriginLostInOrbit),
                Hold("DestinationLostOnGround", DestinationLostOnGround),
                Hold("DestinationLostInOrbit", DestinationLostInOrbit),
                Hold("DestinationVesselNotFound", DestinationVesselNotFound),
                Hold("DestinationHeldUntil", DestinationHeldUntil),
                Hold("DestinationHeld", DestinationHeld),
                Hold("OriginHeldUntil", OriginHeldUntil),
                Hold("OriginHeld", OriginHeld),
                Hold("HowFarOff", HowFarOff),
                Hold("DestinationStationOffOrbit", DestinationStationOffOrbit),
                Hold("DestinationStationMovedOffOrbit", DestinationStationMovedOffOrbit),
                Hold("DestinationStationAtDifferentSpeed", DestinationStationAtDifferentSpeed),
                Hold("DestinationStationOrbitsOtherBody", DestinationStationOrbitsOtherBody),
                Hold("DestinationStationNotInStableOrbit", DestinationStationNotInStableOrbit),
                Hold("DestinationStationGone", DestinationStationGone),
                Hold("DestinationBaseMoved", DestinationBaseMoved),
                Hold("OriginBaseMoved", OriginBaseMoved),
                Hold("OriginStationOffOrbit", OriginStationOffOrbit),
                Hold("OriginStationMovedOffOrbit", OriginStationMovedOffOrbit),
                Hold("OriginStationAtDifferentSpeed", OriginStationAtDifferentSpeed),
                Hold("OriginStationOrbitsOtherBody", OriginStationOrbitsOtherBody),
                Hold("OriginStationNotInStableOrbit", OriginStationNotInStableOrbit),
                Hold("OriginStationGone", OriginStationGone),
                Hold("SourceRecordingsUnavailable", SourceRecordingsUnavailable),
                Hold("WaitingForLinkedRoute", WaitingForLinkedRoute),
                Hold("WaitingForNamedLinkedRoute", WaitingForNamedLinkedRoute),
                Hold("BlockedUnknownKind", BlockedUnknownKind),
                Hold("PickupSourceNotFound", PickupSourceNotFound),
                Hold("OriginStoredPartStateChanged", OriginStoredPartStateChanged),
                Hold("OriginNamedStoredPartStateChanged", OriginNamedStoredPartStateChanged),
                Hold("OriginMissingStoredPart", OriginMissingStoredPart),
                Hold("OriginMissingNamedStoredPart", OriginMissingNamedStoredPart),
                Hold("OriginVesselGone", OriginVesselGone),
                Hold("OriginShortOfResource", OriginShortOfResource),
                Hold("OriginOutOfResource", OriginOutOfResource),
                Hold("OriginResourceInClosedTank", OriginResourceInClosedTank),
                Hold("NamedSourceResourceInClosedTank", NamedSourceResourceInClosedTank),
                Hold("ClosedTankName", ClosedTankName),
                Hold("ClosedTankNameAndOthers", ClosedTankNameAndOthers),
                Hold("PickupSourceMissingCargo", PickupSourceMissingCargo),
                Hold("NamedSourceMissingStoredPart", NamedSourceMissingStoredPart),
                Hold("NamedSourceMissingNamedStoredPart", NamedSourceMissingNamedStoredPart),
                Hold("NamedSourceMissingCargo", NamedSourceMissingCargo),
                Hold("NamedSourceShortOfResource", NamedSourceShortOfResource),
                Hold("NamedSourceOutOfResource", NamedSourceOutOfResource),
                Hold("ReservedPickupSourceCargo", ReservedPickupSourceCargo),
                Hold("NamedSourceCargoReserved", NamedSourceCargoReserved),
                Hold("NamedSourceResourceReserved", NamedSourceResourceReserved),
                Hold("DepotKeepsLoadForRoute", DepotKeepsLoadForRoute),
                Hold("NamedSourceCargoReservedByAnotherRoute", NamedSourceCargoReservedByAnotherRoute),
                Hold("NamedSourceResourceReservedByAnotherRoute", NamedSourceResourceReservedByAnotherRoute),

                Hold("CompactFundsShortGeneric", CompactFundsShortGeneric),
                Hold("CompactNoFreeInventorySlot", CompactNoFreeInventorySlot),
                Hold("CompactNoSlotForNamedPart", CompactNoSlotForNamedPart),
                Hold("CompactDestinationFull", CompactDestinationFull),
                Hold("CompactNoRoomForResource", CompactNoRoomForResource),
                Hold("CompactDestinationTankClosed", CompactDestinationTankClosed),
                Hold("CompactShipsOnTheWay", CompactShipsOnTheWay),
                Hold("CompactHasPartNumber", CompactHasPartNumber),
                Hold("CompactAllCargoLeftOut", CompactAllCargoLeftOut),
                Hold("CompactOriginVesselLost", CompactOriginVesselLost),
                Hold("CompactDestinationVesselLost", CompactDestinationVesselLost),
                Hold("CompactDestinationHeldUntil", CompactDestinationHeldUntil),
                Hold("CompactDestinationHeld", CompactDestinationHeld),
                Hold("CompactOriginHeldUntil", CompactOriginHeldUntil),
                Hold("CompactOriginHeld", CompactOriginHeld),
                Hold("CompactDestinationStationOffOrbit", CompactDestinationStationOffOrbit),
                Hold("CompactDestinationStationMoved", CompactDestinationStationMoved),
                Hold("CompactDestinationStationAtDifferentSpeed", CompactDestinationStationAtDifferentSpeed),
                Hold("CompactDestinationStationOrbitsOtherBody", CompactDestinationStationOrbitsOtherBody),
                Hold("CompactDestinationStationNotInStableOrbit", CompactDestinationStationNotInStableOrbit),
                Hold("CompactDestinationStationGone", CompactDestinationStationGone),
                Hold("CompactDestinationBaseMoved", CompactDestinationBaseMoved),
                Hold("CompactOriginBaseMoved", CompactOriginBaseMoved),
                Hold("CompactOriginStationOffOrbit", CompactOriginStationOffOrbit),
                Hold("CompactOriginStationMoved", CompactOriginStationMoved),
                Hold("CompactOriginStationAtDifferentSpeed", CompactOriginStationAtDifferentSpeed),
                Hold("CompactOriginStationOrbitsOtherBody", CompactOriginStationOrbitsOtherBody),
                Hold("CompactOriginStationNotInStableOrbit", CompactOriginStationNotInStableOrbit),
                Hold("CompactOriginStationGone", CompactOriginStationGone),
                Hold("CompactSourceRecordingsUnavailable", CompactSourceRecordingsUnavailable),
                Hold("CompactWaitingForLinkedRoute", CompactWaitingForLinkedRoute),
                Hold("CompactWaitingForNamedRoute", CompactWaitingForNamedRoute),
                Hold("CompactBlockedUnknownKind", CompactBlockedUnknownKind),
                Hold("CompactPickupSourceVesselLost", CompactPickupSourceVesselLost),
                Hold("CompactCargoReservedByAnotherRoute", CompactCargoReservedByAnotherRoute),
                Hold("CompactCargoReservedByNamedRoute", CompactCargoReservedByNamedRoute),
                Hold("CompactResourceReservedByNamedRoute", CompactResourceReservedByNamedRoute),
                Hold("CompactResourceReservedByAnotherRoute", CompactResourceReservedByAnotherRoute),
                Hold("CompactLoadKeptForRoute", CompactLoadKeptForRoute),
                Hold("CompactPickupSourceShortOfCargo", CompactPickupSourceShortOfCargo),
                Hold("CompactNamedSourceMissingStoredPart", CompactNamedSourceMissingStoredPart),
                Hold("CompactNamedSourceMissingNamedPart", CompactNamedSourceMissingNamedPart),
                Hold("CompactNamedSourceShortOfCargo", CompactNamedSourceShortOfCargo),
                Hold("CompactNamedSourceShortOfResource", CompactNamedSourceShortOfResource),
                Hold("CompactNamedSourceOutOfResource", CompactNamedSourceOutOfResource),
                Hold("CompactNamedSourceTankClosed", CompactNamedSourceTankClosed),
                Hold("CompactOriginStoredPartStateDiffers", CompactOriginStoredPartStateDiffers),
                Hold("CompactOriginNamedStoredPartStateDiffers", CompactOriginNamedStoredPartStateDiffers),
                Hold("CompactOriginMissingStoredPart", CompactOriginMissingStoredPart),
                Hold("CompactOriginMissingNamedStoredPart", CompactOriginMissingNamedStoredPart),
                Hold("CompactOriginShortOfCargo", CompactOriginShortOfCargo),
                Hold("CompactOriginShortOfResource", CompactOriginShortOfResource),
                Hold("CompactOriginOutOfResource", CompactOriginOutOfResource),
                Hold("CompactOriginTankClosed", CompactOriginTankClosed),

                Hold("HoldDetailLine", HoldDetailLine),
                Hold("HoldDetailLineOnDate", HoldDetailLineOnDate),
                Hold("ExpectedOrbitLine", ExpectedOrbitLine),
                Hold("OrbitNowLine", OrbitNowLine),
                Hold("HoverExpectedOrbit", HoverExpectedOrbit),
                Hold("HoverOrbitNow", HoverOrbitNow),
                Hold("PartialDeliveryLine", PartialDeliveryLine),
                Hold("PartialDeliveryLineOnDate", PartialDeliveryLineOnDate),
                Hold("StatusCellHeld", StatusCellHeld),
                Hold("HistoryHeldRow", HistoryHeldRow),
                Hold("HistoryHeldRowBare", HistoryHeldRowBare),
                Hold("SendOnceNotEligible", SendOnceNotEligible)
            };
            return list.AsReadOnly();
        }

        private static LogisticsClause Hold(string name, string format)
        {
            return new LogisticsClause(name, format, LogisticsClauseKind.Hold);
        }
    }
}
