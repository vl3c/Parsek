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
        /// <summary>The path reaches the ground, or air in which stock deletes an on-rails ship
        /// (where the scene has that rule), before the target UT.</summary>
        EndsInAirOrGround,
        /// <summary>The path could not be followed to the target UT.</summary>
        NotFollowed,
    }

    /// <summary>One ship's path across a jump (<see cref="TimeJumpManager.PlanShipPathAcrossJump"/>).</summary>
    internal struct JumpPathPlan
    {
        internal JumpPathVerdict Verdict;
        /// <summary>The conic after each sphere change, in order; <c>startUT</c> is the UT of the
        /// change. For <see cref="JumpPathVerdict.EndsInAirOrGround"/> the changes before the
        /// end; null when there is none.</summary>
        internal List<OrbitSegment> Changes;
        /// <summary>Why the path ends or could not be followed (null otherwise).</summary>
        internal string Reason;
        /// <summary>Where and when the path ended (<see cref="JumpPathVerdict.EndsInAirOrGround"/>,
        /// <see cref="JumpPathVerdict.NotFollowed"/>).</summary>
        internal string EndBody;
        internal double EndUT;
        /// <summary>The end is stock's 1 kPa line, not the ground.</summary>
        internal bool EndsInAir;
        /// <summary>Sea level stood in for a ground height that could not be read.</summary>
        internal bool GroundHeightUnknown;
        internal int SamplesSpent;
    }

    /// <summary>One sphere change or the loss of one ship, in the jump's own time order.</summary>
    internal struct JumpShipEvent
    {
        internal int Ship;
        internal double UT;
        internal bool Lost;
        /// <summary>The conic after a sphere change (unset for a loss).</summary>
        internal OrbitSegment Conic;
    }

    internal static partial class TimeJumpManager
    {
        /// <summary>Encounter-search samples one jump may spend on all ships together (about 2 us
        /// each headless, so about 2 s at the very worst); ships go first, then debris, then
        /// asteroids and comets.</summary>
        internal const int OtherShipPathSampleBudget = 2 * EscapeTrajectoryTerminal.SpawnCarryMaxChildEntrySamples;
        internal const string OtherShipBudgetSpentReason = "search-budget-spent";
        private const int OtherShipLogLinesPerJump = 20;

        /// <summary>The followed ships of one jump with their paths and fates, index by index.</summary>
        private sealed class OtherShipPlans
        {
            internal List<Vessel> Ships;
            internal readonly List<JumpPathPlan> Plans = new List<JumpPathPlan>();
            internal readonly List<ShipPathEndFate> Fates = new List<ShipPathEndFate>();
            internal int Unloaded, Holding, Samples;

            internal int Count(JumpPathVerdict verdict) => Plans.FindAll(p => p.Verdict == verdict).Count;
            internal int Count(ShipPathEndFate fate) => Fates.FindAll(f => f == fate).Count;
        }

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
            OrbitSegment start = WithEpochNotAfter(orbit, bodies, fromUT);
            EscapeSpawnConicResolution path = EscapeTrajectoryTerminal.ResolveAtUT(
                start, bodies, targetUT, fromUT,
                Math.Min(sampleBudget, EscapeTrajectoryTerminal.SpawnCarryMaxChildEntrySamples));
            plan.SamplesSpent = path.SamplesSpent;
            plan.GroundHeightUnknown = path.GroundHeightUnknown;
            plan.Changes = path.SphereChanges;
            if (path.Resolved)
            {
                plan.Verdict = path.SphereChanges != null && path.SphereChanges.Count > 0
                    ? JumpPathVerdict.SphereChanges
                    : JumpPathVerdict.NoSphereChange;
                plan.EndUT = targetUT;
            }
            else
            {
                plan.Verdict = path.RefusalReason == EscapeTrajectoryTerminal.RefusalImpactsBeforeSpawn
                    ? JumpPathVerdict.EndsInAirOrGround
                    : JumpPathVerdict.NotFollowed;
                plan.Reason = path.RefusalReason;
                plan.EndUT = path.RefusalUT;
            }
            if (plan.Verdict != JumpPathVerdict.NotFollowed)
                EndAtTheAirLine(start, bodies, fromUT, ref plan);
            if (plan.Verdict == JumpPathVerdict.NotFollowed || plan.Verdict == JumpPathVerdict.EndsInAirOrGround)
                plan.EndBody = path.BodyName;
            return plan;
        }

        /// <summary>
        /// Pure: moves the end of a path to where its last conic comes down through stock's 1 kPa
        /// line. The walk itself ends such a path at the low point, but stock deletes the ship at
        /// the line, and a target between the two is already past it.
        /// </summary>
        private static void EndAtTheAirLine(
            OrbitSegment start, IReadOnlyDictionary<string, ExtrapolationBody> bodies, double fromUT, ref JumpPathPlan plan)
        {
            bool changed = plan.Changes != null && plan.Changes.Count > 0;
            OrbitSegment conic = changed ? plan.Changes[plan.Changes.Count - 1] : start;
            if (conic.bodyName == null || !bodies.TryGetValue(conic.bodyName, out ExtrapolationBody body)
                || body == null || !(body.DeletionAltitude > 0.0))
                return;
            if (BallisticExtrapolator.TryFindDescentThroughAltitude(
                    conic, body, body.DeletionAltitude, changed ? conic.startUT : fromUT, plan.EndUT, out double lineUT))
            {
                plan.Verdict = JumpPathVerdict.EndsInAirOrGround;
                plan.Reason = EscapeTrajectoryTerminal.RefusalImpactsBeforeSpawn;
                plan.EndUT = lineUT;
                plan.EndsInAir = true;
            }
            else if (plan.Verdict == JumpPathVerdict.EndsInAirOrGround)
            {
                // Already below the line where the conic starts.
                plan.EndsInAir = BallisticExtrapolator.TryPropagate(
                        conic, body.GravitationalParameter, plan.EndUT, out Vector3d position, out _)
                    && position.magnitude < body.Radius + body.DeletionAltitude;
            }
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

        /// <summary>
        /// Pure: a ship's facts as the jump finds it, unloaded. No patch solver (only the ship
        /// selected in the map or the Tracking Station has one, so every ship is judged by its
        /// orbit alone), and a loaded ship in the air, which the flight is left with first, is on
        /// rails by then: in physics its driver only tracks the rigidbody
        /// (<c>UpdateMode.TRACK_Phys</c>), which the hold gate reads as not in orbit.
        /// </summary>
        internal static ForwardJumpOrbitFacts AsUnloaded(ForwardJumpOrbitFacts facts, bool loaded)
        {
            facts.HasPatchSolver = false;
            if (loaded)
                facts.Mode = OrbitDriver.UpdateMode.UPDATE;
            return facts;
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
        /// Pure: every sphere change and every loss of every followed ship in time order (events
        /// at one UT keep the ship order), so the clock only ever moves forward while they are
        /// applied. A ship that is kept although its path ends keeps its old orbit whole.
        /// </summary>
        internal static List<JumpShipEvent> OrderShipEvents(
            IReadOnlyList<JumpPathPlan> plans, IReadOnlyList<ShipPathEndFate> fates)
        {
            var ordered = new List<JumpShipEvent>();
            for (int i = 0; i < plans.Count; i++)
            {
                bool lost = fates[i] == ShipPathEndFate.Lost;
                if (!lost && plans[i].Verdict != JumpPathVerdict.SphereChanges)
                    continue;
                if (plans[i].Changes != null)
                {
                    foreach (OrbitSegment conic in plans[i].Changes)
                        InsertByUT(ordered, new JumpShipEvent { Ship = i, UT = conic.startUT, Conic = conic });
                }
                if (lost)
                    InsertByUT(ordered, new JumpShipEvent { Ship = i, UT = plans[i].EndUT, Lost = true });
            }
            return ordered;
        }

        private static void InsertByUT(List<JumpShipEvent> ordered, JumpShipEvent e)
        {
            int at = ordered.Count;
            while (at > 0 && ordered[at - 1].UT > e.UT)
                at--;
            ordered.Insert(at, e);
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
            string jumpKind, uint pid, string name, string body, JumpPathPlan plan, ShipPathEndFate fate)
        {
            return string.Format(ic,
                "Time jump ({0}): ship pid={1} name={2} body={3} left on its old orbit verdict={4} fate={5} reason={6} endBody={7} endUT={8:F1}",
                jumpKind, pid, name, body, plan.Verdict, fate, plan.Reason ?? "(none)", plan.EndBody ?? "(none)", plan.EndUT);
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
        /// <para>A ship whose path ends in air or ground on the way is lost at that UT where stock's
        /// rails warp would lose it (<see cref="DecideShipPathEnd"/>), and one message names every
        /// lost ship.</para>
        /// </summary>
        private static void CarryUnloadedShipsAcrossJump(string jumpKind, double fromUT, double targetUT)
        {
            var timer = Stopwatch.StartNew();
            var lost = new List<JumpShipLoss>();
            try
            {
                bool airKills = StockAirKillsNow();
                OtherShipPlans plans = PlanOtherShips(jumpKind, fromUT, targetUT, airKills, includeLoaded: false);
                int lines = 0;
                for (int i = 0; i < plans.Plans.Count; i++)
                {
                    bool left = plans.Plans[i].Verdict == JumpPathVerdict.NotFollowed
                        || (plans.Plans[i].Verdict == JumpPathVerdict.EndsInAirOrGround
                            && plans.Fates[i] != ShipPathEndFate.Lost);
                    if (left && ++lines <= OtherShipLogLinesPerJump)
                        LogShipLeftToStock(jumpKind, plans.Ships[i], plans.Plans[i], plans.Fates[i]);
                }

                int applied = 0;
                List<JumpShipEvent> events = OrderShipEvents(plans.Plans, plans.Fates);
                for (int i = 0; i < events.Count; i++)
                {
                    JumpShipEvent e = events[i];
                    bool log = i < OtherShipLogLinesPerJump;
                    if (e.Lost)
                        ApplyShipLoss(jumpKind, plans.Ships[e.Ship], plans.Plans[e.Ship], lost, log);
                    else if (ApplySphereChange(jumpKind, plans.Ships[e.Ship], e.Conic, log))
                        applied++;
                }

                int losing = plans.Count(ShipPathEndFate.Lost);
                ParsekLog.Info(Tag, string.Format(ic,
                    "Time jump ({0}): other ships T0={1:F1} target={2:F1} unloaded={3} holding={4} followed={5} noChange={6} " +
                    "changing={7} changesApplied={8}/{9} airKills={10} ending={11} lost={12}/{13} notFollowed={14} samples={15} ms={16:F0}",
                    jumpKind, fromUT, targetUT, plans.Unloaded, plans.Holding, plans.Plans.Count,
                    plans.Count(JumpPathVerdict.NoSphereChange), plans.Count(JumpPathVerdict.SphereChanges),
                    applied, events.Count - losing, airKills, plans.Count(JumpPathVerdict.EndsInAirOrGround),
                    lost.Count, losing, plans.Count(JumpPathVerdict.NotFollowed), plans.Samples,
                    timer.Elapsed.TotalMilliseconds));
            }
            catch (Exception ex)
            {
                // The jump itself goes on: a ship that was not carried is where it was before this step.
                ParsekLog.Error(Tag, string.Format(ic,
                    "Time jump ({0}): following the unloaded ships failed: {1}: {2}", jumpKind, ex.GetType().Name, ex.Message));
            }
            string message = BuildLossMessage(lost);
            if (message != null)
                ParsekLog.ScreenMessage(message, LossMessageSeconds);
        }

        /// <summary>
        /// Follows every ship whose sphere may change or whose path may end before
        /// <paramref name="targetUT"/> and decides the fate of each; changes nothing.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static OtherShipPlans PlanOtherShips(
            string jumpKind, double fromUT, double targetUT, bool airKills, bool includeLoaded)
        {
            var result = new OtherShipPlans();
            result.Ships = CollectShipsToFollow(targetUT, includeLoaded, out result.Unloaded, out result.Holding);
            if (result.Ships.Count == 0)
                return result;
            if (!IncompleteBallisticSceneExitFinalizer.TryBuildExtrapolationBodies(
                    "time-jump", fromUT, out Dictionary<string, ExtrapolationBody> bodies))
            {
                ParsekLog.Warn(Tag, string.Format(ic,
                    "Time jump ({0}): no body table, {1} ship(s) not followed", jumpKind, result.Ships.Count));
                return result;
            }
            SetStockKillRules(bodies, airKills);
            foreach (Vessel v in result.Ships)
            {
                JumpPathPlan plan = PlanShipPathAcrossJump(
                    TimeJumpReference.SegmentFromOrbit(v.orbit, v.orbit.referenceBody.name, 0.0, v.orbit.epoch, targetUT),
                    bodies, fromUT, targetUT, OtherShipPathSampleBudget - result.Samples);
                result.Samples += plan.SamplesSpent;
                result.Plans.Add(plan);
                result.Fates.Add(DecideShipPathEnd(plan, v.vesselType,
                    () => IsHeldFromLoss(v, "time jump " + jumpKind)));
            }
            return result;
        }

        /// <summary>
        /// The unloaded real ships in space whose sphere may change or whose path may end before
        /// <paramref name="targetUT"/>, in the order the search budget is spent.
        /// <paramref name="includeLoaded"/> adds the loaded ones, the flown ship first, for a
        /// jump that runs once the flight is left: <c>WarpToTimeController.LeaveFlightForWarp</c>
        /// writes persistent.sfs before the load, so the jump finds each as an ordinary unloaded
        /// ship on the orbit judged here. The three skips in front of a deletion (a
        /// ghost map vessel or the camera drone, a ship on the ground, and the held ship in
        /// <see cref="PlanOtherShips"/>) are pinned by <c>TimeJumpOtherShipPathTests</c>.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static List<Vessel> CollectShipsToFollow(
            double targetUT, bool includeLoaded, out int unloaded, out int holding)
        {
            unloaded = 0;
            holding = 0;
            var byPriority = new[] { new List<Vessel>(), new List<Vessel>(), new List<Vessel>() };
            List<Vessel> all = FlightGlobals.Vessels;
            for (int i = 0; all != null && i < all.Count; i++)
            {
                Vessel v = all[i];
                if (v == null || v.state == Vessel.State.DEAD)
                    continue;
                if (v.loaded && !includeLoaded)
                    continue;
                if (v.LandedOrSplashed)
                    continue;
                if (v.orbitDriver == null || v.orbit == null || v.orbit.referenceBody == null)
                    continue;
                if (GhostMapPresence.IsGhostOrDroneVessel(v.persistentId))
                    continue;
                unloaded++;
                ForwardJumpOrbitFacts facts = AsUnloaded(ReadForwardJumpOrbitFacts(
                    v, isActive: false, rotatingFrameActive: false, targetUT: targetUT), v.loaded);
                if (!NeedsPathAcrossJump(DecideForwardJumpPlacement(facts, out _)))
                    holding++;
                else if (v.isActiveVessel)
                    byPriority[0].Insert(0, v);
                else
                    byPriority[JumpPathPriority(v.vesselType)].Add(v);
            }
            var ships = byPriority[0];
            ships.AddRange(byPriority[1]);
            ships.AddRange(byPriority[2]);
            return ships;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void LogShipLeftToStock(string jumpKind, Vessel v, JumpPathPlan plan, ShipPathEndFate fate)
        {
            ParsekLog.Info(Tag, FormatShipPathLeftToStock(jumpKind, v.persistentId,
                Recording.ResolveLocalizedName(v.vesselName), v.orbit.referenceBody.name, plan, fate));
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
            // The mod steps its tanks to this moment on the event below, at the rates it has.
            BackgroundResourceBridge.Settle(v, "sphere change in a jump");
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
