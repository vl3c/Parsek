using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>What the skipped time does to the on-rails path of a ship the jump does not place.</summary>
    internal enum JumpPathVerdict
    {
        /// <summary>The ship stays on its conic: stock's first fixed update moves it along it.</summary>
        NoSphereChange,
        /// <summary>The path crosses one or more sphere-of-influence boundaries and goes on.</summary>
        SphereChanges,
        /// <summary>The path reaches the ground, or air in which stock deletes an on-rails ship,
        /// before the target UT.</summary>
        EndsInAirOrGround,
        /// <summary>The path could not be followed to the target UT.</summary>
        NotFollowed,
    }

    /// <summary>One ship's path across a jump (<see cref="TimeJumpManager.PlanShipPathAcrossJump"/>).</summary>
    internal struct JumpPathPlan
    {
        internal JumpPathVerdict Verdict;
        /// <summary>The conic after each sphere change, in order; <c>startUT</c> is the UT of the
        /// change. Set only for <see cref="JumpPathVerdict.SphereChanges"/>.</summary>
        internal List<OrbitSegment> Changes;
        /// <summary>Why the path ends or could not be followed (null otherwise).</summary>
        internal string Reason;
        /// <summary>Where and when the path ended (<see cref="JumpPathVerdict.EndsInAirOrGround"/>,
        /// <see cref="JumpPathVerdict.NotFollowed"/>).</summary>
        internal string EndBody;
        internal double EndUT;
        internal int SamplesSpent;
    }

    /// <summary>One sphere change of one ship, in the jump's own time order.</summary>
    internal struct JumpSphereChange
    {
        internal int Ship;
        internal OrbitSegment Conic;
        internal double UT => Conic.startUT;
    }

    internal static partial class TimeJumpManager
    {
        /// <summary>Encounter-search samples one jump may spend on all ships together (about 2 us
        /// each headless, so about 2 s at the very worst); ships go first, then debris, then
        /// asteroids and comets.</summary>
        internal const int OtherShipPathSampleBudget = 2 * EscapeTrajectoryTerminal.SpawnCarryMaxChildEntrySamples;
        internal const string OtherShipBudgetSpentReason = "search-budget-spent";
        private const int OtherShipLogLinesPerJump = 20;

        /// <summary>
        /// Pure: follows one ship's orbit from <paramref name="fromUT"/> to
        /// <paramref name="targetUT"/> through patched conics
        /// (<see cref="EscapeTrajectoryTerminal.ResolveAtUT"/>, the walk the spawn code uses).
        /// </summary>
        internal static JumpPathPlan PlanShipPathAcrossJump(
            OrbitSegment orbit, IReadOnlyDictionary<string, ExtrapolationBody> bodies,
            double fromUT, double targetUT, int sampleBudget)
        {
            var plan = new JumpPathPlan { Verdict = JumpPathVerdict.NotFollowed, EndBody = orbit.bodyName, EndUT = double.NaN };
            if (sampleBudget <= 0)
            {
                plan.Reason = OtherShipBudgetSpentReason;
                return plan;
            }
            EscapeSpawnConicResolution path = EscapeTrajectoryTerminal.ResolveAtUT(
                WithEpochNotAfter(orbit, bodies, fromUT), bodies, targetUT, fromUT,
                Math.Min(sampleBudget, EscapeTrajectoryTerminal.SpawnCarryMaxChildEntrySamples));
            plan.SamplesSpent = path.SamplesSpent;
            if (!path.Resolved)
            {
                plan.Verdict = path.RefusalReason == EscapeTrajectoryTerminal.RefusalImpactsBeforeSpawn
                    ? JumpPathVerdict.EndsInAirOrGround
                    : JumpPathVerdict.NotFollowed;
                plan.Reason = path.RefusalReason;
                plan.EndBody = path.BodyName;
                plan.EndUT = path.RefusalUT;
                return plan;
            }
            if (path.SphereChanges == null || path.SphereChanges.Count == 0)
            {
                plan.Verdict = JumpPathVerdict.NoSphereChange;
                return plan;
            }
            plan.Verdict = JumpPathVerdict.SphereChanges;
            plan.Changes = path.SphereChanges;
            return plan;
        }

        /// <summary>
        /// Pure: the same conic with its epoch at <paramref name="ut"/> when it lies later. The walk
        /// starts at the epoch or later, and a ship's epoch can be ahead of the clock (stock gives
        /// an asteroid the epoch of its closest approach, <c>Orbit.CreateRandomOrbitFlyBy</c>).
        /// </summary>
        internal static OrbitSegment WithEpochNotAfter(
            OrbitSegment orbit, IReadOnlyDictionary<string, ExtrapolationBody> bodies, double ut)
        {
            if (!(orbit.epoch > ut) || orbit.bodyName == null
                || !bodies.TryGetValue(orbit.bodyName, out ExtrapolationBody body) || body == null)
                return orbit;
            double a = Math.Abs(orbit.semiMajorAxis);
            orbit.meanAnomalyAtEpoch += Math.Sqrt(body.GravitationalParameter / (a * a * a)) * (ut - orbit.epoch);
            orbit.epoch = ut;
            return orbit;
        }

        /// <summary>
        /// Pure: whether the skipped time may change the sphere of a ship whose hold verdict is
        /// <paramref name="verdict"/>, so its path has to be followed. An orbit that provably
        /// holds, a ship on the ground and an orbit with no usable numbers are left to stock.
        /// </summary>
        internal static bool NeedsPathAcrossJump(ForwardJumpPlacementVerdict verdict)
        {
            return !IsPlacedOnItsOrbit(verdict)
                && verdict != ForwardJumpPlacementVerdict.NotOrbiting
                && verdict != ForwardJumpPlacementVerdict.NonFinite;
        }

        /// <summary>Pure: the order the search budget is spent in (lower first).</summary>
        internal static int JumpPathPriority(VesselType type)
        {
            switch (type)
            {
                case VesselType.SpaceObject:
                case VesselType.Unknown:
                    return 2;
                case VesselType.Debris:
                    return 1;
                default:
                    return 0;
            }
        }

        /// <summary>
        /// Pure: every sphere change of every followed ship in time order (changes at one UT keep
        /// the ship order), so the clock only ever moves forward while they are applied.
        /// </summary>
        internal static List<JumpSphereChange> OrderSphereChanges(IReadOnlyList<JumpPathPlan> plans)
        {
            var ordered = new List<JumpSphereChange>();
            for (int i = 0; i < plans.Count; i++)
            {
                if (plans[i].Verdict != JumpPathVerdict.SphereChanges || plans[i].Changes == null)
                    continue;
                foreach (OrbitSegment conic in plans[i].Changes)
                {
                    int at = ordered.Count;
                    while (at > 0 && ordered[at - 1].UT > conic.startUT)
                        at--;
                    ordered.Insert(at, new JumpSphereChange { Ship = i, Conic = conic });
                }
            }
            return ordered;
        }

        internal static string FormatShipSphereChange(
            string jumpKind, uint pid, string name, string fromBody, OrbitSegment conic)
        {
            return string.Format(ic,
                "Time jump ({0}): ship pid={1} name={2} changes sphere {3} -> {4} at UT={5:F1} sma={6:F0} ecc={7:F5} inc={8:F3}",
                jumpKind, pid, name, fromBody, conic.bodyName, conic.startUT, conic.semiMajorAxis,
                conic.eccentricity, conic.inclination);
        }

        internal static string FormatShipPathLeftToStock(
            string jumpKind, uint pid, string name, string body, JumpPathPlan plan)
        {
            return string.Format(ic,
                "Time jump ({0}): ship pid={1} name={2} body={3} left on its old orbit verdict={4} reason={5} endBody={6} endUT={7:F1}",
                jumpKind, pid, name, body, plan.Verdict, plan.Reason ?? "(none)", plan.EndBody ?? "(none)", plan.EndUT);
        }

        /// <summary>
        /// Moves every unloaded ship whose sphere of influence changes inside the skipped time
        /// through those changes, just before the jump sets the clock
        /// (todo CLOCK-JUMP-SKIPS-OTHER-SHIPS-SOI). Stock would not: its next
        /// <c>OrbitDriver.UpdateOrbit</c> puts the ship on its current conic at the new UT,
        /// <c>CheckDominantBody</c> looks at that one position, and <c>OnRailsSOITransition</c>
        /// searches only the last <c>TimeWarp.fixedDeltaTime</c> for the crossing. An encounter
        /// inside the jump is missed and an escape is converted at the jump's end. Under rails
        /// warp the same code is right because the crossing lies inside the tick.
        /// <para>Each change is applied at its own UT, with the clock set there, the way stock's
        /// <c>OrbitDriver.RecalculateOrbit</c> ends one: new conic,
        /// <c>onVesselSOIChanged</c>, the crew's fly-by log entry. So the fly-by and escape
        /// records and the background recorder's sections carry the crossing's UT, not the jump
        /// target's. The caller sets the target clock right after.</para>
        /// <para>Loaded ships are the jump's own business (placed, kept or epoch-shifted) and are
        /// not touched; ghost map vessels and the camera drone are not real ships.</para>
        /// </summary>
        private static void CarryUnloadedShipsAcrossJump(string jumpKind, double fromUT, double targetUT)
        {
            var timer = Stopwatch.StartNew();
            try
            {
                List<Vessel> ships = CollectShipsToFollow(targetUT, out int unloaded, out int holding);
                var plans = new List<JumpPathPlan>(ships.Count);
                int samples = 0, noChange = 0, changing = 0, ending = 0, notFollowed = 0, lines = 0;
                if (ships.Count > 0)
                {
                    if (!IncompleteBallisticSceneExitFinalizer.TryBuildExtrapolationBodies(
                            "time-jump", fromUT, out Dictionary<string, ExtrapolationBody> bodies))
                    {
                        ParsekLog.Warn(Tag, string.Format(ic,
                            "Time jump ({0}): no body table, {1} unloaded ship(s) not followed", jumpKind, ships.Count));
                        return;
                    }
                    foreach (Vessel v in ships)
                    {
                        JumpPathPlan plan = PlanShipPathAcrossJump(
                            TimeJumpReference.SegmentFromOrbit(v.orbit, v.orbit.referenceBody.name, 0.0, v.orbit.epoch, targetUT),
                            bodies, fromUT, targetUT, OtherShipPathSampleBudget - samples);
                        samples += plan.SamplesSpent;
                        plans.Add(plan);
                        switch (plan.Verdict)
                        {
                            case JumpPathVerdict.SphereChanges: changing++; break;
                            case JumpPathVerdict.EndsInAirOrGround:
                                ending++;
                                HandleShipPathEnd(jumpKind, v, plan, ++lines <= OtherShipLogLinesPerJump);
                                break;
                            case JumpPathVerdict.NotFollowed:
                                notFollowed++;
                                if (++lines <= OtherShipLogLinesPerJump)
                                    ParsekLog.Info(Tag, FormatShipPathLeftToStock(jumpKind, v.persistentId,
                                        Recording.ResolveLocalizedName(v.vesselName), v.orbit.referenceBody.name, plan));
                                break;
                            default: noChange++; break;
                        }
                    }
                }

                int applied = 0;
                List<JumpSphereChange> changes = OrderSphereChanges(plans);
                foreach (JumpSphereChange change in changes)
                {
                    if (ApplySphereChange(jumpKind, ships[change.Ship], change.Conic, applied < OtherShipLogLinesPerJump))
                        applied++;
                }

                ParsekLog.Info(Tag, string.Format(ic,
                    "Time jump ({0}): other ships T0={1:F1} target={2:F1} unloaded={3} holding={4} followed={5} noChange={6} " +
                    "changing={7} changesApplied={8}/{9} ending={10} notFollowed={11} samples={12} ms={13:F0}",
                    jumpKind, fromUT, targetUT, unloaded, holding, ships.Count, noChange, changing, applied,
                    changes.Count, ending, notFollowed, samples, timer.Elapsed.TotalMilliseconds));
            }
            catch (Exception ex)
            {
                // The jump itself goes on: a ship that was not carried is where it was before this step.
                ParsekLog.Error(Tag, string.Format(ic,
                    "Time jump ({0}): following the unloaded ships failed: {1}: {2}", jumpKind, ex.GetType().Name, ex.Message));
            }
        }

        /// <summary>
        /// The unloaded real ships in space whose sphere may change before
        /// <paramref name="targetUT"/>, in the order the search budget is spent.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static List<Vessel> CollectShipsToFollow(double targetUT, out int unloaded, out int holding)
        {
            unloaded = 0;
            holding = 0;
            var byPriority = new[] { new List<Vessel>(), new List<Vessel>(), new List<Vessel>() };
            List<Vessel> all = FlightGlobals.Vessels;
            for (int i = 0; all != null && i < all.Count; i++)
            {
                Vessel v = all[i];
                if (v == null || v.loaded || v.state == Vessel.State.DEAD || v.LandedOrSplashed)
                    continue;
                if (v.orbitDriver == null || v.orbit == null || v.orbit.referenceBody == null)
                    continue;
                if (GhostMapPresence.IsGhostOrDroneVessel(v.persistentId))
                    continue;
                unloaded++;
                ForwardJumpOrbitFacts facts = ReadForwardJumpOrbitFacts(
                    v, isActive: false, rotatingFrameActive: false, targetUT: targetUT);
                // Only the ship selected in the map or the Tracking Station has a solver; judge
                // every ship by its orbit alone.
                facts.HasPatchSolver = false;
                if (NeedsPathAcrossJump(DecideForwardJumpPlacement(facts, out _)))
                    byPriority[JumpPathPriority(v.vesselType)].Add(v);
                else
                    holding++;
            }
            var ships = byPriority[0];
            ships.AddRange(byPriority[1]);
            ships.AddRange(byPriority[2]);
            return ships;
        }

        /// <summary>
        /// A ship whose path reaches the ground or thick air inside the jump. Open owner question
        /// (2026-12-22): today it is only logged and stock moves the ship along its old orbit, as
        /// before. The recommended answer, the ship lost as under rails warp with one message
        /// naming it, belongs here; <paramref name="plan"/> names the body and the UT.
        /// </summary>
        private static void HandleShipPathEnd(string jumpKind, Vessel v, JumpPathPlan plan, bool log)
        {
            if (log)
                ParsekLog.Info(Tag, FormatShipPathLeftToStock(jumpKind, v.persistentId,
                    Recording.ResolveLocalizedName(v.vesselName), v.orbit.referenceBody.name, plan));
        }

        /// <summary>
        /// One sphere change at its own UT, as stock's <c>OrbitDriver.RecalculateOrbit</c> ends one
        /// for an on-rails ship.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool ApplySphereChange(string jumpKind, Vessel v, OrbitSegment conic, bool log)
        {
            // An earlier event's handler may have removed the ship.
            if (v == null || v.state == Vessel.State.DEAD || v.orbit == null)
                return false;
            CelestialBody from = v.orbit.referenceBody;
            CelestialBody to = FlightGlobals.GetBodyByName(conic.bodyName);
            if (to == null)
            {
                ParsekLog.Warn(Tag, string.Format(ic, "Time jump ({0}): no body {1} for ship pid={2}",
                    jumpKind, conic.bodyName ?? "(null)", v.persistentId));
                return false;
            }
            Planetarium.SetUniversalTime(conic.startUT);
            v.orbit.SetOrbit(conic.inclination, conic.eccentricity, conic.semiMajorAxis,
                conic.longitudeOfAscendingNode, conic.argumentOfPeriapsis, conic.meanAnomalyAtEpoch, conic.epoch, to);
            v.orbit.UpdateFromUT(conic.startUT);
            if (log)
                ParsekLog.Info(Tag, FormatShipSphereChange(jumpKind, v.persistentId,
                    Recording.ResolveLocalizedName(v.vesselName), from != null ? from.name : "(none)", conic));
            if (v.orbitDriver.OnReferenceBodyChange != null)
                v.orbitDriver.OnReferenceBodyChange(to);
            GameEvents.onVesselSOIChanged.Fire(new GameEvents.HostedFromToAction<Vessel, CelestialBody>(v, from, to));
            ModuleTripLogger.ForceVesselLog(v, FlightLog.EntryType.Flyby, to);
            return true;
        }
    }
}
