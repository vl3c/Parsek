using System;
using System.Collections.Generic;
using System.IO;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo REPLAY-CAREER-LOG-FLIGHT-COUNTER-RESET: the career-log re-assert appended the
    /// ledger's entries with their own flight numbers but left the CAREER_LOG / FLIGHT_LOG
    /// <c>flight</c> counters where the rewind point's roster had them (0 after a career-start
    /// rewind). The re-assert now raises both counters to the highest entry flight + 1, the
    /// value stock's ArchiveFlightLog leaves them at, never lowering one and never touching an
    /// entry, so the XP stock derives from the entries cannot move.
    /// </summary>
    [Collection("Sequential")]
    public class CareerLogFlightCounterTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public CareerLogFlightCounterTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            KerbalsModule.ReFlySessionActiveOverrideForTesting = false;
            MilestoneStore.ResetForTesting();
            GameStateStore.ResetForTesting();
        }

        public void Dispose()
        {
            KerbalsModule.ReFlySessionActiveOverrideForTesting = null;
            MilestoneStore.ResetForTesting();
            GameStateStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        private static KerbalCareerLogEntry E(int flight, string type, string target = "")
        {
            return new KerbalCareerLogEntry(flight, type, target);
        }

        private static GameAction XpAction(string kerbal, params KerbalCareerLogEntry[] entries)
        {
            return new GameAction
            {
                ActionId = "act_" + Guid.NewGuid().ToString("N"),
                UT = 100.0,
                Type = GameActionType.KerbalExperience,
                RecordingId = "rec-1",
                KerbalName = kerbal,
                KerbalCareerEntries = KerbalCareerLogEntry.FormatSet(
                    new List<KerbalCareerLogEntry>(entries)),
            };
        }

        // ================================================================
        // Pure: the target counter
        // ================================================================

        [Fact]
        public void NextFlightNumber_IsTheHighestEntryFlightPlusOne()
        {
            var roster = new List<KerbalCareerLogEntry> { E(0, "Land", "Kerbin"), E(2, "Recover") };
            var appended = new List<KerbalCareerLogEntry> { E(7, "Orbit", "Kerbin"), E(3, "Recover") };

            Assert.Equal(8, KerbalsModule.ResolveNextFlightNumber(roster, appended));
            Assert.Equal(3, KerbalsModule.ResolveNextFlightNumber(roster, null));
            Assert.Equal(8, KerbalsModule.ResolveNextFlightNumber(null, appended));
        }

        [Fact]
        public void NextFlightNumber_EmptyLogIsZeroAndTypelessEntriesDoNotCount()
        {
            Assert.Equal(0, KerbalsModule.ResolveNextFlightNumber(null, null));
            Assert.Equal(0, KerbalsModule.ResolveNextFlightNumber(
                new List<KerbalCareerLogEntry>(), new List<KerbalCareerLogEntry>()));
            Assert.Equal(1, KerbalsModule.ResolveNextFlightNumber(
                new List<KerbalCareerLogEntry> { E(0, "Recover"), E(40, "") }, null));
        }

        // ================================================================
        // Pure: the advance decision
        // ================================================================

        [Fact]
        public void Decide_RaisesBothCountersToTheTarget()
        {
            int careerSteps, flightLogSteps;
            var result = KerbalsModule.DecideFlightCounterAdvance(
                0, 0, 0, 9, out careerSteps, out flightLogSteps);

            Assert.Equal(KerbalsModule.FlightCounterAdvance.Advanced, result);
            Assert.Equal(9, careerSteps);
            Assert.Equal(9, flightLogSteps);
        }

        [Fact]
        public void Decide_NeverLowersACounter()
        {
            // A kerbal can have finished flights no ledger row describes (a pad-only flight, a
            // flight before Parsek): a counter above the target keeps its value.
            int careerSteps, flightLogSteps;
            var result = KerbalsModule.DecideFlightCounterAdvance(
                12, 12, 0, 9, out careerSteps, out flightLogSteps);
            Assert.Equal(KerbalsModule.FlightCounterAdvance.Unchanged, result);
            Assert.Equal(0, careerSteps);
            Assert.Equal(0, flightLogSteps);

            result = KerbalsModule.DecideFlightCounterAdvance(
                12, 4, 0, 9, out careerSteps, out flightLogSteps);
            Assert.Equal(KerbalsModule.FlightCounterAdvance.Advanced, result);
            Assert.Equal(0, careerSteps);
            Assert.Equal(5, flightLogSteps);

            result = KerbalsModule.DecideFlightCounterAdvance(
                9, 9, 0, 9, out careerSteps, out flightLogSteps);
            Assert.Equal(KerbalsModule.FlightCounterAdvance.Unchanged, result);
        }

        [Fact]
        public void Decide_DefersWhileTheOpenFlightLogHoldsEntries()
        {
            // A kerbal in flight: the open flight's entries carry the current FLIGHT_LOG
            // number. Raising it would give the flight's later entries another number and
            // split one flight into two XP scoring groups at its archive. Fails if the
            // deferral is dropped.
            int careerSteps, flightLogSteps;
            var result = KerbalsModule.DecideFlightCounterAdvance(
                0, 0, 2, 9, out careerSteps, out flightLogSteps);

            Assert.Equal(KerbalsModule.FlightCounterAdvance.DeferredOpenFlight, result);
            Assert.Equal(0, careerSteps);
            Assert.Equal(0, flightLogSteps);
        }

        [Fact]
        public void Decide_OpenFlightLogAlreadyAtTargetStillLetsTheCareerCounterCatchUp()
        {
            int careerSteps, flightLogSteps;
            var result = KerbalsModule.DecideFlightCounterAdvance(
                3, 9, 2, 9, out careerSteps, out flightLogSteps);

            Assert.Equal(KerbalsModule.FlightCounterAdvance.Advanced, result);
            Assert.Equal(6, careerSteps);
            Assert.Equal(0, flightLogSteps);
        }

        [Fact]
        public void Decide_ImplausibleTargetMovesNothing()
        {
            int careerSteps, flightLogSteps;
            var result = KerbalsModule.DecideFlightCounterAdvance(
                0, 0, 0, int.MaxValue, out careerSteps, out flightLogSteps);

            Assert.Equal(KerbalsModule.FlightCounterAdvance.Implausible, result);
            Assert.Equal(0, careerSteps);
            Assert.Equal(0, flightLogSteps);
        }

        // ================================================================
        // The re-assert pass
        // ================================================================

        [Fact]
        public void Reassert_AfterACareerStartRewind_RaisesTheCountersPastTheReplayedFlights()
        {
            // The playtest shape: a career-start rewind restored a roster with empty logs and
            // counters at 0; the ledger holds the surviving flights' entries. Before the fix
            // the entries came back and the counters stayed 0.
            var module = new KerbalsModule();
            module.ProcessAction(XpAction("Jebediah Kerman",
                E(0, "Land", "Kerbin"), E(0, "Flight", "Kerbin"), E(0, "Recover"),
                E(7, "Orbit", "Kerbin"), E(7, "Recover")));
            module.ProcessAction(XpAction("Valentina Kerman",
                E(1, "Flight", "Kerbin"), E(4, "Orbit", "Kerbin"), E(4, "Recover")));

            var roster = new CounterRosterFacade();
            roster.Add("Jebediah Kerman");
            roster.Add("Valentina Kerman");

            module.ApplyToRoster(roster);

            Assert.Equal(8, roster.Kerbals["Jebediah Kerman"].CareerFlight);
            Assert.Equal(8, roster.Kerbals["Jebediah Kerman"].FlightLogFlight);
            Assert.Equal(5, roster.Kerbals["Valentina Kerman"].CareerFlight);
            Assert.Equal(5, roster.Kerbals["Valentina Kerman"].FlightLogFlight);
            Assert.Contains(logLines, l => l.Contains("[KerbalsModule]")
                && l.Contains("Career-log re-assert: kerbals=2")
                && l.Contains("patched=2")
                && l.Contains("countersAdvanced=2"));
            Assert.Contains(logLines, l => l.Contains("[KerbalsModule]")
                && l.Contains("'Jebediah Kerman' flight counters raised to 8 (career was 0, flightLog was 0)"));
        }

        [Fact]
        public void Reassert_AlreadyCompleteLog_RaisesTheCountersWithoutTouchingEntriesOrXp()
        {
            // The XP guard. A log an older build re-asserted carries every entry with its
            // counters at 0. The counter fix must heal it without an append (an append is
            // what triggers stock's UpdateExperience) and without changing one entry: stock's
            // KerbalRoster.CalculateExperience scores the entries only, so identical entries
            // are identical XP and experience level. Fails if the counter path appends,
            // re-writes or drops an entry.
            var entries = new List<KerbalCareerLogEntry>
            {
                E(0, "Flight", "Kerbin"), E(0, "Recover"),
                E(1, "Orbit", "Kerbin"), E(1, "Flyby", "Mun"), E(1, "Recover"),
                E(3, "Land", "Mun"), E(3, "PlantFlag", "Mun"), E(3, "Recover"),
            };
            var module = new KerbalsModule();
            module.ProcessAction(XpAction("Jebediah Kerman", entries.ToArray()));

            var roster = new CounterRosterFacade();
            roster.Add("Jebediah Kerman", entries);
            var before = new List<KerbalCareerLogEntry>(roster.Kerbals["Jebediah Kerman"].Career);
            float xpBefore = StandInExperience(before);

            module.ApplyToRoster(roster);

            var after = roster.Kerbals["Jebediah Kerman"].Career;
            Assert.Empty(roster.AppendAttempts);
            Assert.Equal(before, after);
            Assert.Equal(xpBefore, StandInExperience(after));
            Assert.Equal(4, roster.Kerbals["Jebediah Kerman"].CareerFlight);
            Assert.Equal(4, roster.Kerbals["Jebediah Kerman"].FlightLogFlight);
            Assert.Contains(logLines, l => l.Contains("[KerbalsModule]")
                && l.Contains("alreadyComplete=1") && l.Contains("countersAdvanced=1"));
        }

        [Fact]
        public void Reassert_CountersAlreadyAhead_AreLeftAlone()
        {
            var module = new KerbalsModule();
            module.ProcessAction(XpAction("Jebediah Kerman", E(2, "Orbit", "Kerbin")));

            var roster = new CounterRosterFacade();
            roster.Add("Jebediah Kerman", new List<KerbalCareerLogEntry> { E(2, "Orbit", "Kerbin") },
                careerFlight: 9, flightLogFlight: 9);

            module.ApplyToRoster(roster);

            Assert.Equal(9, roster.Kerbals["Jebediah Kerman"].CareerFlight);
            Assert.Equal(9, roster.Kerbals["Jebediah Kerman"].FlightLogFlight);
            Assert.DoesNotContain(logLines, l => l.Contains("Career-log re-assert: kerbals=")
                && l.Contains("[INFO]"));
        }

        [Fact]
        public void Reassert_KerbalInFlight_DefersTheCountersAndSaysSo()
        {
            var module = new KerbalsModule();
            module.ProcessAction(XpAction("Jebediah Kerman", E(5, "Orbit", "Kerbin")));

            var roster = new CounterRosterFacade();
            roster.Add("Jebediah Kerman");
            roster.Kerbals["Jebediah Kerman"].OpenFlightEntries = 2;

            module.ApplyToRoster(roster);

            Assert.Equal(0, roster.Kerbals["Jebediah Kerman"].CareerFlight);
            Assert.Equal(0, roster.Kerbals["Jebediah Kerman"].FlightLogFlight);
            Assert.Contains(logLines, l => l.Contains("[KerbalsModule]")
                && l.Contains("countersDeferred=1"));
            Assert.Contains(logLines, l => l.Contains("'Jebediah Kerman' flight counters left at")
                && l.Contains("open flight log holds entries"));
        }

        [Fact]
        public void Reassert_ReFlySessionActive_MovesNoCounter()
        {
            var module = new KerbalsModule();
            module.ProcessAction(XpAction("Jebediah Kerman", E(5, "Orbit", "Kerbin")));
            var roster = new CounterRosterFacade();
            roster.Add("Jebediah Kerman");

            KerbalsModule.ReFlySessionActiveOverrideForTesting = true;
            module.ApplyToRoster(roster);

            Assert.Empty(roster.AdvanceAttempts);
            Assert.Equal(0, roster.Kerbals["Jebediah Kerman"].CareerFlight);
        }

        [Fact]
        public void RealFacade_CounterPathWritesNoEntryAndRecomputesNoXp()
        {
            // Source gate for the live half the headless facade cannot run: the production
            // AdvanceFlightCounters body moves the counters through FlightLog.AddFlight only.
            // An AddEntry or UpdateExperience there would make the counter fix an XP write.
            string path = Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..",
                "Source", "Parsek", "Crew", "KerbalsModule.Roster.cs");
            string src = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(path));
            int start = src.IndexOf("public FlightCounterAdvance AdvanceFlightCounters(", StringComparison.Ordinal);
            Assert.True(start >= 0, "real facade AdvanceFlightCounters not found");
            int end = src.IndexOf("public bool TryCreateGeneratedStandIn(", start, StringComparison.Ordinal);
            Assert.True(end > start);
            string body = System.Text.RegularExpressions.Regex.Replace(
                src.Substring(start, end - start), @"//[^\n]*", "");

            Assert.Contains("careerLog.AddFlight()", body);
            Assert.Contains("flightLog.AddFlight()", body);
            Assert.DoesNotContain("AddEntry", body);
            Assert.DoesNotContain("UpdateExperience", body);
            Assert.DoesNotContain("ArchiveFlightLog", body);
        }

        // ================================================================
        // Recover-only flights (launched and recovered with no recording owning the
        // recovery): no KerbalExperience row exists for them, so the re-assert restores
        // them from the untagged ExperienceGained event, proven by the untagged recovery
        // funds row at the same UT.
        // ================================================================

        private static GameStateEvent XpEvent(string kerbal, double ut, string recordingId,
            params KerbalCareerLogEntry[] entries)
        {
            return new GameStateEvent
            {
                ut = ut,
                eventType = GameStateEventType.ExperienceGained,
                key = kerbal,
                recordingId = recordingId ?? "",
                detail = "flight=" + entries[0].Flight.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + ";entries=" + KerbalCareerLogEntry.FormatSet(new List<KerbalCareerLogEntry>(entries))
                    + ";trait=Pilot",
            };
        }

        private static GameAction RecoveryFunds(double ut, string recordingId = null)
        {
            return new GameAction
            {
                ActionId = "act_" + Guid.NewGuid().ToString("N"),
                UT = ut,
                Type = GameActionType.FundsEarning,
                FundsSource = FundsEarningSource.Recovery,
                FundsAwarded = 12696.1f,
                RecordingId = recordingId,
            };
        }

        private static void AddCommittedMilestone(params GameStateEvent[] events)
        {
            MilestoneStore.AddMilestoneForTesting(new Milestone
            {
                MilestoneId = Guid.NewGuid().ToString("N"),
                RecordingId = "",
                Committed = true,
                Events = new List<GameStateEvent>(events),
            });
        }

        [Fact]
        public void RecoverOnlyEntrySet_OnlyEmptyTargetRecoverEntries()
        {
            Assert.True(KerbalsModule.IsRecoverOnlyEntrySet(
                new List<KerbalCareerLogEntry> { E(4, "Recover") }));
            Assert.False(KerbalsModule.IsRecoverOnlyEntrySet(
                new List<KerbalCareerLogEntry> { E(4, "Recover", "Kerbin") }));
            Assert.False(KerbalsModule.IsRecoverOnlyEntrySet(
                new List<KerbalCareerLogEntry> { E(4, "Flight", "Kerbin"), E(4, "Recover") }));
            Assert.False(KerbalsModule.IsRecoverOnlyEntrySet(new List<KerbalCareerLogEntry>()));
            Assert.False(KerbalsModule.IsRecoverOnlyEntrySet(null));
        }

        [Fact]
        public void ResolveRecoverOnlyFlights_NeedsAnUntaggedRecoveryFundsRowAtTheSameUt()
        {
            var events = new List<GameStateEvent>
            {
                XpEvent("Jebediah Kerman", 4746.3347119191558, null, E(4, "Recover")),
                // the same event once more (live list and milestone): collapses
                XpEvent("Jebediah Kerman", 4746.3347119191558, null, E(4, "Recover")),
                // a recording owned it (tagged): the ledger owns it
                XpEvent("Jebediah Kerman", 5000.0, "rec-1", E(5, "Recover")),
                // a whole flight: its XP belongs to the ledger, never to this path
                XpEvent("Jebediah Kerman", 6000.0, null, E(6, "Flight", "Kerbin"), E(6, "Recover")),
                // recover-only but no untagged funds row at its UT (a Re-Fly attempt's
                // recovery, whose funds row went with the discarded attempt)
                XpEvent("Valentina Kerman", 7000.0, null, E(2, "Recover")),
            };
            var fundsUTs = new List<double> { 4746.3347119191558, 6000.0 };

            KerbalsModule.RecoverOnlyScan scan;
            var result = KerbalsModule.ResolveRecoverOnlyFlights(events, fundsUTs, out scan);

            Assert.Single(result);
            Assert.Equal(new List<KerbalCareerLogEntry> { E(4, "Recover") }, result["Jebediah Kerman"]);
            Assert.Equal(3, scan.RecoverOnlyEvents);
            Assert.Equal(1, scan.Unmatched);
        }

        [Fact]
        public void ResolveRecoverOnlyFlights_AfterALabVisit_StillPutsTheRecoverBack()
        {
            // GAP4-3: the event carries the run the lab banked (flight 4) before the recovery's own.
            var events = new List<GameStateEvent>
            {
                XpEvent("Jebediah Kerman", 5000.0, null, E(4, "Orbit", "Kerbin"), E(5, "Recover")),
                XpEvent("Valentina Kerman", 5000.0, null, E(4, "Recover"), E(5, "Orbit", "Kerbin"), E(5, "Recover")),
            };

            var result = KerbalsModule.ResolveRecoverOnlyFlights(events, new List<double> { 5000.0 }, out _);

            Assert.Equal(new[] { "Jebediah Kerman" }, result.Keys);
            Assert.Equal(new List<KerbalCareerLogEntry> { E(5, "Recover") }, result["Jebediah Kerman"]);
        }

        [Fact]
        public void ResolveRecoverOnlyAppends_SkipsPresentEntriesAndTakenFlightNumbers()
        {
            // Flight 3 already in the roster as is; flight 5 reused after a rewind by a flight
            // that ended in Die (appending there would cancel the death reset); flight 6 used
            // by a ledger row; flight 8 free.
            var recoverOnly = new List<KerbalCareerLogEntry>
            {
                E(3, "Recover"), E(5, "Recover"), E(6, "Recover"), E(8, "Recover"),
            };
            var roster = new List<KerbalCareerLogEntry>
            {
                E(3, "Recover"), E(5, "Flight", "Kerbin"), E(5, "Die"),
            };
            var ledger = new KerbalCareerEntries();
            ledger.UnionWith(new[] { E(6, "Orbit", "Kerbin") });

            int taken;
            var appends = KerbalsModule.ResolveRecoverOnlyAppends(recoverOnly, roster, ledger, out taken);

            Assert.Equal(new List<KerbalCareerLogEntry> { E(8, "Recover") }, appends);
            Assert.Equal(2, taken);
        }

        [Fact]
        public void Reassert_AfterACareerStartRewind_RestoresTheRecoverOnlyFlights()
        {
            // The playtest shape (`3.sfs` vs `3 - after rewind.sfs`): Jeb's flights 4, 5 and 8
            // and Val's flight 0 were launched and recovered on the pad with no recording; each
            // left an untagged ExperienceGained event in a committed milestone and an untagged
            // recovery funds row. Before the fix they stayed lost and Jeb's counter read 8.
            var module = new KerbalsModule();
            module.ProcessAction(XpAction("Jebediah Kerman",
                E(0, "Flight", "Kerbin"), E(0, "Recover"),
                E(1, "Flight", "Kerbin"), E(2, "Flight", "Kerbin"), E(3, "Orbit", "Kerbin"),
                E(6, "Orbit", "Kerbin"), E(7, "Orbit", "Kerbin"), E(7, "Recover")));
            module.ProcessAction(XpAction("Valentina Kerman",
                E(1, "Flight", "Kerbin"), E(4, "Flyby", "Mun"), E(4, "Recover")));
            module.ProcessAction(RecoveryFunds(4746.3347119191558));
            module.ProcessAction(RecoveryFunds(4843.3147119212726));
            module.ProcessAction(RecoveryFunds(23938.461352596558));
            module.ProcessAction(RecoveryFunds(151129.79709179507));
            AddCommittedMilestone(
                XpEvent("Jebediah Kerman", 4746.3347119191558, null, E(4, "Recover")),
                XpEvent("Valentina Kerman", 4843.3147119212726, null, E(0, "Recover")));
            AddCommittedMilestone(
                XpEvent("Jebediah Kerman", 23938.461352596558, null, E(5, "Recover")));
            AddCommittedMilestone(
                XpEvent("Jebediah Kerman", 151129.79709179507, null, E(8, "Recover")));

            var roster = new CounterRosterFacade();
            roster.Add("Jebediah Kerman");
            roster.Add("Valentina Kerman");

            module.ApplyToRoster(roster);

            var jeb = roster.Kerbals["Jebediah Kerman"].Career;
            Assert.Contains(E(4, "Recover"), jeb);
            Assert.Contains(E(5, "Recover"), jeb);
            Assert.Contains(E(8, "Recover"), jeb);
            Assert.Contains(E(0, "Recover"), roster.Kerbals["Valentina Kerman"].Career);
            Assert.Equal(9, roster.Kerbals["Jebediah Kerman"].CareerFlight);
            Assert.Equal(9, roster.Kerbals["Jebediah Kerman"].FlightLogFlight);
            Assert.Equal(5, roster.Kerbals["Valentina Kerman"].CareerFlight);
            Assert.Contains(logLines, l => l.Contains("[KerbalsModule]")
                && l.Contains("Career-log re-assert: kerbals=2")
                && l.Contains("recoverOnlyAppended=4")
                && l.Contains("recoverOnlyEvents=4")
                && l.Contains("recoverOnlyUnmatched=0"));
            Assert.Contains(logLines, l => l.Contains("[KerbalsModule]")
                && l.Contains("'Jebediah Kerman' recover-only flights restored: [4,5,8]"));

            // A second pass is idempotent: nothing appended again.
            logLines.Clear();
            int appendsBefore = roster.AppendAttempts.Count;
            module.ApplyToRoster(roster);
            Assert.Equal(appendsBefore, roster.AppendAttempts.Count);
            Assert.Equal(1, jeb.FindAll(e => e.Equals(E(4, "Recover"))).Count);
        }

        [Fact]
        public void Reassert_RecoverOnlyFlightWithoutUntaggedRecoveryFunds_IsNotRestored()
        {
            // The recovery's funds row is tagged (a recording owned the recovery, e.g. a Re-Fly
            // attempt whose rows a Discard later removes) or the walk did not read it: the
            // event alone proves nothing and the entry stays out. Fails if the funds-row match
            // is dropped.
            var module = new KerbalsModule();
            module.ProcessAction(XpAction("Jebediah Kerman", E(0, "Flight", "Kerbin"), E(0, "Recover")));
            module.ProcessAction(RecoveryFunds(4746.3347119191558, "rec-attempt"));
            // An unrelated recover-only recovery at another UT keeps the scan running.
            module.ProcessAction(RecoveryFunds(1000.0));
            AddCommittedMilestone(
                XpEvent("Jebediah Kerman", 4746.3347119191558, null, E(4, "Recover")),
                XpEvent("Jebediah Kerman", 151129.79709179507, null, E(8, "Recover")));

            var roster = new CounterRosterFacade();
            roster.Add("Jebediah Kerman");

            module.ApplyToRoster(roster);

            Assert.DoesNotContain(E(4, "Recover"), roster.Kerbals["Jebediah Kerman"].Career);
            Assert.DoesNotContain(E(8, "Recover"), roster.Kerbals["Jebediah Kerman"].Career);
            Assert.Equal(1, roster.Kerbals["Jebediah Kerman"].CareerFlight);
        }

        [Fact]
        public void Reassert_RecoverOnlyWithNoLedgerXp_StillRestoresAndRaisesTheCounter()
        {
            // A kerbal whose only flights were recover-only has no KerbalExperience row at all.
            var module = new KerbalsModule();
            module.ProcessAction(RecoveryFunds(4843.3147119212726));
            AddCommittedMilestone(
                XpEvent("Valentina Kerman", 4843.3147119212726, null, E(0, "Recover")));
            var roster = new CounterRosterFacade();
            roster.Add("Valentina Kerman");

            module.ApplyToRoster(roster);

            Assert.Equal(new List<KerbalCareerLogEntry> { E(0, "Recover") },
                roster.Kerbals["Valentina Kerman"].Career);
            Assert.Equal(1, roster.Kerbals["Valentina Kerman"].CareerFlight);
            Assert.Contains(logLines, l => l.Contains("Career-log re-assert: kerbals=1")
                && l.Contains("recoverOnlyAppended=1"));
        }

        [Fact]
        public void Reassert_ReFlySessionActive_RestoresNoRecoverOnlyFlight()
        {
            var module = new KerbalsModule();
            module.ProcessAction(RecoveryFunds(4843.3147119212726));
            AddCommittedMilestone(
                XpEvent("Valentina Kerman", 4843.3147119212726, null, E(0, "Recover")));
            var roster = new CounterRosterFacade();
            roster.Add("Valentina Kerman");

            KerbalsModule.ReFlySessionActiveOverrideForTesting = true;
            module.ApplyToRoster(roster);

            Assert.Empty(roster.AppendAttempts);
            Assert.Empty(roster.Kerbals["Valentina Kerman"].Career);
        }

        /// <summary>
        /// A deterministic function of the entry list only, standing in for stock's
        /// CalculateExperience (which reads the entries and never the counter): equal entry
        /// lists give equal values, so a changed value means an entry moved.
        /// </summary>
        private static float StandInExperience(IReadOnlyList<KerbalCareerLogEntry> entries)
        {
            float xp = 0f;
            for (int i = 0; i < entries.Count; i++)
                xp += (entries[i].Flight + 1) * (entries[i].Type.Length + entries[i].Target.Length);
            return xp;
        }

        private sealed class FakeKerbal
        {
            public List<KerbalCareerLogEntry> Career = new List<KerbalCareerLogEntry>();
            public int CareerFlight;
            public int FlightLogFlight;
            public int OpenFlightEntries;
        }

        /// <summary>
        /// Roster facade with per-kerbal career entries and the two counters. The advance
        /// runs the production pure decision, mirroring the real facade.
        /// </summary>
        private sealed class CounterRosterFacade : KerbalsModule.IKerbalRosterFacade
        {
            public readonly Dictionary<string, FakeKerbal> Kerbals =
                new Dictionary<string, FakeKerbal>(StringComparer.Ordinal);
            public readonly List<string> AppendAttempts = new List<string>();
            public readonly List<string> AdvanceAttempts = new List<string>();

            public void Add(string name, List<KerbalCareerLogEntry> career = null,
                int careerFlight = 0, int flightLogFlight = 0)
            {
                Kerbals[name] = new FakeKerbal
                {
                    Career = career != null
                        ? new List<KerbalCareerLogEntry>(career)
                        : new List<KerbalCareerLogEntry>(),
                    CareerFlight = careerFlight,
                    FlightLogFlight = flightLogFlight,
                };
            }

            public bool TryGetStatus(string name, out ProtoCrewMember.RosterStatus status)
            {
                status = default(ProtoCrewMember.RosterStatus);
                return false;
            }

            public bool TryCreateGeneratedStandIn(string trait, out string generatedName)
            {
                generatedName = null;
                return false;
            }

            public bool TryRecreateStandIn(string desiredName, string trait) { return false; }
            public bool TryRemove(string name) { return false; }
            public bool IsKerbalOnLiveVessel(string kerbalName) { return false; }
            public bool IsKerbalOnVesselWithPid(string kerbalName, ulong vesselPersistentId) { return false; }

            public List<KerbalCareerLogEntry> GetCareerLogEntries(string kerbalName)
            {
                FakeKerbal k;
                return Kerbals.TryGetValue(kerbalName, out k)
                    ? new List<KerbalCareerLogEntry>(k.Career)
                    : null;
            }

            public int AppendCareerLogEntries(
                string kerbalName, IReadOnlyList<KerbalCareerLogEntry> entries)
            {
                AppendAttempts.Add(kerbalName ?? "");
                FakeKerbal k;
                if (!Kerbals.TryGetValue(kerbalName, out k)) return -1;
                if (entries == null) return 0;
                k.Career.AddRange(entries);
                return entries.Count;
            }

            public KerbalsModule.FlightCounterAdvance AdvanceFlightCounters(
                string kerbalName, int nextFlight,
                out int careerFlightBefore, out int flightLogFlightBefore)
            {
                AdvanceAttempts.Add(kerbalName ?? "");
                careerFlightBefore = 0;
                flightLogFlightBefore = 0;
                FakeKerbal k;
                if (!Kerbals.TryGetValue(kerbalName, out k))
                    return KerbalsModule.FlightCounterAdvance.Absent;
                careerFlightBefore = k.CareerFlight;
                flightLogFlightBefore = k.FlightLogFlight;
                int careerSteps, flightLogSteps;
                var decision = KerbalsModule.DecideFlightCounterAdvance(
                    k.CareerFlight, k.FlightLogFlight, k.OpenFlightEntries, nextFlight,
                    out careerSteps, out flightLogSteps);
                k.CareerFlight += careerSteps;
                k.FlightLogFlight += flightLogSteps;
                return decision;
            }
        }
    }
}
