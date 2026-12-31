using System;
using System.Collections.Generic;
using System.Globalization;
using Parsek.Reaim;

namespace Parsek
{
    // The launches of a flight to another planet: a new path for every transfer window, and the holds
    // and turns of its arrival.
    internal static partial class MissionLoopUnitBuilder
    {
        /// <summary>
        /// The floor of a re-aimed loop's first departure (todo REAIM-LAUNCH-BEFORE-LOOP-ANCHOR). Nothing is
        /// already on its way when a loop is switched on or a route activated: the launch, not only the
        /// departure, stands at or after <see cref="LaunchPlanRequest.ReferenceUT"/>, the later of the
        /// switch-on and the flight's own end (<see cref="ReaimWindowPlanner.DepartureNotBeforeUT"/>). The run
        /// finished by the earlier rules was floored on its departure alone. A launch side that turns where it
        /// stands never leaves early, so it needs no day of room. Pure.
        /// </summary>
        private static double FirstDepartureNotBeforeUT(
            in LaunchPlanRequest request, in ReaimMissionPlan plan, List<GhostPlaybackLogic.LoopCut> cuts)
        {
            if (request.Settings.FollowsEarlierRules)
                return request.ReferenceUT;
            double departure = cuts != null && cuts.Count > 0 && GhostPlaybackLogic.TotalCutLength(cuts) < request.Span
                ? GhostPlaybackLogic.CompressSpanUT(plan.RecordedDepartureUT, cuts)
                : plan.RecordedDepartureUT;
            return ReaimWindowPlanner.DepartureNotBeforeUT(
                request.ReferenceUT, departure - request.SpanStartUT,
                TurnsInPlace(plan) ? 0.0 : request.Bodies.RotationPeriod(plan.LaunchBody));
        }

        /// <summary>
        /// Leaves at the true transfer windows instead of the pad snap's whole-day ones, which drift
        /// further off each time (todo REAIM-PAD-ALIGNED-WINDOWS-DRIFT). Only where that costs
        /// nothing seen: the unit's departures may turn, so its later launches already come up to a
        /// launch-planet day early and wait beside the planet
        /// (<see cref="Parsek.Reaim.OrbitDepartureTurn.DecideEligibility"/>), and its window has room for
        /// that day beside the arrival's own wait. Every other pad-snapped unit keeps the snap, bit for
        /// bit. One Info line per build says which: written here for the true windows, handed back in
        /// <paramref name="keepsLine"/> for the snap, because the landing room reserve that follows may
        /// still move the unit to every Nth window, which does not drift. Pure apart from the log.
        /// </summary>
        private static void TryFlyTrueWindows(
            in LaunchPlanRequest request, ReaimMissionPlan plan, List<GhostPlaybackLogic.LoopCut> launchSideCuts,
            double launchRotationPeriod, LaunchPlan launch, ref ReaimWindowPlanner.ReaimWindowSchedule sched,
            ref ReaimWindowPlanner.PadAlignResult pad, bool roomToWaitAtTarget, out string keepsLine)
        {
            keepsLine = null;
            if (!pad.Applied)
                return; // on the launch hold already, whose windows are true
            string keep = request.Settings.FollowsEarlierRules ? DeclineEarlierRun
                : KeepsWholeDaysForTesting ? "test"
                : !Parsek.Reaim.OrbitDepartureTurn.IsSwitchOn ? "departure-turn-off"
                : DecideDepartureTurn(
                    request, request.Extraction, plan, launch.TransferMemberIndex, sched, out _, out _).DepartureTurnDecline;
            double trueSpacing = sched.SynodicPeriodSeconds, needs = double.NaN;
            if (keep == null)
            {
                double wait = WaitToKeepRoomFor(request, plan, launchSideCuts, launch, trueSpacing, roomToWaitAtTarget, out double flown);
                needs = flown + Math.Abs(launchRotationPeriod) + Math.Abs(wait);
                if (!(needs <= trueSpacing))
                    keep = "no-room";
            }
            var ic = CultureInfo.InvariantCulture;
            string head = $"MissionLoopUnit: mission='{request.Mission.Name}' {plan.LaunchBody}->{plan.TargetBody} ";
            string drift = (pad.CadenceSeconds - trueSpacing).ToString("F1", ic);
            if (keep != null)
            {
                keepsLine = head + $"keeps whole-day windows reason={keep}: they drift {drift}s a window"
                    + (keep == "no-room" ? $" needs={needs.ToString("F0", ic)}s window={trueSpacing.ToString("F0", ic)}s" : "");
                return;
            }
            if (!SuppressLogging)
                ParsekLog.Info("Reaim",
                    head + $"flies the TRUE WINDOWS: every {trueSpacing.ToString("R", ic)}s (whole days would drift {drift}s a window), " +
                    $"first launch moved {pad.DeltaSeconds.ToString("F1", ic)}s to line up with the pad");
            pad = ReaimWindowPlanner.KeepTrueWindows(pad, trueSpacing);
            launch.PhaseAnchorUT = pad.PhaseAnchorUT;
            sched.FirstDepartureUT = pad.FirstDepartureUT;
        }

        // How long a launch may wait at the target beside the flownSeconds it plays, one launch every cadenceSeconds, when they
        // are to keep room for that; a day of the target where the wait is not known yet.
        private static double WaitToKeepRoomFor(
            in LaunchPlanRequest request, ReaimMissionPlan plan, List<GhostPlaybackLogic.LoopCut> launchSideCuts,
            LaunchPlan launch, double cadenceSeconds, bool roomToWaitAtTarget, out double flownSeconds)
        {
            DestinationConstraintExtractor.DestinationConstraintSet dest =
                DestinationConstraintExtractor.ExtractDestinationConstraints(
                    request.Extraction.Constraints, plan.TargetBody, request.Bodies);
            flownSeconds = SpanWithDestinationLoiterWhole(request.Span, launchSideCuts, launch.LoiterCuts);
            if (request.StationsAtMoons?.RoomToWaitDocked > 0.0)
                return request.StationsAtMoons.RoomToWaitDocked;
            if (!(roomToWaitAtTarget && dest.HasLandingRotation) && !dest.HasStation && !(dest.ConstrainedMoonCount > 0))
                return 0.0;
            double wait = LongestArrivalWait(request, plan, dest, launchSideCuts, launch, cadenceSeconds, flownSeconds);
            return Math.Abs(double.IsNaN(wait) ? request.Bodies.RotationPeriod(plan.TargetBody) : wait);
        }

        // The span with the destination loiter whole: only the launch-side cuts, and only when the
        // unit's cuts apply at all.
        private static double SpanWithDestinationLoiterWhole(
            double span, List<GhostPlaybackLogic.LoopCut> launchSideCuts,
            IReadOnlyList<GhostPlaybackLogic.LoopCut> appliedCuts)
        {
            if (appliedCuts == null || appliedCuts.Count == 0)
                return span;
            double launchCut = GhostPlaybackLogic.TotalCutLength(launchSideCuts);
            return launchCut > 0.0 && launchCut < span ? span - launchCut : span;
        }

        /// <summary>
        /// The landing room reserve of a re-aim unit (W1 landings PR M, owner ruling 2026-12-19;
        /// <see cref="ReaimWindowPlanner.ReserveLandingHoldRoom"/>). Applies only when the
        /// destination takes the single-period rotation hold
        /// (<see cref="ArrivalHoldPlanner.TakesLandingRotationHold"/>) or waits for one moon to stand as
        /// recorded, or the flight waits docked for the ground (<see cref="LaunchPlanRequest.GroundPastTheStation"/>)
        /// or for its next moon (<see cref="StationsAtMoons.RoomToWaitDocked"/>);
        /// other orbit-only, station, joint, several-moon and Drop arrivals keep today's cadence untouched. When the reserve
        /// raises the cadence it writes the reserved cadence into the schedule, re-runs pad alignment
        /// (which declines, the cadence no longer being the synodic period, so the launch hold
        /// engages after it) and hands back today's unreserved cadence and phase anchor; otherwise
        /// it changes nothing and leaves both NaN. One Info line when a cadence is raised, one when
        /// no multiple up to the bound fits (today's cadence and look kept). Pure apart from the log.
        /// </summary>
        private static void TryReserveLandingHoldRoom(
            in LaunchPlanRequest request, ReaimMissionPlan plan, List<GhostPlaybackLogic.LoopCut> launchSideCuts,
            double launchRotationPeriod, LaunchPlan launch, ref ReaimWindowPlanner.ReaimWindowSchedule sched,
            ref ReaimWindowPlanner.PadAlignResult pad)
        {
            IBodyInfo bodyInfo = request.Bodies;
            double span = request.Span, spanStartUT = request.SpanStartUT;
            DestinationConstraintExtractor.DestinationConstraintSet destSet =
                DestinationConstraintExtractor.ExtractDestinationConstraints(
                    request.Extraction.Constraints, plan.TargetBody, bodyInfo);
            bool forOneMoon = destSet.ConstrainedMoonCount == 1
                && ArrivalHoldPlanner.UsesMoonConfigurationHold(destSet, request.RotationMode);
            double toWaitDocked = request.StationsAtMoons?.RoomToWaitDocked ?? 0.0;
            if (!(toWaitDocked > 0.0) && !forOneMoon && !request.GroundPastTheStation && !ArrivalHoldPlanner.TakesLandingRotationHold(destSet, request.RotationMode))
                return;
            double baseCadence = pad.Applied ? pad.CadenceSeconds : launch.CadenceSeconds;
            double baseAnchor = pad.Applied ? pad.PhaseAnchorUT : launch.PhaseAnchorUT;
            double compressedWhole = SpanWithDestinationLoiterWhole(span, launchSideCuts, launch.LoiterCuts);
            double targetDay = toWaitDocked > 0.0 ? toWaitDocked
                : LongestArrivalWait(request, plan, destSet, launchSideCuts, launch, baseCadence, compressedWhole);
            // Docked at the station until its ground has come round, on a turn less than a lap of the station away.
            if (request.GroundPastTheStation)
                targetDay = Math.Abs(bodyInfo.RotationPeriod(plan.TargetBody)) + request.TargetStation.Match.PeriodSeconds * 2.0;
            if (!(targetDay > 0.0))
                return;

            bool soiExitValid = !double.IsNaN(plan.RecordedSoiExitUT)
                && !double.IsInfinity(plan.RecordedSoiExitUT)
                && plan.RecordedSoiExitUT > spanStartUT
                && plan.RecordedSoiExitUT < plan.RecordedArrivalUT;
            bool launchHoldPossible = plan.Supported && soiExitValid && !TurnsInPlace(plan);

            ReaimWindowPlanner.CadenceReserve reserve = ReaimWindowPlanner.ReserveLandingHoldRoom(
                baseCadence, sched.SynodicPeriodSeconds, !pad.Applied && launchHoldPossible,
                compressedWhole, targetDay, launchRotationPeriod, launchHoldPossible,
                toWaitDocked > 0.0 ? GhostPlayback.MaxOverlapMissionInstances : ReaimWindowPlanner.MaxReservedCadenceMultiple);
            var ic = CultureInfo.InvariantCulture;
            if (!reserve.Needed)
                return;
            if (!reserve.Applied)
            {
                if (!SuppressLogging)
                    ParsekLog.Info("Reaim",
                        $"MissionLoopUnit: mission='{request.Mission.Name}' landing cadence reserve declined " +
                        $"reason={reserve.Reason ?? "?"} dest={plan.TargetBody} " +
                        $"needs={reserve.RequiredSeconds.ToString("R", ic)}s " +
                        $"cadence={baseCadence.ToString("R", ic)}s " +
                        $"synodic={sched.SynodicPeriodSeconds.ToString("R", ic)}s " +
                        $"maxMultiple={ReaimWindowPlanner.MaxReservedCadenceMultiple.ToString(ic)} " +
                        "(today's cadence kept: the hold is clamped on the windows it does not fit)");
                return;
            }

            launch.Unreserved.CadenceSeconds = baseCadence;
            launch.Unreserved.PhaseAnchorUT = baseAnchor;
            sched.CadenceSeconds = reserve.CadenceSeconds;
            launch.CadenceSeconds = plan.KeptLeg != null ? reserve.CadenceSeconds : Math.Max(span, reserve.CadenceSeconds);
            launch.OverlapCadenceSeconds = launch.CadenceSeconds;
            pad = TurnsInPlace(plan) ? default(ReaimWindowPlanner.PadAlignResult) : ReaimWindowPlanner.PadAlignLaunch(
                launch.PhaseAnchorUT, launch.CadenceSeconds,
                sched.FirstDepartureUT, sched.SynodicPeriodSeconds,
                spanStartUT, launchRotationPeriod, request.ReferenceUT);
            if (!SuppressLogging)
                ParsekLog.Info("Reaim",
                    $"MissionLoopUnit: mission='{request.Mission.Name}' landing cadence RESERVED " +
                    $"dest={plan.TargetBody} every {reserve.Multiple.ToString(ic)} windows " +
                    $"(was {reserve.BaseMultiple.ToString(ic)}): " +
                    $"needs={reserve.RequiredSeconds.ToString("R", ic)}s " +
                    $"(compressedSpan={compressedWhole.ToString("R", ic)}s " +
                    $"Ttarget={targetDay.ToString("R", ic)}s " +
                    $"Tlaunch={(launchHoldPossible ? Math.Abs(launchRotationPeriod) : 0.0).ToString("R", ic)}s) " +
                    $"cadence {baseCadence.ToString("R", ic)}->{launch.CadenceSeconds.ToString("R", ic)}s " +
                    $"unreservedAnchor={baseAnchor.ToString("R", ic)} " +
                    $"padAlign={(pad.Applied ? "applied" : "declined")}");
        }

        // The longest a launch may wait at the target when the launches lie cadenceSeconds apart: a day of the target for
        // a landing on it, one lap of a lone station there, and for moons the time the hold itself waits for (a lap of
        // the one moon, more where its ground comes back later; for several, until they all stand as recorded).
        // flownSeconds has the loiter at the target whole, as a moon hold flies it. NaN where the wait is not known
        // before the unit is worked out: too little room for any hold, or each launch picks its own number of laps (a
        // landing beside a station, two moons that never stand as recorded together).
        private static double LongestArrivalWait(
            in LaunchPlanRequest request, ReaimMissionPlan plan,
            in DestinationConstraintExtractor.DestinationConstraintSet dest,
            List<GhostPlaybackLogic.LoopCut> launchSideCuts, LaunchPlan launch, double cadenceSeconds, double flownSeconds)
        {
            IBodyInfo bodies = request.Bodies;
            if (ArrivalHoldPlanner.TakesLandingRotationHold(dest, request.RotationMode))
                return bodies.RotationPeriod(plan.TargetBody);
            if (dest.Supported && dest.HasStation && !dest.IsJointLandingStation)
                return dest.StationPeriodSeconds;
            if (!ArrivalHoldPlanner.UsesMoonConfigurationHold(dest, request.RotationMode))
                return double.NaN;
            double lap = double.NaN;
            if (dest.ConstrainedMoonCount == 1)
                foreach (PhaseConstraint c in dest.Constraints)
                    if (!string.Equals(c.BodyName, plan.TargetBody, StringComparison.Ordinal))
                        lap = bodies.OrbitPeriod(c.BodyName);
            ArrivalHoldPlanner.ArrivalHoldResult hold;
            using (ParsekLog.SuppressScope())
                hold = HoldForTheMoonAlone(
                    ArrivalHoldPlanner.ComputeArrivalHold(
                        request.Extraction.Constraints, plan.TargetBody, plan.RecordedArrivalUT, request.RotationMode,
                        ArrivalAnchorUT(launch), request.SpanStartUT, launchSideCuts, bodies, cadenceSeconds,
                        plan.LaunchBody, cadenceSeconds - flownSeconds), dest, 0.0, bodies);
            return !hold.Applied || hold.IsJointHold || hold.AlignPeriodSeconds < lap ? lap : hold.AlignPeriodSeconds;
        }

        /// <summary>
        /// Undoes the landing room reserve of <see cref="TryReserveLandingHoldRoom"/> for a unit
        /// whose final arrival hold is not applied: the reserve exists only to fit that hold, so
        /// without it the unit flies today's clock. Restores the schedule, cadence and anchor
        /// from before the reserve, re-applies today's pad alignment, re-derives the launch hold
        /// from it (engaged only when pad alignment declined and the launch side allows one, as
        /// the build does) and clears the unreserved clock. One Info line. Pure apart from the log.
        /// </summary>
        internal static void UndoLandingCadenceReserve(
            string missionName,
            string targetBody,
            ReaimWindowPlanner.ReaimWindowSchedule preReserveSched,
            ReaimWindowPlanner.PadAlignResult preReservePad,
            double preReserveAnchorUT,
            double preReserveCadence,
            bool launchHoldPossible,
            double launchRotationPeriod,
            double recordedSoiExitUT,
            ref ReaimWindowPlanner.ReaimWindowSchedule sched,
            ref double phaseAnchorUT,
            ref double effectiveCadence,
            ref double effectiveOverlapCadence,
            ref bool launchHoldEngaged,
            ref double launchHoldRotationPeriod,
            ref double launchHoldSoiExitUT,
            ref double unreservedCadenceSeconds,
            ref double unreservedPhaseAnchorUT)
        {
            double reservedCadence = effectiveCadence;
            sched = preReserveSched;
            phaseAnchorUT = preReserveAnchorUT;
            effectiveCadence = preReserveCadence;
            if (preReservePad.Applied)
            {
                phaseAnchorUT = preReservePad.PhaseAnchorUT;
                effectiveCadence = preReservePad.CadenceSeconds;
                sched.FirstDepartureUT = preReservePad.FirstDepartureUT;
                sched.SynodicPeriodSeconds = preReservePad.SynodicPeriodSeconds;
                sched.CadenceSeconds = preReservePad.CadenceSeconds;
            }
            effectiveOverlapCadence = effectiveCadence;
            launchHoldEngaged = !preReservePad.Applied && launchHoldPossible;
            launchHoldRotationPeriod = launchHoldEngaged ? launchRotationPeriod : double.NaN;
            launchHoldSoiExitUT = launchHoldEngaged ? recordedSoiExitUT : double.NaN;
            unreservedCadenceSeconds = double.NaN;
            unreservedPhaseAnchorUT = double.NaN;
            if (!SuppressLogging)
            {
                var ic = CultureInfo.InvariantCulture;
                ParsekLog.Info("Reaim",
                    $"MissionLoopUnit: mission='{missionName}' landing cadence reserve UNDONE " +
                    $"reason=no-arrival-hold dest={targetBody} " +
                    $"cadence {reservedCadence.ToString("R", ic)}->{effectiveCadence.ToString("R", ic)}s " +
                    $"phaseAnchor={phaseAnchorUT.ToString("R", ic)} " +
                    $"padAlign={(preReservePad.Applied ? "applied" : "declined")} " +
                    $"launchHold={(launchHoldEngaged ? "engaged" : "off")} " +
                    "(the arrival hold refuses this landing, so today's clock and look are kept)");
            }
        }

        /// <summary>
        /// One loop-unit member's re-aim classify verdict, held between the classify pass and the
        /// log pass in <see cref="ApplyReaim"/>. <c>Ordinal</c> is the <c>member#N</c> the log
        /// lines use (members with no orbit segments are skipped and keep their ordinal gap).
        /// </summary>
        private sealed class ReaimMemberVerdict
        {
            public int Ordinal;
            public Recording Recording;
            public List<OrbitSegment> Segments;
            public ReaimMissionPlan Plan;
        }

        /// <summary>
        /// Aims the transfer anew for every window. The periods after which two planets stand as they did
        /// are some 1000 Kerbin years, so a flight between planets waits for the planets' relative position
        /// instead, every synodic period (about 2 Kerbin years for Kerbin to Duna), and gets a new path then.
        /// Everything else is refused and repeats as recorded, never half of it aimed: a target round the
        /// same body, no leg round the Sun, more than one such leg, planets with no windows. Only the
        /// direction of the transfer differs between windows; its flight time, and so the span, does not.
        /// </summary>
        internal static string TimeBetweenPlanets(in LaunchPlanRequest request, LaunchPlan launch)
        {
            LaunchPlanRequest asked = request;
            asked.LandsWithinALap = LandsWithinALap(request, launch);
            return TimeByReaim(asked, launch);
        }

        private static string TimeByReaim(in LaunchPlanRequest request, LaunchPlan launch)
        {
            bool keepFirstLeg = KeepsFirstLeg(request, launch);
            string moonRefusal = MoonArrivalRefusal(request, keepFirstLeg, launch);
            return ApplyReaim(
                request, keepFirstLeg, moonRefusal, !LandsWithoutWaiting(request, keepFirstLeg, moonRefusal, launch), launch);
        }

        /// <summary>
        /// Whether the ship comes down from a level orbit at the target within one lap of it. Only a landing that turns its way
        /// in may, and that is known when all else is settled: the unit is worked out unseen first, on a copy of
        /// <paramref name="launch"/>. Changes nothing itself.
        /// </summary>
        private static bool LandsWithinALap(in LaunchPlanRequest request, LaunchPlan launch)
        {
            string launchBody = request.Extraction.LaunchBodyName;
            if (!request.Settings.LandsWithinALap || request.ForceFaithful
                || request.Extraction.Constraints?.Exists(c => c.Kind == ConstraintKind.Rotation && c.BodyName != launchBody) != true)
                return false;
            LaunchPlanRequest asked = request;
            asked.LandsWithinALap = true;
            LaunchPlan trial = launch.Copy();
            using (ParsekLog.SuppressScope())
                TimeByReaim(asked, trial);
            return trial.LandsWithinALap && trial.Reaim is ReaimMissionPlan plan && plan.LandingTurnEligible
                && (!plan.CutOverTheGround.HasValue || plan.MoonAim is LevelOrbitAim);
        }

        private static string ApplyReaim(
            in LaunchPlanRequest request, bool keepFirstLeg, string moonRefusal, bool roomToWaitAtTarget, LaunchPlan launch)
        {
            Mission mission = request.Mission;
            IReadOnlyList<Recording> committed = request.Committed;
            IBodyInfo bodyInfo = request.Bodies;
            List<int> memberIndices = request.MemberIndices;
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindowByIndex = request.MemberWindowByIndex;
            TransitedBodyRotationMode transitedBodyRotationMode = request.RotationMode;
            double spanStartUT = request.SpanStartUT, spanEndUT = request.SpanEndUT, span = request.Span;
            double referenceUT = request.ReferenceUT;
            ConstraintExtraction extraction = request.Extraction;
            // A loop or route under way at the update to 1.0.7 lands past a moon as it did.
            bool turnsPastMoons = request.Settings.TurnsPastMoons;
            bool landsWithItsProbes = request.Settings.LandsWithItsProbes;

            // Classify across ALL members' segments (the mission's combined SOI chain): a real
            // interplanetary mission is usually a CHAIN (launch leg / transfer leg / arrival
            // leg / debris as separate recordings), so the heliocentric transfer lives in a
            // non-owner member. The per-window substitution then re-aims ONLY each member's
            // heliocentric leg(s) (ReaimPlaybackResolver / ReaimSegmentAssembler.
            // ReplaceHeliocentricLeg) and leaves body-relative legs faithful, so classifying
            // across the whole chain and substituting per-member is consistent (no half-apply).
            // Classify PER-MEMBER, not the flattened multi-member gather. A member parked in orbit
            // DURING the transfer (a station, a tug, a jettisoned stage left in LKO) interleaves
            // its orbit segments with the transfer member's heliocentric coast in the flattened
            // startUT-sorted list. That broke both algorithms in playtest: the classifier's
            // backward walk from the target SOI coast hit an interleaved launch-body segment and
            // stopped (transfer = the last coast only -> a too-short tof -> a bogus re-aimed
            // geometry), and the loiter compressor cut the interleaved launch-body loiter whose UT
            // range OVERLAPS the transfer (excising the transfer itself). The transfer is ONE
            // member's continuous heliocentric arc, so classify each member's own segments; the
            // member that yields a supported plan is the re-aim source and ITS segments drive the
            // loiter cuts (only its parking is compressed, never another member's overlapping
            // loiter). Members with no heliocentric leg (the parked station) classify as
            // unsupported and loop faithfully alongside.
            ReaimMissionPlan plan = ReaimMissionPlan.Unsupported(null, "no member yields a re-aim transfer");
            List<OrbitSegment> transferSegments = null;
            int supportedMemberIndex = -1;
            int gatheredCount = 0;
            // The per-member verdicts, held until every member is classified. The LOG lines are
            // emitted in a second pass (same order, same gate, same text) because the split-sibling
            // annotation below is a statement about the member's SIBLINGS - it cannot be written
            // while the siblings are still unclassified. Nothing else about pass 1 changed.
            //
            // The gate is read ONCE and the list stays null when logging is off, so a suppressed
            // build allocates nothing here and pins no member's segment list alive past its own
            // iteration - the diagnostic really is skipped entirely, not merely unprinted.
            bool diagEnabled = !SuppressLogging;
            List<ReaimMemberVerdict> memberVerdicts =
                diagEnabled ? new List<ReaimMemberVerdict>() : null;
            for (int mi = 0; mi < memberIndices.Count; mi++)
            {
                int midx = memberIndices[mi];
                if (midx < 0 || midx >= committed.Count)
                    continue;
                Recording mrec = committed[midx];
                if (mrec == null || mrec.OrbitSegments == null || mrec.OrbitSegments.Count == 0)
                    continue;
                gatheredCount += mrec.OrbitSegments.Count;
                var msegs = new List<OrbitSegment>(mrec.OrbitSegments);
                msegs.SortCounted((a, b) => a.startUT.CompareTo(b.startUT));
                ReaimMissionPlan mp = ReaimClassifier.Classify(msegs, bodyInfo, keepFirstLeg);
                if (diagEnabled)
                    memberVerdicts.Add(new ReaimMemberVerdict
                    {
                        Ordinal = mi,
                        Recording = mrec,
                        Segments = msegs,
                        Plan = mp
                    });
                if (mp.Supported && transferSegments == null)
                {
                    plan = mp;
                    transferSegments = msegs;
                    // The destination transfer member's committed index: the member whose OWN segments
                    // classified Supported. Held LOCALLY here and published to the ref only in the
                    // ENGAGED branch below - a forced-faithful unit must carry the classifier-decline
                    // sentinel (-1) so nothing downstream can mistake it for a re-aim-shaped unit
                    // (review finding, flight-arrival lane).
                    supportedMemberIndex = midx;
                    // keep scanning only to finish the gatheredCount tally for the diagnostic
                }
            }

            // REAIM-CLASSIFIER-FRAGILE-TO-MEMBER-SPLITS, cheap interim: a load-time split spreads
            // one transfer across two chain-group siblings, and then every member declines with the
            // missing-heliocentric-leg reason - indistinguishable from a mission that never recorded
            // a transfer. Annotate the decline when the chain group (the CopySplitIdentityFields
            // marker: same ChainId + launch guid) classifies Supported as a WHOLE while no single
            // member does. DIAGNOSTIC ONLY: `plan` is not touched and the union plan the diagnostic
            // computes is discarded inside it, so no classification outcome moves. Skipped entirely
            // when logging is off - the clauses have no consumer but the log lines.
            ReaimSplitSiblingDiag.Diagnosis splitDiag = null;
            if (diagEnabled)
            {
                var facts = new List<ReaimSplitSiblingDiag.MemberFacts>(memberVerdicts.Count);
                for (int i = 0; i < memberVerdicts.Count; i++)
                {
                    ReaimMemberVerdict v = memberVerdicts[i];
                    facts.Add(ReaimSplitSiblingDiag.BuildFacts(
                        v.Ordinal, v.Recording.ChainId, v.Recording.RecordedVesselGuid,
                        v.Segments, v.Plan));
                }
                splitDiag = ReaimSplitSiblingDiag.Diagnose(facts, bodyInfo);

                // Pass 2: per-member classify verdict. The classifier returns a per-member reason
                // but the gather kept only the chosen-supported member's details, so a "why
                // transferMemberSegs=0" diagnosis had to be reverse-engineered from the recording.
                // Log each member's verdict (member count is bounded) so the decline reason is
                // visible in KSP.log directly. The split-sibling clause is appended OUTSIDE the
                // quoted reason: the classifier did not say it, this builder did.
                for (int i = 0; i < memberVerdicts.Count; i++)
                {
                    ReaimMemberVerdict v = memberVerdicts[i];
                    ReaimMissionPlan mp = v.Plan;
                    List<OrbitSegment> msegs = v.Segments;
                    ParsekLog.Verbose("ReaimDiag",
                        $"mission='{mission.Name}' member#{v.Ordinal} segs={msegs.Count} " +
                        $"startBody={(msegs.Count > 0 ? msegs[0].bodyName : "none")} " +
                        $"supported={mp.Supported}" +
                        (mp.Supported
                            ? $" target={mp.TargetBody} parking={mp.DepartedFromHeliocentricPark}"
                            : $" reason='{mp.Reason}'") +
                        (splitDiag.ClauseFor(i) ?? string.Empty));
                }
            }

            if (!plan.Supported && TryReadCutTransfer(committed, memberIndices, bodyInfo, keepFirstLeg,
                    out ReaimMissionPlan cutPlan, out List<OrbitSegment> cutSegments, out int cutMemberIndex))
            {
                plan = cutPlan;
                transferSegments = cutSegments;
                supportedMemberIndex = cutMemberIndex;
                LogCutTransfer(mission, committed, plan, supportedMemberIndex);
            }

            // A flight that starts at a moon (todo REAIM-MOON-LAUNCH): the classifier refuses one whose
            // whole flight is a single recording, and aims one cut at the planet without knowing the
            // moon has to be in place.
            List<GhostPlaybackLogic.LoopCut> moonCuts = null;
            ReaimWindowPlanner.ReaimWindowSchedule? moonSchedule = request.ForceFaithful || request.Settings.FollowsEarlierRules
                ? null
                : ResolveMoonLaunch(
                    request, moonRefusal, roomToWaitAtTarget, ref plan, ref transferSegments, ref supportedMemberIndex, out moonCuts);
            // One that leaves a real station is timed to it the same way.
            if (!moonSchedule.HasValue && !request.ForceFaithful && !request.Settings.FollowsEarlierRules)
                moonSchedule = ResolveStationLaunch(
                    request, plan, transferSegments, supportedMemberIndex, roomToWaitAtTarget, out moonCuts);

            // Diagnostic: dump the transfer member's segments + the classifier's transfer
            // measurement so a save reload reveals the recorded structure (which segment is the
            // transfer, where any loiter is, what the loiter detector + classifier see). Verbose,
            // one-shot per build.
            LogReaimDiagDump(mission, plan, transferSegments, gatheredCount, bodyInfo);

            // The per-member classify loop above runs UNCONDITIONALLY (also when the player forces
            // faithful playback), so the ReaimDiag verdicts still prove the member IS re-aim
            // supported - the forced-faithful line below is then the only difference from an
            // auto-engaged build.
            if (plan.Supported && !request.ForceFaithful)
            {
                // Publish the transfer-member identity ONLY on the engaged path (see the
                // classify-loop comment: forced-faithful keeps the decline sentinel).
                launch.TransferMemberIndex = supportedMemberIndex;
                // Congruent-window schedule: the windows are RecordedDepartureUT + k*synodic
                // (the bodies' relative configuration recurs every synodic period), and each
                // window re-solves the transfer for the target's actual position using the
                // RECORDED tof - so the transfer stays congruent to the recorded one and fits
                // the recorded span exactly. Needs only the two solar orbital periods.
                double pOrigin = bodyInfo.OrbitPeriod(plan.LaunchBody);
                double pTarget = bodyInfo.OrbitPeriod(plan.TargetBody);

                List<ReaimLoiterCompressor.LoiterRun> freeLaps =
                    LapsEveryShipLetsChange(request, supportedMemberIndex, transferSegments);
                List<GhostPlaybackLogic.LoopCut> cuts = moonSchedule.HasValue
                    ? moonCuts
                    : WithTheStaysOwn(KeepOneLapEach(freeLaps), plan.KeptLeg);
                double stayCut = plan.KeptLeg?.LeftOutSeconds ?? 0.0, playedSpan = SpanWithoutTheStay(request, plan, cuts);
                ReaimWindowPlanner.ReaimWindowSchedule sched = ReaimWindowPlanner.Plan(
                    pOrigin, pTarget, plan.RecordedDepartureUT, plan.RecordedTransferTofSeconds,
                    spanStartUT, spanEndUT,
                    FirstDepartureNotBeforeUT(request, plan, cuts), stayCut, playedSpan);

                // A launch that turns where it stands has nothing to line up with the planet's spin: no day
                // of room before its first launch, no pad snap, no early launch.
                if (sched.Valid && !moonSchedule.HasValue && Parsek.Reaim.OrbitDepartureTurn.IsSwitchOn
                    && !KeepsWholeDaysForTesting)
                {
                    plan.DepartureTurnInPlace = DecideDepartureTurn(
                        request, extraction, plan, supportedMemberIndex, sched, out _, out _).DepartureTurnInPlace;
                    if (TurnsInPlace(plan))
                        sched = ReaimWindowPlanner.Plan(
                            pOrigin, pTarget, plan.RecordedDepartureUT, plan.RecordedTransferTofSeconds,
                            spanStartUT, spanEndUT,
                            FirstDepartureNotBeforeUT(request, plan, cuts), stayCut, playedSpan);
                    // A planet that turns too slowly to wait for: the launch time is the turn, as at a moon.
                    else
                        moonSchedule = ResolveGroundLaunch(
                            request, plan, supportedMemberIndex, sched, cuts,
                            WithTheStaysOwn(BuildLaunchSideKeepOneCuts(freeLaps, plan.RecordedArrivalUT), plan.KeptLeg),
                            keepFirstLeg, moonRefusal, roomToWaitAtTarget, launch, playedSpan);
                }

                if (sched.Valid)
                {
                    launch.Reaim = plan;
                    launch.ReaimSchedule = sched;
                    // The synodic period dwarfs the recorded span, so the cadence is synodic and
                    // the mission is single-instance per window (overlap cadence >= span => never
                    // overlaps). The faithful zero-drift schedule does not apply to re-aim.
                    launch.PhaseAnchorUT = sched.PhaseAnchorUT;
                    launch.CadenceSeconds = Math.Max(playedSpan > 0.0 ? playedSpan : span, sched.CadenceSeconds);
                    launch.OverlapCadenceSeconds = launch.CadenceSeconds;
                    launch.RelaunchSchedule = null;

                    // Loiter compression (docs/dev/plans/reaim-loiter-compression.md): the
                    // recorded mission usually parks for a year or more waiting for the transfer
                    // window. For a SUPPLY-ROUTE loop that loiter must not replay, so excise every
                    // repeated parking orbit down to ~1 revolution. The cuts feed the shared span
                    // clock (TryComputeSpanLoopUT remaps loopUT to skip them); the phase anchor
                    // shifts LATER by the cut excised before the transfer departure so the launch
                    // still lands ~1 orbit before the (unchanged, absolute) synodic window. Empty
                    // cuts (no compressible loiter) leave the clock byte-identical to faithful.
                    // M-MIS-2 P4 (destination-loiter pre-landing trim): partition the transfer
                    // member's loiter runs so a recorded DESTINATION parking loiter can be
                    // re-timed jointly with the arrival hold (DestinationLoiterTrim) instead of
                    // disabling alignment (the shipped ArrivalHoldPlanner refusal). The
                    // launch-side cuts (runs ending at/before the SOI entry) are built at
                    // keepRevs=1 - byte-identical to today's launch-parking compression - and
                    // `cuts` (the full keepRevs=1 set) remains the byte-identical fallback when
                    // P4 does not apply. Scoped to a destination loiter in the classified
                    // transfer member; a same-launch chain continuation that records the parking
                    // in a SEPARATE member is the documented follow-up (plan B1: gather across
                    // VesselLaunchIdentity.RecordingsShareLaunch members, the M4b pattern).
                    List<ReaimLoiterCompressor.LoiterRun> loiterRuns =
                        ReaimLoiterCompressor.DetectRuns(transferSegments, bodyInfo.GravParameter,
                            lapsAsFlown: request.Settings.CountsLapsAsFlown);
                    List<GhostPlaybackLogic.LoopCut> launchSideCuts =
                        WithTheStaysOwn(BuildLaunchSideKeepOneCuts(freeLaps, plan.RecordedArrivalUT), plan.KeptLeg);
                    // A launch from a moon's ground keeps its parking there whole.
                    if (moonSchedule.HasValue)
                    {
                        launchSideCuts.RemoveAll(c => !cuts.Exists(kept => kept.StartUT == c.StartUT));
                        ClimbToStation climb = moonSchedule.Value.MoonLaunch.Climb;
                        launchSideCuts.InsertRange(0, cuts.FindAll(c => climb != null && c.EndUT <= climb.HoldUT));
                    }
                    // Apply only when the cuts leave a POSITIVE compressed span. keepRevs >= 1
                    // already guarantees each cutLength < its run duration (so totalCut < span),
                    // but gate on it explicitly to match TryComputeSpanLoopUT's effectiveSpan
                    // check: that gate falls back to the identity remap when totalCut >= span, so
                    // applying the anchor shift here without the same gate would produce a
                    // shifted-but-uncompressed clock in the (unreachable) degenerate case.
                    // Diagnostic: dump each cut (cross-reference start with the seg# dump above to
                    // see which run was excised, and whether the transfer arc was wrongly cut).
                    LogReaimPerCutDump(cuts);

                    if (cuts.Count > 0 && GhostPlaybackLogic.TotalCutLength(cuts) < span)
                    {
                        double cutBeforeDeparture = plan.RecordedDepartureUT
                            - GhostPlaybackLogic.CompressSpanUT(plan.RecordedDepartureUT, cuts);
                        launch.PhaseAnchorUT = sched.PhaseAnchorUT + cutBeforeDeparture;
                        launch.LoiterCuts = cuts;
                    }

                    // A flight that starts at a moon (owner ruling 2026-12-22): its launch goes to the
                    // whole moon orbit nearest the window. The planet's own ground has no say in it, so
                    // the pad snap and the launch hold below have nothing to align and stay off, and so
                    // does the landing reserve: the schedule already keeps the room to wait at the target.
                    bool moonLaunchEngaged = moonSchedule.HasValue;
                    if (moonLaunchEngaged)
                    {
                        sched = moonSchedule.Value;
                        launch.ReaimSchedule = sched;
                        launch.PhaseAnchorUT = sched.PhaseAnchorUT; // carries the cuts already
                        launch.CadenceSeconds = sched.CadenceSeconds;
                        launch.OverlapCadenceSeconds = launch.CadenceSeconds;
                    }

                    // Launch-pad alignment (option 1, departure side). Snap the (now loiter-shifted)
                    // launch to the launch body's recorded rotation phase so the body-fixed ascent
                    // replays from the pad EXACTLY as recorded and feeds the recorded inertial parking
                    // orbit + escape with no seam (the atmo-exit -> circular-orbit misalignment the
                    // playtest flagged). Quantizes the cadence + the schedule's window spacing to the
                    // same sidereal day so EVERY relaunch stays aligned, and moves the departure offset
                    // by the same delta so the window-index <-> launch mapping the resolver uses is
                    // preserved. Identity for a non-rotating launch body.
                    double launchRotationPeriod = bodyInfo.RotationPeriod(plan.LaunchBody);
                    // A kept first leg launches on the exact best day: the early launch lines it up. A launch
                    // that turns where it stands has no pad.
                    ReaimWindowPlanner.PadAlignResult pad = moonLaunchEngaged || plan.KeptLeg != null || TurnsInPlace(plan)
                        ? default(ReaimWindowPlanner.PadAlignResult)
                        : ReaimWindowPlanner.PadAlignLaunch(
                            launch.PhaseAnchorUT, launch.CadenceSeconds,
                            sched.FirstDepartureUT, sched.SynodicPeriodSeconds,
                            spanStartUT, launchRotationPeriod, referenceUT);

                    TryFlyTrueWindows(
                        request, plan, launchSideCuts, launchRotationPeriod, launch, ref sched, ref pad,
                        roomToWaitAtTarget, out string keepsWholeDays);

                    // Landing room reserve (W1 landings PR M, owner ruling 2026-12-19): a looped
                    // landing on the rotation hold whose whole wait (one target day, plus the
                    // launch-day term) does not fit today's cadence flies every k-th window
                    // instead, k the smallest that fits, so no flown window clamps its hold. Every
                    // other unit keeps today's cadence byte-identical. The unreserved clock (today's
                    // cadence and anchor) rides the unit so a supply route's cursors counted on it
                    // can be carried over (RouteOrchestrator.ReconcileCursorClock).
                    // Today's unit, kept so the reserve can be undone once the final arrival hold
                    // is known (UndoLandingCadenceReserve below).
                    ReaimWindowPlanner.ReaimWindowSchedule preReserveSched = sched;
                    ReaimWindowPlanner.PadAlignResult preReservePad = pad;
                    double preReserveAnchorUT = launch.PhaseAnchorUT;
                    double preReserveCadence = launch.CadenceSeconds;
                    if (!moonLaunchEngaged && request.Settings.ReservesLandingRoom && roomToWaitAtTarget) TryReserveLandingHoldRoom(
                        request, plan, launchSideCuts, launchRotationPeriod, launch, ref sched, ref pad);
                    launch.ReaimSchedule = sched;
                    if (pad.Applied && keepsWholeDays != null && !SuppressLogging)
                        ParsekLog.Info("Reaim", keepsWholeDays);
                    if (pad.Applied)
                    {
                        launch.PhaseAnchorUT = pad.PhaseAnchorUT;
                        launch.CadenceSeconds = pad.CadenceSeconds;
                        launch.OverlapCadenceSeconds = launch.CadenceSeconds;
                        sched.FirstDepartureUT = pad.FirstDepartureUT;
                        sched.SynodicPeriodSeconds = pad.SynodicPeriodSeconds;
                        sched.CadenceSeconds = pad.CadenceSeconds;
                        launch.ReaimSchedule = sched; // re-store the pad-aligned schedule the resolver reads
                        if (!SuppressLogging)
                        {
                            var pic = CultureInfo.InvariantCulture;
                            ParsekLog.Info("Reaim",
                                $"MissionLoopUnit: mission='{mission.Name}' PAD-ALIGN launch to " +
                                $"{plan.LaunchBody} rotation: siderealDay={launchRotationPeriod.ToString("F1", pic)}s " +
                                $"launchShift={pad.DeltaSeconds.ToString("F1", pic)}s " +
                                $"phaseAnchor={launch.PhaseAnchorUT.ToString("R", pic)} " +
                                $"cadence={launch.CadenceSeconds.ToString("R", pic)} " +
                                $"(launch-recLaunch)/day=" +
                                $"{((launch.PhaseAnchorUT - spanStartUT) / launchRotationPeriod).ToString("F3", pic)}");
                        }
                    }

                    // Per-loop LAUNCH ALIGNMENT gate (docs/dev/design-reaim-launch-hold-seam.md 6.3):
                    // engage the borrow-at-launch / repay-at-SOI-exit shift that closes the
                    // launch->escape render seam ONLY when PadAlignLaunch declined (cadence != synodic,
                    // the span>=synodic regime PadAlignLaunch bails on). When pad.Applied (cadence ==
                    // synodic) the pad is already globally aligned, so it must stay off (no
                    // double-correction). plan.Supported (a re-aim mission with a recorded launch-body
                    // parking orbit preceding the heliocentric leg) is the body-fixed-launch-leg
                    // precondition: a member starting already in orbit or a chained continuation with no
                    // ascent never classifies Supported with a launch-body ParkingOrbit at spanStart, so
                    // it never engages a no-op shift. The SOI-exit boundary (plan.RecordedSoiExitUT, the
                    // launch-body->heliocentric handoff) must be finite and strictly inside the span
                    // before the arrival, since the delta_N repay coast hold is inserted there. T_sid is
                    // the same rotation period PadAlignLaunch consumed; a degenerate (non-rotating)
                    // period makes ComputePerLoopLaunchAdvanceSeconds return 0, so the gate ordering is
                    // safe either way.
                    bool soiExitValid = !double.IsNaN(plan.RecordedSoiExitUT)
                        && !double.IsInfinity(plan.RecordedSoiExitUT)
                        && plan.RecordedSoiExitUT > spanStartUT
                        && plan.RecordedSoiExitUT < plan.RecordedArrivalUT;
                    if (!pad.Applied && !moonLaunchEngaged && !TurnsInPlace(plan) && plan.Supported && soiExitValid)
                    {
                        launch.LaunchHold.Engaged = true;
                        launch.LaunchHold.RotationPeriodSeconds = launchRotationPeriod;
                        launch.LaunchHold.SoiExitUT = plan.RecordedSoiExitUT;
                        if (!SuppressLogging)
                        {
                            var lic = CultureInfo.InvariantCulture;
                            ParsekLog.Info("Reaim",
                                $"MissionLoopUnit: mission='{mission.Name}' LAUNCH HOLD engaged to " +
                                $"{plan.LaunchBody} rotation (PadAlignLaunch declined -> per-loop launch advance / SOI-exit repay; " +
                                $"the boundary-overlap launch render closes the launch->escape seam on EVERY loop, including the " +
                                $"zero-slack loops the cap previously left open, via a secondary in-SOI ghost): " +
                                $"siderealDay={launchRotationPeriod.ToString("F1", lic)}s " +
                                $"soiExit={launch.LaunchHold.SoiExitUT.ToString("R", lic)} " +
                                $"phaseAnchor={launch.PhaseAnchorUT.ToString("R", lic)} " +
                                $"cadence={launch.CadenceSeconds.ToString("R", lic)}");
                        }
                    }
                    else if (!pad.Applied && !moonLaunchEngaged && !TurnsInPlace(plan) && plan.Supported && !SuppressLogging)
                    {
                        var lic = CultureInfo.InvariantCulture;
                        ParsekLog.Verbose("Reaim",
                            $"MissionLoopUnit: mission='{mission.Name}' LAUNCH HOLD declined " +
                            $"(SOI-exit boundary invalid): soiExit={plan.RecordedSoiExitUT.ToString("R", lic)} " +
                            $"spanStart={spanStartUT.ToString("R", lic)} arrival={plan.RecordedArrivalUT.ToString("R", lic)} " +
                            "- staying on faithful in-SOI render (seam remains)");
                    }

                    if (!SuppressLogging)
                    {
                        var ric = CultureInfo.InvariantCulture;
                        double totalCut = GhostPlaybackLogic.TotalCutLength(launch.LoiterCuts);
                        double recordedSpan = spanEndUT - spanStartUT;
                        ParsekLog.Info("Reaim",
                            $"MissionLoopUnit: mission='{mission.Name}' ENGAGED re-aim " +
                            $"{plan.LaunchBody}->{plan.TargetBody} via {plan.CommonAncestor}; " +
                            $"{ReaimWindowPlanner.Describe(sched)} " +
                            $"phaseAnchor={launch.PhaseAnchorUT.ToString("R", ric)} " +
                            $"cadence={launch.CadenceSeconds.ToString("R", ric)} " +
                            $"loiterCuts={(launch.LoiterCuts?.Count ?? 0).ToString(ric)} " +
                            $"cutSeconds={totalCut.ToString("F0", ric)} " +
                            $"compressedSpan={(recordedSpan - totalCut).ToString("F0", ric)}" +
                            $"/{recordedSpan.ToString("F0", ric)}");
                    }

                    // DESCENT TRIGGER decision (docs/dev/plans/reaim-descent-trigger.md). Taken before the
                    // arrival hold below, because on the parking path the hold's whole-loiter retry
                    // applies only where this trigger does not time the landing; it reads recorded data
                    // only (no hold, no cadence, no cut), and the engagement follows the hold. A re-aim
                    // looped landing whose re-aimed transfer arrives EARLIER than recorded
                    // (captureShift < 0) shifts the destination parking/capture conics ~|captureShift|
                    // earlier (PR #1177) to meet the early transfer, opening a gap before the body-fixed
                    // descent - the icon used to sit frozen across it while the descent drew at the wrong
                    // rotation. Engage the trigger so the descent member's head detaches from the loop
                    // clock and re-anchors to the first rotation-aligned moment after the icon reaches the
                    // parking-orbit deorbit point. Gated DIRECTLY on the destination parking loiter run,
                    // NOT on the arrival-hold path: a landing whose recording extracts no destination
                    // ROTATION constraint still mis-renders, and that path then never fires (the live log
                    // showed zero ARRIVAL HOLD lines for the failing subject). captureShift is the
                    // build-time equivalent of the per-window resolver value (newArrival - recordedArrival
                    // ~= HohmannTof - recordedTof), ~constant across loops. Sentinels (-1 / NaN) keep every
                    // other unit byte-identical.
                    ReaimLoiterCompressor.LoiterRun descentRun = default(ReaimLoiterCompressor.LoiterRun);
                    bool foundDescentRun = false;
                    for (int dr = 0; dr < loiterRuns.Count; dr++)
                    {
                        ReaimLoiterCompressor.LoiterRun run = loiterRuns[dr];
                        // The destination parking loiter = the target-body run after arrival with the most
                        // recorded revolutions (the deorbit follows it). A launch-side depot run ends
                        // before arrival and is excluded.
                        if (run.BodyName == plan.TargetBody && run.EndUT > plan.RecordedArrivalUT
                            && run.WholeRevs >= 1
                            && !double.IsNaN(run.PeriodSeconds) && run.PeriodSeconds > 0.0
                            && (!foundDescentRun || run.WholeRevs > descentRun.WholeRevs))
                        {
                            descentRun = run;
                            foundDescentRun = true;
                        }
                    }
                    double descTrot = bodyInfo.RotationPeriod(plan.TargetBody);
                    double descGeomTof = TransferWindowMath.HohmannTransferTimeSeconds(
                        ReaimClassifier.HeliocentricSemiMajorAxis(plan.LaunchBody, plan.CommonAncestor, bodyInfo),
                        ReaimClassifier.HeliocentricSemiMajorAxis(plan.TargetBody, plan.CommonAncestor, bodyInfo),
                        bodyInfo.GravParameter(plan.CommonAncestor));
                    // The geometric shift is what the resolver applies to the capture conics on the
                    // heliocentric PARKING path only; a direct transfer departs from the launch body's
                    // centre and its conics are drawn at their recorded times (shift 0). The trigger
                    // keeps the geometric shift on the direct path only where the fence below keeps
                    // today's trigger (no hold that aligns this arrival, or no room for it).
                    double descGeomShift = double.IsNaN(descGeomTof)
                        ? double.NaN : descGeomTof - plan.RecordedTransferTofSeconds;
                    bool descDirectPath = ReaimSegmentAssembler.DepartsFromLaunchBodyCenter(
                        plan.DepartedFromHeliocentricPark);
                    double descCaptureShift = descGeomShift;

                    // SEAM = the transfer member's last (max-endUT) non-predicted target-body OrbitSegment
                    // end. This is where the in-orbit capture/parking/deorbit-transition conics end and the
                    // separate body-fixed approach members begin; it is the descent clip's re-anchor point
                    // (RecordedDeorbitUT). NOT descentRun.EndUT (the PARKING-loiter end, which is earlier and
                    // mid-conic - the deorbit-transition orbits seg#13-17 continue past it). conicEnd =
                    // RecordedDeorbitUT + captureShift then lands on the SHIFTED conic's end (PR #1177).
                    double seamUT = double.NaN;
                    if (transferSegments != null)
                    {
                        for (int s = 0; s < transferSegments.Count; s++)
                        {
                            OrbitSegment seg = transferSegments[s];
                            if (!seg.isPredicted && seg.bodyName == plan.TargetBody
                                && (double.IsNaN(seamUT) || seg.endUT > seamUT))
                                seamUT = seg.endUT;
                        }
                    }

                    // DESCENT MEMBER SET = the post-parking body-fixed approach members (the chain tail on
                    // the target body starting at/after the seam). A re-aim looped arrival continues PAST the
                    // destination arrival as one or more SEPARATE committed recordings (each a member); they
                    // all share ONE re-anchored clip and ONE trigger, each rendering only its own window
                    // slice. Identification is pure (DescentTrigger.SelectDescentMemberIndices); the EPS
                    // tolerates sub-second seam jitter.
                    const double descentSeamEpsSeconds =
                        Parsek.Reaim.DescentTrigger.DefaultSeamEpsSeconds;
                    var descentArrivalInfos =
                        new List<Parsek.Reaim.DescentTrigger.MemberArrivalInfo>(memberIndices.Count);
                    for (int mi2 = 0; mi2 < memberIndices.Count; mi2++)
                    {
                        int midx = memberIndices[mi2];
                        if (midx < 0 || midx >= committed.Count)
                            continue;
                        double mStart = memberWindowByIndex.TryGetValue(
                                midx, out GhostPlaybackLogic.LoopUnit.MemberWindow mw)
                            ? mw.StartUT
                            : committed[midx].StartUT;
                        descentArrivalInfos.Add(new Parsek.Reaim.DescentTrigger.MemberArrivalInfo(
                            midx, mStart, MemberStartBody(committed[midx])));
                    }
                    int[] descentSet = Parsek.Reaim.DescentTrigger.SelectDescentMemberIndices(
                        descentArrivalInfos, seamUT, plan.TargetBody, descentSeamEpsSeconds);

                    // The descent set's per-member windows (sorted by start) drive DescentEndUT and the
                    // contiguity / seam guards. DescentEndUT = the LAST descent member's recorded EndUT
                    // (NOT spanEndUT, which can include route-excluded intervals).
                    var descentWindows =
                        new List<GhostPlaybackLogic.LoopUnit.MemberWindow>(descentSet.Length);
                    for (int k = 0; k < descentSet.Length; k++)
                        if (memberWindowByIndex.TryGetValue(
                                descentSet[k], out GhostPlaybackLogic.LoopUnit.MemberWindow mw2))
                            descentWindows.Add(mw2);
                    descentWindows.Sort((a, b) => a.StartUT.CompareTo(b.StartUT));

                    // Build-time engage/decline decision (contiguity / seam-match / conic-region safety
                    // gates) extracted to the pure, xUnit-tested DescentTrigger.EvaluateEngage so a
                    // regression in any guard is caught by CI. descentWindows is ascending by StartUT.
                    Parsek.Reaim.DescentTrigger.DescentEngageDecision descentDecision =
                        Parsek.Reaim.DescentTrigger.EvaluateEngage(
                            foundDescentRun, descentWindows, descentSet.Length, seamUT,
                            descCaptureShift, descTrot, plan.RecordedSoiExitUT, descentSeamEpsSeconds);
                    bool parkingTriggerTimesArrival = !descDirectPath && descentDecision.Engage;

                    // Destination-SOI arrival alignment (re-aim cross-parent arrival): the loop-clock
                    // arrival HOLD that defers the in-SOI replay so the destination-side phase recurs
                    // to recorded - the destination's ROTATION at the deorbit for a landing, or the
                    // destination STATION's orbital phase at the SOI entry for an orbit-rendezvous
                    // (M4c Tier 2, T_station for T_rot). None (hold 0) for rotation alignment off /
                    // an unsupported destination (incl. the D8 dual-constraint shapes, which carry
                    // the amber reason) / an orbit-only no-station arrival, leaving the span clock
                    // byte-identical. extraction is in scope; phaseAnchorUT + loiterCuts are final
                    // (post pad-align).
                    // M-MIS-2 P4: a Supported landing whose destination parking loiter would
                    // otherwise trip the ArrivalHoldPlanner refusal takes the joint trim+hold
                    // path - re-time the destination loiter (keepRevs) so the deorbit aligns,
                    // and assemble the final cuts = launch-side cuts, one lap of every other part
                    // of that loiter (PartToRetime) + the re-timed destination cut. EVERY other shape (no destination loiter, station, orbit-only, Drop,
                    // unsupported, degenerate) returns None and falls through to the shipped
                    // ComputeArrivalHold with `loiterCuts == cuts`, byte-identical to today.
                    List<ReaimLoiterCompressor.LoiterRun> partToRetime = PartToRetime(
                        loiterRuns, freeLaps, launchSideCuts, committed, memberWindowByIndex, plan.TargetBody,
                        plan.RecordedArrivalUT, FirstGroundUT(extraction, plan.TargetBody, spanStartUT),
                        out List<GhostPlaybackLogic.LoopCut> cutsBeside);
                    DestinationLoiterTrim.DestinationLoiterTrimResult destTrim =
                        TrySolveDestinationLoiterTrim(
                            extraction, plan, partToRetime, cutsBeside, ArrivalAnchorUT(launch),
                            spanStartUT, span, transitedBodyRotationMode, bodyInfo, turnsPastMoons, request);
                    // The re-timer lines the planet up from its cut on. A flight that goes through the air and
                    // back to space is drawn over the ground on both sides of any cut
                    // (OrbitArrivalTurn.AirPass.cs), so every parking orbit there stays whole where the cadence
                    // has room for it (one that stays in orbit after a low pass: only where the turn takes it).
                    if (KeepLoiterAfterAirPassWhole(
                            mission, request.Tree, request.Structure, committed, memberIndices, launch.TransferMemberIndex, extraction, plan, destTrim,
                            launch.LoiterCuts, launchSideCuts, transitedBodyRotationMode, ArrivalAnchorUT(launch), spanStartUT,
                            spanEndUT, bodyInfo, ArrivalCadenceSeconds(launch), span,
                            launch.LaunchHold.Engaged ? launch.LaunchHold.RotationPeriodSeconds : double.NaN,
                            descDirectPath, descentDecision.Engage, roomToWaitAtTarget, turnsPastMoons, landsWithItsProbes,
                            out ArrivalHoldPlanner.ArrivalHoldResult wholeHold,
                            out IReadOnlyList<GhostPlaybackLogic.LoopCut> wholeCuts))
                    {
                        launch.ArrivalHold = wholeHold;
                        launch.LoiterCuts = wholeCuts;
                    }
                    else if (destTrim.Applied)
                    {
                        destTrim = ServeTheLanding(
                            mission.Name, destTrim, committed, memberIndices, memberWindowByIndex, extraction, plan,
                            partToRetime, cutsBeside, ArrivalAnchorUT(launch), spanStartUT, span, transitedBodyRotationMode,
                            bodyInfo, ArrivalCadenceSeconds(launch), launch.LaunchHold.Engaged ? launch.LaunchHold.RotationPeriodSeconds : double.NaN,
                            parkingTriggerTimesArrival, roomToWaitAtTarget, turnsPastMoons, request);
                        launch.RetimedForUT = destTrim.ServedUT;
                        launch.LandsWithinALap = destTrim.FromALevelOrbit;
                        if (destTrim.CutsOverTheGround)
                        {
                            plan.CutOverTheGround = destTrim.DestinationCut;
                            plan.CoastAfterTheCut = destTrim.CoastAfterTheCut;
                            if (!SuppressLogging)
                                ParsekLog.Verbose("Reaim", string.Format(CultureInfo.InvariantCulture,
                                    "laps left out over the ground: from={0:F1} seconds={1:F1} on {2}, then {3}",
                                    destTrim.DestinationCut.StartUT, destTrim.DestinationCut.LengthSeconds, plan.TargetBody,
                                    destTrim.CoastAfterTheCut.HasValue
                                        ? "a coast of its own to " + destTrim.CoastAfterTheCut.Value.endUT.ToString("F1", CultureInfo.InvariantCulture)
                                        : "the recorded orbit"));
                        }
                        // Reassigning loiterCuts here is consistent with the cutBeforeDeparture
                        // phase-anchor shift already computed from the full `cuts`: every cut that
                        // differs between `cuts` and `p4Cuts` (the dropped post-arrival keepRevs=1
                        // dest cut, the re-timed dest cut) starts at/after the SOI entry, hence
                        // after the departure, so it contributes 0 to CompressSpanUT(departureUT)
                        // and the shift is identical either way.
                        var p4Cuts = new List<GhostPlaybackLogic.LoopCut>(cutsBeside);
                        if (destTrim.HasDestinationCut)
                            p4Cuts.Add(destTrim.DestinationCut);
                        p4Cuts.Sort((a, b) => a.StartUT.CompareTo(b.StartUT));
                        launch.LoiterCuts = p4Cuts;
                        // None-based construction so the joint-hold fields keep their documented
                        // NaN/0 "not joint" sentinels (a bare object initializer would zero them).
                        launch.ArrivalHold = ArrivalHoldPlanner.ArrivalHoldResult.None;
                        launch.ArrivalHold.HoldSeconds = destTrim.HoldSeconds;
                        launch.ArrivalHold.HoldAtUT = destTrim.HoldAtUT;
                        launch.ArrivalHold.AlignPeriodSeconds = destTrim.AlignPeriodSeconds;
                        launch.ArrivalHold.Applied = true;
                        if (!SuppressLogging)
                        {
                            var aic = CultureInfo.InvariantCulture;
                            ParsekLog.Info("Reaim",
                                $"MissionLoopUnit: mission='{mission.Name}' ARRIVAL HOLD dest={plan.TargetBody} " +
                                $"kind=rotation keepRevs={destTrim.DestinationKeepRevs.ToString(aic)}/" +
                                $"{destTrim.DestinationWholeRevs.ToString(aic)} " +
                                $"cutLen={(destTrim.HasDestinationCut ? destTrim.DestinationCut.LengthSeconds.ToString("F0", aic) : "0")}s " +
                                $"Talign={destTrim.AlignPeriodSeconds.ToString("R", aic)}s " +
                                $"hold={destTrim.HoldSeconds.ToString("R", aic)}s at " +
                                $"recordedArrivalUT={plan.RecordedArrivalUT.ToString("R", aic)} " +
                                $"(re-timed destination loiter, mode={transitedBodyRotationMode})");
                        }
                    }
                    else
                    {
                        // Moon configuration hold (a lone moon after the planet arrival, or the
                        // M-MIS-6 multi-moon tour): every moon encounter is aligned by ONE hold at
                        // the SOI entry, which holds only while the recorded in-SOI timeline is
                        // rigid, so the hold is tried with the destination loiter whole (launch-side
                        // cuts only; the phase anchor shift above counts cuts before the departure
                        // only). When that hold still declines, the original cuts come back so the
                        // loop at least keeps its compressed loiter. Every other shape runs the
                        // shipped ComputeArrivalHold on the cuts unchanged.
                        launch.ArrivalHold = ComputeArrivalHoldKeepingMoonLoiterWhole(
                            mission.Name, extraction, plan, launch.LoiterCuts, launchSideCuts,
                            transitedBodyRotationMode, ArrivalAnchorUT(launch), spanStartUT, bodyInfo,
                            launch.CadenceSeconds, ArrivalCadenceSeconds(launch), span, out launch.LoiterCuts);
                        // W1 landings A2 (and S2 for the parking path): a landing or station dock whose
                        // plain hold refused a destination loiter cut, and whose descent no parking-path
                        // trigger times, retries it with that loiter whole.
                        launch.ArrivalHold = RetryPlainHoldKeepingDestinationLoiterWhole(
                            mission.Name, extraction, plan, launch.ArrivalHold, launch.LoiterCuts, launchSideCuts,
                            transitedBodyRotationMode, ArrivalAnchorUT(launch), spanStartUT, bodyInfo,
                            ArrivalCadenceSeconds(launch), span,
                            launch.LaunchHold.Engaged ? launch.LaunchHold.RotationPeriodSeconds : double.NaN,
                            parkingTriggerTimesArrival,
                            out launch.LoiterCuts, roomToWaitAtTarget, launch.CadenceSeconds);
                        if (launch.ArrivalHold.Applied && !SuppressLogging)
                        {
                            var aic = CultureInfo.InvariantCulture;
                            string kind = launch.ArrivalHold.IsConfigHold
                                ? "config"
                                : launch.ArrivalHold.IsJointHold
                                    ? "joint" : (launch.ArrivalHold.IsStationHold ? "station" : "rotation");
                            ParsekLog.Info("Reaim",
                                $"MissionLoopUnit: mission='{mission.Name}' ARRIVAL HOLD dest={plan.TargetBody} " +
                                $"kind={kind} " +
                                (launch.ArrivalHold.IsStationHold
                                    ? $"pid={launch.ArrivalHold.AlignAnchorPid.ToString(aic)} "
                                    : "") +
                                $"Talign={launch.ArrivalHold.AlignPeriodSeconds.ToString("R", aic)}s " +
                                (launch.ArrivalHold.IsJointHold
                                    ? $"Trot={launch.ArrivalHold.JointSecondaryPeriodSeconds.ToString("R", aic)}s " +
                                      $"rotTol={launch.ArrivalHold.JointSecondaryToleranceSeconds.ToString("F1", aic)}s " +
                                      $"budget={launch.ArrivalHold.JointMaxWholeHoldPeriods.ToString(aic)} " +
                                      $"k={launch.ArrivalHold.JointChosenWindowK.ToString(aic)} " +
                                      $"residual={launch.ArrivalHold.JointResidualSeconds.ToString("F1", aic)}s "
                                    : "") +
                                (launch.ArrivalHold.IsConfigHold
                                    ? $"moons={launch.ArrivalHold.ConfigMoonCount.ToString(aic)} " +
                                      $"alignedWindows={launch.ArrivalHold.ConfigAlignedWindowHorizon.ToString(aic)} " +
                                      $"window1Residual={launch.ArrivalHold.ConfigFirstWindowResidualSeconds.ToString("F1", aic)}s "
                                    : "") +
                                $"hold={launch.ArrivalHold.HoldSeconds.ToString("R", aic)}s at " +
                                $"recordedArrivalUT={plan.RecordedArrivalUT.ToString("R", aic)} " +
                                $"(aligns the {(launch.ArrivalHold.IsConfigHold ? (launch.ArrivalHold.ConfigMoonCount == 1 ? "moon orbital" : "multi-moon configuration") : launch.ArrivalHold.IsJointHold ? (launch.ArrivalHold.IsStationHold ? "station orbital + landing rotation" : "two moon") : launch.ArrivalHold.IsStationHold ? "station orbital" : "deorbit rotation")} " +
                                $"phase{(launch.ArrivalHold.IsJointHold || launch.ArrivalHold.IsConfigHold ? "s" : "")}, mode={transitedBodyRotationMode})");
                        }
                    }

                    // The reserve makes room for the rotation hold only; a landing whose final hold
                    // is not applied (a destination cut the trim cannot re-time, e.g. a capture
                    // ellipse then a one-revolution lower orbit) gets today's unit back: today's
                    // cadence and anchor, pad alignment, launch hold and no unreserved clock. The
                    // hold is not recomputed: its refusal reads the cuts and the destination shape,
                    // not the anchor or the cadence. Runs before the descent trigger's fence reads
                    // the arrival hold, the cadence and the launch hold.
                    if (!double.IsNaN(launch.Unreserved.CadenceSeconds) && !launch.ArrivalHold.Applied
                        && !(request.StationsAtMoons?.RoomToWaitDocked > 0.0))
                    {
                        UndoLandingCadenceReserve(
                            mission.Name, plan.TargetBody, preReserveSched, preReservePad,
                            preReserveAnchorUT, preReserveCadence,
                            plan.Supported && soiExitValid && !TurnsInPlace(plan), launchRotationPeriod, plan.RecordedSoiExitUT,
                            ref sched, ref launch.PhaseAnchorUT, ref launch.CadenceSeconds, ref launch.OverlapCadenceSeconds,
                            ref launch.LaunchHold.Engaged, ref launch.LaunchHold.RotationPeriodSeconds, ref launch.LaunchHold.SoiExitUT,
                            ref launch.Unreserved.CadenceSeconds, ref launch.Unreserved.PhaseAnchorUT);
                        launch.ReaimSchedule = sched;
                    }

                    // A parking-path trigger times the landing from the window's shifted conic end and
                    // leaves the arrival hold out of that time. The two agree while the shift is 0 (a
                    // faithful window) or moves the conic end before the hold's place on the clock (the
                    // SOI entry). In between, a hold would freeze the ship at the SOI edge while the
                    // trigger starts its descent, up to a target day early, so the hold is given up and
                    // the ship waits for its site in the parking orbit instead. The cuts, and a cadence
                    // reserved for the wait, stay: the trigger waits up to the same target day.
                    if (parkingTriggerTimesArrival && ParkingTriggerDisplacesArrivalHold(
                            launch.ArrivalHold, descCaptureShift, seamUT))
                    {
                        if (!SuppressLogging)
                        {
                            var phic = CultureInfo.InvariantCulture;
                            ParsekLog.Info("ReaimDescent",
                                $"MissionLoopUnit: mission='{mission.Name}' arrival hold given up path=parking " +
                                $"reason=trigger-times-landing dest={plan.TargetBody} " +
                                $"hold={launch.ArrivalHold.HoldSeconds.ToString("R", phic)}s " +
                                $"captureShift={descCaptureShift.ToString("R", phic)}s " +
                                $"entryToDeorbit={(seamUT - launch.ArrivalHold.HoldAtUT).ToString("R", phic)}s " +
                                "(the ship waits in its parking orbit, not at the SOI edge)");
                        }
                        launch.ArrivalHold = launch.ArrivalHold.IsStationOnlyFallback
                            ? ArrivalHoldPlanner.ArrivalHoldResult.NoneWithAmber(
                                "landing rotation + station rendezvous at '" + plan.TargetBody +
                                "': no wait suits both, only the landing is timed")
                            : ArrivalHoldPlanner.ArrivalHoldResult.None;
                    }

                    // DIRECT-PATH FENCE (W1 landings PR A, todo REAIM-DIRECT-DESCENT-TRIGGER-EARLY): on
                    // the direct path the geometric shift times the trigger off a conic end the drawn
                    // conics never reach, so the descent or docking approach plays before the ship
                    // arrives. The trigger is left off only where the unit's arrival hold aligns this
                    // arrival and fits the cadence (DescentTrigger.DecideDirectPathTrigger); everywhere
                    // else it stays engaged on the geometric shift, today's early play at the recorded
                    // site, with one line naming why.
                    Parsek.Reaim.DescentTrigger.DirectPathTriggerFence descFence =
                        Parsek.Reaim.DescentTrigger.DirectPathTriggerFence.ParkingPath;
                    string descFenceShape = null;
                    double descFenceCompressedSpan = double.NaN;
                    double descFenceLaunchPeriod = launch.LaunchHold.Engaged ? launch.LaunchHold.RotationPeriodSeconds : double.NaN;
                    if (descDirectPath)
                    {
                        bool fenceLanding = false;
                        bool fenceStationDock = false;
                        if (descentDecision.Engage)
                        {
                            DestinationConstraintExtractor.DestinationConstraintSet fenceDestSet =
                                DestinationConstraintExtractor.ExtractDestinationConstraints(
                                    extraction.Constraints, plan.TargetBody, bodyInfo);
                            fenceLanding = fenceDestSet.HasLandingRotation;
                            fenceStationDock = fenceDestSet.HasStation;
                            descFenceShape = fenceLanding
                                ? (fenceDestSet.HasStation ? "landing+station" : "landing")
                                : (fenceStationDock ? "dock" : "orbit");
                            double fenceTotalCut = GhostPlaybackLogic.TotalCutLength(launch.LoiterCuts);
                            descFenceCompressedSpan = (fenceTotalCut > 0.0 && fenceTotalCut < span)
                                ? span - fenceTotalCut : span;
                        }
                        descFence = Parsek.Reaim.DescentTrigger.DecideDirectPathTrigger(
                            true, descentDecision.Engage, launch.ArrivalHold, fenceLanding, fenceStationDock,
                            descFenceCompressedSpan, descFenceLaunchPeriod, ArrivalCadenceSeconds(launch), roomToWaitAtTarget);
                        if (!Parsek.Reaim.DescentTrigger.KeepsGeometricShift(descFence))
                        {
                            descCaptureShift = 0.0;
                            descentDecision = Parsek.Reaim.DescentTrigger.EvaluateEngage(
                                foundDescentRun, descentWindows, descentSet.Length, seamUT,
                                descCaptureShift, descTrot, plan.RecordedSoiExitUT, descentSeamEpsSeconds);
                        }
                        if (descFence != Parsek.Reaim.DescentTrigger.DirectPathTriggerFence.NotEngaged
                            && !SuppressLogging)
                        {
                            var fic = CultureInfo.InvariantCulture;
                            bool kept = Parsek.Reaim.DescentTrigger.KeepsGeometricShift(descFence);
                            string reason = descFence == Parsek.Reaim.DescentTrigger.DirectPathTriggerFence.KeepNoRoom
                                ? "no-room" : "no-hold";
                            ParsekLog.Info("ReaimDescent",
                                $"MissionLoopUnit: mission='{mission.Name}' descent trigger " +
                                (kept ? $"kept path=direct reason={reason} " : "left path=direct reason=hold ") +
                                $"dest={plan.TargetBody} shape={descFenceShape} " +
                                $"hold={Parsek.Reaim.DescentTrigger.DescribeArrivalHoldKind(launch.ArrivalHold)} " +
                                $"Talign={launch.ArrivalHold.AlignPeriodSeconds.ToString("R", fic)}s " +
                                $"compressedSpan={descFenceCompressedSpan.ToString("R", fic)} " +
                                $"launchHold={descFenceLaunchPeriod.ToString("R", fic)}s " +
                                $"cadence={launch.CadenceSeconds.ToString("R", fic)} " +
                                $"geomShift={descGeomShift.ToString("R", fic)}s " +
                                $"appliedShift={descCaptureShift.ToString("R", fic)}s " +
                                (kept
                                    ? "(today's early play at the recorded site)"
                                    : "(the arrival hold times the descent after the arrival)"));
                        }
                    }
                    double descentSetEndUT = descentDecision.SetEndUT;
                    double descentSetMinStartUT = descentDecision.SetMinStartUT;
                    double conicEndRecorded = seamUT + descCaptureShift; // for the engage log line below
                    bool descentEngage = descentDecision.Engage;
                    plan.ParkingKeepsRecordedFlightTime = plan.DepartedFromHeliocentricPark && !descentEngage
                        && ReaimWindowPlanner.IsUnderOneRevolution(plan.RecordedTransferTofSeconds,
                            plan.HeliocentricLeg.semiMajorAxis, bodyInfo.GravParameter(plan.CommonAncestor));
                    if (plan.ParkingKeepsRecordedFlightTime)
                    {
                        launch.Reaim = plan;
                        if (!SuppressLogging)
                            ParsekLog.Info("Reaim",
                                $"MissionLoopUnit: mission='{mission.Name}' parking path keeps the recorded flight time " +
                                $"dest={plan.TargetBody} " +
                                $"tof={plan.RecordedTransferTofSeconds.ToString("R", CultureInfo.InvariantCulture)}s " +
                                $"geomShift={descGeomShift.ToString("R", CultureInfo.InvariantCulture)}s " +
                                "(no descent trigger: the approach plays at its recorded times)");
                    }
                    if (descentEngage)
                    {
                        launch.Descent.MemberIndices = descentSet;
                        launch.Descent.RecordedDeorbitUT = seamUT;
                        launch.Descent.EndUT = descentSetEndUT;
                        launch.Descent.RotationPeriodSeconds = descTrot;
                        launch.Descent.LoiterPeriodSeconds = descentRun.PeriodSeconds;
                        launch.Descent.CaptureShiftSeconds = descCaptureShift;
                        // S4 arrival re-stitch eligibility (docs/dev/plans/reaim-s4-arrival-restitch.md):
                        // ONLY the Supported single-destination LANDING profile is eligible. The descent
                        // trigger alone is NOT a landing discriminator - it also serves ORBITAL
                        // rendezvous/dock approaches (SelectDescentMemberIndices covers both), and rotating
                        // a dock arrival would tear at the approach members (they carry no heliocentric
                        // leg, so the resolver leaves them UNROTATED) while a T_rot-based trigger offset is
                        // meaningless for a station-phase target. Require a destination LANDING ROTATION
                        // constraint (a recorded body-fixed surface arrival), no station anchor, and the
                        // rotation-alignment mode not Drop - the same discriminators the arrival-hold path
                        // uses. When eligible, stamp the plan copy the LoopUnit stores (the resolver reads
                        // unit.ReaimPlan, so the per-window rotation gate rides this flag) and record the
                        // transfer member's recording id so the descent trigger reads the per-window
                        // rotation back from the SAME resolver cache entry that renders it. Every other
                        // shape leaves both defaults (false / null) = byte-identical shipped behavior.
                        DestinationConstraintExtractor.DestinationConstraintSet s4DestSet =
                            DestinationConstraintExtractor.ExtractDestinationConstraints(
                                extraction.Constraints, plan.TargetBody, bodyInfo);
                        // The S4 rigid rotation acts ONLY on the target-body-bodied arrival segments
                        // (ReplaceHeliocentricLeg gates on s.bodyName == targetBody). So it is geometrically
                        // clean ONLY when the recorded arrival arc is ENTIRELY on the target body: anything
                        // else in the destination system that sits in that arc gets left un-rotated, opening
                        // a seam at its boundary.
                        //   - A destination STATION (HasStation): its rendezvous is anchored / T_station-phased,
                        //     not target-body-rotation-phased, and the joint hold (D8 dual) already aligns it;
                        //     rotating by theta/360*T_rot would desync it. Exclude via !HasStation.
                        //   - A SOI-ENTERED MOON (ConstrainedMoonCount > 0, e.g. Ike on a Duna landing that
                        //     threads it): the moon-bodied encounter segments are NOT rotated by S4, so the
                        //     rotated target approach would tear away from the recorded moon pass. Exclude via
                        //     ConstrainedMoonCount == 0, so S4 engages only for a clean target-body-only arc.
                        // Both are fail-closed-to-shipped: the arrival renders exactly as before.
                        bool s4LandingProfile = s4DestSet.Supported && s4DestSet.HasLandingRotation
                            && !s4DestSet.HasStation
                            && s4DestSet.ConstrainedMoonCount == 0
                            && transitedBodyRotationMode != TransitedBodyRotationMode.Drop;
                        if (s4LandingProfile)
                        {
                            plan.ArrivalRestitchEligible = true;
                            launch.Reaim = plan;
                            launch.TransferMemberRecordingId =
                                launch.TransferMemberIndex >= 0 && launch.TransferMemberIndex < committed.Count
                                && committed[launch.TransferMemberIndex] != null
                                    ? committed[launch.TransferMemberIndex].RecordingId
                                    : null;
                        }
                        else if (!SuppressLogging)
                        {
                            ParsekLog.Verbose("Reaim",
                                $"MissionLoopUnit: mission='{mission.Name}' S4 restitch NOT eligible " +
                                $"(clean target-body-only landing arc required: destSupported={s4DestSet.Supported} " +
                                $"hasLandingRotation={s4DestSet.HasLandingRotation} hasStation={s4DestSet.HasStation} " +
                                $"constrainedMoons={s4DestSet.ConstrainedMoonCount} " +
                                $"mode={transitedBodyRotationMode}) - shipped arrival render (descent trigger unaffected)");
                        }
                        // PARKING-conic end (Layer A of the loiter-gap render fix): the SHIFTED
                        // destination loiter run end. A loiter run (ReaimLoiterCompressor.DetectRuns)
                        // ends at the first > 5% sma step, so descentRun.EndUT is the parking conic's
                        // last sample = the deorbit point = the start of the first deorbit-transition
                        // OrbitSegment - but descentRun comes from the transfer member's RAW recorded
                        // segments, so descentRun.EndUT is in the UNSHIFTED recorded frame. The
                        // map-presence segment lookup runs against the RE-AIMED (captureShift-SHIFTED)
                        // effective segments at the loop-shifted sample UT, so the clamp boundary MUST be
                        // in the SHIFTED frame too: descentRun.EndUT + descCaptureShift. This is the SAME
                        // frame as conicEnd (= seamUT + descCaptureShift, the deorbit-arc end) and the
                        // same frame the effective-segment lookup effUT runs in; it lands on the SHIFTED
                        // parking-conic end (one segment EARLIER than conicEnd's deorbit-arc end), so the
                        // deorbit arc no longer leaks as the loiter orbit. Distinct from
                        // descentRecordedDeorbitUT = seamUT (the LAST target-body segment end, where the
                        // deorbit-transition conics finish - too late). descCaptureShift is the
                        // build-time captureShift (= descentCaptureShift above), so the shift sign/magnitude
                        // matches conicEnd exactly.
                        launch.Descent.ParkingConicEndUT = ComputeDescentParkingConicEndUT(
                            descentRun.EndUT, descCaptureShift, conicEndRecorded,
                            out bool parkingConicEndFrameMismatch);
                        // Frame-mismatch guard (the invariant behind two failed loiter fixes): the
                        // parking-conic end and conicEnd are BOTH in the shifted frame, and the parking
                        // conic must end BEFORE the deorbit-arc end (parkingConicEnd < conicEnd). If a
                        // future edit drops the captureShift from parkingConicEnd it lands in the unshifted
                        // ~2570 frame and EXCEEDS the shifted conicEnd, which this catches. Warn-only; it
                        // can only fire on a genuine frame regression (would have caught commit 0ba10f594).
                        if (parkingConicEndFrameMismatch)
                        {
                            ParsekLog.Warn("ReaimDescent", string.Format(CultureInfo.InvariantCulture,
                                "MissionLoopUnit: mission='{0}' parking-conic-end FRAME MISMATCH: "
                                + "parkingConicEnd={1:R} >= conicEnd={2:R} (must be EARLIER, in the same "
                                + "shifted frame; likely a missing captureShift on parkingConicEnd).",
                                mission.Name, launch.Descent.ParkingConicEndUT, conicEndRecorded));
                        }

                        // C1 engage bound (loiter-orbit-gap fix): the recorded UT of the FIRST
                        // deorbit-arc polyline leg the MAP renderer draws for this transfer member.
                        // Source it from the renderer's OWN leg builder over the SAME recording so it
                        // equals the Driver's leg.startUT to the UT — sourcing it from the first
                        // below-surface OrbitSegment.startUT instead is the WRONG quantity (the
                        // renderer's leg.startUT is the first non-orbital SAMPLE UT, not a segment
                        // boundary). A bodyInfo.Radius-backed surface provider reproduces
                        // IsOrbitSegmentBelowSurface byte-for-byte (same CelestialBody.Radius); a NULL
                        // gap sampler is safe (FillFramelessGapsFromConics only inserts points INTERIOR
                        // to a gap, never before the first sample, so leg.startUT is identical). Select
                        // the FIRST (min-startUT) leg matching the renderer's deorbit-tail predicate
                        // (leg.bodyName == TargetBody && leg.endUT > seam + captureShift &&
                        // leg.endUT <= seam + 1s) — the exact window the renderer pairs to the
                        // re-anchored deorbit head.
                        if (launch.TransferMemberIndex >= 0 && launch.TransferMemberIndex < committed.Count
                            && committed[launch.TransferMemberIndex] != null)
                        {
                            string targetBody = plan.TargetBody;
                            Parsek.Display.GhostTrajectoryPolylineRenderer.BodySurfaceProvider surf =
                                (string bn, out Parsek.Display.GhostTrajectoryPolylineRenderer.BodySurfaceInfo bi) =>
                                {
                                    bi = default(Parsek.Display.GhostTrajectoryPolylineRenderer.BodySurfaceInfo);
                                    double r = bodyInfo.Radius(bn);
                                    if (double.IsNaN(r) || double.IsInfinity(r) || r <= 0.0)
                                        return false;
                                    bi.radius = r;
                                    return true;
                                };
                            var deorbitLegs = Parsek.Display.GhostTrajectoryPolylineRenderer
                                .BuildLegsForRecording(committed[launch.TransferMemberIndex], surf, null);
                            const double deorbitTailEpsSeconds = 1.0; // matches ResolveTransferLegHeadUT eps
                            // The deorbit-arc leg the renderer rides as the descent tail is the one ENDING
                            // AT the seam (the transfer member's recorded trajectory terminates there, where
                            // the descent set takes over). Select it by MAX endUT <= seam+eps — NOT the
                            // min-startUT leg in a wide (seam+captureShift, seam] window, which grabbed an
                            // earlier ~12-parking-period approach leg and engaged C1 ~51k s too early (the
                            // loiter-line regression: the icon left the parking conic across most of the
                            // loiter, killing the parking line while no deorbit leg had drawn yet).
                            if (deorbitLegs != null)
                                launch.Descent.FirstDeorbitLegStartUT = SelectDeorbitTailLegStartUT(
                                    deorbitLegs, targetBody, seamUT, deorbitTailEpsSeconds);
                            // Frame sanity (warn-only): the leg start must sit at or before the seam in
                            // the same UNSHIFTED frame; a value past the seam means a frame mix-up.
                            if (!double.IsNaN(launch.Descent.FirstDeorbitLegStartUT)
                                && launch.Descent.FirstDeorbitLegStartUT > seamUT + deorbitTailEpsSeconds)
                            {
                                ParsekLog.Warn("ReaimDescent", string.Format(CultureInfo.InvariantCulture,
                                    "MissionLoopUnit: mission='{0}' firstDeorbitLegStart={1:R} > seam={2:R} "
                                    + "(must be <= seam in the unshifted frame); ignoring (C1 falls back).",
                                    mission.Name, launch.Descent.FirstDeorbitLegStartUT, seamUT));
                                launch.Descent.FirstDeorbitLegStartUT = double.NaN;
                            }
                        }

                        if (!SuppressLogging)
                        {
                            var dic = CultureInfo.InvariantCulture;
                            ParsekLog.Info("ReaimDescent",
                                $"MissionLoopUnit: mission='{mission.Name}' DESCENT TRIGGER engaged " +
                                $"dest={plan.TargetBody} members=[{string.Join(",", descentSet)}] " +
                                $"transferMember={launch.TransferMemberIndex.ToString(dic)} " +
                                $"deorbit(seam)={launch.Descent.RecordedDeorbitUT.ToString("R", dic)} " +
                                $"setMinStart={descentSetMinStartUT.ToString("R", dic)} " +
                                $"descentEnd={launch.Descent.EndUT.ToString("R", dic)} " +
                                $"Trot={launch.Descent.RotationPeriodSeconds.ToString("R", dic)}s " +
                                $"Tpark={launch.Descent.LoiterPeriodSeconds.ToString("R", dic)}s " +
                                $"parkRevs={descentRun.WholeRevs.ToString(dic)} " +
                                $"parkingConicEnd={launch.Descent.ParkingConicEndUT.ToString("R", dic)} " +
                                $"firstDeorbitLegStart={launch.Descent.FirstDeorbitLegStartUT.ToString("R", dic)} " +
                                $"captureShift={launch.Descent.CaptureShiftSeconds.ToString("R", dic)}s " +
                                $"conicEnd={conicEndRecorded.ToString("R", dic)} " +
                                $"(geomTof={descGeomTof.ToString("F0", dic)} recordedTof={plan.RecordedTransferTofSeconds.ToString("F0", dic)})");
                            // Co-engagement note (review m4): the descent trigger and the per-loop arrival
                            // hold both rotation-align the destination via different mechanisms. The math is
                            // disjoint (conicEnd sits pre-arrival, so the hold never perturbs entryUT), but
                            // log the combination so an in-game capture proves which governs the approach.
                            if (launch.ArrivalHold.Applied)
                                ParsekLog.Info("ReaimDescent",
                                    $"MissionLoopUnit: mission='{mission.Name}' descent trigger co-engaged with " +
                                    $"ARRIVAL HOLD (hold={launch.ArrivalHold.HoldSeconds.ToString("R", dic)}s at " +
                                    $"{launch.ArrivalHold.HoldAtUT.ToString("R", dic)}); descent governs the post-parking " +
                                    "approach head, the hold only the transfer/parking icon.");
                        }
                    }
                    else if (!SuppressLogging)
                    {
                        var dic = CultureInfo.InvariantCulture;
                        ParsekLog.Verbose("ReaimDescent",
                            $"MissionLoopUnit: mission='{mission.Name}' descent trigger NOT engaged " +
                            $"(foundRun={foundDescentRun} captureShift={descCaptureShift.ToString("R", dic)} " +
                            $"Trot={descTrot.ToString("R", dic)} seam={seamUT.ToString("R", dic)} " +
                            $"descentSet=[{string.Join(",", descentSet)}] setEnd={descentSetEndUT.ToString("R", dic)} " +
                            $"contiguous={descentDecision.Contiguous} startMatchesSeam={descentDecision.StartMatchesSeam} " +
                            $"conicInRegion={descentDecision.ConicInRegion} setMinStart={descentSetMinStartUT.ToString("R", dic)}) " +
                            $"geomShift={descGeomShift.ToString("R", dic)} appliedShift={descCaptureShift.ToString("R", dic)}");
                    }

                    // ORBIT-ARRIVAL TURN eligibility (todo REAIM-SOI-EDGE-ARRIVAL-JUMP, owner rulings
                    // 2026-12-18 / 2026-12-19): an arrival that STAYS IN ORBIT at the target, with
                    // nothing else of the unit in the destination system after the arrival, gets each
                    // window's leg solved to the target's SOI shell and its recorded arrival turned to
                    // meet it (ReaimPlaybackResolver). The structural scan is pure and stored-data only
                    // (OrbitArrivalTurn.DecideEligibility); a destination station is read from a live
                    // vessel by the extractor, so a station that appears later turns the turn off. A
                    // declined unit keeps today's look and says why here, once per build.
                    {
                        DestinationConstraintExtractor.DestinationConstraintSet turnDestSet =
                            DestinationConstraintExtractor.ExtractDestinationConstraints(
                                extraction.Constraints, plan.TargetBody, bodyInfo);
                        var turnMembers = new List<Recording>(memberIndices.Count);
                        for (int tmi = 0; tmi < memberIndices.Count; tmi++)
                        {
                            int tidx = memberIndices[tmi];
                            if (tidx >= 0 && tidx < committed.Count && committed[tidx] != null)
                                turnMembers.Add(committed[tidx]);
                        }
                        List<Recording> turnRiders = CollectLoopRiders(committed, memberIndices, request.Tree);
                        IBodyInfo turnBodies = bodyInfo;
                        string turnTarget = plan.TargetBody;
                        double turnArrivalUT = plan.RecordedArrivalUT;
                        var turnInputs = new Parsek.Reaim.OrbitArrivalTurn.EligibilityInputs
                        {
                            TargetBody = plan.TargetBody,
                            CommonAncestor = plan.CommonAncestor,
                            RecordedArrivalUT = plan.RecordedArrivalUT,
                            DepartedFromHeliocentricPark = plan.DepartedFromHeliocentricPark,
                            LandingEngaged = descentEngage || plan.ArrivalRestitchEligible,
                            HasLandingRotation = turnDestSet.HasLandingRotation,
                            HasStation = turnDestSet.HasStation,
                            ConstrainedMoonCount = turnDestSet.ConstrainedMoonCount,
                            DropMode = transitedBodyRotationMode == TransitedBodyRotationMode.Drop,
                            TransferMember = launch.TransferMemberIndex >= 0 && launch.TransferMemberIndex < committed.Count
                                ? committed[launch.TransferMemberIndex]
                                : null,
                            Members = turnMembers,
                            LoopRiders = turnRiders,
                            ReferenceBodyOf = b => turnBodies.ReferenceBodyName(b),
                            // The timing of 1.0.6 kept an arrival with company in orbit as it is recorded.
                            TurnsCompanions = landsWithItsProbes,
                            MemberIndices = memberIndices,
                            StagesMayLeaveFromUT = landsWithItsProbes ? spanEndUT : (double?)null,
                            IsTiedToTheGround = r => MeetsGround(r, turnTarget, turnArrivalUT, double.PositiveInfinity, committed),
                        };
                        // Later pieces of the same vessel line (W1 step D).
                        LaterPieceSet pieceSet = IdentifyUnitLaterPieces(
                            mission.Name, request.Structure, committed, memberIndices, turnInputs.TransferMember, plan, bodyInfo);
                        turnInputs.LinePieces = OrbitTurnLinePieces(pieceSet, committed);
                        var turnCompany = new Parsek.Reaim.OrbitArrivalTurn.LandingRiderOutcome();
                        string turnDecline = request.Settings.FollowsEarlierRules
                            ? DeclineEarlierRun : Parsek.Reaim.OrbitArrivalTurn.DecideEligibility(turnInputs, turnCompany);
                        pieceSet = SettleLaterPieces(mission.Name, pieceSet, turnDecline == null, false);
                        plan.LaterPieces = turnDecline != null ? pieceSet : AddCompanions(
                            mission.Name, LaterPieceUse.ParkedRefly, pieceSet, turnCompany.TurnedCompanions, committed,
                            bodyInfo.RotationPeriod(plan.TargetBody));
                        plan.LandsWithItsProbes = turnDecline == null && turnCompany.TurnedCompanions.Count > 0;
                        plan.OrbitArrivalTurnEligible = turnDecline == null;
                        plan.OrbitArrivalTurnDecline = turnDecline;
                        launch.Reaim = plan;
                        if (!SuppressLogging)
                            ParsekLog.Info("Reaim",
                                $"MissionLoopUnit: mission='{mission.Name}' orbit-arrival turn " +
                                (turnDecline == null
                                    ? $"ELIGIBLE ({plan.LaunchBody}->{plan.TargetBody}): each window's leg aims at the {plan.TargetBody} SOI shell"
                                    : $"not eligible reason={turnDecline}" +
                                      (turnCompany.DeclinedCompanionId != null ? $" piece={turnCompany.DeclinedCompanionId}" : "") +
                                      $" ({plan.LaunchBody}->{plan.TargetBody}): today's arrival look"));

                        // LANDING TURN eligibility (W1 landings PR E1, owner rulings 2026-12-19): a
                        // looped DIRECT landing that holds at the SOI edge turns its arrival like an
                        // orbit arrival, and its clock waits psi / 360 of a target day longer at the
                        // edge so the body-fixed descent replays on its recorded spot
                        // (OrbitArrivalTurn.DecideLandingEligibility; the unit carries the window's
                        // angle as its ArrivalTurnSource below). A declined unit keeps today's look and
                        // says why here, once per build.
                        if (!plan.OrbitArrivalTurnEligible)
                        {
                            // The inputs name the hold they are asked with: a flight to several moons is
                            // asked with one of its own first.
                            Parsek.Reaim.OrbitArrivalTurn.LandingEligibilityInputs InputsWith(ArrivalHoldPlanner.ArrivalHoldResult hold)
                            {
                                Parsek.Reaim.OrbitArrivalTurn.LandingEligibilityInputs inputs = LandingTurnInputs(
                                    plan, turnDestSet, transitedBodyRotationMode, bodyInfo, hold, launch.LoiterCuts,
                                    spanStartUT, spanEndUT, ArrivalCadenceSeconds(launch),
                                    launch.LaunchHold.Engaged ? launch.LaunchHold.RotationPeriodSeconds : double.NaN,
                                    descentEngage || plan.ArrivalRestitchEligible,
                                    memberIndices, turnInputs.TransferMember, turnMembers, turnRiders);
                                inputs.TurnsPastMoons = turnsPastMoons;
                                inputs.FollowsAnchorsThroughSplits = landsWithItsProbes;
                                inputs.StagesMayLeaveFromUT = landsWithItsProbes ? spanEndUT : (double?)null;
                                return inputs;
                            }
                            double arrivalShift = FirstArrivalShiftSeconds(launch, plan.RecordedArrivalUT, spanStartUT);
                            ArrivalHoldPlanner.ArrivalHoldResult turnHold =
                                HoldForTheStationAlone(request,
                                    HoldForTheGroundPastMoons(
                                        HoldToTurnWith(launch, InputsWith(launch.ArrivalHold), turnDestSet, arrivalShift, bodyInfo),
                                        turnDestSet, turnsPastMoons && transitedBodyRotationMode != TransitedBodyRotationMode.Drop,
                                        launch.LoiterCuts, plan, arrivalShift, bodyInfo));
                            Parsek.Reaim.OrbitArrivalTurn.LandingEligibilityInputs AskedWith(ArrivalHoldPlanner.ArrivalHoldResult hold)
                            {
                                Parsek.Reaim.OrbitArrivalTurn.LandingEligibilityInputs inputs = InputsWith(hold);
                                inputs.TurnedLinePieces = LandingTurnLinePieces(pieceSet, committed);
                                AskForCompanions(ref inputs, committed, plan, launch.LoiterCuts, hold,
                                    descentEngage, bodyInfo, launch.RetimedForUT);
                                return inputs;
                            }
                            Parsek.Reaim.OrbitArrivalTurn.LandingEligibilityInputs landingInputs = AskedWith(turnHold);
                            var riderOutcome = new Parsek.Reaim.OrbitArrivalTurn.LandingRiderOutcome();
                            ClockOfTheTurn turnClock = default(ClockOfTheTurn);
                            bool meetsSeveralMoons = false;
                            if (!request.Settings.FollowsEarlierRules && launch.ReaimSchedule?.MoonLaunch?.LaunchMoon == null
                                && TryHoldForSeveralMoons(landingInputs, bodyInfo, request.StationsAtMoons != null, out ArrivalHoldPlanner.ArrivalHoldResult moonsHold))
                            {
                                Parsek.Reaim.OrbitArrivalTurn.LandingEligibilityInputs moonsInputs = AskedWith(moonsHold);
                                // The arrival is timed to those round the moons, not to one round the target itself.
                                moonsInputs.HasStation = turnDestSet.StationConstraint.HasValue
                                    || (turnDestSet.HasStation && request.StationsAtMoons == null);
                                var moonsOutcome = new Parsek.Reaim.OrbitArrivalTurn.LandingRiderOutcome();
                                meetsSeveralMoons = DecideMoonsArrival(request, moonsInputs, launch.ArrivalHold, arrivalShift, launch.CadenceSeconds,
                                    launch.ReaimSchedule?.SynodicPeriodSeconds ?? launch.CadenceSeconds, memberIndices, committed, bodyInfo, memberWindowByIndex, moonsOutcome, ref plan, out turnClock) == null;
                                if (meetsSeveralMoons)
                                {
                                    turnHold = moonsHold;
                                    landingInputs = moonsInputs;
                                    landingInputs.TargetRotationPeriodSeconds = moonsHold.AlignPeriodSeconds;
                                    riderOutcome = moonsOutcome;
                                }
                            }
                            string arrivalAmber = null;
                            string landingDecline = request.Settings.FollowsEarlierRules
                                ? DeclineEarlierRun
                                : meetsSeveralMoons
                                ? null
                                : IsHeldForOneMoon(turnHold)
                                ? DecideMoonArrival(
                                    landingInputs, turnHold, request, turnDestSet, riderOutcome,
                                    ref plan, out turnClock, out arrivalAmber)
                                : IsHeldForTheStation(request, turnHold)
                                ? DecideStationArrival(request, landingInputs, arrivalShift, riderOutcome, ref plan, ref turnHold, out turnClock)
                                : DecideLanding(request, landingInputs, launch.LoiterCuts, riderOutcome, ref plan, ref turnHold, out turnClock);
                            plan.LaterPieces = SettleLaterPieces(mission.Name, pieceSet, landingDecline == null,
                                WouldLandingTurnTakePieces(landingInputs, landingDecline, pieceSet, committed));
                            if (landingDecline == null)
                            {
                                launch.ArrivalHold = turnHold;
                                if (plan.ArrivalMoon != null || plan.ArrivalStationPid != 0)
                                    launch.ArrivalHold.AmberReason = null;
                                if (plan.MoonAim is OrbitWaitArrivalAim inOrbit && !inOrbit.IsDocked)
                                    launch.ArrivalHold.HoldAtUT = inOrbit.LeaveUT;
                                plan.LaterPieces = AddCompanions(
                                    mission.Name, LaterPieceUse.Landing, plan.LaterPieces, riderOutcome.TurnedCompanions, committed,
                                    launch.ArrivalHold.AlignPeriodSeconds);
                            }
                            if (meetsSeveralMoons && plan.MoonAim is MoonsArrivalAim severalMoons)
                                arrivalAmber = severalMoons.AmberReason;
                            if (arrivalAmber != null)
                                launch.ArrivalHold.AmberReason = arrivalAmber;
                            if (landingDecline == null && turnClock.StationThere.HasValue)
                            {
                                launch.DockAtTheMoon = new List<StationLockResult> { turnClock.StationThere.Value };
                                plan.MoonStations = new[] { MetAtTheMoon(request, turnClock.StationThere.Value) };
                            }
                            plan.LandingTurnEligible = landingDecline == null;
                            plan.LandingTurnDecline = landingDecline;
                            plan.LandsWithItsProbes = landingDecline == null && riderOutcome.NeedsRulesOf107;
                            plan.LandingHold = landingDecline == null
                                ? LandingHoldTerms(launch.ArrivalHold, launch.CadenceSeconds, launch.ReaimSchedule?.MoonLaunch,
                                    plan.ArrivesOffTheGround, turnClock, arrivalShift, request.Limits)
                                : default(Parsek.Reaim.LandingTurnHold.Terms);
                            plan.LandingTurnRiderIds = landingDecline == null && riderOutcome.TurnedRiderIds.Count > 0
                                ? riderOutcome.TurnedRiderIds.ToArray()
                                : null;
                            launch.Reaim = plan;
                            if (!SuppressLogging)
                            {
                                var lic = CultureInfo.InvariantCulture;
                                ParsekLog.Info("Reaim",
                                    $"MissionLoopUnit: mission='{mission.Name}' landing turn " +
                                    (landingDecline == null
                                        ? $"ELIGIBLE ({plan.LaunchBody}->{plan.TargetBody}): each window's leg aims at the " +
                                          $"{plan.TargetBody} SOI shell and the arrival hold waits the turn " +
                                          $"(hold={launch.ArrivalHold.HoldSeconds.ToString("R", lic)}s " +
                                          $"Trot={landingInputs.TargetRotationPeriodSeconds.ToString("R", lic)}s " +
                                          $"room={(launch.CadenceSeconds - landingInputs.CompressedSpanSeconds).ToString("R", lic)}s " +
                                          $"turnedRiders={riderOutcome.TurnedRiderIds.Count.ToString(lic)}" +
                                          (riderOutcome.TurnedRiderIds.Count > 0
                                              ? $" [{string.Join(",", riderOutcome.TurnedRiderIds)}]"
                                              : "") +
                                          (plan.ArrivalStationPid != 0 ? $" station={plan.ArrivalStationPid} {plan.ArrivalLap}" : "") +
                                          (plan.NextStation != null ? $" then station={plan.NextStation.Pid}" : "") +
                                          (plan.ArrivalMoon != null ? $" moon={plan.ArrivalMoon}" : "") +
                                          (plan.ArrivalOuterMoon != null ? $" round={plan.ArrivalOuterMoon}" : "") +
                                          (plan.PassedMoons != null ? $" passes={string.Join(",", plan.PassedMoons)}" : "") +
                                          (plan.LandsWithItsProbes ? " withItsProbes=1.0.7" : "") +
                                          AirPassClause(turnInputs.TransferMember, turnMembers, plan) + ")"
                                        : $"not eligible reason={landingDecline}" +
                                          (riderOutcome.DeclinedRiderId != null
                                              ? $" rider={riderOutcome.DeclinedRiderId}"
                                              : "") +
                                          (riderOutcome.DeclinedCompanionId != null
                                              ? $" piece={riderOutcome.DeclinedCompanionId}"
                                              : "") +
                                          $" ({plan.LaunchBody}->{plan.TargetBody}): today's landing look"));
                            }
                        }
                    }
                    return null;
                }
                if (!SuppressLogging)
                    ParsekLog.Verbose("Reaim",
                        $"MissionLoopUnit: mission='{mission.Name}' re-aim eligible " +
                        $"({plan.LaunchBody}->{plan.TargetBody}) but window plan invalid " +
                        $"({sched.Reason}); staying faithful");
                return LaunchRefusals.NoTransferWindows;
            }
            if (plan.Supported)
            {
                // forceFaithfulLoopPlayback (product knob): the mission IS re-aim eligible but the
                // player asked for the verbatim recorded trajectory on the loop clock. The launch plan
                // stays untouched - INCLUDING transferMemberIndex, published only on the
                // engaged path - so the resulting unit is byte-identical to a classifier decline
                // (faithful anchor = Math.Max(mission.LoopAnchorUT, spanEndUT), raw cadence,
                // no loiter cuts / launch hold / descent members). Info, not Verbose: this is a
                // deliberate player choice that explains an otherwise surprising playback.
                if (!SuppressLogging)
                    ParsekLog.Info("Reaim", string.Format(CultureInfo.InvariantCulture,
                        "MissionLoopUnit: mission='{0}' FORCED FAITHFUL (re-aim supported {1}->{2} "
                        + "but forceFaithfulLoopPlayback is on)",
                        mission.Name, plan.LaunchBody, plan.TargetBody));
                return LaunchRefusals.ForcedFaithful;
            }
            if (!SuppressLogging)
            {
                // The split-sibling clause is APPENDED AFTER "faithful", never spliced into the
                // reason parentheses: three committed harness lanes (V9, V11, V12) forbid the
                // exact substring `not re-aim (no member yields a re-aim transfer); faithful` as
                // their ENGAGED regression floor, and those patterns are applied with re.search.
                // A suffix keeps every one of them matching; a rewrite would silently disarm them.
                ParsekLog.Verbose("Reaim",
                    $"MissionLoopUnit: mission='{mission.Name}' not re-aim ({plan.Reason}); faithful"
                    + (splitDiag?.AggregateClause ?? string.Empty));
            }
            return LaunchRefusals.NoPlanetTransfer;
        }

        /// <summary>
        /// Re-aim diagnostic dump (phase extract of <see cref="TryBuildMissionUnit"/>): dumps the
        /// transfer member's segments + the classifier's transfer measurement, Verbose, one-shot per
        /// build. Verbatim — same gate, same lines.
        /// </summary>
        private static void LogReaimDiagDump(
            Mission mission,
            ReaimMissionPlan plan,
            List<OrbitSegment> transferSegments,
            int gatheredCount,
            IBodyInfo bodyInfo)
        {
            if (!SuppressLogging && bodyInfo != null)
            {
                var dic = CultureInfo.InvariantCulture;
                List<OrbitSegment> dumpSegs = transferSegments ?? new List<OrbitSegment>();
                ParsekLog.Verbose("ReaimDiag",
                    $"mission='{mission.Name}' gatheredSegs={gatheredCount} transferMemberSegs={dumpSegs.Count} " +
                    $"plan.Supported={plan.Supported} reason='{plan.Reason}'" +
                    (plan.Supported
                        ? $" departUT={plan.RecordedDepartureUT.ToString("F0", dic)}" +
                          $" arrivalUT={plan.RecordedArrivalUT.ToString("F0", dic)}" +
                          $" tof={plan.RecordedTransferTofSeconds.ToString("F0", dic)}" +
                          $" ancestor={plan.CommonAncestor}" +
                          $" parking={plan.DepartedFromHeliocentricPark}"
                        : ""));
                int logged = 0;
                for (int si = 0; si < dumpSegs.Count && logged < 60; si++, logged++)
                {
                    OrbitSegment s = dumpSegs[si];
                    double per = ReaimLoiterCompressor.OrbitalPeriod(
                        s.semiMajorAxis, bodyInfo.GravParameter(s.bodyName));
                    double dur = s.endUT - s.startUT;
                    ParsekLog.Verbose("ReaimDiag",
                        $"  seg#{si} {s.bodyName} [{s.startUT.ToString("F0", dic)},{s.endUT.ToString("F0", dic)}]" +
                        $" dur={dur.ToString("F0", dic)} sma={s.semiMajorAxis.ToString("R", dic)}" +
                        $" period={(double.IsNaN(per) ? "NaN" : per.ToString("F0", dic))}" +
                        $" revs={(double.IsNaN(per) || per <= 0.0 ? "-" : (dur / per).ToString("F2", dic))}" +
                        $" pred={s.isPredicted}");
                }
            }
        }

        /// <summary>
        /// Re-aim per-cut diagnostic dump (phase extract of <see cref="TryBuildMissionUnit"/>): dumps
        /// each loiter cut, Verbose. Verbatim — same gate, same lines.
        /// </summary>
        private static void LogReaimPerCutDump(List<GhostPlaybackLogic.LoopCut> cuts)
        {
            if (!SuppressLogging)
            {
                var cic = CultureInfo.InvariantCulture;
                for (int ci = 0; ci < cuts.Count && ci < 30; ci++)
                    ParsekLog.Verbose("ReaimDiag",
                        $"  cut#{ci} start={cuts[ci].StartUT.ToString("F0", cic)}" +
                        $" len={cuts[ci].LengthSeconds.ToString("F0", cic)}" +
                        $" end={cuts[ci].EndUT.ToString("F0", cic)}");
            }
        }
    }
}
