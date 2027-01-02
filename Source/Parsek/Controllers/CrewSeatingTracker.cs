using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// Notes on each recorded ship who sits in which seat (<see cref="Recording.CrewSeatings"/>), for
    /// the cabin view of a watched ship alone (owner ruling 2026-12-24). It stands outside the
    /// recorders on purpose: a kerbal who changes seats is an internal change of the ship, so it writes
    /// no recorded event, keeps no idle visit and moves no recording's end. It reads the crew of the
    /// loaded ships about once a second and on the frame after stock reports a changed crew, as
    /// <see cref="ScienceHoldingsTracker"/> reads the science data.
    /// </summary>
    internal sealed class CrewSeatingTracker
    {
        internal const string Tag = "CrewSeats";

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
            checkRequested = true;
            requestFrame = ReadFrameCountCore();
        }

        /// <summary>Called once per flight Update; never throws, so a mod's crew part cannot stop the
        /// rest of it.</summary>
        internal void Tick(RecordingTree tree, FlightRecorder recorder, float now, int frame)
        {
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
                    "Crew seat check failed and was skipped: " + ex.GetType().Name + ": " + ex.Message, 30.0);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void CheckLoadedShips(RecordingTree tree, FlightRecorder recorder)
        {
            bool recording = recorder != null && recorder.IsRecording;
            uint recordedPid = recorder != null ? recorder.RecordingVesselId : 0u;
            List<Vessel> loaded = FlightGlobals.VesselsLoaded;
            for (int i = 0; loaded != null && i < loaded.Count; i++)
            {
                Vessel v = loaded[i];
                if (v == null || v.parts == null || GhostMapPresence.IsGhostOrDroneVessel(v.persistentId)) continue;
                string id = ScienceHoldingsTracker.ResolveRecordingId(tree, recording, recordedPid, v.persistentId);
                if (id != null)
                    Note(tree.Recordings[id], Planetarium.GetUniversalTime(), ReadSeats(v));
            }
        }

        // A kerbal on EVA, or in an outside seat, is a part of its own and sits in no cabin.
        private static List<CabinSeat> ReadSeats(Vessel v)
        {
            var seats = new List<CabinSeat>();
            var names = new List<string>();
            for (int i = 0; i < v.parts.Count; i++)
            {
                Part part = v.parts[i];
                if (part == null || part.protoModuleCrew == null || part.protoModuleCrew.Count == 0 || part.isKerbalEVA())
                    continue;
                foreach (ProtoCrewMember kerbal in part.protoModuleCrew)
                {
                    if (kerbal == null || string.IsNullOrEmpty(kerbal.name)) continue;
                    seats.Add(new CabinSeat { PartPid = part.persistentId, Seat = kerbal.seatIdx, Kerbal = kerbal.name });
                    names.Add(kerbal.name);
                }
            }
            NoteStandIns(seats, names, CrewReservationManager.CrewReplacements);
            return seats;
        }

        /// <summary>Notes beside each stand-in the kerbal it holds the place of, by the rule the ship
        /// snapshots name their crew with.</summary>
        internal static void NoteStandIns(List<CabinSeat> seats, List<string> names,
            IReadOnlyDictionary<string, string> replacements)
        {
            KerbalsModule.ReverseMapCrewNames(names, replacements, null);
            for (int i = 0; i < seats.Count; i++)
                if (!string.Equals(names[i], seats[i].Kerbal, StringComparison.Ordinal))
                    seats[i].StandsInFor = names[i];
        }

        /// <summary>Writes the ship's crew onto its recording when it changed.</summary>
        internal static CrewSeatingChange Note(Recording rec, double ut, List<CabinSeat> seats)
        {
            CrewSeatingChange change = CrewSeatingList.Record(ref rec.CrewSeatings, ut, seats);
            if (change == CrewSeatingChange.Full)
                ParsekLog.WarnRateLimited(Tag, "full:" + rec.RecordingId, string.Format(CultureInfo.InvariantCulture,
                    "Crew seats not recorded: rec={0} already holds {1} layouts", rec.RecordingId,
                    rec.CrewSeatings.Count), 60.0);
            else if (change != CrewSeatingChange.None)
                ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                    "Crew seats {0}: rec={1} vessel='{2}' ut={3:F2} layouts={4} crew={5} [{6}]",
                    change == CrewSeatingChange.Added ? "recorded" : "completed", rec.RecordingId, rec.VesselName, ut,
                    rec.CrewSeatings.Count, seats.Count, Describe(rec.CrewSeatings[rec.CrewSeatings.Count - 1].Seats)));
            return change;
        }

        /// <summary>"Jebediah Kerman part=11 seat=0; Tomlock Kerman part=11 seat=1 for='Jebediah Kerman'; ...".</summary>
        internal static string Describe(List<CabinSeat> seats)
        {
            var words = new List<string>();
            foreach (CabinSeat seat in seats)
                words.Add(string.Format(CultureInfo.InvariantCulture, "{0} part={1} seat={2}{3}",
                    seat.Kerbal, seat.PartPid, seat.Seat,
                    seat.StandsInFor != null ? " for='" + seat.StandsInFor + "'" : ""));
            return string.Join("; ", words.ToArray());
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int ReadFrameCountCore() => UnityEngine.Time.frameCount;
    }
}
