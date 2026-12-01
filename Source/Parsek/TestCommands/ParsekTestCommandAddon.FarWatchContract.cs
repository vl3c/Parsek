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
        private void FarWatchOrbitContract(FarWatchController fw)
        {
            if (fw.State != FarWatchState.Following || !CameraDrone.IsActive())
            {
                RejectFarWatch(TestCommandFarWatch.NotFollowingReason, "state=" + fw.State);
                return;
            }
            Vessel drone = FlightGlobals.ActiveVessel;
            Orbit o = drone != null ? drone.orbit : null;
            if (o == null || o.referenceBody == null || ContractSystem.Instance == null)
            {
                RejectFarWatch(TestCommandFarWatch.NoOrbitContractReason,
                    "orbit=" + (o != null) + " contractSystem=" + (ContractSystem.Instance != null));
                return;
            }
            if (!TestCommandFarWatch.IsOrbitContractShape(o.eccentricity, o.semiMajorAxis))
            {
                RejectFarWatch(TestCommandFarWatch.OrbitNotBoundReason, string.Format(CultureInfo.InvariantCulture,
                    "ecc={0:F4} sma={1:F0}", o.eccentricity, o.semiMajorAxis));
                return;
            }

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
                RejectFarWatch(TestCommandFarWatch.NoOrbitContractReason, "load threw " + ex.GetType().Name + ": " + ex.Message);
                return;
            }
            if (c == null)
            {
                RejectFarWatch(TestCommandFarWatch.NoOrbitContractReason, "load returned null");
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
                RejectFarWatch(TestCommandFarWatch.NoOrbitContractReason, "accept threw " + ex.GetType().Name + ": " + ex.Message);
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
                "farwatch orbitcontract created contract={0} type=SatelliteContract body={1} sma={2:F0} ecc={3:F4} inc={4:F3} state={5} accepted={6} renderer={7} atOrbit={8} droneSit={9}",
                c.ContractGuid, o.referenceBody.bodyName, o.semiMajorAxis, o.eccentricity, o.inclination,
                c.ContractState, accepted, renderer, atOrbit, drone.situation));
            if (!accepted)
            {
                RejectFarWatch(TestCommandFarWatch.NoOrbitContractReason, "state=" + c.ContractState);
                return;
            }
            List<KeyValuePair<string, string>> payload = BuildFarWatchPayload(fw);
            payload.Add(new KeyValuePair<string, string>("contract", c.ContractGuid.ToString()));
            payload.Add(new KeyValuePair<string, string>("atOrbit", atOrbit ? "true" : "false"));
            SetExecResult("OK", payload, null);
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
