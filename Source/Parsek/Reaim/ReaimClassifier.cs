using System;
using System.Collections.Generic;

namespace Parsek.Reaim
{
    // Classifies a recorded mission's on-rails SOI-segment chain into the re-aim phase model
    // (docs/dev/plans/reaim-interplanetary-transfers.md, Phase 2). PURE: operates on the recording's
    // OrbitSegments + the IBodyInfo seam (reuses the salvaged AncestorChain / TryFindCommonAncestor),
    // so it is fully unit-testable with synthetic segment chains.
    //
    // Per the design review: re-aim engages ONLY for a cross-parent, SINGLE-HOP mission that actually
    // recorded its heliocentric coast as a common-ancestor-bodied OrbitSegment (on-rails, i.e. the
    // player time-warped through it). A same-parent target, a missing heliocentric leg (never warped /
    // background coast), a deep chain (target not a direct child of the common ancestor, e.g. Ike via
    // Duna), or a multi-hop chain are all NOT supported in v1 -> the classifier returns
    // Supported=false and the mission stays on the existing faithful path (never half-applied).

    internal struct ReaimMissionPlan
    {
        public bool Supported;
        public string Reason;            // why unsupported (diagnostic), or null when Supported

        public string LaunchBody;        // earliest recorded body
        public string TargetBody;        // the cross-parent destination (first body after S2)
        public string CommonAncestor;    // the heliocentric-leg body (LCA of launch + target)

        public OrbitSegment ParkingOrbit;     // S0 tail: last launch-body orbit before the heliocentric leg
        public OrbitSegment HeliocentricLeg;  // S2: the common-ancestor-bodied transfer coast
        /// <summary>The recorded transfer went so fast that it would have left the Sun. Only then may a window's own
        /// path do that; otherwise such a path is a sign of a window that does not line up.</summary>
        internal bool MayLeaveTheSun => HeliocentricLeg.eccentricity >= 1.0;
        public OrbitSegment ArrivalLeg;       // S3: first target-body orbit after S2

        public double RecordedDepartureUT;     // transfer-run start: the launch-body SOI exit for a direct
                                               // transfer, or the trans-target burn for a heliocentric park
        public double RecordedArrivalUT;       // S2 end   = target SOI entry
        public double RecordedTransferTofSeconds; // S2 duration (a nudge seed; the window solves its own tof)

        // The launch-body SOI EXIT UT: the start of the first common-ancestor (Sun) segment, i.e. the
        // moment the recorded trajectory leaves the launch-body SOI for the heliocentric leg. This is the
        // boundary the per-loop launch-alignment repay hold is inserted at (docs/dev/design-reaim-launch-hold-seam.md).
        // For a HELIOCENTRIC PARKING departure (DepartedFromHeliocentricPark==true, e.g. s15) this is
        // BEFORE RecordedDepartureUT (the trans-target burn from the park); the park + its burn are inertial
        // (rotation-independent) and lie AFTER the SOI exit, so the repay belongs at the SOI exit, not the
        // departure burn. For a direct transfer the two coincide.
        public double RecordedSoiExitUT;

        // True when the transfer departs not from the launch-body SOI exit but from a HELIOCENTRIC
        // PARKING orbit (a two-burn departure: escape into a near-circular solar orbit co-orbital with
        // the launch body, coast >= 1 full heliocentric revolution, then burn for the target). The
        // transfer fields above are unchanged (the transfer leg, not the park, is re-aimed); this flag
        // is purely diagnostic so the ReaimDiag log shows WHY a Sun-predecessor mission engaged.
        public bool DepartedFromHeliocentricPark;

        // Set on a flight that burned for its target on the way round the Sun (KeptFirstLeg, plan
        // plan-reaim-two-arc-trips.md): the Sun orbits before that burn, flown as recorded.
        // RecordedDepartureUT is then the burn. Null on every other plan.
        public KeptFirstLeg KeptLeg;

        // The laps and turns the unit's clock leaves out, stamped by MissionLoopUnitBuilder with the piece digests; only
        // the ships left behind read them (LeftBehindShips).
        public IReadOnlyList<KeptFirstLeg.LeftOutTurns> ClockCuts;

        // Set by MissionLoopUnitBuilder when the flight round the common ancestor is in more than one recording
        // (TryReadCutTransfer): the recordings that share it. Null on every other plan.
        public ReaimFlightRows FlightRows;

        // True on a parking-orbit departure whose arrival no descent trigger times: the clock then plays the
        // arrival at its recorded times, so each window solves its transfer for the recorded flight time
        // first and the drawn arrival stays in step with it. Stamped by MissionLoopUnitBuilder
        // (where the recorded leg is under one revolution). False = the geometric time, the trigger's contract.
        public bool ParkingKeepsRecordedFlightTime;

        // S4 arrival re-stitch eligibility (docs/dev/plans/reaim-s4-arrival-restitch.md). NOT set by
        // the classifier: MissionLoopUnitBuilder stamps it true ONLY inside the descent-trigger engage
        // success block (the Supported single-destination LANDING profile), then stores the stamped
        // plan in the LoopUnit the resolver reads. Default false => ReaimPlaybackResolver never
        // computes the arrival-chain rotation, byte-identical to the shipped behavior for orbit-only
        // arrivals, station docks, Drop mode, unsupported destinations, and declined trigger shapes.
        public bool ArrivalRestitchEligible;

        // Orbit-arrival turn (todo REAIM-SOI-EDGE-ARRIVAL-JUMP): stamped by MissionLoopUnitBuilder
        // when the transfer member's arrival STAYS IN ORBIT at the target and nothing else of the
        // unit lives in the destination system after the arrival (OrbitArrivalTurn.DecideEligibility).
        // When set, ReaimPlaybackResolver solves each window's heliocentric leg to the target's SOI
        // shell and turns the recorded arrival chain about the target's spin axis to meet it.
        // Separate from ArrivalRestitchEligible (that flag means "the descent trigger engaged").
        // Default false => today's look (transfer to the target's centre, the jump at the seam).
        public bool OrbitArrivalTurnEligible;

        // The first failing eligibility reason when OrbitArrivalTurnEligible is false after the
        // stamp ran (null when it never ran). Diagnostic only.
        public string OrbitArrivalTurnDecline;

        // Landing arrival turn (W1 landings PR E1, OrbitArrivalTurn.DecideLandingEligibility):
        // stamped by MissionLoopUnitBuilder when a looped DIRECT landing may turn its arrival by
        // psi_N and wait psi_N / 360 of a target day longer at the SOI edge, so the body-fixed
        // descent lands on its recorded spot. When set, ReaimPlaybackResolver solves the SOI shell
        // like an orbit arrival and the unit carries an ArrivalTurnSource reading the same window
        // answer. Exclusive with OrbitArrivalTurnEligible (that one refuses a landing). Default
        // false => today's look (the arrival hold alone, on the recorded spot).
        public bool LandingTurnEligible;

        // The moon of the target the flight ends at, the last one of several (OrbitArrivalTurn.DecideMoonArrival): its orbits turn with
        // the target's, and the clock waits by the moon's own way round instead of the target's day. Set only
        // with LandingTurnEligible; null on a flight that ends at the target itself.
        public string ArrivalMoon;
        // The moon of the target that ArrivalMoon goes round, on a flight that ends at a moon of a moon; else null.
        public string ArrivalOuterMoon;

        // The moons of the target a landing passes on its way in, in the order it comes to them: their orbits turn with
        // the target's, but the clock still waits for the landing place (ArrivesOffTheGround stays false). Set only with
        // LandingTurnEligible; null on every other flight.
        public string[] PassedMoons;

        // The arrival turns only by the rules of 1.0.7: a probe or stage that comes down with it (LandingRiderOutcome.NeedsRulesOf107),
        // or company of a ship that stays in orbit, kept it from turning before. Moves nothing by itself.
        public bool LandsWithItsProbes;

        /// <summary>The recordings of the ships and stages left in orbit round the launch planet or a moon of it, which go
        /// on along their orbits by the live time once the ship has left (GhostPlaybackLogic.LeftAtHomeLeadSeconds);
        /// null for none. Runtime-only.</summary>
        internal LeftAtHome GoOnAtHome;

        /// <summary>The laps and turns a ship left behind runs on over (<see cref="ClockCuts"/>): for one that goes on by the
        /// live time from the exit on, only those before it. Its lead takes in the later ones. Pure.</summary>
        internal IReadOnlyList<KeptFirstLeg.LeftOutTurns> ClockCutsOf(string recordingId)
        {
            if (ClockCuts == null || recordingId == null || GoOnAtHome?.Ids.Contains(recordingId) != true)
                return ClockCuts;
            var before = new List<KeptFirstLeg.LeftOutTurns>();
            foreach (KeptFirstLeg.LeftOutTurns cut in ClockCuts)
                if (cut.StartUT < RecordedSoiExitUT)
                    before.Add(cut);
            return before;
        }

        // The real station round the target the flight docks with (OrbitArrivalTurn.DecideStationArrival): the clock
        // waits by its lap instead of the target's day. Set only with LandingTurnEligible; 0 on every other flight.
        public uint ArrivalStationPid;
        // That station's own orbit, set with ArrivalStationPid.
        internal StationLap ArrivalLap;
        /// <summary>How long after the recorded dock that station passes its place, within half a lap.</summary>
        internal double ArrivalStationLateSeconds;
        // The recordings of that station, and whether it was moved or lost since: the arrival then meets the recorded one.
        internal HashSet<string> ArrivalStationRecordings;
        internal bool ArrivalStationAsRecorded;

        /// <summary>A stretch flown beside that station while the real one stands where the window needs it;
        /// <paramref name="missesTheNext"/> for a window that finds <see cref="NextStation"/> elsewhere.</summary>
        internal bool IsBesideTheArrivalStation(TrackSection section, long window, bool missesTheNext)
            => ArrivalStationPid != 0 && !ArrivalStationAsRecorded && (section.anchorVesselId == ArrivalStationPid
                || (section.anchorRecordingId != null && ArrivalStationRecordings.Contains(section.anchorRecordingId)))
                || !missesTheNext && NextStation != null && !NextStation.AsRecorded && NextStation.IsBeside(section)
                || MoonStationBeside(section) is StationMetNext at && !at.AsRecorded && MeetsMoonStation(at.Pid, window);

        private StationMetNext MoonStationBeside(TrackSection section)
            => MoonStations == null ? null : System.Array.Find(MoonStations, s => s.IsBeside(section));

        // The station round the same target the flight goes on to from that one, and that every launch waits for docked
        // there; null for none.
        internal StationMetNext NextStation;

        // The stations round moons of the target that a launch can have in place: with several moons those MoonAim names for
        // it (IMoonStationsInWindow), with one moon always (StationMetNext.InPlaceAtEveryLaunch).
        // Null for none.
        internal StationMetNext[] MoonStations;

        // A supply route's flight: no ship leaves for a window that does not find all of them in place.
        internal bool SkipsMissedStations;

        /// <summary>Whether loop window <paramref name="window"/> finds station <paramref name="pid"/> in place, when it is
        /// one of those; true for any other station.</summary>
        internal bool MeetsMoonStation(uint pid, long window)
            => MoonStations == null || !System.Array.Exists(MoonStations, s => s.Pid == pid && !s.InPlaceAtEveryLaunch)
                || (MoonAimIn(window) as IMoonStationsInWindow)?.MeetsStation(pid) == true;

        /// <summary>The same for all of them.</summary>
        internal bool MeetsAllMoonStations(long window)
        {
            for (int i = 0; MoonStations != null && i < MoonStations.Length; i++)
                if (!MeetsMoonStation(MoonStations[i].Pid, window))
                    return false;
            return true;
        }

        /// <summary>The real stations a launch is timed to after its arrival.</summary>
        internal bool ArrivesAtStations => ArrivalStationPid != 0 || MoonStations != null;

        // What such an arrival turns about when that orbit is tilted: its normal; null for the target's pole.
        internal LaunchTurnAxis ArrivalAxis => ArrivalLap?.Axis;

        /// <summary>The arrival is timed to a moon of the target or a station round it, not to the target's own
        /// ground.</summary>
        internal bool ArrivesOffTheGround => ArrivalMoon != null || ArrivalStationPid != 0;

        // The ships' last coasts are aimed at that moon, or at all of several, again in every window; null for a
        // moon a turn alone leads to.
        internal IMoonAim MoonAim;

        /// <summary>Laps left out of the parking orbit at the target as its ground sees them
        /// (<see cref="DestinationLoiterTrim.LevelOrbit.CutOverTheGround"/>); null for none.</summary>
        internal GhostPlaybackLogic.LoopCut? CutOverTheGround;

        /// <summary><see cref="DestinationLoiterTrim.LevelOrbit.CoastAfterIt"/>.</summary>
        internal OrbitSegment? CoastAfterTheCut;

        /// <summary>The flight docks with that station first and goes on to the moon, to a second station
        /// (<see cref="NextStation"/>) or down to the ground (<see cref="LandsFromUT"/>), from there: the clock waits a second
        /// time, with the ship docked, until that one is in place (<c>IDockedWait</c>).</summary>
        internal bool WaitsDockedAtItsStation => MoonAim != null && ArrivalStationPid != 0 && !MeetsItsMoonFirst;

        /// <summary>Set on a flight that waits docked at that station until its landing place on the target has come round
        /// (<c>GroundWaitArrivalAim</c>): the recorded instant from which everything is drawn over the ground it was recorded
        /// over. Up to there the arrival is turned with the station, and the ground has no part in it.</summary>
        internal double? LandsFromUT;

        /// <summary>The flight passes <see cref="ArrivalMoon"/> on its way to that station: the clock waits for the moon, and
        /// each window takes a turn that has the station there too.</summary>
        internal bool MeetsItsMoonFirst;

        /// <summary>That aim in loop window <paramref name="window"/>; null without one.</summary>
        internal IMoonWindowAim MoonAimIn(long window) => MoonAim?.InWindow(LandingHold.ArrivalShiftSeconds(window));

        /// <summary>The bodies whose orbits window <paramref name="window"/>, whose arrival is turned by
        /// <paramref name="psiDeg"/>, turns.</summary>
        internal TurnedBodies ArrivalBodiesAt(long window, double psiDeg)
            => MoonAimIn(window)?.BodiesAt(TargetBody, psiDeg)
                ?? (PassedMoons != null ? PassedBodies() : new TurnedBodies(TargetBody, ArrivalMoon) { Axis = ArrivalAxis });

        // Each moon's orbits by as much as the target's.
        private TurnedBodies PassedBodies()
        {
            var others = new System.Collections.Generic.KeyValuePair<string, double>[PassedMoons.Length - 1];
            for (int i = 0; i < others.Length; i++)
                others[i] = new System.Collections.Generic.KeyValuePair<string, double>(PassedMoons[i + 1], 0.0);
            return new TurnedBodies(TargetBody, PassedMoons[0], otherMoons: others.Length == 0 ? null : others);
        }

        /// <summary>How much further window <paramref name="window"/>, whose arrival is turned by <paramref name="psiDeg"/>,
        /// turns the way on from an orbit it waits in, and from when (<see cref="IMoonWindowAim.WayOnExtraDegrees"/>).</summary>
        internal double WayOnExtraDegreesAt(long window, double psiDeg, out double fromUT)
        {
            fromUT = double.NaN;
            return MoonAimIn(window)?.WayOnExtraDegrees(psiDeg, out fromUT) ?? 0.0;
        }

        /// <summary>The same for a flight that waits docked at several stations round its moons (<see cref="IMoonWaysOn"/>); null
        /// for every other.</summary>
        internal System.Collections.Generic.IReadOnlyList<WayOn> WaysOnAt(long window, double psiDeg)
            => MoonAim == null ? null : (MoonAimIn(window) as IMoonWaysOn)?.WaysOn(psiDeg);

        /// <summary>The bodies whose orbits a turned launch turns: the planet, on a flight that starts at
        /// <paramref name="launchMoon"/> that moon, and the one it goes round itself.</summary>
        internal TurnedBodies LaunchBodies(string launchMoon)
            => new TurnedBodies(LaunchBody, MoonTurnEligible ? launchMoon : null,
                outerMoon: MoonTurnEligible && MoonExitAim?.Inner != null ? MoonExitAim.MoonName : null);

        // The first failing reason when LandingTurnEligible is false after the stamp ran (null
        // when it never ran). Diagnostic only.
        public string LandingTurnDecline;

        // Set with LandingTurnEligible: the clock terms a window's way in has to cancel when it is turned
        // to its landing place and nothing waits (LandingAim). Default: every window waits at the edge.
        public LandingTurnHold.Terms LandingHold;

        // Departure turn (OrbitDepartureTurn.DecideEligibility, plan-reaim-departure-restitch.md
        // section 6): stamped by MissionLoopUnitBuilder after every hold of the unit is settled, when
        // each window's launch-side orbits may turn by psiD about the launch planet's axis and the
        // launch move to when the planet stands psiD further round. Independent of both arrival stamps.
        public bool DepartureTurnEligible;

        // The first failing reason when DepartureTurnEligible is false after the stamp ran (null when
        // it never ran). Diagnostic only.
        public string DepartureTurnDecline;

        // True on an eligible unit that never touches the launch planet's ground or air: nothing there has
        // to line up with the planet's spin, so the turn moves no launch and nothing waits for it. The
        // recorded samples take the turn themselves (LaunchSideTurn).
        public bool DepartureTurnInPlace;

        // The same turn on a flight that starts at a moon of the launch planet (MoonLaunchTurns): its
        // launch time carries the turn, not a wait before the exit, so it is a decision of its own.
        // Exclusive with DepartureTurnEligible, which refuses a launch moon.
        public bool MoonTurnEligible;

        /// <summary>Why it is not, for the build that asks (a reason token); null while it is or was never asked.</summary>
        public string MoonTurnDecline;

        // Set on an eligible unit whose moon goes round a tilted orbit: its windows then turn about that
        // orbit's normal, not the planet's pole. Null everywhere else.
        public LaunchTurnAxis MoonTurnAxis;

        // Set on an eligible unit whose moon no turn carries along: its windows turn about the planet's pole and
        // its ships are aimed on the way from the moon's edge. Null everywhere else.
        public MoonLaunchAim MoonExitAim;

        // With MoonTurnAxis, how far past its recorded place the moon stands for the departure being solved
        // (ReaimPlaybackResolver.SolveMoonTurnAt sets it on its own copy). Never on a unit's plan, so not in
        // the window digest.
        public double MoonStandsDegrees;

        // On such a copy too: the launch time already fixes the turn (a launch from the ground of a turning
        // moon), so the window is solved from where the ship leaves, not for the turn it would like.
        public bool MoonTurnFixed;

        // On such a copy too, else null: another way in to the target's moon is not looked for, and noted here where
        // one was asked for.
        public MoonWayLeftOut LeavesOutTheMoonWay;

        // True when an eligible unit's window 0 must keep today's departure
        // (OrbitDepartureTurn.FirstCopyHasRoom is false). Every later window is free of it.
        public bool DepartureTurnNoRoomBeforeFirst;

        // The first copy's launch displacement (anchor minus span start) an eligible unit's untouched
        // launch advance is worked out from; NaN on a pad-snapped unit, whose untouched advance is 0.
        // For the engaged line only: every clock reads the loop unit.
        public double DepartureTurnLaunchOffsetSeconds;

        // The recorded UT every window waits its early launch out at, turned or not
        // (OrbitDepartureTurn.LaunchHoldUT); NaN on a unit that never launches early, or whose wait has
        // to stand on the exit. The builder hands it to every clock as the unit's RecordedSoiExitUT.
        public double DepartureTurnHoldUT;

        // The loop riders (dropped stages) of a landing-turn plan whose orbit pieces on the target
        // follow the ship (OrbitArrivalTurn.ClassifyLandingRider, todo
        // REAIM-LANDING-DROPPED-STAGE-TURN); null or empty when none or not eligible. Carried to the
        // unit's ArrivalTurnSource. Not in the window digest: a rider moves no clock and no solve.
        public string[] LandingTurnRiderIds;

        // The later pieces of the transfer member's vessel line at the target (W1 step D, todo
        // REAIM-LATER-PIECE-TURN; OrbitArrivalTurn.IdentifyLaterPieces) and whether their use's switch
        // is on for this unit; null when the plan never reached the turn decisions. Not in the window
        // digest: with the switch off it moves no clock and no solve.
        public LaterPieceSet LaterPieces;

        // The launch end's twin (OrbitDepartureTurn.IdentifyLaunchPieces, plan
        // plan-reaim-departure-restitch.md, P4): every other member and every dropped stage with
        // orbits about the launch planet, turned by the window's psiD; null when the departure turn is
        // not eligible. Not in the window digest: a piece turns by the transfer member's solve and
        // moves none, and its own segments key its own entry (LaterPieceSet.TryGetSubstitutedPiece).
        public LaterPieceSet LaunchPieces;

        /// <summary>The recordings flown before the undock on a flight that goes up from the ground to a station first
        /// (<see cref="ClimbToStation"/>): turned as far as the ground is at that launch, whatever the transfer does. Null
        /// on every other unit.</summary>
        public LaterPieceSet ClimbPieces;

        /// <summary>True when either piece set is substituted at playback.</summary>
        internal bool SubstitutesPieces
            => (LaterPieces != null && LaterPieces.SwitchOn) || (LaunchPieces != null && LaunchPieces.SwitchOn)
                || (ClimbPieces != null && ClimbPieces.SwitchOn);

        /// <summary>The switched-on set that turns <paramref name="recordingId"/> (no recording is in
        /// both: <see cref="OrbitDepartureTurn.IdentifyLaunchPieces"/>), with its cache digest and
        /// recording; false for every other recording.</summary>
        internal bool TryGetSubstitutedPiece(
            string recordingId, out LaterPieceSet set, out ulong digest, out Recording piece)
        {
            set = LaterPieces;
            if (set != null && set.TryGetSubstitutedPiece(recordingId, out digest, out piece))
                return true;
            set = LaunchPieces;
            if (set != null && set.TryGetSubstitutedPiece(recordingId, out digest, out piece))
                return true;
            set = ClimbPieces;
            if (set != null && set.TryGetSubstitutedPiece(recordingId, out digest, out piece))
                return true;
            set = null;
            digest = 0UL;
            piece = null;
            return false;
        }

        internal static ReaimMissionPlan Unsupported(string launchBody, string reason)
        {
            return new ReaimMissionPlan { Supported = false, LaunchBody = launchBody, Reason = reason };
        }
    }

    internal static partial class ReaimClassifier
    {
        /// <summary>
        /// The missing-heliocentric-leg decline, verbatim. Hoisted to a constant so the
        /// split-sibling diagnostic (<see cref="ReaimSplitSiblingDiag"/>) can RECOGNIZE this
        /// decline class without duplicating the literal - the two cannot drift apart. The text
        /// itself is unchanged and grep-stable (KSP.log readers and the committed harness lanes
        /// match it); changing it is a log-contract change, not a refactor.
        /// </summary>
        internal const string MissingHeliocentricLegReason =
            "no heliocentric (common-ancestor) leg recorded - never warped through the coast, "
            + "or background; staying faithful";

        /// <summary>
        /// Classifies a recording's non-predicted OrbitSegments into the re-aim phase model. Pure.
        /// Returns Supported=true only for a cross-parent single-hop mission with a recorded
        /// heliocentric (common-ancestor) leg, a parking orbit, and a direct-child arrival; every
        /// other shape returns Supported=false with a reason (caller keeps the faithful path).
        /// With <paramref name="keepFirstLeg"/> a flight that burned for its target on the way round the Sun
        /// is supported too, with its <see cref="ReaimMissionPlan.KeptLeg"/> set, and so is one whose transfer took more
        /// than a turn: that is kept up to the end of its whole turns, where its departure then stands.
        /// </summary>
        internal static ReaimMissionPlan Classify(
            IReadOnlyList<OrbitSegment> orbitSegments, IBodyInfo bodyInfo, bool keepFirstLeg = false)
        {
            if (orbitSegments == null || bodyInfo == null)
                return ReaimMissionPlan.Unsupported(null, "no segments / body info");

            // Non-predicted segments in recorded-UT order (predicted ballistic tails are not real legs).
            var segs = new List<OrbitSegment>();
            for (int i = 0; i < orbitSegments.Count; i++)
            {
                OrbitSegment s = orbitSegments[i];
                if (!s.isPredicted && !string.IsNullOrEmpty(s.bodyName))
                    segs.Add(s);
            }
            if (segs.Count == 0)
                return ReaimMissionPlan.Unsupported(null, "no usable orbit segments");
            segs.SortCounted((a, b) => a.startUT.CompareTo(b.startUT));

            string launchBody = segs[0].bodyName;

            // The heliocentric leg is the first segment whose body is a STRICT ancestor of the launch
            // body (e.g. the Sun for Kerbin). Its presence is what proves the player time-warped
            // through the coast (on-rails capture); without it re-aim cannot engage (review C1/A/m4).
            var launchAncestors = new HashSet<string>(MissionPeriodicity.AncestorChain(launchBody, bodyInfo));
            launchAncestors.Remove(launchBody); // strict ancestors only
            int helioIdx = -1;
            for (int i = 0; i < segs.Count; i++)
            {
                if (launchAncestors.Contains(segs[i].bodyName))
                {
                    helioIdx = i;
                    break;
                }
            }
            if (helioIdx < 0)
                return ReaimMissionPlan.Unsupported(launchBody, MissingHeliocentricLegReason);

            string commonAncestor = segs[helioIdx].bodyName;

            // Parking orbit = the last launch-body orbit before the heliocentric leg (the S0 tail the
            // synthesized ejection departs from).
            int parkingIdx = -1;
            for (int i = helioIdx - 1; i >= 0; i--)
            {
                if (segs[i].bodyName == launchBody)
                {
                    parkingIdx = i;
                    break;
                }
            }
            // Belt-and-suspenders: segs[0] is the launch body and helioIdx is a STRICT ancestor (never
            // index 0), so a launch-body segment always precedes it and this never fires - kept as a
            // cheap defensive guard.
            if (parkingIdx < 0)
                return ReaimMissionPlan.Unsupported(launchBody,
                    "no launch-body parking orbit before the heliocentric leg");

            // Arrival leg = the first segment after the heliocentric leg whose body is neither the
            // common ancestor nor the launch body -> the target.
            int arrivalIdx = -1;
            for (int i = helioIdx + 1; i < segs.Count; i++)
            {
                string b = segs[i].bodyName;
                if (b != commonAncestor && b != launchBody)
                {
                    arrivalIdx = i;
                    break;
                }
            }
            if (arrivalIdx < 0)
                return ReaimMissionPlan.Unsupported(launchBody,
                    "no target arrival leg after the heliocentric coast");

            string targetBody = segs[arrivalIdx].bodyName;

            // Single-hop guard: the target must be a DIRECT child of the common ancestor (target's
            // parent == the heliocentric-leg body). A deeper target (Ike via Duna: parent Duna, not
            // the Sun) is multi-hop and deferred.
            string targetParent = bodyInfo.ReferenceBodyName(targetBody);
            if (targetParent != commonAncestor)
                return ReaimMissionPlan.Unsupported(launchBody,
                    $"target '{targetBody}' is not a direct child of the common ancestor '{commonAncestor}' (deep/multi-hop, deferred)");

            // Cross-parent confirmation (the same LCA test): launch + target's LCA must be the
            // heliocentric body, and the launch body must NOT be that ancestor (else it is same-parent
            // and stays on the faithful path).
            if (!MissionPeriodicity.TryFindCommonAncestor(launchBody, targetBody, bodyInfo,
                    out string lca, out List<string> launchToAnc, out _)
                || lca != commonAncestor || launchToAnc.Count == 0)
                return ReaimMissionPlan.Unsupported(launchBody,
                    $"'{targetBody}' is not cross-parent of launch body '{launchBody}' via '{commonAncestor}'");

            // Multi-hop guard: no SECOND heliocentric leg after the arrival (a single transfer only).
            for (int i = arrivalIdx + 1; i < segs.Count; i++)
            {
                if (launchAncestors.Contains(segs[i].bodyName))
                    return ReaimMissionPlan.Unsupported(launchBody,
                        "more than one heliocentric leg (multi-hop / gravity assist) - deferred");
            }

            OrbitSegment arrival = segs[arrivalIdx];

            // TRANSFER RUN (docs/dev/plans/reaim-loiter-compression.md section 3.2). The transfer is the
            // run of common-ancestor (Sun) segments on the SAME orbit ENDING at the target SOI entry.
            // RecordedDepartureUT = the start of the EARLIEST such segment (NOT the first Sun segment in
            // the mission -- a heliocentric loiter before the transfer would feed a too-long tof to the
            // Lambert solve). The gathered list is flattened across ALL members (review C1), so:
            //   1. Anchor on the SOI boundary by UT, not list index: the transfer's LAST coast is the Sun
            //      segment whose endUT is contiguous with arrival.startUT (an interleaved debris segment
            //      from another member does NOT end at the arrival, so it cannot masquerade as it).
            //   2. Walk back from that coast including Sun segments whose a matches the FIRST coast's a
            //      (MCC coasts are ~the same orbit; the a-step is the discriminator, anchored to the run
            //      start so gradual drift still ends the run) AND that CHAIN in UT (within a generous
            //      burn tolerance) -- so a same-a debris coast that does not chain to the transfer is
            //      excluded.
            //   3. Decline (faithful) when the run spans more than ~1 revolution (a heliocentric loiter
            //      got absorbed, review M1) or when a chaining Sun segment precedes it (a heliocentric
            //      PARKING departure -- Lambert assumes r1 = launch body, deferred).
            const double AStepRelThreshold = ReaimLoiterCompressor.DefaultAStepRelThreshold;
            const double SameOrbitRelThreshold = ReaimLoiterCompressor.DefaultSameOrbitRelThreshold;
            const double SoiBoundaryEps = 1.0;     // seconds; the SOI-entry boundary is a segment edge
            const double BurnChainTolerance = 3600.0; // generous off-rails (MCC burn) gap between coasts

            int lastCoastIdx = -1;
            for (int i = 0; i < segs.Count; i++)
            {
                if (segs[i].bodyName == commonAncestor
                    && Math.Abs(segs[i].endUT - arrival.startUT) <= SoiBoundaryEps)
                    lastCoastIdx = i; // last contiguous Sun coast handing off to the target SOI entry
            }
            if (lastCoastIdx < 0)
                return ReaimMissionPlan.Unsupported(launchBody,
                    "no transfer coast contiguous with the target SOI entry");

            double firstA = segs[lastCoastIdx].semiMajorAxis;
            int transferStartIdx = lastCoastIdx;
            double runStartUT = segs[lastCoastIdx].startUT;
            for (int i = lastCoastIdx - 1; i >= 0; i--)
            {
                OrbitSegment s = segs[i];
                if (s.bodyName != commonAncestor)
                    break;                                   // hit the launch-body parking -> run ends
                double aRel = Math.Abs(s.semiMajorAxis - firstA) / Math.Max(1.0, Math.Abs(firstA));
                if (aRel > AStepRelThreshold)
                    break;                                   // a maneuver (transfer burn) -> run ends
                // A gap larger than the burn tolerance ends the run UNLESS it is the SAME orbit (sma
                // matches to the tight sameOrbit tolerance): the optimizer splits one ballistic transfer
                // coast into warp-boundary checkpoint sections, leaving gaps between same-sma segments;
                // those stay in the run so a long-warped transfer still measures its full tof. A real
                // mid-course correction shifts sma past the tolerance, so it still ends the run.
                if (runStartUT - s.endUT > BurnChainTolerance && aRel > SameOrbitRelThreshold)
                    break;                                   // a real gap to a different orbit -> ends
                transferStartIdx = i;
                runStartUT = s.startUT;
            }

            OrbitSegment transferStart = segs[transferStartIdx];
            OrbitSegment lastCoast = segs[lastCoastIdx];

            // Decline a run that spans more than ~1 revolution and is not kept (below): a clean transfer is a single partial pass
            // (duration < period), so a longer run means a heliocentric loiter was absorbed (review M1).
            // NOTE: a heliocentric PARKING departure (handled by the exception below) sits on a DIFFERENT
            // solar orbit than the transfer, so the a-step ends the transfer run before reaching it - the
            // park is never absorbed here, and transferStart stays the trans-target burn (tof excludes it).
            double tRep = ReaimLoiterCompressor.OrbitalPeriod(firstA, bodyInfo.GravParameter(commonAncestor));
            KeptFirstLeg keptLeg = keepFirstLeg
                ? KeptFirstLeg.From(segs, helioIdx, transferStartIdx, arrival.startUT, commonAncestor,
                    bodyInfo.GravParameter(commonAncestor))
                : null;
            if (keptLeg == null && !double.IsNaN(tRep) && tRep > 0.0
                && (lastCoast.endUT - transferStart.startUT) > 1.5 * tRep)
                return ReaimMissionPlan.Unsupported(launchBody,
                    "transfer run spans >1 revolution (heliocentric loiter absorbed); staying faithful");

            // Partial-transfer departure: a DIFFERENT-orbit common-ancestor segment immediately before
            // the transfer run -> the transfer did not depart from the launch-body SOI exit but from an
            // earlier heliocentric state (a solar parking orbit, OR a mid-course correction that the
            // optimizer split at the engine-firing boundary). Either way r1 != launch body, so the Lambert
            // re-aim would mis-aim; decline to faithful. Gap-INDEPENDENT: a slow MCC (a long coast then a
            // burn) leaves a wide gap to the prior coast but is still a partial transfer. Same-orbit prior
            // coasts were already merged into the run above, so a remaining common-ancestor predecessor is
            // necessarily a different orbit (a real maneuver / parking), never a sampling gap.
            //
            // EXCEPTION (s15 Kerbal X #2): a HELIOCENTRIC PARKING departure is re-aimable. When the Sun
            // predecessor is a near-circular solar loiter CO-ORBITAL with the launch body (the player
            // escaped into ~the launch body's own solar orbit, phased there >= 1 full revolution, then
            // burned for the target), r1 = launchBody stays a valid Lambert departure approximation and the
            // park is a closed loiter the existing whole-period cut re-times. IsHeliocentricParkingDeparture
            // engages ONLY that admissible, empty-cut shape; a sub-period MCC, a multi-rev park, or a
            // wide/eccentric solar park all return false and stay declined -> faithful (fail-closed).
            bool sunPredecessor = transferStartIdx - 1 >= 0
                && segs[transferStartIdx - 1].bodyName == commonAncestor;
            bool parkingDeparture = sunPredecessor
                && IsHeliocentricParkingDeparture(segs, transferStartIdx, launchBody, commonAncestor, bodyInfo);
            if (sunPredecessor && !parkingDeparture && keptLeg == null)
                return ReaimMissionPlan.Unsupported(launchBody,
                    "transfer departs from a heliocentric parking orbit or mid-course correction (deferred); staying faithful");
            return new ReaimMissionPlan
            {
                Supported = true,
                Reason = null,
                LaunchBody = launchBody,
                TargetBody = targetBody,
                CommonAncestor = commonAncestor,
                ParkingOrbit = segs[parkingIdx],
                HeliocentricLeg = transferStart,
                ArrivalLeg = arrival,
                // transfer-run start (SOI exit, or the heliocentric-park burn), or whole turns of it later
                RecordedDepartureUT = keptLeg?.BurnUT ?? transferStart.startUT,
                RecordedArrivalUT = arrival.startUT,                    // target SOI entry
                RecordedTransferTofSeconds = arrival.startUT - (keptLeg?.BurnUT ?? transferStart.startUT),
                RecordedSoiExitUT = segs[helioIdx].startUT,             // launch-body SOI exit -> first heliocentric segment
                DepartedFromHeliocentricPark = parkingDeparture && keptLeg == null,
                KeptLeg = keptLeg
            };
        }

        // A heliocentric phasing park is admissible for re-aim only when it is near-circular (ecc <=
        // this) AND co-orbital with the launch body (its sma within this relative tolerance of the launch
        // body's OWN heliocentric sma), so r1 = launchBody stays a valid Lambert departure approximation
        // (the burn point sits near the launch body). s15 Kerbal X #2: park ecc 0.0327, sma 3.5% off
        // Kerbin's -> admissible; a wide or eccentric solar park -> declined (fail-closed to faithful).
        internal const double ParkDepartureEccMax = 0.1;
        internal const double ParkDepartureSmaRelTolerance = 0.1;

        /// <summary>
        /// True when the common-ancestor segment immediately before the transfer is an admissible
        /// HELIOCENTRIC PARKING departure (a two-burn departure), as opposed to a sub-period mid-course
        /// correction or a wide/eccentric solar parking orbit. Admissible means: EVERY common-ancestor
        /// (solar) loiter run keeps EXACTLY <c>DefaultKeepRevs</c> whole revolutions (so no heliocentric
        /// loiter cut fires - a multi-rev solar park, even a non-adjacent one, is deferred), AND the
        /// departure orbit at the burn point is near-circular AND co-orbital with the launch body. Pure
        /// (ecc + sma form; no live position) and fail-closed: any degenerate / NaN / unknown-mu input
        /// returns false. Reuses <see cref="ReaimLoiterCompressor.DetectRuns"/> so the engage decision
        /// matches exactly what the compressor will (not) cut.
        /// </summary>
        internal static bool IsHeliocentricParkingDeparture(
            IReadOnlyList<OrbitSegment> segs, int transferStartIdx,
            string launchBody, string commonAncestor, IBodyInfo bodyInfo,
            double parkEccMax = ParkDepartureEccMax,
            double parkSmaRelTolerance = ParkDepartureSmaRelTolerance)
        {
            if (segs == null || bodyInfo == null
                || transferStartIdx <= 0 || transferStartIdx > segs.Count - 1)
                return false;
            OrbitSegment lastPark = segs[transferStartIdx - 1];
            if (lastPark.bodyName != commonAncestor)
                return false;

            // Identify the park run with the SAME detector ComputeCuts uses (so the empty-cut decision is
            // exactly the cut the compressor will make). The run we want is the common-ancestor loiter run
            // whose end coincides with the transfer's predecessor segment.
            List<ReaimLoiterCompressor.LoiterRun> runs =
                ReaimLoiterCompressor.DetectRuns(segs, bodyInfo.GravParameter);
            ReaimLoiterCompressor.LoiterRun park = default;
            bool found = false;
            for (int i = 0; i < runs.Count; i++)
            {
                if (runs[i].BodyName == commonAncestor
                    && Math.Abs(runs[i].EndUT - lastPark.endUT)
                        <= ReaimLoiterCompressor.DefaultContiguityEpsilonSeconds)
                {
                    park = runs[i];
                    found = true;
                    break;
                }
            }
            if (!found)
                return false; // the Sun predecessor is a sub-period (< 1 rev) MCC arc, not a closed park

            // Empty-cut scope (Open Q3 decision, 2026-06-15): NO heliocentric (common-ancestor) park may
            // exceed DefaultKeepRevs. `ComputeCuts` (called downstream on the WHOLE member, not just the
            // predecessor run) excises whole periods from ANY run with wholeRevs > keepRevs, so a multi-rev
            // SOLAR park - even one earlier than the transfer's immediate predecessor - would fire the
            // cutBeforeDeparture composition, which is unvalidated on a heliocentric run; deferred to a
            // follow-up -> decline. (A launch-body loiter cut is the existing validated L2 trim and is NOT
            // gated here.) Scanning EVERY common-ancestor run, not just `park`, makes this engage decision
            // match exactly what the compressor will (not) cut, so engaging adds no park-driven anchor shift.
            for (int i = 0; i < runs.Count; i++)
                if (runs[i].BodyName == commonAncestor
                    && runs[i].WholeRevs > ReaimLoiterCompressor.DefaultKeepRevs)
                    return false;

            // Admissibility gate (keeps r1 = launchBody a valid Lambert departure): the park must be
            // near-circular AND co-orbital with the launch body at the BURN POINT (the departure-orbit
            // state r1 approximates). `DetectRuns` merges segments on sma only (not ecc), so check ecc at
            // BOTH the run anchor and the burn segment (`lastPark` = segs[transferStartIdx-1]), and check
            // the co-orbital sma at the burn segment (the actual departure orbit). NOTE: sma + ecc bound
            // the departure ORBIT, not the vessel's true-anomaly PHASE on it - a co-orbital park 180 deg
            // out of phase would pass both gates yet burn far from the launch body. That is an accepted
            // limitation of the pure (no-live-position) form: it FAILS CLOSED (a mis-aimed r1 reproduces
            // the prior faithful render, never new corruption), the downstream encounter check can still
            // reject a transfer that misses the target, and a real two-burn departure phases to end near
            // the launch body at the burn. A future fixture exposing the phase gap can add a position check.
            OrbitSegment anchor = lastPark;
            for (int i = 0; i < segs.Count; i++)
            {
                if (segs[i].bodyName == commonAncestor
                    && Math.Abs(segs[i].startUT - park.StartUT)
                        <= ReaimLoiterCompressor.DefaultContiguityEpsilonSeconds)
                {
                    anchor = segs[i];
                    break;
                }
            }
            if (Math.Abs(anchor.eccentricity) > parkEccMax
                || Math.Abs(lastPark.eccentricity) > parkEccMax)
                return false;
            double launchHelioSma = HeliocentricSemiMajorAxis(launchBody, commonAncestor, bodyInfo);
            if (double.IsNaN(launchHelioSma) || launchHelioSma <= 0.0)
                return false; // cannot establish the launch body's orbit -> fail closed
            double smaRel = Math.Abs(lastPark.semiMajorAxis - launchHelioSma) / launchHelioSma;
            return smaRel <= parkSmaRelTolerance;
        }

        /// <summary>
        /// Semi-major axis (metres) of <paramref name="launchBody"/>'s orbit about
        /// <paramref name="commonAncestor"/>, derived from its orbit period via Kepler's third law
        /// <c>a = cbrt(mu * (T / 2*pi)^2)</c>. Pure; NaN on a degenerate period / unknown mu so the
        /// admissibility gate fails closed.
        /// </summary>
        internal static double HeliocentricSemiMajorAxis(
            string launchBody, string commonAncestor, IBodyInfo bodyInfo)
        {
            double t = bodyInfo.OrbitPeriod(launchBody);
            double mu = bodyInfo.GravParameter(commonAncestor);
            if (double.IsNaN(t) || double.IsInfinity(t) || t <= 0.0
                || double.IsNaN(mu) || double.IsInfinity(mu) || mu <= 0.0)
                return double.NaN;
            double tOver2Pi = t / (2.0 * Math.PI);
            return Math.Pow(mu * tOver2Pi * tOver2Pi, 1.0 / 3.0);
        }
    }
}
