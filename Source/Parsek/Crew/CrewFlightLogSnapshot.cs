using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// The open (not yet banked) flight-log entries of a recorded vessel's crew, carried on its
    /// snapshot and given back when Parsek spawns the vessel (REWIND-LOSES-OPEN-CREW-XP).
    ///
    /// <para>Stock keeps a kerbal's deeds of the running flight only on his roster entry
    /// (<c>ProtoCrewMember.flightLog</c>, node <c>FLIGHT_LOG</c>) and turns them into experience
    /// at a recovery (<c>ArchiveFlightLog</c>). A rewind loads the roster of the launch, so
    /// without this the crew of a vessel spawned after it comes home with an empty log.</para>
    ///
    /// <para>Shape, a sibling of <see cref="CrewInventorySnapshot"/>'s node and carried by every
    /// snapshot copy the same way: <c>PARSEK_CREW_FLIGHT_LOG { KERBAL { name = X  entries = ... } }</c>
    /// (<see cref="KerbalCareerLogEntry.FormatSet"/>), only for kerbals with open entries; no
    /// node means nothing to give back (every snapshot recorded before it existed). The keys
    /// are the LIVE names and no stand-in pass renames them: a deed belongs to the kerbal who
    /// did it, so an original seated for his stand-in gets nothing.</para>
    /// </summary>
    internal static class CrewFlightLogSnapshot
    {
        internal const string NodeName = "PARSEK_CREW_FLIGHT_LOG";
        internal const string KerbalNodeName = "KERBAL";
        private const string NameKey = "name";
        private const string EntriesKey = "entries";
        private const string Tag = "CrewFlightLog";
        private const int MaxFlightNumberRaise = 1000;

        internal enum RestoreOutcome
        {
            /// <summary>At least one entry was added to the open log.</summary>
            Added,
            /// <summary>The open log already carries every recorded entry.</summary>
            AlreadyOpen,
            /// <summary>The career log carries an entry of that flight: it was banked.</summary>
            AlreadyBanked,
            /// <summary>No roster member, no log, or nothing recorded.</summary>
            Nothing,
        }

        /// <summary>Adds one kerbal's open entries to the snapshot; no entries write nothing.</summary>
        internal static void WriteKerbal(ConfigNode snapshot, string name, IReadOnlyList<KerbalCareerLogEntry> open)
        {
            if (snapshot == null || string.IsNullOrEmpty(name) || open == null || open.Count == 0)
                return;
            ConfigNode kerbal = (snapshot.GetNode(NodeName) ?? snapshot.AddNode(NodeName)).AddNode(KerbalNodeName);
            kerbal.AddValue(NameKey, name);
            kerbal.AddValue(EntriesKey, KerbalCareerLogEntry.FormatSet(open));
        }

        /// <summary>The recorded open entries by kerbal name; null when the snapshot has no node.</summary>
        internal static Dictionary<string, List<KerbalCareerLogEntry>> ReadFromSnapshot(ConfigNode snapshot)
        {
            ConfigNode root = snapshot?.GetNode(NodeName);
            if (root == null)
                return null;
            var result = new Dictionary<string, List<KerbalCareerLogEntry>>(StringComparer.Ordinal);
            foreach (ConfigNode kerbal in root.GetNodes(KerbalNodeName))
            {
                string name = kerbal.GetValue(NameKey);
                if (!string.IsNullOrEmpty(name) && !result.ContainsKey(name))
                    result[name] = KerbalCareerLogEntry.ParseSet(kerbal.GetValue(EntriesKey));
            }
            return result;
        }

        /// <summary>
        /// Pure: which recorded entries the live open log lacks. The whole flight counts as banked
        /// when the career log carries one of its entries (stock archives a log whole), and a
        /// banked flight gives nothing back. The flight number plays no part against the open
        /// log: every open entry belongs to the one running flight, whatever its number is now.
        /// </summary>
        internal static RestoreOutcome DecideRestore(
            IReadOnlyList<KerbalCareerLogEntry> recorded,
            IReadOnlyList<KerbalCareerLogEntry> career,
            IReadOnlyList<KerbalCareerLogEntry> open,
            out List<KerbalCareerLogEntry> toAdd)
        {
            toAdd = new List<KerbalCareerLogEntry>();
            if (recorded == null || recorded.Count == 0)
                return RestoreOutcome.Nothing;

            var banked = new HashSet<KerbalCareerLogEntry>(career ?? new KerbalCareerLogEntry[0]);
            for (int i = 0; i < recorded.Count; i++)
            {
                if (banked.Contains(recorded[i]))
                    return RestoreOutcome.AlreadyBanked;
            }

            var have = new HashSet<KerbalCareerLogEntry>();
            for (int i = 0; open != null && i < open.Count; i++)
                have.Add(new KerbalCareerLogEntry(0, open[i].Type, open[i].Target));
            for (int i = 0; i < recorded.Count; i++)
            {
                if (have.Add(new KerbalCareerLogEntry(0, recorded[i].Type, recorded[i].Target)))
                    toAdd.Add(recorded[i]);
            }
            return toAdd.Count > 0 ? RestoreOutcome.Added : RestoreOutcome.AlreadyOpen;
        }

        /// <summary>
        /// Gives one kerbal his recorded open entries back. An empty open log is first brought up
        /// to the recorded flight number (a level-up in a lab advanced it during the flight);
        /// the entries then take the log's own number, so the flight stays one scoring group with
        /// what stock logs from here on.
        /// </summary>
        internal static RestoreOutcome RestoreKerbal(ProtoCrewMember pcm, List<KerbalCareerLogEntry> recorded)
        {
            if (pcm?.careerLog == null || pcm.flightLog == null)
                return RestoreOutcome.Nothing;

            RestoreOutcome outcome = DecideRestore(
                recorded, ReadLog(pcm.careerLog), ReadLog(pcm.flightLog), out List<KerbalCareerLogEntry> toAdd);
            if (outcome != RestoreOutcome.Added)
                return outcome;

            // AddFlight is stock's only writer of the number; a target past the bound is a corrupt entry.
            int target = toAdd[0].Flight;
            if (pcm.flightLog.Count == 0 && target - (long)pcm.flightLog.Flight <= MaxFlightNumberRaise)
            {
                while (pcm.flightLog.Flight < target) pcm.flightLog.AddFlight();
                while (pcm.careerLog.Flight < pcm.flightLog.Flight) pcm.careerLog.AddFlight();
            }
            for (int i = 0; i < toAdd.Count; i++)
                pcm.flightLog.AddEntry(toAdd[i].Type, toAdd[i].Target);
            return outcome;
        }

        internal static List<KerbalCareerLogEntry> ReadLog(FlightLog log)
        {
            var result = new List<KerbalCareerLogEntry>();
            for (int i = 0; log != null && i < log.Count; i++)
            {
                FlightLog.Entry entry = log[i];
                if (entry != null && !string.IsNullOrEmpty(entry.type))
                    result.Add(new KerbalCareerLogEntry(entry.flight, entry.type, entry.target));
            }
            return result;
        }

        /// <summary>Writes the live crew's open entries onto a fresh snapshot. Never throws: a
        /// failure logs and leaves the snapshot without the node.</summary>
        internal static void CaptureFromLiveVessel(Vessel vessel, ConfigNode snapshot)
        {
            if (vessel == null || snapshot == null)
                return;
            Capture(() => VesselUnloadState.ReadCrew(vessel), vessel.persistentId, snapshot);
        }

        /// <summary><see cref="CaptureFromLiveVessel"/> for a vessel of the loaded save, whose crew
        /// sit in its part snapshots (inside OnLoad no live vessel exists).</summary>
        internal static void CaptureFromSavedVessel(ProtoVessel ship, ConfigNode snapshot)
        {
            if (ship == null || snapshot == null)
                return;
            Capture(() => ship.GetVesselCrew(), ship.persistentId, snapshot);
        }

        private static void Capture(Func<List<ProtoCrewMember>> readCrew, uint pid, ConfigNode snapshot)
        {
            try
            {
                CaptureCore(readCrew(), snapshot);
            }
            catch (Exception ex)
            {
                snapshot.RemoveNodes(NodeName);
                ParsekLog.Warn(Tag,
                    $"Capture failed for pid={pid}: {ex.GetType().Name}: {ex.Message}; " +
                    "snapshot keeps no open flight log");
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void CaptureCore(List<ProtoCrewMember> crew, ConfigNode snapshot)
        {
            for (int i = 0; crew != null && i < crew.Count; i++)
            {
                if (crew[i] != null)
                    WriteKerbal(snapshot, crew[i].name, ReadLog(crew[i].flightLog));
            }
        }

        /// <summary>The same for the kerbals frozen aboard, who sit in no seat and keep their log.</summary>
        internal static void CaptureFrozen(IList<string> names, ConfigNode snapshot)
        {
            for (int i = 0; i < names.Count; i++)
                WriteKerbal(snapshot, names[i], ReadLog(FindRosterMember(names[i])?.flightLog));
        }

        /// <summary>
        /// The spawn primitives' call, once the vessel is loaded: every kerbal seated in
        /// <paramref name="spawnNode"/> gets his recorded open entries back. Never throws (the
        /// vessel already exists).
        /// </summary>
        internal static void RestoreForSpawnLive(ConfigNode spawnNode, string context)
        {
            try
            {
                RestoreForSpawnCore(spawnNode, FindRosterMember, context);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, $"Restore failed ({context}): {ex.GetType().Name}: {ex.Message}");
            }
        }

        internal static void RestoreForSpawnCore(
            ConfigNode spawnNode, Func<string, ProtoCrewMember> findMember, string context)
        {
            Dictionary<string, List<KerbalCareerLogEntry>> recorded = ReadFromSnapshot(spawnNode);
            if (recorded == null)
            {
                ParsekLog.Verbose(Tag, $"Restore: no open flight log on the snapshot ({context})");
                return;
            }
            List<string> seated = CrewInventorySnapshot.CollectSeatedCrew(spawnNode);
            seated.AddRange(FrozenCrewSnapshot.Names(spawnNode));
            foreach (string name in recorded.Keys)
            {
                if (!seated.Contains(name))
                    ParsekLog.Info(Tag,
                        $"Restore: '{name}' outcome=NotAboard recorded=" +
                        $"{recorded[name].Count.ToString(CultureInfo.InvariantCulture)} ({context})");
            }
            foreach (string name in seated)
            {
                if (!recorded.TryGetValue(name, out List<KerbalCareerLogEntry> entries))
                    continue;
                ProtoCrewMember pcm = findMember(name);
                RestoreOutcome outcome = RestoreKerbal(pcm, entries);
                ParsekLog.Info(Tag,
                    $"Restore: '{name}' outcome={outcome} recorded={entries.Count.ToString(CultureInfo.InvariantCulture)} " +
                    $"open={(pcm?.flightLog?.Count ?? 0).ToString(CultureInfo.InvariantCulture)} ({context})");
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static ProtoCrewMember FindRosterMember(string name)
        {
            return HighLogic.CurrentGame?.CrewRoster?[name];
        }
    }
}
