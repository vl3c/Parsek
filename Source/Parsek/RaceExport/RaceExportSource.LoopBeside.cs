using System;
using System.Collections.Generic;

namespace Parsek
{
    internal sealed partial class RaceExportSource
    {
        /// <summary>The flight that left a vessel of the game where it stands, by its id and launch; null for none.</summary>
        internal delegate string LeftBy(uint vesselPid, string launchGuid);

        private static string LeftByAFlight(uint vesselPid, string launchGuid)
        {
            string left = null;
            double since = double.NegativeInfinity;
            foreach (StandWindow window in StandWindowQuery.Live())
            {
                Recording rec = window.Flight;
                if (rec.VesselPersistentId != vesselPid || VesselLaunchIdentity.GuidsConclusivelyDiffer(rec.RecordedVesselGuid, launchGuid) || !(window.FromUT > since))
                    continue;
                left = rec.RecordingId;
                since = window.FromUT;
            }
            return left;
        }

        // The place of the side among those of the ship, from 1; 0 for none.
        private static int BesideOf(StandingLoopWayShip ship, StandingLoopLaunch launch, List<LaunchSide> told, LaunchSide side, LeftBy leftBy)
        {
            if (side == null)
                return 0;
            int at = told.IndexOf(side);
            if (at >= 0)
                return at + 1;
            int from = BesideOf(ship, launch, told, side.From, leftBy);
            told.Add(side);
            var beside = new StandingLoopBeside
            {
                RecordingId = side.IsElsewhere ? null : leftBy(side.StationPid, side.StationGuid), Orbit = OrbitOf(launch, side.StationOrbit), ByShipsClock = side.ByShipsClock, From = from,
                ComesFromUT = Known(side.ComesFromUT), ComesUntilUT = Known(side.ComesUntilUT), LeavesFromUT = Known(side.LeavesFromUT), LeavesUntilUT = Known(side.LeavesUntilUT),
                Then = side.StationThen, ThenX = side.StationThenOffset.x, ThenY = side.StationThenOffset.y, ThenZ = side.StationThenOffset.z,
                SlidesFromUT = Known(side.SlidesFromUT), SlidesUntilUT = Known(side.SlidesUntilUT), SlidesBack = side.SlidesBack, Aside = side.Aside, WayIn = side.WayIn, AheadSeconds = Known(side.AheadSeconds),
            };
            beside.Places.AddRange(side.Places.ConvertAll(Told));
            beside.Along.AddRange(side.Along.ConvertAll(Told));
            ship.Besides.Add(beside);
            return told.Count;
        }

        private static StandingLoopPlace Told(PlaceBeside p) => new StandingLoopPlace
        {
            RecordedUT = p.RecordedUT, X = p.Offset.x, Y = p.Offset.y, Z = p.Offset.z,
            RotationX = p.Rotation.x, RotationY = p.Rotation.y, RotationZ = p.Rotation.z, RotationW = p.Rotation.w,
        };

        private static double? Known(double ut) => double.IsNaN(ut) ? (double?)null : ut;
    }
}
