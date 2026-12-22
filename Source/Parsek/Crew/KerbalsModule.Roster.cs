using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // Applying to the KSP roster: career log entries, the roster facade, reached committed hires and dismissals, ApplyToRoster, the career-log re-assert and the tombstoned roster cleanup.
    internal partial class KerbalsModule : IResourceModule
    {
        // ────────────────────────────────────────────────────────
        // ApplyToRoster — KSP state mutations
        // ────────────────────────────────────────────────────────

        /// <summary>
        /// Unions a <see cref="GameActionType.KerbalExperience"/> row's career-log entries
        /// into the per-kerbal accumulator. Set-union only - see
        /// <see cref="careerEntriesByKerbal"/> for why that is the whole safety argument.
        /// </summary>
        private void AccumulateCareerEntries(GameAction action)
        {
            if (action == null || string.IsNullOrEmpty(action.KerbalName))
                return;
            if (string.IsNullOrEmpty(action.KerbalCareerEntries))
                return;

            var parsed = KerbalCareerLogEntry.ParseSet(action.KerbalCareerEntries);
            if (parsed.Count == 0)
                return;

            KerbalCareerEntries accumulator;
            if (!careerEntriesByKerbal.TryGetValue(action.KerbalName, out accumulator))
            {
                accumulator = new KerbalCareerEntries();
                careerEntriesByKerbal[action.KerbalName] = accumulator;
            }
            accumulator.UnionWith(parsed);
        }

        /// <summary>
        /// Snapshot of every kerbal's accumulated career-log entries. Read by the
        /// LedgerGroundTruth harness to build the KerbalXp reconstruction facet.
        /// </summary>
        internal Dictionary<string, HashSet<KerbalCareerLogEntry>> SnapshotCareerEntries()
        {
            var result = new Dictionary<string, HashSet<KerbalCareerLogEntry>>(StringComparer.Ordinal);
            foreach (var kvp in careerEntriesByKerbal)
            {
                if (kvp.Value == null || kvp.Value.Count == 0) continue;
                result[kvp.Key] = new HashSet<KerbalCareerLogEntry>(kvp.Value.Entries);
            }
            return result;
        }

        /// <summary>
        /// The accumulated career-log entries for one kerbal, or null. Test/diagnostic seam.
        /// </summary>
        internal KerbalCareerEntries GetCareerEntriesForTesting(string kerbalName)
        {
            if (string.IsNullOrEmpty(kerbalName)) return null;
            KerbalCareerEntries accumulator;
            return careerEntriesByKerbal.TryGetValue(kerbalName, out accumulator)
                ? accumulator
                : null;
        }

        internal interface IKerbalRosterFacade
        {
            bool TryGetStatus(string name, out ProtoCrewMember.RosterStatus status);
            bool TryCreateGeneratedStandIn(string trait, out string generatedName);
            bool TryRecreateStandIn(string desiredName, string trait);
            bool TryRemove(string name);

            /// <summary>
            /// True if the named kerbal is currently a crew member on a loaded
            /// non-ghost vessel in the active scene. Retained for
            /// diagnostics / legacy callers; the
            /// <see cref="ApplyToRoster"/> guard now uses the pid-scoped
            /// <see cref="IsKerbalOnVesselWithPid"/> instead so a stale
            /// name-only rescue marker cannot suppress an unrelated fresh
            /// reservation for the same kerbal who happens to be on the
            /// active player vessel (#615 P1 review fourth pass).
            /// </summary>
            bool IsKerbalOnLiveVessel(string kerbalName);

            /// <summary>
            /// True if the named kerbal is currently a crew member on the
            /// loaded non-ghost vessel whose <see cref="Vessel.persistentId"/>
            /// equals <paramref name="vesselPersistentId"/>. Used by the
            /// <see cref="ApplyToRoster"/> rescue-completion guard to scope
            /// the rescue marker to the actual vessel the rescue placed the
            /// kerbal onto: a stale marker pointing at a destroyed or
            /// stale-pid vessel produces <c>false</c> here, so the guard
            /// declines and the legitimate-recreate path runs.
            ///
            /// <para>
            /// P1 review (fourth pass): the previous "marker plus
            /// IsKerbalOnLiveVessel" predicate could fire on a later
            /// unrelated reservation for the same kerbal who was on the
            /// active player vessel — exactly the failure mode this
            /// pid-scoped check eliminates.
            /// </para>
            /// </summary>
            bool IsKerbalOnVesselWithPid(string kerbalName, ulong vesselPersistentId);

            /// <summary>
            /// The kerbal's current career-log entries, or null when the kerbal is not on the
            /// roster. Read-only snapshot; the caller diffs against the ledger accumulator.
            /// </summary>
            List<KerbalCareerLogEntry> GetCareerLogEntries(string kerbalName);

            /// <summary>
            /// APPENDS the given career-log entries to the kerbal and triggers stock's XP
            /// recompute. Returns the number appended, or -1 when the kerbal is absent.
            ///
            /// <para>
            /// Append-only by contract - there is deliberately no remove counterpart, so no
            /// caller can turn the re-assert into a subtraction. The quicksave load has
            /// already removed the XP of superseded flights; this only puts back what a
            /// SURVIVING flight earned.
            /// </para>
            /// </summary>
            int AppendCareerLogEntries(
                string kerbalName, IReadOnlyList<KerbalCareerLogEntry> entries);

            /// <summary>
            /// Raises the kerbal's CAREER_LOG and FLIGHT_LOG <c>flight</c> counters to
            /// <paramref name="nextFlight"/> through stock's <c>FlightLog.AddFlight</c>, as
            /// <see cref="DecideFlightCounterAdvance"/> rules. Never lowers a counter and never
            /// touches an entry, so the XP stock derives from the career log is unchanged.
            /// The out values are the counters before the call (0 when absent).
            /// </summary>
            FlightCounterAdvance AdvanceFlightCounters(
                string kerbalName, int nextFlight,
                out int careerFlightBefore, out int flightLogFlightBefore);
        }

        private sealed class KerbalRosterFacade : IKerbalRosterFacade
        {
            private readonly KerbalRoster roster;

            public KerbalRosterFacade(KerbalRoster roster)
            {
                this.roster = roster;
            }

            public bool TryGetStatus(string name, out ProtoCrewMember.RosterStatus status)
            {
                status = default(ProtoCrewMember.RosterStatus);
                if (roster == null || string.IsNullOrEmpty(name))
                    return false;

                foreach (ProtoCrewMember pcm in roster.Crew)
                {
                    if (pcm.name != name) continue;
                    status = pcm.rosterStatus;
                    return true;
                }

                return false;
            }

            /// <summary>
            /// Finds a roster member by name across the WHOLE roster, not just
            /// <c>roster.Crew</c>: a recovered kerbal is Available, and the XP re-assert must
            /// reach them there.
            /// </summary>
            private ProtoCrewMember FindMember(string name)
            {
                if (roster == null || string.IsNullOrEmpty(name)) return null;
                try { return roster[name]; }
                catch { return null; }
            }

            public List<KerbalCareerLogEntry> GetCareerLogEntries(string kerbalName)
            {
                var member = FindMember(kerbalName);
                if (member == null || member.careerLog == null) return null;

                var result = new List<KerbalCareerLogEntry>();
                var log = member.careerLog;
                for (int i = 0; i < log.Count; i++)
                {
                    var entry = log[i];
                    if (entry == null || string.IsNullOrEmpty(entry.type)) continue;
                    result.Add(new KerbalCareerLogEntry(entry.flight, entry.type, entry.target));
                }
                return result;
            }

            public int AppendCareerLogEntries(
                string kerbalName, IReadOnlyList<KerbalCareerLogEntry> entries)
            {
                var member = FindMember(kerbalName);
                if (member == null || member.careerLog == null) return -1;
                if (entries == null || entries.Count == 0) return 0;

                int appended = 0;
                for (int i = 0; i < entries.Count; i++)
                {
                    var entry = entries[i];
                    if (string.IsNullOrEmpty(entry.Type)) continue;
                    member.careerLog.AddEntry(new FlightLog.Entry(
                        entry.Flight,
                        entry.Type,
                        string.IsNullOrEmpty(entry.Target) ? null : entry.Target));
                    appended++;
                }

                if (appended > 0)
                {
                    // Decompile-verified stock recompute: UpdateExperience re-derives
                    // `experience` via KerbalRoster.CalculateExperience(careerLog) and fires
                    // GameEvents.onKerbalLevelUp when the level actually changes.
                    member.UpdateExperience();
                }
                return appended;
            }

            public FlightCounterAdvance AdvanceFlightCounters(
                string kerbalName, int nextFlight,
                out int careerFlightBefore, out int flightLogFlightBefore)
            {
                careerFlightBefore = 0;
                flightLogFlightBefore = 0;
                var member = FindMember(kerbalName);
                if (member == null || member.careerLog == null || member.flightLog == null)
                    return FlightCounterAdvance.Absent;

                careerFlightBefore = member.careerLog.Flight;
                flightLogFlightBefore = member.flightLog.Flight;
                int careerSteps, flightLogSteps;
                var decision = DecideFlightCounterAdvance(
                    careerFlightBefore, flightLogFlightBefore, member.flightLog.Count, nextFlight,
                    out careerSteps, out flightLogSteps);
                if (decision != FlightCounterAdvance.Advanced)
                    return decision;

                // FlightLog.flight is private; AddFlight (flight + 1) is stock's only writer
                // outside Load, and the one ArchiveFlightLog uses on both logs.
                for (int i = 0; i < careerSteps; i++)
                    member.careerLog.AddFlight();
                for (int i = 0; i < flightLogSteps; i++)
                    member.flightLog.AddFlight();
                return decision;
            }

            public bool TryCreateGeneratedStandIn(string trait, out string generatedName)
            {
                generatedName = null;
                if (roster == null)
                    return false;

                ProtoCrewMember newStandIn = roster.GetNewKerbal(
                    ProtoCrewMember.KerbalType.Crew);
                if (newStandIn == null)
                    return false;

                KerbalRoster.SetExperienceTrait(newStandIn, trait);
                generatedName = newStandIn.name;
                return true;
            }

            public bool TryRecreateStandIn(string desiredName, string trait)
            {
                if (roster == null || string.IsNullOrEmpty(desiredName))
                    return false;

                var pcm = roster.GetNewKerbal(ProtoCrewMember.KerbalType.Crew);
                if (pcm == null)
                    return false;

                pcm.ChangeName(desiredName);
                KerbalRoster.SetExperienceTrait(pcm, trait);
                return true;
            }

            public bool TryRemove(string name)
            {
                if (roster == null || string.IsNullOrEmpty(name))
                    return false;

                var pcm = FindInRoster(roster, name);
                if (pcm == null)
                    return false;

                roster.Remove(pcm);
                return true;
            }

            /// <summary>
            /// Walk loaded vessels (excluding the lightweight ghost-map ProtoVessels
            /// owned by <see cref="GhostMapPresence"/>) and return true if
            /// <paramref name="kerbalName"/> is on any of them. Mirrors the
            /// "existing crew" set built by <see cref="VesselSpawner.BuildExistingCrewHolders"/>
            /// but checks a single name without materializing the full set.
            ///
            /// <para>
            /// Wrapped in a try/catch because <c>FlightGlobals</c> initializes
            /// against Unity's <c>Quaternion.Euler</c> (TypeInitializationException
            /// outside Unity runtime). xUnit harness tests that call
            /// <see cref="ApplyToRoster(KerbalRoster)"/> through the wrapper
            /// must still see the rescue-completion guard return false (no
            /// rescue happened in a headless test) instead of crashing.
            /// </para>
            /// </summary>
            public bool IsKerbalOnLiveVessel(string kerbalName)
            {
                if (string.IsNullOrEmpty(kerbalName)) return false;
                try
                {
                    var vessels = FlightGlobals.Vessels;
                    if (vessels == null) return false;
                    for (int v = 0; v < vessels.Count; v++)
                    {
                        var vessel = vessels[v];
                        if (vessel == null) continue;
                        if (GhostMapPresence.IsGhostMapVessel(vessel.persistentId)) continue;
                        var crew = vessel.GetVesselCrew();
                        if (crew == null) continue;
                        for (int c = 0; c < crew.Count; c++)
                        {
                            var pcm = crew[c];
                            if (pcm == null) continue;
                            if (string.Equals(pcm.name, kerbalName, System.StringComparison.Ordinal))
                                return true;
                        }
                    }
                    return false;
                }
                catch (System.Exception ex)
                {
                    // FlightGlobals not initialized (xUnit test environment) or
                    // some other transient KSP-side failure. Fall through as if
                    // the kerbal is not on a live vessel — the recreate path
                    // will run, and the in-game playtest exercises the live
                    // path.
                    ParsekLog.Verbose("KerbalsModule",
                        $"IsKerbalOnLiveVessel: FlightGlobals access failed ({ex.GetType().Name}) — " +
                        $"treating '{kerbalName}' as not on live vessel");
                    return false;
                }
            }

            /// <summary>
            /// Walk loaded vessels (excluding ghost-map ProtoVessels) and
            /// return true if <paramref name="kerbalName"/> is on the vessel
            /// whose <see cref="Vessel.persistentId"/> equals
            /// <paramref name="vesselPersistentId"/>. Pid-scoped variant used
            /// by the #615 ApplyToRoster guard so a stale name-only marker
            /// cannot suppress an unrelated fresh reservation.
            /// </summary>
            public bool IsKerbalOnVesselWithPid(string kerbalName, ulong vesselPersistentId)
            {
                if (string.IsNullOrEmpty(kerbalName)) return false;
                try
                {
                    var vessels = FlightGlobals.Vessels;
                    if (vessels == null) return false;
                    for (int v = 0; v < vessels.Count; v++)
                    {
                        var vessel = vessels[v];
                        if (vessel == null) continue;
                        if (vessel.persistentId != vesselPersistentId) continue;
                        if (GhostMapPresence.IsGhostMapVessel(vessel.persistentId)) continue;
                        var crew = vessel.GetVesselCrew();
                        if (crew == null) return false;
                        for (int c = 0; c < crew.Count; c++)
                        {
                            var pcm = crew[c];
                            if (pcm == null) continue;
                            if (string.Equals(pcm.name, kerbalName, System.StringComparison.Ordinal))
                                return true;
                        }
                        // Pid matched but the kerbal is no longer on it.
                        return false;
                    }
                    return false;
                }
                catch (System.Exception ex)
                {
                    ParsekLog.Verbose("KerbalsModule",
                        $"IsKerbalOnVesselWithPid: FlightGlobals access failed ({ex.GetType().Name}) — " +
                        $"treating '{kerbalName}' / vesselPid={vesselPersistentId} as not matched");
                    return false;
                }
            }
        }

        /// <summary>
        /// Makes the hires a clock advance reached (committed-future KerbalHire rows past the
        /// previous patch's cutoff, <see cref="LedgerOrchestrator.RecalculateAndPatchForClockAdvance"/>,
        /// or a later pass whose funds patch applies a row that crossing could not:
        /// <see cref="LedgerOrchestrator.ResolveCommittedHiresToMake"/>):
        /// a load back in time put each kerbal back among the applicants, and nothing else
        /// hires him when the clock reaches his row. Promotes an Applicant to Crew the way
        /// stock <c>KerbalRoster.HireApplicant</c> does minus its <c>OnCrewmemberHired</c>
        /// (decompiled: fire, then <c>type = Crew</c>), whose Funding listener would charge
        /// the cost a second time; the row's cost reaches the funds patch. Anyone not an
        /// Applicant is left alone. A kerbal missing from the roster whose row says the debug
        /// menu made him (<see cref="CheatKerbalCreation"/>; the load predates him) is made
        /// again as made through <paramref name="createMade"/>, when given and it knows him.
        /// An Applicant promoted where the reached row is a debug-menu creation row is a stock
        /// applicant that drew the made kerbal's name after a load dropped him (both come from
        /// <c>CrewGenerator.GetRandomName</c>, and stock avoids only names on the roster now):
        /// <paramref name="restoreMadeStats"/> gives him the stats the debug menu made him with
        /// (null: the reached row is not a creation row; true: given; false: failed), so the
        /// committed flight's kerbal arrives exactly as made (todo
        /// CHEAT-CREATED-KERBAL-NAME-CLASH). Both delegates judge the row the clock reached
        /// (<see cref="ReachedCreationRow"/>), never any creation row of that name: a plain
        /// hire of a same-named applicant stays the hire the player made.
        /// Returns the number promoted or made.
        /// </summary>
        internal static int PromoteReachedCommittedHires(
            IList<string> kerbalNames,
            Func<string, ProtoCrewMember.KerbalType?> readType,
            Func<string, bool> promote,
            Func<string, bool?> createMade = null,
            Func<string, bool?> restoreMadeStats = null,
            Func<string, bool?> restoreFromPreRewind = null)
        {
            if (kerbalNames == null || kerbalNames.Count == 0 || readType == null || promote == null)
                return 0;
            int promoted = 0, notApplicant = 0, missing = 0, failed = 0, made = 0, restored = 0;
            int fromPreRewind = 0;
            for (int i = 0; i < kerbalNames.Count; i++)
            {
                string name = kerbalNames[i];
                if (string.IsNullOrEmpty(name)) continue;
                ProtoCrewMember.KerbalType? type = readType(name);
                if (!type.HasValue)
                {
                    // null: no creation row names him; true / false: made / the make failed.
                    bool? createdMade = createMade != null ? createMade(name) : null;
                    if (createdMade == true)
                    {
                        made++;
                        ParsekLog.Info(Tag,
                            $"Committed hire applied: '{name}' was made by the debug menu and is not on the " +
                            "loaded roster; made again as made (his creation row is on the timeline)");
                        continue;
                    }
                    if (createdMade == false)
                    {
                        failed++;
                        ParsekLog.Warn(Tag, $"Committed hire reached but making debug-menu kerbal '{name}' again failed");
                        continue;
                    }
                    // null: the pre-rewind roster did not hold him; true / false: hired / failed.
                    bool? recreated = restoreFromPreRewind != null ? restoreFromPreRewind(name) : null;
                    if (recreated == true)
                    {
                        fromPreRewind++;
                        ParsekLog.Info(Tag,
                            $"Committed hire applied: '{name}' is not on the restored save's roster; " +
                            "recreated from the pre-rewind roster and hired");
                        continue;
                    }
                    if (recreated == false)
                    {
                        failed++;
                        ParsekLog.Warn(Tag,
                            $"Committed hire reached but recreating '{name}' from the pre-rewind roster failed");
                        continue;
                    }
                    missing++;
                    ParsekLog.Warn(Tag,
                        $"Committed hire reached but '{name}' is not on the roster; nothing to hire");
                    continue;
                }
                if (type.Value != ProtoCrewMember.KerbalType.Applicant)
                {
                    notApplicant++;
                    ParsekLog.Verbose(Tag,
                        $"Committed hire reached: '{name}' already type={type.Value}; nothing to do");
                    continue;
                }
                if (promote(name))
                {
                    promoted++;
                    ParsekLog.Info(Tag,
                        $"Committed hire applied: '{name}' Applicant -> Crew as the clock reached its row " +
                        "(no stock hire event: the ledger row carries the cost)");
                    bool? statsGiven = restoreMadeStats != null ? restoreMadeStats(name) : null;
                    if (statsGiven == true)
                    {
                        restored++;
                        ParsekLog.Info(Tag,
                            $"Committed hire applied: '{name}' was a stock applicant under the name of a kerbal " +
                            "the debug menu made; given the stats he was made with");
                    }
                    else if (statsGiven == false)
                    {
                        ParsekLog.Warn(Tag,
                            $"Committed hire reached: giving '{name}' the stats the debug menu made him with failed");
                    }
                }
                else
                {
                    failed++;
                    ParsekLog.Warn(Tag, $"Committed hire reached but promoting '{name}' failed");
                }
            }
            ParsekLog.Info(Tag,
                $"PromoteReachedCommittedHires: rows={kerbalNames.Count.ToString(CultureInfo.InvariantCulture)} " +
                $"promoted={promoted.ToString(CultureInfo.InvariantCulture)} " +
                $"notApplicant={notApplicant.ToString(CultureInfo.InvariantCulture)} " +
                $"missing={missing.ToString(CultureInfo.InvariantCulture)} " +
                $"failed={failed.ToString(CultureInfo.InvariantCulture)} " +
                $"made={made.ToString(CultureInfo.InvariantCulture)} " +
                $"madeStatsRestored={restored.ToString(CultureInfo.InvariantCulture)} " +
                $"fromPreRewind={fromPreRewind.ToString(CultureInfo.InvariantCulture)}");
            return promoted + made + fromPreRewind;
        }

        /// <summary>
        /// Pure: the kerbal names of the reached hire rows, in order, without repeats.
        /// </summary>
        internal static List<string> ReachedHireNames(IList<GameAction> reachedRows)
        {
            var names = new List<string>();
            if (reachedRows == null) return names;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < reachedRows.Count; i++)
            {
                GameAction row = reachedRows[i];
                if (row != null && !string.IsNullOrEmpty(row.KerbalName) && seen.Add(row.KerbalName))
                    names.Add(row.KerbalName);
            }
            return names;
        }

        /// <summary>
        /// Pure: the debug-menu creation row the clock reached for <paramref name="name"/>:
        /// the first reached hire row of that name when it carries the made stats, else null.
        /// A plain hire reached under the name (the player hired a same-named stock applicant)
        /// is not a creation row, whatever creation rows of the name the ledger holds
        /// elsewhere, so it neither makes the kerbal as made nor gives him the made stats.
        /// </summary>
        internal static GameAction ReachedCreationRow(IList<GameAction> reachedRows, string name)
        {
            if (reachedRows == null || string.IsNullOrEmpty(name)) return null;
            for (int i = 0; i < reachedRows.Count; i++)
            {
                GameAction row = reachedRows[i];
                if (row == null || row.Type != GameActionType.KerbalHire
                    || !string.Equals(row.KerbalName, name, StringComparison.Ordinal))
                    continue;
                return row.CarriesCreatedKerbalStats ? row : null;
            }
            return null;
        }

        /// <summary>Live wrapper over the pure core, on the game's roster, for the hire rows
        /// the clock reached. A missing kerbal whose reached row is his debug-menu creation
        /// row is made again as made, and an applicant promoted at such a row is given the
        /// made stats (<see cref="ReachedCreationRow"/>).</summary>
        internal static int PromoteReachedCommittedHires(
            KerbalRoster roster, IList<GameAction> reachedRows)
        {
            if (roster == null)
            {
                ParsekLog.Verbose(Tag, "PromoteReachedCommittedHires: no roster - skipping");
                return 0;
            }
            List<string> kerbalNames = ReachedHireNames(reachedRows);
            using (SuppressionGuard.Crew())
            {
                return PromoteReachedCommittedHires(
                    kerbalNames,
                    name =>
                    {
                        ProtoCrewMember pcm = null;
                        try { pcm = roster[name]; }
                        catch { pcm = null; }
                        return pcm != null ? pcm.type : (ProtoCrewMember.KerbalType?)null;
                    },
                    name =>
                    {
                        ProtoCrewMember pcm = null;
                        try { pcm = roster[name]; }
                        catch { pcm = null; }
                        if (pcm == null) return false;
                        pcm.type = ProtoCrewMember.KerbalType.Crew;
                        return pcm.type == ProtoCrewMember.KerbalType.Crew;
                    },
                    name =>
                    {
                        GameAction creation = ReachedCreationRow(reachedRows, name);
                        if (creation == null) return null;
                        // As the spawn path creates a missing crew member, with his own stats.
                        ProtoCrewMember pcm = roster.GetNewKerbal(ProtoCrewMember.KerbalType.Crew);
                        if (pcm == null) return false;
                        pcm.ChangeName(name);
                        CheatKerbalCreation.ApplyStats(pcm, creation);
                        pcm.rosterStatus = ProtoCrewMember.RosterStatus.Available;
                        return pcm.type == ProtoCrewMember.KerbalType.Crew;
                    },
                    name =>
                    {
                        GameAction creation = ReachedCreationRow(reachedRows, name);
                        if (creation == null) return null;
                        ProtoCrewMember pcm = null;
                        try { pcm = roster[name]; }
                        catch { pcm = null; }
                        if (pcm == null) return false;
                        CheatKerbalCreation.ApplyStats(pcm, creation);
                        return true;
                    },
                    name => RecreateFromPreRewindRoster(roster, name));
            }
        }

        /// <summary>
        /// A kerbal a later pass hired that the restored save never offered (the applicant
        /// list is drawn at random per save) is made again from the pre-rewind roster's copy
        /// of him and hired (todo REWIND-RESTORED-WORLD-PHASE-3 item 2): his own name, trait,
        /// stats and earned experience, Available at the complex. The restored-world load's own
        /// capture answers first, then the carry (a hire reached in a later scene of that world).
        /// Null when neither holds him.
        /// </summary>
        private static bool? RecreateFromPreRewindRoster(KerbalRoster roster, string name)
        {
            string source = ResolvePreRewindKerbalSource(
                (string n, out ConfigNode c) => PreRewindWorldCapture.TryGetKerbal(n, out c),
                (string n, out ConfigNode c) => RestoredWorldCarry.TryGetKerbal(n, out c),
                name, out ConfigNode captured);
            if (source == null)
                return null;
            ParsekLog.Verbose(Tag, $"Recreating '{name}' from the pre-rewind roster (source={source})");
            try
            {
                Game.Modes mode = HighLogic.CurrentGame != null ? HighLogic.CurrentGame.Mode : Game.Modes.CAREER;
                var pcm = new ProtoCrewMember(mode, captured.CreateCopy(), ProtoCrewMember.KerbalType.Crew);
                if (!string.Equals(pcm.name, name, StringComparison.Ordinal))
                    return false;
                pcm.type = ProtoCrewMember.KerbalType.Crew;
                pcm.rosterStatus = ProtoCrewMember.RosterStatus.Available;
                pcm.seatIdx = -1;
                if (!roster.AddCrewMember(pcm))
                    return false;
                return roster.Exists(name);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, $"Recreating '{name}' from the pre-rewind roster threw {ex.GetType().Name}: {ex.Message}");
                return false;
            }
        }

        internal delegate bool TryGetKerbalNode(string name, out ConfigNode node);

        /// <summary>
        /// Pure: where the pre-rewind copy of <paramref name="name"/> comes from: "capture" (the
        /// restored-world load in force), "carried" (a later scene of that world), or null.
        /// </summary>
        internal static string ResolvePreRewindKerbalSource(
            TryGetKerbalNode capture, TryGetKerbalNode carried, string name, out ConfigNode node)
        {
            node = null;
            if (capture != null && capture(name, out node) && node != null)
                return "capture";
            node = null;
            if (carried != null && carried(name, out node) && node != null)
                return "carried";
            node = null;
            return null;
        }

        /// <summary>
        /// One kerbal the reached-rescue pass makes crew: the rescued kerbal's name and the
        /// trait his rescue row recorded (null when unknown), which a kerbal created because
        /// he is missing from the roster gets.
        /// </summary>
        internal struct RescueToMake
        {
            public string Name;
            public string Trait;

            public RescueToMake(string name, string trait)
            {
                Name = name;
                Trait = trait;
            }
        }

        /// <summary>What the reached-rescue pass does with one named kerbal.</summary>
        internal enum RescuePromotion
        {
            /// <summary>No roster entry of that name (the loaded save predates the rescue
            /// contract's offer, which is when stock creates the stranded kerbal): created as
            /// Crew, Available, as the rescue flight left him (owner ruling 2026-11-30).</summary>
            CreateMissing,
            /// <summary>Not an Unowned kerbal: already crew (stock, the end spawn or an earlier
            /// pass made him), or some other kerbal now carries the name.</summary>
            NotUnowned,
            /// <summary>Unowned but Dead or Missing in this world: left alone, so a promotion
            /// never hands stock a kerbal to respawn.</summary>
            NotAlive,
            /// <summary>Unowned and aboard a vessel: becomes Crew, stays Assigned there.</summary>
            PromoteAboard,
            /// <summary>Unowned, Assigned and aboard no vessel: becomes Crew and Available.</summary>
            PromoteFree,
            /// <summary>Unowned and Available: becomes Crew, status kept.</summary>
            PromoteKeepStatus
        }

        /// <summary>
        /// The reached-rescue decision for one kerbal. <paramref name="aboardAnyVessel"/> is
        /// read only for an Assigned Unowned kerbal. An Assigned kerbal aboard no vessel is
        /// freed the way stock's <c>KerbalRoster.ValidateAssignments</c> frees an Assigned
        /// crew member no protoVessel carries at every game load (decompiled KSP 1.12.5). Pure.
        /// </summary>
        internal static RescuePromotion DecideRescuePromotion(
            ProtoCrewMember.KerbalType? type, ProtoCrewMember.RosterStatus? status, Func<bool> aboardAnyVessel)
        {
            if (!type.HasValue)
                return RescuePromotion.CreateMissing;
            if (type.Value != ProtoCrewMember.KerbalType.Unowned)
                return RescuePromotion.NotUnowned;
            if (status == ProtoCrewMember.RosterStatus.Dead || status == ProtoCrewMember.RosterStatus.Missing)
                return RescuePromotion.NotAlive;
            if (status == ProtoCrewMember.RosterStatus.Assigned)
            {
                bool aboard = aboardAnyVessel == null || aboardAnyVessel();
                return aboard ? RescuePromotion.PromoteAboard : RescuePromotion.PromoteFree;
            }
            return RescuePromotion.PromoteKeepStatus;
        }

        /// <summary>
        /// Makes the rescues whose rescue flight the clock has seen end (todo
        /// REWOUND-RESCUE-KERBAL-NEVER-JOINS-ROSTER,
        /// <see cref="LedgerOrchestrator.ResolveCommittedRescuesToMake"/>): a load back in time
        /// put the rescued kerbal back among stock's Unowned contract kerbals (or before his
        /// offer, off the roster), and nothing else rescues him again. Turns him into Crew the
        /// way stock's <c>RecoverAsset.OnParameterStateChange</c> does (decompiled:
        /// <c>type = Crew</c>), with the crew events suppressed: the ledger row is the record.
        /// Where the flight left him decides his status: aboard its end-spawned vessel he stays
        /// Assigned there; aboard no vessel (a recovered rescue) he is Available; missing from
        /// the roster he is created Available with the recorded trait
        /// (<paramref name="create"/>: name, trait). Idempotent by state: every later pass names
        /// him again and finds him Crew. <paramref name="promote"/> takes the name and whether
        /// to make him Available. Returns the number promoted or created.
        /// </summary>
        internal static int PromoteReachedCommittedRescues(
            IList<RescueToMake> rescues,
            Func<string, ProtoCrewMember.KerbalType?> readType,
            Func<string, ProtoCrewMember.RosterStatus?> readStatus,
            Func<string, bool> isAboardAnyVessel,
            Func<string, bool, bool> promote,
            Func<string, string, bool> create)
        {
            if (rescues == null || rescues.Count == 0 || readType == null
                || readStatus == null || promote == null)
                return 0;
            int promoted = 0, freed = 0, created = 0, notUnowned = 0, notAlive = 0, failed = 0;
            for (int i = 0; i < rescues.Count; i++)
            {
                string name = rescues[i].Name;
                string trait = rescues[i].Trait;
                if (string.IsNullOrEmpty(name)) continue;
                ProtoCrewMember.KerbalType? type = readType(name);
                ProtoCrewMember.RosterStatus? status = readStatus(name);
                RescuePromotion decision = DecideRescuePromotion(type, status,
                    () => isAboardAnyVessel == null || isAboardAnyVessel(name));
                // Every past rescue is named on every pass, so the settled answers are
                // rate-limited per kerbal.
                switch (decision)
                {
                    case RescuePromotion.NotUnowned:
                        notUnowned++;
                        ParsekLog.VerboseRateLimited(Tag, "rescue-not-unowned|" + name,
                            $"Committed rescue reached: '{name}' already type={type.Value}; nothing to do");
                        continue;
                    case RescuePromotion.NotAlive:
                        notAlive++;
                        ParsekLog.InfoRateLimited(Tag, "rescue-not-alive|" + name + "|" + status,
                            $"Committed rescue reached but '{name}' is Unowned and {status.Value} in this world; " +
                            "left alone (a promotion would hand stock a kerbal to respawn)");
                        continue;
                    case RescuePromotion.CreateMissing:
                        if (create != null && create(name, trait))
                        {
                            created++;
                            ParsekLog.Info(Tag,
                                $"Committed rescue applied: '{name}' created as Crew (trait={trait ?? "(random)"}, " +
                                "Available) as the clock reached the end of the flight that rescued him " +
                                "(the loaded save predates his contract offer; no stock event: the ledger row is the record)");
                        }
                        else
                        {
                            failed++;
                            ParsekLog.Warn(Tag,
                                $"Committed rescue reached but '{name}' is not on the roster and creating him failed");
                        }
                        continue;
                }
                bool makeAvailable = decision == RescuePromotion.PromoteFree;
                if (promote(name, makeAvailable))
                {
                    promoted++;
                    if (makeAvailable) freed++;
                    string where = decision == RescuePromotion.PromoteAboard
                        ? "aboard a vessel: stays Assigned there"
                        : makeAvailable
                            ? "aboard no vessel: Assigned -> Available, as stock's ValidateAssignments does at load"
                            : $"status {(status.HasValue ? status.Value.ToString() : "(unknown)")} kept";
                    ParsekLog.Info(Tag,
                        $"Committed rescue applied: '{name}' Unowned -> Crew as the clock reached the end of " +
                        $"the flight that rescued him ({where}; no stock rescue event: the ledger row is the record)");
                }
                else
                {
                    failed++;
                    ParsekLog.Warn(Tag, $"Committed rescue reached but promoting '{name}' failed");
                }
            }
            string summary =
                $"PromoteReachedCommittedRescues: rows={rescues.Count.ToString(CultureInfo.InvariantCulture)} " +
                $"promoted={promoted.ToString(CultureInfo.InvariantCulture)} " +
                $"freed={freed.ToString(CultureInfo.InvariantCulture)} " +
                $"created={created.ToString(CultureInfo.InvariantCulture)} " +
                $"notUnowned={notUnowned.ToString(CultureInfo.InvariantCulture)} " +
                $"notAlive={notAlive.ToString(CultureInfo.InvariantCulture)} " +
                $"failed={failed.ToString(CultureInfo.InvariantCulture)}";
            // A pass that changed nothing (every named kerbal already crew) is the standing
            // state of every later recalc: Verbose, rate-limited.
            if (promoted > 0 || created > 0 || failed > 0)
                ParsekLog.Info(Tag, summary);
            else
                ParsekLog.VerboseRateLimited(Tag, "rescue-pass-settled", summary);
            return promoted + created;
        }

        /// <summary>Live wrapper over the pure rescue core, on the game's roster, with the
        /// crew events suppressed (the type change fires <c>onKerbalTypeChange</c>, which
        /// would book a second KerbalRescued). <paramref name="readCrewAboard"/> reads the
        /// names aboard every saved and live vessel; it runs at most once per call and only
        /// when an Assigned Unowned kerbal needs it.</summary>
        internal static int PromoteReachedCommittedRescues(
            KerbalRoster roster, IList<RescueToMake> rescues, Func<HashSet<string>> readCrewAboard)
        {
            if (roster == null)
            {
                ParsekLog.Verbose(Tag, "PromoteReachedCommittedRescues: no roster - skipping");
                return 0;
            }
            Func<string, ProtoCrewMember> find = name =>
            {
                try { return roster[name]; }
                catch { return null; }
            };
            HashSet<string> aboard = null;
            using (SuppressionGuard.Crew())
            {
                return PromoteReachedCommittedRescues(
                    rescues,
                    name =>
                    {
                        ProtoCrewMember pcm = find(name);
                        return pcm != null ? pcm.type : (ProtoCrewMember.KerbalType?)null;
                    },
                    name =>
                    {
                        ProtoCrewMember pcm = find(name);
                        return pcm != null ? pcm.rosterStatus : (ProtoCrewMember.RosterStatus?)null;
                    },
                    name =>
                    {
                        // No reader, or one that failed: read him as aboard, so he is never
                        // freed while a vessel may still carry him.
                        if (aboard == null)
                        {
                            try { aboard = readCrewAboard != null ? readCrewAboard() : null; }
                            catch (Exception ex)
                            {
                                ParsekLog.Warn(Tag,
                                    $"PromoteReachedCommittedRescues: vessel crew read threw ({ex.GetType().Name}); " +
                                    "treating every kerbal as aboard");
                                aboard = null;
                            }
                            if (aboard == null) return true;
                        }
                        return aboard.Contains(name);
                    },
                    (name, makeAvailable) =>
                    {
                        ProtoCrewMember pcm = find(name);
                        if (pcm == null) return false;
                        pcm.type = ProtoCrewMember.KerbalType.Crew;
                        if (makeAvailable)
                            pcm.rosterStatus = ProtoCrewMember.RosterStatus.Available;
                        return pcm.type == ProtoCrewMember.KerbalType.Crew;
                    },
                    (name, trait) =>
                    {
                        // As the spawn path creates a missing crew member
                        // (VesselSpawner.EnsureCrewExistInRoster), with the recorded trait.
                        ProtoCrewMember pcm = roster.GetNewKerbal(ProtoCrewMember.KerbalType.Crew);
                        if (pcm == null) return false;
                        pcm.ChangeName(name);
                        if (!string.IsNullOrEmpty(trait) && !IsTouristRole(trait))
                            KerbalRoster.SetExperienceTrait(pcm, trait);
                        pcm.rosterStatus = ProtoCrewMember.RosterStatus.Available;
                        return pcm.type == ProtoCrewMember.KerbalType.Crew;
                    });
            }
        }

        /// <summary>
        /// Makes the dismissals the clock reached (design section 9.12.1,
        /// <see cref="LedgerOrchestrator.ResolveCommittedDismissalsToMake"/>): a load back in
        /// time put each kerbal back on the crew list, and nothing else dismisses him when the
        /// clock reaches his row. Turns an Available Crew kerbal into an Applicant the way
        /// stock <c>KerbalRoster.SackAvailable</c> does minus its <c>OnCrewmemberSacked</c>
        /// (decompiled: <c>type = Applicant</c>, then fire): the ledger row is the record, and
        /// a second event would book a second row. A kerbal already not Crew is left alone
        /// (idempotent: every later pass names him again). A Crew kerbal who is not Available
        /// (on a flight, or lost) is left alone with a Warn and tried again next pass, and so is
        /// a stand-in whose dismissal waits (<see cref="MustDismissalWait"/>, asked only about a
        /// kerbal still on the crew list). Returns the number dismissed.
        /// </summary>
        internal static int ApplyReachedCommittedDismissals(
            IList<string> kerbalNames,
            Func<string, ProtoCrewMember.KerbalType?> readType,
            Func<string, ProtoCrewMember.RosterStatus?> readStatus,
            Func<string, bool> demote,
            Func<string, bool> mustWait = null)
        {
            if (kerbalNames == null || kerbalNames.Count == 0 || readType == null
                || readStatus == null || demote == null)
                return 0;
            int waiting = 0;
            int dismissed = 0, notCrew = 0, missing = 0, notAvailable = 0, failed = 0;
            for (int i = 0; i < kerbalNames.Count; i++)
            {
                string name = kerbalNames[i];
                if (string.IsNullOrEmpty(name)) continue;
                ProtoCrewMember.KerbalType? type = readType(name);
                // Every past dismissal is named on every pass, so the settled answers are
                // rate-limited per kerbal.
                if (!type.HasValue)
                {
                    missing++;
                    ParsekLog.VerboseRateLimited(Tag, "dismissal-missing|" + name,
                        $"Committed dismissal reached but '{name}' is not on the roster; nothing to dismiss");
                    continue;
                }
                if (type.Value != ProtoCrewMember.KerbalType.Crew)
                {
                    notCrew++;
                    ParsekLog.VerboseRateLimited(Tag, "dismissal-not-crew|" + name,
                        $"Committed dismissal reached: '{name}' already type={type.Value}; nothing to do");
                    continue;
                }
                if (mustWait != null && mustWait(name))
                {
                    waiting++;
                    ParsekLog.VerboseRateLimited(Tag, "dismissal-waits|" + name,
                        $"Committed dismissal reached but '{name}' still stands in or is aboard a ship; he leaves after it");
                    continue;
                }
                ProtoCrewMember.RosterStatus? status = readStatus(name);
                if (status != ProtoCrewMember.RosterStatus.Available)
                {
                    notAvailable++;
                    ParsekLog.WarnRateLimited(Tag, "dismissal-not-available|" + name + "|" + status,
                        $"Committed dismissal reached but '{name}' is {(status.HasValue ? status.Value.ToString() : "(unknown)")}, " +
                        "not Available; left on the crew list, retried next pass");
                    continue;
                }
                if (demote(name))
                {
                    dismissed++;
                    ParsekLog.Info(Tag,
                        $"Committed dismissal applied: '{name}' Crew -> Applicant as the clock reached its row " +
                        "(no stock sack event: the ledger row is the record)");
                }
                else
                {
                    failed++;
                    ParsekLog.Warn(Tag, $"Committed dismissal reached but dismissing '{name}' failed");
                }
            }
            string summary =
                $"ApplyReachedCommittedDismissals: rows={kerbalNames.Count.ToString(CultureInfo.InvariantCulture)} " +
                $"dismissed={dismissed.ToString(CultureInfo.InvariantCulture)} " +
                $"notCrew={notCrew.ToString(CultureInfo.InvariantCulture)} " +
                $"notAvailable={notAvailable.ToString(CultureInfo.InvariantCulture)} " +
                $"missing={missing.ToString(CultureInfo.InvariantCulture)} " +
                $"failed={failed.ToString(CultureInfo.InvariantCulture)}" +
                (waiting > 0 ? " waiting=" + waiting.ToString(CultureInfo.InvariantCulture) : "");
            // A pass that changed nothing (every named kerbal already dismissed) is the
            // standing state of every later recalc: Verbose, rate-limited.
            if (dismissed > 0 || notAvailable > 0 || failed > 0)
                ParsekLog.Info(Tag, summary);
            else
                ParsekLog.VerboseRateLimited(Tag, "dismissal-pass-settled", summary);
            return dismissed;
        }

        /// <summary>Live wrapper over the pure dismissal core, on the game's roster, with
        /// the crew events suppressed (the type change fires <c>onKerbalTypeChange</c>).</summary>
        internal static int ApplyReachedCommittedDismissals(
            KerbalRoster roster, IList<string> kerbalNames, Func<string, bool> mustWait)
        {
            if (roster == null)
            {
                ParsekLog.Verbose(Tag, "ApplyReachedCommittedDismissals: no roster - skipping");
                return 0;
            }
            Func<string, ProtoCrewMember> find = name =>
            {
                try { return roster[name]; }
                catch { return null; }
            };
            using (SuppressionGuard.Crew())
            {
                return ApplyReachedCommittedDismissals(
                    kerbalNames,
                    name =>
                    {
                        ProtoCrewMember pcm = find(name);
                        return pcm != null ? pcm.type : (ProtoCrewMember.KerbalType?)null;
                    },
                    name =>
                    {
                        ProtoCrewMember pcm = find(name);
                        return pcm != null ? pcm.rosterStatus : (ProtoCrewMember.RosterStatus?)null;
                    },
                    name =>
                    {
                        ProtoCrewMember pcm = find(name);
                        if (pcm == null) return false;
                        pcm.type = ProtoCrewMember.KerbalType.Applicant;
                        return pcm.type == ProtoCrewMember.KerbalType.Applicant;
                    },
                    mustWait);
            }
        }

        /// <summary>
        /// Apply derived kerbal state to the KSP roster. Creates stand-ins,
        /// removes unused displaced stand-ins, and populates the crewReplacements
        /// dict for SwapReservedCrewInFlight.
        ///
        /// Reserved kerbals are left at their natural rosterStatus (typically
        /// Available). The VAB/SPH crew assignment dialog lists them greyed and refuses
        /// every seat placement (StockUiCrewDialogDecoration). KerbalDismissalPatch
        /// prevents dismissal.
        ///
        /// Crew death respawn (owner ruling S8): a recorded death holds its kerbal until
        /// death UT + the respawn timer stamped at the death when stock respawn was on
        /// then (stock: Dead -> Missing -> Available at that instant), and forever when it
        /// was off or no policy was stamped. No rosterStatus is written either way: after
        /// the respawn the hold is released and the kerbal is whatever stock left him
        /// (Available after stock's own respawn, or Available all along when a rewind put
        /// the death in the future). While a hold is in force the crew dialog refuses him.
        ///
        /// Must be called AFTER PostWalk().
        /// Wraps all mutations in SuppressCrewEvents.
        /// </summary>
        internal void ApplyToRoster(KerbalRoster roster)
        {
            if (roster == null)
            {
                ParsekLog.Verbose(Tag, "ApplyToRoster: no roster — skipping");
                return;
            }

            ApplyToRoster(new KerbalRosterFacade(roster));
        }

        internal void ApplyToRoster(IKerbalRosterFacade roster)
        {
            if (roster == null)
            {
                ParsekLog.Verbose(Tag, "ApplyToRoster: no roster facade — skipping");
                return;
            }

            using (SuppressionGuard.Crew())
            {
                int standInsCreated = 0, standInsRecreated = 0;
                int deletedUnused = 0, retiredDisplaced = 0, retiredGone = 0, retainedLive = 0;
                ApplyTombstonedRosterCleanup(roster);

                // Step 1: Create missing stand-ins
                int skippedRescuedOriginal = 0;
                int guardDeclinedLiveButNoMarker = 0;
                int guardDeclinedMarkerButNotLive = 0;
                int guardDeclinedMarkerStalePid = 0;
                int guardRetiredForNewReservation = 0;
                foreach (var kvp in slots)
                {
                    var slot = kvp.Value;
                    for (int i = 0; i < slot.Chain.Count; i++)
                    {
                        if (!ShouldEnsureChainEntryInRoster(slot, i))
                            continue;

                        // Rescue-completion guard (#615): the post-spawn rescue
                        // path (#608/#609) restores the reserved+Missing original
                        // kerbal to Available and lets the snapshot place them
                        // back into the spawned vessel. The recording still
                        // contributes its KerbalAssignment action to ELS, so the
                        // reservation is rebuilt on every recalc walk and the
                        // historical chain entry survives across walks. Without
                        // this guard, the recreate path below would re-spawn the
                        // stand-in that the spawn's UnreserveCrewInSnapshot just
                        // removed — observable as the "Recreated stand-in"
                        // info log firing once per recalc walk for kerbals the
                        // player can already see in their pod.
                        //
                        // P1 review (fourth pass): the predicate is now
                        // PID-SCOPED. The rescue-placed marker is keyed by
                        // (kerbalName -> rescued vessel persistentId), and the
                        // guard only fires when the kerbal is currently on
                        // the SAME vessel where the rescue placed them.
                        // Earlier rounds combined a name-only marker with a
                        // generic IsKerbalOnLiveVessel check; that regressed
                        // when a stale marker from a long-past rescue
                        // suppressed a later UNRELATED reservation for the
                        // same kerbal who happened to be on the active player
                        // vessel — SwapReservedCrewInFlight then had no
                        // stand-in to swap. Pid scoping ensures: a stale
                        // marker pointing at a destroyed / unrelated pid
                        // produces IsKerbalOnVesselWithPid=false; the guard
                        // declines; the legitimate-recreate path runs.
                        //
                        // The "person being replaced at depth i" is the slot
                        // owner at depth 0 and the prior chain entry at
                        // deeper levels.
                        string replacedName = i == 0 ? slot.OwnerName : slot.Chain[i - 1];
                        // RESCUE-PLACED-MARKER-NEVER-RETIRES: a row from a recording that
                        // started after the rescue is a flight flown after it, a new
                        // reservation the rescue did not complete. Retire the marker so this
                        // and every later walk give that reservation its stand-in. Re-deriving
                        // the rescue's own reservation reads the same pre-rescue rows and
                        // leaves the marker in place.
                        KerbalReservation replacedReservation;
                        if (!string.IsNullOrEmpty(replacedName)
                            && reservations.TryGetValue(replacedName, out replacedReservation)
                            && CrewReservationManager.TryRetireRescuePlacedForNewReservation(
                                replacedName, replacedReservation.LatestRowStartUT))
                            guardRetiredForNewReservation++;
                        ulong rescuedVesselPid = 0UL;
                        bool isRescuePlaced = !string.IsNullOrEmpty(replacedName)
                            && CrewReservationManager.TryGetRescuePlacedVessel(
                                replacedName, out rescuedVesselPid);
                        bool isOnRescuedVessel = isRescuePlaced
                            && roster.IsKerbalOnVesselWithPid(replacedName, rescuedVesselPid);
                        // Diagnostic only — surfaces the legacy "live somewhere"
                        // signal in declined-branch logs so KSP.log can show
                        // the kerbal moved to a different live vessel vs.
                        // the rescued vessel being gone entirely.
                        bool isOnAnyLiveVessel = !string.IsNullOrEmpty(replacedName)
                            && roster.IsKerbalOnLiveVessel(replacedName);
                        if (isRescuePlaced && isOnRescuedVessel)
                        {
                            string standInLabel = slot.Chain[i] ?? "<pending>";
                            ParsekLog.Verbose(Tag,
                                $"Rescue-completion guard: kerbal '{replacedName}' already placed on " +
                                $"rescued vessel pid={rescuedVesselPid} via rescue path " +
                                $"(rescuePlacedPid={rescuedVesselPid}, onRescuedVessel=true) " +
                                $"— skipping stand-in '{standInLabel}' " +
                                $"for slot '{slot.OwnerName}' depth {i} " +
                                "(marker persistent — not consumed on fire; pid-scoped)");
                            skippedRescuedOriginal++;
                            // P1 review (third pass): the marker is NOT
                            // consumed here. The reservation slot is rebuilt
                            // on every recalc walk while the historical chain
                            // entry survives in slot.Chain, so the guard must
                            // fire on EVERY subsequent ApplyToRoster pass for
                            // the lifetime of the rescue. The marker is
                            // saved with the crew replacements, replaced by
                            // the save's own set on load (LoadCrewReplacements),
                            // and cleared by RestoreReplacements /
                            // ResetReplacementsForTesting at rewind / reset
                            // boundaries.
                            //
                            // P1 review (fourth pass): the marker is now
                            // pid-scoped, so a stale-true name marker that
                            // points at a destroyed / unrelated pid no longer
                            // suppresses unrelated reservations — the
                            // pid-scoped IsKerbalOnVesselWithPid check above
                            // returns false for those cases.
                            continue;
                        }
                        if (!isRescuePlaced && isOnAnyLiveVessel)
                        {
                            // P1 review case: legitimate fresh reservation
                            // where the player has the original on the active
                            // vessel without ever passing through the rescue
                            // path. Stand-in must still be generated /
                            // recreated so SwapReservedCrewInFlight has a
                            // mapping to swap with. Log the decision so
                            // KSP.log shows the guard considered + declined.
                            ParsekLog.Verbose(Tag,
                                $"Rescue-completion guard declined: kerbal '{replacedName}' on a live " +
                                $"vessel but no rescue marker — proceeding with stand-in for slot " +
                                $"'{slot.OwnerName}' depth {i} (legitimate fresh reservation)");
                            guardDeclinedLiveButNoMarker++;
                        }
                        else if (isRescuePlaced && !isOnAnyLiveVessel)
                        {
                            // Marker present but the kerbal is on no live
                            // vessel at all (e.g. destroyed after rescue).
                            // The stand-in is genuinely needed; log the
                            // decision so a stale marker is visible in
                            // KSP.log.
                            guardDeclinedMarkerButNotLive++;
                        }
                        else if (isRescuePlaced && isOnAnyLiveVessel && !isOnRescuedVessel)
                        {
                            // P1 review (fourth pass): marker present and
                            // the kerbal IS on a live vessel — but NOT the
                            // one where the rescue placed them. The marker
                            // is stale relative to this reservation: either
                            // the player switched the kerbal to a different
                            // vessel, or this is a fresh unrelated
                            // reservation for the same kerbal whose old
                            // rescue marker never got cleared. The guard
                            // declines; the legitimate-recreate path runs;
                            // KSP.log surfaces the divergence between the
                            // marker pid and the kerbal's current vessel.
                            ParsekLog.Info(Tag,
                                $"Stand-in recreate: rescue marker stale (kerbal '{replacedName}' " +
                                $"moved off rescued vessel pid={rescuedVesselPid}) — " +
                                $"proceeding with stand-in for slot '{slot.OwnerName}' depth {i} " +
                                "(P1 review fourth pass: pid-scoped guard declines on stale marker)");
                            guardDeclinedMarkerStalePid++;
                        }

                        if (slot.Chain[i] != null)
                        {
                            // Verify stand-in still exists in roster
                            ProtoCrewMember.RosterStatus existingStatus;
                            if (!roster.TryGetStatus(slot.Chain[i], out existingStatus))
                            {
                                // Stand-in was removed (e.g., KSP cleanup) — recreate.
                                // Verbose preamble pins the legitimate-recreation
                                // path so KSP.log shows the rescue guard above
                                // declined and this fall-through path fired instead.
                                ParsekLog.Verbose(Tag,
                                    $"Stand-in recreate: '{slot.Chain[i]}' missing from roster, " +
                                    $"replaced='{replacedName}' rescuePlaced={isRescuePlaced} " +
                                    $"onLiveVessel={isOnAnyLiveVessel} onRescuedVessel={isOnRescuedVessel} " +
                                    $"rescuedVesselPid={rescuedVesselPid} " +
                                    $"— proceeding to recreate for slot '{slot.OwnerName}' depth {i}");
                                if (!roster.TryRecreateStandIn(slot.Chain[i], slot.OwnerTrait))
                                    ParsekLog.Warn(Tag,
                                        $"Failed to recreate stand-in '{slot.Chain[i]}'");
                                else
                                {
                                    standInsRecreated++;
                                    ParsekLog.Info(Tag,
                                        $"Recreated stand-in '{slot.Chain[i]}' ({slot.OwnerTrait}) " +
                                        $"for slot '{slot.OwnerName}' depth {i}");
                                }
                            }
                            continue;
                        }

                        // Null entry = pending generation (new depth from PostWalk)
                        string generatedName;
                        if (roster.TryCreateGeneratedStandIn(slot.OwnerTrait, out generatedName))
                        {
                            slot.Chain[i] = generatedName;
                            standInsCreated++;
                            ParsekLog.Info(Tag,
                                $"Stand-in generated: '{generatedName}' ({slot.OwnerTrait}) " +
                                $"for slot '{slot.OwnerName}' depth {i}");
                        }
                        else
                        {
                            ParsekLog.Warn(Tag,
                                $"Failed to generate stand-in for slot '{slot.OwnerName}' depth {i}");
                        }
                    }
                }

                if (skippedRescuedOriginal > 0
                    || guardDeclinedLiveButNoMarker > 0
                    || guardDeclinedMarkerButNotLive > 0
                    || guardDeclinedMarkerStalePid > 0
                    || guardRetiredForNewReservation > 0)
                {
                    // P1 review (third pass): aggregate outcome of the
                    // rescue-completion guard for this walk so KSP.log shows
                    // fired vs. declined counts at a glance. The marker is
                    // PERSISTENT across walks (not consumed when the guard
                    // fires) — the slot is rebuilt every recalc pass while
                    // the historical chain entry survives, so the guard must
                    // observe the same marker on every subsequent walk for
                    // the lifetime of the rescue. Bulk lifecycle paths wipe
                    // the marker set on session boundaries.
                    //
                    // P1 review (fourth pass): the marker is pid-scoped, so
                    // a fourth bucket appears: declinedMarkerStalePid counts
                    // walks where the kerbal has a marker but is currently
                    // on a DIFFERENT live vessel — the legitimate-recreate
                    // path runs (the rescue marker is stale for this
                    // reservation).
                    ParsekLog.Info(Tag,
                        $"Rescue-completion guard summary: fired={skippedRescuedOriginal} " +
                        "(marker persistent — preserved across walks; pid-scoped) " +
                        $"declinedLiveButNoMarker={guardDeclinedLiveButNoMarker} " +
                        $"declinedMarkerButNotLive={guardDeclinedMarkerButNotLive} " +
                        $"declinedMarkerStalePid={guardDeclinedMarkerStalePid} " +
                        $"retiredForNewReservation={guardRetiredForNewReservation}");
                }
                if (skippedRescuedOriginal > 0)
                    ParsekLog.Info(Tag,
                        $"Rescue-completion guard fired: skipped {skippedRescuedOriginal} stand-in " +
                        "create/recreate(s) because the replaced kerbal is already on a live vessel");

                // Step 2: Remove unused displaced stand-ins from roster
                foreach (var kvp in slots)
                {
                    var slot = kvp.Value;

                    // Delete unused displaced stand-ins, but keep chain metadata so
                    // later rewinds/recalculations can deterministically reuse names
                    // and derive retirement from the remaining timeline.
                    for (int i = slot.Chain.Count - 1; i >= 0; i--)
                    {
                        string standIn = slot.Chain[i];
                        // One who left the chain is an applicant or the player's own kerbal.
                        if (standIn == null || HasLeftChain(standIn)) continue;

                        bool isReserved = IsReservedNow(standIn);
                        if (!IsDisplacedChainEntry(slot, i) || isReserved)
                            continue;

                        ProtoCrewMember.RosterStatus rosterStatus;
                        bool usedInRecording = IsKerbalInAnyRecording(standIn);
                        if (usedInRecording && !roster.TryGetStatus(standIn, out rosterStatus))
                        {
                            retiredGone++;
                            ParsekLog.VerboseRateLimited(Tag, "retired-gone|" + standIn,
                                $"Stand-in '{standIn}' displaced, flew in a recording, not on the roster: stays gone");
                        }
                        else if (usedInRecording)
                        {
                            // Retired — keep in roster (filtered from crew dialog)
                            retiredDisplaced++;
                            KerbalLoadRepairDiagnostics.RecordRetiredStandInKept(standIn);
                            ParsekLog.Info(Tag,
                                $"Stand-in '{standIn}' displaced -> retired (used in recording)");
                        }
                        else if (roster.IsKerbalOnLiveVessel(standIn))
                        {
                            // #625 — the stand-in was just seated on a freshly-loaded vessel
                            // by CrewAutoAssignPatch + ProtoVessel.Load, but no recording
                            // committed it yet (StartRecording runs after this OnLoad sweep).
                            // Without this branch the next step would TryRemove the stand-in
                            // from the roster, which orphans the seat names in the live
                            // ProtoVessel and the recording captures 0 crew.
                            retainedLive++;
                            ParsekLog.Info(Tag,
                                $"Stand-in '{standIn}' displaced -> retained (on live vessel)");
                        }
                        else
                        {
                            // Unused — remove from roster entirely
                            if (roster.TryGetStatus(standIn, out rosterStatus)
                                && rosterStatus == ProtoCrewMember.RosterStatus.Available
                                && roster.TryRemove(standIn))
                            {
                                deletedUnused++;
                                KerbalLoadRepairDiagnostics.RecordUnusedStandInDeleted(standIn);
                                ParsekLog.Info(Tag,
                                    $"Stand-in '{standIn}' displaced -> deleted (unused)");
                            }
                        }
                    }
                }

                // Step 3: Populate crewReplacements bridge (no rosterStatus changes —
                // the crew dialog's refusal handles assignment)
                CrewReservationManager.ClearReplacementsInternal();

                int reservedNow = 0;
                foreach (var kvp in reservations)
                {
                    // Bridge to SwapReservedCrewInFlight: map reserved -> active occupant.
                    // Only holds in force NOW: a returned owner must not be swapped out of
                    // the craft he boards.
                    if (!IsHoldInForce(kvp.Key, kvp.Value, walkClockUT))
                        continue;
                    reservedNow++;
                    string kerbalName = kvp.Key;
                    string occupant = GetActiveOccupant(kerbalName);
                    if (occupant != null)
                    {
                        CrewReservationManager.SetReplacement(kerbalName, occupant);
                    }
                }

                // Step 4 (P9a): MONOTONE career-log re-assert. Runs inside the same
                // SuppressionGuard.Crew() as everything else here.
                ReassertCareerLogEntries(roster);

                ParsekLog.Info(Tag,
                    $"ApplyToRoster complete: {slots.Count} slots, " +
                    $"{retiredKerbals.Count} retired, " +
                    $"{reservedNow} reserved, {reservations.Count - reservedNow} released, " +
                    $"{standInsCreated} created, {standInsRecreated} recreated, " +
                    $"{deletedUnused} deleted, {retiredDisplaced} displaced, " +
                    $"{retainedLive} retained-live"
                    + (retiredGone > 0 ? $", {retiredGone} retired but gone" : ""));
            }
        }

        /// <summary>
        /// Pure decision core for the P9a re-assert: the entries the ledger credits that the
        /// roster's career log does not already carry. Returns an empty list when there is
        /// nothing to add.
        ///
        /// <para>
        /// This is a SET DIFFERENCE in one direction only. It never reports an entry the
        /// roster has but the ledger does not - the quicksave load has already removed the XP
        /// of superseded flights, and removing more would take away XP the player still owns
        /// (a stand-in's career, a kerbal recovered before the rewind point, or anything a
        /// mod wrote). The re-assert exists solely to put back what a SURVIVING flight earned
        /// and the rewind erased.
        /// </para>
        /// </summary>
        internal static List<KerbalCareerLogEntry> ResolveMissingCareerEntries(
            KerbalCareerEntries ledgerEntries, IReadOnlyList<KerbalCareerLogEntry> rosterEntries)
        {
            var missing = new List<KerbalCareerLogEntry>();
            if (ledgerEntries == null || ledgerEntries.Count == 0)
                return missing;

            var present = new HashSet<KerbalCareerLogEntry>();
            var deathFlights = new HashSet<int>();
            if (rosterEntries != null)
            {
                for (int i = 0; i < rosterEntries.Count; i++)
                {
                    present.Add(rosterEntries[i]);
                    if (IsDeathEntryType(rosterEntries[i].Type))
                        deathFlights.Add(rosterEntries[i].Flight);
                }
            }

            var ordered = ledgerEntries.ToOrderedList();
            for (int i = 0; i < ordered.Count; i++)
            {
                if (present.Contains(ordered[i]))
                    continue;

                // Never append into a flight group the roster already ended with a Die
                // entry. Decompile-verified: KerbalRoster.ExperienceAddFlight RESETS the
                // whole XP accumulator when a group's LAST entry is Die, and
                // FlightLog.GetFlights groups by contiguous runs of the same flight number.
                // A rewind rolls the flight counter back, so a post-rewind death can archive
                // a Die-terminated group carrying the same number an erased flight used;
                // appending there would land AFTER the Die entry, un-terminate the group and
                // cancel the death reset, scoring the dead flight's deeds again.
                if (deathFlights.Contains(ordered[i].Flight))
                    continue;

                missing.Add(ordered[i]);
            }
            return missing;
        }

        /// <summary>What <see cref="IKerbalRosterFacade.AdvanceFlightCounters"/> did.</summary>
        internal enum FlightCounterAdvance
        {
            /// <summary>Both counters already at or above the target.</summary>
            Unchanged,
            /// <summary>At least one counter was raised.</summary>
            Advanced,
            /// <summary>
            /// The kerbal's open FLIGHT_LOG holds entries: raising its counter now would split
            /// that flight across two flight numbers, so neither counter moves until it archives.
            /// </summary>
            DeferredOpenFlight,
            /// <summary>The target is implausibly far ahead (a corrupt entry): nothing moved.</summary>
            Implausible,
            /// <summary>The kerbal or one of its logs is missing.</summary>
            Absent,
        }

        /// <summary>
        /// Upper bound on how far one re-assert may raise a counter. Stock flight numbers grow
        /// by one per recovery or death; a step count past this reads a corrupt entry, and
        /// AddFlight is the only way to raise a counter, one step per call.
        /// </summary>
        internal const int MaxFlightCounterAdvanceSteps = 100000;

        /// <summary>
        /// Pure: the flight number the career log's counters must reach so they exceed every
        /// entry's flight number, i.e. the highest entry flight + 1 (0 for an empty log).
        ///
        /// <para>
        /// Decompile-verified stock invariant (KSP 1.12.5): an entry is stamped with the
        /// FLIGHT_LOG counter when it is logged (<c>FlightLog.AddEntry(type, target)</c>,
        /// <c>AddEntryUnique</c>), <c>ProtoCrewMember.ArchiveFlightLog</c> copies the entries
        /// into the career log with their numbers and then calls <c>AddFlight()</c> on BOTH
        /// logs, and its only callers (<c>VesselRecovery.recoverVesselCrew</c>, which first
        /// logs <c>Recover</c>; <c>ProtoCrewMember.Die</c>, which first logs <c>Die</c>;
        /// <c>ModuleExperienceManagement.FinalizeExperience</c>) run once per finished flight. So
        /// after any archive both counters are above every archived entry. Nothing in
        /// Assembly-CSharp reads the counter except <c>FlightLog.Save</c> and the stamping
        /// above: <c>KerbalRoster.CalculateExperience</c> groups by the ENTRIES' numbers.
        /// </para>
        /// </summary>
        internal static int ResolveNextFlightNumber(
            IReadOnlyList<KerbalCareerLogEntry> rosterEntries,
            IReadOnlyList<KerbalCareerLogEntry> appendedEntries)
        {
            int next = 0;
            if (rosterEntries != null)
            {
                for (int i = 0; i < rosterEntries.Count; i++)
                {
                    if (string.IsNullOrEmpty(rosterEntries[i].Type)) continue;
                    if (rosterEntries[i].Flight >= next) next = rosterEntries[i].Flight + 1;
                }
            }
            if (appendedEntries != null)
            {
                for (int i = 0; i < appendedEntries.Count; i++)
                {
                    if (string.IsNullOrEmpty(appendedEntries[i].Type)) continue;
                    if (appendedEntries[i].Flight >= next) next = appendedEntries[i].Flight + 1;
                }
            }
            return next;
        }

        /// <summary>
        /// Pure decision for <see cref="IKerbalRosterFacade.AdvanceFlightCounters"/>: how many
        /// <c>AddFlight()</c> steps each counter takes to reach <paramref name="nextFlight"/>.
        /// Never negative (a counter already past the target keeps its value: a kerbal can have
        /// finished flights no ledger row describes). When the FLIGHT_LOG counter must move
        /// while that log holds entries (a kerbal in flight), nothing moves: the open flight's
        /// later entries would get another number than its earlier ones, splitting one flight
        /// into two scoring groups when it archives, and moving only the career counter would
        /// break stock's lockstep of the two. The next recalc after the archive catches up.
        /// </summary>
        internal static FlightCounterAdvance DecideFlightCounterAdvance(
            int careerFlight, int flightLogFlight, int flightLogEntryCount, int nextFlight,
            out int careerSteps, out int flightLogSteps)
        {
            careerSteps = 0;
            flightLogSteps = 0;
            long careerGap = (long)nextFlight - careerFlight;
            long flightLogGap = (long)nextFlight - flightLogFlight;
            if (careerGap <= 0 && flightLogGap <= 0)
                return FlightCounterAdvance.Unchanged;
            if (flightLogGap > 0 && flightLogEntryCount > 0)
                return FlightCounterAdvance.DeferredOpenFlight;
            if (careerGap > MaxFlightCounterAdvanceSteps || flightLogGap > MaxFlightCounterAdvanceSteps)
                return FlightCounterAdvance.Implausible;

            careerSteps = careerGap > 0 ? (int)careerGap : 0;
            flightLogSteps = flightLogGap > 0 ? (int)flightLogGap : 0;
            return FlightCounterAdvance.Advanced;
        }

        /// <summary>
        /// Stock's <c>FlightLog.EntryType.Die</c>, matched by NAME because the ledger stores
        /// the entry type as the string stock serializes.
        /// </summary>
        private static bool IsDeathEntryType(string type)
        {
            return string.Equals(type, "Die", StringComparison.Ordinal);
        }

        /// <summary>
        /// Appends every ledger-credited career-log entry the roster is missing, per kerbal,
        /// and lets stock recompute the XP. Never removes.
        ///
        /// <para>
        /// A kerbal the ledger credits but the roster does not have is SKIPPED with a counter,
        /// not created: this facet re-asserts experience, and manufacturing a roster member
        /// from an XP row would be a different (and much larger) claim.
        /// </para>
        /// </summary>
        private void ReassertCareerLogEntries(IKerbalRosterFacade roster)
        {
            if (roster == null)
                return;
            if (careerEntriesByKerbal.Count == 0 && untaggedRecoveryFundsUTs.Count == 0)
                return;

            // THE deferral gate, and it is the whole correctness argument for an
            // IRREVERSIBLE write. Every other roster/pool mutation in this class is
            // re-derived idempotently from the current ELS on each recalc; appending a
            // career-log entry is the one thing that cannot be walked back (the facade has
            // no remove, deliberately). So the append is only safe when a row can never
            // leave the effective set AFTER being applied - and merge-time tombstoning is
            // exactly that. During a Re-Fly session the rewound origin branch's
            // KerbalExperience rows are STILL ELS-effective (ELS is ledger-minus-tombstones;
            // the session-suppressed subtree is a playback concept the recalc does not
            // consult), so the Step-5 post-load recalc would put the just-erased XP straight
            // back, and the merge that tombstones those rows minutes later could not undo it.
            // Deferring costs nothing: the merge and the discard both bump the tombstone
            // state version and recalc, and the re-assert then runs against a settled ELS.
            if (IsReFlySessionActive())
            {
                ParsekLog.Verbose(Tag,
                    $"Career-log re-assert: deferred - a Re-Fly session is active, so the " +
                    $"superseded branch's rows are still effective " +
                    $"(kerbals={careerEntriesByKerbal.Count})");
                return;
            }

            // Todo REPLAY-CAREER-LOG-FLIGHT-COUNTER-RESET, recover-only flights: proven from
            // the untagged ExperienceGained events and this walk's untagged recovery funds rows.
            RecoverOnlyScan recoverOnlyScan;
            var recoverOnlyByKerbal = CollectRecoverOnlyFlights(out recoverOnlyScan);
            var kerbalNames = new List<string>(careerEntriesByKerbal.Keys);
            foreach (var name in recoverOnlyByKerbal.Keys)
            {
                if (!careerEntriesByKerbal.ContainsKey(name))
                    kerbalNames.Add(name);
            }
            if (kerbalNames.Count == 0)
            {
                if (recoverOnlyScan.RecoverOnlyEvents > 0)
                {
                    ParsekLog.Verbose(Tag,
                        $"Career-log re-assert: no ledger entries and no proven recover-only flight " +
                        $"(recoverOnlyEvents={recoverOnlyScan.RecoverOnlyEvents} " +
                        $"recoverOnlyUnmatched={recoverOnlyScan.Unmatched})");
                }
                return;
            }

            int kerbalsPatched = 0;
            int entriesAppended = 0;
            int alreadyComplete = 0;
            int absentKerbals = 0;
            int countersAdvanced = 0;
            int countersDeferred = 0;
            int countersImplausible = 0;
            int recoverOnlyAppended = 0;
            int recoverOnlyFlightTaken = 0;
            for (int n = 0; n < kerbalNames.Count; n++)
            {
                string kerbalName = kerbalNames[n];
                KerbalCareerEntries ledgerEntries;
                careerEntriesByKerbal.TryGetValue(kerbalName, out ledgerEntries);
                var rosterEntries = roster.GetCareerLogEntries(kerbalName);
                if (rosterEntries == null)
                {
                    absentKerbals++;
                    continue;
                }

                var missing = ResolveMissingCareerEntries(ledgerEntries, rosterEntries);
                List<KerbalCareerLogEntry> recoverOnlyAppends = null;
                List<KerbalCareerLogEntry> recoverOnlyEntries;
                if (recoverOnlyByKerbal.TryGetValue(kerbalName, out recoverOnlyEntries))
                {
                    int taken;
                    recoverOnlyAppends = ResolveRecoverOnlyAppends(
                        recoverOnlyEntries, rosterEntries, ledgerEntries, out taken);
                    recoverOnlyFlightTaken += taken;
                    if (taken > 0)
                    {
                        ParsekLog.Verbose(Tag,
                            $"Career-log re-assert: '{kerbalName}' {taken} recover-only flight(s) " +
                            $"skipped - their flight number is already used by another flight");
                    }
                    missing.AddRange(recoverOnlyAppends);
                }

                if (missing.Count == 0)
                {
                    alreadyComplete++;
                }
                else
                {
                    int appended = roster.AppendCareerLogEntries(kerbalName, missing);
                    if (appended < 0)
                    {
                        absentKerbals++;
                        continue;
                    }
                    kerbalsPatched++;
                    entriesAppended += appended;
                    if (recoverOnlyAppends != null && recoverOnlyAppends.Count > 0)
                    {
                        recoverOnlyAppended += recoverOnlyAppends.Count;
                        ParsekLog.Verbose(Tag,
                            $"Career-log re-assert: '{kerbalName}' recover-only flights restored: " +
                            $"[{FormatFlightNumbers(recoverOnlyAppends)}]");
                    }
                }

                // Todo REPLAY-CAREER-LOG-FLIGHT-COUNTER-RESET: the append re-stores entries
                // with their own flight numbers, but the counters stay where the rewind
                // point's roster left them (0 after a career-start rewind), so the save showed
                // 0 flights and the next flight reused a replayed number. Runs on every pass,
                // not only when this pass appended, so a log an older build re-asserted heals.
                int nextFlight = ResolveNextFlightNumber(rosterEntries, missing);
                int careerBefore, flightLogBefore;
                var advance = roster.AdvanceFlightCounters(
                    kerbalName, nextFlight, out careerBefore, out flightLogBefore);
                switch (advance)
                {
                    case FlightCounterAdvance.Advanced:
                        countersAdvanced++;
                        ParsekLog.Verbose(Tag,
                            $"Career-log re-assert: '{kerbalName}' flight counters raised to " +
                            $"{nextFlight} (career was {careerBefore}, flightLog was {flightLogBefore})");
                        break;
                    case FlightCounterAdvance.DeferredOpenFlight:
                        countersDeferred++;
                        ParsekLog.Verbose(Tag,
                            $"Career-log re-assert: '{kerbalName}' flight counters left at " +
                            $"career={careerBefore} flightLog={flightLogBefore} (target {nextFlight}) - " +
                            $"the open flight log holds entries");
                        break;
                    case FlightCounterAdvance.Implausible:
                        countersImplausible++;
                        ParsekLog.Warn(Tag,
                            $"Career-log re-assert: '{kerbalName}' flight counter target {nextFlight} is " +
                            $"implausible (career={careerBefore} flightLog={flightLogBefore}) - left unchanged");
                        break;
                }
            }

            if (kerbalsPatched > 0 || absentKerbals > 0 || countersAdvanced > 0
                || countersDeferred > 0 || countersImplausible > 0)
            {
                ParsekLog.Info(Tag,
                    $"Career-log re-assert: kerbals={kerbalNames.Count} " +
                    $"patched={kerbalsPatched} entriesAppended={entriesAppended} " +
                    $"alreadyComplete={alreadyComplete} absent={absentKerbals} " +
                    $"countersAdvanced={countersAdvanced} countersDeferred={countersDeferred} " +
                    $"countersImplausible={countersImplausible} " +
                    $"recoverOnlyAppended={recoverOnlyAppended} " +
                    $"recoverOnlyFlightTaken={recoverOnlyFlightTaken} " +
                    $"recoverOnlyEvents={recoverOnlyScan.RecoverOnlyEvents} " +
                    $"recoverOnlyUnmatched={recoverOnlyScan.Unmatched}");
            }
            else
            {
                ParsekLog.Verbose(Tag,
                    $"Career-log re-assert: kerbals={kerbalNames.Count} " +
                    $"all already complete (recoverOnlyEvents={recoverOnlyScan.RecoverOnlyEvents} " +
                    $"recoverOnlyUnmatched={recoverOnlyScan.Unmatched} " +
                    $"recoverOnlyFlightTaken={recoverOnlyFlightTaken})");
            }
        }

        /// <summary>
        /// True while a Re-Fly session marker is live, i.e. while the fate of the rewound
        /// branch is undecided. Read through <see cref="ReFlySessionActiveOverrideForTesting"/>
        /// so the gate is drivable headlessly.
        /// </summary>
        internal static bool IsReFlySessionActive()
        {
            if (ReFlySessionActiveOverrideForTesting.HasValue)
                return ReFlySessionActiveOverrideForTesting.Value;

            var scenario = ParsekScenario.Instance;
            if (object.ReferenceEquals(null, scenario))
                return false;
            return scenario.ActiveReFlySessionMarker != null;
        }

        internal void QueueTombstonedRosterKerbal(string kerbalName)
        {
            if (string.IsNullOrEmpty(kerbalName))
                return;
            pendingTombstonedRosterKerbals.Add(kerbalName);
            ParsekLog.Verbose(Tag,
                $"Queued tombstoned roster kerbal cleanup for '{kerbalName}'");
        }

        internal void QueueTombstonedRosterKerbals(IEnumerable<GameAction> actions)
        {
            if (actions == null)
                return;

            int queued = 0;
            foreach (var action in actions)
            {
                string kerbalName;
                if (!TryGetRosterCreatedKerbalName(action, out kerbalName))
                    continue;
                int before = pendingTombstonedRosterKerbals.Count;
                QueueTombstonedRosterKerbal(kerbalName);
                if (pendingTombstonedRosterKerbals.Count != before)
                    queued++;
            }

            if (queued > 0)
            {
                ParsekLog.Info(Tag,
                    $"Queued {queued} tombstoned roster kerbal cleanup candidate(s)");
            }
        }

        internal static bool TryGetRosterCreatedKerbalName(GameAction action, out string kerbalName)
        {
            kerbalName = null;
            if (action == null)
                return false;

            switch (action.Type)
            {
                case GameActionType.KerbalHire:
                case GameActionType.KerbalRescue:
                case GameActionType.KerbalStandIn:
                    kerbalName = action.KerbalName;
                    return !string.IsNullOrEmpty(kerbalName);
                default:
                    return false;
            }
        }

        private void ApplyTombstonedRosterCleanup(IKerbalRosterFacade roster)
        {
            if (pendingTombstonedRosterKerbals.Count == 0)
                return;

            var pending = new List<string>(pendingTombstonedRosterKerbals);
            pendingTombstonedRosterKerbals.Clear();

            int removed = 0;
            int preserved = 0;
            int missing = 0;
            int skippedStatus = 0;
            int skippedLive = 0;
            int failedRemove = 0;
            int candidates = 0;
            int skippedEmpty = 0;

            for (int i = 0; i < pending.Count; i++)
            {
                string name = pending[i];
                if (string.IsNullOrEmpty(name))
                {
                    skippedEmpty++;
                    continue;
                }

                candidates++;

                // The RAW map on purpose, not IsReservedNow: this is a deletion guard, and
                // a kerbal a surviving committed flight names (even one whose hold has
                // ended) must never be removed from the roster.
                if (ledgerCreatedKerbals.Contains(name)
                    || reservations.ContainsKey(name)
                    || IsKerbalInAnyRecording(name))
                {
                    preserved++;
                    continue;
                }

                ProtoCrewMember.RosterStatus status;
                if (!roster.TryGetStatus(name, out status))
                {
                    missing++;
                    continue;
                }

                if (status != ProtoCrewMember.RosterStatus.Available)
                {
                    skippedStatus++;
                    continue;
                }

                if (roster.IsKerbalOnLiveVessel(name))
                {
                    skippedLive++;
                    continue;
                }

                if (roster.TryRemove(name))
                    removed++;
                else
                    failedRemove++;
            }

            ParsekLog.Info(Tag,
                $"Tombstoned roster cleanup: candidates={candidates} removed={removed} " +
                $"preserved={preserved} missing={missing} skippedStatus={skippedStatus} " +
                $"skippedLive={skippedLive} failedRemove={failedRemove} skippedEmpty={skippedEmpty}");
        }

        private static ProtoCrewMember FindInRoster(KerbalRoster roster, string name)
        {
            foreach (ProtoCrewMember pcm in roster.Crew)
            {
                if (pcm.name == name) return pcm;
            }
            return null;
        }
    }
}
