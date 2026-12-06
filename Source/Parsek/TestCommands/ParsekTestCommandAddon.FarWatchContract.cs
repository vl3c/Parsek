using System;
using System.Collections.Generic;
using System.Globalization;
using Contracts;

namespace Parsek.TestCommands
{
    /// <summary>
    /// <c>FarWatch op=orbitcontract</c> (lane FW-28, owner ruling 2026-12-01 20:27Z): the fence
    /// proof's contract. While a far watch follows, the stock contract system gets a Satellite
    /// contract whose one goal is a <c>SpecificOrbitParameter</c> on the orbit the drone is on
    /// right now (the watched ghost's), accepted through stock's own <c>Contract.Accept</c> so
    /// Parsek books the accept as for any contract. Stock's own orbit test then reads the drone
    /// as on that orbit (logged as <c>atOrbit=</c>, the positive control), so only the far-watch
    /// fence stands between the drone and a completed goal.
    /// </summary>
    public partial class ParsekTestCommandAddon
    {
        // op=orbitcontract: the polls spent waiting for the drone's situation to settle.
        private int farWatchOrbitContractPolls;

        /// <summary>
        /// The request: refused at once when the far watch is not following with the drone
        /// active or the drone's orbit cannot carry a stock orbit goal; otherwise two-phase,
        /// answered by <see cref="TryCompleteFarWatchOrbitContract"/> once stock has re-derived
        /// the drone's situation where it is (the first follow write can move it hundreds of
        /// kilometres one frame earlier, todo FAR-WATCH-DRONE-SITUATION-STALE).
        /// </summary>
        private void FarWatchOrbitContract(FarWatchController fw)
        {
            if (!TryReadOrbitContractDrone(fw, out Vessel drone, out Orbit o, out string reason, out string detail))
            {
                RejectFarWatch(reason, detail);
                return;
            }
            farWatchOrbitContractPolls = 0;
            ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                "farwatch orbitcontract waiting for the drone's situation droneSit={0} expectedSit={1} budget={2:F0}s",
                drone.situation, ExpectedDroneSituation(o), TestCommandFarWatch.OrbitContractSettleBudgetSeconds));
            farWatchPendingOp = FarWatchOp.OrbitContract;
            SetExecResult(PendingVerdict, null, null);
        }

        private void TryCompleteFarWatchOrbitContract(double elapsed)
        {
            farWatchOrbitContractPolls++;
            ParsekFlight flight = ParsekFlight.Instance;
            FarWatchController fw = flight != null ? flight.farWatch : null;
            Vessel drone;
            Orbit o;
            string reason, detail;
            if (fw == null)
            {
                reason = TestCommandFarWatch.NoControllerReason;
                detail = "controller gone";
                drone = null;
                o = null;
            }
            else if (!TryReadOrbitContractDrone(fw, out drone, out o, out reason, out detail))
            {
                // reason and detail set by the read
            }
            else
            {
                reason = null;
                detail = null;
            }

            string id = completionId; long seq = completionSeq; string verb = completionVerb;
            if (reason != null)
            {
                ClearTwoPhase();
                ParsekLog.Warn(Tag, string.Format(CultureInfo.InvariantCulture,
                    "farwatch orbitcontract error reason={0} {1} polls={2} elapsed={3:F2}s",
                    reason, detail, farWatchOrbitContractPolls, elapsed));
                EmitExecutedTerminal(id, seq, verb, "ERROR", null, reason, dequeueHead: true);
                return;
            }

            Vessel.Situations expected = ExpectedDroneSituation(o);
            OrbitContractSettle settle = TestCommandFarWatch.DecideOrbitContractSettle(
                drone.situation, expected, elapsed, TestCommandFarWatch.OrbitContractSettleBudgetSeconds);
            if (settle == OrbitContractSettle.KeepWaiting)
                return;
            ClearTwoPhase();
            bool settled = settle == OrbitContractSettle.Settled;
            string settleText = string.Format(CultureInfo.InvariantCulture,
                "expectedSit={0} settled={1} polls={2} settleS={3:F2}",
                expected, settled, farWatchOrbitContractPolls, elapsed);
            if (settled)
                ParsekLog.Info(Tag, "farwatch orbitcontract drone situation settled droneSit=" + drone.situation + " " + settleText);
            else
                ParsekLog.Warn(Tag, "farwatch orbitcontract drone situation did not settle droneSit=" + drone.situation
                    + " " + settleText + "; building the contract anyway");

            CreateOrbitContract(fw, drone, o, settleText, out string verdict,
                out List<KeyValuePair<string, string>> payload, out string msg);
            EmitExecutedTerminal(id, seq, verb, verdict, payload, msg, dequeueHead: true);
        }

        /// <summary>
        /// The drone and its orbit while the far watch follows with the drone active and the
        /// orbit is closed; otherwise false with the refusal reason and detail.
        /// </summary>
        private static bool TryReadOrbitContractDrone(FarWatchController fw, out Vessel drone, out Orbit o,
            out string reason, out string detail)
        {
            drone = null;
            o = null;
            reason = null;
            detail = null;
            if (fw.State != FarWatchState.Following || !CameraDrone.IsActive())
            {
                reason = TestCommandFarWatch.NotFollowingReason;
                detail = "state=" + fw.State;
                return false;
            }
            drone = FlightGlobals.ActiveVessel;
            o = drone != null ? drone.orbit : null;
            if (o == null || o.referenceBody == null || ContractSystem.Instance == null)
            {
                reason = TestCommandFarWatch.NoOrbitContractReason;
                detail = "orbit=" + (o != null) + " contractSystem=" + (ContractSystem.Instance != null);
                return false;
            }
            if (!TestCommandFarWatch.IsOrbitContractShape(o.eccentricity, o.semiMajorAxis))
            {
                reason = TestCommandFarWatch.OrbitNotBoundReason;
                detail = string.Format(CultureInfo.InvariantCulture, "ecc={0:F4} sma={1:F0}", o.eccentricity, o.semiMajorAxis);
                return false;
            }
            return true;
        }

        /// <summary>The situation stock derives for the drone on <paramref name="o"/> at the current UT.</summary>
        private static Vessel.Situations ExpectedDroneSituation(Orbit o)
        {
            CelestialBody body = o.referenceBody;
            double altitude = o.getRelativePositionAtUT(Planetarium.GetUniversalTime()).magnitude - body.Radius;
            return TestCommandFarWatch.ExpectedDroneSituation(altitude, o.eccentricity, o.ApR,
                body.sphereOfInfluence, o.PeA, body.atmosphere, body.atmosphereDepth);
        }

        /// <summary>
        /// Builds, loads and accepts the Satellite contract on <paramref name="o"/>, then runs
        /// stock's own orbit test on the drone (the positive control) and logs both.
        /// </summary>
        private void CreateOrbitContract(FarWatchController fw, Vessel drone, Orbit o, string settleText,
            out string verdict, out List<KeyValuePair<string, string>> payload, out string msg)
        {
            verdict = "ERROR";
            payload = null;
            msg = null;
            ConfigNode node = TestCommandFarWatch.BuildOrbitContractNode(
                Guid.NewGuid().ToString(), ReadFirstAgentName(), o.referenceBody.flightGlobalsIndex,
                o.inclination, o.eccentricity, o.semiMajorAxis, o.LAN, o.argumentOfPeriapsis,
                o.meanAnomalyAtEpoch, o.epoch);
            Contract c;
            try
            {
                c = Contract.Load(new FinePrint.Contracts.SatelliteContract(), node);
            }
            catch (Exception ex)
            {
                FailOrbitContract("load threw " + ex.GetType().Name + ": " + ex.Message, out msg);
                return;
            }
            if (c == null)
            {
                FailOrbitContract("load returned null", out msg);
                return;
            }
            ContractSystem.Instance.Contracts.Add(c);
            bool accepted;
            try
            {
                c.Accept();
                accepted = c.ContractState == Contract.State.Active;
            }
            catch (Exception ex)
            {
                FailOrbitContract("accept threw " + ex.GetType().Name + ": " + ex.Message, out msg);
                return;
            }
            // Stock builds the goal's orbit renderer only when the parameter loads into an Active
            // contract in flight; this one loaded Offered, so it is built here. Without it the
            // goal's OnUpdate reads "not at orbit" whatever the vessel does, and the lane would
            // prove nothing.
            bool renderer = false;
            bool atOrbit = false;
            try
            {
                var goal = c.GetParameter<FinePrint.Contracts.Parameters.SpecificOrbitParameter>();
                if (goal != null)
                {
                    goal.SetupRenderer();
                    renderer = goal.orbitRenderer != null && goal.orbitRenderer.driver != null
                        && goal.orbitRenderer.driver.orbit != null;
                    // The positive control: the exact test the goal's OnUpdate runs, on the drone.
                    if (renderer)
                        atOrbit = FinePrint.Utilities.VesselUtilities.VesselAtOrbit(
                            goal.orbitRenderer.driver.orbit, goal.deviationWindow, drone);
                }
            }
            catch (Exception ex) { ParsekLog.Warn(Tag, "farwatch orbitcontract goal check threw " + ex.GetType().Name + ": " + ex.Message); }
            ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                "farwatch orbitcontract created contract={0} type=SatelliteContract body={1} sma={2:F0} ecc={3:F4} inc={4:F3} state={5} accepted={6} renderer={7} atOrbit={8} droneSit={9} {10}",
                c.ContractGuid, o.referenceBody.bodyName, o.semiMajorAxis, o.eccentricity, o.inclination,
                c.ContractState, accepted, renderer, atOrbit, drone.situation, settleText));
            if (!accepted)
            {
                FailOrbitContract("state=" + c.ContractState, out msg);
                return;
            }
            payload = BuildFarWatchPayload(fw);
            payload.Add(new KeyValuePair<string, string>("contract", c.ContractGuid.ToString()));
            payload.Add(new KeyValuePair<string, string>("atOrbit", atOrbit ? "true" : "false"));
            verdict = "OK";
        }

        private void FailOrbitContract(string detail, out string msg)
        {
            ParsekLog.Warn(Tag, "farwatch orbitcontract error reason=" + TestCommandFarWatch.NoOrbitContractReason + " " + detail);
            msg = TestCommandFarWatch.NoOrbitContractReason;
        }

        private static string ReadFirstAgentName()
        {
            try
            {
                var list = Contracts.Agents.AgentList.Instance;
                var agencies = list != null ? list.Agencies : null;
                if (agencies != null && agencies.Count > 0 && agencies[0] != null)
                    return agencies[0].Name;
            }
            catch (Exception) { }
            return string.Empty;
        }
    }
}
