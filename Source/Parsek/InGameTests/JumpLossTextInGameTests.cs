using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;
using KSP.UI.Screens;
using KSP.UI.Screens.Mapview;
using Parsek.Patches;
using TMPro;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Live checks that a jump made without a question names the ships it will lose, on the control
    /// that makes it (flight recorder design 14.6, todo DESIGN-REVIEW-2026-12-23). A real unloaded
    /// probe falls onto the Mun within half a minute; the text must name it, and the jump, made
    /// right after through the player's own entry, must lose that very ship.
    /// <list type="bullet">
    /// <item><c>JumpLossSpawnControl</c> (lane H89, <c>gloops-airshow</c> + <c>spawn-control-target</c>):
    /// the hover of Real Spawn Control's Warp, also with an alarm that ends the jump before the impact.</item>
    /// <item><c>JumpLossTrackingStation</c> (lane H90, <c>eva2-lko-crewed</c> + <c>leaves-departure</c>):
    /// the popup above Warp to Spawn, and that its text fits at the lane's UI Scale.</item>
    /// </list>
    /// The pointer is not moved: that the two buttons ask for the text while hovered is source-gated
    /// (<c>TimeJumpOtherShipPathTests</c>).
    /// </summary>
    public class JumpLossTextInGameTests
    {
        private const string Tag = "JumpLossTest";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private const string LandedTargetName = "Spawn Control Target";
        private const string StationTargetId = "ldp-target-rec";
        private const float CandidateWaitSeconds = 20f;
        private const float PopupWaitSeconds = 5f;

        /// <summary>45 km over the Mun and falling at 1500 m/s: on the ground after 25 to 31 s,
        /// whatever the terrain (0 to 7.1 km).</summary>
        internal const double FallStartAltitude = 45000.0;
        internal const double FallSpeed = 1500.0;
        internal const double FallSideSpeed = 150.0;
        private const double LatestImpactSeconds = 31.0;

        [InGameTest(Category = "JumpLossSpawnControl", Scene = GameScenes.FLIGHT,
            Description = "The Warp hover of Real Spawn Control names a probe that hits the Mun before the jump ends, says nothing of it when an alarm ends the jump first, and the Warp then loses that probe")]
        public IEnumerator SpawnControlWarp_NamesTheShipItLoses()
        {
            ParsekFlight flight = ParsekFlight.Instance;
            CelestialBody mun = FlightGlobals.GetBodyByName("Mun");
            NearbySpawnCandidate cand = default(NearbySpawnCandidate);
            bool found = false;
            float deadline = Time.realtimeSinceStartup + CandidateWaitSeconds;
            while (flight != null && !found && Time.realtimeSinceStartup < deadline)
            {
                foreach (NearbySpawnCandidate c in flight.NearbySpawnCandidates)
                {
                    if (c.vesselName != LandedTargetName)
                        continue;
                    cand = c;
                    found = true;
                }
                yield return null;
            }
            if (!found || mun == null || !OtherShipsClockJumpInGameTests.ProbePartExists())
            {
                InGameAssert.Skip("needs the stock Mun and a nearby replay of '" + LandedTargetName + "' (preset spawn-control-target)");
                yield break;
            }

            double t0 = Planetarium.GetUniversalTime();
            InGameAssert.IsTrue(t0 + LatestImpactSeconds + 5.0 < cand.endUT, string.Format(IC,
                "the lane reached the cell too late: ut={0:F1} end={1:F1}", t0, cand.endUT));
            ProtoVessel probe = OtherShipsClockJumpInGameTests.AddProbe("loss hover", FallOntoTheMun(mun));
            var alarms = new List<AlarmTypeBase>();
            try
            {
                yield return new WaitForSecondsRealtime(0.5f);
                InGameAssert.IsFalse(OtherShipsClockJumpInGameTests.IsGone(probe), "the probe must exist before the jump");

                AlarmTypeBase alarm = JumpAlarmInGameTests.AddAlarm(alarms, "before the impact",
                    Planetarium.GetUniversalTime() + 10.0, AlarmActions.WarpEnum.KillWarp);
                string hoverToAlarm = ReadWarpHover(flight, cand.recordingId, out double endAtAlarm);
                JumpAlarmInGameTests.RemoveAlarms(alarms);
                string hover = ReadWarpHover(flight, cand.recordingId, out double end);

                double from = Planetarium.GetUniversalTime();
                flight.WarpToRecordingEnd(cand.recordingIndex);
                // Read before the next fixed update, so stock's own check cannot stand in.
                bool gone = OtherShipsClockJumpInGameTests.IsGone(probe);
                double landed = Planetarium.GetUniversalTime();
                ParsekLog.Info(Tag, string.Format(IC,
                    "cell=spawn-control from={0:F1} endAtAlarm={1:F1} end={2:F1} landed={3:F1} gone={4} hoverToAlarm='{5}' hover='{6}'",
                    from, endAtAlarm, end, landed, gone, hoverToAlarm, hover));

                InGameAssert.IsTrue(Math.Abs(endAtAlarm - (alarm.ut - JumpAlarmStop.LeadSeconds)) < 0.5,
                    "with an alarm on the way the hover must ask about the way up to it");
                InGameAssert.IsFalse(hoverToAlarm.Contains("Lost on the way"),
                    "the alarm ends the jump before the impact, so nothing is lost: " + hoverToAlarm);
                InGameAssert.IsTrue(hover.EndsWith("Lost on the way: ClockJump loss hover (hits Mun)."),
                    "the hover must name the probe: " + hover);
                InGameAssert.IsTrue(Math.Abs(landed - end) < 0.5, "the Warp must end where the hover said");
                InGameAssert.IsTrue(gone, "the Warp must lose the ship its hover named");
            }
            finally
            {
                JumpAlarmInGameTests.RemoveAlarms(alarms);
                OtherShipsClockJumpInGameTests.RemoveProbe(probe);
            }
        }

        [InGameTest(Category = "JumpLossTrackingStation", Scene = GameScenes.TRACKSTATION,
            Description = "The popup of a selected replay names a probe that hits the Mun before the spawn, its text fits the popup, and Warp to Spawn then loses that probe")]
        public IEnumerator WarpToSpawnPopup_NamesTheShipItLoses()
        {
            var host = UnityEngine.Object.FindObjectOfType<ParsekTrackingStation>();
            var tracking = UnityEngine.Object.FindObjectOfType<SpaceTracking>();
            CelestialBody mun = FlightGlobals.GetBodyByName("Mun");
            if (host == null || tracking == null || mun == null || !OtherShipsClockJumpInGameTests.ProbePartExists()
                || !GhostMapPresence.TryGetCommittedRecordingById(StationTargetId, out int index, out Recording rec))
            {
                InGameAssert.Skip("needs the stock Mun and the recording " + StationTargetId + " (preset leaves-departure)");
                yield break;
            }
            Vessel ghost = null;
            float deadline = Time.realtimeSinceStartup + CandidateWaitSeconds;
            while (ghost == null && Time.realtimeSinceStartup < deadline)
            {
                uint ghostPid = GhostMapPresence.GetGhostVesselPidForRecording(index);
                if (ghostPid != 0)
                    ghost = FlightGlobals.Vessels.Find(v => v != null && v.persistentId == ghostPid);
                yield return null;
            }
            InGameAssert.IsNotNull(ghost, "the running replay must have a Tracking Station ghost");
            InGameAssert.IsTrue(Planetarium.GetUniversalTime() + LatestImpactSeconds + 5.0 < rec.EndUT,
                "the replay ends before the probe can hit the Mun");

            ProtoVessel probe = OtherShipsClockJumpInGameTests.AddProbe("loss popup", FallOntoTheMun(mun));
            try
            {
                yield return new WaitForSecondsRealtime(0.5f);
                InGameAssert.IsFalse(OtherShipsClockJumpInGameTests.IsGone(probe), "the probe must exist before the jump");
                AccessTools.Method(typeof(SpaceTracking), "onVesselIconClick").Invoke(tracking, new object[] { ghost });
                deadline = Time.realtimeSinceStartup + PopupWaitSeconds;
                while (!host.IsGhostPopupOpenForGhost(ghost.persistentId) && Time.realtimeSinceStartup < deadline)
                    yield return null;
                InGameAssert.IsTrue(host.IsGhostPopupOpenForGhost(ghost.persistentId), "a click must open the replay's popup");
                // The texts get their size on the canvas pass at the end of the frame.
                yield return null;
                yield return null;

                PopupDialog popup = ((GhostMarkerPopup)AccessTools.Field(typeof(ParsekTrackingStation), "ghostPopup")
                    .GetValue(host)).Dialog;
                InGameAssert.IsNotNull(popup, "the popup closed by itself");
                var popupRect = popup.GetComponent<RectTransform>();
                TMP_Text message = Array.Find(popup.GetComponentsInChildren<TMP_Text>(),
                    t => t.text != null && t.text.Contains("End state:"));
                InGameAssert.IsNotNull(message, "the popup shows no text");
                string text = message.text;
                Vector2 popupSize = popupRect.rect.size;
                Vector2 textSize = message.rectTransform.rect.size;
                float neededHeight = message.GetPreferredValues(text, textSize.x, 0f).y;
                Vector2 canvasSize = MapViewCanvasUtil.MapViewCanvasRect.rect.size;

                PressWarpToSpawn(host);
                // Read before the next fixed update, so stock's own check cannot stand in.
                bool gone = OtherShipsClockJumpInGameTests.IsGone(probe);
                double landed = Planetarium.GetUniversalTime();
                ParsekLog.Info(Tag, string.Format(IC,
                    "cell=tracking-station uiScale={0:F2} popup={1:F0}x{2:F0} text={3:F0}x{4:F0} neededHeight={5:F0} canvas={6:F0}x{7:F0} "
                    + "landed={8:F1} end={9:F1} gone={10} text='{11}'",
                    GameSettings.UI_SCALE, popupSize.x, popupSize.y, textSize.x, textSize.y, neededHeight,
                    canvasSize.x, canvasSize.y, landed, rec.EndUT, gone, text.Replace("\n", " | ")));

                InGameAssert.IsTrue(text.EndsWith("\nLost on the way: ClockJump loss popup (hits Mun)"),
                    "the popup must name the probe on its last line: " + text);
                InGameAssert.IsTrue(neededHeight <= textSize.y + 1f, "the popup cuts its text off");
                InGameAssert.IsTrue(textSize.x <= popupSize.x && textSize.y <= popupSize.y, "the text is larger than its popup");
                InGameAssert.IsTrue(popupSize.x <= canvasSize.x && popupSize.y <= canvasSize.y, "the popup is larger than the screen");
                InGameAssert.IsTrue(Math.Abs(landed - rec.EndUT) < 0.5, "the press must reach the spawn");
                InGameAssert.IsTrue(gone, "Warp to Spawn must lose the ship its popup named");
            }
            finally
            {
                OtherShipsClockJumpInGameTests.RemoveProbe(probe);
            }
        }

        private static void PressWarpToSpawn(ParsekTrackingStation host)
        {
            AccessTools.Method(typeof(ParsekTrackingStation), "MaterializeSelectedGhost").Invoke(host,
                new object[] { GhostTrackingStationSelection.SelectedGhost, Planetarium.GetUniversalTime() });
        }

        /// <summary>The hover the row's Warp button shows, made the way the window makes it.</summary>
        private static string ReadWarpHover(ParsekFlight flight, string recordingId, out double endUT)
        {
            double now = Planetarium.GetUniversalTime();
            InGameAssert.IsTrue(SpawnControlUI.TryFindRowForRecordingForTesting(flight, recordingId, now,
                out NearbySpawnCandidate cand, out SpawnCandidateRowPresentation row, out _), "the row is gone");
            InGameAssert.IsTrue(row.WarpButtonEnabled, "the Warp must be live: " + row.WarpButtonDisabledReason);
            endUT = ParsekFlightSpawnHost.SpawnWarpEndUT(cand, now);
            return SpawnControlPresentation.WarpHoverWithLosses(row, TimeJumpManager.LossHoverBeforeJump(endUT));
        }

        private static Orbit FallOntoTheMun(CelestialBody mun)
        {
            var orbit = new Orbit();
            orbit.UpdateFromStateVectors(new Vector3d(mun.Radius + FallStartAltitude, 0.0, 0.0),
                new Vector3d(-FallSpeed, FallSideSpeed, 0.0), mun, Planetarium.GetUniversalTime());
            return orbit;
        }
    }
}
