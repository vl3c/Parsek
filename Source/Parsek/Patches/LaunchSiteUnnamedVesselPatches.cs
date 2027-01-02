using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace Parsek.Patches
{
    /// <summary>
    /// A vessel that stands on a launch site without the site's name is found by its position.
    ///
    /// <para>Stock clears a launch site of the vessels whose <c>landedAt</c> contains the site's name
    /// (<c>ShipConstruction.FindVesselsLandedAt</c>, decompiled KSP 1.12.5). A kerbal who stands there,
    /// or a ship put there from a snapshot, can have a blank one: the pre-flight test passes, nothing is
    /// recovered and the next ship is built into it. Both overloads also return those, for the site
    /// asked about only: the test shows stock's own warning, and <c>FlightDriver.Start</c> recovers them
    /// before it builds the ship. That call runs while no scenario module is alive, so nothing here
    /// reads <c>ParsekScenario</c>.</para>
    /// </summary>
    internal static class LaunchSiteUnnamedVessels
    {
        internal const string Tag = "LaunchSiteClear";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>One vessel of a flight state, as the search reads it.</summary>
        internal struct Row
        {
            public string Name, LandedAt, BodyName;
            public uint Pid;
            public VesselType Type;
            public bool OnSurface, IsGhost, BodyIsHome;
            public double Latitude, Longitude, BodyRadius;
        }

        /// <summary>
        /// Does the vessel stand in one of the site's start circles without any site's name? One that names
        /// a place is stock's to judge. Flags and space rocks are left alone, a flag is no obstacle; so is
        /// what the player placed to stay (<see cref="IsPlacedToStay"/>): clearing it would take it from him. Pure.
        /// </summary>
        internal static bool StandsUnnamed(Row v, IList<LaunchSiteCircle> circles)
        {
            if (!string.IsNullOrEmpty(v.LandedAt) || !v.OnSurface || v.IsGhost || IsPlacedToStay(v.Type)
                || SpawnCollisionDetector.ShouldSkipVesselType(v.Type, surfaceReturn: true))
                return false;
            foreach (LaunchSiteCircle c in circles)
                if (LaunchSiteExclusionZones.IsOnBody(c, v.BodyName, v.BodyIsHome)
                    && LaunchAreaGeometry.Contains(
                        LaunchArea.Circle(c.Latitude, c.Longitude, SpawnCollisionDetector.DefaultKscExclusionRadiusMeters),
                        v.Latitude, v.Longitude, v.BodyRadius))
                    return true;
            return false;
        }

        /// <summary>A base, or a part a kerbal set down on the ground: placed science and its control
        /// station, a ground anchor. A part that only fell there is not. Pure.</summary>
        internal static bool IsPlacedToStay(VesselType type)
            => type == VesselType.Base || type == VesselType.DeployedScienceController
                || type == VesselType.DeployedSciencePart || type == VesselType.DeployedGroundPart;

        /// <summary>
        /// What stock's second overload reports for the vessels it found and the added ones together: how
        /// many, and of which one the name, index and type. Stock takes the first, then every later one
        /// that is no wreckage. Pure.
        /// </summary>
        internal static void Report(IList<Row> rows, string siteName, ICollection<int> added,
            out int count, out string name, out int index, out VesselType type)
        {
            count = 0;
            name = string.Empty;
            index = 0;
            type = VesselType.Debris;
            for (int i = 0; i < rows.Count; i++)
            {
                if (!added.Contains(i) && !(rows[i].LandedAt ?? string.Empty).Contains(siteName))
                    continue;
                if (count++ > 0 && rows[i].Type <= VesselType.Debris)
                    continue;
                name = rows[i].Name;
                index = i;
                type = rows[i].Type;
            }
        }

        /// <summary>The indices in the flight state of the vessels that stand unnamed on the site.</summary>
        internal static List<int> Find(FlightState flightState, string siteName, out List<Row> rows)
        {
            rows = null;
            var found = new List<int>();
            try
            {
                if (flightState?.protoVessels == null || string.IsNullOrEmpty(siteName))
                    return found;
                List<LaunchSiteCircle> circles = LaunchSiteExclusionZones.CirclesOfSite(
                    siteName, LaunchSiteExclusionZones.GetAltSiteCircles(),
                    siteName == "Runway" ? LaunchSiteExclusionZones.RunwayLevel() : 1f);
                if (circles.Count == 0)
                    return found;
                rows = ReadRows(flightState);
                for (int i = 0; i < rows.Count; i++)
                {
                    if (!StandsUnnamed(rows[i], circles))
                        continue;
                    found.Add(i);
                    ParsekLog.InfoRateLimited(Tag, "unnamed|" + siteName + "|" + rows[i].Pid.ToString(IC), string.Format(IC,
                        "Vessel on launch site '{0}' without its name: '{1}' (pid={2} type={3}) at lat={4:F6} lon={5:F6} " +
                        "- counted as standing there", siteName, rows[i].Name, rows[i].Pid, rows[i].Type,
                        rows[i].Latitude, rows[i].Longitude));
                }
            }
            catch (Exception ex)
            {
                // Stock's own answer stands.
                found.Clear();
                ParsekLog.WarnRateLimited(Tag, "unnamed-read-failed", "Vessels without a name on launch site '"
                    + siteName + "' not read: " + ex.GetType().Name + ": " + ex.Message);
            }
            return found;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static List<Row> ReadRows(FlightState flightState)
        {
            var rows = new List<Row>(flightState.protoVessels.Count);
            List<CelestialBody> bodies = FlightGlobals.Bodies;
            foreach (ProtoVessel pv in flightState.protoVessels)
            {
                int bodyIndex = pv?.orbitSnapShot != null ? pv.orbitSnapShot.ReferenceBodyIndex : -1;
                CelestialBody body = bodies != null && bodyIndex >= 0 && bodyIndex < bodies.Count ? bodies[bodyIndex] : null;
                rows.Add(pv == null ? default : new Row
                {
                    Name = pv.vesselName, LandedAt = pv.landedAt, Pid = pv.persistentId, Type = pv.vesselType,
                    OnSurface = body != null && (pv.landed || pv.splashed
                        || pv.situation == Vessel.Situations.LANDED || pv.situation == Vessel.Situations.SPLASHED
                        || pv.situation == Vessel.Situations.PRELAUNCH),
                    IsGhost = GhostMapPresence.IsGhostOrDroneVessel(pv.persistentId),
                    BodyName = body != null ? body.name : null,
                    BodyIsHome = body != null && body.isHomeWorld,
                    BodyRadius = body != null ? body.Radius : 0.0,
                    Latitude = pv.latitude, Longitude = pv.longitude,
                });
            }
            return rows;
        }
    }

    [HarmonyPatch(typeof(ShipConstruction), nameof(ShipConstruction.FindVesselsLandedAt),
        new[] { typeof(FlightState), typeof(string) })]
    internal static class LaunchSiteUnnamedVesselListPatch
    {
        private static void Postfix(FlightState flightState, string landedAt, List<ProtoVessel> __result)
        {
            if (ParsekGameModeGate.CheckInert("LaunchSiteUnnamedVesselListPatch.Postfix")) return;
            if (__result == null) return;
            foreach (int i in LaunchSiteUnnamedVessels.Find(flightState, landedAt, out _))
                __result.Add(flightState.protoVessels[i]);
        }
    }

    [HarmonyPatch(typeof(ShipConstruction), nameof(ShipConstruction.FindVesselsLandedAt),
        new[] { typeof(FlightState), typeof(string), typeof(int), typeof(string), typeof(int), typeof(VesselType) },
        new[] { ArgumentType.Normal, ArgumentType.Normal, ArgumentType.Out, ArgumentType.Out, ArgumentType.Out, ArgumentType.Out })]
    internal static class LaunchSiteUnnamedVesselCountPatch
    {
        private static void Postfix(FlightState flightState, string landedAt,
            ref int count, ref string name, ref int idx, ref VesselType vType)
        {
            if (ParsekGameModeGate.CheckInert("LaunchSiteUnnamedVesselCountPatch.Postfix")) return;
            List<int> added = LaunchSiteUnnamedVessels.Find(flightState, landedAt, out List<LaunchSiteUnnamedVessels.Row> rows);
            if (added.Count > 0)
                LaunchSiteUnnamedVessels.Report(rows, landedAt, added, out count, out name, out idx, out vType);
        }
    }
}
