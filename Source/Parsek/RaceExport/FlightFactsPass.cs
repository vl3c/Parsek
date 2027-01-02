using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Parsek
{
    /// <summary>
    /// The facts of every flight that was read, for as long as the game runs. Of a flight that changed they are read again: its key holds
    /// everything the readers look at, the samples by the hash of their file.
    /// </summary>
    internal sealed class FlightFactsMemory
    {
        private struct Entry
        {
            internal string Key;
            internal FlightFacts Facts;
        }

        private readonly Dictionary<string, Entry> byId = new Dictionary<string, Entry>(StringComparer.Ordinal);

        internal int Count => byId.Count;

        /// <summary>Null for a flight that was not read, or that could not be.</summary>
        internal FlightFacts Of(string recordingId)
        {
            Entry entry;
            return recordingId != null && byId.TryGetValue(recordingId, out entry) ? entry.Facts : null;
        }

        internal bool Knows(string recordingId, string key)
        {
            Entry entry;
            return byId.TryGetValue(recordingId, out entry) && entry.Key == key;
        }

        /// <param name="facts">Null for a flight that cannot be read as it is now.</param>
        internal void Keep(string recordingId, string key, FlightFacts facts) => byId[recordingId] = new Entry { Key = key, Facts = facts };

        /// <summary>
        /// What the facts of a recording hang on besides its name: a field that a reader looks at and that is not here leaves old facts
        /// standing when it changes.
        /// </summary>
        internal static string KeyOf(Recording rec)
        {
            var ic = CultureInfo.InvariantCulture;
            var key = new StringBuilder(160);
            key.Append(rec.PrecHash).Append('|').Append(rec.GhostSnapshotHash).Append('|').Append(rec.VesselSnapshotHash).Append('|').Append(rec.EvaCrewName)
                .Append('|').Append(rec.TerminalStateValue == null ? "-" : ((int)rec.TerminalStateValue.Value).ToString(ic)).Append(rec.TerminalPredicted ? "p" : "")
                .Append('|').Append(Bits(rec.TerrainHeightAtEnd)).Append('|').Append(Bits(rec.StartUT)).Append('|').Append(Bits(rec.EndUT))
                .Append('|').Append(rec.TerminalOrbitBody).Append(' ').Append(Bits(rec.TerminalOrbitSemiMajorAxis)).Append(' ').Append(Bits(rec.TerminalOrbitEccentricity));
            foreach (KeyValuePair<string, int> crew in rec.StartCrew ?? new Dictionary<string, int>())
                key.Append('|').Append(crew.Key).Append(crew.Value.ToString(ic));
            foreach (CrewSeating seating in rec.CrewSeatings ?? new List<CrewSeating>())
                key.Append('|').Append(Bits(seating.UT)).Append(' ').Append(seating.Seats.Count.ToString(ic));
            // What a window says does not change once it is closed.
            foreach (RouteConnectionWindow window in rec.RouteConnectionWindows ?? new List<RouteConnectionWindow>())
                key.Append('|').Append(window?.WindowId).Append(' ').Append(Bits(window?.UndockUT ?? 0));
            foreach (FlightNote note in rec.FlightNotes ?? new List<FlightNote>())
                key.Append('|').Append(((int)note.Kind).ToString(ic)).Append(' ').Append(Bits(note.UT)).Append(' ').Append(Bits(note.Value));
            return key.ToString();
        }

        /// <summary>A number as it is held: every snapshot makes the key of every flight, and to write digits takes ten times as long.</summary>
        internal static string Bits(double value) => BitConverter.DoubleToInt64Bits(value).ToString("x", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Reads the flights that are not in the memory yet, 500 samples a step, each once. The caller takes as many steps in a frame as it has
    /// time for. A flight that cannot be read has no facts and one log line, and holds nothing up.
    /// </summary>
    internal sealed class FlightFactsPass
    {
        private const string Tag = "RaceStats";
        internal const int StepSamples = 500;

        private readonly Queue<Recording> waiting = new Queue<Recording>();
        private readonly FlightFactsMemory memory;
        private readonly Func<string, FlightBody?> bodyOf;
        private readonly Func<string, double> densityOf;
        private readonly Stopwatch clock = new Stopwatch();
        private FlightFactsWalk walk;
        private FlightFacts reading;
        private string readingKey;
        private int known, notWritten, read, failed, samples, steps;
        private double longestMs, allMs;
        private bool logged;

        /// <param name="flights">The ones that are shown, and no others: <see cref="EffectiveState.ComputeERS"/>.</param>
        /// <param name="densityOf"><see cref="FlightRead.DensityOf"/>.</param>
        internal FlightFactsPass(IEnumerable<Recording> flights, FlightFactsMemory memory, Func<string, FlightBody?> bodyOf, Func<string, double> densityOf = null)
        {
            this.densityOf = densityOf;
            this.memory = memory;
            this.bodyOf = bodyOf;
            foreach (Recording rec in flights)
            {
                // Its hash is the one of the file, not of what is in memory now.
                if (rec.FilesDirty)
                    notWritten++;
                else if (memory.Knows(rec.RecordingId, FlightFactsMemory.KeyOf(rec)))
                    known++;
                else
                    waiting.Enqueue(rec);
            }
        }

        /// <summary>One step; false when there is nothing left to read.</summary>
        internal bool Step()
        {
            if (waiting.Count == 0)
            {
                LogOnce();
                return false;
            }
            clock.Reset();
            clock.Start();
            Recording rec = waiting.Peek();
            try
            {
                if (ReadOn(rec))
                    waiting.Dequeue();
            }
            // A damaged flight must not keep the others from being read.
            catch (Exception fault)
            {
                waiting.Dequeue();
                Fail(rec, fault.GetType().Name + ": " + fault.Message);
            }
            double ms = clock.Elapsed.TotalMilliseconds;
            longestMs = Math.Max(longestMs, ms);
            allMs += ms;
            steps++;
            return true;
        }

        private bool ReadOn(Recording rec)
        {
            if (walk == null)
            {
                string reason = rec.FilesDirty ? "changed-while-it-waited" : WhyNot(rec);
                if (reason != null)
                {
                    Fail(rec, reason);
                    return true;
                }
                readingKey = FlightFactsMemory.KeyOf(rec);
                walk = Open(rec, bodyOf, out reading, densityOf);
                return false;
            }
            // Flown on, cut or joined since it was opened.
            if (rec.FilesDirty || FlightFactsMemory.KeyOf(rec) != readingKey)
            {
                Fail(rec, "changed-while-it-was-read");
                return true;
            }
            if (walk.Step(StepSamples))
                return false;
            memory.Keep(rec.RecordingId, readingKey, reading);
            samples += walk.Samples;
            read++;
            walk = null;
            return true;
        }

        private static string WhyNot(Recording rec)
        {
            return rec.SidecarLoadFailed ? "its-files-did-not-load"
                : (rec.Points == null || rec.Points.Count == 0) && (rec.TrackSections == null || rec.TrackSections.Count == 0)
                    && (rec.OrbitSegments == null || rec.OrbitSegments.Count == 0) ? "no-samples" : null;
        }

        private void Fail(Recording rec, string reason)
        {
            walk = null;
            failed++;
            // Read again only when something of it changes.
            memory.Keep(rec.RecordingId, FlightFactsMemory.KeyOf(rec), null);
            ParsekLog.VerboseRateLimited(Tag, "unread " + rec.RecordingId + reason, "flight not read: rec=" + rec.RecordingId + " reason=" + reason);
        }

        private void LogOnce()
        {
            if (logged)
                return;
            logged = true;
            if (read + failed + notWritten == 0)
                return;
            ParsekLog.Verbose(Tag, string.Format(CultureInfo.InvariantCulture,
                "flights read: read={0} failed={1} known={2} notWritten={3} samples={4} steps={5} ms={6:F1} longestStepMs={7:F1}",
                read, failed, known, notWritten, samples, steps, allMs, longestMs));
        }

        /// <summary>A walk over a recording that fills the facts.</summary>
        internal static FlightFactsWalk Open(Recording rec, Func<string, FlightBody?> bodyOf, out FlightFacts facts, Func<string, double> densityOf = null)
        {
            facts = new FlightFacts
            {
                RecordingId = rec.RecordingId, StartUT = rec.StartUT, EndUT = rec.EndUT, Ending = EndingOf(rec.TerminalStateValue), EndingIsPredicted = rec.TerminalPredicted,
            };
            return new FlightFactsWalk(new FlightRead { Rec = rec, Facts = facts, Craft = new FlightCraft(rec), BodyOf = bodyOf, DensityOf = densityOf }, new FlightReader[]
            {
                new FlightStretchReader(), new FlightWorldReader(), new FlightSpeedReader(), new FlightSunReader(), new FlightAirReader(), new FlightPartReader(),
                new FlightHandoverReader(), new FlightNoteReader(),
            });
        }

        private static FlightEnding EndingOf(TerminalState? state)
        {
            switch (state)
            {
                case TerminalState.Landed: return FlightEnding.Landed;
                case TerminalState.Splashed: return FlightEnding.Splashed;
                case TerminalState.Orbiting: return FlightEnding.Orbiting;
                case TerminalState.SubOrbital: return FlightEnding.SubOrbital;
                case TerminalState.Destroyed: return FlightEnding.Destroyed;
                case TerminalState.Recovered: return FlightEnding.Recovered;
                case TerminalState.Docked: return FlightEnding.Docked;
                case TerminalState.Boarded: return FlightEnding.Boarded;
                default: return FlightEnding.Open;
            }
        }
    }
}
