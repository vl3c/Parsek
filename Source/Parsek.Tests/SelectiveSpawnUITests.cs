using System.Collections.Generic;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    [Collection("Sequential")]
    public class SelectiveSpawnUITests : System.IDisposable
    {
        private const double Radius = 250.0;
        private const double MaxRelSpeed = 2.0;
        private readonly List<string> logLines = new List<string>();

        public SelectiveSpawnUITests()
        {
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            // Default to Earth time for existing tests
            SelectiveSpawnUI.KerbinTimeOverrideForTesting = false;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            SelectiveSpawnUI.KerbinTimeOverrideForTesting = null;
        }

        // ── ComputeRelativeSpeed ──

        [Fact]
        public void ComputeRelativeSpeed_StationKeeping_ReturnsZero()
        {
            // Same relative offset at both samples: ghost and active vessel moved together.
            var prevActive = new Vector3d(1000, 0, 0);
            var prevGhost = new Vector3d(1100, 0, 0);
            var nowActive = new Vector3d(1500, 200, 0);  // both translated by (500, 200, 0)
            var nowGhost = new Vector3d(1600, 200, 0);
            double rel = SelectiveSpawnUI.ComputeRelativeSpeed(
                nowActive, nowGhost, prevActive, prevGhost,
                dt: 1.5f, minDt: 0.5f, maxDt: 5.0f);
            Assert.Equal(0.0, rel, precision: 6);
        }

        [Fact]
        public void ComputeRelativeSpeed_FrameShift_Cancels()
        {
            // Floating-origin shift: same uniform offset added to all four positions.
            // Relative geometry preserved -> relative speed should still be zero.
            var prevActive = new Vector3d(0, 0, 0);
            var prevGhost = new Vector3d(50, 0, 0);
            var shift = new Vector3d(1e6, -2e6, 5e5);
            var nowActive = prevActive + shift;
            var nowGhost = prevGhost + shift;
            double rel = SelectiveSpawnUI.ComputeRelativeSpeed(
                nowActive, nowGhost, prevActive, prevGhost,
                dt: 1.5f, minDt: 0.5f, maxDt: 5.0f);
            Assert.Equal(0.0, rel, precision: 6);
        }

        [Fact]
        public void ComputeRelativeSpeed_ApproachingAt3MperS_Returns3()
        {
            // Active stationary; ghost moves 4.5 m closer along x over 1.5s -> 3 m/s.
            var prevActive = new Vector3d(0, 0, 0);
            var prevGhost = new Vector3d(100, 0, 0);
            var nowActive = new Vector3d(0, 0, 0);
            var nowGhost = new Vector3d(95.5, 0, 0);
            double rel = SelectiveSpawnUI.ComputeRelativeSpeed(
                nowActive, nowGhost, prevActive, prevGhost,
                dt: 1.5f, minDt: 0.5f, maxDt: 5.0f);
            Assert.Equal(3.0, rel, precision: 6);
        }

        [Fact]
        public void ComputeRelativeSpeed_DtTooShort_ReturnsInfinity()
        {
            double rel = SelectiveSpawnUI.ComputeRelativeSpeed(
                Vector3d.zero, Vector3d.zero, Vector3d.zero, Vector3d.zero,
                dt: 0.1f, minDt: 0.5f, maxDt: 5.0f);
            Assert.Equal(double.PositiveInfinity, rel);
        }

        [Fact]
        public void ComputeRelativeSpeed_DtTooLong_ReturnsInfinity()
        {
            // Stale sample (e.g. after time warp / scene change) — must reject.
            double rel = SelectiveSpawnUI.ComputeRelativeSpeed(
                Vector3d.zero, Vector3d.zero, Vector3d.zero, Vector3d.zero,
                dt: 10f, minDt: 0.5f, maxDt: 5.0f);
            Assert.Equal(double.PositiveInfinity, rel);
        }

        [Fact]
        public void ComputeRelativeSpeed_NegativeDt_ReturnsInfinity()
        {
            double rel = SelectiveSpawnUI.ComputeRelativeSpeed(
                Vector3d.zero, Vector3d.zero, Vector3d.zero, Vector3d.zero,
                dt: -1f, minDt: 0.5f, maxDt: 5.0f);
            Assert.Equal(double.PositiveInfinity, rel);
        }

        // ── FindNextSpawnCandidate ──

        [Fact]
        public void FindNextSpawnCandidate_ReturnsEarliestFuture()
        {
            var candidates = new List<NearbySpawnCandidate>
            {
                new NearbySpawnCandidate { recordingIndex = 0, vesselName = "A", endUT = 300 },
                new NearbySpawnCandidate { recordingIndex = 1, vesselName = "B", endUT = 150 },
                new NearbySpawnCandidate { recordingIndex = 2, vesselName = "C", endUT = 200 }
            };

            var result = SelectiveSpawnUI.FindNextSpawnCandidate(candidates, 100, Radius, MaxRelSpeed);

            Assert.NotNull(result);
            Assert.Equal("B", result.Value.vesselName);
        }

        // The soonest moment wins, a departure or a spawn; a departure within the 15 s its Warp stops
        // before it is no moment to warp to.
        [Theory]
        [InlineData(1500.0, 2000.0, "Leaves")]
        [InlineData(3000.0, 2000.0, "Spawns")]
        [InlineData(500.0, 3000.0, "Spawns")]
        [InlineData(1010.0, 3000.0, "Spawns")]
        public void FindNextSpawnCandidate_WeighsADepartureAgainstASpawn(double departureUT, double endUT, string expected)
        {
            var candidates = new List<NearbySpawnCandidate>
            {
                new NearbySpawnCandidate { vesselName = "Leaves", endUT = 5000, willDepart = true, departureUT = departureUT },
                new NearbySpawnCandidate { vesselName = "Spawns", endUT = endUT },
            };
            Assert.Equal(expected, SelectiveSpawnUI.FindNextSpawnCandidate(
                candidates, 1000, Radius, MaxRelSpeed).Value.vesselName);
        }

        [Fact]
        public void TerminalSurfaceBody_ReadsTheEndPosition()
        {
            var rec = new Recording { TerminalPosition = new SurfacePosition { body = "Mun" }, EndpointBodyName = "Kerbin" };
            Assert.Equal("Mun", ShipDepartureFinder.TerminalSurfaceBody(rec));
            Assert.Null(ShipDepartureFinder.TerminalSurfaceBody(new Recording()));
        }

        // catches: Warp to Next Spawn jumping to a Leaves row whose own Warp is greyed.
        [Fact]
        public void FindNextSpawnCandidate_SkipsALeavesRowWhoseMoveIsRefused()
        {
            var candidates = new List<NearbySpawnCandidate>
            {
                new NearbySpawnCandidate { vesselName = "Refused", endUT = 900, willDepart = true,
                    departureUT = 150, moveRefusal = MoveRefusal.DestinationTaken },
                new NearbySpawnCandidate { vesselName = "Moves", endUT = 900, willDepart = true,
                    departureUT = 250 },
                new NearbySpawnCandidate { vesselName = "Ready", endUT = 300 }
            };

            var result = SelectiveSpawnUI.FindNextSpawnCandidate(candidates, 100, Radius, MaxRelSpeed);

            Assert.NotNull(result);
            Assert.Equal("Moves", result.Value.vesselName);
        }

        [Fact]
        public void FindNextSpawnCandidate_AllPast_ReturnsNull()
        {
            var candidates = new List<NearbySpawnCandidate>
            {
                new NearbySpawnCandidate { endUT = 50 },
                new NearbySpawnCandidate { endUT = 80 }
            };

            Assert.Null(SelectiveSpawnUI.FindNextSpawnCandidate(candidates, 100, Radius, MaxRelSpeed));
        }

        [Fact]
        public void FindNextSpawnCandidate_Empty_ReturnsNull()
        {
            Assert.Null(SelectiveSpawnUI.FindNextSpawnCandidate(
                new List<NearbySpawnCandidate>(), 100, Radius, MaxRelSpeed));
        }

        [Fact]
        public void FindNextSpawnCandidate_Null_ReturnsNull()
        {
            Assert.Null(SelectiveSpawnUI.FindNextSpawnCandidate(null, 100, Radius, MaxRelSpeed));
        }

        [Fact]
        public void FindNextSpawnCandidate_EndUTEqualsCurrentUT_ReturnsNull()
        {
            var candidates = new List<NearbySpawnCandidate>
            {
                new NearbySpawnCandidate { endUT = 100 }
            };

            Assert.Null(SelectiveSpawnUI.FindNextSpawnCandidate(candidates, 100, Radius, MaxRelSpeed));
        }

        [Fact]
        public void FindNextSpawnCandidate_FarButSlow_SkippedInFavorOfInnerCandidate()
        {
            // Slow ghost at 500m sits inside the wider "show in list" envelope but outside the
            // 250m FF radius — the bottom-bar "Warp to Next Spawn" must not pick it.
            // The closer slow ghost (within both gates) wins even though its endUT is later.
            var candidates = new List<NearbySpawnCandidate>
            {
                new NearbySpawnCandidate
                {
                    vesselName = "FarSlow",
                    distance = 500,        // > Radius (250)
                    relativeSpeed = 0.5,   // <= MaxRelSpeed
                    endUT = 200            // earlier
                },
                new NearbySpawnCandidate
                {
                    vesselName = "NearSlow",
                    distance = 100,        // <= Radius
                    relativeSpeed = 0.5,
                    endUT = 400            // later
                }
            };

            var result = SelectiveSpawnUI.FindNextSpawnCandidate(candidates, 100, Radius, MaxRelSpeed);

            Assert.NotNull(result);
            Assert.Equal("NearSlow", result.Value.vesselName);
        }

        [Fact]
        public void FindNextSpawnCandidate_OnlyFarSlowCandidate_ReturnsNull()
        {
            // Lone slow-but-distant ghost: window shows it (red distance text, FF disabled),
            // bottom-bar "Warp to Next Spawn" stays disabled.
            var candidates = new List<NearbySpawnCandidate>
            {
                new NearbySpawnCandidate
                {
                    vesselName = "FarSlow",
                    distance = 500,
                    relativeSpeed = 0.5,
                    endUT = 200
                }
            };

            Assert.Null(SelectiveSpawnUI.FindNextSpawnCandidate(candidates, 100, Radius, MaxRelSpeed));
        }

        // ── FormatNextSpawnTooltip ──

        [Fact]
        public void FormatNextSpawnTooltip_HasCandidate()
        {
            var cand = new NearbySpawnCandidate { vesselName = "Station", endUT = 200 };

            string result = SelectiveSpawnUI.FormatNextSpawnTooltip(cand, 100);

            Assert.Equal("Warps to when Station becomes real, in 1m 40s.", result);
        }

        [Fact]
        public void FormatNextSpawnTooltip_DepartingCandidate_UsesDepartAction()
        {
            var cand = new NearbySpawnCandidate
            {
                vesselName = "Station",
                endUT = 400,
                willDepart = true,
                departureUT = 220
            };

            string result = SelectiveSpawnUI.FormatNextSpawnTooltip(cand, 100);

            // S1: the warp lands just before it leaves, and it does not spawn here.
            Assert.Equal(
                "Warps to just before Station leaves in 2m 0s; it does not spawn here.",
                result);
        }

        [Fact]
        public void FormatNextSpawnTooltip_NullCandidate()
        {
            string result = SelectiveSpawnUI.FormatNextSpawnTooltip(null, 100);
            Assert.Equal("No craft here can be warped to right now; its row says why.", result);
            Assert.True(result.Length <= TooltipEchoBox.BudgetChars(
                SpawnControlUI.DefaultWindowWidth, TooltipEchoBox.SingleLine), result);
        }

        // Every row that greys Warp to Next Spawn has a greyed Warp button that says why. A
        // Ready row whose move is refused says so there only: its Status hover reads as fine.
        [Theory]
        [InlineData(100, 0.5, 200, (int)MoveRefusal.DestinationTaken, "Can't warp: the spot beside Tug is taken then")]
        [InlineData(100, 0.5, 90, (int)MoveRefusal.None, "has passed")]
        [InlineData(100, 8.0, 200, (int)MoveRefusal.None, "relative speed")]
        [InlineData(300, 0.5, 200, (int)MoveRefusal.None, "")]
        public void NoNextSpawn_EveryRowSaysWhyOnItsWarpButton(
            double distance, double speed, double endUT, int refusal, string why)
        {
            var c = new NearbySpawnCandidate
            {
                vesselName = "Tug", distance = distance, relativeSpeed = speed, endUT = endUT,
                moveRefusal = (MoveRefusal)refusal
            };
            Assert.Null(SelectiveSpawnUI.FindNextSpawnCandidate(
                new List<NearbySpawnCandidate> { c }, 100, 250, 2));

            var row = SpawnControlPresentation.BuildRowPresentation(c, 100, 250, 2, _ => "D");

            Assert.False(row.WarpButtonEnabled);
            Assert.NotEmpty(row.WarpButtonDisabledReason);
            Assert.Contains(why, row.WarpButtonDisabledReason);
            if (c.moveRefusal != MoveRefusal.None)
            {
                Assert.Equal(SpawnCandidateStatus.Ready, row.Status);
                Assert.DoesNotContain("Can't warp", row.StatusHover);
            }
        }

        [Fact]
        public void WarpToNextTooltip_NamesTheBlockThatGreysTheButton()
        {
            var next = new NearbySpawnCandidate { vesselName = "Station", endUT = 160 };
            // The drone's block wins, with or without a craft to warp to.
            Assert.Equal(CameraDroneIdentity.BlockedHoverText,
                SpawnControlUI.ResolveWarpToNextTooltip(true, next, 100));
            Assert.Equal(CameraDroneIdentity.BlockedHoverText,
                SpawnControlUI.ResolveWarpToNextTooltip(true, null, 100));
            Assert.Equal(SelectiveSpawnUI.FormatNextSpawnTooltip(null, 100),
                SpawnControlUI.ResolveWarpToNextTooltip(false, null, 100));
            Assert.Contains("Station", SpawnControlUI.ResolveWarpToNextTooltip(false, next, 100));
        }

        // --- Proximity screen message ---

        [Fact]
        public void FormatProximityNotification_NamesTheWindow()
        {
            var cand = new NearbySpawnCandidate { vesselName = "Kerbal X" };

            Assert.Equal(
                "Nearby craft: Kerbal X. Open the Real Spawn Control window to fast forward and interact.",
                SelectiveSpawnUI.FormatProximityNotification(cand, 100));
        }

        // Bugs: a same-body orbit change read "departs to maneuver", and a craft orbiting Kerbin that
        // will land read "departs to Kerbin".
        [Theory]
        [InlineData((int)DepartureKind.OtherBody, "Mun", "for Mun")]
        [InlineData((int)DepartureKind.NewOrbit, "Kerbin", "for a new orbit")]
        [InlineData((int)DepartureKind.Landing, "Kerbin", "to land on Kerbin")]
        public void FormatProximityNotification_Departing_SaysWhereTo(int kind, string body, string words)
        {
            var cand = new NearbySpawnCandidate
            {
                vesselName = "Kerbal X",
                willDepart = true,
                departureUT = 220,
                departureKind = (DepartureKind)kind,
                destination = body
            };

            Assert.Equal("Nearby craft: Kerbal X (leaves " + words + " in 2m 0s). Open Real Spawn Control.",
                SelectiveSpawnUI.FormatProximityNotification(cand, 100));
        }

        // --- Departure destination wording ---

        [Theory]
        [InlineData((int)DepartureKind.OtherBody, "Mun", "for Mun")]
        [InlineData((int)DepartureKind.OtherBody, null, "for another body")]
        [InlineData((int)DepartureKind.NewOrbit, "Kerbin", "for a new orbit")]
        [InlineData((int)DepartureKind.Landing, "Kerbin", "to land on Kerbin")]
        [InlineData((int)DepartureKind.Landing, null, "to land")]
        [InlineData((int)DepartureKind.Orbit, "Kerbin", "for orbit")]
        [InlineData((int)DepartureKind.OtherPlace, "Kerbin", "for another place")]
        [InlineData((int)DepartureKind.None, "Mun", "")]
        public void FormatDepartureDestination_IsPlayerWords(
            int kind, string body, string expected)
        {
            Assert.Equal(expected, SelectiveSpawnUI.FormatDepartureDestination((DepartureKind)kind, body));
        }

        // --- What the button and the list show (owner, 2026-12-31) ---

        [Theory]
        [InlineData(40.0, 0.0, true)]      // V beside the station
        [InlineData(150.0, 0.5, true)]     // too far to warp: listed, greyed
        [InlineData(200.0, 0.5, true)]     // exactly on the list radius
        [InlineData(200.5, 0.5, false)]
        [InlineData(100.0, 8.1, true)]     // too fast to warp: listed, greyed
        [InlineData(100.0, 20.0, true)]    // up to the list speed bound
        [InlineData(100.0, 20.1, false)]   // flying past
        [InlineData(100.0, double.PositiveInfinity, false)]
        public void IsListedCandidate_Within200MetresAnd20MetresPerSecond(
            double distance, double speed, bool listed)
        {
            Assert.Equal(listed, SelectiveSpawnUI.IsListedCandidate(
                distance, speed, ParsekFlight.NearbySpawnRadius, ParsekFlight.MaxListRelativeSpeed));
        }

        [Fact]
        public void TheOwnersLimits()
        {
            Assert.Equal(200.0, ParsekFlight.NearbySpawnRadius);
            Assert.Equal(20.0, ParsekFlight.MaxListRelativeSpeed);
            Assert.Equal(100.0, ParsekFlight.SpawnWarpRadius);
            Assert.Equal(1.0, ParsekFlight.MaxRelativeSpeed);
        }

        [Fact]
        public void NeverReal_HasNoWarpMoment_AndIsNeverTheNextSpawn()
        {
            var never = new NearbySpawnCandidate { vesselName = "Tanker", endUT = 200, neverReal = NeverRealReason.Recovered };
            Assert.Equal(double.PositiveInfinity, SelectiveSpawnUI.EffectiveWarpUT(never));
            Assert.Null(SelectiveSpawnUI.FindNextSpawnCandidate(
                new List<NearbySpawnCandidate> { never }, 100, Radius, MaxRelSpeed));
        }

        [Fact]
        public void EffectiveWarpUT_IsTheDepartureForALeavingCraft_TheSpawnOtherwise()
        {
            Assert.Equal(300, SelectiveSpawnUI.EffectiveWarpUT(new NearbySpawnCandidate
            {
                endUT = 5000, willDepart = true, departureUT = 300
            }));
            Assert.Equal(5000, SelectiveSpawnUI.EffectiveWarpUT(new NearbySpawnCandidate
            {
                endUT = 5000
            }));
        }
    }
}
