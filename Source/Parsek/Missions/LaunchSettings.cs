namespace Parsek
{
    /// <summary>
    /// What the launch choice may do for a mission, by name. Loops and supply routes follow the same
    /// rules (docs/dev/route-and-loop-rules.md); where they differ, the difference is one of these.
    /// <see cref="For"/> is the one place that reads them from the mission, so a method asks for the
    /// setting it means and never whether the mission is a route's.
    /// </summary>
    internal readonly struct LaunchSettings
    {
        private LaunchSettings(Mission mission, in UnitTiming timing)
        {
            bool route = StationLoopCancel.IsRouteBackingMissionId(mission.Id);
            CountsFromItsAnchor = !route;
            LoopsFollowStations = !timing.EarlierRules;
            ReadsStationsAsFlown = !route;
            UsesTripStations = route || LoopsFollowStations;
            MayCircle = route;
            OneShipAtATime = mission.IsRouteOwned;
            ShipsFollowTheFirst = mission.IsRouteOwned;
            TurnsGroundLaunch = StationLadder.GroundLaunchesTurn
                && (route ? mission.RouteLaunchesFromGround : LoopsFollowStations);
            TimesLoneStation = !route;
            FollowsEarlierRules = timing.EarlierRules;
            FollowsTimingOf106 = timing.IsOf106;
            TurnsPastMoons = MeetsMoonsBesideTheGround = WaitsAtAMoonOfHome = ShortensLongWaits = LandsWithItsProbes = RidesPastMoons = KeepsFarBurns = LandsAfterItsStations = FliesWithTheShipThatGoesOn = AimsBetweenItsStations = WaitsDockedAtItsMoons = WaitsAtEachStop = LeavesItsStagesFalling = !timing.IsOf106
                && !(mission.IsRouteOwned && double.IsNaN(mission.LoopRules107FromUT));
            MeetsAStationAgain = TurnsPastMoons && !timing.DocksBackAreOneStop;
            LimitsOfHome = !timing.EarlierRules && !timing.StockLimits && TurnsPastMoons;
            KeepsEarlyBurns = LeavesOutStagesNotDrawn = KnowsLoneStands = CountsLapsAsFlown = LandsWithinALap = TurnsPastMoons && !timing.EarlierRules;
            UntouchedFliesOneShip = LeavesOutOwnShips = LeavesOutPassedShips = !route && !timing.EarlierRules && !timing.IsOf106;
            FinishesOneShip = UntouchedFliesOneShip && timing.FinishesOneShip;
            ReservesLandingRoom = timing.ReservesLandingRoom;
            AnnouncesLaunches = !timing.IsTrial;
            StartsOver = timing.StartsOver;
            KeepsLaunchChain = mission.RouteCarriesLaunchChain && !timing.StartsOver;
            LaunchesFromEveryWindow = !mission.RouteCarriesLaunchChain;
        }

        /// <summary>A looped mission leaves its real start station when the next one lines up, and turns
        /// a launch from the ground to a passing station (docs/dev/route-and-loop-rules.md, 2 to 4).
        /// Off, a loop is timed as before 1.0.6, for a run that was under way when the timing changed
        /// (<see cref="UnitTiming.Earlier"/>). No route reads it.</summary>
        internal readonly bool LoopsFollowStations;

        /// <summary>The stations are those of the flight, ghosts up to the tip of their recordings: a real
        /// one that was moved or is gone never holds or stops a launch (<see cref="StationsAsFlown"/>). Off,
        /// the flight goes to the real station and waits while that one is moved.</summary>
        internal readonly bool ReadsStationsAsFlown;

        /// <summary>The launches are numbered from the mission's own switch-on. Off, they count from the
        /// base its owner saves (<see cref="Mission.RouteLadderBase"/>).</summary>
        internal readonly bool CountsFromItsAnchor;

        /// <summary>The stations of the mission's trip time its launches.</summary>
        internal readonly bool UsesTripStations;

        /// <summary>The ship may change the length of a lap between stations, for up to 2% more fuel.</summary>
        internal readonly bool MayCircle;

        /// <summary>A copy never launches before the last one has ended. A flight between planets sends a
        /// ship at every window all the same (<see cref="MissionLoopUnitBuilder.ShipsFor"/>).</summary>
        internal readonly bool OneShipAtATime;

        /// <summary>Someone counts the launches of a flight between planets, one clock at a time: its further
        /// ships wait for a word from when they count (<see cref="Mission.RouteShipsFromUT"/>), and none
        /// leaves while the recorded one still finishes a run on an earlier clock.</summary>
        internal readonly bool ShipsFollowTheFirst;

        /// <summary>A launch from the ground may turn to a station that passes over the launch
        /// site.</summary>
        internal readonly bool TurnsGroundLaunch;

        /// <summary>A flight timed by one station alone gets a schedule of its own instead of the
        /// station's period.</summary>
        internal readonly bool TimesLoneStation;

        /// <summary>The flight between planets is timed as 1.0.5 did, for a run that was under way when
        /// the timing changed (<see cref="UnitTiming.Earlier"/>): whole days of the launch planet, nothing
        /// turned, no launch timed to a moon, no kept first leg. Nor is a flight to a moon turned, or a landing waited for.</summary>
        internal readonly bool FollowsEarlierRules;

        /// <summary>The launches of 1.0.6, for a run that was under way when the rules of 1.0.7 came
        /// (<see cref="UnitTiming.AsOf106"/>): a loop from station to station stays docked at least as long as recorded.</summary>
        internal readonly bool FollowsTimingOf106;

        /// <summary>The limits that are speeds grow with the home planet (<see cref="Reaim.SpeedLimits"/>). Off for the launches of
        /// 1.0.6 and before, which knew no others, for a loop with several copies up at the update
        /// (<see cref="UnitTiming.WithStockLimits"/>), and for a supply route without a date of its own, as
        /// <see cref="TurnsPastMoons"/>.</summary>
        internal readonly bool LimitsOfHome;

        /// <summary>A flight past other planets makes a big burn it made far from all of them (<see cref="Reaim.TourKeptBurn"/>).
        /// Off for the launches of 1.0.6.</summary>
        internal readonly bool KeepsFarBurns;

        /// <summary>A flight past other planets is timed for the ship that goes on from a base it docked with, also when it lets a probe
        /// go on the way (<see cref="MissionTour.Read"/>). Off for the launches of 1.0.6, which were then timed for the base.</summary>
        internal readonly bool FliesWithTheShipThatGoesOn;

        /// <summary>A landing on another planet past a moon of it turns, with the orbits round the moon. Off for the launches of
        /// 1.0.6, and, as every rule of 1.0.7 a route shares with a loop, for a supply route without a date of its own
        /// (<see cref="Mission.LoopRules107FromUT"/>): a load gives every route one, so only a clock no save can have leaves it out.</summary>
        internal readonly bool TurnsPastMoons;

        /// <summary>A flight past other planets that touches the ground of one of them is aimed at the moon there that comes round
        /// with that ground (Ike at Duna, <see cref="Reaim.TourPlan.MoonBesideTheGround"/>), and one that only passes a moon at that
        /// moon (<see cref="Reaim.TourPlan.MoonOnlyPassed"/>). Off for the launches of 1.0.6.</summary>
        internal readonly bool MeetsMoonsBesideTheGround;

        /// <summary>A flight that stops at a moon of its home on the way to another planet stays there for as long as the way on needs,
        /// with the way to the moon timed for itself (<see cref="Reaim.TourWayThere"/>). Off for the launches of 1.0.6.</summary>
        internal readonly bool WaitsAtAMoonOfHome;

        /// <summary>A long wait of a flight that never leaves its planet lasts as long as what comes after it needs, which is timed for
        /// itself (<see cref="Reaim.TourPlan.WayOn"/>). Off for the launches of 1.0.6.</summary>
        internal readonly bool ShortensLongWaits;

        /// <summary>A flight near one planet that nothing else can time waits at each stop until the next one is in place
        /// (<see cref="Reaim.TourWayThere.SplitAtHome"/>). Off for the launches of 1.0.6.</summary>
        internal readonly bool WaitsAtEachStop;

        /// <summary>A flight to another planet leaves at its own hour also when a stage it dropped still falls when the mission ends
        /// (<see cref="Reaim.OrbitDepartureTurn.EligibilityInputs.LeavesAFallBehind"/>). Off for the launches of 1.0.6: they keep whole
        /// days of their planet, and the wait at its edge, for the stage.</summary>
        internal readonly bool LeavesItsStagesFalling;

        /// <summary>A dock back at the same station after a flight to another body is a stop of its own, timed for itself
        /// (<see cref="MissionTrip.BackAtDestinationIndex"/>). Off for the launches of 1.0.6, which knew the first dock alone,
        /// and for a flight no launch can be timed to all of them (<see cref="UnitTiming.WithDocksBackAsOneStop"/>).</summary>
        internal readonly bool MeetsAStationAgain;

        /// <summary>A landing on the launch planet after two stations or more waits in its last orbit until its place is back
        /// under the ship (<see cref="StationLadderInput.Landing"/>). Off for the launches of 1.0.6.</summary>
        internal readonly bool LandsAfterItsStations;

        /// <summary>A flight to stations round several moons of another planet stays docked at each until the next moon and its
        /// station are in place (<see cref="MoonsArrivalAim.TryWaitDocked"/>). Off for the launches of 1.0.6: they wait at the
        /// planet's edge for all of them together.</summary>
        internal readonly bool WaitsDockedAtItsMoons;

        /// <summary>A flight between a station of a moon and one of its planet, on the way to another planet, changes its course once
        /// on the way where the two and the moon line up too seldom (<see cref="Reaim.AimedLeg"/>). Off for the launches of
        /// 1.0.6: they fly as recorded.</summary>
        internal readonly bool AimsBetweenItsStations;

        /// <summary>A landing on another planet turns too when a probe recorded against an earlier recording of the ship, or a
        /// stage whose predicted path leaves the planet after the flight, comes down with it
        /// (<see cref="Reaim.OrbitArrivalTurn.LandingEligibilityInputs.FollowsAnchorsThroughSplits"/>), and an arrival that
        /// stays in orbit turns with its company there (<see cref="Reaim.OrbitArrivalTurn.EligibilityInputs.TurnsCompanions"/>). Off for the
        /// launches of 1.0.6.</summary>
        internal readonly bool LandsWithItsProbes;

        /// <summary>On a landing on another planet past a moon of it, what the ship lets go after that moon goes along on its new coast
        /// (<see cref="MoonBends.Rider"/>), so the ship has the whole way to the ground to come back to its recorded path. Off for the
        /// launches of 1.0.6: the ship is back on that path before it lets anything go.</summary>
        internal readonly bool RidesPastMoons;

        /// <summary>A loop whose interval nobody set sends its next ship when the last one has ended. Off, it sends one
        /// every 10 s or up to 20 at once, as before 1.0.7. A route's owner always sets the interval.</summary>
        internal readonly bool UntouchedFliesOneShip;

        /// <summary>The launches of a tour finish the run of the one ship it sent at a time before 1.0.7
        /// (<see cref="UnitTiming.FinishingOneShip"/>).</summary>
        internal readonly bool FinishesOneShip;

        /// <summary>A ship or a kerbal that came with the flight is no station its launches wait for
        /// (<see cref="OwnShips"/>). Off for a route, which names its stations by its stops, and before 1.0.7.</summary>
        internal readonly bool LeavesOutOwnShips;

        /// <summary>A loop that docks with one station alone is timed by it, whatever other vessels it was recorded beside
        /// (<see cref="MissionLoopUnitBuilder.TryTimeByItsOneStation"/>). Off for a route, whose stops say it already, and before
        /// 1.0.7.</summary>
        internal readonly bool LeavesOutPassedShips;

        /// <summary>A flight home from a moon with a big burn soon after it left is aimed on the coast after that burn
        /// (<see cref="MoonBend.Burn"/>). Off before 1.0.7: such a flight waits for the moon to come back.</summary>
        internal readonly bool KeepsEarlyBurns;

        /// <summary>A stage that no launch draws, let go before the part the mission flies or after it, or by a ship it leaves
        /// out, has no say in the launches (<see cref="MissionLoopUnitBuilder.CollectLoopRiders"/>). Off before 1.0.7.</summary>
        internal readonly bool LeavesOutStagesNotDrawn;

        /// <summary>A landed vessel left alone, on record with its place alone, is known to stand there. Off
        /// before 1.0.7: it counts as one that flies on beside the ship.</summary>
        internal readonly bool KnowsLoneStands;

        /// <summary>The laps a launch may leave out are counted on the orbits they were flown on, not on the first one alone
        /// (<see cref="Parsek.Reaim.ReaimLoiterCompressor.DetectRuns"/>). Off before 1.0.7: those launches and
        /// the ship under way are worked out again from the laps they left with.</summary>
        internal readonly bool CountsLapsAsFlown;

        /// <summary>A landing on another planet from a level orbit comes down within one lap
        /// (<see cref="Parsek.Reaim.DestinationLoiterTrim.LevelOrbit"/>). Off before 1.0.7: the ship then stays for as many laps
        /// as make its wait at the edge shortest.</summary>
        internal readonly bool LandsWithinALap;

        /// <summary>Launches skip windows until a landing's wait at the target fits between them.</summary>
        internal readonly bool ReservesLandingRoom;

        /// <summary>The launches found are kept as announced ones; off for a unit worked out only to be
        /// read.</summary>
        internal readonly bool AnnouncesLaunches;

        /// <summary>The launches take over from an earlier clock (<see cref="UnitTiming.StartsOver"/>).</summary>
        internal readonly bool StartsOver;

        /// <summary>The launches are counted on from the chain the mission carries. A chain that takes over
        /// from an earlier clock starts at its first launch, whatever its cursors count: they are the earlier
        /// clock's (<see cref="UnitTiming.StartsOver"/>).</summary>
        internal readonly bool KeepsLaunchChain;

        /// <summary>A run longer than the time between two windows leaves at each of them, several in the
        /// air at once.</summary>
        internal readonly bool LaunchesFromEveryWindow;

        /// <summary>The settings of <paramref name="mission"/> for one build of its unit; all off for
        /// null. Pure.</summary>
        internal static LaunchSettings For(Mission mission, in UnitTiming timing = default)
            => mission == null ? default : new LaunchSettings(mission, timing);
    }
}
