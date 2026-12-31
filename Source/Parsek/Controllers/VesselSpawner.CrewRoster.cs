using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace Parsek
{
    // Crew against the live roster: dead / reserved / duplicate crew in a spawn snapshot, the crew manifest, crew rescue and roster creation.
    public static partial class VesselSpawner
    {
        /// <summary>
        /// Walk PART nodes in a vessel snapshot ConfigNode and return
        /// a dictionary of crew traits (Pilot/Scientist/Engineer/Tourist) to counts.
        /// Uses traitResolver if provided; otherwise falls back to KerbalsModule.FindTraitForKerbal.
        /// Returns null if input is null, has no parts, or no crew found.
        /// </summary>
        internal static Dictionary<string, int> ExtractCrewManifest(
            ConfigNode vesselSnapshot, Func<string, string> traitResolver = null)
        {
            if (vesselSnapshot == null) return null;

            var parts = vesselSnapshot.GetNodes("PART");
            if (parts.Length == 0) return null;

            var manifest = new Dictionary<string, int>();
            int crewCount = 0;

            for (int i = 0; i < parts.Length; i++)
            {
                var crewValues = parts[i].GetValues("crew");
                for (int j = 0; j < crewValues.Length; j++)
                {
                    string name = crewValues[j];
                    if (string.IsNullOrEmpty(name)) continue;

                    string trait = traitResolver != null
                        ? traitResolver(name)
                        : KerbalsModule.FindTraitForKerbal(name);

                    if (manifest.ContainsKey(trait))
                        manifest[trait] = manifest[trait] + 1;
                    else
                        manifest[trait] = 1;

                    crewCount++;
                }
            }

            if (manifest.Count == 0) return null;

            ParsekLog.Verbose("Spawner",
                $"ExtractCrewManifest: {crewCount} crew across {manifest.Count} trait(s) from {parts.Length} part(s)");

            return manifest;
        }

        /// <summary>
        /// Builds a set of crew names from the given list that are spawn-blocking.
        /// Only StrictlyDead (RosterStatus.Dead) crew block spawn — Dead is
        /// permanent. Missing crew are NOT blocking, regardless of reservation:
        /// Missing is transient (stock resolves it at the kerbal's respawn timer:
        /// back to Available when Difficulty.MissingCrewsRespawn is on, Dead when it
        /// is off - decompiled ProtoCrewMember.CheckRespawnTimer), a recorded crew
        /// death reaches Missing only with respawn on and is held by its own
        /// death-respawn reservation (owner ruling S8), and the spawn pipeline
        /// rescues every Missing snapshot crew member to Available before
        /// <c>ProtoVessel.Load</c> (see
        /// <see cref="RescueReservedMissingCrewInSnapshot"/>). The reserved-only
        /// carve-out from #608/#609 was extended in #687 to cover unreserved
        /// Missing crew too: a plain Rewind that strips a previously-spawned
        /// Parsek vessel marks its kerbals Missing without setting up
        /// reservations, but the recording's end-of-playback spawn must still
        /// re-create the vessel with those (transiently Missing) kerbals.
        /// Runtime-only: accesses HighLogic.CurrentGame.CrewRoster.
        /// Returns an empty set if the roster is unavailable.
        /// </summary>
        private static HashSet<string> BuildDeadCrewSet(List<string> crewNames)
        {
            var deadSet = new HashSet<string>();
            var roster = HighLogic.CurrentGame?.CrewRoster;
            if (roster == null) return deadSet;
            for (int i = 0; i < crewNames.Count; i++)
            {
                string name = crewNames[i];
                if (IsCrewStrictlyDeadInRoster(name, roster))
                    deadSet.Add(name);
            }
            return deadSet;
        }

        /// <summary>
        /// Per-crew classification used by the dead-crew abandon log so the WARN
        /// can break down the snapshot crew list by reason instead of just
        /// listing names. (#608/#609)
        /// </summary>
        internal enum SpawnableClassification
        {
            Alive = 0,                    // Available / Assigned / Crew — does not block spawn
            ReservedMissingRescuable = 1, // Missing but reserved — rescued at spawn time, does not block (#608/#609)
            MissingNotReserved = 2,       // Missing, no reservation — rescued at spawn time, does not block (#687)
            StrictlyDead = 3,             // Dead — permanent, blocks spawn, never rescuable (#170)
        }

        /// <summary>
        /// Classify each snapshot crew name into the categories the abandon log
        /// reports. Pure decision: does not mutate state. (#608/#609)
        /// </summary>
        internal static List<KeyValuePair<string, SpawnableClassification>> ClassifySnapshotCrew(
            List<string> snapshotCrew)
        {
            var result = new List<KeyValuePair<string, SpawnableClassification>>(
                snapshotCrew != null ? snapshotCrew.Count : 0);
            if (snapshotCrew == null || snapshotCrew.Count == 0) return result;
            var roster = HighLogic.CurrentGame?.CrewRoster;
            var reserved = CrewReservationManager.CrewReplacements;
            for (int i = 0; i < snapshotCrew.Count; i++)
            {
                string name = snapshotCrew[i];
                SpawnableClassification cls;
                if (roster != null && IsCrewStrictlyDeadInRoster(name, roster))
                    cls = SpawnableClassification.StrictlyDead;
                else if (roster != null && IsCrewDeadInRoster(name, roster))
                    cls = reserved.ContainsKey(name)
                        ? SpawnableClassification.ReservedMissingRescuable
                        : SpawnableClassification.MissingNotReserved;
                else
                    cls = SpawnableClassification.Alive;
                result.Add(new KeyValuePair<string, SpawnableClassification>(name, cls));
            }
            return result;
        }

        /// <summary>
        /// Format the per-category summary used by both the abandon WARN and
        /// the carve-out Verbose log (#608/#609). Counts each category and lists the
        /// names with their classification.
        /// </summary>
        internal static string FormatSpawnableClassificationSummary(
            List<KeyValuePair<string, SpawnableClassification>> classified)
        {
            int alive = 0, reservedMissing = 0, missingNotReserved = 0, strictlyDead = 0;
            for (int i = 0; i < classified.Count; i++)
            {
                switch (classified[i].Value)
                {
                    case SpawnableClassification.Alive: alive++; break;
                    case SpawnableClassification.ReservedMissingRescuable: reservedMissing++; break;
                    case SpawnableClassification.MissingNotReserved: missingNotReserved++; break;
                    case SpawnableClassification.StrictlyDead: strictlyDead++; break;
                }
            }
            var sb = new System.Text.StringBuilder();
            sb.Append("total=").Append(classified.Count);
            sb.Append(" strictlyDead=").Append(strictlyDead);
            sb.Append(" missingNotReserved=").Append(missingNotReserved);
            sb.Append(" reservedMissing=").Append(reservedMissing);
            sb.Append(" alive=").Append(alive);
            sb.Append(" [");
            for (int i = 0; i < classified.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(classified[i].Key).Append(": ").Append(classified[i].Value);
            }
            sb.Append("]");
            return sb.ToString();
        }

        /// <summary>
        /// The chain-tip spawn's dead-crew guard (#170): reads the tip's spawn snapshot
        /// against the live roster with <see cref="ShouldBlockSpawnForDeadCrewInSnapshot"/>
        /// and settles the tip through <see cref="ApplyChainTipDeadCrewAbandon"/>. An EVA tip
        /// is exempt from the roster check, as on the end-of-recording path, but not from the
        /// gap-death refusal (<see cref="TryAbandonEvaSpawnForGapDeadKerbal"/>). Returns true
        /// when the tip was abandoned and the caller must spawn nothing.
        /// </summary>
        internal static bool TryAbandonChainTipForDeadCrew(
            Recording tipRecording,
            ConfigNode spawnSnapshot,
            string logContext)
        {
            if (tipRecording == null)
                return false;
            if (!string.IsNullOrEmpty(tipRecording.EvaCrewName))
                return TryAbandonEvaSpawnForGapDeadKerbal(tipRecording, logContext ?? "chain tip eva");
            if (spawnSnapshot == null)
                return false;
            if (!ShouldBlockSpawnForDeadCrewInSnapshot(spawnSnapshot, out List<string> snapshotCrew))
                return false;
            return ApplyChainTipDeadCrewAbandon(
                tipRecording,
                allCrewDead: true,
                FormatSpawnableClassificationSummary(ClassifySnapshotCrew(snapshotCrew)),
                logContext);
        }

        /// <summary>
        /// Settles a chain tip whose whole crew is dead exactly as the end-of-recording spawn
        /// settles its recording (VesselSpawned + SpawnAbandoned, abandon reason
        /// no-living-crew), so no empty crewed pod is spawned. No-op (false) when
        /// <paramref name="allCrewDead"/> is false or the tip is an EVA kerbal.
        /// </summary>
        internal static bool ApplyChainTipDeadCrewAbandon(
            Recording tipRecording,
            bool allCrewDead,
            string crewSummary,
            string logContext)
        {
            if (tipRecording == null || !allCrewDead)
                return false;
            if (!string.IsNullOrEmpty(tipRecording.EvaCrewName))
            {
                ParsekLog.Verbose("Spawner",
                    $"Chain tip dead-crew guard skipped ({logContext ?? "(none)"}) for EVA tip " +
                    $"rec={tipRecording.RecordingId ?? "(unknown)"}");
                return false;
            }

            tipRecording.VesselSpawned = true;
            tipRecording.SpawnAbandoned = true;
            SpawnWarpOutcomeWatch.NoteAbandonReason(
                tipRecording, SpawnWarpOutcomeWatch.ReasonNoLivingCrew);
            ParsekLog.Warn("Spawner",
                $"Spawn ABANDONED for chain tip ({logContext ?? "(none)"}) rec={tipRecording.RecordingId ?? "(unknown)"} " +
                $"vessel={tipRecording.VesselName ?? "(unknown)"}: no spawnable crew - " +
                (crewSummary ?? "(no crew summary)"));
            return true;
        }

        /// <summary>
        /// Owner ruling 8 (2026-12-18): a kerbal who died while Parsek was uninstalled and whom
        /// a later committed flight uses stays dead from the gap on, so that flight only
        /// replays: its spawn is refused when any of <paramref name="crewNames"/> is listed
        /// dead in a gap (<see cref="UninstallGapTakeover.IsKerbalDeadInGap"/>), whatever the
        /// roster says now (stock may have respawned a Missing kerbal). One Info line names them.
        /// </summary>
        internal static bool IsSpawnRefusedForGapDeadCrew(IList<string> crewNames, string context)
        {
            List<string> dead = UninstallGapTakeover.FindDeadInGap(Ledger.GapTakeovers, crewNames);
            if (dead.Count == 0)
                return false;
            ParsekLog.Info("Spawner",
                "Spawn refused (" + (context ?? "(none)") + "): " + string.Join(", ", dead.ToArray())
                + " died while Parsek was uninstalled and stays dead; the committed flight only replays");
            return true;
        }

        /// <summary>
        /// Owner ruling 8 for an EVA recording (todo GAP-DUP-EVA-SPAWN-PATHS): the kerbal of an
        /// EVA recording who died in an uninstall gap stays dead, so its spawn is settled as
        /// abandoned (VesselSpawned + SpawnAbandoned, abandon reason no-living-crew) instead of
        /// spawning him alive. The one rule for every EVA spawn path: the end of the recording,
        /// a chain tip and the Space Center spawn. False (spawn on) for a non-EVA recording or a
        /// kerbal not dead in a gap; the refusal's Info line comes from
        /// <see cref="IsSpawnRefusedForGapDeadCrew"/>.
        /// </summary>
        internal static bool TryAbandonEvaSpawnForGapDeadKerbal(Recording rec, string context)
        {
            if (rec == null || string.IsNullOrEmpty(rec.EvaCrewName))
                return false;
            if (!IsSpawnRefusedForGapDeadCrew(new[] { rec.EvaCrewName }, context))
                return false;
            rec.VesselSpawned = true;
            rec.SpawnAbandoned = true;
            SpawnWarpOutcomeWatch.NoteAbandonReason(rec, SpawnWarpOutcomeWatch.ReasonNoLivingCrew);
            return true;
        }

        /// <summary>
        /// Refuses a spawn whose crew passes left an EVA kerbal vessel with no kerbal
        /// (<see cref="VesselSnapshotOps.IsCrewlessEvaSnapshot"/>: he is dead, or already
        /// aboard another live vessel), because stock cannot load one. Run by both
        /// materializers after the last crew pass, so it covers every caller. The recording,
        /// when the spawn is one's (<paramref name="rec"/>), is settled as abandoned like
        /// <see cref="TryAbandonEvaSpawnForGapDeadKerbal"/>; a later load clears that settle.
        /// True: load nothing.
        /// </summary>
        internal static bool TryRefuseCrewlessEvaSpawn(ConfigNode spawnNode, Recording rec, string context)
        {
            if (!VesselSnapshotOps.IsCrewlessEvaSnapshot(spawnNode))
                return false;
            if (rec != null)
            {
                rec.VesselSpawned = true;
                rec.SpawnAbandoned = true;
                SpawnWarpOutcomeWatch.NoteAbandonReason(rec, SpawnWarpOutcomeWatch.ReasonEvaKerbalUnavailable);
            }
            ParsekLog.Warn("Spawner",
                $"Spawn ABANDONED ({context ?? "(none)"}) for EVA rec={rec?.RecordingId ?? "(none)"} " +
                $"vessel={rec?.VesselName ?? spawnNode.GetValue("name") ?? "(unknown)"}: " +
                "no kerbal left in the snapshot (dead or aboard another vessel); an EVA with nobody in it is not loaded");
            return true;
        }

        /// <summary>
        /// Who sits in a ship brought back at a recording's end, in any scene: the kerbals who
        /// flew it. A kerbal held by this flight takes his own seat, whoever stands in for him
        /// today (being aboard is where the flight left him; the recovery ends his hold). A seat a
        /// stand-in flew is recorded under its owner's name and goes back to that stand-in: the
        /// owner was not aboard and his own flight may still be ahead. Only for a spawn COPY of a
        /// recorded snapshot, never the stored one, or for the snapshot of a live ship about to be put
        /// back (<see cref="FlightRecorder.TryBackupSnapshot(Vessel)"/> names the owner there too),
        /// and never inside the spawn primitives. The primitives then check every name alike: a dead kerbal and
        /// one already aboard another ship leave their seat empty, and one missing from the roster
        /// is made again.
        /// </summary>
        internal static void SeatRecordedCrew(ConfigNode spawnCopy, string logTag, string shipLabel)
        {
            int standIns = KerbalsModule.SeatStandInsWhoFlew(spawnCopy, "spawn of " + shipLabel);
            List<string> seated = CrewInventorySnapshot.CollectSeatedCrew(spawnCopy);
            if (seated.Count > 0)
                ParsekLog.Info(logTag,
                    $"Crew seats for {shipLabel}: the crew who flew it: " +
                    $"{string.Join(", ", seated.ToArray())} (standIns={standIns})");
        }

        /// <summary>The same for the copy of a live ship a hold keeps until its later flight.</summary>
        internal static void SeatWhoFlewInAHold(ConfigNode copy)
        {
            KerbalsModule.SeatStandInsWhoFlew(copy, "hold of a ship taken from the world");
        }

        internal static bool ShouldBlockSpawnForDeadCrewInSnapshot(
            ConfigNode snapshot,
            out List<string> snapshotCrew)
        {
            // Judge the kerbals who would come back: a stored snapshot names the slot owner in a
            // seat his stand-in flew.
            if (snapshot?.GetNode(KerbalsModule.SeatedStandInNodeName) != null)
            {
                snapshot = snapshot.CreateCopy();
                KerbalsModule.SeatStandInsWhoFlew(snapshot, "dead-crew guard");
            }
            snapshotCrew = VesselSnapshotOps.ExtractCrewNamesFromSnapshot(snapshot);
            if (IsSpawnRefusedForGapDeadCrew(snapshotCrew, "snapshot"))
                return true;
            var deadSet = BuildDeadCrewSet(snapshotCrew);
            bool block = VesselSnapshotOps.ShouldBlockSpawnForDeadCrew(snapshotCrew, deadSet);
            List<string> frozenCrew = FrozenCrewSnapshot.Names(snapshot);
            if (block && BuildDeadCrewSet(frozenCrew).Count < frozenCrew.Count)
            {
                block = false;
                ParsekLog.Info("Spawner",
                    $"Everybody seated is dead, but a kerbal frozen aboard is alive: spawn goes on ({string.Join(", ", frozenCrew.ToArray())})");
            }

            // (#608/#609/#687) When the carve-out lets a snapshot through that
            // the pre-fix code would have abandoned, log a Verbose breakdown
            // so playtest logs make the recovery visible. Pre-fix decision
            // used IsCrewDeadInRoster (Dead OR Missing) for every name, so the
            // old would-have-blocked predicate is "every snapshot name is Dead
            // OR Missing in the roster". The carve-out now covers BOTH
            // reserved+Missing (#608/#609) and unreserved+Missing (#687) — at
            // least one ReservedMissingRescuable or MissingNotReserved entry
            // made the difference.
            if (!block && snapshotCrew.Count > 0)
            {
                var classified = ClassifySnapshotCrew(snapshotCrew);
                bool wouldHaveBlocked = true;
                bool anyReservedMissing = false;
                bool anyMissingNotReserved = false;
                for (int i = 0; i < classified.Count; i++)
                {
                    var c = classified[i].Value;
                    if (c == SpawnableClassification.Alive) { wouldHaveBlocked = false; }
                    else if (c == SpawnableClassification.ReservedMissingRescuable) anyReservedMissing = true;
                    else if (c == SpawnableClassification.MissingNotReserved) anyMissingNotReserved = true;
                }
                if (wouldHaveBlocked && (anyReservedMissing || anyMissingNotReserved))
                {
                    ParsekLog.Verbose("Spawner",
                        "Spawn-block carve-out applied (#608/#609/#687): allowing spawn that pre-fix would " +
                        "have abandoned because Missing crew is rescuable — " +
                        FormatSpawnableClassificationSummary(classified));
                }
            }

            return block;
        }

        internal static HashSet<string> BuildExcludeCrewSet(Recording rec)
        {
            if (string.IsNullOrEmpty(rec.RecordingId)) return null;

            HashSet<string> excludeCrew = null;
            // [Phase 3] ERS-routed: chain-aware crew-exclusion walk must respect
            // effective recording visibility so that hidden / superseded chain
            // siblings do not spuriously exclude their crew.
            var committed = EffectiveState.ComputeERS();

            // Chain-aware: exclude EVA crew who are still on EVA at the end of the chain
            // (no subsequent vessel segment). Crew who boarded back are NOT excluded.
            // EVA segments themselves should never exclude their own crew.
            if (!string.IsNullOrEmpty(rec.ChainId) && string.IsNullOrEmpty(rec.EvaCrewName))
            {
                // Find the highest ChainIndex of a non-EVA (vessel) segment on branch 0 only
                int highestVesselIndex = -1;
                List<(string crew, int index)> evaSegments = null;

                for (int c = 0; c < committed.Count; c++)
                {
                    var sibling = committed[c];
                    if (sibling.ChainId != rec.ChainId) continue;
                    // Skip branch > 0 segments for crew exclusion logic
                    if (sibling.ChainBranch != 0) continue;

                    if (!string.IsNullOrEmpty(sibling.EvaCrewName))
                    {
                        if (evaSegments == null) evaSegments = new List<(string, int)>();
                        evaSegments.Add((sibling.EvaCrewName, sibling.ChainIndex));
                    }
                    else if (sibling.ChainIndex > highestVesselIndex)
                    {
                        highestVesselIndex = sibling.ChainIndex;
                    }
                }

                // Exclude EVA crew whose EVA segment comes after all vessel segments
                // (they're still on EVA — didn't board back)
                if (evaSegments != null)
                {
                    for (int e = 0; e < evaSegments.Count; e++)
                    {
                        if (evaSegments[e].index > highestVesselIndex)
                        {
                            if (excludeCrew == null) excludeCrew = new HashSet<string>();
                            excludeCrew.Add(evaSegments[e].crew);
                        }
                    }
                }

                if (excludeCrew != null)
                    ParsekLog.Info("Spawner", $"Excluding EVA'd crew from chain vessel spawn: [{string.Join(", ", excludeCrew)}]");
                return excludeCrew;
            }

            // Legacy fallback: also check single-level parent→child linkage
            // (for old saves without chain fields)
            for (int c = 0; c < committed.Count; c++)
            {
                var child = committed[c];
                if (child.ParentRecordingId == rec.RecordingId && !string.IsNullOrEmpty(child.EvaCrewName))
                {
                    if (excludeCrew == null) excludeCrew = new HashSet<string>();
                    excludeCrew.Add(child.EvaCrewName);
                }
            }

            if (excludeCrew != null)
                ParsekLog.Info("Spawner", $"Excluding EVA'd crew from parent spawn: [{string.Join(", ", excludeCrew)}]");
            return excludeCrew;
        }

        /// <summary>
        /// Removes crew members from a spawn snapshot if they already exist on a loaded
        /// vessel in the scene. Prevents kerbal duplication when a previously-spawned vessel
        /// still has the same crew member aboard.
        ///
        /// <para>
        /// DELIBERATELY NAME-GLOBAL, not scoped to the recording's own launch (#16 triage).
        /// The tempting fix - only dedup against vessels of the same launch - is wrong,
        /// because a kerbal is not a per-launch thing: KSP's <c>KerbalRoster</c> holds ONE
        /// <c>ProtoCrewMember</c> per name for the whole save, and a name is that object's
        /// identity. Loading a snapshot that seats a kerbal who is already aboard another
        /// live vessel does not create a copy of them; it points a second part at the SAME
        /// roster entry, which is a corrupt game state (KSP tracks a kerbal's seat on the
        /// crew member itself). So "this kerbal is somewhere else right now" really does mean
        /// "this kerbal cannot be here", whichever launch the somewhere-else vessel belongs
        /// to - a kerbal genuinely cannot be in two places, and the empty seat is the
        /// CORRECT outcome rather than a symptom.
        /// </para>
        /// <para>
        /// What the preserved-fleet world changed is how OFTEN that outcome happens: before
        /// Re-Fly preserved unrelated vessels, the scene the spawn landed in was nearly
        /// empty, so a materialization arriving with empty seats was rare enough to go
        /// unnoticed. It is now reachable in normal play (the crew you recorded are aboard a
        /// craft the rewind left flying), and the fix that was actually owed is the log:
        /// each removal now names WHICH live vessel holds the kerbal, and a removal that
        /// empties the snapshot's roster entirely is called out as one line instead of being
        /// inferable only by counting Warns.
        /// </para>
        /// </summary>
        public static void RemoveDuplicateCrewFromSnapshot(ConfigNode snapshot)
        {
            if (snapshot == null) return;

            // Build name -> holding live vessel, so a removal can name the holder.
            var existingCrew = BuildExistingCrewHolders();
            if (existingCrew.Count == 0)
            {
                ParsekLog.Verbose("Spawner", "Crew dedup: no existing crew in scene — skipped");
                return;
            }

            RemoveDuplicateCrewFromSnapshotCore(snapshot, existingCrew);
        }

        /// <summary>
        /// Scene-free core of <see cref="RemoveDuplicateCrewFromSnapshot"/>: the holder map
        /// is the ONLY live-scene input, so with it supplied the extract / find-duplicates /
        /// PART-node removal / holder-naming Warn / summary Info sequence runs headless.
        /// Extracted so the removal loop is reachable from a unit test instead of being
        /// replayed by one. Returns the number of seats vacated.
        /// </summary>
        internal static int RemoveDuplicateCrewFromSnapshotCore(
            ConfigNode snapshot, Dictionary<string, string> existingCrew)
        {
            if (snapshot == null || existingCrew == null) return 0;

            // Extract crew from the snapshot and find duplicates
            var snapshotCrew = CrewReservationManager.ExtractCrewFromSnapshot(snapshot);
            var duplicates = VesselSnapshotOps.FindDuplicateCrew(
                snapshotCrew, new HashSet<string>(existingCrew.Keys));

            if (duplicates.Count == 0)
            {
                ParsekLog.Verbose("Spawner",
                    $"Crew dedup: checked {snapshotCrew.Count} crew against {existingCrew.Count} existing — no duplicates");
                return 0;
            }

            int removedCount = 0;
            foreach (string name in FrozenCrewSnapshot.Drop(snapshot, duplicates.Contains))
            {
                removedCount++;
                existingCrew.TryGetValue(name, out string frozenHolder);
                ParsekLog.Warn("Spawner",
                    $"Crew dedup: '{name}', frozen aboard the recorded ship, is already aboard " +
                    $"{frozenHolder ?? "(unknown vessel)"} - not frozen again");
            }

            // Remove duplicates from snapshot parts (same pattern as RemoveSpecificCrewFromSnapshot)
            foreach (ConfigNode partNode in snapshot.GetNodes("PART"))
            {
                var names = partNode.GetValues("crew");
                if (names.Length == 0) continue;

                var keep = new List<string>();
                bool removedAny = false;
                foreach (string name in names)
                {
                    if (duplicates.Contains(name))
                    {
                        removedAny = true;
                        removedCount++;
                        string holder;
                        if (!existingCrew.TryGetValue(name, out holder) || string.IsNullOrEmpty(holder))
                            holder = "(unknown vessel)";
                        ParsekLog.Warn("Spawner",
                            $"Crew dedup: '{name}' is already aboard {holder} — removed from spawn snapshot " +
                            "(a kerbal is one roster entry and cannot be in two places; the seat spawns empty)");
                    }
                    else
                    {
                        keep.Add(name);
                    }
                }

                if (removedAny)
                {
                    partNode.RemoveValues("crew");
                    foreach (string name in keep)
                        partNode.AddValue("crew", name);
                }
            }

            ParsekLog.Info("Spawner", VesselSnapshotOps.DescribeCrewDedupOutcome(snapshotCrew.Count, removedCount));
            return removedCount;
        }

        /// <summary>
        /// Walks the loaded vessels for their crew names and keeps WHICH live vessel holds
        /// each kerbal (<c>"name" (pid=N)</c>), so the crew-dedup Warn can name the holder
        /// instead of saying only that the kerbal is "on a vessel in the scene". With the
        /// fleet preserved across a rewind, that holder is the whole diagnosis: it is the
        /// craft the player still has flying with the recorded crew aboard.
        /// </summary>
        internal static Dictionary<string, string> BuildExistingCrewHolders()
        {
            var existing = new Dictionary<string, string>();
            if (FlightGlobals.Vessels == null) return existing;

            FrozenCrewReader.FrozenShips frozen = FrozenCrewReader.ReadShips();
            for (int v = 0; v < FlightGlobals.Vessels.Count; v++)
            {
                Vessel vessel = FlightGlobals.Vessels[v];
                if (vessel == null) continue;
                if (GhostMapPresence.IsGhostMapVessel(vessel.persistentId)) continue;
                var crew = vessel.GetVesselCrew();
                string holder = $"\"{vessel.vesselName ?? "(unnamed)"}\" (pid={vessel.persistentId})";
                for (int c = 0; c < crew.Count; c++)
                {
                    if (!string.IsNullOrEmpty(crew[c].name) && !existing.ContainsKey(crew[c].name))
                        existing[crew[c].name] = holder;
                }
                if (frozen == null)
                    continue;
                foreach (string name in frozen.Aboard(vessel))
                    if (!existing.ContainsKey(name))
                        existing[name] = holder + ", frozen";
            }
            return existing;
        }

        /// <summary>
        /// Takes out of a spawn copy whoever is frozen aboard another ship right now, before the
        /// passes below read a kerbal frozen in a cryo tank, who is Missing, as one to bring back.
        /// </summary>
        private static void RemoveCrewFrozenElsewhere(ConfigNode spawnNode)
        {
            if (FrozenCrewReader.AnyModLoaded)
                RemoveDuplicateCrewFromSnapshot(spawnNode);
        }

        /// <summary>
        /// Puts the kerbals frozen aboard a spawn copy through the passes its seated crew just went
        /// through: whoever is dead, left the ship on EVA or is aboard another one is taken off its
        /// list, a missing one is made, a reserved one is released.
        /// <see cref="FrozenCrewKeeper.Restore"/> freezes the rest again once the ship is there.
        /// </summary>
        private static void PrepareFrozenCrew(
            ConfigNode spawnNode, HashSet<string> excludeCrew, List<string> rescuedNames)
        {
            if (!FrozenCrewSnapshot.HasCapture(spawnNode))
                return;
            var seats = new ConfigNode("VESSEL");
            ConfigNode seat = seats.AddNode("PART");
            foreach (string name in FrozenCrewSnapshot.Names(spawnNode))
                seat.AddValue("crew", name);
            RescueReservedMissingCrewInSnapshot(seats, rescuedNames);
            RemoveDeadCrewFromSnapshot(seats);
            if (excludeCrew != null && excludeCrew.Count > 0)
                VesselSnapshotOps.RemoveSpecificCrewFromSnapshot(seats, excludeCrew);
            EnsureCrewExistInRoster(seats);
            CrewReservationManager.UnreserveCrewInSnapshot(seats);
            var aboard = new HashSet<string>(CrewReservationManager.ExtractCrewFromSnapshot(seats));
            List<string> left = FrozenCrewSnapshot.Drop(spawnNode, name => !aboard.Contains(name));
            if (left.Count > 0)
                ParsekLog.Info("Spawner",
                    $"Spawn prep: not frozen aboard any more: {string.Join(", ", left.ToArray())}");
            FrozenCrewSnapshot.WriteCryoTanks(spawnNode);
        }

        /// <summary>
        /// Pure decision: should crew be stripped from the spawn snapshot?
        /// Returns true when the recording's terminal state is Destroyed,
        /// preventing crew deaths during spawn-death cycles. (#114)
        /// </summary>
        internal static bool ShouldStripCrewForSpawn(Recording rec)
        {
            return rec.TerminalStateValue.HasValue
                && rec.TerminalStateValue.Value == TerminalState.Destroyed;
        }

        /// <summary>
        /// (#608/#609) Pre-spawn pass: for each crew name in the snapshot that is
        /// currently Missing in the roster, flip the roster status back to
        /// Available so KSP's <c>ProtoVessel.Load → Part.RegisterCrew</c> path
        /// can place them on the spawned vessel cleanly. Missing is transient
        /// (KSP's natural respawn timer flips it to Available after the
        /// respawn cooldown); rescuing here just accelerates that for the
        /// snapshot KSP is about to load.
        ///
        /// <para>Reserved+Missing is the post-Re-Fly-strip state where the
        /// original capsule was destroyed (KSP marked the crew Missing) but
        /// the recording is about to materialize and bring them back (#608/#609).
        /// Unreserved+Missing is the plain-Rewind strip case (#687) — the
        /// snapshot's originals are Missing but no reservation maps them
        /// because the rewind quicksave wiped scenario-side reservation state.
        /// Both shapes are rescued; only reserved rescues feed the pid-scoped
        /// marker pipeline (no stand-in lifecycle exists for unreserved).</para>
        ///
        /// <para>Mirrors the rescue branch in
        /// <see cref="CrewReservationManager.PlaceOrphanedReplacements"/> so
        /// the two runtime paths agree on Missing-rescue semantics.</para>
        ///
        /// <para>Guard: skip strictly Dead crew (Dead is permanent —
        /// <see cref="RemoveDeadCrewFromSnapshot"/> will strip them).</para>
        /// </summary>
        public static void RescueReservedMissingCrewInSnapshot(ConfigNode snapshot)
        {
            RescueReservedMissingCrewInSnapshot(snapshot, null);
        }

        /// <summary>
        /// Pid-scoping overload (#615 P1 review fourth pass). Collects the
        /// names of RESERVED kerbals actually flipped from Missing -> Available
        /// into <paramref name="rescuedNames"/> so the caller can call
        /// <see cref="CrewReservationManager.MarkRescuePlaced(string, ulong)"/>
        /// for each name once <c>ProtoVessel.Load</c> has assigned the new
        /// vessel's persistentId. The marker MUST be pid-scoped: a stale
        /// name-only marker from a long-past rescue would suppress a later
        /// unrelated fresh reservation for the same kerbal who happens to be
        /// on the active player vessel.
        ///
        /// <para>#687: unreserved+Missing snapshot crew are also rescued here.
        /// They have no stand-in to suppress, so the rescue-placed marker is
        /// not set (and unreserved names are NOT added to
        /// <paramref name="rescuedNames"/>). This covers the plain-Rewind
        /// strip case where the snapshot still references the originals but
        /// the live game lost reservations across the quicksave reload.</para>
        /// </summary>
        public static void RescueReservedMissingCrewInSnapshot(
            ConfigNode snapshot, List<string> rescuedNames)
        {
            if (snapshot == null) return;
            var roster = HighLogic.CurrentGame?.CrewRoster;
            if (roster == null)
            {
                ParsekLog.Warn("Spawner",
                    "RescueReservedMissingCrewInSnapshot skipped: crew roster unavailable");
                return;
            }
            var reserved = CrewReservationManager.CrewReplacements;

            int rescuedReserved = 0;
            int rescuedUnreserved = 0;
            using (SuppressionGuard.Crew())
            {
                foreach (ConfigNode partNode in snapshot.GetNodes("PART"))
                {
                    var crewNames = partNode.GetValues("crew");
                    for (int i = 0; i < crewNames.Length; i++)
                    {
                        string name = crewNames[i];
                        if (string.IsNullOrEmpty(name)) continue;
                        ProtoCrewMember pcm = roster[name];
                        if (pcm == null) continue;
                        if (pcm.rosterStatus != ProtoCrewMember.RosterStatus.Missing) continue;
                        if (UninstallGapTakeover.IsKerbalDeadInGap(Ledger.GapTakeovers, name))
                        {
                            // Owner ruling 8: he died in an uninstall gap and stays dead.
                            ParsekLog.Info("Spawner",
                                $"Missing crew '{name}' not rescued: he died while Parsek was uninstalled and stays dead");
                            continue;
                        }
                        pcm.rosterStatus = ProtoCrewMember.RosterStatus.Available;

                        bool isReserved = reserved != null && reserved.ContainsKey(name);
                        if (isReserved)
                        {
                            rescuedReserved++;
                            // #615 P1 review (fourth pass): the rescue-placed
                            // marker is pid-scoped — the caller marks each
                            // reserved rescued name with the spawned vessel's
                            // pid AFTER ProtoVessel.Load assigns one. Only
                            // RESERVED rescues need the marker (it suppresses
                            // ApplyToRoster stand-in re-creation); unreserved
                            // rescues have no stand-in lifecycle to suppress.
                            if (rescuedNames != null)
                                rescuedNames.Add(name);
                            ParsekLog.Info("Spawner",
                                $"Rescued reserved+Missing crew '{name}' -> Available before snapshot load (#608/#609; pending pid mark)");
                        }
                        else
                        {
                            rescuedUnreserved++;
                            ParsekLog.Info("Spawner",
                                $"Rescued unreserved+Missing crew '{name}' -> Available before snapshot load (#687)");
                        }
                    }
                }
            }

            int total = rescuedReserved + rescuedUnreserved;
            if (total > 0)
                ParsekLog.Info("Spawner",
                    $"Spawn prep: rescued {total} Missing crew member(s) -> Available " +
                    $"(reserved={rescuedReserved}; unreserved={rescuedUnreserved}; #608/#609/#687; " +
                    $"rescuedNames={(rescuedNames != null ? rescuedNames.Count.ToString() : "null")})");
        }

        public static void RemoveDeadCrewFromSnapshot(ConfigNode snapshot)
        {
            var roster = HighLogic.CurrentGame?.CrewRoster;
            if (roster == null)
            {
                ParsekLog.Warn("Spawner", "RemoveDeadCrewFromSnapshot skipped: crew roster unavailable");
                return;
            }

            var reserved = CrewReservationManager.CrewReplacements;
            int removedCount = 0;

            foreach (ConfigNode partNode in snapshot.GetNodes("PART"))
            {
                var crewNames = partNode.GetValues("crew");
                if (crewNames.Length == 0) continue;

                // Check if any crew are dead/missing
                var keepNames = new List<string>();
                bool removedAny = false;
                foreach (string name in crewNames)
                {
                    bool isDeadOrMissing = IsCrewDeadInRoster(name, roster);

                    // Reserved crew with Missing status are kept — Missing can be
                    // stale state from save manipulation (e.g. --clean-start).
                    // But Dead is permanent — a dead reserved crew member must be
                    // removed to avoid resurrecting them. (#170)
                    // Use Dead-only check: IsCrewDeadInRoster includes Missing,
                    // which would incorrectly remove reserved+Missing crew.
                    bool isStrictlyDead = IsCrewStrictlyDeadInRoster(name, roster);
                    if (reserved.ContainsKey(name) && !isStrictlyDead)
                    {
                        keepNames.Add(name);
                        continue;
                    }

                    if (isDeadOrMissing)
                    {
                        ParsekLog.Info("Spawner", $"Removed dead/missing crew '{name}' from vessel snapshot" +
                            (reserved.ContainsKey(name) ? " (was reserved but Dead overrides)" : ""));
                        removedCount++;
                        removedAny = true;
                    }
                    else
                    {
                        keepNames.Add(name);
                    }
                }

                if (removedAny)
                {
                    partNode.RemoveValues("crew");
                    foreach (string name in keepNames)
                        partNode.AddValue("crew", name);
                }
            }

            if (removedCount > 0)
                ParsekLog.Info("Spawner", $"Spawn prep: removed {removedCount} dead/missing crew from snapshot");
        }

        /// <summary>
        /// Marks the Available crew of a ship that just loaded Assigned. Stock does it where a
        /// ship is crewed (Part.AddCrewmember; RecoverAsset for a ship it creates unloaded), a
        /// ProtoVessel load does not, and the crew dialog offers every Available kerbal for the
        /// next launch. Stock's next save would do the same (KerbalRoster.ValidateAssignments),
        /// so every path that empties or removes a ship already meets this status. Returns the
        /// number changed.
        /// </summary>
        internal static int AssignSpawnedCrew(ConfigNode spawnNode, string context)
        {
            KerbalRoster roster = HighLogic.CurrentGame?.CrewRoster;
            if (roster == null || spawnNode == null)
                return 0;
            var assigned = new List<string>();
            using (SuppressionGuard.Crew())
            {
                foreach (string name in CrewReservationManager.ExtractCrewFromSnapshot(spawnNode))
                {
                    ProtoCrewMember pcm = roster[name];
                    if (pcm == null || pcm.rosterStatus != ProtoCrewMember.RosterStatus.Available)
                        continue;
                    pcm.rosterStatus = ProtoCrewMember.RosterStatus.Assigned;
                    assigned.Add(name);
                }
            }
            if (assigned.Count > 0)
                ParsekLog.Info("Spawner",
                    $"Spawned crew Available -> Assigned ({context}): {string.Join(", ", assigned.ToArray())}");
            return assigned.Count;
        }

        /// <summary>
        /// Checks whether a crew member is Dead or Missing in the KSP crew roster.
        /// Returns false if the crew member is not found in the roster (unknown crew
        /// are not considered dead — they may be from synthetic recordings).
        /// Runtime-only: requires HighLogic.CurrentGame.CrewRoster via the roster parameter.
        /// </summary>
        private static bool IsCrewDeadInRoster(string crewName, KerbalRoster roster)
        {
            foreach (ProtoCrewMember pcm in roster.Crew)
            {
                if (pcm.name == crewName &&
                    (pcm.rosterStatus == ProtoCrewMember.RosterStatus.Dead ||
                     pcm.rosterStatus == ProtoCrewMember.RosterStatus.Missing))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Checks whether a crew member is strictly Dead (not Missing) in the KSP crew roster.
        /// Dead is permanent and unconditionally blocks/strips the kerbal across all spawn paths;
        /// Missing is transient (stock ends it at the respawn timer: Available with
        /// MissingCrewsRespawn on, Dead with it off; a recorded death is Missing only with
        /// respawn on and is held by its own death-respawn reservation, owner ruling S8) and
        /// a snapshot kerbal is rescued to Available before snapshot load. Called from <see cref="BuildDeadCrewSet"/>,
        /// <see cref="ClassifySnapshotCrew"/>, and <see cref="RemoveDeadCrewFromSnapshot"/> —
        /// the three sites that need a Dead-only predicate to avoid resurrecting Dead reserved
        /// crew. (#170 / #687)
        /// </summary>
        private static bool IsCrewStrictlyDeadInRoster(string crewName, KerbalRoster roster)
        {
            foreach (ProtoCrewMember pcm in roster.Crew)
            {
                if (pcm.name == crewName &&
                    pcm.rosterStatus == ProtoCrewMember.RosterStatus.Dead)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Ensure all crew referenced in the snapshot exist in the game's CrewRoster.
        /// Synthetic recordings or cross-save imports may reference kerbals that were
        /// never added to this career's roster, causing NullRef in Part.RegisterCrew.
        /// A missing kerbal the timeline knows as a tourist (stock deleted him when his
        /// contract ended or his vessel was recovered, or a rewind went to before the offer)
        /// comes back as a tourist, never as hired crew (GC-12): created the way stock's
        /// TourismContract creates one, and marked toured so stock sends him home when the
        /// vessel is recovered (ScenarioContractEvents.TouristDepartures).
        /// </summary>
        public static void EnsureCrewExistInRoster(ConfigNode snapshot)
        {
            var roster = HighLogic.CurrentGame?.CrewRoster;
            if (roster == null)
            {
                ParsekLog.Warn("Spawner", "EnsureCrewExistInRoster skipped: crew roster unavailable");
                return;
            }

            var missing = VesselSnapshotOps.PlanMissingCrew(
                snapshot, name => roster[name] != null, KerbalsModule.HasTouristEvidence);

            int createdCount = 0;
            int touristCount = 0;
            IReadOnlyList<GameAction> creations = null;
            for (int i = 0; i < missing.Count; i++)
            {
                string name = missing[i].Name;
                if (missing[i].AsTourist)
                {
                    ProtoCrewMember tourist = roster.GetNewKerbal(ProtoCrewMember.KerbalType.Unowned);
                    if (tourist == null) continue;
                    tourist.ChangeName(name);
                    tourist.type = ProtoCrewMember.KerbalType.Tourist;
                    KerbalRoster.SetExperienceTrait(tourist, KerbalRoster.touristTrait);
                    tourist.hasToured = true;
                    tourist.rosterStatus = ProtoCrewMember.RosterStatus.Assigned;
                    ParsekLog.Info("Spawner",
                        $"Created missing tourist '{name}' in roster for vessel spawn " +
                        "(type=Tourist trait=Tourist toured=True: a passenger, not hired crew)");
                    createdCount++;
                    touristCount++;
                    continue;
                }

                ProtoCrewMember newCrew = roster.GetNewKerbal(ProtoCrewMember.KerbalType.Crew);
                if (newCrew != null)
                {
                    newCrew.ChangeName(name);
                    // A kerbal the debug menu made comes back with the stats he was made with
                    // (CheatKerbalCreation), not as a random kerbal carrying his name.
                    if (creations == null)
                        creations = EffectiveState.ComputeELS();
                    GameAction creation = CheatKerbalCreation.FindCreationRow(creations, name);
                    if (creation != null)
                        CheatKerbalCreation.ApplyStats(newCrew, creation);
                    newCrew.rosterStatus = ProtoCrewMember.RosterStatus.Assigned;
                    ParsekLog.Info("Spawner", $"Created missing crew '{name}' in roster for vessel spawn" +
                        (creation != null ? " (as the debug menu made him)" : ""));
                    createdCount++;
                }
            }

            if (createdCount > 0)
                ParsekLog.Info("Spawner",
                    $"Spawn prep: created {createdCount} missing crew in roster (tourists={touristCount})");
        }
    }
}
