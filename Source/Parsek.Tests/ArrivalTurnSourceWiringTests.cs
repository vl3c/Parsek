using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Parsek;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// W1 landings PR C: the per-window arrival turn source rides the <see cref="GhostPlaybackLogic.LoopUnit"/>
    /// and every clock reader reads psi_N from it, so the extra wait S_N = psi_N / 360 * T_rot is the same in
    /// the span clock, the flight watch clock, the map / Tracking Station sample, the route delivery clock,
    /// the render manifest, the loop falls and the Missions countdown. No production unit carries a source
    /// yet; the cells inject a test-only answer through the source itself.
    ///
    /// <para>The ORACLE: with a constant turn psi, a unit with base hold W_0 and the source is the same clock
    /// as a unit with no source and base hold W_0' = (W_0 + S) mod T_rot, because
    /// W'_N = (W_N + S) mod T_rot = ((W_0 + S) - N * (cadence mod T_rot)) mod T_rot. So each reader of the
    /// turned unit must equal the same reader of the reference unit, and must differ from the unturned unit
    /// somewhere (the readers that cannot move by construction are named).</para>
    /// </summary>
    [Collection("Sequential")]
    public class ArrivalTurnSourceWiringTests : IDisposable
    {
        private const double Tol = 1e-6;

        // ArrivalAlignHoldTests' fixture: span [0,1000], cadence 2000, a 200 s hold at 600, T_rot 700.
        private const double SpanStart = 0.0, SpanEnd = 1000.0;
        private const double Cadence = 2000.0, Anchor = 0.0;
        private const double W0 = 200.0, HoldAt = 600.0, Trot = 700.0;

        // The launch-held variant: cadence 1500 leaves little slack, so the hold decides whether the
        // boundary overlap engages (secondary ghost vs early flip) on each loop.
        private const double LaunchCadence = 1500.0, LaunchAnchor = 300.0, Tsid = 650.0, SoiExit = 200.0;

        private const double Psi = 90.0;               // S = 175 s
        private static readonly double S = Psi / 360.0 * Trot;

        public ArrivalTurnSourceWiringTests()
        {
            ParsekLog.SuppressLogging = true;
            GhostPlaybackLogic.ResetForTesting();
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            GhostPlaybackLogic.ResetForTesting();
        }

        private static GhostPlaybackLogic.ArrivalTurnSource Source(Func<long, double> psi, string id = "xfer", ulong digest = 0xabcUL)
            => new GhostPlaybackLogic.ArrivalTurnSource(
                id, null, new Parsek.Reaim.ReaimMemberKey(id, true, digest), psi);

        private static GhostPlaybackLogic.LoopUnit Unit(
            double w0, GhostPlaybackLogic.ArrivalTurnSource source, bool launchHold = false)
        {
            double cadence = launchHold ? LaunchCadence : Cadence;
            double anchor = launchHold ? LaunchAnchor : Anchor;
            return new GhostPlaybackLogic.LoopUnit(
                0, new[] { 0 }, SpanStart, SpanEnd, cadence, anchor, cadence, null, null, null, null,
                loiterCuts: null,
                arrivalHoldSeconds: w0,
                arrivalHoldAtUT: HoldAt,
                arrivalAlignPeriodSeconds: Trot,
                launchBodyRotationPeriodSeconds: launchHold ? Tsid : double.NaN,
                launchHoldEngaged: launchHold,
                recordedSoiExitUT: launchHold ? SoiExit : double.NaN,
                arrivalTurnSource: source);
        }

        private static GhostPlaybackLogic.LoopUnitSet SetOf(GhostPlaybackLogic.LoopUnit unit) =>
            new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { [unit.OwnerIndex] = unit },
                unit.MemberIndices.ToDictionary(i => i, i => unit.OwnerIndex));

        // ---- the readers, each through its production entry point ----

        private delegate double[] Reader(GhostPlaybackLogic.LoopUnit unit, double ut);

        private static double B(bool b) => b ? 1.0 : 0.0;

        private static readonly Dictionary<string, Reader> Readers = new Dictionary<string, Reader>
        {
            // The span clock every scene entry point calls.
            ["span"] = (u, ut) =>
            {
                bool ok = GhostPlaybackLogic.TryComputeUnitLoopUT(u, ut, out double loopUT, out long cycle);
                return new[] { B(ok), loopUT, cycle };
            },
            // Flight: the engine's watch clock (the render call shares DecideUnitMemberRender with KSC).
            ["flight"] = (u, ut) =>
            {
                var engine = new GhostPlaybackEngine(positioner: null);
                engine.SetLoopUnits(SetOf(u));
                bool ok = engine.TryResolveUnitMemberPlaybackUT(
                    0, ut, SpanStart, SpanEnd, out double loopUT, out bool between);
                return new[] { B(ok), loopUT, B(between) };
            },
            // Map / Tracking Station: the per-member sample UT (DecideUnitMemberRender inside).
            ["map"] = (u, ut) =>
            {
                double sample = GhostPlaybackLogic.ResolveTrackingStationSampleUT(
                    0, SpanStart, SpanEnd, ut, SetOf(u), out bool hidden);
                return new[] { sample, B(hidden) };
            },
            // Route delivery clock.
            ["route"] = (u, ut) =>
            {
                bool ok = RouteLoopClock.TryGetRouteLoopState(u, ut, out double loopUT, out long c, out bool tail);
                return new[] { B(ok), loopUT, c, B(tail) };
            },
            // Render manifest: the full dual-clock frame, boundary-overlap secondary included.
            ["manifest"] = (u, ut) =>
            {
                GhostPlaybackLogic.SpanLoopFrame f = Parsek.MapRender.RenderCompositionRecorder.ComputeUnitClockFrame(in u, ut);
                return new[]
                {
                    B(f.Resolved), f.LoopUT, f.CycleIndex, B(f.IsInInterCycleTail),
                    B(f.HasSecondary), f.HasSecondary ? f.SecondaryLoopUT : 0.0, f.SecondaryCycleIndex,
                };
            },
            // Loop falls: the instant each cycle reaches the timing span's end.
            ["fall"] = (u, ut) =>
            {
                long cycle = (long)Math.Max(0.0, Math.Floor((ut - u.PhaseAnchorUT) / u.CadenceSeconds));
                bool ok = GhostPlaybackLogic.TryComputeCycleSpanEndLiveUT(u, cycle, out double live);
                return new[] { B(ok), live };
            },
            // Missions T-: the next launch instant (the launch advance's slack reads the hold).
            ["missions"] = (u, ut) => new[] { MissionsWindowUI.ComputeNextRelaunchUT(u, ut) },
            // Launch advance of the first instance.
            ["launch"] = (u, ut) => new[] { GhostPlaybackLogic.ComputeFirstLoopInstanceStartUT(u) },
        };

        // Readers that cannot move with the hold: the boundary-overlap launch advance is the raw per-loop
        // delta whatever the slack (ComputeBoundaryOverlapAdvanceSeconds returns rawDelta whenever the cap
        // bites), so the launch instants read the source and come out the same.
        private static readonly HashSet<string> HoldIndependent = new HashSet<string> { "missions", "launch" };

        // A reader that IGNORES the source: the scalar clock with every hold argument but the turn. The
        // oracle must red it, or the cells above prove nothing about the forwarding.
        private static double[] ScalarClockIgnoringTheSource(GhostPlaybackLogic.LoopUnit u, double ut)
        {
            bool ok = GhostPlaybackLogic.TryComputeSpanLoopUT(
                ut, u.PhaseAnchorUT, u.SpanStartUT, u.SpanEndUT, u.CadenceSeconds,
                out double loopUT, out long cycle, out _, u.RelaunchSchedule, u.LoiterCuts,
                u.ArrivalHoldSeconds, u.ArrivalHoldAtUT, u.ArrivalAlignPeriodSeconds,
                u.LaunchBodyRotationPeriodSeconds, u.LaunchHoldEngaged, u.RecordedSoiExitUT,
                u.ArrivalJointSecondaryPeriodSeconds, u.ArrivalJointSecondaryToleranceSeconds,
                u.ArrivalJointMaxWholeHoldPeriods);
            return new[] { B(ok), loopUT, cycle };
        }

        private static IEnumerable<double> SampleUTs(bool launchHold)
        {
            double cadence = launchHold ? LaunchCadence : Cadence;
            double anchor = launchHold ? LaunchAnchor : Anchor;
            for (double ut = anchor - 700.0; ut < anchor + 9.0 * cadence; ut += cadence / 37.0)
                yield return ut;
        }

        private static bool Same(double[] a, double[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
                if (Math.Abs(a[i] - b[i]) > Tol) return false;
            return true;
        }

        private static string Show(double[] v) => string.Join(",", v.Select(x => x.ToString("R")));

        // Mismatch count of reader(turned) against reader(reference), and how often reader(turned)
        // moved off reader(unturned).
        private static void Compare(
            Reader reader, bool launchHold, out int mismatches, out int moved, out string firstMismatch)
        {
            var turned = Unit(W0, Source(_ => Psi), launchHold);
            var reference = Unit((W0 + S) % Trot, null, launchHold);
            var unturned = Unit(W0, null, launchHold);
            mismatches = 0;
            moved = 0;
            firstMismatch = null;
            foreach (double ut in SampleUTs(launchHold))
            {
                double[] t = reader(turned, ut);
                double[] r = reader(reference, ut);
                if (!Same(t, r))
                {
                    mismatches++;
                    if (firstMismatch == null)
                        firstMismatch = "ut=" + ut.ToString("R") + " turned=" + Show(t) + " reference=" + Show(r);
                }
                if (!Same(t, reader(unturned, ut)))
                    moved++;
            }
        }

        // catches: a clock reader that drops the unit's arrival turn source (it then reads W_N while the
        // others read W'_N, and the drawn turned arrival lands off the recorded spot).
        [Theory]
        [InlineData("span", false)]
        [InlineData("flight", false)]
        [InlineData("map", false)]
        [InlineData("route", false)]
        [InlineData("manifest", false)]
        [InlineData("fall", false)]
        [InlineData("missions", false)]
        [InlineData("launch", false)]
        [InlineData("span", true)]
        [InlineData("flight", true)]
        [InlineData("map", true)]
        [InlineData("route", true)]
        [InlineData("manifest", true)]
        [InlineData("fall", true)]
        [InlineData("missions", true)]
        [InlineData("launch", true)]
        public void EveryReader_MovesWithTheSource_ExactlyAsTheShiftedHoldUnit(string reader, bool launchHold)
        {
            Compare(Readers[reader], launchHold, out int mismatches, out int moved, out string first);
            Assert.True(mismatches == 0, reader + " does not read the unit's turn source: " + first);
            if (HoldIndependent.Contains(reader))
                Assert.Equal(0, moved);
            else
                Assert.True(moved > 0, reader + " never moved with a 90 degree turn; the cell proves nothing");
        }

        // catches: an oracle that passes a reader which ignores the source (the failing-first half).
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AReaderThatIgnoresTheSource_IsCaughtByTheOracle(bool launchHold)
        {
            Compare(ScalarClockIgnoringTheSource, launchHold, out int mismatches, out _, out _);
            Assert.True(mismatches > 0);
        }

        // catches: the launch-held fixture leaving the turn invisible, so its oracle cases would pass on a
        // reader that ignores the source (the launch instant itself is hold-independent: the boundary-overlap
        // advance equals the raw delta, so only the frame after the hold moves).
        [Fact]
        public void LaunchHeldFixture_TheTurnMovesTheDualClockFrame()
        {
            var turned = Unit(W0, Source(_ => Psi), launchHold: true);
            var unturned = Unit(W0, null, launchHold: true);
            bool differs = false;
            foreach (double ut in SampleUTs(true))
            {
                var a = Parsek.MapRender.RenderCompositionRecorder.ComputeUnitClockFrame(in turned, ut);
                var b = Parsek.MapRender.RenderCompositionRecorder.ComputeUnitClockFrame(in unturned, ut);
                if (a.HasSecondary != b.HasSecondary || a.CycleIndex != b.CycleIndex
                    || a.IsInInterCycleTail != b.IsInInterCycleTail || Math.Abs(a.LoopUT - b.LoopUT) > Tol)
                    differs = true;
            }
            Assert.True(differs);
        }

        // ---- per-window psi: the hold each reader adds is W'_N = (W_N + psi_N / 360 * T) mod T ----

        // catches: a reader that applies the turn of the wrong window (one psi for the whole loop, or N-1).
        [Fact]
        public void PerWindowTurn_HoldIsWNPlusSN_ModTrot_InEveryWindow()
        {
            Func<long, double> psi = n => 37.0 * n - 200.0;
            var source = Source(psi);
            for (long n = 0; n <= 20; n++)
            {
                GhostPlaybackLogic.ResolveSpanLoopHoldsAndSlack(
                    SpanEnd - SpanStart, Cadence, n, Anchor, SpanStart, null,
                    W0, HoldAt, Trot, double.NaN, double.NaN, 0,
                    out _, out double turnedHold, source);
                double wN = GhostPlaybackLogic.ComputePerLoopArrivalHoldSeconds(W0, n, Cadence, Trot);
                double expected = ((wN + psi(n) / 360.0 * Trot) % Trot + Trot) % Trot;
                Assert.Equal(expected, turnedHold, 9);
                Assert.InRange(turnedHold, 0.0, Trot);
            }
        }

        // catches: the route clock and the render clock reading different windows of a per-window source.
        [Fact]
        public void PerWindowTurn_RouteClockEqualsRenderClock()
        {
            var unit = Unit(W0, Source(n => 50.0 * n));
            foreach (double ut in SampleUTs(false))
            {
                bool a = RouteLoopClock.TryGetRouteLoopState(unit, ut, out double r, out long rc, out bool rt);
                bool b = GhostPlaybackLogic.TryComputeUnitLoopUT(unit, ut, out double s, out long sc);
                Assert.Equal(b, a);
                Assert.Equal(s, r, 9);
                Assert.Equal(sc, rc);
            }
        }

        // ---- no source, no turn: bit-equal ----

        // catches: the plumbing changing a clock when the source is null or answers 0 (every unit today).
        [Fact]
        public void NullSourceOrZeroTurn_EveryReaderIsBitEqualToTheUnitWithoutOne()
        {
            foreach (bool launchHold in new[] { false, true })
            {
                var plain = Unit(W0, null, launchHold);
                var zero = Unit(W0, Source(_ => 0.0), launchHold);
                var nan = Unit(W0, Source(_ => double.NaN), launchHold);
                var throws = Unit(W0, Source(_ => throw new InvalidOperationException("build failed")), launchHold);
                var noAnswer = Unit(W0, Source(null), launchHold);
                foreach (var kv in Readers)
                {
                    foreach (double ut in SampleUTs(launchHold))
                    {
                        double[] expected = kv.Value(plain, ut);
                        foreach (var u in new[] { zero, nan, throws, noAnswer })
                            Assert.Equal(expected, kv.Value(u, ut));
                    }
                }
            }
        }

        [Fact]
        public void ApplyArrivalTurnToHold_FormulaAndFences()
        {
            Assert.Equal(123.25, GhostPlaybackLogic.ApplyArrivalTurnToHold(123.25, null, 3, Trot));
            Assert.Equal(123.25, GhostPlaybackLogic.ApplyArrivalTurnToHold(123.25, Source(_ => 0.0), 3, Trot));
            Assert.Equal(123.25, GhostPlaybackLogic.ApplyArrivalTurnToHold(123.25, Source(_ => 90.0), 3, double.NaN));
            Assert.Equal(123.25, GhostPlaybackLogic.ApplyArrivalTurnToHold(123.25, Source(_ => 90.0), -1, Trot));
            Assert.Equal(298.25, GhostPlaybackLogic.ApplyArrivalTurnToHold(123.25, Source(_ => 90.0), 3, Trot), 9);
            // Wraps past T_rot, and a negative turn wraps below 0.
            Assert.Equal(600.0 + 175.0 - Trot, GhostPlaybackLogic.ApplyArrivalTurnToHold(600.0, Source(_ => 90.0), 0, Trot), 9);
            Assert.Equal(100.0 - 175.0 + Trot, GhostPlaybackLogic.ApplyArrivalTurnToHold(100.0, Source(_ => -90.0), 0, Trot), 9);
            Assert.Equal(175.0, Parsek.Reaim.LandingTurnHold.TurnSeconds(90.0, Trot), 9);
            Assert.Equal(0.0, Parsek.Reaim.LandingTurnHold.TurnSeconds(90.0, 0.0));
        }

        // catches: a change key by reference identity (every unit rebuild would read as a hold change).
        [Fact]
        public void Token_IsText_MemberIdPlusDigest()
        {
            var a = Source(_ => 1.0, "xfer", 0x1234UL);
            var b = Source(_ => 2.0, "xfer", 0x1234UL);
            var c = Source(_ => 1.0, "xfer", 0x1235UL);
            Assert.Equal("xfer#0000000000001234", a.Token);
            Assert.Equal(a.Token, b.Token);
            Assert.NotEqual(a.Token, c.Token);
            Assert.Equal(
                RouteLoopClock.HoldArgsChangeKey(Unit(W0, a)), RouteLoopClock.HoldArgsChangeKey(Unit(W0, b)));
            Assert.NotEqual(
                RouteLoopClock.HoldArgsChangeKey(Unit(W0, a)), RouteLoopClock.HoldArgsChangeKey(Unit(W0, c)));
            Assert.True(RouteLoopClock.CarriesHoldArgs(
                new GhostPlaybackLogic.LoopUnit(0, new[] { 0 }, 0, 10, 20, 0, 20, null, null, null, null,
                    arrivalTurnSource: a)));
            Assert.EndsWith(" arrivalTurnSource=xfer#0000000000001234 moonLaunch=none", RouteLoopClock.DescribeHoldArgs(Unit(W0, a)));
            Assert.EndsWith(" arrivalTurnSource=none moonLaunch=none", RouteLoopClock.DescribeHoldArgs(Unit(W0, null)));
        }

        // ---- the source gate: every production call of a clock function forwards the source ----

        // The clock functions whose hold depends on the turn. A call of any of them in production code
        // must name the turn source (arrivalTurnSource / ArrivalTurnSource) among its arguments.
        private static readonly string[] ClockFunctions =
        {
            "TryComputeSpanLoopUT", "ComputeSpanLoopFrame", "DecideUnitMemberRender",
            "DecideBoundaryOverlapSecondaryRender", "ComputeCappedLaunchAdvanceSeconds",
            "ComputePerLoopLaunchAdvanceSeconds",
            "ComputeBoundaryOverlapAdvanceSeconds", "ComputeFirstInstanceLaunchAdvanceSeconds",
            "ResolveSpanLoopLaunchAdvances", "ResolveSpanLoopHoldsAndSlack",
            "ResolveSpanLoopFrameArrivalHold", "ResolvePerLoopArrivalHold", "LogSpanLoopLaunchAdvance",
        };

        // Calls that deliberately take no hold: file -> function -> count. One: the frame of a launch
        // timed to a moon runs the plain clock from that launch, and such a unit has no landing to hold
        // for (MoonLaunchPlanner.DecideDecline). The re-aim resolver is asked by window
        // (GhostPlaybackLogic.ResolveReaimWindow) and calls no clock itself.
        private static readonly Dictionary<string, Dictionary<string, int>> Exempt =
            new Dictionary<string, Dictionary<string, int>>
            {
                {
                    "Ghost/GhostPlaybackLogic.SpanClock.cs",
                    new Dictionary<string, int> { { "ComputeSpanLoopFrame", 1 } }
                },
            };

        private static readonly HashSet<string> DeclarationReturnTypes = new HashSet<string>
        {
            "bool", "double", "void", "SpanLoopFrame", "UnitMemberRenderDecision",
            "BoundaryOverlapSecondaryDecision",
        };

        // catches: a production call of a clock function (a new reader, or an existing one edited) that
        // leaves the turn source at its default, so its hold ignores the turn every other reader applies.
        [Fact]
        public void EveryProductionClockCall_ForwardsTheArrivalTurnSource()
        {
            string root = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..", "Source", "Parsek"));
            var offenders = new List<string>();
            var exemptSeen = new Dictionary<string, int>();
            int calls = 0;
            foreach (string path in Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories))
            {
                string rel = path.Substring(root.Length + 1).Replace('\\', '/');
                if (rel.StartsWith("bin/") || rel.StartsWith("obj/") || rel.StartsWith("InGameTests/"))
                    continue;
                string raw = SourceTextCache.ReadAllText(path);
                if (!SourceScanText.HoldsAny(raw, ClockFunctions)) continue;
                string code = CodeOnly(raw);
                foreach (string fn in ClockFunctions)
                {
                    foreach (string callText in FindCalls(code, fn))
                    {
                        calls++;
                        if (ForwardsTheSource(callText))
                            continue;
                        if (Exempt.TryGetValue(rel, out var byFn) && byFn.ContainsKey(fn))
                        {
                            string k = rel + "|" + fn;
                            exemptSeen[k] = exemptSeen.TryGetValue(k, out int n) ? n + 1 : 1;
                            continue;
                        }
                        offenders.Add(rel + ": " + callText.Replace('\n', ' '));
                    }
                }
            }
            Assert.True(offenders.Count == 0,
                "clock calls that do not forward the arrival turn source:\n" + string.Join("\n", offenders));
            Assert.True(calls >= 20, "the gate found only " + calls + " clock calls; it is not reading the source");
            foreach (var file in Exempt)
                foreach (var fn in file.Value)
                {
                    exemptSeen.TryGetValue(file.Key + "|" + fn.Key, out int seen);
                    Assert.True(seen == fn.Value,
                        $"exempt call {file.Key} {fn.Key}: expected {fn.Value}, found {seen} (update the list)");
                }
        }

        // The settings only the clock itself takes. A production file that names several of one unit's in
        // one call is copying the unit into the clock again.
        private static readonly string[] CopiedSettings =
            { "PhaseAnchorUT", "SpanStartUT", "SpanEndUT", "CadenceSeconds" };

        // catches: a reader that copies the unit's settings into the clock itself. Nineteen did, each a
        // chance to leave one out: the ghost census, the route clock and the two early-launch readers
        // left out the moon launch.
        [Fact]
        public void OnlyTheUnitClock_ReadsAUnitsSettingsIntoTheClock()
        {
            string root = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..", "Source", "Parsek"));
            string[] clock =
            {
                "TryComputeSpanLoopUT", "ComputeSpanLoopFrame", "DecideUnitMemberRender",
                "DecideBoundaryOverlapSecondaryRender",
            };
            var copies = new List<string>();
            foreach (string path in Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories))
            {
                string rel = path.Substring(root.Length + 1).Replace('\\', '/');
                if (rel.StartsWith("bin/") || rel.StartsWith("obj/") || rel.StartsWith("InGameTests/"))
                    continue;
                string raw = SourceTextCache.ReadAllText(path);
                if (!SourceScanText.HoldsAny(raw, clock)) continue;
                string code = CodeOnly(raw);
                foreach (string fn in clock)
                    foreach (string call in FindCalls(code, fn))
                        if (CopiedSettings.All(p => call.Contains("." + p)))
                            copies.Add(rel + ":" + fn);
            }
            Assert.Equal(new[] { "Ghost/GhostPlaybackLogic.UnitClock.cs:ComputeSpanLoopFrame" }, copies);
        }

        // A call forwards the source when, past a named-argument label, it still names the source (the
        // unit's property or a pass-through parameter); `arrivalTurnSource: null` does not.
        private static bool ForwardsTheSource(string callText)
        {
            string unlabelled = System.Text.RegularExpressions.Regex.Replace(callText, @"\barrivalTurnSource\s*:", " ");
            return unlabelled.Contains("arrivalTurnSource") || unlabelled.Contains("ArrivalTurnSource");
        }

        // The gate's own parse: a mutation of a real call site reds it.
        [Fact]
        public void SourceGate_RedsAProductionCallThatDropsTheSource()
        {
            const string sample = @"
                // TryComputeSpanLoopUT(a) in a comment is not a call
                string s = ""TryComputeSpanLoopUT(x)"";
                internal static bool TryComputeSpanLoopUT(double a, ArrivalTurnSource arrivalTurnSource = null) { }
                var d = GhostPlaybackLogic.DecideUnitMemberRender(
                    ut, unit.PhaseAnchorUT, unit.ArrivalJointMaxWholeHoldPeriods);
                bool ok = TryComputeSpanLoopUT(ut, f(1, 2), unit.ArrivalTurnSource);";
            string code = CodeOnly(sample);
            List<string> span = FindCalls(code, "TryComputeSpanLoopUT").ToList();
            Assert.Single(span);
            Assert.Contains("ArrivalTurnSource", span[0]);
            List<string> decide = FindCalls(code, "DecideUnitMemberRender").ToList();
            Assert.Single(decide);
            Assert.DoesNotContain("ArrivalTurnSource", decide[0]);
            Assert.True(ForwardsTheSource(span[0]));
            Assert.False(ForwardsTheSource(decide[0]));
            Assert.False(ForwardsTheSource("F(ut, arrivalTurnSource: null)"));
            Assert.True(ForwardsTheSource("F(ut, arrivalTurnSource: unit.ArrivalTurnSource)"));
            Assert.True(ForwardsTheSource("F(ut, arrivalTurnSource: arrivalTurnSource)"));
            Assert.True(ForwardsTheSource("F(ut, arrivalTurnSource)"));
        }

        // Blanks comments and string / char literal contents (keeping offsets), so a name in a comment or
        // a log string never reads as a call.
        private static string CodeOnly(string src)
        {
            var sb = new StringBuilder(src.Length);
            int i = 0;
            while (i < src.Length)
            {
                char c = src[i];
                char next = i + 1 < src.Length ? src[i + 1] : '\0';
                if (c == '/' && next == '/')
                {
                    while (i < src.Length && src[i] != '\n') { sb.Append(' '); i++; }
                    continue;
                }
                if (c == '/' && next == '*')
                {
                    while (i < src.Length && !(src[i] == '*' && i + 1 < src.Length && src[i + 1] == '/'))
                    { sb.Append(src[i] == '\n' ? '\n' : ' '); i++; }
                    if (i < src.Length) { sb.Append("  "); i += 2; }
                    continue;
                }
                if (c == '\'')
                {
                    sb.Append(c); i++;
                    while (i < src.Length && src[i] != '\'')
                    {
                        if (src[i] == '\\' && i + 1 < src.Length) { sb.Append("  "); i += 2; continue; }
                        sb.Append(' '); i++;
                    }
                    if (i < src.Length) { sb.Append('\''); i++; }
                    continue;
                }
                if (c == '"' || ((c == '@' || c == '$') && (next == '"' || next == '@' || next == '$')))
                {
                    bool verbatim = false;
                    while (i < src.Length && src[i] != '"')
                    {
                        if (src[i] == '@') verbatim = true;
                        sb.Append(src[i]); i++;
                    }
                    sb.Append('"'); i++;
                    while (i < src.Length)
                    {
                        if (verbatim && src[i] == '"' && i + 1 < src.Length && src[i + 1] == '"')
                        { sb.Append("  "); i += 2; continue; }
                        if (!verbatim && src[i] == '\\' && i + 1 < src.Length) { sb.Append("  "); i += 2; continue; }
                        if (src[i] == '"') { sb.Append('"'); i++; break; }
                        sb.Append(src[i] == '\n' ? '\n' : ' '); i++;
                    }
                    continue;
                }
                sb.Append(c);
                i++;
            }
            return sb.ToString();
        }

        // Every call of fn in code (a declaration, whose name follows a return type, is skipped): the
        // text from the name to its balanced closing parenthesis.
        private static IEnumerable<string> FindCalls(string code, string fn)
        {
            int i = 0;
            string needle = fn + "(";
            while ((i = code.IndexOf(needle, i, StringComparison.Ordinal)) >= 0)
            {
                int start = i;
                i += needle.Length;
                if (start > 0 && (char.IsLetterOrDigit(code[start - 1]) || code[start - 1] == '_'))
                    continue;
                int p = start - 1;
                while (p >= 0 && char.IsWhiteSpace(code[p])) p--;
                int wordEnd = p + 1;
                while (p >= 0 && (char.IsLetterOrDigit(code[p]) || code[p] == '_')) p--;
                string prevWord = code.Substring(p + 1, wordEnd - (p + 1));
                if (DeclarationReturnTypes.Contains(prevWord))
                    continue;
                int depth = 1, k = i;
                while (k < code.Length && depth > 0)
                {
                    if (code[k] == '(') depth++;
                    else if (code[k] == ')') depth--;
                    k++;
                }
                yield return code.Substring(start, k - start);
            }
        }
    }
}
