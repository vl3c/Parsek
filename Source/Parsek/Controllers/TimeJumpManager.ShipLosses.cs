using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text;

namespace Parsek
{
    /// <summary>What a clock jump does with a ship whose path ends in air or ground on the way.</summary>
    internal enum ShipPathEndFate
    {
        /// <summary>The path does not end inside the jump.</summary>
        None,
        /// <summary>The ship and its crew are gone, as under rails warp in this scene.</summary>
        Lost,
        /// <summary>The ground height could not be read: the ship lives, on its old orbit.</summary>
        KeptGroundUnknown,
        /// <summary>An asteroid, a comet or an untracked object: never removed by a jump.</summary>
        KeptSpaceObject,
        /// <summary>A committed future flight claims or holds the ship: never removed by a jump.</summary>
        KeptHeld,
    }

    /// <summary>One ship a jump loses, as the player reads it.</summary>
    internal struct JumpShipLoss
    {
        internal string Name;
        internal string Body;
        internal VesselType Type;
        internal int CrewCount;
        /// <summary>The ship the player flies when the dialog opens. Its path is the one it is on
        /// right now: an engine still running or a later burn changes it.</summary>
        internal bool Flown;
    }

    /// <summary>
    /// Ships a clock jump loses (owner ruling 2026-12-22, todo CLOCK-JUMP-SKIPS-OTHER-SHIPS-SOI:
    /// "Lost, as in normal warp"). Stock's rule (decompiled <c>Vessel.CheckKill</c>, called by
    /// <c>VesselPrecalculate.FixedUpdate</c> in every scene with vessels) has two halves:
    /// <list type="bullet">
    /// <item>air over 1 kPa, only while <c>FlightGlobals.ready</c>, which stock sets only with an
    /// active vessel: in flight, never at the Space Center or in the Tracking Station;</item>
    /// <item>below the terrain, sea floor included: outside that test, so in all three scenes.</item>
    /// </list>
    /// </summary>
    internal static partial class TimeJumpManager
    {
        private const int MaxNamedLosses = 5;
        /// <summary>A hover has one line, and the Tracking Station's popup is narrow.</summary>
        private const int MaxNamedLossesInHover = 2;
        private const float LossMessageSeconds = 10f;

        /// <summary>
        /// Whether a committed future flight holds a live ship (ship, asking site). Installed once
        /// at startup by <see cref="Patches.ClaimedVesselJumpHoldInstaller"/>: the gate reads the
        /// timeline and the flight scene, which this class must not depend on.
        /// </summary>
        internal static Func<Vessel, string, bool> ShipHeldRule;

        internal static void InstallShipHeldRule(Func<Vessel, string, bool> rule) => ShipHeldRule = rule;

        /// <summary>
        /// Notes a ship no recording covers that a jump lost outside flight (ship, source), so a
        /// later rewind removes it or holds it until then. The <c>onVesselWillDestroy</c> handlers
        /// (ParsekFlight's, ParsekScenario's outside flight) write the same note, so this one is a
        /// second report of it that also stands when a handler before them threw. Installed with
        /// <see cref="ShipHeldRule"/>.
        /// </summary>
        internal static Action<Vessel, string> ShipLostNote;

        internal static void InstallShipLostNote(Action<Vessel, string> note) => ShipLostNote = note;

        /// <summary>True when the rule says so, and when nobody installed one: a ship is never
        /// removed on an answer nobody gave.</summary>
        internal static bool IsHeldFromLoss(Vessel v, string site)
        {
            if (ShipHeldRule != null)
                return ShipHeldRule(v, site);
            ParsekLog.Warn(Tag, site + ": no held-ship rule installed, ship kept");
            return true;
        }

        /// <summary>
        /// Pure: gives <paramref name="body"/> the end rules stock's <c>Vessel.CheckKill</c> has
        /// in the scene the jump runs in: the 1 kPa line only where <paramref name="airKills"/>,
        /// and the terrain itself (an ocean body's sea floor) as the ground.
        /// </summary>
        internal static void SetStockKillRules(
            ExtrapolationBody body, bool airKills, double lowestTerrain, TerrainAltitudeResolver terrain)
        {
            if (!airKills)
                body.DeletionAltitude = 0.0;
            body.TerrainBelowDatum = true;
            body.MinTerrainAltitude = Math.Min(0.0, lowestTerrain);
            body.TerrainAltitude = terrain;
        }

        /// <summary>
        /// Pure: the fate of a ship whose path is <paramref name="plan"/>.
        /// <paramref name="heldByCommittedFuture"/> is asked last and only when it matters.
        /// </summary>
        internal static ShipPathEndFate DecideShipPathEnd(
            JumpPathPlan plan, VesselType type, Func<bool> heldByCommittedFuture)
        {
            if (plan.Verdict != JumpPathVerdict.EndsInAirOrGround)
                return ShipPathEndFate.None;
            if (type == VesselType.SpaceObject || type == VesselType.Unknown)
                return ShipPathEndFate.KeptSpaceObject;
            if (!plan.EndsInAir && plan.GroundHeightUnknown)
                return ShipPathEndFate.KeptGroundUnknown;
            return heldByCommittedFuture() ? ShipPathEndFate.KeptHeld : ShipPathEndFate.Lost;
        }

        /// <summary>
        /// Pure: the lost ships the player is told about. A piece of debris with nobody aboard is
        /// lost as silently as under warp, unless the player flies it.
        /// </summary>
        internal static bool IsNamedLoss(JumpShipLoss loss)
        {
            return loss.Type != VesselType.Debris || loss.CrewCount > 0 || loss.Flown;
        }

        /// <summary>Pure: the confirm dialog's first paragraph, empty when nothing named is lost.</summary>
        internal static string BuildLossWarning(IReadOnlyList<JumpShipLoss> losses)
        {
            string list = BuildLossList(losses, "hits", MaxNamedLosses);
            return list == null ? "" : "Will be lost on the way: " + list + ".\n\n";
        }

        /// <summary>Pure: the one screen message after the jump, null when nothing named was lost.</summary>
        internal static string BuildLossMessage(IReadOnlyList<JumpShipLoss> losses)
        {
            string list = BuildLossList(losses, "hit", MaxNamedLosses);
            return list == null ? null : "Lost on the way: " + list;
        }

        /// <summary>
        /// Pure: the same list as a clause for a control that jumps without a question, empty when
        /// nothing named is lost. It names two ships, those with a crew first.
        /// </summary>
        internal static string BuildLossHover(IReadOnlyList<JumpShipLoss> losses)
        {
            var crewFirst = new List<JumpShipLoss>();
            for (int pass = 0; pass < 2; pass++)
            {
                for (int i = 0; losses != null && i < losses.Count; i++)
                {
                    if (losses[i].CrewCount > 0 == (pass == 0))
                        crewFirst.Add(losses[i]);
                }
            }
            string list = BuildLossList(crewFirst, "hits", MaxNamedLossesInHover);
            return list == null ? "" : "Lost on the way: " + list;
        }

        private static string BuildLossList(IReadOnlyList<JumpShipLoss> losses, string verb, int maxNamed)
        {
            var text = new StringBuilder();
            int named = 0;
            for (int i = 0; losses != null && i < losses.Count; i++)
            {
                if (!IsNamedLoss(losses[i]) || ++named > maxNamed)
                    continue;
                if (named > 1)
                    text.Append(", ");
                text.Append(losses[i].Name);
                // An EVA kerbal is the crew.
                if (losses[i].CrewCount > 0 && losses[i].Type != VesselType.EVA)
                    text.Append(" with its crew");
                text.Append(" (");
                if (losses[i].Flown && losses[i].Type != VesselType.EVA)
                    text.Append("your ship, ");
                text.Append(verb).Append(' ').Append(losses[i].Body);
                if (losses[i].Flown)
                    text.Append(" on its present course");
                text.Append(')');
            }
            if (named == 0)
                return null;
            if (named > maxNamed)
                text.Append(string.Format(ic, " and {0} more", named - maxNamed));
            return text.ToString();
        }

        internal static string FormatShipLost(string jumpKind, uint pid, JumpShipLoss loss, JumpPathPlan plan, bool gone)
        {
            return string.Format(ic,
                "Time jump ({0}): ship pid={1} name={2} type={3} crew={4} lost at UT={5:F1} body={6} cause={7} gone={8}",
                jumpKind, pid, loss.Name, loss.Type, loss.CrewCount, plan.EndUT, loss.Body,
                plan.EndsInAir ? "air-over-1kPa" : "ground", gone);
        }

        /// <summary>
        /// The ships a jump to <paramref name="targetUT"/> would lose, as the first paragraph of
        /// the confirm dialog that already asks about it; empty when none. Changes nothing.
        /// <paramref name="runsAtSpaceCenter"/>: the jump first leaves the flight, so the Space
        /// Center's rules apply, and the flown ship and the ones near it are unloaded by then.
        /// </summary>
        internal static string LossWarningBeforeJump(double targetUT, bool runsAtSpaceCenter)
        {
            try
            {
                double now = Planetarium.GetUniversalTime();
                if (!IsValidJump(now, targetUT))
                    return "";
                List<JumpShipLoss> losses = ReadLossesBeforeJump(now, targetUT, runsAtSpaceCenter, out int followed);
                string warning = BuildLossWarning(losses);
                ParsekLog.Info(Tag, string.Format(ic,
                    "Time jump (preview): target={0:F1} atSpaceCenter={1} followed={2} willBeLost={3} warned={4}",
                    targetUT, runsAtSpaceCenter, followed, losses.Count, warning.Length > 0));
                return warning;
            }
            catch (Exception ex)
            {
                ParsekLog.Error(Tag, string.Format(ic,
                    "Time jump (preview): the ships on the way could not be read: {0}: {1}", ex.GetType().Name, ex.Message));
                return "";
            }
        }

        /// <summary>
        /// The ships a jump to <paramref name="targetUT"/> would lose, as <see cref="BuildLossHover"/>
        /// words them, for a button that jumps from this scene without a question. Changes nothing.
        /// Every call follows the ships anew, so a hover asks through <see cref="JumpLossHover"/>.
        /// </summary>
        internal static string LossHoverBeforeJump(double targetUT)
        {
            try
            {
                double now = Planetarium.GetUniversalTime();
                if (!IsValidJump(now, targetUT))
                    return "";
                List<JumpShipLoss> losses = ReadLossesBeforeJump(now, targetUT, false, out int followed);
                string text = BuildLossHover(losses);
                ParsekLog.VerboseOnChange(Tag, "loss-hover",
                    string.Format(ic, "{0:F1}|{1}|{2}", targetUT, losses.Count, text),
                    string.Format(ic, "Time jump (hover): target={0:F1} followed={1} willBeLost={2} text='{3}'",
                        targetUT, followed, losses.Count, text));
                return text;
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited(Tag, "loss-hover-failed", string.Format(ic,
                    "Time jump (hover): the ships on the way could not be read: {0}: {1}", ex.GetType().Name, ex.Message), 60.0);
                return "";
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static List<JumpShipLoss> ReadLossesBeforeJump(
            double now, double targetUT, bool runsAtSpaceCenter, out int followed)
        {
            OtherShipPlans plans = PlanOtherShips("preview", now, targetUT,
                airKills: !runsAtSpaceCenter && StockAirKillsNow(), includeLoaded: runsAtSpaceCenter);
            followed = plans.Ships.Count;
            var losses = new List<JumpShipLoss>();
            for (int i = 0; i < plans.Plans.Count; i++)
            {
                if (plans.Fates[i] == ShipPathEndFate.Lost)
                    losses.Add(ReadLoss(plans.Ships[i], plans.Plans[i]));
            }
            return losses;
        }

        /// <summary>Live: whether stock deletes an on-rails ship in air over 1 kPa right now.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool StockAirKillsNow()
        {
            return FlightGlobals.ready;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SetStockKillRules(Dictionary<string, ExtrapolationBody> bodies, bool airKills)
        {
            foreach (CelestialBody body in FlightGlobals.Bodies)
            {
                if (body == null || body.name == null || !bodies.TryGetValue(body.name, out ExtrapolationBody rules))
                    continue;
                PQS pqs = body.pqsController;
                SetStockKillRules(rules, airKills, pqs != null ? pqs.radiusMin - pqs.radius : 0.0,
                    (double latitude, double longitude, out double altitude) =>
                    {
                        try
                        {
                            altitude = body.TerrainAltitude(latitude, longitude, true);
                            return OrbitClearance.IsFinite(altitude);
                        }
                        catch
                        {
                            altitude = 0.0;
                            return false;
                        }
                    });
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static JumpShipLoss ReadLoss(Vessel v, JumpPathPlan plan)
        {
            return new JumpShipLoss
            {
                Name = Recording.ResolveLocalizedName(v.vesselName),
                Body = plan.EndBody,
                Type = v.vesselType,
                CrewCount = v.GetVesselCrew().Count,
                Flown = v.isActiveVessel,
            };
        }

        /// <summary>
        /// Removes one ship at the UT its path ends, in the order of stock's
        /// <c>Vessel.CheckKill</c>: the ground-collision event (ground only), <c>MurderCrew</c>,
        /// <c>Die</c>. So the recorders, the ledger and the career see what they see under warp.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ApplyShipLoss(string jumpKind, Vessel v, JumpPathPlan plan, List<JumpShipLoss> lost, bool log)
        {
            // An earlier event's handler may have removed the ship.
            if (v == null || v.state == Vessel.State.DEAD)
                return;
            uint pid = v.persistentId;
            JumpShipLoss loss = ReadLoss(v, plan);
            Planetarium.SetUniversalTime(plan.EndUT);
            // The background recorder's destroy refresh reads both.
            v.orbit.UpdateFromUT(plan.EndUT);
            v.altitude = v.orbit.altitude;
            bool threw = false;
            try
            {
                if (!plan.EndsInAir)
                    GameEvents.onVesselExplodeGroundCollision.Fire(v);
                v.MurderCrew();
                v.Die();
            }
            catch (Exception ex)
            {
                // The crew may be dead already, so the message still names the ship.
                threw = true;
                ParsekLog.Error(Tag, string.Format(ic,
                    "Time jump ({0}): removing ship pid={1} name={2} failed: {3}: {4}",
                    jumpKind, pid, loss.Name, ex.GetType().Name, ex.Message));
            }
            bool gone = v == null || v.state == Vessel.State.DEAD;
            if (gone || threw)
                lost.Add(loss);
            // A repeat when the onVesselWillDestroy handler has noted it already.
            if (gone && HighLogic.LoadedScene != GameScenes.FLIGHT)
                ShipLostNote?.Invoke(v, "lost-in-clock-jump");
            if (log)
                ParsekLog.Info(Tag, FormatShipLost(jumpKind, pid, loss, plan, gone));
        }
    }
}
