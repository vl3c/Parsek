using System;
using System.Collections.Generic;
using Parsek.Reaim;
using Xunit;

namespace Parsek.Tests
{
    // The landing turn's gate for an arrival that brakes in the air and stays in orbit (todo
    // REAIM-AEROCAPTURE-ARRIVAL-JUMP).
    public partial class LandingTurnTests
    {
        private static TrackSection Env(SegmentEnvironment env, string body, double start, double end)
        {
            TrackSection s = Frames(ReferenceFrame.Absolute, body, start, end);
            s.environment = env;
            return s;
        }

        // A direct arrival at Duna with the pass from 1500 to 1600 and the captured orbit after it, in one
        // recording or cut at the pass.
        private static Line AirCapture(bool cut)
        {
            var tm = new Recording { RecordingId = "tm", RecordedVesselGuid = "g1" };
            tm.OrbitSegments.Add(Seg("Sun", 0.0, Arr));
            tm.OrbitSegments.Add(Seg("Duna", Arr, 1500.0));
            Recording after = cut ? new Recording { RecordingId = "pass", RecordedVesselGuid = "g1" } : tm;
            after.TrackSections.Add(Env(SegmentEnvironment.Atmospheric, "Duna", 1500.0, 1600.0));
            after.OrbitSegments.Add(Seg("Duna", 1600.0, 2000.0));
            after.TerminalStateValue = TerminalState.Orbiting;
            after.TerminalOrbitBody = "Duna";
            return new Line { Tm = tm, Descent = after };
        }

        private static string DecideAir(Line line, Action<Recording> edit = null, Mutate also = null)
        {
            edit?.Invoke(line.Descent);
            var members = new List<Recording> { line.Tm };
            if (!ReferenceEquals(line.Tm, line.Descent)) members.Add(line.Descent);
            var i = Inputs(line, members);
            if (members.Count > 1) i.TurnedLinePieces = new[] { line.Descent };
            also?.Invoke(ref i);
            return Decide(i);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AirCapture_IsTurnedAsALanding_AndOnlyThatShape(bool cut)
        {
            Assert.Null(DecideAir(AirCapture(cut)));
            // Stock names an orbit that still dips into the air sub-orbital.
            Assert.Null(DecideAir(AirCapture(cut), r => r.TerminalStateValue = TerminalState.SubOrbital));

            // It never came back out, burned up, docked there, or left Duna again: not this arrival.
            Assert.Equal(OrbitArrivalTurn.ReasonNotLanding, DecideAir(AirCapture(cut),
                r => r.OrbitSegments.RemoveAt(r.OrbitSegments.Count - 1)));
            foreach (TerminalState end in new[] { TerminalState.Destroyed, TerminalState.Docked })
                Assert.Equal(OrbitArrivalTurn.ReasonNotLanding, DecideAir(AirCapture(cut), r => r.TerminalStateValue = end));
            Assert.Equal(OrbitArrivalTurn.ReasonNotLanding, DecideAir(AirCapture(cut), r => r.TerminalOrbitBody = "Sun"));
            // Stood on the ground and lifted off again: straight out of the pass, and after an orbit in
            // between (pass, orbit, land, lift off, orbit), which is an air pass back to space all the same.
            Assert.Equal(OrbitArrivalTurn.ReasonNotLanding, DecideAir(AirCapture(cut),
                r => r.TrackSections.Add(Env(SegmentEnvironment.SurfaceStationary, "Duna", 1550.0, 1560.0))));
            Line again = AirCapture(cut);
            again.Descent.TrackSections.Add(Env(SegmentEnvironment.Atmospheric, "Duna", 2000.0, 2100.0));
            again.Descent.TrackSections.Add(Env(SegmentEnvironment.SurfaceStationary, "Duna", 2100.0, 2200.0));
            again.Descent.TrackSections.Add(Env(SegmentEnvironment.Atmospheric, "Duna", 2200.0, 2300.0));
            again.Descent.OrbitSegments.Add(Seg("Duna", 2300.0, 2600.0));
            Assert.True(OrbitArrivalTurn.TryFindAirPassBackToSpace(again.Tm,
                ReferenceEquals(again.Tm, again.Descent) ? null : new[] { again.Descent }, "Duna", Arr, out double touch));
            Assert.Equal(1500.0, touch);
            Assert.Equal(OrbitArrivalTurn.ReasonNotLanding, DecideAir(again));
            // A capture with no air at all is the orbit turn's.
            Assert.Equal(OrbitArrivalTurn.ReasonNotLanding, DecideAir(AirCapture(cut), r => r.TrackSections.Clear()));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AirCapture_KeepsTheLandingsOtherReasons(bool cut)
        {
            // A cut before the arrival (the launch side) moves nothing at Duna; any cut there does, before the
            // pass too: the capture burn in front of it is recorded over the ground.
            Assert.Null(DecideAir(AirCapture(cut), also: (ref OrbitArrivalTurn.LandingEligibilityInputs x) => x.LoiterCutEndUTs = new[] { 900.0, Arr }));
            foreach (double end in new[] { Arr + 100.0, 1500.0, 1700.0 })
                Assert.Equal(OrbitArrivalTurn.ReasonCutAtTarget, DecideAir(AirCapture(cut),
                    also: (ref OrbitArrivalTurn.LandingEligibilityInputs x) => x.LoiterCutEndUTs = new[] { 900.0, end }));
            // The landing after such a pass keeps the answer it had.
            Assert.Null(DecideAir(AirCapture(cut), r =>
            {
                r.TrackSections.Add(Env(SegmentEnvironment.SurfaceStationary, "Duna", 2000.0, 2010.0));
                r.Points.Add(Pt("Duna", 2010.0, 0.0));
                r.TerminalStateValue = TerminalState.Landed;
            }, (ref OrbitArrivalTurn.LandingEligibilityInputs x) => x.LoiterCutEndUTs = new[] { 1700.0 }));
            // A pass of Ike turns, but in a run on the timing of 1.0.6; a clock without the rotation hold never does.
            foreach (bool turns in new[] { false, true })
                Assert.Equal(turns ? null : OrbitArrivalTurn.ReasonMoonPass, DecideAir(AirCapture(cut),
                    r => r.OrbitSegments.Insert(r.OrbitSegments.Count - 1, Seg("Ike", 1700.0, 1800.0)),
                    (ref OrbitArrivalTurn.LandingEligibilityInputs x) => x.TurnsPastMoons = turns));
            Assert.Equal(OrbitArrivalTurn.ReasonNoRotationHold, DecideAir(AirCapture(cut),
                also: (ref OrbitArrivalTurn.LandingEligibilityInputs x) => x.HoldApplied = false));
        }
    }
}
