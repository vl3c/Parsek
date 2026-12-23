using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Parsek.Reaim;

namespace Parsek.InGameTests
{
    // The live check of a looped landing after a park around the Sun that no descent trigger times (todo
    // REAIM-PARKING-APPROACH-GAPS): the resolver's own windows on the live Kerbin and Duna, over the
    // conics of the duna-park-recorded flight up to its descent. No committed flight has the shape (it
    // needs a landing with no parking revolution at Duna), so no lane can show the ghost itself; the
    // builder's half, which units take the recorded flight time, is held by ParkingApproachGapTests.
    //
    // WHAT IT ASSERTS, per window: the transfer is solved for the recorded flight time, ends at Duna
    // where Duna is at that live time, the approach starts where the transfer ends and runs up to the
    // descent. The same windows without the rule are the control: their approach ends weeks early.
    //
    // ONE SUMMARY LINE (Info, tag ReaimE2E):
    //   parking approach Kerbin->Duna: windows=5 onRecordedTime=5 worstMissM=.. worstSeamS=.. worstEarlyS=.. controlEarlyS=.. | per window
    public class ParkingApproachInGameTest
    {
        internal const int Windows = 5;
        private const double SpanStartUT = 2547277477.4306364;
        private const double SoiExitUT = 2547568544.056056;
        private const double DepartureUT = 2561070900.0315204;
        private const double ArrivalUT = 2570454935.6223264;
        private const double TofSeconds = 9384035.5908060074;
        private const double DescentUT = 2570542380.9910212;
        private const double SpanEndUT = 2570562894.315805;
        // When the loop is switched on: the fixture save's own time.
        private const double SwitchOnUT = 5336112610.65;

        private static OrbitSegment Leg(string body, double start, double end, double inc, double ecc, double sma,
            double lan, double argPe, double mEp, double epoch) => new OrbitSegment
        {
            bodyName = body, startUT = start, endUT = end, inclination = inc, eccentricity = ecc, semiMajorAxis = sma,
            longitudeOfAscendingNode = lan, argumentOfPeriapsis = argPe, meanAnomalyAtEpoch = mEp, epoch = epoch,
        };

        private static List<OrbitSegment> RecordedLegs(string sun) => new List<OrbitSegment>
        {
            Leg("Kerbin", SpanStartUT, SoiExitUT, 0.26295792418111535, 0.9757667221570635, 55427165.824687779,
                286.1363196605937, 87.3039222077917, 6.2799606002388391, 2547281458.626411),
            Leg(sun, SoiExitUT, DepartureUT, 0.0042543080947942749, 0.03269341533672783, 14072049898.090006,
                267.20871394016706, 192.23821796009969, 2.5806354396155951, 2560985293.2372909),
            Leg(sun, DepartureUT, ArrivalUT, 0.03037185758849122, 0.19216439941206281, 17908765008.460636,
                254.31122607545109, 352.45645662536896, 0.063535783423535733, 2561070900.0315204),
            Leg("Duna", ArrivalUT, 2570492255.33601, 4.0000350155252571, 3.602523460035747, -188090.81750930357,
                335.12871541273518, 279.46399597075458, -250.79975327941244, 2570454935.2334003),
            Leg("Duna", 2570492255.33601, DescentUT, 3.9793293237675051, 0.042042006857795189, 495883.11216322635,
                336.56810631135545, 205.20651460850269, 1.3016400395207084, 2570492255.33601),
        };

        internal struct Measured
        {
            public int Resolved, OnRecordedTime;
            public double WorstMissMeters, WorstSeamSeconds, WorstEarlySeconds, LeastEarlySeconds;
            public string Detail;
        }

        internal static Measured MeasureWindows(CelestialBody kerbin, CelestialBody duna, bool keepRecordedTime)
        {
            var ic = CultureInfo.InvariantCulture;
            CelestialBody sun = kerbin.referenceBody;
            List<OrbitSegment> legs = RecordedLegs(sun.bodyName);
            var plan = new ReaimMissionPlan
            {
                Supported = true, LaunchBody = kerbin.bodyName, TargetBody = duna.bodyName, CommonAncestor = sun.bodyName,
                ParkingOrbit = legs[0], HeliocentricLeg = legs[2], ArrivalLeg = legs[3],
                RecordedDepartureUT = DepartureUT, RecordedArrivalUT = ArrivalUT, RecordedTransferTofSeconds = TofSeconds,
                DepartedFromHeliocentricPark = true,
                ParkingKeepsRecordedFlightTime = keepRecordedTime
                    && ReaimWindowPlanner.IsUnderOneRevolution(TofSeconds, legs[2].semiMajorAxis, sun.gravParameter),
            };
            ReaimWindowPlanner.ReaimWindowSchedule sched = ReaimWindowPlanner.Plan(
                kerbin.orbit.period, duna.orbit.period, DepartureUT, TofSeconds, SpanStartUT, SpanEndUT, SwitchOnUT);
            var m = new Measured { LeastEarlySeconds = double.MaxValue };
            var detail = new StringBuilder();
            var resolver = new ReaimPlaybackResolver();
            for (int k = 0; sched.Valid && k < Windows; k++)
            {
                if (!resolver.TryResolveWindowSegments(keepRecordedTime ? "parking-approach" : "parking-approach-control",
                        legs, plan, sched, k, out List<OrbitSegment> segs, out long _))
                {
                    detail.Append(" " + k.ToString(ic) + ":unresolved");
                    continue;
                }
                m.Resolved++;
                OrbitSegment transfer = segs.Last(s => s.bodyName == sun.bodyName);
                List<OrbitSegment> approach = segs.Where(s => s.bodyName == duna.bodyName).ToList();
                double arrivalLive = sched.DepartureUTForWindow(k) + transfer.endUT - transfer.startUT;
                double miss = (new Orbit(transfer.inclination, transfer.eccentricity, transfer.semiMajorAxis,
                        transfer.longitudeOfAscendingNode, transfer.argumentOfPeriapsis, transfer.meanAnomalyAtEpoch,
                        transfer.epoch, sun).getRelativePositionAtUT(transfer.endUT)
                    - duna.orbit.getRelativePositionAtUT(arrivalLive)).magnitude;
                double seam = approach.Count == 0 ? double.NaN : Math.Abs(approach[0].startUT - transfer.endUT);
                double early = approach.Count == 0 ? double.NaN : DescentUT - approach[approach.Count - 1].endUT;
                if (Math.Abs(transfer.endUT - ArrivalUT) < 1e-3)
                    m.OnRecordedTime++;
                m.WorstMissMeters = Worse(m.WorstMissMeters, miss);
                m.WorstSeamSeconds = Worse(m.WorstSeamSeconds, seam);
                m.WorstEarlySeconds = Worse(m.WorstEarlySeconds, Math.Abs(early));
                m.LeastEarlySeconds = Math.Min(m.LeastEarlySeconds, early);
                detail.Append($" {k.ToString(ic)}:miss={miss.ToString("F0", ic)}m,early={early.ToString("F1", ic)}s,"
                    + $"e={transfer.eccentricity.ToString("F3", ic)}");
            }
            m.Detail = detail.ToString();
            return m;
        }

        // A value that is not a number is the worst of all.
        private static double Worse(double a, double b) => double.IsNaN(a) || double.IsNaN(b) ? double.NaN : Math.Max(a, b);

        [InGameTest(Category = "Periodicity", Scene = GameScenes.SPACECENTER,
            Description = "Parking approach on five Kerbin->Duna loop windows: a landing after a park around the Sun with no descent trigger is solved for the recorded flight time, ends at the live Duna and keeps its approach up to the descent, where the old flight time ended it weeks early (REAIM-PARKING-APPROACH-GAPS)")]
        public void Reaim_ParkingApproach_DunaWindows_RunsUpToTheDescent()
        {
            var ic = CultureInfo.InvariantCulture;
            CelestialBody kerbin = FlightGlobals.Bodies?.Find(b => b.bodyName == "Kerbin");
            CelestialBody duna = FlightGlobals.Bodies?.Find(b => b.bodyName == "Duna");
            if (kerbin == null || duna == null || kerbin.referenceBody == null || duna.referenceBody != kerbin.referenceBody)
            {
                InGameAssert.Skip("Kerbin / Duna not in FlightGlobals.Bodies with a common parent (non-stock pack)");
                return;
            }

            Measured m = MeasureWindows(kerbin, duna, keepRecordedTime: true);
            Measured control = MeasureWindows(kerbin, duna, keepRecordedTime: false);
            ParsekLog.Info("ReaimE2E",
                $"parking approach {kerbin.bodyName}->{duna.bodyName}: windows={m.Resolved.ToString(ic)} "
                + $"onRecordedTime={m.OnRecordedTime.ToString(ic)} worstMissM={m.WorstMissMeters.ToString("F0", ic)} "
                + $"worstSeamS={m.WorstSeamSeconds.ToString("F3", ic)} worstEarlyS={m.WorstEarlySeconds.ToString("F3", ic)} "
                + $"controlEarlyS={control.LeastEarlySeconds.ToString("F0", ic)} |" + m.Detail);

            InGameAssert.AreEqual(Windows, m.Resolved, "every window must resolve");
            InGameAssert.AreEqual(Windows, m.OnRecordedTime, "every window must keep the recorded flight time");
            InGameAssert.IsTrue(m.WorstMissMeters < 0.05 * duna.sphereOfInfluence,
                $"the transfer must end at the live Duna (worst {m.WorstMissMeters.ToString("F0", ic)} m)");
            InGameAssert.IsTrue(m.WorstSeamSeconds < 1.0,
                $"the approach must start where the transfer ends (worst {m.WorstSeamSeconds.ToString("F3", ic)} s)");
            InGameAssert.IsTrue(m.WorstEarlySeconds < 0.001,
                $"the approach must run up to the descent (worst {m.WorstEarlySeconds.ToString("F3", ic)} s short)");
            InGameAssert.IsTrue(control.Resolved > 0 && control.LeastEarlySeconds > 86400.0,
                $"the old flight time must end the approach days early, or this cell shows nothing (least {control.LeastEarlySeconds.ToString("F0", ic)} s)");
        }
    }
}
