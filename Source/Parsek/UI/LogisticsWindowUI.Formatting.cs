using System.Collections.Generic;
using System.Globalization;
using System.Text;
using ClickThroughFix;
using Parsek.Logistics;
using UnityEngine;

namespace Parsek
{
    // Value formatters: candidate transit, origins and endpoints, cadence, durations, stop names and manifests.
    internal partial class LogisticsWindowUI
    {
        private static double CandidateTransit(RouteCandidate candidate)
        {
            // CRE-2: the recorded run must match the route's ACTUAL span,
            // which the builder computes as [root.StartUT .. undockUT] (the full
            // rendered path), NOT the leaf dock-child span (src.EndUT - src.StartUT).
            // Reuse the single span helper so display and creation never diverge.
            if (candidate?.Analysis == null) return 0.0;
            return RouteCreationDialog.ComputeRootToUndockSpan(candidate.Analysis, candidate.Tree);
        }

        // The length the created route's runs have: the recorded span less the docked time its
        // loop leaves out. The recorded span until the flight is measured.
        internal static double CandidateRunSeconds(CandidateRunLengths runs, RouteCandidate candidate)
        {
            RecordingTree tree = candidate?.Tree;
            return runs.Of(tree?.Id, tree, RouteTrimChoice.Describe(candidate?.OfferedTrim),
                CandidateTransit(candidate), () => RouteTrimService.FlownRunSeconds(tree, candidate.OfferedTrim));
        }

        private static string FormatOrigin(Route route)
        {
            if (route.IsKscOrigin) return RouteCreationFormatters.FormatLaunchSiteOrigin(route.OriginSiteName);
            // M2 harvest origin (plan D7): no origin vessel, nothing debited.
            if (route.IsHarvestOrigin) return "harvested en route";
            if (route.Origin.VesselPersistentId != 0u || !string.IsNullOrEmpty(route.Origin.BodyName))
            {
                string depot = RouteCreationFormatters.EndpointVesselName(route.Origin);
                string place = FormatEndpointShort(route.Origin);
                return depot != null ? depot + " (" + place + ")" : place;
            }
            return "-";
        }

        internal static string FormatCandidateOrigin(RouteAnalysisResult analysis, RecordingTree tree)
        {
            // Resolve origin off the tree ROOT (the launch) via the shared helper,
            // not the dock-child source: the source started mid-flight at the dock
            // and has no LaunchSiteName, so reading it directly mis-reports a KSC
            // route as "-". Keeps this cell in step with the dialog summary, the
            // default name, and the built Route.IsKscOrigin.
            RouteCreationFormatters.RouteOriginIdentity id =
                RouteCreationFormatters.ResolveOriginIdentity(analysis, tree);
            switch (id.Kind)
            {
                case RouteCreationFormatters.RouteOriginKind.Ksc:
                    return RouteCreationFormatters.FormatOriginName(id, withLaunchSite: false, unknown: "-");
                case RouteCreationFormatters.RouteOriginKind.Depot:
                    return "depot " + RouteCreationFormatters.FormatDepotIdentity(id);
                case RouteCreationFormatters.RouteOriginKind.Harvest:
                    return "harvested en route";
                default:
                    return "-";
            }
        }

        /// <summary>
        /// The candidate from/to line's origin, in the route rows' short form
        /// (<see cref="LogisticsRoutePresentation.FormatOriginShort"/>): "KSC", the depot's
        /// name, "Harvested", or "-" when the origin is unknown.
        /// </summary>
        internal static string FormatCandidateOriginShort(RouteAnalysisResult analysis, RecordingTree tree)
        {
            RouteCreationFormatters.RouteOriginIdentity id =
                RouteCreationFormatters.ResolveOriginIdentity(analysis, tree);
            switch (id.Kind)
            {
                case RouteCreationFormatters.RouteOriginKind.Ksc:
                    return LogisticsRoutePresentation.FormatOriginShort(
                        true, false, RouteCreationFormatters.OffWorldSiteName(id));
                case RouteCreationFormatters.RouteOriginKind.Harvest:
                    return LogisticsRoutePresentation.FormatOriginShort(false, true, null);
                case RouteCreationFormatters.RouteOriginKind.Depot:
                    return LogisticsRoutePresentation.FormatOriginShort(false, false,
                        RouteCreationFormatters.FormatDepotIdentity(id));
                default:
                    return "-";
            }
        }

        /// <summary>
        /// A place name without coordinates for the candidate Destination cell:
        /// "Kerbin (surface)" / "Mun (orbit)"; the coordinates ride the hover
        /// (<see cref="FormatEndpointShort(RouteEndpoint)"/>). "-" when unknown.
        /// </summary>
        internal static string FormatEndpointPlace(RouteEndpoint? ep)
        {
            return RouteCreationFormatters.FormatEndpointPlace(ep);
        }

        private static string FormatEndpointShort(RouteEndpoint ep)
        {
            if (string.IsNullOrEmpty(ep.BodyName)) return "-";
            string sit = ep.IsSurface ? "surface" : "orbit";
            return string.Format(CultureInfo.InvariantCulture,
                "{0} ({1}) {2:F2},{3:F2}",
                ep.BodyName, sit, ep.Latitude, ep.Longitude);
        }

        // "Nx (~human)": the cadence multiplier plus the resulting dispatch interval in
        // the house compact duration (two largest units, "2x (~1d 4h)"); the "~" marks it
        // as a rounded readout, and the Every cell / field carry the exact value. A
        // dash when the span is unknown.
        internal static string FormatCadence(Route route)
        {
            int n = Route.ClampCadenceMultiplier(route.CadenceMultiplier);
            double seconds = route.DispatchInterval;
            string human = seconds <= 0.0 || double.IsNaN(seconds) || double.IsInfinity(seconds)
                ? "-"
                : ParsekTimeFormat.FormatDuration(seconds);
            return string.Format(CultureInfo.InvariantCulture, LogisticsRoutePresentation.CadenceReadoutFormat, n, human);
        }

        /// <summary>
        /// A route interval or transit in the house game-time format: every non-zero part
        /// of years, days, hours, minutes and seconds ("4m 42s", "1d 2h 5s", "1y 3d"),
        /// following the player's calendar setting (<see cref="ParsekTimeFormat.FormatDurationFull"/>).
        /// "0s" under one second, "-" when unknown (non-positive or non-finite).
        /// <see cref="RouteCadence.ParseAndSnapInterval"/> reads the same text back, so the
        /// Advanced interval field round-trips what it shows.
        /// </summary>
        internal static string FormatDuration(double seconds)
        {
            if (seconds <= 0.0 || double.IsNaN(seconds) || double.IsInfinity(seconds))
                return "-";
            string full = ParsekTimeFormat.FormatDurationFull(seconds);
            return string.IsNullOrEmpty(full) ? "0s" : full;
        }

        // The place each stop names in the cargo cell and line: a single stop reads the
        // destination the from/to line uses; a multi-stop route each stop's resolved
        // vessel name, or its recorded name, else its place ("Kerbin (surface)"), when the
        // stop did not resolve, never raw coordinates.
        private static string[] ResolveStopNames(Route route, string singleStopName,
            Vessel[] stopVessels, string[] stopTexts)
        {
            int count = route?.Stops?.Count ?? 0;
            var names = new string[count];
            if (count == 1)
            {
                names[0] = singleStopName;
                return names;
            }
            for (int i = 0; i < count; i++)
            {
                RouteStop stop = route.Stops[i];
                if (stop == null) continue;
                bool resolved = stopVessels != null && i < stopVessels.Length && stopVessels[i] != null;
                names[i] = resolved && stopTexts != null && i < stopTexts.Length
                    ? stopTexts[i]
                    : RouteCreationFormatters.EndpointNameOrPlace(stop.Endpoint);
            }
            return names;
        }
    }
}
