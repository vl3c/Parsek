using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// Notes on a recorded ship each kerbal who was taken out of it alive and put nowhere else
    /// (<see cref="Recording.CrewTakenOutAlive"/>), so that he does not read as lost: the crew end states
    /// know only who sits in the ship at its start and at its end. Stock never does this; crew mods do
    /// (Crew Manifest on the ground, Ship Manifest in orbit too). It reads the crew of the loaded ships
    /// about once a second, which is what finds the removal: neither mod fires stock's crew event. A
    /// reported change is read on the next frame, as <see cref="CrewSeatingTracker"/> does.
    /// <para>
    /// Stock 1.12.5: <c>Part.RemoveCrewmember</c> sets the kerbal Available, and every stock move (EVA,
    /// boarding, transfer) seats him again in the same call, which makes him Assigned. A kerbal who
    /// died is Dead or Missing. So a kerbal who is gone, Available and aboard no ship was taken out.
    /// </para>
    /// </summary>
    internal sealed class CrewTakenOutTracker
    {
        internal const string Tag = "CrewTakenOut";

        /// <summary>A kerbal aboard: his own name, and the name the crew end states know him by.</summary>
        internal struct CrewAboard
        {
            internal string RosterName;
            internal string Owner;
        }

        // The crew each ship had at the last look, by recording id.
        private readonly Dictionary<string, List<CrewAboard>> lastCrew =
            new Dictionary<string, List<CrewAboard>>(StringComparer.Ordinal);
        private RecordingTree lastTree;
        private float nextCheckAt;
        private bool checkRequested;
        private int requestFrame = -1;
        private bool subscribed;

        internal void Subscribe()
        {
            if (subscribed) return;
            GameEvents.onVesselCrewWasModified.Add(OnVesselCrewWasModified);
            subscribed = true;
            ParsekLog.Verbose(Tag, "Subscribed to crew changes");
        }

        internal void Unsubscribe()
        {
            if (!subscribed) return;
            GameEvents.onVesselCrewWasModified.Remove(OnVesselCrewWasModified);
            subscribed = false;
            ParsekLog.Verbose(Tag, "Unsubscribed from crew changes");
        }

        private void OnVesselCrewWasModified(Vessel v)
        {
            if (v == null || GhostMapPresence.IsGhostOrDroneVessel(v.persistentId)) return;
            RequestCheck();
        }

        /// <summary>Looks at the crew on the next frame: a supported mod's own crew method ran
        /// (<see cref="ModCrewScope"/>), which stock is not told about.</summary>
        internal void RequestCheck()
        {
            checkRequested = true;
            requestFrame = ReadFrameCountCore();
        }

        /// <summary>Called once per flight Update; never throws, so a mod's crew part cannot stop the
        /// rest of it.</summary>
        internal void Tick(RecordingTree tree, FlightRecorder recorder, float now, int frame)
        {
            if (!ReferenceEquals(tree, lastTree))
            {
                lastCrew.Clear();
                lastTree = tree;
            }
            if (tree == null) return;
            if (!ScienceHoldingsTracker.ShouldCheck(checkRequested, requestFrame, frame, now, nextCheckAt)) return;
            checkRequested = false;
            nextCheckAt = now + ScienceHoldingsTracker.CheckIntervalSeconds;
            try
            {
                CheckLoadedShips(tree, recorder);
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited(Tag, "tick-failed:" + ex.GetType().Name,
                    "Taken-out crew check failed and was skipped: " + ex.GetType().Name + ": " + ex.Message, 30.0);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void CheckLoadedShips(RecordingTree tree, FlightRecorder recorder)
        {
            bool recording = recorder != null && recorder.IsRecording;
            uint recordedPid = recorder != null ? recorder.RecordingVesselId : 0u;
            List<Vessel> loaded = FlightGlobals.VesselsLoaded;
            for (int i = 0; loaded != null && i < loaded.Count; i++)
            {
                Vessel v = loaded[i];
                if (v == null || v.parts == null || GhostMapPresence.IsGhostOrDroneVessel(v.persistentId)) continue;
                string id = ScienceHoldingsTracker.ResolveRecordingId(tree, recording, recordedPid, v.persistentId);
                if (id == null) continue;
                List<CrewAboard> now = ReadCrew(v);
                lastCrew.TryGetValue(id, out List<CrewAboard> before);
                Note(tree.Recordings[id], Planetarium.GetUniversalTime(), before, now, IsAliveAndAboardNoShip);
                lastCrew[id] = now;
            }
        }

        private static List<CrewAboard> ReadCrew(Vessel v)
        {
            var names = new List<string>();
            for (int i = 0; i < v.parts.Count; i++)
            {
                Part part = v.parts[i];
                if (part == null || part.protoModuleCrew == null) continue;
                foreach (ProtoCrewMember kerbal in part.protoModuleCrew)
                    if (kerbal != null && !string.IsNullOrEmpty(kerbal.name))
                        names.Add(kerbal.name);
            }
            var owners = new List<string>(names);
            KerbalsModule.ReverseMapCrewNames(owners, CrewReservationManager.CrewReplacements, null);
            var crew = new List<CrewAboard>(names.Count);
            for (int i = 0; i < names.Count; i++)
                crew.Add(new CrewAboard { RosterName = names[i], Owner = owners[i] });
            return crew;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsAliveAndAboardNoShip(string rosterName)
        {
            KerbalRoster roster = HighLogic.CurrentGame?.CrewRoster;
            ProtoCrewMember kerbal = roster != null && roster.Exists(rosterName) ? roster[rosterName] : null;
            if (kerbal == null || kerbal.rosterStatus != ProtoCrewMember.RosterStatus.Available) return false;
            List<Vessel> all = FlightGlobals.Vessels;
            for (int i = 0; all != null && i < all.Count; i++)
            {
                Vessel v = all[i];
                if (v == null || GhostMapPresence.IsGhostOrDroneVessel(v.persistentId)) continue;
                List<ProtoCrewMember> crew = v.GetVesselCrew();
                for (int c = 0; crew != null && c < crew.Count; c++)
                    if (crew[c] != null && string.Equals(crew[c].name, rosterName, StringComparison.Ordinal))
                        return false;
            }
            return true;
        }

        /// <summary>
        /// Compares two looks at a ship's crew. A kerbal who is gone, and whose place nobody took, goes
        /// on the recording's list when <paramref name="isFree"/> says he is alive and aboard no ship;
        /// a kerbal on the list who is aboard again comes off it. A swap of a held kerbal for his
        /// stand-in changes nobody's fate: the place is still taken.
        /// </summary>
        internal static void Note(Recording rec, double ut, List<CrewAboard> before, List<CrewAboard> now,
            Func<string, bool> isFree)
        {
            if (rec == null || now == null) return;
            if (rec.CrewTakenOutAlive != null)
                foreach (CrewAboard kerbal in now)
                    if (CrewTakenOutList.Remove(ref rec.CrewTakenOutAlive, kerbal.Owner)
                        || CrewTakenOutList.Remove(ref rec.CrewTakenOutAlive, kerbal.RosterName))
                        ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                            "Aboard again: kerbal='{0}' rec={1} vessel='{2}' ut={3:F2}",
                            kerbal.RosterName, rec.RecordingId, rec.VesselName, ut));

            for (int i = 0; i < (before?.Count ?? 0); i++)
            {
                CrewAboard gone = before[i];
                if (IsAboard(now, gone)) continue;
                bool free = isFree(gone.RosterName);
                if (!free)
                {
                    ParsekLog.Verbose(Tag, string.Format(CultureInfo.InvariantCulture,
                        "Left the ship, not taken out: kerbal='{0}' rec={1} ut={2:F2} (dead, or aboard another ship)",
                        gone.RosterName, rec.RecordingId, ut));
                    continue;
                }
                bool standIn = !string.Equals(gone.RosterName, gone.Owner, StringComparison.Ordinal);
                if (CrewTakenOutList.Add(ref rec.CrewTakenOutAlive, new CrewTakenOut
                    { UT = ut, Kerbal = gone.Owner, StandIn = standIn ? gone.RosterName : null }))
                    ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                        "Taken out alive: kerbal='{0}' place of='{1}' rec={2} vessel='{3}' ut={4:F2} aboard={5}",
                        gone.RosterName, gone.Owner, rec.RecordingId, rec.VesselName, ut, now.Count));
            }
        }

        private static bool IsAboard(List<CrewAboard> crew, CrewAboard kerbal)
        {
            foreach (CrewAboard other in crew)
                if (string.Equals(other.RosterName, kerbal.RosterName, StringComparison.Ordinal)
                    || string.Equals(other.Owner, kerbal.Owner, StringComparison.Ordinal))
                    return true;
            return false;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int ReadFrameCountCore() => UnityEngine.Time.frameCount;
    }
}
