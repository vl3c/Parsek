namespace Parsek
{
    /// <summary>Why a method of <see cref="MissionLoopUnitBuilder.LaunchMethods"/> is not for a flight: the words of the
    /// <c>Launch plan:</c> log line. The numbers behind one are in the method's own line.</summary>
    internal static class LaunchRefusals
    {
        // Both stations line up.
        internal const string NoDestinationStation = "no-destination-station";
        internal const string StartsAtNoStation = "starts-at-no-station";
        internal const string StationsNotTimed = "stations-not-timed";
        // The same for a loop.
        internal const string TripNotRead = "trip-not-read";
        internal const string CopiesOverlap = "copies-overlap";
        internal const string MoreThanTwoStations = "more-than-two-stations-to-meet";
        internal const string StationRoundTheSun = "station-round-the-sun";

        // Both kinds of launch that count from a route's chain base.
        internal const string BaseDeferred = "base-deferred";
        internal const string NoSchedule = "no-schedule";

        // Ground launch turned to the station.
        internal const string GroundLaunchNotTurned = "ground-launch-not-turned";
        internal const string NotGroundToOneStation = "not-ground-to-one-station";
        internal const string StationNotLocked = "station-not-locked";
        internal const string DockedTimeLeftOut = "docked-time-left-out";
        internal const string LeavesTheBody = "leaves-the-body";
        internal const string BodyTurningUnknown = "body-turning-unknown";
        internal const string NoPassOverTheSite = "no-pass-over-the-site";
        internal const string RarerThanWaiting = "rarer-than-waiting";

        // From station to station with the ground on the way.
        internal const string NoGroundOnTheWay = "no-ground-between-its-stations";
        internal const string MoreOftenAsLaunched = "launches-more-often-with-the-turn-of-its-launch";

        // From a station down to the ground.
        internal const string MeetsAStationLater = "meets-a-station-later";

        // A longer low orbit on the way to the station.
        internal const string NoLowOrbit = "no-low-orbit-to-wait-in";
        internal const string BackToThePlanet = "comes-back-to-the-planet";
        internal const string OtherShipInOrbit = "another-ship-in-orbit";
        internal const string FliesOnToAnotherStation = "flies-on-to-another-station";
        internal const string NoSooner = "no-sooner-by-a-longer-low-orbit";

        // Turned to a moon.
        internal const string TimedAsBefore = "timed-as-before";
        internal const string StartsAtStation = "starts-at-a-station";
        internal const string MeetsStationInOrbit = "meets-a-station-in-orbit";
        internal const string NotAPlanetAndItsMoon = "not-a-planet-and-its-moon";
        internal const string MoonOutOfPlace = "moon-out-of-place";
        internal const string EndsDoNotMeet = "planet-and-moon-do-not-meet";
        internal const string FliesOnBeside = "flies-on-beside";
        internal const string StationOutOfReach = "station-out-of-reach";
        internal const string SeveralAtOnce = "several-at-once";

        // Whole periods.
        internal const string ToAnotherPlanet = "to-another-planet";
        internal const string StationNotUsable = "station-not-usable";
        internal const string NoCommonPeriod = "no-common-period";

        // Between planets.
        internal const string ForcedFaithful = "forced-faithful";
        internal const string NoPlanetTransfer = "no-planet-transfer";
        internal const string NoTransferWindows = "no-transfer-windows";

        // A tour. The reader's own words follow it (MissionTour, TourPlan).
        internal const string MeetsAStation = "meets-a-station";
        internal const string Direct = "direct";
        internal const string NoLongWait = "no-long-wait";
        internal const string WaitsAtItsStops = "waits-at-its-stops";
        internal const string WaitsAtOneStopOnly = "waits-at-one-stop-only";
        internal const string NoLaunchPastTheWait = "no-launch-with-a-shorter-wait";
        internal const string LaunchesWhileOneIsUnderWay = "launches-while-one-is-under-way";
    }
}
