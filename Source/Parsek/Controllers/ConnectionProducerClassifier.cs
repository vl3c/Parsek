namespace Parsek
{
    /// <summary>
    /// Classifies which stock connection producer created a part couple
    /// (docs/dev/design-logistics-claw-producer.md section 2.1). Called once per
    /// onPartCouple in ParsekFlight while both event parts still resolve; the
    /// result is stamped on the merge branch data and the route connection window
    /// so admission can gate by producer instead of assuming every couple is a
    /// docking-port dock.
    ///
    /// Classification contract (from the decompile findings,
    /// docs/dev/research/claw-grapple-coupling-internals.md):
    /// - a docking-port dock has a docking port module on BOTH endpoints: stock's
    ///   ModuleDockingNode, or IR ConnectionSystem's latching end, grapple fixture or
    ///   berthing ring (<see cref="DockingPortModules"/>), whose docks are the same
    ///   Part.Couple between two ports made for each other;
    /// - a claw couple has ModuleGrappleNode on EITHER endpoint (the grabbed side
    ///   is an arbitrary part: a PotatoRoid, a tank wall, a pod), and which side
    ///   is "from" depends on Vessel.GetDominantVessel, so both ends are tested;
    /// - anything else (modded coupling producers) is Unknown and fails closed at
    ///   route admission (RouteAnalysisStatus.UnsupportedConnectionKind).
    /// </summary>
    internal static class ConnectionProducerClassifier
    {
        /// <summary>
        /// Pure classification core, unit-testable without Unity. Precedence
        /// (review fix): a DOCK PAIR (ModuleDockingNode on BOTH ends) wins even
        /// when a grapple module is also present - a port-to-port couple is
        /// most plausibly the docking FSM, and stock claw grabs never form a
        /// dock pair (the claw part carries no docking node, so grabbing a
        /// docking-port PART yields dock-on-one-end only, which classifies
        /// Grapple below). The ambiguous cell is a MODDED combo part (dock +
        /// grapple modules on the claw's own side) docking normally; dock-pair
        /// precedence classifies it DockingPort, and when that guess is wrong
        /// the consequence direction is stricter (an empty window rejects
        /// instead of skipping), never looser.
        /// </summary>
        internal static RouteConnectionKind ClassifyCore(
            bool fromHasDockingNode,
            bool toHasDockingNode,
            bool fromHasGrappleNode,
            bool toHasGrappleNode)
        {
            if (fromHasDockingNode && toHasDockingNode)
                return RouteConnectionKind.DockingPort;
            if (fromHasGrappleNode || toHasGrappleNode)
                return RouteConnectionKind.Grapple;
            return RouteConnectionKind.Unknown;
        }

        /// <summary>
        /// Live classification from the onPartCouple event parts.
        /// FindModuleImplementing covers modded subclasses of the stock claw module, and the
        /// port check covers subclasses of the stock port.
        /// </summary>
        internal static RouteConnectionKind Classify(Part from, Part to)
        {
            return ClassifyCore(
                HasDockingNode(from),
                HasDockingNode(to),
                HasGrappleNode(from),
                HasGrappleNode(to));
        }

        /// <summary>
        /// True when either couple endpoint belongs to an EVA kerbal vessel. A
        /// claw grabbing a kerbal fires a real Part.Couple (findings 1.4) but is
        /// not a logistics transfer; capture suppresses the route window for it.
        /// </summary>
        internal static bool InvolvesEvaVessel(Part from, Part to)
        {
            if (from != null && from.vessel != null && from.vessel.isEVA)
                return true;
            if (to != null && to.vessel != null && to.vessel.isEVA)
                return true;
            return false;
        }

        /// <summary>
        /// True when the couple side whose vessel carries <paramref name="partnerPid"/> (the
        /// recorder's dock partner) is an EVA kerbal. Unlike <see cref="InvolvesEvaVessel"/>
        /// this tells a claw grabbing a kerbal (partner EVA) from a kerbal taking an external
        /// command seat (the recorder's own vessel EVA, partner the seat's vessel).
        /// </summary>
        internal static bool PartnerIsEvaVessel(Part from, Part to, uint partnerPid)
        {
            Vessel fromVessel = from != null ? from.vessel : null;
            Vessel toVessel = to != null ? to.vessel : null;
            return PartnerIsEvaCore(
                partnerPid,
                fromVessel != null ? fromVessel.persistentId : 0u,
                fromVessel != null && fromVessel.isEVA,
                toVessel != null ? toVessel.persistentId : 0u,
                toVessel != null && toVessel.isEVA);
        }

        /// <summary>
        /// Pure core of <see cref="PartnerIsEvaVessel"/>. The from side is checked first,
        /// matching <c>ParsekFlight.ResolveDockPartnerPidFromEvent</c>, which picks the from
        /// side when it is not the recorder. A zero or unmatched partner pid is not EVA (the
        /// stamp is 0 for it anyway).
        /// </summary>
        internal static bool PartnerIsEvaCore(
            uint partnerPid, uint fromVesselPid, bool fromIsEva, uint toVesselPid, bool toIsEva)
        {
            if (partnerPid == 0u)
                return false;
            if (fromVesselPid == partnerPid)
                return fromIsEva;
            if (toVesselPid == partnerPid)
                return toIsEva;
            return false;
        }

        /// <summary>
        /// A planted flag a mod makes a part of the ship it stands on (G3 Magnet Boots has the code for it,
        /// <c>flag.part.Couple(hullPart)</c>, which its 0.8.2 never reaches): stock fires <c>onPartCouple</c>, but no ship docked.
        /// A claw that grabs a flag is a grab like any other. One part only: stock gives a ship the
        /// highest type of its parts when they couple, so a ship with such a flag may be typed Flag itself.
        /// </summary>
        internal static bool IsFlagSetOnShip(Part from, Part to)
        {
            return from != null && from.vessel != null && from.vessel.vesselType == VesselType.Flag
                && (from.vessel.parts == null || from.vessel.parts.Count <= 1)
                && to != null && to.vessel != null
                && Classify(from, to) == RouteConnectionKind.Unknown;
        }

        /// <summary>
        /// Pure: the flag <paramref name="flagPart"/> is a part of a ship by the time stock reports it
        /// named, so its vessel's name and place are the ship's and no replay may plant it from them.
        /// </summary>
        internal static bool FlagIsPartOfShip(Part flagPart, Part vesselRoot)
            => !ReferenceEquals(flagPart, null) && !ReferenceEquals(vesselRoot, null)
                && !ReferenceEquals(flagPart, vesselRoot);

        private static bool HasDockingNode(Part part)
        {
            return DockingPortModules.PartHasPort(part);
        }

        private static bool HasGrappleNode(Part part)
        {
            return part != null && part.FindModuleImplementing<ModuleGrappleNode>() != null;
        }
    }
}
