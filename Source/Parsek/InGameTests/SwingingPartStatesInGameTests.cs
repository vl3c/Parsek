using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// A standing ship whose lamp and engine glow change at every physics step of 1000x, the way
    /// SystemHeat's coolant loop makes its radiators swing. Both are stock modules driven through
    /// their own controls, so the recorder reads them as it reads any ship (todo
    /// WARP-FLICKER-FLOODS-RECORDING, which needs the mod to happen by itself).
    /// </summary>
    public class SwingingPartStatesInGameTests
    {
        private const int WarpIndex = 5; // 1000x: a physics step is 20 s
        private const float WarpRate = 1000f;
        private const int SwingSteps = 200;
        /// <summary>Eight returns take about ten events; then one for the hold and one for the end.</summary>
        private const int MostEventsPerPart = 20;
        private const int MostPoints = 60;
        private const double DatedWithinSeconds = 60.0;
        private const float WarpWaitSeconds = 20f;
        private const float WarpAskSeconds = 0.5f;
        /// <summary>The recorder lets go after 500 quiet polls, 10 s at 1x.</summary>
        private const float SettleWaitSeconds = 30f;
        /// <summary>An offset that puts stock's glow at its top whatever the part's temperature is.</summary>
        private const double GlowingOffset = 1e6;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        [InGameTest(Category = "SwingingPartStates", Scene = GameScenes.FLIGHT, RunLast = true,
            AllowBatchExecution = false,
            RestoreBatchFlightBaselineAfterExecution = true,
            BatchSkipReason = "Isolated-run only - this test records the flown ship and warps the clock by more than an hour.",
            Description = "A lamp and a glow that change at every step of 1000x are recorded with a few events and end in their last state (todo WARP-FLICKER-FLOODS-RECORDING)")]
        public IEnumerator PartsThatSwingAtEveryWarpStep_AreHeld()
        {
            ParsekFlight flight = ParsekFlight.Instance;
            Vessel ship = FlightGlobals.ActiveVessel;
            ModuleLight lamp = null;
            ModuleAnimateHeat glow = null;
            if (ship != null) FindParts(ship, out lamp, out glow);
            if (flight == null || ship == null || !ship.LandedOrSplashed || flight.IsRecording || lamp == null || glow == null)
            {
                InGameAssert.Skip("needs a flown ship that stands on the ground, is not being recorded, and has a lamp and a stock heat glow");
                yield break;
            }

            double restOffset = glow.lerpOffset;
            bool lampWasOn = lamp.isOn;
            bool infiniteElectricity = CheatOptions.InfiniteElectricity;
            try
            {
                CheatOptions.InfiniteElectricity = true;
                lamp.LightsOff();
                flight.StartRecording();
                InGameAssert.IsTrue(flight.IsRecording, "the recording did not start");
                yield return new WaitForSeconds(0.5f);
                FlightRecorder recorder = flight.ActiveRecorderForSerialization;

                // Stock keeps 1x just after a load and forgets the refused rate: ask again.
                Func<bool> warping = () => TimeWarp.CurrentRateIndex == WarpIndex && ship.packed
                    && TimeWarp.CurrentRate >= WarpRate * 0.99f;
                float since = Time.realtimeSinceStartup;
                float asked = float.NegativeInfinity;
                while (!warping() && Time.realtimeSinceStartup - since < WarpWaitSeconds)
                {
                    if (TimeWarp.CurrentRateIndex != WarpIndex && Time.realtimeSinceStartup - asked > WarpAskSeconds)
                    {
                        asked = Time.realtimeSinceStartup;
                        TimeWarp.SetRate(WarpIndex, true, false);
                    }
                    yield return new WaitForFixedUpdate();
                }
                InGameAssert.IsTrue(warping(), string.Format(IC, "the ship did not go to 1000x: rate={0} packed={1} gee={2:F3}",
                    TimeWarp.CurrentRate, ship.packed, ship.geeForce));

                int eventsBefore = recorder.PartEvents.Count;
                int pointsBefore = recorder.Recording.Count;
                double from = Planetarium.GetUniversalTime();
                for (int step = 0; step < SwingSteps; step++)
                {
                    Swing(lamp, glow, restOffset, on: step % 2 == 0);
                    yield return new WaitForFixedUpdate();
                }
                InGameAssert.IsTrue(warping(), "the warp ended while the parts were swinging");
                // The last change, and the state both end in.
                Swing(lamp, glow, restOffset, on: true);
                yield return new WaitForFixedUpdate();
                Swing(lamp, glow, restOffset, on: false);
                double endedAt = Planetarium.GetUniversalTime();
                yield return new WaitForFixedUpdate();
                yield return new WaitForFixedUpdate();
                int points = recorder.Recording.Count - pointsBefore;
                TimeWarp.SetRate(0, true, false);

                int glowIndex = glow.part.Modules.IndexOf(glow);
                List<PartEvent> ofLamp = null, ofGlow = null;
                since = Time.realtimeSinceStartup;
                do
                {
                    yield return new WaitForFixedUpdate();
                    ofLamp = EventsOf(recorder, eventsBefore, lamp.part, 0, PartEventType.LightOn, PartEventType.LightOff);
                    ofGlow = EventsOf(recorder, eventsBefore, glow.part, glowIndex, PartEventType.ThermalAnimationHot,
                        PartEventType.ThermalAnimationMedium, PartEventType.ThermalAnimationCold);
                }
                while (!(EndsIn(ofLamp, PartEventType.LightOff, endedAt) && EndsIn(ofGlow, PartEventType.ThermalAnimationCold, endedAt))
                    && Time.realtimeSinceStartup - since < SettleWaitSeconds);

                ParsekLog.Info("TestRunner", string.Format(IC,
                    "SwingingPartStates: steps={0} overS={1:F0} lampEvents={2} glowEvents={3} points={4} endedAt={5:F2} lamp=[{6}] glow=[{7}]",
                    SwingSteps, endedAt - from, ofLamp.Count, ofGlow.Count, points, endedAt, Describe(ofLamp), Describe(ofGlow)));

                // Fewer than a hold takes would mean that the recorder never saw the parts swing.
                InGameAssert.IsTrue(ofLamp.Count >= PartStateFlickerGate.ReturnsToHold && ofLamp.Count <= MostEventsPerPart,
                    "lamp events: " + ofLamp.Count.ToString(IC));
                InGameAssert.IsTrue(ofGlow.Count >= PartStateFlickerGate.ReturnsToHold && ofGlow.Count <= MostEventsPerPart,
                    "glow events: " + ofGlow.Count.ToString(IC));
                InGameAssert.IsTrue(ofGlow.Exists(e => e.eventType == PartEventType.ThermalAnimationMedium),
                    "the swinging glow does not stand at its middle level");
                InGameAssert.IsTrue(EndsIn(ofLamp, PartEventType.LightOff, endedAt), "the lamp's recording does not end switched off at the last change");
                InGameAssert.IsTrue(EndsIn(ofGlow, PartEventType.ThermalAnimationCold, endedAt), "the glow's recording does not end cold at the last change");
                InGameAssert.IsTrue(points <= MostPoints, "points for a ship that only stands: " + points.ToString(IC));
            }
            finally
            {
                TimeWarp.SetRate(0, true, false);
                CheatOptions.InfiniteElectricity = infiniteElectricity;
                if (glow != null) glow.lerpOffset = restOffset;
                if (lamp != null)
                {
                    if (lampWasOn) lamp.LightsOn(); else lamp.LightsOff();
                }
                if (ParsekFlight.Instance != null && ParsekFlight.Instance.IsRecording)
                    ParsekFlight.Instance.StopRecording();
            }
        }

        private static void FindParts(Vessel ship, out ModuleLight lamp, out ModuleAnimateHeat glow)
        {
            lamp = null;
            glow = null;
            for (int i = 0; i < ship.parts.Count; i++)
            {
                if (lamp == null) lamp = ship.parts[i].FindModuleImplementing<ModuleLight>();
                if (glow == null) glow = ship.parts[i].FindModuleImplementing<ModuleAnimateHeat>();
            }
        }

        /// <summary>Stock works its glow out of the part's temperature in every Update; the offset
        /// is that sum's own setting. The scalar is set too, for two physics steps in one frame.</summary>
        private static void Swing(ModuleLight lamp, ModuleAnimateHeat glow, double restOffset, bool on)
        {
            if (on) lamp.LightsOn(); else lamp.LightsOff();
            glow.lerpOffset = on ? GlowingOffset : restOffset;
            glow.SetScalar(on ? 1f : 0f);
        }

        private static List<PartEvent> EventsOf(
            FlightRecorder recorder, int from, Part part, int moduleIndex, params PartEventType[] types)
        {
            var found = new List<PartEvent>();
            for (int i = from; i < recorder.PartEvents.Count; i++)
            {
                PartEvent e = recorder.PartEvents[i];
                if (e.partPersistentId == part.persistentId && e.moduleIndex == moduleIndex
                    && Array.IndexOf(types, e.eventType) >= 0)
                    found.Add(e);
            }
            return found;
        }

        private static bool EndsIn(List<PartEvent> events, PartEventType type, double ut)
            => events.Count > 0 && events[events.Count - 1].eventType == type
                && Math.Abs(events[events.Count - 1].ut - ut) <= DatedWithinSeconds;

        private static string Describe(List<PartEvent> events)
        {
            var text = new List<string>();
            foreach (PartEvent e in events) text.Add(e.eventType + "@" + e.ut.ToString("F0", IC));
            return string.Join(",", text.ToArray());
        }
    }
}
