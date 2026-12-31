using System.Collections.Generic;
using System.Security;
using Parsek.Patches;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    [Collection("Sequential")]
    public class TrackingStationControlSurfaceUITests
    {
        [Fact]
        public void BuildGhostPopupText_UsesNativeMenuStatusLabels()
        {
            var selection = new TrackingStationGhostSelectionInfo(
                42u,
                "Ghost: Mun Return",
                1,
                "rec-popup",
                100.0,
                200.0,
                TerminalState.Landed,
                false,
                0u,
                hasRecording: true);

            string text = ParsekTrackingStation.BuildGhostPopupText(selection, currentUT: 250.0);

            Assert.Contains("Name: Mun Return", text);
            Assert.Contains("Recording: endpoint reached", text);
            Assert.Contains("End state: Landed", text);
            Assert.DoesNotContain("Ghost: Ghost:", text);
            Assert.DoesNotContain("Terminal", text);
        }

        [Fact]
        public void BuildGhostPopupText_NamesTheShipsTheWarpLoses_OnALineOfTheirOwn()
        {
            var selection = new TrackingStationGhostSelectionInfo(
                42u, "Mun Return", 1, "rec-popup", 100.0, 200.0, TerminalState.Landed, false, 0u, hasRecording: true);

            Assert.Equal(
                "Name: Mun Return\nRecording: before endpoint\nEnd state: Landed\nLost on the way: Probe 3 (hits Mun)",
                ParsekTrackingStation.BuildGhostPopupText(selection, 150.0, false, "Lost on the way: Probe 3 (hits Mun)"));
            Assert.Equal(
                ParsekTrackingStation.BuildGhostPopupText(selection, 150.0),
                ParsekTrackingStation.BuildGhostPopupText(selection, 150.0, false, ""));
        }

        [Fact]
        public void FormatGhostPopupVesselName_StripsStockGhostPrefixes()
        {
            Assert.Equal(
                "Mun Return",
                GhostMarkerPopup.FormatVesselName("Ghost: Ghost: Mun Return"));
            Assert.Equal("(ghost)", GhostMarkerPopup.FormatVesselName("Ghost: "));
        }

        [Fact]
        public void BuildGhostPopupText_BeforeEndpoint_ShowsStableEndpointStatus()
        {
            var selection = new TrackingStationGhostSelectionInfo(
                0u,
                "Plane Ghost",
                2,
                "rec-atmo",
                10.0,
                25.5,
                TerminalState.Destroyed,
                false,
                0u,
                hasRecording: true);

            string text = ParsekTrackingStation.BuildGhostPopupText(selection, currentUT: 20.0);

            Assert.Contains("Recording: before endpoint", text);
            Assert.Contains("End state: Destroyed", text);
        }

        [Fact]
        public void BuildMaterializeButtonLabel_FastForwardMaterialize_ShowsLiveWarpDuration()
        {
            var selection = new TrackingStationGhostSelectionInfo(
                0u,
                "Plane Ghost",
                2,
                "rec-atmo",
                10.0,
                85.5,
                TerminalState.Destroyed,
                false,
                0u,
                hasRecording: true);
            var context = new TrackingStationGhostActionContext(
                hasGhostVessel: false,
                canFocus: true,
                canSetTarget: false,
                recordingIndex: 2,
                hasRecording: true,
                materializeEligible: false,
                materializeReason: GhostMapPresence.TrackingStationSpawnSkipBeforeEnd,
                alreadyMaterialized: false,
                materializeFastForwardEligible: true);

            string label = ParsekTrackingStation.BuildMaterializeButtonLabel(
                "Warp to Spawn",
                selection,
                context,
                currentUT: 20.0);

            Assert.Equal("Warp to Spawn (1m 5s)", label);
        }

        [Fact]
        public void BuildGhostPopupStatusPhase_ChangesAtEndpoint()
        {
            var selection = new TrackingStationGhostSelectionInfo(
                0u,
                "Plane Ghost",
                2,
                "rec-atmo",
                10.0,
                25.5,
                TerminalState.Destroyed,
                false,
                0u,
                hasRecording: true);

            Assert.Equal(
                "before-end",
                ParsekTrackingStation.BuildGhostPopupStatusPhase(selection, 25.4));
            Assert.Equal(
                "endpoint",
                ParsekTrackingStation.BuildGhostPopupStatusPhase(selection, 25.5));
        }

        [Fact]
        public void GhostPopup_OfALoopedReplay_SaysSoAndReopensWhenTheLoopStarts()
        {
            var selection = new TrackingStationGhostSelectionInfo(
                42u, "Ghost: Mun Return", 1, "rec-popup", 100.0, 200.0,
                TerminalState.Landed, false, 0u, hasRecording: true);

            Assert.Contains("Recording: looped replay",
                ParsekTrackingStation.BuildGhostPopupText(selection, 250.0, loopReplay: true));
            Assert.Contains("Recording: endpoint reached",
                ParsekTrackingStation.BuildGhostPopupText(selection, 250.0));
            Assert.Equal("loop-replay",
                ParsekTrackingStation.BuildGhostPopupStatusPhase(selection, 250.0, loopReplay: true));
            Assert.NotEqual("loop-replay",
                ParsekTrackingStation.BuildGhostPopupStatusPhase(selection, 250.0));
        }

        [Fact]
        public void FormatAtmosphericMarkerStockActionLockLine_IncludesDisabledButtonsAndClearError()
        {
            string line = ParsekTrackingStation.FormatAtmosphericMarkerStockActionLockLine(
                clearedSelection: true,
                hadPreviousSelection: true,
                flyDisabled: true,
                deleteDisabled: false,
                recoverDisabled: true,
                clearError: "selectedVessel field not found",
                source: "atmospheric marker");

            Assert.Contains("clearedSelection=True", line);
            Assert.Contains("hadPreviousSelection=True", line);
            Assert.Contains("flyDisabled=True", line);
            Assert.Contains("deleteDisabled=False", line);
            Assert.Contains("recoverDisabled=True", line);
            Assert.Contains("clearError=selectedVessel field not found", line);
            Assert.Contains("source=atmospheric marker", line);
        }

        // Every close of Parsek's own clears the key first, so an open key with no popup is
        // stock's Esc. Without this the next frame opened the popup again.
        [Theory]
        [InlineData("ghost:42:before-end", false, true)]
        [InlineData("ghost:42:before-end", true, false)]
        [InlineData(null, false, false)]
        [InlineData(null, true, false)]
        public void WasGhostPopupClosedByStock_ReadsAnOpenKeyWithNoPopup(string key, bool popupOpen, bool expected)
        {
            Assert.Equal(expected, ParsekTrackingStation.WasGhostPopupClosedByStock(key, popupOpen));
        }

        [Fact]
        public void ShouldOpenSelectedGhostPopup_UsesSelectionIntent()
        {
            var popupSelection = new TrackingStationGhostSelectionInfo(
                42u,
                "Ghost: Icon",
                1,
                "rec-icon",
                0.0,
                10.0,
                TerminalState.Landed,
                false,
                0u,
                hasRecording: true,
                showPopup: true);
            var focusOnlySelection = new TrackingStationGhostSelectionInfo(
                43u,
                "Ghost: List",
                2,
                "rec-list",
                0.0,
                10.0,
                TerminalState.Landed,
                false,
                0u,
                hasRecording: true,
                showPopup: false);

            Assert.True(ParsekTrackingStation.ShouldOpenSelectedGhostPopup(popupSelection));
            Assert.False(ParsekTrackingStation.ShouldOpenSelectedGhostPopup(focusOnlySelection));
        }

        [Fact]
        public void PlacementPlan_RelativeSectionUsesBodyFixedPrimaryFrames()
        {
            var shadowFrames = new List<TrajectoryPoint>
            {
                Point(100.0, 1.0, 2.0, 1000.0),
                Point(110.0, 1.5, 2.5, 1200.0)
            };
            var rec = new Recording
            {
                RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion,
                TrackSections = new List<TrackSection>
                {
                    new TrackSection
                    {
                        referenceFrame = ReferenceFrame.Relative,
                        startUT = 100.0,
                        endUT = 110.0,
                        frames = new List<TrajectoryPoint>
                        {
                            Point(100.0, 500.0, 600.0, 700.0),
                            Point(110.0, 510.0, 610.0, 710.0)
                        },
                        bodyFixedFrames = shadowFrames
                    }
                }
            };

            int cache = -1;
            GhostMapPlacementResolver.PlacementPlan plan =
                GhostMapPlacementResolver.Plan(rec, 105.0, ref cache);

            Assert.Equal(GhostMapPlacementResolver.PlacementSource.Samples, plan.Source);
            Assert.Equal(GhostMapPlacementResolver.SampleFrames.BodyFixedShadow, plan.Frames);
            Assert.Equal(1.25, plan.Sampled.latitude, 6);
            Assert.Equal(2.25, plan.Sampled.longitude, 6);
        }

        [Fact]
        public void PlacementPlan_RelativeSectionWithoutBodyFixedPrimaryFailsClosed()
        {
            var rec = new Recording
            {
                Points = new List<TrajectoryPoint>
                {
                    Point(100.0, 1.0, 2.0, 1000.0),
                    Point(110.0, 1.5, 2.5, 1200.0)
                },
                TrackSections = new List<TrackSection>
                {
                    new TrackSection
                    {
                        referenceFrame = ReferenceFrame.Relative,
                        startUT = 100.0,
                        endUT = 110.0,
                        frames = new List<TrajectoryPoint>
                        {
                            Point(100.0, 500.0, 600.0, 700.0),
                            Point(110.0, 510.0, 610.0, 710.0)
                        }
                    }
                }
            };

            int cache = -1;
            GhostMapPlacementResolver.PlacementPlan plan =
                GhostMapPlacementResolver.Plan(rec, 105.0, ref cache);

            Assert.Equal(GhostMapPlacementResolver.PlacementSource.None, plan.Source);
            Assert.Equal(GhostMapPlacementResolver.PlacementRefusal.RelativeNotCovered, plan.Refusal);
            Assert.Equal("relative-body-fixed-primary-out-of-range",
                GhostMapPlacementResolver.DescribeRefusal(plan.Refusal));
        }

        [Fact]
        public void PlacementPlan_AfterRelativeSectionRejectsStaleBodyFixedPrimaryFrames()
        {
            // The Relative stretch runs to 130 but its body-fixed frames stop at 110: a UT
            // inside the stretch past the frames is refused, never clamped to the 110 frame.
            var shadowFrames = new List<TrajectoryPoint>
            {
                Point(100.0, 1.0, 2.0, 1000.0),
                Point(110.0, 1.5, 2.5, 1200.0)
            };
            var rec = new Recording
            {
                RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion,
                Points = new List<TrajectoryPoint>
                {
                    Point(100.0, 500.0, 600.0, 700.0),
                    Point(110.0, 510.0, 610.0, 710.0),
                    Point(130.0, 530.0, 630.0, 730.0)
                },
                TrackSections = new List<TrackSection>
                {
                    new TrackSection
                    {
                        referenceFrame = ReferenceFrame.Relative,
                        startUT = 100.0,
                        endUT = 130.0,
                        frames = new List<TrajectoryPoint>
                        {
                            Point(100.0, 500.0, 600.0, 700.0),
                            Point(110.0, 510.0, 610.0, 710.0),
                            Point(130.0, 530.0, 630.0, 730.0)
                        },
                        bodyFixedFrames = shadowFrames
                    }
                }
            };

            int cache = -1;
            GhostMapPlacementResolver.PlacementPlan plan =
                GhostMapPlacementResolver.Plan(rec, 120.0, ref cache);

            Assert.Equal(GhostMapPlacementResolver.PlacementSource.None, plan.Source);
            Assert.Equal(GhostMapPlacementResolver.PlacementRefusal.RelativeNotCovered, plan.Refusal);
            Assert.Equal("relative-body-fixed-primary-out-of-range",
                GhostMapPlacementResolver.DescribeRefusal(plan.Refusal));
        }

        [Fact]
        public void PlacementPlan_BeforeRelativeSectionWithoutShadowFailsClosed()
        {
            // A body-fixed point at 90 before a Relative stretch 100-110 with no body-fixed
            // frames: a UT between them brackets a Relative endpoint, whose lat/lon/alt are
            // anchor-local metres, so it is refused rather than read as a surface position.
            var rec = new Recording
            {
                Points = new List<TrajectoryPoint>
                {
                    Point(90.0, 0.5, 1.5, 900.0),
                    Point(100.0, 500.0, 600.0, 700.0),
                    Point(110.0, 510.0, 610.0, 710.0)
                },
                TrackSections = new List<TrackSection>
                {
                    new TrackSection
                    {
                        referenceFrame = ReferenceFrame.Relative,
                        startUT = 100.0,
                        endUT = 110.0,
                        frames = new List<TrajectoryPoint>
                        {
                            Point(100.0, 500.0, 600.0, 700.0),
                            Point(110.0, 510.0, 610.0, 710.0)
                        }
                    }
                }
            };

            int cache = -1;
            GhostMapPlacementResolver.PlacementPlan plan =
                GhostMapPlacementResolver.Plan(rec, 95.0, ref cache);

            Assert.Equal(GhostMapPlacementResolver.PlacementSource.None, plan.Source);
            Assert.Equal(
                GhostMapPlacementResolver.PlacementRefusal.RelativeEndpointWithoutShadow, plan.Refusal);
        }

        [Fact]
        public void PlacementPlan_OrbitalCheckpointFailsClosed()
        {
            var rec = new Recording
            {
                Points = new List<TrajectoryPoint>
                {
                    Point(100.0, 1.0, 2.0, 1000.0),
                    Point(110.0, 1.5, 2.5, 1200.0)
                },
                TrackSections = new List<TrackSection>
                {
                    new TrackSection
                    {
                        referenceFrame = ReferenceFrame.OrbitalCheckpoint,
                        startUT = 100.0,
                        endUT = 110.0,
                        checkpoints = new List<OrbitSegment>()
                    }
                }
            };

            int cache = -1;
            GhostMapPlacementResolver.PlacementPlan plan =
                GhostMapPlacementResolver.Plan(rec, 105.0, ref cache);

            Assert.Equal(GhostMapPlacementResolver.PlacementSource.None, plan.Source);
            Assert.Equal(GhostMapPlacementResolver.PlacementRefusal.CheckpointSection, plan.Refusal);
            Assert.Equal("checkpoint-section", GhostMapPlacementResolver.DescribeRefusal(plan.Refusal));
        }

        /// <summary>Why a clicked replay marker cannot be found by the live time: outside the
        /// original flight the resolver refuses, so the camera takes the marker's drawn place.</summary>
        [Fact]
        public void ReplayMarker_IsNotPlacedByTheLiveTime()
        {
            var rec = new Recording { RecordingId = "loop", VesselName = "Loop" };
            rec.Points.Add(new TrajectoryPoint { ut = 100, bodyName = "Kerbin", altitude = 1000 });
            rec.Points.Add(new TrajectoryPoint { ut = 200, bodyName = "Kerbin", altitude = 9000 });
            int cache = -1;
            Assert.Equal(GhostMapPlacementResolver.PlacementRefusal.None,
                GhostMapPlacementResolver.Plan(rec, 150.0, ref cache).Refusal);
            Assert.Equal(GhostMapPlacementResolver.PlacementRefusal.OutsideRecording,
                GhostMapPlacementResolver.Plan(rec, 5000.0, ref cache).Refusal);
            Assert.False(ParsekTrackingStation.IsMarkerOnLiveClock(150.0, 5000.0));
            Assert.True(ParsekTrackingStation.IsMarkerOnLiveClock(150.0, 150.0));
        }

        [Theory]
        [InlineData(10, 10, false, (int)ParsekTrackingStation.MarkerFocusSource.DrawnMarker)]
        [InlineData(11, 10, false, (int)ParsekTrackingStation.MarkerFocusSource.DrawnMarker)]
        [InlineData(11, 10, true, (int)ParsekTrackingStation.MarkerFocusSource.DrawnMarker)]
        [InlineData(12, 10, true, (int)ParsekTrackingStation.MarkerFocusSource.RecordingAtLiveTime)]
        [InlineData(12, 10, false, (int)ParsekTrackingStation.MarkerFocusSource.HoldLastDrawn)]
        [InlineData(1, int.MinValue, false, (int)ParsekTrackingStation.MarkerFocusSource.HoldLastDrawn)]
        public void MarkerFocus_FollowsTheDrawnMarker(int frame, int drawnFrame, bool liveClock, int expected)
            => Assert.Equal(expected, (int)ParsekTrackingStation.DecideMarkerFocusSource(
                frame, drawnFrame, liveClock));

        [Theory]
        [InlineData(EventType.Repaint, false, true)]
        [InlineData(EventType.MouseDown, false, true)]
        [InlineData(EventType.MouseUp, false, true)]
        [InlineData(EventType.MouseDown, true, false)]
        [InlineData(EventType.MouseUp, true, false)]
        [InlineData(EventType.Layout, false, false)]
        public void ShouldProcessAtmosphericMarkerEvent_OnlyPassesAllowedCases(
            EventType eventType,
            bool pointerOverParsekWindow,
            bool expected)
        {
            Assert.Equal(
                expected,
                ParsekTrackingStation.ShouldProcessAtmosphericMarkerEvent(
                    eventType,
                    pointerOverParsekWindow));
        }

        [Theory]
        [InlineData(EventType.MouseDown, true, true)]
        [InlineData(EventType.MouseUp, true, true)]
        [InlineData(EventType.Repaint, true, false)]
        [InlineData(EventType.MouseDown, false, false)]
        [InlineData(EventType.Layout, true, false)]
        public void ShouldBlockAtmosphericMarkerClickForGhostPopup_OnlyBlocksClickEvents(
            EventType eventType,
            bool pointerOverGhostPopup,
            bool expected)
        {
            Assert.Equal(
                expected,
                GhostMarkerPopup.ShouldBlockMarkerClick(
                    eventType,
                    pointerOverGhostPopup));
        }

        // The ghost popup must survive the click that opened it. It anchors
        // just below the cursor, so the cursor sits outside the popup rect;
        // dismissing on the opening click's release was why the menu only
        // stayed visible while the button was held. Dismiss only on a fresh
        // outside press once the arm window has elapsed.
        [Theory]
        [InlineData(10, true, false, true)]    // armed + fresh outside press -> dismiss
        [InlineData(10, false, false, false)]  // armed, no press this frame -> stay (opening release ignored)
        [InlineData(10, true, true, false)]    // armed + press, but over popup -> stay
        [InlineData(5, true, false, true)]     // exact arm-window boundary (< 5 is false at 5) -> dismiss
        [InlineData(4, true, false, false)]    // one frame inside the arm window -> stay
        [InlineData(2, true, false, false)]    // within arm window -> stay (opening press ignored)
        [InlineData(0, true, false, false)]    // open frame -> stay
        public void ShouldDismissGhostPopupOnOutsideClick_OnlyOnFreshArmedOutsidePress(
            int framesSinceOpen,
            bool freshClickThisFrame,
            bool mouseOverPopup,
            bool expected)
        {
            Assert.Equal(
                expected,
                GhostMarkerPopup.ShouldDismissOnOutsideClick(
                    framesSinceOpen,
                    freshClickThisFrame,
                    mouseOverPopup));
        }

        [Fact]
        public void IsPointerOverOpenWindow_RequiresOpenSizedRectContainingMouse()
        {
            Rect rect = new Rect(20f, 40f, 120f, 80f);
            Vector2 inside = new Vector2(60f, 70f);
            Vector2 outside = new Vector2(200f, 70f);

            Assert.True(ParsekUI.IsPointerOverOpenWindow(true, rect, inside));
            Assert.False(ParsekUI.IsPointerOverOpenWindow(false, rect, inside));
            Assert.False(ParsekUI.IsPointerOverOpenWindow(true, default, inside));
            Assert.False(ParsekUI.IsPointerOverOpenWindow(true, rect, outside));
        }

        private static TrajectoryPoint Point(
            double ut,
            double latitude,
            double longitude,
            double altitude)
        {
            return new TrajectoryPoint
            {
                ut = ut,
                bodyName = "Kerbin",
                latitude = latitude,
                longitude = longitude,
                altitude = altitude
            };
        }
    }
}
