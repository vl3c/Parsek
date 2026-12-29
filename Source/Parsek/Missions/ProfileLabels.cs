using System;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The player words of a mission profile (docs/dev/design-mission-profile.md sections 2.3,
    /// 3.1, 3.2, 4.4): the labels of the analyzer's kinds and the number formats of the Profile
    /// window's cells. Pure, culture-free (InvariantCulture throughout; a unit test reads every
    /// string here).
    /// </summary>
    internal static class ProfileLabels
    {
        internal const string WindowTitlePrefix = "Parsek - Profile";
        internal const string EmptyText = "This mission has no recorded flight.";
        internal const string Missing = "-";
        internal const string EstimateMark = "~";
        internal const string Arrow = " -> ";
        // The hover tail of a placed part drawn as its Part placed row alone (design section 3).
        internal const string BreakupSentence = "the ship came apart as it was destroyed, and no piece survived.";
        internal const string QuietPartSentence = "It stays where it was placed.";
        // The in-game cell prints the degree sign as stock KSP does.
        internal const string Degree = "\u00B0";

        private static CultureInfo Ic => CultureInfo.InvariantCulture;

        /// <summary>"Parsek - Profile: Mun Lander", or the bare prefix with no name.</summary>
        internal static string WindowTitle(string missionName)
            => string.IsNullOrEmpty(missionName) ? WindowTitlePrefix : WindowTitlePrefix + ": " + missionName;

        // ------------------------------------------------------------------ phases

        internal static string PhaseLabel(ProfilePhase p, string launchBody, string partner)
        {
            switch (p.Kind)
            {
                case ProfilePhaseKind.Prelaunch: return "Prelaunch";
                case ProfilePhaseKind.Ascent: return "Ascent";
                case ProfilePhaseKind.Circularization: return "Circularization";
                case ProfilePhaseKind.Injection: return "Injection";
                case ProfilePhaseKind.Orbit: return OrbitName(p.Body);
                case ProfilePhaseKind.Transfer: return TransferLabel(p, launchBody);
                case ProfilePhaseKind.Flyby: return (p.Body ?? "Body") + " flyby";
                case ProfilePhaseKind.Rendezvous:
                    return string.IsNullOrEmpty(partner) ? "Rendezvous" : "Rendezvous with " + partner;
                case ProfilePhaseKind.Docked: return DockedLabel(p, partner);
                case ProfilePhaseKind.Deorbit: return "Deorbit";
                case ProfilePhaseKind.Descent: return "Descent";
                case ProfilePhaseKind.Reentry: return "Reentry";
                case ProfilePhaseKind.Aerocapture: return "Aerocapture";
                case ProfilePhaseKind.Aerobraking: return "Aerobraking";
                case ProfilePhaseKind.AtmosphericFlyby: return "Atmospheric flyby";
                case ProfilePhaseKind.AtmospherePass: return "Atmosphere pass";
                case ProfilePhaseKind.SurfaceStay: return "On the surface";
                case ProfilePhaseKind.Drive: return "Drive";
                case ProfilePhaseKind.Flight: return "Flight";
                case ProfilePhaseKind.SuborbitalHop: return "Suborbital flight";
                case ProfilePhaseKind.Eva: return "EVA";
                case ProfilePhaseKind.EvaSurface: return "On the surface (EVA)";
                case ProfilePhaseKind.JetpackFlight: return "Jetpack flight";
                default: return "In space";
            }
        }

        internal static string OrbitName(string body) => string.IsNullOrEmpty(body) ? "Orbit" : body + " orbit";

        private static string TransferLabel(ProfilePhase p, string launchBody)
        {
            if (!string.IsNullOrEmpty(p.FreeReturnBody)) return p.FreeReturnBody + " free return";
            if (p.Escape && !string.IsNullOrEmpty(p.Body)) return "Escape from " + p.Body;
            string target = p.TargetBody;
            if (string.IsNullOrEmpty(target)) return "Transfer";
            return string.Equals(target, launchBody, StringComparison.Ordinal)
                ? "Return to " + target : "Transfer to " + target;
        }

        private static string DockedLabel(ProfilePhase p, string partner)
        {
            if (string.IsNullOrEmpty(partner)) return "Docked";
            bool ownAbsorbed = p.Anchor != null && p.Anchor.OwnShipAbsorbed;
            return ownAbsorbed ? "Docked to " + partner : "Docked: " + partner + " aboard";
        }

        // ------------------------------------------------------------------ burns and events

        internal static string BurnLabel(ProfileBurnKind kind, int merged)
        {
            switch (kind)
            {
                case ProfileBurnKind.Circularization: return "Circularization burn";
                case ProfileBurnKind.Injection: return "Injection burn";
                case ProfileBurnKind.Transfer: return "Transfer burn";
                case ProfileBurnKind.Return: return "Return burn";
                case ProfileBurnKind.Escape: return "Escape burn";
                case ProfileBurnKind.Correction: return "Correction";
                case ProfileBurnKind.Capture: return "Capture burn";
                case ProfileBurnKind.CaptureAerobraking: return "Capture burn (aerobraking orbit)";
                case ProfileBurnKind.PeriapsisRaise: return "Periapsis raise";
                case ProfileBurnKind.OrbitChange: return "Orbit change";
                case ProfileBurnKind.PlaneChange: return "Plane change";
                case ProfileBurnKind.Phasing: return "Phasing burn";
                case ProfileBurnKind.Approach:
                    return merged > 1 ? "Approach burns (" + merged.ToString(Ic) + ")" : "Approach burn";
                case ProfileBurnKind.Deorbit: return "Deorbit burn";
                case ProfileBurnKind.PeriapsisLowering: return "Periapsis lowering";
                case ProfileBurnKind.Landing: return "Landing burn";
                default: return "Burn";
            }
        }

        /// <summary>
        /// The label of a row that groups several burns of one kind:
        /// <c>"Landing burns (4)"</c>, <c>"Burns (3)"</c>. Pure.
        /// </summary>
        internal static string BurnGroupLabel(ProfileBurnKind kind, int count)
        {
            string n = count.ToString(Ic);
            switch (kind)
            {
                case ProfileBurnKind.Circularization: return "Circularization burns (" + n + ")";
                case ProfileBurnKind.Injection: return "Injection burns (" + n + ")";
                case ProfileBurnKind.Transfer: return "Transfer burns (" + n + ")";
                case ProfileBurnKind.Return: return "Return burns (" + n + ")";
                case ProfileBurnKind.Escape: return "Escape burns (" + n + ")";
                case ProfileBurnKind.Correction: return "Corrections (" + n + ")";
                case ProfileBurnKind.Capture: return "Capture burns (" + n + ")";
                case ProfileBurnKind.CaptureAerobraking: return "Capture burns (" + n + ", aerobraking orbit)";
                case ProfileBurnKind.PeriapsisRaise: return "Periapsis raises (" + n + ")";
                case ProfileBurnKind.OrbitChange: return "Orbit changes (" + n + ")";
                case ProfileBurnKind.PlaneChange: return "Plane changes (" + n + ")";
                case ProfileBurnKind.Phasing: return "Phasing burns (" + n + ")";
                case ProfileBurnKind.Approach: return "Approach burns (" + n + ")";
                case ProfileBurnKind.Deorbit: return "Deorbit burns (" + n + ")";
                case ProfileBurnKind.PeriapsisLowering: return "Periapsis lowerings (" + n + ")";
                case ProfileBurnKind.Landing: return "Landing burns (" + n + ")";
                default: return "Burns (" + n + ")";
            }
        }

        /// <summary>The hover of a burn group row: <c>"Landing burns (4): 1m 8s of engine
        /// time over 2m 58s, 211 m/s spent. Open it to see each burn."</c> Pure.</summary>
        internal static string BurnGroupHover(string label, int count, double engineSeconds, double spanSeconds,
            string spent, GameCalendar calendar = default(GameCalendar))
        {
            string text = (label ?? "") + ": " + Duration(engineSeconds, calendar)
                          + " of engine time over " + Duration(spanSeconds, calendar);
            if (!string.IsNullOrEmpty(spent)) text += ", " + spent + " m/s spent";
            return text + ". Open it to see each burn.";
        }

        /// <summary>The label of one event row. <paramref name="name"/> is the vessel, kerbal or
        /// partner text the line builder resolved for it (null when none).</summary>
        internal static string EventLabel(ProfileEvent e, string name, string endBody,
            GameCalendar calendar = default(GameCalendar))
        {
            switch (e.Kind)
            {
                case ProfileEventKind.Launch: return "Launch";
                case ProfileEventKind.Liftoff: return "Liftoff";
                case ProfileEventKind.StageSeparation: return "Stage separation (" + Pieces(e.Count) + ")";
                case ProfileEventKind.Separation: return Named("Separated: ", name, "Separation");
                case ProfileEventKind.Breakup:
                    return "Breakup (" + Pieces(e.Count) + ", " + Count(e.Anchor?.Vessels ?? 0, "vessel") + ")";
                case ProfileEventKind.Burn: return BurnLabel(e.BurnKind, e.MergedBurns);
                case ProfileEventKind.AtmosphereExit: return "Atmosphere exit";
                case ProfileEventKind.AtmosphereEntry: return "Atmosphere entry";
                case ProfileEventKind.SoiEntry: return "Entered " + (e.Body ?? "an") + " SOI";
                case ProfileEventKind.SoiExit: return "Left " + (e.Body ?? "the") + " SOI";
                case ProfileEventKind.Docking: return Named("Docked: ", name, "Docked");
                case ProfileEventKind.Undocking: return Named("Undocked: ", name, "Undocked");
                case ProfileEventKind.SwitchedTo: return Named("Switched to ", name, "Switched");
                case ProfileEventKind.Eva: return EvaLabel(e, name, calendar);
                case ProfileEventKind.Board: return Named("Boarded: ", name, "Boarded");
                case ProfileEventKind.PartPlaced: return Named("Part placed: ", name, "Part placed");
                case ProfileEventKind.InventoryTransfer:
                    return e.Anchor?.Cause == BranchPoint.ShipyardSplitCause
                        ? Named(BuiltBare + ": ", name, BuiltBare) : "Inventory transfer";
                case ProfileEventKind.ParachutesDeployed: return "Parachutes deployed";
                case ProfileEventKind.Touchdown: return "Touchdown";
                case ProfileEventKind.Splashdown: return "Splashdown";
                case ProfileEventKind.Skip: return "Skip";
                case ProfileEventKind.Pass: return "Pass " + Math.Max(1, e.Count).ToString(Ic);
                case ProfileEventKind.Reflown: return MissionCountingFlight.FlownAgainText;
                case ProfileEventKind.Recovered: return "Recovered";
                case ProfileEventKind.FlagPlanted: return MissionStructureListBuilder.FlagPlantedLabel(name);
                default: return EndLabel(e.Anchor?.Terminal, endBody, e.Anchor?.Escaping == true);
            }
        }

        /// <summary>A dock another mission recorded onto this vessel (section 3.2):
        /// <c>"Docked: CD Freighter (mission 'CD Freighter')"</c>, <c>"Undocked: ..."</c>, or
        /// <c>"Boarded: ..."</c> for a kerbal of the other mission.</summary>
        internal static string OtherMissionDockLabel(ProfileOtherMissionDock d)
        {
            string head = d.IsUndock ? "Undocked: " : d.ClaimType == BranchPointType.Board ? "Boarded: " : "Docked: ";
            string partner = string.IsNullOrEmpty(d.PartnerName) ? "another mission's vessel" : d.PartnerName;
            return string.IsNullOrEmpty(d.MissionName)
                ? head + partner
                : head + partner + " (mission '" + d.MissionName + "')";
        }

        /// <summary>The hover of a Docked by another mission row: who recorded it, and, past the
        /// line's end, that this mission's recording had already stopped.</summary>
        internal static string OtherMissionDockHover(ProfileOtherMissionDock d, string label)
        {
            string verb = d.IsUndock ? "undocked" : d.ClaimType == BranchPointType.Board ? "boarded" : "docked";
            return d.AfterLineEnd
                ? label + ": " + verb + " by another mission after this recording ended; not recorded here."
                : label + ": " + verb + " by another mission, which recorded it; named here, not expanded.";
        }

        /// <summary>The hover of a flag row: <c>"Flag planted: Mun Base, by Jebediah Kerman on
        /// the Mun."</c>, each part left out when it is not recorded. Pure.</summary>
        internal static string FlagHover(string label, string kerbal, string body)
        {
            string text = label ?? "";
            if (!string.IsNullOrEmpty(kerbal)) text += ", by " + kerbal;
            if (!string.IsNullOrEmpty(body)) text += " on " + body;
            return text + ".";
        }

        private static string EvaLabel(ProfileEvent e, string name, GameCalendar calendar)
        {
            string head = Named("EVA: ", name, "EVA");
            if (e.Anchor == null || !e.Anchor.Collapsed || double.IsNaN(e.Anchor.EndUT)) return head;
            return head + " (" + Duration(e.Anchor.EndUT - e.UT, calendar) + "), boarded";
        }

        /// <summary>A ship's build at a base, in the Log, the Missions tab and the Profile alike.</summary>
        internal const string BuiltBare = "Built at base";

        private static string Named(string head, string name, string bare)
            => string.IsNullOrEmpty(name) ? bare : head + name;

        /// <summary>"End: Orbiting Kerbin", "End: Escaping Sun", "End: Landed", "End: Destroyed"
        /// (the Log's words, the body added to an orbit).</summary>
        internal static string EndLabel(TerminalState? terminal, string body, bool escaping = false)
        {
            string label = MissionStructureListBuilder.FormatEndLabel(terminal, escaping);
            if ((terminal == TerminalState.Orbiting || terminal == TerminalState.SubOrbital) && !string.IsNullOrEmpty(body))
                return label + " " + body;
            return label;
        }

        /// <summary>The outcome a line header shows: "Recovered", "Landed, Mun", "Orbiting Kerbin",
        /// "Escaping Sun".</summary>
        internal static string Outcome(PhasePlan plan) => Outcome(plan.Terminal, plan.EndBody, plan.EndsEscaping);

        internal static string Outcome(TerminalState? terminal, string body, bool escaping = false)
        {
            string word = MissionCompositionBuilder.TerminalName(terminal, escaping);
            if (string.IsNullOrEmpty(word)) return "";
            switch (terminal)
            {
                case TerminalState.Orbiting:
                case TerminalState.SubOrbital:
                    return string.IsNullOrEmpty(body) ? word : word + " " + body;
                case TerminalState.Landed:
                case TerminalState.Splashed:
                    return string.IsNullOrEmpty(body) ? word : word + ", " + body;
                default:
                    return word;
            }
        }

        /// <summary>The one row of a ship that came apart as it was destroyed.</summary>
        internal static string BreakupLabel(int pieces) => "Breakup (" + Pieces(pieces) + ")";

        internal static string Pieces(int n) => Count(n, "piece");

        private static string Count(int n, string unit)
            => n.ToString(Ic) + " " + unit + (n == 1 ? "" : "s");

        // ------------------------------------------------------------------ numbers

        /// <summary>km above 10 km, m below, whole numbers with thousands separators.</summary>
        internal static string Distance(double meters)
        {
            if (double.IsNaN(meters) || double.IsInfinity(meters)) return Missing;
            if (Math.Abs(meters) >= 10000) return Math.Round(meters / 1000.0).ToString("N0", Ic) + " km";
            return Math.Round(meters).ToString("N0", Ic) + " m";
        }

        /// <summary>A whole number of m/s with thousands separators.</summary>
        internal static string DeltaV(double mps)
            => double.IsNaN(mps) ? Missing : Math.Round(mps).ToString("N0", Ic);

        /// <summary><see cref="Duration(double, GameCalendar)"/> in the game's own calendar.</summary>
        internal static string Duration(double seconds)
            => Duration(seconds, ParsekTimeFormat.Calendar);

        /// <summary>"18s", "3m 52s", "2h 26m", "4d 2h", "2y 371d": the top two units in the
        /// calendar handed in, a zero second unit kept ("3d 0h"), floored.</summary>
        internal static string Duration(double seconds, GameCalendar calendar)
        {
            if (double.IsNaN(seconds) || double.IsInfinity(seconds)) return Missing;
            long s = (long)Math.Floor(Math.Max(0, seconds));
            calendar = calendar.OrKerbin;
            string prefix = ElapsedCalendar.Prefix(s, calendar, out long h, out long m, out long sec);
            if (s < calendar.Minute) return sec.ToString(Ic) + "s";
            if (s < calendar.Hour) return m.ToString(Ic) + "m " + sec.ToString(Ic) + "s";
            if (prefix.Length == 0) return h.ToString(Ic) + "h " + m.ToString(Ic) + "m";
            return prefix.IndexOf('y') >= 0 ? prefix.TrimEnd() : prefix + h.ToString(Ic) + "h";
        }

        internal static string Inclination(double deg)
            => double.IsNaN(deg) ? "" : deg.ToString("0.0", Ic) + Degree;

        /// <summary>"83 x 77 km, 0.1 deg" for a closed orbit (Ap x Pe above the surface).</summary>
        internal static string OrbitShape(ProfileOrbit o)
        {
            string shape = DistanceNoUnit(o.ApoapsisAltitude, o.PeriapsisAltitude);
            string inc = Inclination(o.InclinationDeg);
            return string.IsNullOrEmpty(inc) ? shape : shape + ", " + inc;
        }

        // "83 x 77 km": both in the unit of the larger.
        private static string DistanceNoUnit(double ap, double pe)
        {
            bool km = Math.Max(Math.Abs(ap), Math.Abs(pe)) >= 10000;
            double div = km ? 1000.0 : 1.0;
            string unit = km ? " km" : " m";
            return Math.Round(ap / div).ToString("N0", Ic) + " x " + Math.Round(pe / div).ToString("N0", Ic) + unit;
        }

        /// <summary>"Ap 11,524 km, Pe 82 km" (an orbit drawn by its ends).</summary>
        internal static string ApPe(ProfileOrbit o)
            => "Ap " + Distance(o.ApoapsisAltitude) + ", Pe " + Distance(o.PeriapsisAltitude);

        /// <summary>What a hover adds to an orbit of the measured tier (design 4.8.1).</summary>
        internal const string MeasuredWording = "measured from the flight path";

        /// <summary>"about 140 km" for an orbit inferred from a held altitude.</summary>
        internal static string About(double altitude) => "about " + Distance(altitude);

        /// <summary>The result text (<see cref="MissionProfileRow.Result"/>) for the orbit a burn produced or a coast holds.
        /// <paramref name="encounterPe"/> is the periapsis around the encountered body when one
        /// is stored (NaN otherwise).</summary>
        internal static string OrbitResult(ProfileOrbit o, double encounterPe)
        {
            if (!o.IsKnown) return Missing;
            if (o.Tier == ProfileEvidenceTier.Inferred) return About(o.HeldAltitude);
            if (o.EncounterIsExit && o.HasShape)
                return "escape, Pe " + Distance(o.PeriapsisAltitude);
            if (!string.IsNullOrEmpty(o.Encounter) && o.DirectEncounter && !o.EncounterIsExit)
                return o.Encounter + " encounter" + (double.IsNaN(encounterPe) ? "" : ", Pe " + Distance(encounterPe));
            if (!o.HasShape)
            {
                if (o.Kind == ProfileOrbitKind.Falling) return "falling";
                if (o.Kind == ProfileOrbitKind.Leaving) return "leaving";
                return Missing;
            }
            if (o.Energy == ProfileOrbitEnergy.Escaping && double.IsInfinity(o.ApoapsisAltitude))
                return "escape, Pe " + Distance(o.PeriapsisAltitude);
            if (o.Kind == ProfileOrbitKind.InOrbit) return OrbitShape(o);
            return ApPe(o);
        }
    }
}
