using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using Parsek.Patches;
using Xunit;

// The members of Kerbal Engineer Redux 1.1.9.5 the watch patches name, in another namespace than
// the mod's (see KerbalEngineerSwitchPatchTests).
namespace KerbalEngineerWatchShape
{
    public interface ISectionModule { }

    public sealed class FlightEngineerCore
    {
        public static bool IsDisplayable => false;
        public static bool IsKerbalLimited { get; set; }
        private void Update() { }
        private void FixedUpdate() { }
    }

    public class SectionModule
    {
        public void Draw() { }
    }

    public abstract class ReadoutModule
    {
        protected void DrawLine(string value, ISectionModule section) { }
        protected void DrawLine(string name, string value, ISectionModule section) { }
        protected void DrawLine(Action drawAction, ISectionModule section, bool showName = true) { }
    }

    public class RendezvousProcessor
    {
        public static ITargetable TrackingStationSource = null;
        public void Update() { }
    }

    public class RenamedLines
    {
        protected void DrawLine(string text, ISectionModule section) { }
        protected void DrawLine(string name, string value, ISectionModule section) { }
        protected void DrawLine(Action drawAction, ISectionModule section, bool showName = true) { }
    }
}

namespace Parsek.Tests
{
    /// <summary>
    /// Kerbal Engineer's readouts in a far watch and a Mission Rewatch (todo
    /// KER-NUMBERS-OF-THE-CAMERA): which number is whose, what is lent to the drone, and the
    /// career rule read on the watched ship.
    /// </summary>
    [Collection("Sequential")]
    public class KerbalEngineerWatchTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public KerbalEngineerWatchTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            KerbalEngineerWatchShape.FlightEngineerCore.IsKerbalLimited = false;
            ParsekLog.ResetTestOverrides();
        }

        private static Dictionary<string, Type> Shape() => new Dictionary<string, Type>
        {
            [KerbalEngineerSwitch.CoreTypeName] = typeof(KerbalEngineerWatchShape.FlightEngineerCore),
            [KerbalEngineerWatch.SectionTypeName] = typeof(KerbalEngineerWatchShape.SectionModule),
            [KerbalEngineerWatch.ReadoutTypeName] = typeof(KerbalEngineerWatchShape.ReadoutModule),
            [KerbalEngineerWatch.RendezvousTypeName] = typeof(KerbalEngineerWatchShape.RendezvousProcessor),
        };

        private static KerbalEngineerWatch Watch(Dictionary<string, Type> shape)
            => new KerbalEngineerWatch(name => shape.TryGetValue(name, out Type t) ? t : null, warnWhenUnknown: true);

        [Fact]
        public void TheShapeRead_IsFoundWhole()
        {
            KerbalEngineerWatch watch = Watch(Shape());
            Assert.True(watch.Known);
            Assert.Equal(3, watch.ReadingMethods.Length);
            Assert.Equal(2, watch.PlainLine.GetParameters().Length);
            Assert.Equal(new[] { 2, 3 }, watch.TextLines.Select(m => m.GetParameters().Length).OrderBy(n => n));
            Assert.Equal(typeof(Action), watch.DrawnLine.GetParameters()[0].ParameterType);
            Assert.DoesNotContain(logLines, l => l.Contains("another shape"));
        }

        [Fact]
        public void AnotherShape_TurnsItAllOffWithOneWarning()
        {
            Dictionary<string, Type> shape = Shape();
            shape[KerbalEngineerWatch.ReadoutTypeName] = typeof(KerbalEngineerWatchShape.RenamedLines);
            Assert.False(Watch(shape).Known);
            Assert.Single(logLines, l => l.Contains("[KerbalEngineer]") && l.Contains("another shape"));

            shape.Remove(KerbalEngineerWatch.RendezvousTypeName);
            shape.Remove(KerbalEngineerWatch.SectionTypeName);
            Assert.False(Watch(shape).Known);
        }

        [Fact]
        public void WithoutTheMod_NothingIsPatchedOrLogged()
        {
            Assert.False(Watch(new Dictionary<string, Type>()).Known);
            Assert.False(KerbalEngineerWatch.Live.Known);
            Assert.Empty(logLines);
        }

        [Theory]
        [InlineData("Orbital.ApoapsisHeight", "Ship")]
        [InlineData("Orbital.ManoeuvreNode.NodeBurnTime", "Ship")]
        [InlineData("Rendezvous.Distance", "Ship")]
        [InlineData("Surface.AltitudeTerrain", "Ship")]
        [InlineData("Surface.Situation", "Ship")]
        [InlineData("Surface.GeeForce", "Unknown")]
        [InlineData("Surface.TerminalVelocity", "Unknown")]
        [InlineData("Surface.AtmosphericEfficiency", "Unknown")]
        [InlineData("Vessel.Name", "Ship")]
        [InlineData("Vessel.Heading", "Ship")]
        [InlineData("Vessel.Throttle", "Throttle")]
        [InlineData("Vessel.DeltaVTotal", "Unknown")]
        [InlineData("Vessel.ThrustToWeight", "Unknown")]
        [InlineData("Vessel.SuicideBurnCountdown", "Unknown")]
        [InlineData("Vessel.SomethingOfALaterVersion", "Unknown")]
        [InlineData("Thermal.HottestPart", "Unknown")]
        [InlineData("Body.BodyName", "NotAShip")]
        [InlineData("Miscellaneous.SystemTime", "NotAShip")]
        public void Classify_ByTheReadoutsName(string readout, string expected)
        {
            Assert.Equal(expected, KerbalEngineerWatch.Classify("KerbalEngineer.Flight.Readouts." + readout).ToString());
        }

        [Fact]
        public void Classify_LeavesAnotherModsReadoutAlone()
        {
            Assert.Equal(KerbalEngineerWatch.Source.NotAShip, KerbalEngineerWatch.Classify("SomeMod.Vessel.DeltaV"));
            Assert.Equal(KerbalEngineerWatch.Source.NotAShip, KerbalEngineerWatch.Classify(null));
        }

        [Theory]
        [InlineData("Ship", true, "own")]
        [InlineData("Ship", false, "--")]
        [InlineData("Unknown", true, "--")]
        [InlineData("Unknown", false, "--")]
        [InlineData("NotAShip", false, "own")]
        [InlineData("Throttle", true, "66%")]
        [InlineData("Throttle", false, "--")]
        public void LineText_IsRightOrBlank(string source, bool following, string expected)
        {
            var parsed = (KerbalEngineerWatch.Source)Enum.Parse(typeof(KerbalEngineerWatch.Source), source);
            Assert.Equal(expected, KerbalEngineerWatch.LineText(parsed, following, 0.66f, "own"));
        }

        [Fact]
        public void LineText_ThrottleIsBlankWhileTheShipIsNotDrawn()
        {
            Assert.Equal("--", KerbalEngineerWatch.LineText(KerbalEngineerWatch.Source.Throttle, true, null, "0%"));
        }

        private static Vessel Drone()
        {
            var v = (Vessel)FormatterServices.GetUninitializedObject(typeof(Vessel));
            v.altitude = 95.0;
            v.terrainAltitude = 75.0;
            v.verticalSpeed = 0.0;
            v.horizontalSrfSpeed = 3.0;
            v.situation = Vessel.Situations.FLYING;
            v.vesselName = CameraDroneIdentity.DroneVesselName;
            return v;
        }

        private static void AssertDroneItself(Vessel v)
        {
            Assert.Equal(95.0, v.altitude);
            Assert.Equal(75.0, v.terrainAltitude);
            Assert.Equal(0.0, v.verticalSpeed);
            Assert.Equal(3.0, v.horizontalSrfSpeed);
            Assert.False(v.Landed);
            Assert.False(v.Splashed);
            Assert.Equal(Vessel.Situations.FLYING, v.situation);
            Assert.Equal(CameraDroneIdentity.DroneVesselName, v.vesselName);
        }

        [Fact]
        public void Lend_AShipInTheAir_KeepsTheSituationAndGivesBack()
        {
            Vessel drone = Drone();
            LentVesselFields own = LentVesselFields.Lend(drone, new WatchedShipReadings
            {
                ShipName = "Flea", Altitude = 80.0, HeightAboveSurface = 12.0, VerticalSpeed = -6.5, HorizontalSpeed = 4.0,
            });
            Assert.Equal(80.0, drone.altitude);
            Assert.Equal(68.0, drone.terrainAltitude);
            Assert.Equal(-6.5, drone.verticalSpeed);
            Assert.Equal(4.0, drone.horizontalSrfSpeed);
            Assert.Equal("Flea", drone.vesselName);
            Assert.Equal(Vessel.Situations.FLYING, drone.situation);
            Assert.False(drone.Landed);
            own.GiveBack();
            AssertDroneItself(drone);
        }

        [Theory]
        [InlineData(false, Vessel.Situations.LANDED)]
        [InlineData(true, Vessel.Situations.SPLASHED)]
        public void Lend_AShipThatIsDown_ReadsLandedOrSplashed(bool water, Vessel.Situations expected)
        {
            Vessel drone = Drone();
            LentVesselFields own = LentVesselFields.Lend(drone,
                new WatchedShipReadings { OnSurface = true, OverWater = water });
            Assert.Equal(expected, drone.situation);
            Assert.Equal(!water, drone.Landed);
            Assert.Equal(water, drone.Splashed);
            Assert.Equal("--", drone.vesselName);
            own.GiveBack();
            AssertDroneItself(drone);
        }

        [Fact]
        public void GiveBack_WithNothingLent_DoesNothing()
        {
            default(LentVesselFields).GiveBack();
        }

        [Theory]
        [InlineData(null, false, 1.0, 0.0, false)]
        [InlineData(SegmentEnvironment.Atmospheric, true, 1.0, 0.0, false)]
        [InlineData(SegmentEnvironment.SurfaceStationary, true, 40.0, 0.0, true)]   // a tall ship on the pad
        [InlineData(SegmentEnvironment.SurfaceStationary, false, 40.0, 0.0, true)]
        [InlineData(SegmentEnvironment.SurfaceMobile, true, 30.0, 3.0, true)]       // a rolling plane
        [InlineData(SegmentEnvironment.SurfaceMobile, false, 1.5, 3.0, true)]       // a rover uphill on the Mun
        [InlineData(SegmentEnvironment.SurfaceMobile, false, 20.0, 0.5, true)]      // a tall rover
        [InlineData(SegmentEnvironment.SurfaceMobile, false, 60.0, -8.0, false)]    // the last 100 m of a Mun landing
        public void IsOnSurface_ReadsTheRecordedSection(SegmentEnvironment? environment, bool air, double height,
            double climb, bool expected)
        {
            Assert.Equal(expected, WatchedShipReadings.IsOnSurface(environment, air, height, climb));
        }

        [Theory]
        [InlineData(0.02)]
        [InlineData(2.0)]
        [InlineData(20.0)]
        public void AParkedShip_StandsStillAtEveryWarpRate(double dt)
        {
            const double radius = 600000.0, mu = 3.5316e12, omega = 2.0 * Math.PI / 21549.425;
            var r = new Vector3d(radius + 70.0, 0.0, 0.0);
            var spin = new Vector3d(0.0, 0.0, omega);
            Vector3d follow;
            double miss;
            Assert.True(FarWatchConicMath.TryFitFollowVelocity(r, r, dt, mu, true, spin, out follow, out miss));
            // The follow velocity falls: what the readouts must not take for a ship on the ground.
            Assert.True(follow.x < -4.0 * dt, "follow velocity up=" + follow.x);

            double up, over;
            WatchedShipReadings.GroundSpeeds(-0.097, -74.557, 70.0, -0.097, -74.557, 70.0, radius, dt, out up, out over);
            foreach (SegmentEnvironment? environment in new SegmentEnvironment?[]
                { null, SegmentEnvironment.SurfaceStationary, SegmentEnvironment.SurfaceMobile })
            {
                var ship = new WatchedShipReadings { HeightAboveSurface = 3.0 };
                ship.SetMotion(environment, false, up, over, follow.x, 17.0);
                Assert.True(ship.OnSurface);
                Assert.Equal(0.0, ship.VerticalSpeed);
                Assert.Equal(0.0, ship.HorizontalSpeed);
            }
        }

        [Fact]
        public void AFlyingShip_KeepsTheFollowSpeeds()
        {
            var ship = new WatchedShipReadings { HeightAboveSurface = 4000.0 };
            ship.SetMotion(SegmentEnvironment.Atmospheric, true, 190.0, 40.0, 200.0, 50.0);
            Assert.False(ship.OnSurface);
            Assert.Equal(200.0, ship.VerticalSpeed);
            Assert.Equal(50.0, ship.HorizontalSpeed);
        }

        [Fact]
        public void GroundSpeeds_OfADrivingShip()
        {
            double up, over;
            // 0.001 degree along the equator across the date line, 2 m up, in 2 s, on a 200 km body.
            WatchedShipReadings.GroundSpeeds(0.0, 179.9995, 10.0, 0.0, -179.9995, 12.0, 200000.0, 2.0, out up, out over);
            Assert.Equal(1.0, up, 9);
            Assert.Equal(200012.0 * 0.001 * Math.PI / 180.0 / 2.0, over, 6);
            WatchedShipReadings.GroundSpeeds(1.0, 1.0, 10.0, 2.0, 2.0, 20.0, 200000.0, 0.0, out up, out over);
            Assert.Equal(0.0, up);
            Assert.Equal(0.0, over);
        }

        [Fact]
        public void EnvironmentAt_ReadsTheSectionOfTheMoment()
        {
            var sections = new List<TrackSection>
            {
                new TrackSection { startUT = 10, endUT = 20, environment = SegmentEnvironment.SurfaceStationary },
                new TrackSection { startUT = 20, endUT = 30, environment = SegmentEnvironment.Atmospheric },
            };
            Assert.Equal(SegmentEnvironment.SurfaceStationary, WatchedShipReadings.EnvironmentAt(sections, 15));
            Assert.Equal(SegmentEnvironment.Atmospheric, WatchedShipReadings.EnvironmentAt(sections, 20));
            Assert.Null(WatchedShipReadings.EnvironmentAt(sections, 40));
            Assert.Null(WatchedShipReadings.EnvironmentAt(null, 15));
        }

        private static ConfigNode Snapshot(string module, string crew)
        {
            var vessel = new ConfigNode("VESSEL");
            ConfigNode part = vessel.AddNode("PART");
            part.AddNode("MODULE").AddValue("name", module);
            if (crew != null) part.AddValue("crew", crew);
            return vessel;
        }

        [Theory]
        [InlineData("FlightEngineerModule", null, false, true)]
        [InlineData("ModuleCommand", "Bill Kerman", true, true)]
        [InlineData("ModuleCommand", "Bill Kerman", false, false)]
        [InlineData("ModuleCommand", "Jebediah Kerman", true, false)]
        [InlineData("ModuleCommand", null, true, false)]
        public void Access_IsTheModsRuleOnTheWatchedShip(string module, string crew, bool engineersCount, bool expected)
        {
            Assert.Equal(expected, KerbalEngineerWatch.ShipHasAccess(
                Snapshot(module, crew), engineersCount, name => name == "Bill Kerman"));
        }

        [Fact]
        public void Access_IsReadOncePerShip_AndAgainWhenTheModsOptionChanges()
        {
            KerbalEngineerWatch watch = Watch(Shape());
            int asked = 0;
            bool IsEngineer(string name) { asked++; return true; }
            ConfigNode ship = Snapshot("ModuleCommand", "Bill Kerman");

            Assert.False(watch.WatchedShipHasAccess("rec-1", null, IsEngineer));
            KerbalEngineerWatchShape.FlightEngineerCore.IsKerbalLimited = true;
            Assert.True(watch.WatchedShipHasAccess("rec-1", ship, IsEngineer));
            Assert.True(watch.WatchedShipHasAccess("rec-1", ship, IsEngineer));
            Assert.Equal(1, asked);
            KerbalEngineerWatchShape.FlightEngineerCore.IsKerbalLimited = false;
            Assert.False(watch.WatchedShipHasAccess("rec-1", ship, IsEngineer));
            Assert.Equal(2, logLines.Count(l => l.Contains("[KerbalEngineer]") && l.Contains("career access")));
        }

        [Fact]
        public void NoteShown_LogsEachChangeOnce()
        {
            KerbalEngineerWatch watch = Watch(Shape());
            var ship = new WatchedShipReadings { RecordingId = "rec-1", ShipName = "Flea" };
            watch.NoteShown(false, false, ship);
            Assert.Empty(logLines);
            watch.NoteShown(true, false, ship);
            watch.NoteShown(true, true, ship);
            watch.NoteShown(true, true, ship);
            watch.NoteShown(false, false, ship);
            Assert.Equal(3, logLines.Count);
            Assert.Contains("readouts blank", logLines[0]);
            Assert.Contains("readouts show the watched ship rec=rec-1 vessel='Flea'", logLines[1]);
            Assert.Contains("readouts back on the ship flown", logLines[2]);
        }
    }
}
