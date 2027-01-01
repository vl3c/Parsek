// ParsekTestCommandAddon partial: the EVA seam-verb executor bodies (M-C2).
// =====================================================================================
// The addon (ParsekTestCommandAddon) owns the three M-C2 EVA verb bodies + their two-phase
// completions: EvaExit / PlantFlag / EvaBoard. This split follows the design's Lane A (thin
// Unity applier on the addon) / Lane B (pure, xUnit-covered decision core) separation: every
// decision is delegated to the sibling pure surfaces (TestCommandEvaExit / TestCommandPlantFlag
// / TestCommandEvaBoard), so this file only samples live KSP state, calls the real public
// stock EVA / board / plant entry points, and stashes the verdict via SetExecResult / the
// PENDING sentinel. The two internal read-only accessors it reads
// (ParsekFlight.StructuralSplitPending / BoardMergeQuiescent) are the ONLY source touches
// outside TestCommands/ (design "What Doesn't Change").
//
// spawnEVA + FlightEVA.fetch + Part.airlock are not accessible at compile time (verified by
// the in-game EVA runtime tests, which reflect them the same way), so they are reached through
// the reflection handles below; every other surface (KerbalEVA.BoardPart / PlantFlag / fsm /
// Events / OnALadder) is public and called directly.
// =====================================================================================
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace Parsek.TestCommands
{
    public partial class ParsekTestCommandAddon
    {
        // ----- Reflection handles for the non-compile-accessible EVA-spawn surfaces -----
        // Mirror the in-game EVA test bindings (InGameTests/RuntimeTests.cs): FlightEVA is a
        // FLIGHT-scene singleton whose spawnEVA is not compile-visible, and Part.airlock is a
        // non-public field.
        private static readonly System.Type FlightEvaType =
            typeof(Part).Assembly.GetType("FlightEVA", false);
        private static readonly FieldInfo FlightEvaFetchField =
            FlightEvaType?.GetField("fetch", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly MethodInfo FlightEvaSpawnMethod =
            FlightEvaType?.GetMethod("spawnEVA",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null, new[] { typeof(ProtoCrewMember), typeof(Part), typeof(Transform), typeof(bool) }, null);
        private static readonly FieldInfo PartAirlockField =
            typeof(Part).GetField("airlock", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

        // KerbalEVA.CanPlantFlag() is protected virtual - not compile-visible. It is the LIVE
        // plant-availability truth (vessel ACTIVE + part.GroundContact + flagItems>0 + not
        // ragdoll + AC flag unlock + not construction), recomputed on every call. The seam
        // reads it directly each poll instead of the stale edge-triggered
        // Events["PlantFlag"].active cache. Null-safe: a failed bind reads the gate closed.
        private static readonly MethodInfo KerbalEvaCanPlantFlagMethod =
            typeof(KerbalEVA).GetMethod("CanPlantFlag",
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public,
                null, System.Type.EmptyTypes, null);

        // ----- EvaExit two-phase state (re-armed wholesale at each EvaExitImpl) -----
        private string evaExitKerbalName;
        private Vessel evaExitVessel;
        private bool evaExitReleaseRequested;
        private bool evaExitReleaseApplied;
        // VERIFIED-left-the-ladder (fsm actually departed the ladder family after a fire), as
        // distinct from evaExitReleaseApplied (the release PHASE concluded, gating completion).
        // The completion payload's released= reports THIS, never a bare called-the-event bit.
        private bool evaExitReleaseVerified;
        // Two SEPARATE counters, deliberately not one (the 932897781 false-positive family).
        // attempts = how many times we have TRIED to fire On_ladderLetGo; it drives the bounded
        // liveness cap (LadderReleaseMaxFires) and is incremented BEFORE the RunEvent call so a
        // throwing RunEvent can never spin forever.
        private int evaExitReleaseAttemptCount;
        // fires = how many times RunEvent actually RETURNED; it is the evidence half. Only a
        // real fire may later license released=true ("verified-left"), so a RunEvent that threw
        // (fsm not started, etc.) must NOT let a later organic ladder departure be reported as
        // ours. Incremented only AFTER RunEvent returns.
        private int evaExitReleaseFireCount;
        private double evaExitSettleSeconds;
        private double evaExitSettleStartedAt;
        // ----- Post-release STANDOFF (EVA-4 flight-3 canopy-cut mitigation, 2026-07-25) -----
        // minStandoffMeters=0 (the default, and every scenario but EVA-4) disables the whole
        // stage: no extra Unity read, no extra poll, an identical completion payload token
        // ("off"). See TestCommandEvaExit.EvaExitStandoffState for the stock FSM ground truth.
        private double evaExitMinStandoffMeters;
        // The "arm now or never" altitude. The kerbal is UNCHUTED for the whole standoff,
        // so waiting costs SKY; the wall clock alone cannot know how much is left below a
        // given handoff. 0 = no floor (the stage is bounded by the wall clock only).
        private double evaExitStandoffFloorMeters;
        private int evaExitStandoffClearPolls;
        private double evaExitStandoffStartedAt;
        private TestCommandEvaExit.EvaExitStandoffState evaExitStandoffState;
        private bool evaExitStandoffLogged;

        // In-memory (non-durable, cleared on process restart) pid of the vessel the LAST
        // EvaExit left from; EvaBoard's default target (F9).
        private uint lastEvaExitFromPid;

        // ----- PlantFlag two-phase state -----
        private KerbalEVA plantFlagController;
        private bool plantFlagFired;
        private bool plantFlagDialogAnswered;
        private HashSet<uint> plantFlagPreExistingFlagPids;
        private Vessel plantFlagVessel;

        // ----- EvaBoard two-phase state -----
        private string evaBoardKerbalName;
        private Vessel evaBoardEvaVessel;
        private Vessel evaBoardTargetVessel;
        private uint evaBoardTargetPid;

        // =====================================================================================
        // EvaExit (two-phase, irreversible)
        // =====================================================================================
        private void EvaExitImpl(ParsedCommand cmd)
        {
            string kerbalArg = ArgOrNull(cmd, "kerbal");
            bool releaseRequested = string.Equals(ArgOrNull(cmd, "release"), "true", System.StringComparison.OrdinalIgnoreCase);
            double settleSeconds = ParseSettleSeconds(ArgOrNull(cmd, "settleSeconds"));
            double minStandoff = ParsePositiveDouble(ArgOrNull(cmd, "minStandoffMeters"));
            double standoffFloor = ParsePositiveDouble(ArgOrNull(cmd, "standoffFloorAltMeters"));

            Vessel active = FlightGlobals.ActiveVessel;
            List<string> crewNames = active != null
                ? active.GetVesselCrew().Where(c => c != null).Select(c => c.name).ToList()
                : new List<string>();

            string resolved = TestCommandEvaExit.ResolveKerbalArg(kerbalArg, crewNames, out string resolveError);
            if (resolveError != null)
            {
                ParsekLog.Warn(Tag, $"evaexit refused reason={resolveError} kerbal={kerbalArg ?? string.Empty}");
                SetExecResult("REJECTED", null, resolveError);
                return;
            }

            // Resolve the crew member's part + its airlock transform.
            ProtoCrewMember pcm = null;
            Part fromPart = null;
            foreach (Part part in active.parts)
            {
                if (part?.protoModuleCrew == null) continue;
                foreach (ProtoCrewMember c in part.protoModuleCrew)
                {
                    if (c != null && string.Equals(c.name, resolved, System.StringComparison.Ordinal))
                    {
                        pcm = c; fromPart = part; break;
                    }
                }
                if (pcm != null) break;
            }
            if (pcm == null || fromPart == null)
            {
                ParsekLog.Warn(Tag, $"evaexit refused reason=kerbal-not-aboard kerbal={resolved}");
                SetExecResult("REJECTED", null, "kerbal-not-aboard");
                return;
            }

            Transform airlock = PartAirlockField != null ? PartAirlockField.GetValue(fromPart) as Transform : null;
            if (airlock == null)
            {
                ParsekLog.Warn(Tag, $"evaexit refused reason=no-airlock kerbal={resolved} part={fromPart.partInfo?.name ?? string.Empty}");
                SetExecResult("REJECTED", null, "no-airlock");
                return;
            }

            uint fromPid = fromPart.vessel != null ? fromPart.vessel.persistentId : 0u;
            ParsekLog.Info(Tag, $"evaexit start kerbal={resolved} fromPid={fromPid.ToString(CultureInfo.InvariantCulture)} release={Bool(releaseRequested)}");

            object flightEvaFetch = FlightEvaFetchField != null ? FlightEvaFetchField.GetValue(null) : null;
            if (FlightEvaSpawnMethod == null || flightEvaFetch == null)
            {
                ParsekLog.Error(Tag, "evaexit flighteva-unavailable (FlightEVA.fetch or spawnEVA not reflectable)");
                SetExecResult("ERROR", null, "flighteva-unavailable");
                return;
            }

            object spawned;
            try
            {
                // tryAllHatches: true - the stock UI's own shape (ground truth 1).
                spawned = FlightEvaSpawnMethod.Invoke(flightEvaFetch, new object[] { pcm, fromPart, airlock, true });
            }
            catch (TargetInvocationException ex)
            {
                ParsekLog.Error(Tag, $"evaexit spawnEVA threw: {ex.InnerException?.GetType().Name ?? ex.GetType().Name}: {ex.InnerException?.Message ?? ex.Message}");
                SetExecResult("ERROR", null, "eva-spawn-threw");
                return;
            }

            KerbalEVA evaCtl = spawned as KerbalEVA;
            if (evaCtl == null || evaCtl.vessel == null)
            {
                // Null return: a stock refusal with NO side effect (obstructed hatch / fairing /
                // mod veto). Rides the no-side-effect REJECTED family.
                ParsekLog.Warn(Tag, "evaexit refused reason=eva-refused (spawnEVA returned null)");
                SetExecResult("REJECTED", null, "eva-refused");
                return;
            }

            lastEvaExitFromPid = fromPid;
            evaExitKerbalName = resolved;
            evaExitVessel = evaCtl.vessel;
            evaExitReleaseRequested = releaseRequested;
            evaExitReleaseApplied = false;
            evaExitReleaseVerified = false;
            evaExitReleaseFireCount = 0;
            evaExitReleaseAttemptCount = 0;
            evaExitSettleSeconds = settleSeconds;
            evaExitSettleStartedAt = -1.0;
            evaExitMinStandoffMeters = minStandoff;
            evaExitStandoffFloorMeters = standoffFloor;
            evaExitStandoffClearPolls = 0;
            evaExitStandoffStartedAt = -1.0;
            evaExitStandoffState = minStandoff > 0.0
                ? TestCommandEvaExit.EvaExitStandoffState.Waiting
                : TestCommandEvaExit.EvaExitStandoffState.Cleared;
            evaExitStandoffLogged = false;
            SetExecResult(PendingVerdict, null, null);
        }

        private void TryCompleteEvaExit(double now)
        {
            double elapsed = now - completionStartedAt;
            double budget = DeferralBudget.BudgetSeconds("EvaExit");

            bool exists = evaExitVessel != null;
            bool active = exists && ReferenceEquals(FlightGlobals.ActiveVessel, evaExitVessel);
            bool settled = settleCounter == 0 && !sceneTransitioning;

            // Apply the ladder release once the EVA vessel is active (F: not gated on ground
            // contact - the kerbal may complete mid-fall).
            if (evaExitReleaseRequested && !evaExitReleaseApplied && active)
                ApplyLadderRelease();

            bool releaseSatisfied = !evaExitReleaseRequested || evaExitReleaseApplied;
            bool baseConjuncts = exists && active && settled && releaseSatisfied;

            bool settleElapsed;
            if (evaExitSettleSeconds <= 0.0)
            {
                settleElapsed = true;
            }
            else
            {
                if (baseConjuncts && evaExitSettleStartedAt < 0.0)
                    evaExitSettleStartedAt = now;
                settleElapsed = baseConjuncts && evaExitSettleStartedAt >= 0.0
                    && (now - evaExitSettleStartedAt) >= evaExitSettleSeconds;
            }

            // STANDOFF (EVA-4 flight-3 mitigation): hold the exit until the kerbal is
            // OBSERVABLY clear of every other loaded vessel, so its canopy does not inflate
            // in contact with the pod it just left. A stumble-grade collision (>3.5 m/s
            // relative) while the chute is semi-deployed ragdolls the kerbal, and leaving
            // that FSM state CUTS the canopy irreversibly - which is exactly how flight 3
            // killed Jebediah 200 ms after the chute opened. Folded in AFTER the release
            // conjuncts on purpose: the clock starts once the kerbal is actually off the
            // ladder and free, not while it is still hanging on the hatch.
            bool standoffSatisfied = EvaluateStandoff(now, baseConjuncts);

            EvaExitCompletionDecision decision = TestCommandEvaExit.DecideEvaExitCompletion(
                elapsed, exists, active, settled, evaExitReleaseRequested, evaExitReleaseApplied,
                settleElapsed && standoffSatisfied, budget);
            if (decision == EvaExitCompletionDecision.StillWaiting)
                return;

            string id = completionId; long seq = completionSeq; string verb = completionVerb;
            string kerbal = evaExitKerbalName;
            uint evaPid = exists ? evaExitVessel.persistentId : 0u;
            // released= means VERIFIED-left-the-ladder (evaExitReleaseVerified), NOT merely
            // that the release phase concluded (evaExitReleaseApplied): a bounded-exhausted
            // release that never left the ladder reports released=false.
            bool released = evaExitReleaseVerified;
            // Read BEFORE ClearTwoPhase for the same reason `released` is: the standoff
            // fields are re-armed wholesale by the next EvaExitImpl, never cleared here.
            string standoffToken = TestCommandEvaExit.StandoffToken(
                evaExitMinStandoffMeters, evaExitStandoffState);
            ClearTwoPhase();

            if (decision == EvaExitCompletionDecision.CompleteOk)
            {
                List<KeyValuePair<string, string>> payload =
                    TestCommandEvaExit.BuildCompletePayload(kerbal, evaPid, released, standoffToken);
                ParsekLog.Info(Tag, $"evaexit complete kerbal={kerbal ?? string.Empty} evaPid={evaPid.ToString(CultureInfo.InvariantCulture)} released={Bool(released)} standoff={standoffToken}");
                EmitExecutedTerminal(id, seq, verb, "OK", payload, null, dequeueHead: true);
            }
            else // ExitTimeout
            {
                TestCommandDiagnostics.Timeout(id, verb, elapsed, "eva-exit-timeout");
                // standoff= is carried here too: the stage cannot CAUSE this timeout (it
                // gives up bounded first), so a `standoff=waiting` read names the exit as
                // having died of something else mid-stage rather than leaving the reader to
                // guess whether the standoff was involved.
                ParsekLog.Error(Tag, $"evaexit timeout kerbal={kerbal ?? string.Empty} standoff={standoffToken} elapsed={elapsed.ToString("F1", CultureInfo.InvariantCulture)}s");
                EmitExecutedTerminal(id, seq, verb, "ERROR", null, "eva-exit-timeout", dequeueHead: true);
            }
        }

        // One standoff poll (EVA-4 flight-3 canopy-cut mitigation). Returns true when the
        // exit may complete: immediately when no standoff was requested (every scenario but
        // EVA-4 - zero extra Unity reads on that path), once the OBSERVED separation has
        // held for StandoffDebouncePolls, or on the bounded give-up.
        //
        // The clock starts only once `baseConjuncts` holds (EVA vessel live, active, scene
        // settled, ladder release concluded): before that the kerbal is still attached and
        // "not separated" is not a finding.
        private bool EvaluateStandoff(double now, bool baseConjuncts)
        {
            if (evaExitMinStandoffMeters <= 0.0)
                return true;
            if (evaExitStandoffState != TestCommandEvaExit.EvaExitStandoffState.Waiting)
                return true;
            if (!baseConjuncts)
                return false;
            if (evaExitStandoffStartedAt < 0.0)
                evaExitStandoffStartedAt = now;

            double nearest = ReadNearestOtherLoadedVesselMetres(evaExitVessel);
            bool clear = TestCommandEvaExit.StandoffClearThisPoll(nearest, evaExitMinStandoffMeters);
            evaExitStandoffClearPolls = TestCommandEvaExit.AdvanceStandoffClearPolls(
                evaExitStandoffClearPolls, clear);

            double waited = now - evaExitStandoffStartedAt;
            // The kerbal is UNCHUTED and free-falling for this whole stage, so the altitude
            // floor - not the wall clock - is what guarantees the chute step still has sky.
            double altitude = evaExitVessel != null ? evaExitVessel.altitude : double.NaN;
            evaExitStandoffState = TestCommandEvaExit.ClassifyStandoff(
                evaExitMinStandoffMeters, evaExitStandoffClearPolls, waited,
                TestCommandEvaExit.StandoffMaxWaitSeconds, altitude, evaExitStandoffFloorMeters);

            ParsekLog.VerboseRateLimited("TestCommands", "evaexit-standoff",
                $"evaexit standoff kerbal={evaExitKerbalName ?? string.Empty} " +
                $"nearest={FormatStandoffMetres(nearest)} " +
                $"min={evaExitMinStandoffMeters.ToString("F1", CultureInfo.InvariantCulture)} " +
                $"clearPolls={evaExitStandoffClearPolls.ToString(CultureInfo.InvariantCulture)}/" +
                $"{TestCommandEvaExit.StandoffDebouncePolls.ToString(CultureInfo.InvariantCulture)} " +
                $"waited={waited.ToString("F1", CultureInfo.InvariantCulture)}s " +
                $"alt={FormatStandoffMetres(altitude)} " +
                $"floor={evaExitStandoffFloorMeters.ToString("F1", CultureInfo.InvariantCulture)} " +
                $"state={evaExitStandoffState}");

            if (evaExitStandoffState == TestCommandEvaExit.EvaExitStandoffState.Waiting)
                return false;
            if (!evaExitStandoffLogged)
            {
                evaExitStandoffLogged = true;
                if (evaExitStandoffState == TestCommandEvaExit.EvaExitStandoffState.GaveUp)
                    ParsekLog.Warn(Tag,
                        $"evaexit standoff timeout kerbal={evaExitKerbalName ?? string.Empty} " +
                        $"nearest={FormatStandoffMetres(nearest)} " +
                        $"min={evaExitMinStandoffMeters.ToString("F1", CultureInfo.InvariantCulture)} " +
                        $"waited={waited.ToString("F1", CultureInfo.InvariantCulture)}s " +
                        $"alt={FormatStandoffMetres(altitude)} " +
                        $"floor={evaExitStandoffFloorMeters.ToString("F1", CultureInfo.InvariantCulture)} " +
                        $"bound={(waited >= TestCommandEvaExit.StandoffMaxWaitSeconds ? "wall-clock" : "altitude-floor")} " +
                        "(completing anyway: an unchuted kerbal is worse than a contact risk)");
                else
                    ParsekLog.Info(Tag,
                        $"evaexit standoff cleared kerbal={evaExitKerbalName ?? string.Empty} " +
                        $"nearest={FormatStandoffMetres(nearest)} " +
                        $"min={evaExitMinStandoffMeters.ToString("F1", CultureInfo.InvariantCulture)} " +
                        $"waited={waited.ToString("F1", CultureInfo.InvariantCulture)}s " +
                        $"alt={FormatStandoffMetres(altitude)}");
            }
            return true;
        }

        // Nearest OTHER loaded vessel, in metres. PositiveInfinity when there is no other
        // loaded vessel (nothing that can collide); NaN when the EVA vessel itself is
        // unreadable (the pure gate treats NaN as not-separated, fail-closed). Only LOADED
        // vessels are considered - an unloaded vessel has no colliders, so it cannot fire
        // the KerbalEVA collision callback that cuts the canopy.
        //
        // Measured to the nearest PART, not to Vessel.GetWorldPos3D(). That property returns
        // the vessel's centre of MASS, and the collision this stage exists to avoid happens
        // at a HULL. For EVA-4's Mk1 pod the difference is a metre or two and would not
        // matter, but EvaExit is a generic seam verb (EVA-1/2/3 and both FORGE specs drive
        // it): measured to the CoM, a kerbal leaving a docking port at the end of a 60 m
        // station reads "30 m clear" while still inside the truss, and the mitigation
        // becomes a silent no-op on exactly the vessel where it matters most.
        //
        // Parsek's own ghost map vessels are EXCLUDED: they are proto-only presence vessels
        // with no colliders, so they cannot stumble a kerbal, and a co-located one would
        // otherwise pin the standoff at 0 m until a bound expired - silently reverting the
        // mitigation to the pre-fix behaviour on any save with a playing ghost. That set is
        // known-incomplete, which is the safe direction: a MISSED ghost only makes the
        // standoff hold longer, never certify early.
        private static double ReadNearestOtherLoadedVesselMetres(Vessel eva)
        {
            if (eva == null) return double.NaN;
            List<Vessel> loaded = FlightGlobals.VesselsLoaded;
            if (loaded == null) return double.PositiveInfinity;
            Vector3d here = eva.GetWorldPos3D();
            double nearest = double.PositiveInfinity;
            int considered = 0;
            for (int i = 0; i < loaded.Count; i++)
            {
                Vessel other = loaded[i];
                if (other == null || ReferenceEquals(other, eva)) continue;
                if (GhostMapPresence.IsGhostMapVessel(other.persistentId)) continue;
                considered++;
                double d = NearestPartDistance(here, other);
                if (d < nearest) nearest = d;
            }
            return considered == 0 ? double.PositiveInfinity : nearest;
        }

        // Distance from a world point to the nearest PART of a vessel, falling back to the
        // vessel's CoM when it has no readable parts (an in-flight teardown frame). Bounded
        // work: only loaded vessels reach here, and only while a standoff wait is open.
        private static double NearestPartDistance(Vector3d from, Vessel other)
        {
            List<Part> parts = other.parts;
            if (parts == null || parts.Count == 0)
                return Vector3d.Distance(from, other.GetWorldPos3D());
            double nearest = double.PositiveInfinity;
            for (int i = 0; i < parts.Count; i++)
            {
                Part p = parts[i];
                if (p == null || p.transform == null) continue;
                double d = Vector3d.Distance(from, (Vector3d)p.transform.position);
                if (d < nearest) nearest = d;
            }
            return double.IsInfinity(nearest)
                ? Vector3d.Distance(from, other.GetWorldPos3D())
                : nearest;
        }

        private static string FormatStandoffMetres(double v)
            => double.IsNaN(v) ? "?"
               : double.IsInfinity(v) ? "none"
               : v.ToString("F1", CultureInfo.InvariantCulture);

        // Evidence-verified ladder let-go (EVA-1 flight-2 release false-positive fix). The old
        // applier fired On_ladderLetGo the instant OnALadder was true (~0.2s after exit) and
        // marked released=true - but at 0.2s a hatch-grab EVA is still in st_ladder_acquire, a
        // transitional state that does NOT register On_ladderLetGo (decompiled KerbalEVA.cs:8737
        // registers it ONLY on st_ladder_idle / st_ladder_climb / st_ladder_descend /
        // st_ladder_end_reached). KerbalFSM.RunEvent for an unregistered event logs
        // "not assigned to state" and RETURNS (KerbalFSM.cs:298-311) - a SILENT no-op - so the
        // kerbal never let go, hung on the hatch ladder in st_ladder_idle, and PlantFlag timed
        // out at 180s for want of ground contact. RunEvent for a REGISTERED event transitions
        // synchronously in-call, so we fire only from a receptive state and re-verify next poll
        // that the fsm actually LEFT the ladder family. Two-step SEPARATE (BDOCK lesson): the
        // event being CALLED is not evidence it HAPPENED; released=true means verified-left.
        private void ApplyLadderRelease()
        {
            KerbalEVA evaCtl = evaExitVessel != null ? evaExitVessel.FindPartModuleImplementing<KerbalEVA>() : null;
            if (evaCtl == null)
            {
                // Nothing to release against yet; leave releaseApplied false and retry next poll.
                return;
            }

            bool onLadder = evaCtl.OnALadder;
            bool inReceptive = IsLadderLetGoReceptiveState(evaCtl, out string stateName);
            // The CAP is driven by ATTEMPTS, never by fires: a RunEvent that throws still costs
            // an attempt, so a permanently-throwing fsm gives up bounded instead of spinning.
            TestCommandEvaExit.LadderReleaseAction action = TestCommandEvaExit.DecideLadderRelease(
                onLadder, inReceptive, evaExitReleaseAttemptCount, TestCommandEvaExit.LadderReleaseMaxFires);

            switch (action)
            {
                case TestCommandEvaExit.LadderReleaseAction.NotOnLadder:
                    // Off the ladder: verified-left when a fire preceded this, else the kerbal
                    // exited not-on-a-ladder (the noop path). Either way the phase concludes.
                    evaExitReleaseVerified = evaExitReleaseFireCount > 0;
                    evaExitReleaseApplied = true;
                    if (evaExitReleaseFireCount > 0)
                        ParsekLog.Info(Tag, $"evaexit release verified kerbal={evaExitKerbalName ?? string.Empty} fires={evaExitReleaseFireCount.ToString(CultureInfo.InvariantCulture)} fsm={stateName} (left ladder)");
                    else
                        ParsekLog.Info(Tag, $"evaexit release=noop kerbal={evaExitKerbalName ?? string.Empty} fsm={stateName} (not on ladder)");
                    return;

                case TestCommandEvaExit.LadderReleaseAction.WaitForReceptiveState:
                    // On a ladder but in a transitional (st_ladder_acquire / lean / pushoff)
                    // state that does not register On_ladderLetGo: firing now silently no-ops.
                    // Wait for the timed transition into a receptive state.
                    ParsekLog.VerboseRateLimited("TestCommands", "evaexit-release-wait",
                        $"evaexit release wait kerbal={evaExitKerbalName ?? string.Empty} onLadder fsm={stateName} (awaiting receptive let-go state)");
                    return;

                case TestCommandEvaExit.LadderReleaseAction.Fire:
                    // Count the ATTEMPT before the call (bounds the cap even if RunEvent throws)
                    // and the FIRE only after RunEvent returns (KerbalFSM.RunEvent throws when
                    // the fsm was never started). If the two were one counter, a throw would
                    // leave the count > 0, and the next poll's NotOnLadder branch would report
                    // released=true for a departure we never caused - the exact false positive
                    // the verified-left contract exists to kill.
                    evaExitReleaseAttemptCount++;
                    try
                    {
                        evaCtl.fsm.RunEvent(evaCtl.On_ladderLetGo);
                        evaExitReleaseFireCount++;
                        // RunEvent transitions synchronously; re-read the live state so the log
                        // names the outcome instead of assuming it.
                        bool stillOn = evaCtl.OnALadder;
                        string postState = FsmStateName(evaCtl);
                        ParsekLog.Info(Tag, $"evaexit release fired kerbal={evaExitKerbalName ?? string.Empty} fires={evaExitReleaseFireCount.ToString(CultureInfo.InvariantCulture)} attempts={evaExitReleaseAttemptCount.ToString(CultureInfo.InvariantCulture)} fsm={stateName}->{postState} stillOnLadder={Bool(stillOn)}");
                        // Verification (verified / exhausted) is settled by the next poll's
                        // NotOnLadder / ExhaustedStillOnLadder branch - do NOT set applied here.
                    }
                    catch (System.Exception ex)
                    {
                        ParsekLog.Warn(Tag, $"evaexit release threw: {ex.GetType().Name}: {ex.Message} " +
                            $"(attempts={evaExitReleaseAttemptCount.ToString(CultureInfo.InvariantCulture)} " +
                            $"fires={evaExitReleaseFireCount.ToString(CultureInfo.InvariantCulture)}; the fire is NOT counted)");
                    }
                    return;

                case TestCommandEvaExit.LadderReleaseAction.ExhaustedStillOnLadder:
                    // Bounded give-up: spent the attempt cap and the kerbal is still on a ladder.
                    // Conclude the phase (do not burn the EvaExit budget) but report released=false.
                    evaExitReleaseVerified = false;
                    evaExitReleaseApplied = true;
                    ParsekLog.Warn(Tag, $"evaexit release exhausted kerbal={evaExitKerbalName ?? string.Empty} attempts={evaExitReleaseAttemptCount.ToString(CultureInfo.InvariantCulture)} fires={evaExitReleaseFireCount.ToString(CultureInfo.InvariantCulture)} fsm={stateName} (still on ladder; released=false)");
                    return;
            }
        }

        // True when the EVA's current FSM state is one of the four that REGISTER On_ladderLetGo
        // (decompiled KerbalEVA.cs:8737): st_ladder_idle / st_ladder_climb / st_ladder_descend /
        // st_ladder_end_reached. RunEvent from any other state (st_ladder_acquire / lean /
        // pushoff, or any non-ladder state) is a silent no-op. Also emits the sanitized state
        // name for diagnostics. Null-safe: an unstarted / null fsm reads not-receptive.
        private static bool IsLadderLetGoReceptiveState(KerbalEVA evaCtl, out string stateName)
        {
            stateName = "?";
            KerbalFSM fsm = evaCtl != null ? evaCtl.fsm : null;
            if (fsm == null || fsm.CurrentState == null) return false;
            KFSMState cur = fsm.CurrentState;
            string raw = cur.name;
            stateName = string.IsNullOrEmpty(raw)
                ? "?"
                : raw.Replace(' ', '_').Replace("(", string.Empty).Replace(")", string.Empty);
            return ReferenceEquals(cur, evaCtl.st_ladder_idle)
                || ReferenceEquals(cur, evaCtl.st_ladder_climb)
                || ReferenceEquals(cur, evaCtl.st_ladder_descend)
                || ReferenceEquals(cur, evaCtl.st_ladder_end_reached);
        }

        // Sanitized current-FSM-state name for diagnostics (spaces / parens dropped so the token
        // stays greppable). Null-safe.
        private static string FsmStateName(KerbalEVA evaCtl)
        {
            KerbalFSM fsm = evaCtl != null ? evaCtl.fsm : null;
            if (fsm == null || fsm.CurrentState == null) return "?";
            string raw = fsm.CurrentState.name;
            return string.IsNullOrEmpty(raw)
                ? "?"
                : raw.Replace(' ', '_').Replace("(", string.Empty).Replace(")", string.Empty);
        }

        // =====================================================================================
        // PlantFlag (two-phase, bounded-wait gate, irreversible, dialog-answering)
        // =====================================================================================
        private void PlantFlagImpl(ParsedCommand cmd)
        {
            Vessel active = FlightGlobals.ActiveVessel;
            KerbalEVA evaCtl = active != null ? active.FindPartModuleImplementing<KerbalEVA>() : null;
            if (evaCtl == null)
            {
                // Instant refusal (stably-closed cause): the active vessel is not an EVA kerbal.
                ParsekLog.Warn(Tag, "plantflag refused reason=not-eva");
                SetExecResult("REJECTED", null, "not-eva");
                return;
            }

            if (ReadFlagLockStable())
            {
                ParsekLog.Warn(Tag, "plantflag refused reason=flag-lock-stable");
                SetExecResult("REJECTED", null, "flag-lock-stable");
                return;
            }

            ParsekLog.Info(Tag, $"plantflag start kerbal={active.vesselName ?? string.Empty}");

            // Snapshot the pre-existing flag vessels so the plant's new FlagSite vessel is
            // detectable (v1 sandbox fixtures start flag-free, but be robust).
            plantFlagController = evaCtl;
            plantFlagFired = false;
            plantFlagDialogAnswered = false;
            plantFlagVessel = null;
            plantFlagPreExistingFlagPids = new HashSet<uint>();
            foreach (Vessel v in FlightGlobals.Vessels)
                if (v != null && v.vesselType == VesselType.Flag)
                    plantFlagPreExistingFlagPids.Add(v.persistentId);

            SetExecResult(PendingVerdict, null, null);
        }

        private void TryCompletePlantFlag(double now)
        {
            double elapsed = now - completionStartedAt;
            double budget = DeferralBudget.BudgetSeconds("PlantFlag");

            // Phase A: bounded-wait plant gate (F1). Poll the stock gate until it opens, then
            // fire PlantFlag() exactly once on the transition.
            if (!plantFlagFired)
            {
                bool gateOpen = ReadPlantGate(plantFlagController, out string gateDiag);
                bool stableLockClosed = ReadFlagLockStable();
                PlantGateDecision g = TestCommandPlantFlag.DecidePlantGateWait(elapsed, gateOpen, stableLockClosed, budget);
                DriveFlagGetUp(g == PlantGateDecision.KeepWaiting);
                switch (g)
                {
                    case PlantGateDecision.KeepWaiting:
                        ParsekLog.VerboseRateLimited("TestCommands", "plantflag-gate-wait",
                            $"plantflag gate wait elapsed={elapsed.ToString("F1", CultureInfo.InvariantCulture)}s gateOpen={Bool(gateOpen)} blocked={gateDiag}");
                        return;
                    case PlantGateDecision.RejectStableLock:
                    {
                        string rid = completionId; long rseq = completionSeq; string rverb = completionVerb;
                        ClearTwoPhase();
                        ParsekLog.Warn(Tag, "plantflag refused reason=flag-lock-stable");
                        EmitExecutedTerminal(rid, rseq, rverb, "REJECTED", null, "flag-lock-stable", dequeueHead: true);
                        return;
                    }
                    case PlantGateDecision.GateTimeout:
                    {
                        string tid = completionId; long tseq = completionSeq; string tverb = completionVerb;
                        ClearTwoPhase();
                        TestCommandDiagnostics.Timeout(tid, tverb, elapsed, "flag-gate-timeout");
                        ParsekLog.Error(Tag, $"plantflag failed reason=flag-gate-timeout lastGateOpen={Bool(gateOpen)} blocked={gateDiag} elapsed={elapsed.ToString("F1", CultureInfo.InvariantCulture)}s");
                        EmitExecutedTerminal(tid, tseq, tverb, "ERROR", null, "flag-gate-timeout", dequeueHead: true);
                        return;
                    }
                    case PlantGateDecision.ProceedToPlant:
                        try
                        {
                            plantFlagController.PlantFlag();
                            plantFlagFired = true;
                            ParsekLog.Info(Tag, "plantflag gate open - planting");
                        }
                        catch (System.Exception ex)
                        {
                            string eid = completionId; long eseq = completionSeq; string everb = completionVerb;
                            ClearTwoPhase();
                            ParsekLog.Error(Tag, $"plantflag PlantFlag threw: {ex.GetType().Name}: {ex.Message}");
                            EmitExecutedTerminal(eid, eseq, everb, "ERROR", null, "flag-plant-threw", dequeueHead: true);
                        }
                        return; // move to the dialog phase next poll
                }
            }

            // Phase B: dialog answer + completion. Decompile-proven flag-plant path (KSP 1.12.5,
            // FlagSite.cs / KerbalEVA.cs): KerbalEVA.PlantFlag() -> fsm On_flagPlantStart ->
            // st_flagPlant. flagPlant_OnEnter creates the FlagSite vessel IMMEDIATELY via
            // FlagSite.CreateFlag (which fires GameEvents.onFlagPlant only, NOT afterFlagPlanted).
            // The "SiteRename" popup is spawned MUCH later, in flagPlant_OnLeave ->
            // FlagSite.OnPlacementComplete -> RenameSite, gated behind the On_flagPlantComplete
            // KFSMTimedEvent whose duration is the full plant-animation length (multiple seconds).
            // GameEvents.afterFlagPlanted.Fire runs ONLY inside that dialog's afterDialog callback,
            // which runs ONLY when a dialog BUTTON is clicked (AcceptSiteRename or DismissSiteRename);
            // OnDismiss / a bare PopupDialog.Dismiss() do NOT fire it. So we must WAIT for the popup
            // to actually spawn, then invoke the dismiss button's own callback -> afterFlagPlanted
            // fires synchronously this frame -> ParsekFlight.OnAfterFlagPlanted records the
            // FlagEvent. The FlagSite vessel EXISTING is NOT evidence the dialog was answered (it
            // appears before the animation even completes), so we never infer an external answer
            // from popup-absence + flag-presence (that false-OK'd the plant before the dialog
            // spawned; the subsequent flushandquit tore the scene down and afterFlagPlanted never
            // fired - EVA-1 flight 3, 2026-07-24).
            Vessel flagVessel = FindNewFlagVessel();
            if (flagVessel != null) plantFlagVessel = flagVessel;
            bool flagVesselExists = plantFlagVessel != null;

            if (!plantFlagDialogAnswered)
            {
                PopupDialog popup = FindSiteRenamePopup();
                SiteRenameDialogAction action =
                    TestCommandPlantFlag.DecideSiteRenameDialogAction(popup != null, flagVesselExists);
                if (action == SiteRenameDialogAction.InvokeDismiss)
                {
                    if (TryInvokeSiteRenameDismiss(popup))
                    {
                        plantFlagDialogAnswered = true;
                        ParsekLog.Info(Tag, $"plantflag dialog answered site={(plantFlagVessel != null ? plantFlagVessel.vesselName : string.Empty)}");
                    }
                }
                else
                {
                    // Popup not live yet: the plant animation is still running (the FlagSite vessel
                    // may already exist). Keep waiting for RenameSite to spawn the popup so we can
                    // answer it through the real confirm path; a timeout must self-explain.
                    ParsekLog.VerboseRateLimited("TestCommands", "plantflag-dialog-wait",
                        $"plantflag waiting for SiteRename dialog elapsed={elapsed.ToString("F1", CultureInfo.InvariantCulture)}s flagVessel={Bool(flagVesselExists)}");
                }
            }

            bool settled = settleCounter == 0 && !sceneTransitioning;
            FlagPlantCompletionDecision decision = TestCommandPlantFlag.DecideFlagPlantCompletion(
                elapsed, flagVesselExists, plantFlagDialogAnswered, settled, budget);
            if (decision == FlagPlantCompletionDecision.StillWaiting)
                return;

            string id = completionId; long seq = completionSeq; string verb = completionVerb;
            Vessel fv = plantFlagVessel;
            ClearTwoPhase();

            if (decision == FlagPlantCompletionDecision.CompleteOk)
            {
                string site = fv != null ? fv.vesselName : string.Empty;
                string body = fv != null && fv.mainBody != null ? fv.mainBody.bodyName : string.Empty;
                double lat = fv != null ? fv.latitude : 0.0;
                double lon = fv != null ? fv.longitude : 0.0;
                List<KeyValuePair<string, string>> payload =
                    TestCommandPlantFlag.BuildCompletePayload(site, body, lat, lon);
                ParsekLog.Info(Tag, $"plantflag complete flagSite={site} body={body}");
                EmitExecutedTerminal(id, seq, verb, "OK", payload, null, dequeueHead: true);
            }
            else // FlagTimeout
            {
                TestCommandDiagnostics.Timeout(id, verb, elapsed, "flag-timeout");
                ParsekLog.Error(Tag, $"plantflag failed reason=flag-timeout elapsed={elapsed.ToString("F1", CultureInfo.InvariantCulture)}s");
                EmitExecutedTerminal(id, seq, verb, "ERROR", null, "flag-timeout", dequeueHead: true);
            }
        }

        // Read the LIVE plant gate. This is deliberately NOT Events["PlantFlag"].active: that
        // flag is an edge-triggered CACHE (decompiled KerbalEVA, KSP 1.12.5) assigned
        // = CanPlantFlag() only at idle_OnEnter / idle_b_OnEnter (entering st_idle_gr /
        // st_idle_b_gr), a vessel-situation change WHILE already in st_idle_gr, a
        // construction-mode toggle, go-off-rails, or AddFlag. A kerbal that lands and stands
        // still on the pad after an EvaExit release=true enters st_idle_gr exactly ONCE, and
        // if the cache is computed while ground contact / ragdoll-settle is still transient it
        // latches stale-false, then NOTHING re-fires - the button never opens even though
        // CanPlantFlag() flips true a frame later (the 180s EVA-1 pad-flag timeout). We read
        // the live CanPlantFlag() every poll and confirm the kerbal is in a state where
        // PlantFlag()'s On_flagPlantStart (MANUAL_TRIGGER, registered on st_idle_gr /
        // st_idle_b_gr only) will actually fire; otherwise PlantFlag() would decrement
        // flagItems without planting. `diag` names the closed precondition(s) for the
        // gate-wait / timeout log (liveness: a timeout must self-explain). Null-safe.
        // Holds a movement key for a fallen kerbal while the plant gate waits; the reason is on
        // TestCommandPlantFlag.NeedsGetUpKey. Released as soon as he gets up or the wait ends.
        private void DriveFlagGetUp(bool waiting)
        {
            KerbalEVA k = plantFlagController;
            bool want = waiting && k != null && k.part != null && k.vessel != null
                && TestCommandPlantFlag.NeedsGetUpKey(k.isRagdoll, FlightGlobals.ActiveVessel == k.vessel);
            if (want == EvaMoveInputPatch.IsArmed) return;
            if (want)
                EvaMoveInputPatch.Arm(k.part.flightID, jetpack: false, worldDir: k.vessel.upAxis);
            else
                EvaMoveInputPatch.Disarm();
            ParsekLog.Info(Tag, $"plantflag get-up key held={Bool(want)} frames={Int(EvaMoveInputPatch.FramesApplied)}");
        }

        private static bool ReadPlantGate(KerbalEVA evaCtl, out string diag)
        {
            diag = "no-eva";
            if (evaCtl == null) return false;
            try
            {
                // Plantable-fsm-state gate: PlantFlag()'s On_flagPlantStart only fires from
                // st_idle_gr / st_idle_b_gr (the two states whose OnEnter also refreshes the
                // stock cache). Sanitize the state name (drop spaces / parens) so the
                // diagnostic token stays greppable.
                bool inPlantableState = false;
                string stateName = "?";
                KerbalFSM fsm = evaCtl.fsm;
                if (fsm != null && fsm.CurrentState != null)
                {
                    string raw = fsm.CurrentState.name;
                    stateName = string.IsNullOrEmpty(raw)
                        ? "?"
                        : raw.Replace(' ', '_').Replace("(", string.Empty).Replace(")", string.Empty);
                    inPlantableState = ReferenceEquals(fsm.CurrentState, evaCtl.st_idle_gr)
                        || ReferenceEquals(fsm.CurrentState, evaCtl.st_idle_b_gr);
                }

                // Authoritative gate value: KSP's own CanPlantFlag() (no re-implementation, no
                // drift). If the reflection bind failed, the gate reads closed.
                bool canPlant = KerbalEvaCanPlantFlagMethod != null
                    && KerbalEvaCanPlantFlagMethod.Invoke(evaCtl, null) is bool cp && cp;

                // Component reads for the DIAGNOSTIC ONLY (the decision above uses the stock
                // method); each mirrors one CanPlantFlag() conjunct.
                bool vesselActive = evaCtl.vessel != null && evaCtl.vessel.state == Vessel.State.ACTIVE;
                bool groundContact = evaCtl.part != null && evaCtl.part.GroundContact;
                bool flagItemsPositive = evaCtl.flagItems > 0;
                bool notRagdoll = !evaCtl.isRagdoll;
                bool notConstruction = !evaCtl.InConstructionMode;
                bool flagUnlocked = !ReadFlagLockStable();

                bool open = TestCommandPlantFlag.IsPlantGateOpen(canPlant, inPlantableState);
                diag = TestCommandPlantFlag.DescribePlantGateBlock(
                    canPlantBound: KerbalEvaCanPlantFlagMethod != null,
                    inPlantableFsmState: inPlantableState, vesselActive: vesselActive,
                    groundContact: groundContact, flagItemsPositive: flagItemsPositive,
                    notRagdoll: notRagdoll, flagUnlocked: flagUnlocked,
                    notConstruction: notConstruction, fsmStateName: stateName);
                return open;
            }
            catch (System.Exception ex)
            {
                diag = "gate-read-threw:" + ex.GetType().Name;
                return false;
            }
        }

        // The AC flag unlock (GameVariables.UnlockedEVAFlags at the AC level) is the ONE
        // stably-closed cause of a refused plant that cannot flip mid-mission. Read defensively
        // by reflection so there is no compile-time coupling to the exact API: if the read is
        // unavailable we treat the flag as UNLOCKED (not stably closed) so a sandbox mission
        // (flags always unlocked) never falsely rejects; a stably-closed AC lock in a career
        // fixture surfaces the reject.
        private static bool ReadFlagLockStable()
        {
            try
            {
                GameVariables gv = GameVariables.Instance;
                if (gv == null) return false;
                MethodInfo levelMethod = typeof(ScenarioUpgradeableFacilities).GetMethod(
                    "GetFacilityLevel", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
                    null, new[] { typeof(SpaceCenterFacility) }, null);
                MethodInfo unlockMethod = typeof(GameVariables).GetMethod(
                    "UnlockedEVAFlags", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                    null, new[] { typeof(float) }, null);
                if (levelMethod == null || unlockMethod == null) return false;
                object levelObj = levelMethod.Invoke(null, new object[] { SpaceCenterFacility.AstronautComplex });
                if (!(levelObj is float acLevel)) return false;
                object unlockObj = unlockMethod.Invoke(gv, new object[] { acLevel });
                return unlockObj is bool unlocked && !unlocked;
            }
            catch { return false; }
        }

        // Detect the newly spawned FlagSite vessel (a VesselType.Flag not present before the plant).
        private Vessel FindNewFlagVessel()
        {
            if (plantFlagPreExistingFlagPids == null) return null;
            foreach (Vessel v in FlightGlobals.Vessels)
            {
                if (v == null || v.vesselType != VesselType.Flag) continue;
                if (!plantFlagPreExistingFlagPids.Contains(v.persistentId)) return v;
            }
            return null;
        }

        // Locate the live "SiteRename" popup by name (mirrors FindReFlyMergePopup). Returns null
        // when no such popup is live or the reflection bind failed.
        private static PopupDialog FindSiteRenamePopup()
        {
            if (PopupDialogToDisplayField == null || MultiOptionDialogNameField == null)
                return null;
            PopupDialog[] popups = UnityEngine.Object.FindObjectsOfType<PopupDialog>();
            if (popups == null) return null;
            for (int i = 0; i < popups.Length; i++)
            {
                MultiOptionDialog dialog = PopupDialogToDisplayField.GetValue(popups[i]) as MultiOptionDialog;
                if (dialog == null) continue;
                string name = MultiOptionDialogNameField.GetValue(dialog) as string;
                if (name == "SiteRename") return popups[i];
            }
            return null;
        }

        // Invoke the DISMISS button's OWN callback (the deterministic default site name path;
        // accept is gated on a typed-in name the seam does not supply). The dismiss button is
        // the LAST option (mirroring the merge dialog's discard = last-button convention). The
        // afterFlagPlanted event fires inside that callback, synchronously in this frame.
        private bool TryInvokeSiteRenameDismiss(PopupDialog popup)
        {
            List<DialogGUIButton> buttons = GetDialogButtons(popup);
            if (buttons.Count == 0 || DialogGuiButtonOptionSelectedMethod == null)
                return false;
            try
            {
                DialogGuiButtonOptionSelectedMethod.Invoke(buttons[buttons.Count - 1], null);
                return true;
            }
            catch (System.Exception ex)
            {
                ParsekLog.Warn(Tag, $"plantflag dismiss-invoke threw: {ex.GetType().Name}: {ex.Message}");
                return false;
            }
        }

        // =====================================================================================
        // EvaBoard (two-phase, irreversible)
        // =====================================================================================
        private void EvaBoardImpl(ParsedCommand cmd)
        {
            Vessel active = FlightGlobals.ActiveVessel;
            KerbalEVA evaCtl = active != null ? active.FindPartModuleImplementing<KerbalEVA>() : null;
            if (evaCtl == null)
            {
                ParsekLog.Warn(Tag, "evaboard refused reason=not-eva");
                SetExecResult("REJECTED", null, "not-eva");
                return;
            }

            // Resolve the target vessel: explicit targetPid, else the last EvaExit source if
            // still loaded (F9), else the nearest loaded non-EVA vessel.
            string targetArg = ArgOrNull(cmd, "targetPid");
            Vessel target = ResolveBoardTarget(active, targetArg, out uint resolvedPid, out string resolveError);
            if (resolveError != null)
            {
                ParsekLog.Warn(Tag, $"evaboard refused reason={resolveError} targetPid={targetArg ?? string.Empty}");
                SetExecResult("REJECTED", null, resolveError);
                return;
            }

            // Find a boardable part (airlock + free crew capacity), nearest to the kerbal.
            Part boardPart = SelectBoardablePart(active, target, out double distance, out string partError);
            if (partError != null)
            {
                ParsekLog.Warn(Tag, $"evaboard refused reason={partError} targetPid={resolvedPid.ToString(CultureInfo.InvariantCulture)}");
                SetExecResult("REJECTED", null, partError);
                return;
            }

            if (!TestCommandEvaBoard.IsWithinBoardRange(distance))
            {
                ParsekLog.Warn(Tag, $"evaboard refused reason=not-near-target dist={distance.ToString("F2", CultureInfo.InvariantCulture)}m");
                SetExecResult("REJECTED", null, "not-near-target");
                return;
            }

            ParsekLog.Info(Tag, $"evaboard start kerbal={active.vesselName ?? string.Empty} targetPid={resolvedPid.ToString(CultureInfo.InvariantCulture)} dist={distance.ToString("F2", CultureInfo.InvariantCulture)}");

            evaBoardKerbalName = active.vesselName;
            evaBoardEvaVessel = active;
            evaBoardTargetVessel = target;
            evaBoardTargetPid = resolvedPid;

            try
            {
                // BoardPart is void and refuses via screen message only; nothing concluded here.
                evaCtl.BoardPart(boardPart);
            }
            catch (System.Exception ex)
            {
                ParsekLog.Error(Tag, $"evaboard BoardPart threw: {ex.GetType().Name}: {ex.Message}");
                SetExecResult("ERROR", null, "board-threw");
                return;
            }

            SetExecResult(PendingVerdict, null, null);
        }

        private void TryCompleteEvaBoard(double now)
        {
            double elapsed = now - completionStartedAt;
            double budget = DeferralBudget.BudgetSeconds("EvaBoard");

            bool evaVesselGone = evaBoardEvaVessel == null;
            bool crewAboard = evaBoardTargetVessel != null
                && evaBoardKerbalName != null
                && evaBoardTargetVessel.GetVesselCrew().Any(c => c != null && string.Equals(c.name, evaBoardKerbalName, System.StringComparison.Ordinal));
            bool targetActive = evaBoardTargetVessel != null && ReferenceEquals(FlightGlobals.ActiveVessel, evaBoardTargetVessel);
            bool quiescent = ParsekFlight.Instance == null || ParsekFlight.Instance.BoardMergeQuiescent;
            bool settled = settleCounter == 0 && !sceneTransitioning;

            BoardCompletionDecision decision = TestCommandEvaBoard.DecideBoardCompletion(
                elapsed, evaVesselGone, crewAboard, targetActive, quiescent, settled, budget);
            if (decision == BoardCompletionDecision.StillWaiting)
                return;

            string id = completionId; long seq = completionSeq; string verb = completionVerb;
            string kerbal = evaBoardKerbalName;
            uint boardedPid = evaBoardTargetVessel != null ? evaBoardTargetVessel.persistentId : evaBoardTargetPid;
            ClearTwoPhase();

            if (decision == BoardCompletionDecision.CompleteOk)
            {
                List<KeyValuePair<string, string>> payload =
                    TestCommandEvaBoard.BuildCompletePayload(kerbal, boardedPid);
                ParsekLog.Info(Tag, $"evaboard complete kerbal={kerbal ?? string.Empty} boardedPid={boardedPid.ToString(CultureInfo.InvariantCulture)}");
                EmitExecutedTerminal(id, seq, verb, "OK", payload, null, dequeueHead: true);
            }
            else // BoardTimeout
            {
                TestCommandDiagnostics.Timeout(id, verb, elapsed, "board-timeout");
                ParsekLog.Error(Tag, $"evaboard timeout kerbal={kerbal ?? string.Empty} elapsed={elapsed.ToString("F1", CultureInfo.InvariantCulture)}s");
                EmitExecutedTerminal(id, seq, verb, "ERROR", null, "board-timeout", dequeueHead: true);
            }
        }

        // Resolve the board target: explicit targetPid -> that loaded vessel (unknown-target if
        // absent); no arg -> lastEvaExitFromPid if still loaded (F9), else the nearest loaded
        // non-EVA vessel.
        private Vessel ResolveBoardTarget(Vessel evaVessel, string targetArg, out uint resolvedPid, out string error)
        {
            resolvedPid = 0u;
            error = null;

            if (!string.IsNullOrEmpty(targetArg))
            {
                if (!uint.TryParse(targetArg, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint wanted))
                {
                    error = "unknown-target";
                    return null;
                }
                Vessel found = FindLoadedVesselByPid(wanted);
                if (found == null) { error = "unknown-target"; return null; }
                resolvedPid = wanted;
                return found;
            }

            // Default: the last EvaExit source if still loaded.
            if (lastEvaExitFromPid != 0u)
            {
                Vessel prior = FindLoadedVesselByPid(lastEvaExitFromPid);
                if (prior != null) { resolvedPid = lastEvaExitFromPid; return prior; }
            }

            // Else the nearest loaded non-EVA vessel.
            Vessel nearest = null;
            double best = double.MaxValue;
            Vector3d evaPos = evaVessel != null ? evaVessel.GetWorldPos3D() : Vector3d.zero;
            foreach (Vessel v in FlightGlobals.VesselsLoaded)
            {
                if (v == null || v.isEVA || ReferenceEquals(v, evaVessel)) continue;
                double d = (v.GetWorldPos3D() - evaPos).magnitude;
                if (d < best) { best = d; nearest = v; }
            }
            if (nearest == null) { error = "unknown-target"; return null; }
            resolvedPid = nearest.persistentId;
            return nearest;
        }

        private static Vessel FindLoadedVesselByPid(uint pid)
        {
            foreach (Vessel v in FlightGlobals.VesselsLoaded)
                if (v != null && v.persistentId == pid) return v;
            return null;
        }

        // Select the nearest boardable part (airlock + free crew capacity). Distinguishes
        // no-boardable-part (no crewable-with-airlock part at all) from target-full (crewable
        // parts exist but every one is at capacity).
        private static Part SelectBoardablePart(Vessel evaVessel, Vessel target, out double distance, out string error)
        {
            distance = double.MaxValue;
            error = null;
            if (target == null || target.parts == null)
            {
                error = "no-boardable-part";
                return null;
            }

            Vector3d evaPos = evaVessel != null ? evaVessel.GetWorldPos3D() : Vector3d.zero;
            Part best = null;
            bool anyCrewableWithAirlock = false;
            bool anyFreeCapacity = false;

            foreach (Part part in target.parts)
            {
                if (part == null || part.CrewCapacity <= 0) continue;
                Transform airlock = PartAirlockField != null ? PartAirlockField.GetValue(part) as Transform : null;
                if (airlock == null) continue;
                anyCrewableWithAirlock = true;

                int aboard = part.protoModuleCrew != null ? part.protoModuleCrew.Count : 0;
                if (aboard >= part.CrewCapacity) continue;
                anyFreeCapacity = true;

                double d = (((Vector3d)part.transform.position) - evaPos).magnitude;
                if (d < distance) { distance = d; best = part; }
            }

            if (best == null)
            {
                error = anyCrewableWithAirlock && !anyFreeCapacity ? "target-full" : "no-boardable-part";
                return null;
            }
            return best;
        }

        // The EvaExit dispatch readiness bit: FlightEVA.fetch != null (the FLIGHT-scene
        // singleton has settled in). Read only by the EvaExit defer; false-safe when the
        // FlightEVA reflection handles failed to bind.
        private static bool IsFlightEvaPresent()
        {
            if (FlightEvaFetchField == null) return false;
            try { return FlightEvaFetchField.GetValue(null) != null; }
            catch { return false; }
        }

        // Parse the optional settleSeconds arg; a missing / unparseable value defaults to 0
        // (the Parsek-agnostic default; opt-in per mission).
        private static double ParseSettleSeconds(string arg) => ParsePositiveDouble(arg);

        // Shared strictly-positive InvariantCulture double parse for the optional numeric
        // EvaExit args (settleSeconds, minStandoffMeters). A missing / unparseable / <=0
        // value reads 0 = the stage is OFF, so a typo can never quietly ENABLE a bounded
        // wait, only leave it disabled - the direction that keeps every non-declaring
        // scenario byte-identical.
        private static double ParsePositiveDouble(string arg)
        {
            if (string.IsNullOrEmpty(arg)) return 0.0;
            if (double.TryParse(arg, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && v > 0.0)
                return v;
            return 0.0;
        }
    }
}
