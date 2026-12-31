using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEngine;
using Xunit;
using static Parsek.Tests.BackgroundRecorderCharacterizationSupport;
using static Parsek.Tests.ModPartModuleTests;

namespace Parsek.Tests
{
    /// <summary>
    /// A Deploy Limit slider moved during a recording (todo DEPLOY-SLIDER-MOVED-IN-FLIGHT): one level event
    /// for each finished move in both recorders, with the opened or closed it caused behind it; the ghost at
    /// the new stop, opening as far as that afterwards; the built stop again when the replay starts over; and
    /// what a cut and a saved recording keep. Stock (KSP 1.12.5, decompiled ModuleAnimateGeneric.FixedUpdate)
    /// puts the clip at the new stop in the frame it sees the slider moved, from any state.
    /// Headless: the transforms are null, so poses are read off the info.
    /// </summary>
    [Collection("Sequential")]
    public class DeployLimitMovedTests : IDisposable
    {
        private const uint Pid = 100000u;
        private const int Bay = DeployLimitEvents.BayClipIndex;
        private readonly Planetarium previousPlanetarium;
        private readonly List<string> logLines = new List<string>();

        public DeployLimitMovedTests()
        {
            RecordingStore.SuppressLogging = true;
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            previousPlanetarium = InstallPlanetarium(1000.0);
        }

        public void Dispose()
        {
            Planetarium.fetch = previousPlanetarium;
            RecordingStore.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
        }

        // ---- the recorders -----------------------------------------------------

        // A stock Mk2 or Mk3 bay: shut at clip time 1, the slider's percent counted from there.
        private static ModuleAnimateGeneric BayDoor(float percent, bool allow = true)
        {
            var door = Module<ModuleAnimateGeneric>("ModuleAnimateGeneric");
            door.animationName = "Open";
            door.allowDeployLimit = allow;
            door.revClampPercent = true;
            door.revClampSpeed = true;
            door.deployPercent = percent;
            door.animTime = 1f;
            return door;
        }

        private static Vessel BayVessel(ModuleAnimateGeneric door)
        {
            var bay = Module<ModuleCargoBay>("ModuleCargoBay");
            bay.DeployModuleIndex = 0;
            bay.closedPosition = 1f;
            return MakeVessel("mk3CargoBayM", door, bay);
        }

        // An inflatable leg: shut at clip time 0, the slider's percent is the clip time.
        private static ModuleAnimateGeneric Leg(float percent)
        {
            var leg = Module<ModuleAnimateGeneric>("ModuleAnimateGeneric");
            leg.animationName = "Extend";
            leg.allowDeployLimit = true;
            leg.deployPercent = percent;
            return leg;
        }

        private static Side SideOf(bool background, Vessel v)
        {
            string[] checks = { "CheckDeployLimits", "CheckAnimateGenericState", "CheckCargoBayState" };
            return background ? BackgroundSide(v, checks) : ActiveSide(v, checks);
        }

        // What stock's next physics frame does with a moved slider.
        private static void Drag(ModuleAnimateGeneric door, float percent)
        {
            door.deployPercent = percent;
            door.animTime = DeployLimitEvents.StopTime(percent, door.revClampPercent);
        }

        private static (PartEventType, double, int, float)[] Read(Side side)
            => side.Events().Select(e => (e.eventType, e.ut, e.moduleIndex, (float)Math.Round(e.value, 3))).ToArray();

        [Theory]
        [InlineData(45f, true, 0.55f)]
        [InlineData(45f, false, 0.45f)]
        [InlineData(99.6f, true, 0f)]
        [InlineData(100f, false, 1f)]
        [InlineData(0f, true, 1f)]
        [InlineData(-3f, false, 0f)]
        public void TheStop_IsStocks(float percent, bool reversed, float stop)
            => Assert.Equal((double)stop, DeployLimitEvents.StopTime(percent, reversed), 5);

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void MovedWhileShut_OpensAtOnce_AndTheButtonThenShutsIt(bool background)
        {
            ModuleAnimateGeneric door = BayDoor(45f);
            Side side = SideOf(background, BayVessel(door));
            side.Poll(1010.0);
            Drag(door, 80f);
            side.Poll(1020.0);
            // The bay reads open here already: its event waits for the slider to come to rest.
            Assert.Empty(side.Events());
            side.Poll(1020.4);
            Assert.Empty(side.Events());
            side.Poll(1020.6);
            Assert.Equal(new[]
            {
                (PartEventType.DeployLimitSet, 1020.0, Bay, 0.2f), (PartEventType.CargoBayOpened, 1020.0, 0, 0f),
            }, Read(side));

            door.animTime = 1f;
            side.Poll(1030.0);
            door.animTime = 0.2f;
            side.Poll(1040.0);
            Assert.Equal(new[]
            {
                (PartEventType.CargoBayClosed, 1030.0, 0, 0f), (PartEventType.CargoBayOpened, 1040.0, 0, 0f),
            }, Read(side).Skip(2));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ADragBetweenTwoLimits_IsOneEvent_AtItsLastChange(bool background)
        {
            ModuleAnimateGeneric door = BayDoor(45f);
            Side side = SideOf(background, BayVessel(door));
            door.animTime = 0.55f;
            side.Poll(1010.0);
            Assert.Equal(PartEventType.CargoBayOpened, Assert.Single(side.Events()).eventType);
            for (int i = 1; i <= 35; i++)
            {
                Drag(door, 45f + i);
                side.Poll(1020.0 + i * 0.1);
            }
            for (int i = 1; i <= 40; i++) side.Poll(1023.5 + i * 0.1);
            Assert.Equal(new[] { (PartEventType.DeployLimitSet, 1023.5, Bay, 0.2f) }, Read(side).Skip(1));
            Assert.Contains(logLines, l => l.Contains("Part event: DeployLimitSet 'mk3CargoBayM' pid=100000 midx=255 ")
                && l.Contains("ut=1023.50 stop=0.200 percent=80.0 with=none"));
        }

        [Fact]
        public void DraggedShut_ThenUpAgain_ClosesAndOpensBehindTheLevels()
        {
            ModuleAnimateGeneric door = BayDoor(45f);
            Side side = SideOf(false, BayVessel(door));
            door.animTime = 0.55f;
            side.Poll(1010.0);
            Drag(door, 20f);
            side.Poll(1020.0);
            Drag(door, 0f);
            side.Poll(1020.1);
            side.Poll(1021.0);
            Drag(door, 60f);
            side.Poll(1030.0);
            side.Poll(1031.0);
            Assert.Equal(new[]
            {
                (PartEventType.DeployLimitSet, 1020.1, Bay, 1f), (PartEventType.CargoBayClosed, 1020.1, 0, 0f),
                (PartEventType.DeployLimitSet, 1030.0, Bay, 0.4f), (PartEventType.CargoBayOpened, 1030.0, 0, 0f),
            }, Read(side).Skip(1));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AnAnimatedPartsOwnClip_CarriesItsModule(bool background)
        {
            ModuleAnimateGeneric leg = Leg(100f);
            Side side = SideOf(background, MakeVessel("PAL_Cradle250", Module<JettisonStub>("ModuleCommand"), leg));
            side.Poll(1010.0);
            Drag(leg, 30f);
            side.Poll(1020.0);
            side.Poll(1021.0);
            Assert.Equal(new[]
            {
                (PartEventType.DeployLimitSet, 1020.0, 1, 0.3f), (PartEventType.DeployableExtended, 1020.0, 1, 0f),
            }, Read(side));
        }

        [Fact]
        public void ASliderNotMoved_OrNotThere_WritesOnlyWhatTheButtonDoes()
        {
            foreach (ModuleAnimateGeneric door in new[] { BayDoor(45f), BayDoor(45f, allow: false) })
            {
                Side side = SideOf(false, BayVessel(door));
                side.Poll(1010.0);
                door.animTime = door.allowDeployLimit ? 0.55f : 0f;
                side.Poll(1020.0);
                // Without the slider the number means nothing, whoever changes it.
                if (!door.allowDeployLimit) door.deployPercent = 80f;
                side.Poll(1021.0);
                door.animTime = 1f;
                side.Poll(1030.0);
                Assert.Equal(new[] { PartEventType.CargoBayOpened, PartEventType.CargoBayClosed },
                    side.Events().Select(e => e.eventType));
            }
        }

        [Fact]
        public void PutBackBeforeItRests_WritesNoLevel()
        {
            ModuleAnimateGeneric door = BayDoor(45f);
            Side side = SideOf(false, BayVessel(door));
            door.animTime = 0.55f;
            side.Poll(1010.0);
            Drag(door, 70f);
            side.Poll(1020.0);
            Drag(door, 45f);
            side.Poll(1020.2);
            side.Poll(1030.0);
            Assert.Equal(PartEventType.CargoBayOpened, Assert.Single(side.Events()).eventType);
        }

        [Fact]
        public void TheButtonPressedRightAfterTheMove_StillShutsTheReplay()
        {
            // The level is written while the doors run back; without the opened behind it the closed would
            // find the bay shut already and never be written.
            ModuleAnimateGeneric door = BayDoor(45f);
            Side side = SideOf(false, BayVessel(door));
            side.Poll(1010.0);
            Drag(door, 80f);
            side.Poll(1020.0);
            door.animTime = 0.5f;
            side.Poll(1020.6);
            door.animTime = 1f;
            side.Poll(1021.5);
            Assert.Equal(new[]
            {
                (PartEventType.DeployLimitSet, 1020.0), (PartEventType.CargoBayOpened, 1020.0),
                (PartEventType.CargoBayClosed, 1021.5),
            }, side.Events().Select(e => (e.eventType, e.ut)));
        }

        [Fact]
        public void ALimitFoundChanged_WaitsUntilTheDoorsStopThere()
        {
            var track = new DeployLimitPoll.Track { Recorded = 0.55f };
            Assert.Null(DeployLimitPoll.Step(track, 0.2f, 1f, 10.0, finish: false));
            Assert.Null(DeployLimitPoll.Step(track, 0.2f, 1f, 20.0, finish: false));
            // The doors are elsewhere, so their own closed and opened are not held back.
            Assert.False(track.Moving);
            Assert.Null(DeployLimitPoll.Step(track, 0.2f, 1f, 20.0, finish: true));
            Assert.Null(DeployLimitPoll.Step(track, 0.2f, 0.2f, 30.0, finish: false));
            Assert.True(track.Moving);
            Assert.Equal(30.0, DeployLimitPoll.Step(track, 0.2f, 0.2f, 30.5, finish: false));
            Assert.Null(DeployLimitPoll.Step(track, 0.2f, 0.2f, 40.0, finish: true));
        }

        [Fact]
        public void ARecordingThatEnds_WritesTheMoveStillSettling()
        {
            var track = new DeployLimitPoll.Track { Recorded = 0.55f };
            Assert.Null(DeployLimitPoll.Step(track, 0.2f, 0.2f, 10.0, finish: false));
            Assert.Equal(10.0, DeployLimitPoll.Step(track, 0.2f, 0.2f, 10.1, finish: true));
        }

        private static Recording Saved(string percent)
        {
            var snapshot = new ConfigNode("VESSEL");
            ConfigNode part = snapshot.AddNode("PART");
            part.AddValue("persistentId", Pid.ToString(CultureInfo.InvariantCulture));
            ConfigNode other = part.AddNode("MODULE");
            other.AddValue("name", "ModuleCommand");
            ConfigNode anim = part.AddNode("MODULE");
            anim.AddValue("name", "ModuleAnimateGeneric");
            if (percent != null) anim.AddValue("deployPercent", percent);
            return new Recording { RecordingId = "limit", GhostVisualSnapshot = snapshot };
        }

        private static PartEvent Limit(double ut, float stop, int midx = Bay, uint pid = Pid)
            => new PartEvent
            {
                ut = ut, partPersistentId = pid, eventType = PartEventType.DeployLimitSet, partName = "bay",
                value = stop, moduleIndex = midx,
            };

        [Fact]
        public void WhatTheReplayShows_IsTheLastLevel_ElseTheStartSnapshots()
        {
            Recording rec = Saved("45");
            Assert.Equal((double)0.55f, DeployLimitPoll.Shown(rec, null, Pid, 1, bay: true, revClampPercent: true).Value, 5);
            Assert.Equal((double)0.45f, DeployLimitPoll.Shown(rec, null, Pid, 1, bay: false, revClampPercent: false).Value, 5);
            Assert.Null(DeployLimitPoll.Shown(rec, null, Pid, 7, bay: false, revClampPercent: false));
            Assert.Null(DeployLimitPoll.Shown(rec, null, 7u, 1, bay: true, revClampPercent: true));
            Assert.Null(DeployLimitPoll.Shown(Saved(null), null, Pid, 1, bay: true, revClampPercent: true));
            Assert.Null(DeployLimitPoll.Shown(null, null, Pid, 1, bay: true, revClampPercent: true));
            rec.PartEvents.Add(Limit(10.0, 0.2f));
            rec.PartEvents.Add(Limit(20.0, 0.9f, midx: 1));
            Assert.Equal<float?>(0.2f, DeployLimitPoll.Shown(rec, rec.PartEvents, Pid, 1, bay: true, revClampPercent: true));
            Assert.Equal<float?>(0.3f, DeployLimitPoll.Shown(rec, new List<PartEvent> { Limit(30.0, 0.3f) }, Pid, 1, true, true));
        }

        // ---- the ghost ---------------------------------------------------------

        private const float Clip = 10f;

        // One transform that slides from 0 to 1 along X, through a held pose at 0.4 from 0.25 to 0.5.
        private static List<DeployableTransformState> WholeClip()
            => new List<DeployableTransformState>
            {
                new DeployableTransformState
                {
                    stowedRot = Quaternion.identity, deployedRot = Quaternion.identity,
                    stowedScale = Vector3.one, deployedScale = Vector3.one, deployedPos = new Vector3(1f, 0f, 0f),
                    curveFractions = new[] { 0f, 0.25f, 0.5f, 1f },
                    curvePos = new[] { 0f, 0.4f, 0.4f, 1f }.Select(x => new Vector3(x, 0f, 0f)).ToArray(),
                    curveRot = Enumerable.Repeat(Quaternion.identity, 4).ToArray(),
                    curveScale = Enumerable.Repeat(Vector3.one, 4).ToArray(),
                },
            };

        // A bay shut at clip time 1, built with its open end at <paramref name="travel"/> of the clip.
        private static GhostPlaybackState Ghost(float travel, out DeployableGhostInfo info)
        {
            List<DeployableTransformState> whole = WholeClip();
            info = new DeployableGhostInfo
            {
                partPersistentId = Pid, clipLengthSeconds = Clip,
                transforms = travel < 1f ? GhostPlaybackLogic.CutClipAt(whole, travel) : whole,
                limit = new DeployLimitClip { closedTime = 1f },
            };
            if (travel < 1f) info.limit.resolveWhole = () => whole;
            GhostPlaybackLogic.StampEndMarkedMotion(info, 1f, 1f, travel);
            return new GhostPlaybackState
            {
                deployableInfos = new Dictionary<uint, DeployableGhostInfo> { [Pid] = info },
            };
        }

        private static PartEvent Doors(double ut, bool open)
            => new PartEvent
            {
                ut = ut, partPersistentId = Pid, partName = "bay",
                eventType = open ? PartEventType.CargoBayOpened : PartEventType.CargoBayClosed,
            };

        private static void Consume(GhostPlaybackState state, List<PartEvent> events)
        {
            state.endMarkedDeploySchedule = GhostPlaybackLogic.BuildEndMarkedDeploySchedule(events);
            foreach (PartEvent evt in events)
                if (evt.eventType == PartEventType.DeployLimitSet) GhostPlaybackLogic.ApplyDeployLimitEvent(state, evt);
                else GhostPlaybackLogic.ApplyDeployableStateWithOutcome(
                    state, evt, evt.eventType == PartEventType.CargoBayOpened, immediate: false);
        }

        private static float OpenEnd(DeployableGhostInfo info) => info.transforms[0].deployedPos.x;

        private static float PoseAt(List<DeployableTransformState> clip, float fraction)
        {
            GhostPlaybackLogic.EvaluateDeployablePose(clip[0], fraction, out Vector3 pos, out _, out _);
            return pos.x;
        }

        [Theory]
        [InlineData(0.1f)]
        [InlineData(0.25f)]
        [InlineData(0.45f)]
        [InlineData(0.8f)]
        [InlineData(1f)]
        public void ACutClip_KeepsTheShapeUpToTheCut(float travel)
        {
            List<DeployableTransformState> whole = WholeClip();
            List<DeployableTransformState> cut = GhostPlaybackLogic.CutClipAt(whole, travel);
            float[] keys = cut[0].curveFractions;
            Assert.Equal(0f, keys[0]);
            Assert.Equal(1f, keys[keys.Length - 1]);
            Assert.True(GhostPlaybackLogic.HasDeployCurve(cut[0]));
            for (int i = 0; i <= 20; i++)
                Assert.Equal((double)PoseAt(whole, travel * i / 20f), PoseAt(cut, i / 20f), 4);
            Assert.Equal((double)PoseAt(whole, travel), cut[0].deployedPos.x, 4);
            // The whole clip is shared by every ghost of the part.
            Assert.Equal(new[] { 0f, 0.25f, 0.5f, 1f }, whole[0].curveFractions);
            Assert.Equal(1f, whole[0].deployedPos.x);
        }

        [Fact]
        public void ACutClipWithoutAShape_IsTheStraightWay()
        {
            List<DeployableTransformState> whole = WholeClip();
            DeployableTransformState ts = whole[0];
            ts.curveFractions = null;
            whole[0] = ts;
            Assert.Equal((double)0.3f, GhostPlaybackLogic.CutClipAt(whole, 0.3f)[0].deployedPos.x, 5);
        }

        [Fact]
        public void MovedWhileShut_TheGhostStandsAtTheNewLimit_WithNoMotion()
        {
            GhostPlaybackState state = Ghost(0.45f, out DeployableGhostInfo info);
            Consume(state, new List<PartEvent> { Limit(100.0, 0.2f), Doors(100.0, open: true) });
            Assert.False(info.transitionActive);
            Assert.True(info.currentDeployed);
            Assert.Equal(1f, info.deployFraction);
            Assert.Equal((double)PoseAt(WholeClip(), 0.8f), OpenEnd(info), 4);

            // The button then shuts it over the new, longer way.
            Consume(state, new List<PartEvent> { Doors(130.0, open: false) });
            Assert.True(info.transitionActive);
            Assert.Equal(122.0, info.transitionStartUT, 4);
        }

        [Fact]
        public void MovedWhileOpen_TheOpenEndMoves_AndTheNextOpeningEndsThere()
        {
            GhostPlaybackState state = Ghost(1f, out DeployableGhostInfo info);
            Consume(state, new List<PartEvent> { Doors(50.0, open: true), Limit(100.0, 0.7f) });
            Assert.False(info.transitionActive);
            Assert.Equal(1f, info.deployFraction);
            Assert.Equal((double)PoseAt(WholeClip(), 0.3f), OpenEnd(info), 4);
            Assert.Equal(3.0, info.extendMotionSeconds, 4);
        }

        [Fact]
        public void DraggedShut_TheGhostIsShut_AndKeepsItsOpenEnd()
        {
            GhostPlaybackState state = Ghost(0.45f, out DeployableGhostInfo info);
            Consume(state, new List<PartEvent>
            {
                Doors(50.0, open: true), Limit(100.0, 1f), Doors(100.0, open: false),
            });
            Assert.False(info.transitionActive);
            Assert.False(info.currentDeployed);
            Assert.Equal(0f, info.deployFraction);
            Assert.False(info.limit.moved);
        }

        [Fact]
        public void AMotionInFlight_EndsAtTheMove()
        {
            GhostPlaybackState state = Ghost(1f, out DeployableGhostInfo info);
            Consume(state, new List<PartEvent> { Doors(50.0, open: true) });
            Assert.True(info.transitionActive);
            Assert.Contains(info, state.activeDeployableTransitions);
            GhostPlaybackLogic.ApplyDeployLimitEvent(state, Limit(48.0, 0.5f));
            Assert.False(info.transitionActive);
            Assert.True(double.IsNaN(info.transitionEventUT));
            Assert.Empty(state.activeDeployableTransitions);
        }

        [Fact]
        public void AMove_IsTheFloorOfTheMotionAfterIt()
        {
            List<EndMarkedDeployEntry> schedule = GhostPlaybackLogic.BuildEndMarkedDeploySchedule(new List<PartEvent>
            {
                Doors(50.0, open: true), Limit(100.0, 0.2f), Doors(100.0, open: true), Limit(105.0, 0.3f),
                Doors(106.0, open: false),
            });
            // The levels are no entries of their own: nothing moves up to them.
            Assert.Equal(new[] { 0, 2, 4 }, schedule.Select(e => e.eventIndex));
            Assert.Equal(new[] { double.NaN, 100.0, 105.0 }, schedule.Select(e => e.floorUT));
            Assert.Equal(new[] { double.NaN, 100.0, 105.0 }, schedule.Select(e => e.moduleFloorUT));
        }

        [Fact]
        public void TheLookAhead_CoversTheWholeClip()
        {
            Ghost(0.2f, out DeployableGhostInfo info);
            Assert.Equal(2.0, info.extendMotionSeconds, 4);
            Assert.Equal(10.0, GhostPlaybackLogic.ComputeEndMarkedHorizonSeconds(
                new Dictionary<uint, DeployableGhostInfo> { [Pid] = info }), 4);
        }

        [Fact]
        public void AReplayThatStartsOver_HasTheBuiltLimitAgain()
        {
            GhostPlaybackState state = Ghost(0.45f, out DeployableGhostInfo info);
            List<DeployableTransformState> built = info.transforms;
            for (int cycle = 0; cycle < 2; cycle++)
            {
                Consume(state, new List<PartEvent>
                {
                    Limit(100.0, 0.2f), Doors(100.0, open: true), Limit(110.0, 0.7f),
                });
                Assert.NotSame(built, info.transforms);
                Assert.Equal((double)PoseAt(WholeClip(), 0.3f), OpenEnd(info), 4);
                GhostPlaybackLogic.RestoreBuiltDeployLimits(state);
                Assert.Same(built, info.transforms);
                Assert.Equal(4.5, info.extendMotionSeconds, 4);
                Assert.Equal(4.5, info.retractMotionSeconds, 4);
                Assert.Equal(1f, info.deployFraction);
                Assert.False(info.limit.moved);
            }
        }

        [Fact]
        public void OnAPartWithSeveralClips_OnlyTheNamedOneMoves()
        {
            GhostPlaybackState state = Ghost(1f, out DeployableGhostInfo bay);
            Ghost(1f, out DeployableGhostInfo other);
            bay.cargoBay = true;
            bay.moduleIndex = 0;
            other.moduleIndex = 2;
            other.limit.closedTime = 0f;
            bay.clips = other.clips = new List<DeployableGhostInfo> { bay, other };
            GhostPlaybackLogic.ApplyDeployLimitEvent(state, Limit(10.0, 0.6f));
            Assert.True(bay.limit.moved);
            Assert.False(other.limit.moved);
            GhostPlaybackLogic.ApplyDeployLimitEvent(state, Limit(20.0, 0.9f, midx: 2));
            Assert.Equal((double)PoseAt(WholeClip(), 0.9f), OpenEnd(other), 4);
            GhostPlaybackLogic.RestoreBuiltDeployLimits(state);
            Assert.False(bay.limit.moved || other.limit.moved);
        }

        [Fact]
        public void TheColoursOfTheClip_StopWithIt()
        {
            GhostPlaybackState state = Ghost(1f, out DeployableGhostInfo info);
            info.colors = new List<DeployableColorState>
            {
                new DeployableColorState { stowed = new Color(0f, 0f, 0f, 1f), deployed = Color.white, clipEnd = Color.white },
            };
            GhostPlaybackLogic.SetDeployLimitTravel(info, 0.25f);
            Assert.Equal(0.25, info.colors[0].deployed.r, 5);
            GhostPlaybackLogic.SetDeployLimitTravel(info, 0.5f);
            Assert.Equal(0.5, info.colors[0].deployed.r, 5);
            info.colors = null;
        }

        [Fact]
        public void AGhostWithoutTheSlider_SaysWhy()
        {
            Assert.Equal(GhostPartEventOutcome.NoFamilyState,
                GhostPlaybackLogic.ApplyDeployLimitEvent(new GhostPlaybackState(), Limit(1.0, 0.5f)));
            GhostPlaybackState state = Ghost(1f, out DeployableGhostInfo info);
            Assert.Equal(GhostPartEventOutcome.NoInfoForPart,
                GhostPlaybackLogic.ApplyDeployLimitEvent(state, Limit(1.0, 0.5f, pid: 7u)));
            info.limit = null;
            Assert.Equal(GhostPartEventOutcome.NoResolvedVisual,
                GhostPlaybackLogic.ApplyDeployLimitEvent(state, Limit(1.0, 0.5f)));
        }

        // ---- kept by a cut and a save ------------------------------------------

        [Fact]
        public void ACutRecording_SeedsTheLastLevelOfEachClip_BeforeTheDoors()
        {
            List<PartEvent> seeds = RecordingOptimizer.BuildTransientStateSeeds(new List<PartEvent>
            {
                Limit(10.0, 0.8f), Doors(10.0, open: true), Limit(15.0, 0.4f, midx: 2), Limit(20.0, 0.2f),
                Doors(25.0, open: false), Limit(40.0, 0.9f),
            }, 30.0);
            Assert.Equal(new[]
            {
                (PartEventType.DeployLimitSet, 2, 0.4f), (PartEventType.DeployLimitSet, Bay, 0.2f),
                (PartEventType.CargoBayClosed, 0, 0f),
            }, seeds.Select(s => (s.eventType, s.moduleIndex, s.value)));
            Assert.All(seeds, s => Assert.Equal(30.0, s.ut));

            // The second half starts from the old snapshot; the seeds put it where the first half ended.
            GhostPlaybackState state = Ghost(0.45f, out DeployableGhostInfo info);
            Consume(state, seeds.Where(s => s.moduleIndex != 2).ToList());
            Assert.False(info.currentDeployed);
            Assert.Equal(0f, GhostPlaybackLogic.ActiveTransitionFractionAt(info, 30.0, out bool complete));
            Assert.True(complete);
            Assert.Equal((double)PoseAt(WholeClip(), 0.8f), OpenEnd(info), 4);
        }

        [Fact]
        public void TheBinarySidecar_KeepsTheLevel()
        {
            var rec = new Recording { RecordingId = "limit" };
            rec.PartEvents.Add(Limit(10.0, 0.2f));
            string path = Path.Combine(Path.GetTempPath(), "parsek-limit-" + Guid.NewGuid().ToString("N") + ".prec");
            try
            {
                TrajectorySidecarBinary.Write(path, rec, sidecarEpoch: 1);
                Assert.True(TrajectorySidecarBinary.TryProbe(path, out TrajectorySidecarProbe probe));
                var read = new Recording { RecordingId = "limit" };
                TrajectorySidecarBinary.Read(path, read, probe);
                Assert.Equal((10.0, PartEventType.DeployLimitSet, 0.2f, Bay), read.PartEvents
                    .Select(e => (e.ut, e.eventType, e.value, e.moduleIndex)).Single());
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Fact]
        public void ASwitchedToShip_IsNotChangedByALimitSetBefore()
        {
            var owner = new Recording { ExplicitStartUT = 100.0, ExplicitEndUT = 200.0 };
            var passive = new SwitchSegmentNoOpClassifier.PassiveSignalTally();
            Assert.False(SwitchSegmentNoOpClassifier.IsMeaningfulPartEvent(Limit(100.02, 0.2f), owner, ref passive));
            Assert.Equal(1, passive.StateSeeds);
            Assert.True(SwitchSegmentNoOpClassifier.IsMeaningfulPartEvent(Limit(150.0, 0.2f), owner, ref passive));
            Assert.False(GhostingTriggerClassifier.IsGhostingTrigger(PartEventType.DeployLimitSet));
        }
    }
}
