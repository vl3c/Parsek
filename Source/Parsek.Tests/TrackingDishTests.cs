using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>Pathfinder's ground station and observatory (todo WILD-BLUE-LOOKS-ON-REPLAYS): the angle the
    /// recorder reads of a dish that turns by itself, the events it writes and the way the ghost turns.</summary>
    [Collection("Sequential")]
    public class TrackingDishTests : IDisposable
    {
        // The rests in the two models: the telescope stands turned half round Z from its reference.
        private static readonly Quaternion Reference = new Quaternion(0.5f, 0.5f, 0.5f, -0.5f);
        private static readonly Quaternion Telescope = new Quaternion(-0.5f, 0.5f, 0.5f, 0.5f);
        private const uint Pid = 77u;

        public TrackingDishTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        public void Dispose() => ParsekLog.ResetTestOverrides();

        private static Quaternion AboutY(double degrees)
            => TrajectoryMath.PureAngleAxis((float)degrees, new Vector3(0f, 1f, 0f));

        private static Quaternion Turned(Quaternion from, double degrees) => TrajectoryMath.PureMultiply(from, AboutY(degrees));

        private static double Between(Quaternion a, Quaternion b)
        {
            double dot = Math.Abs(a.x * (double)b.x + a.y * (double)b.y + a.z * (double)b.z + a.w * (double)b.w);
            return 2.0 * Math.Acos(Math.Min(1.0, dot)) * 180.0 / Math.PI;
        }

        private static ModPoseRow[] Rows
            => ModPartModuleTable.RowsOf(ModPartModuleTable.TrackingControllerModuleName).Single().poses;

        [Theory]
        [InlineData(0.0, 0f)]
        [InlineData(40.0, 40f)]
        [InlineData(-40.0, 320f)]
        [InlineData(180.0, 180f)]
        [InlineData(271.0, 270f)]
        [InlineData(0.9, 0f)]
        [InlineData(-0.9, 0f)]
        public void Angle_IsSignedAboutTheDishesOwnAxis(double turned, float expected)
        {
            Quaternion local = Turned(Reference, turned);
            Assert.Equal((double)expected, TrackingDish.Angle(local, Reference, Reference), 3);
            // A rotation and its negative are the same turn.
            var negative = new Quaternion(-local.x, -local.y, -local.z, -local.w);
            Assert.Equal((double)expected, TrackingDish.Angle(negative, Reference, Reference), 3);
        }

        // catches: the observatory's telescope, whose first tick with a target jumps off its rest.
        [Fact]
        public void Angle_OfATelescopeWhoseRestIsNotOnItsCircle()
        {
            Assert.False(TrackingDish.IsRest(Reference, Telescope));
            Assert.True(TrackingDish.IsRest(Reference, Reference));
            Assert.Equal(0f, TrackingDish.Angle(Telescope, Reference, Telescope));
            Assert.Equal(90.0, TrackingDish.Angle(Turned(Reference, 90.0), Reference, Telescope), 3);
            Assert.Equal(TrackingDish.NearZero, TrackingDish.Angle(Reference, Reference, Telescope));
        }

        [Fact]
        public void Base_IsTheReferenceOnlyForATransformWithLimits()
        {
            Assert.Equal(Reference, TrackingDish.Base(Telescope, Reference, true));
            Assert.Equal(Telescope, TrackingDish.Base(Telescope, Reference, false));
            Assert.Equal(Telescope, TrackingDish.Base(Telescope, null, true));
        }

        private sealed class DishStub : PartModule
        {
            public float minRotationAngle = -1f, minElevationAngle = 70f, targetRotation = 12f, targetElevation = 34f;
            public string rotationTransformName = "SwivelBase", elevationTransformName = "CommDish";
        }

        [Fact]
        public void TheRow_HasTwoPosesOfTheShipsOwn_ThatNothingSaves()
        {
            Assert.Equal(new[] { "rotationTransformName", "elevationTransformName" }, Rows.Select(r => r.transformField));
            Assert.All(Rows, r =>
            {
                Assert.Equal(ModPoseKind.Dish, r.kind);
                Assert.True(r.automatic);
                Assert.True(r.round);
                Assert.Null(ModPartPoses.ReadSaved(r, new ConfigNode("MODULE")));
            });
            var stub = new DishStub();
            Assert.False(TrackingDish.IsLimited(Rows[0].limitField, stub));
            Assert.True(TrackingDish.IsLimited(Rows[1].limitField, stub));
            // The dish may turn while the ship stands: the note of a standing ship takes no key of it, which no save has.
            Assert.Null(StandingShipPose.KeysOf(stub, ModPartModuleTable.TrackingControllerModuleName,
                new[] { ModPartModuleTable.TrackingControllerModuleName }));
        }

        [Fact]
        public void ADishWithoutAModel_IsNotRecorded()
        {
            ModPartModuleRow row = ModPartModuleTable.RowsOf(ModPartModuleTable.TrackingControllerModuleName).Single();
            Assert.Null(ModPartPoses.BuildEntries(new DishStub(), row, out string failure));
            Assert.Equal("elevationTransformName", failure);
        }

        /// <summary>What the module does in one physics tick: a quarter of the way in a second.</summary>
        private static double Tick(double angle, double target, double dt) => angle + (target - angle) * 0.25 * dt;

        private static List<PartEvent> Record(Func<double, double> targetAt, double seconds, out List<KeyValuePair<double, double>> stood)
        {
            var entry = new ModPartPoseEntry { ordinal = 0, row = Rows[0] };
            var targets = new Dictionary<ulong, float>();
            var events = new List<PartEvent>();
            stood = new List<KeyValuePair<double, double>>();
            double angle = 0.0;
            for (int tick = 1; tick * 0.02 <= seconds; tick++)
            {
                double ut = 100.0 + tick * 0.02;
                angle = Tick(angle, targetAt(ut - 100.0), 0.02);
                PartEvent? evt = ModPartPoses.CheckTarget(entry,
                    TrackingDish.Angle(Turned(Reference, angle), Reference, Reference), Pid, "dish", targets, ut);
                if (evt.HasValue) events.Add(evt.Value);
                stood.Add(new KeyValuePair<double, double>(ut, angle));
            }
            return events.OrderBy(e => e.ut).ToList();
        }

        private static ModPoseGhostInfo Ghost(Quaternion from, Quaternion rest) => new ModPoseGhostInfo
        {
            partPersistentId = Pid, ordinal = 0, round = true, before = from, restRotation = rest,
            anglesPerDegree = new Vector3(0f, 1f, 0f), followSeconds = TrackingDish.FollowSeconds,
        };

        private static double WorstLag(List<PartEvent> events, List<KeyValuePair<double, double>> stood, out double atEnd)
        {
            ModPoseGhostInfo p = Ghost(Reference, Reference);
            var state = new GhostPlaybackState
            {
                synthesizedMotionInfos = new SynthesizedMotionGhostInfos { modPoses = new List<ModPoseGhostInfo> { p } },
            };
            double worst = 0.0;
            atEnd = 0.0;
            int next = 0;
            foreach (KeyValuePair<double, double> s in stood)
            {
                for (; next < events.Count && events[next].ut <= s.Key; next++)
                    GhostPlaybackLogic.ApplyModPoseEvent(state, events[next], 0.0);
                atEnd = Between(GhostPlaybackLogic.ModPoseRotation(p, GhostPlaybackLogic.ModPoseShownAt(p, s.Key)),
                    Turned(Reference, s.Value));
                worst = Math.Max(worst, atEnd);
            }
            return worst;
        }

        [Theory]
        [InlineData(150.0)]
        [InlineData(-150.0)]
        public void ADishSentToATarget_TurnsLikeTheRealOneWithFewEvents(double target)
        {
            List<PartEvent> events = Record(t => t < 5.0 ? 0.0 : target, 60.0, out List<KeyValuePair<double, double>> stood);
            Assert.InRange(events.Count, 10, 35);
            Assert.All(events, e => Assert.Equal(PartEventType.ModulePoseSet, e.eventType));
            Assert.InRange(WorstLag(events, stood, out double atEnd), 0.0, 11.0);
            Assert.InRange(atEnd, 0.0, 1.5);
        }

        [Fact]
        public void ADishThatFollowsAPassOverhead_StaysCloseToTheRealOne()
        {
            List<PartEvent> events = Record(t => -80.0 + 0.5 * t, 320.0, out List<KeyValuePair<double, double>> stood);
            Assert.InRange(events.Count, 25, 75);
            Assert.InRange(WorstLag(events, stood, out _), 0.0, 11.0);
        }

        [Fact]
        public void AStandingDish_WritesNothing()
            => Assert.Empty(Record(_ => 0.0, 20.0, out _));

        // catches: a set-up observatory after a load, whose telescope the module turns by 90 degrees in every
        // tick and the held clip puts back before every frame: an event for each.
        [Fact]
        public void AHeldDishReadsAsItsRest()
        {
            Assert.Equal(0f, TrackingDish.Shown(true, Turned(Reference, 90.0), Reference, Telescope));
            Assert.Equal(90f, TrackingDish.Shown(false, Turned(Reference, 90.0), Reference, Telescope));
        }

        private static GhostPlaybackState StateOf(ModPoseGhostInfo p) => new GhostPlaybackState
        {
            synthesizedMotionInfos = new SynthesizedMotionGhostInfos { modPoses = new List<ModPoseGhostInfo> { p } },
        };

        private static void Send(ModPoseGhostInfo p, float value, double ut)
            => GhostPlaybackLogic.ApplyModPoseEvent(StateOf(p), new PartEvent
            {
                ut = ut, partPersistentId = Pid, moduleIndex = 0, value = value, eventType = PartEventType.ModulePoseSet,
            }, 0.0);

        // catches: a jump of the module from one limit to the other, which writes one event after a long
        // rest, drawn out over that rest.
        [Fact]
        public void ADishSentAfterALongRest_IsThereInAFewSeconds()
        {
            ModPoseGhostInfo p = Ghost(Reference, Reference);
            Send(p, 80f, 5000.0);
            Assert.Equal(40.0, GhostPlaybackLogic.ModPoseValueAt(p, 5002.0), 3);
            Assert.Equal(80.0, GhostPlaybackLogic.ModPoseValueAt(p, 5004.0), 6);
        }

        // The real telescope leaves a rest that is not on its circle within one tick.
        [Fact]
        public void ATelescopeOffItsCircle_JumpsFromItsRestAndBack()
        {
            ModPoseGhostInfo p = Ghost(Reference, Telescope);
            p.jumpsAtRest = true;
            Assert.InRange(Between(Telescope, GhostPlaybackLogic.ModPoseRotation(p, 0.0)), 0.0, 0.1);
            Send(p, 90f, 5000.0);
            Assert.Equal(90.0, GhostPlaybackLogic.ModPoseValueAt(p, 5000.0), 6);
            Assert.InRange(Between(Turned(Reference, 90.0), GhostPlaybackLogic.ModPoseRotation(p, 90.0)), 0.0, 0.1);
            // The recorder writes 60 the short way back as 60 - 360.
            Send(p, -300f, 5100.0);
            Assert.InRange(GhostPlaybackLogic.ModPoseValueAt(p, 5102.0), 74.0, 76.0);
            Send(p, 0f, 5200.0);
            Assert.Equal(0.0, GhostPlaybackLogic.ModPoseValueAt(p, 5200.0));
        }
    }
}
