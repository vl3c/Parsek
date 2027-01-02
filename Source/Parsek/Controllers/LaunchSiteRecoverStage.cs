using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using HarmonyLib;
using KSP.UI.Screens;
using Parsek.Patches;
using InTheWay = Parsek.LaunchSiteRecoverPrompt.InTheWay;
using Ship = Parsek.LaunchSiteRecoverPrompt.Ship;

namespace Parsek
{
    /// <summary>
    /// The running game behind <see cref="LaunchSiteRecoverPrompt"/>: the ships on the launch sites, what
    /// stands in front of the question, and stock's own Recover and Fly. One per Space Center visit, begun and
    /// ended with the scene; <c>ParsekKSC.Update</c> ticks the question.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.SpaceCentre, false)]
    public sealed class LaunchSiteRecoverStage : UnityEngine.MonoBehaviour, LaunchSiteRecoverPrompt.IStage
    {
        private const string Tag = LaunchSiteRecoverPrompt.Tag;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private LaunchSiteRecoverPrompt visit;

        private void Start()
        {
            if (!ParsekGameModeGate.CheckInert("LaunchSiteRecoverStage.Start"))
                visit = LaunchSiteRecoverPrompt.Begin(this);
        }

        private void OnDestroy() => visit?.End();

        /// <summary>
        /// The ships of <paramref name="rows"/> to ask about: real, on the ground of the home world
        /// (<c>Vessel.IsRecoverable</c>), on a launch site by <paramref name="siteOf"/>, of the kind that is asked
        /// about (<see cref="LaunchSiteGround.AsksAbout"/>). Pure.
        /// </summary>
        internal static List<Ship> SelectShips(
            IList<LaunchSiteUnnamedVessels.Row> rows, Func<LaunchSiteUnnamedVessels.Row, LaunchSiteZoneHit> siteOf,
            IList<string> homeSites)
        {
            var ships = new List<Ship>();
            for (int i = 0; rows != null && i < rows.Count; i++)
            {
                LaunchSiteUnnamedVessels.Row v = rows[i];
                if (v.Pid == 0u || !v.OnSurface || !v.BodyIsHome || v.IsGhost)
                    continue;
                LaunchSiteZoneHit site = siteOf(v);
                if (LaunchSiteGround.AsksAbout(v.Type, v.Prelaunch, v.LandedAt, site, homeSites))
                    ships.Add(new Ship { Pid = v.Pid, Name = v.Name, Site = site });
            }
            return ships;
        }

        bool LaunchSiteRecoverPrompt.IStage.DialogOpen => LaunchSiteRecoverDialog.IsOpen;

        string LaunchSiteRecoverPrompt.IStage.Show(Ship ship, Action onRecover, Action onFly)
        {
            string text = LaunchSiteRecoverDialog.BuildMessage(ship.Name, ship.Site);
            if (TimeWarp.CurrentRateIndex > 0)
                TimeWarp.SetRate(0, true);
            LaunchSiteRecoverDialog.Show(text, onRecover, onFly);
            return text;
        }

        void LaunchSiteRecoverPrompt.IStage.ForgetDialog() => LaunchSiteRecoverDialog.Forget();
        void LaunchSiteRecoverPrompt.IStage.CloseDialog() => LaunchSiteRecoverDialog.Close();
        void LaunchSiteRecoverPrompt.IStage.DropWarpRequest() => WarpToTimeRequest.ClearDeferredKscWarp();

        List<Ship> LaunchSiteRecoverPrompt.IStage.ReadShips()
        {
            FlightState state = HighLogic.CurrentGame?.flightState;
            if (state?.protoVessels == null)
                return new List<Ship>();
            List<Ship> ships = SelectShips(LaunchSiteUnnamedVessels.ReadRows(state), v => LaunchSiteGround.At(
                v.LandedAt ?? string.Empty, v.BodyName, v.BodyIsHome, v.Latitude, v.Longitude, v.BodyRadius),
                LaunchSiteRegistry.HomeSiteNames());
            if (ships.Count == 0)
                return ships;

            // A ship a later saved flight still needs is not recovered (GC-9), so it is not asked about.
            List<ProtoVessel> protos = state.protoVessels.FindAll(
                pv => pv != null && ships.Exists(s => s.Pid == pv.persistentId));
            List<ClaimedVesselDisposalGate.HeldVessel> held =
                ClaimedVesselDisposalGate.FindHeldLive(protos, "launch-site-question");
            if (held.Count > 0)
                ParsekLog.VerboseRateLimited(Tag, "held", string.Format(IC,
                    "Ships on a launch site a later flight still needs, not asked about: {0}", held.Count), 60.0);
            return ships.FindAll(s => !held.Exists(h => h.Pid == s.Pid));
        }

        InTheWay LaunchSiteRecoverPrompt.IStage.ReadInTheWay(bool buildingScreenOpen, int frames)
        {
            ParsekScenario scenario = ParsekScenario.Instance;
            return new InTheWay
            {
                ReFlyOrMergeJournal = !ReferenceEquals(scenario, null)
                    && (scenario.ActiveReFlySessionMarker != null || scenario.ActiveMergeJournal != null),
                Rewatch = RewatchSession.IsActive,
                OtherDialog = ParsekScenario.MergeDialogPending || ParsekDialogGate.IsParsekDialogOpen(),
                RecoverySummary = UnityEngine.Object.FindObjectOfType<MissionRecoveryDialog>() != null,
                BuildingScreen = buildingScreenOpen,
                NoMarkers = KSCVesselMarkers.fetch == null && frames < LaunchSiteRecoverPrompt.MarkerHostFrames,
            };
        }

        bool LaunchSiteRecoverPrompt.IStage.StandsInTheWorld(uint pid)
        {
            List<ProtoVessel> world = HighLogic.CurrentGame?.flightState?.protoVessels;
            return world != null && world.Exists(pv => pv != null && pv.persistentId == pid);
        }

        string LaunchSiteRecoverPrompt.IStage.PressMarker(uint pid, string handler)
        {
            KSCVesselMarkers markers = KSCVesselMarkers.fetch;
            MethodInfo method = AccessTools.Method(typeof(KSCVesselMarkers), handler, new[] { typeof(Vessel) });
            Vessel ship = FlightRecorder.FindVesselByPid(pid);
            if (markers == null || method == null || ship == null)
                return string.Format(IC, "markers={0} handler={1} vessel={2}",
                    markers != null, method != null, ship != null);
            method.Invoke(markers, new object[] { ship });
            return null;
        }
    }
}
