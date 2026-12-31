using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A time jump ends just before the first alarm that would stop a time warp (flight recorder
    /// design 14.6.1): the pure end of a jump, its texts, and a gate that every player-facing
    /// jump asks for it. The live halves are the JumpAlarm* in-game categories (lanes H81 to H84).
    /// </summary>
    [Collection("Sequential")]
    public class JumpAlarmStopTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public JumpAlarmStopTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
        }

        private static JumpAlarm Alarm(double ut, bool stops = true, bool triggered = false,
            string title = "A", string id = "7")
        {
            return new JumpAlarm { UT = ut, StopsWarp = stops, Triggered = triggered, Title = title, Id = id };
        }

        private static JumpEnd Resolve(double now, double target, params JumpAlarm[] alarms)
        {
            return JumpAlarmStop.Resolve(now, target, alarms);
        }

        // ---------- the end of a jump ----------

        [Fact]
        public void NoAlarms_TheJumpArrives()
        {
            foreach (IList<JumpAlarm> none in new IList<JumpAlarm>[] { null, new JumpAlarm[0] })
            {
                JumpEnd end = JumpAlarmStop.Resolve(100, 500, none);
                Assert.True(end.Arrives);
                Assert.Equal(500, end.UT);
                Assert.True(double.IsNaN(end.AlarmUT));
            }
        }

        [Fact]
        public void AlarmOnTheWay_EndsTheJumpOneSecondBeforeIt()
        {
            JumpEnd end = Resolve(100, 500, Alarm(300, title: "Burn", id: "42"));

            Assert.True(end.StopsAtAlarm);
            Assert.False(end.AlarmDueNow);
            Assert.False(end.Arrives);
            Assert.Equal(299, end.UT);
            Assert.Equal(500, end.RequestedUT);
            Assert.Equal(300, end.AlarmUT);
            Assert.Equal("42", end.AlarmId);
            Assert.Equal("Burn", end.AlarmTitle);
        }

        [Fact]
        public void TheEarliestStoppingAlarmWins_WhateverTheListOrder()
        {
            JumpEnd end = Resolve(100, 500,
                Alarm(450, title: "late"),
                Alarm(150, stops: false, title: "does nothing"),
                Alarm(200, triggered: true, title: "has rung"),
                Alarm(300, title: "first"),
                Alarm(400, title: "middle"));

            Assert.True(end.StopsAtAlarm);
            Assert.Equal("first", end.AlarmTitle);
            Assert.Equal(299, end.UT);
        }

        [Theory]
        [InlineData(300, false, false)] // set to do nothing
        [InlineData(300, true, true)]   // has rung
        [InlineData(50, true, false)]   // its time is past
        [InlineData(100, true, false)]  // its time is now: stock is ringing it
        [InlineData(500, true, false)]  // at the target: the jump arrives, then it rings
        [InlineData(900, true, false)]  // after the target
        [InlineData(double.NaN, true, false)]
        public void AnAlarmThatWouldNotStopAWarpOnTheWay_DoesNotStopTheJump(
            double ut, bool stops, bool triggered)
        {
            JumpEnd end = Resolve(100, 500, Alarm(ut, stops, triggered));

            Assert.True(end.Arrives);
            Assert.Equal(500, end.UT);
        }

        [Theory]
        [InlineData(100.4)]
        [InlineData(101.0)]
        public void AnAlarmWithinTheLead_MeansNoJump(double alarmUT)
        {
            JumpEnd end = Resolve(100, 500, Alarm(alarmUT), Alarm(300));

            Assert.True(end.AlarmDueNow);
            Assert.False(end.StopsAtAlarm);
            Assert.False(end.Arrives);
            Assert.Equal(100, end.UT);
        }

        // The second press, one second before the alarm that stopped the first: once that alarm
        // has rung the jump goes on, to the next alarm and then to its target.
        [Fact]
        public void PressingAgain_GoesOnOnceTheAlarmHasRung()
        {
            JumpAlarm first = Alarm(300), second = Alarm(400);

            Assert.True(Resolve(299, 500, first, second).AlarmDueNow);
            first.Triggered = true;
            Assert.Equal(399, Resolve(300.02, 500, first, second).UT);
            second.Triggered = true;
            Assert.True(Resolve(400.02, 500, first, second).Arrives);
        }

        [Fact]
        public void PastDue_CountsAnAlarmDueNowAsRung()
        {
            JumpEnd next = JumpAlarmStop.ResolvePastDue(299.5, 500,
                new[] { Alarm(300, title: "due"), Alarm(400, title: "next") });
            Assert.True(next.StopsAtAlarm);
            Assert.Equal("next", next.AlarmTitle);

            Assert.True(JumpAlarmStop.ResolvePastDue(299.5, 500, new[] { Alarm(300) }).Arrives);
        }

        // ---------- the texts ----------

        [Fact]
        public void Texts_NameTheAlarm_OrNotWhenItHasNoName()
        {
            Assert.Equal("Stopped at the alarm \"Burn\" (3m)", JumpAlarmStop.StoppedMessage("Burn", "3m"));
            Assert.Equal("Stopped at an alarm (3m)", JumpAlarmStop.StoppedMessage("", "3m"));

            Assert.Equal("Time will advance by 1 hour.",
                JumpAlarmStop.AdvanceSentence(Resolve(100, 500), "1 hour"));
            Assert.Equal("Time will advance by 1 hour, to the alarm \"Burn\" on the way.",
                JumpAlarmStop.AdvanceSentence(Resolve(100, 500, Alarm(300, title: "Burn")), "1 hour"));
            Assert.Equal("Time will advance by 1 hour, to an alarm on the way.",
                JumpAlarmStop.AdvanceSentence(Resolve(100, 500, Alarm(300, title: null)), "1 hour"));
        }

        [Fact]
        public void LogLine_NamesTheEntryAndTheAlarm()
        {
            Assert.Equal("Jump end (X): now=100.0 requested=500.0 alarms=0 stop=none",
                JumpAlarmStop.FormatLine("X", 100, Resolve(100, 500), 0));
            Assert.Equal("Jump end (X): now=100.0 requested=500.0 alarms=2 stop=alarm end=299.0 alarmUT=300.0 alarmId=7 title='A'",
                JumpAlarmStop.FormatLine("X", 100, Resolve(100, 500, Alarm(300)), 2));
            Assert.Contains("stop=alarm-due-now end=299.5",
                JumpAlarmStop.FormatLine("X", 299.5, Resolve(299.5, 500, Alarm(300)), 1));
        }

        // No Alarm Clock (here: no game): the jump goes all the way, and says so.
        [Fact]
        public void ForJump_WithoutAnAlarmClock_Arrives()
        {
            JumpEnd end = JumpAlarmStop.ForJump("Entry", 100, 500);

            Assert.True(end.Arrives);
            Assert.Equal(500, end.UT);
            Assert.Contains(logLines, l => l.Contains("[JumpAlarm]") && l.Contains("Jump end (Entry)")
                && l.Contains("stop=none"));
        }

        // ---------- the placed group ----------

        [Fact]
        public void AStoppedPlacement_WaitsForNoSpawnAndNoDeparture()
        {
            Assert.True(TimeJumpManager.IsReferenceChecked(new PlacementPlan
            {
                Kind = TimeJumpManager.PlacementKindAlarmStop, StopsAtAlarm = true,
            }));
            Assert.False(TimeJumpManager.IsReferenceChecked(new PlacementPlan
            {
                Kind = TimeJumpManager.PlacementKindLeaves,
            }));
            Assert.False(TimeJumpManager.IsReferenceChecked(new PlacementPlan
            {
                Kind = TimeJumpManager.PlacementKindReady,
            }));
        }

        // ---------- every jump asks ----------

        // Methods that make a jump whose end was asked for by their caller, or that no player
        // can reach. WarpToAlarmStop is handed the stopped end; the two placement wrappers are
        // called by WarpToRecordingEnd / WarpToDeparture after they asked (the next cell);
        // TimeJumpTo is the automation-only TimeJump verb, whose lanes need an exact clock.
        private static readonly string[] MethodsWithoutAForJump =
        {
            "WarpToAlarmStop", "TryWarpToDepartureWithPlacement", "TryWarpToRecordingEndWithPlacement",
            "TimeJumpTo",
        };

        [Fact]
        public void EveryPlayerFacingJump_AsksForItsEndFirst()
        {
            string root = Path.Combine(OptimizerRepeatPassSweepTests.RepoRoot(), "Source", "Parsek");
            var call = new Regex(@"TimeJumpManager\.(ExecuteForwardJump|ExecuteJump|TryStart\w+PlacementJump)\(");
            var checkedMethods = new List<string>();
            foreach (string path in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
            {
                if (path.Contains("InGameTests")
                    || !SourceScanText.HoldsAny(SourceTextCache.ReadAllText(path), "TimeJumpManager."))
                    continue;
                string code = SourceScanText.StripCommentsAndMaskLiterals(SourceTextCache.ReadAllText(path));
                foreach (Match m in call.Matches(code))
                {
                    int body = SourceScanText.EnclosingMethodBodyStart(code, m.Index);
                    Assert.True(body >= 0, path);
                    string before = code.Substring(body, m.Index - body);
                    string method = Regex.Matches(code.Substring(0, body), @"(\w+)\s*\([^{};]*\)\s*$")
                        .Cast<Match>().Last().Groups[1].Value;
                    checkedMethods.Add(method);
                    if (MethodsWithoutAForJump.Contains(method))
                        continue;
                    Assert.True(before.Contains("JumpAlarmStop.ForJump("),
                        method + " in " + Path.GetFileName(path)
                        + " moves the clock without asking JumpAlarmStop.ForJump where the jump ends");
                    if (m.Value.Contains("ExecuteForwardJump"))
                        Assert.StartsWith("end.UT)", code.Substring(m.Index + m.Length));
                }
            }

            // The exempt names are still there, and so are the entries the rule names.
            foreach (string name in MethodsWithoutAForJump.Concat(new[]
                { "WarpToRecordingEnd", "WarpToDeparture", "FastForwardToRecording", "FastForwardToEventUT",
                  "MaterializeSelectedGhost", "JumpForward" }))
                Assert.Contains(name, checkedMethods);
        }

        // The two Real Spawn Control Warps ask before either form of the jump.
        [Theory]
        [InlineData("void WarpToRecordingEnd(int recordingIndex, string drawnKey)", "TryWarpToRecordingEndWithPlacement(")]
        [InlineData("void WarpToDeparture(int recordingIndex, double departureUT, string drawnKey = null)", "TryWarpToDepartureWithPlacement(")]
        public void RealSpawnControlWarp_StopsBeforeThePlacement(string signature, string placement)
        {
            string code = SourceScanText.StripCommentsAndMaskLiterals(SourceTextCache.ReadAllText(Path.Combine(
                OptimizerRepeatPassSweepTests.RepoRoot(), "Source", "Parsek", "Controllers",
                "ParsekFlightSpawnHost.cs")));
            int at = code.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(at >= 0, signature);
            string body = SourceScanText.BraceMatchedBlock(code, code.IndexOf('{', at));

            int ask = body.IndexOf("JumpAlarmStop.ForJump(", StringComparison.Ordinal);
            int stop = body.IndexOf("WarpToAlarmStop(", StringComparison.Ordinal);
            int place = body.IndexOf(placement, StringComparison.Ordinal);
            Assert.True(ask >= 0 && ask < stop && stop < place);
        }
    }
}
