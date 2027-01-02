using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;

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
            var key = new Mark();
            key.Add(rec.PrecHash);
            key.Add(rec.GhostSnapshotHash);
            key.Add(rec.VesselSnapshotHash);
            key.Add(rec.EvaCrewName);
            key.Add(rec.TerminalStateValue == null ? -1 : (long)rec.TerminalStateValue.Value);
            key.Add(rec.TerminalPredicted ? 1 : 0);
            key.Add(rec.TerrainHeightAtEnd);
            key.Add(rec.StartUT);
            key.Add(rec.EndUT);
            key.Add(rec.TerminalOrbitBody);
            key.Add(rec.TerminalOrbitSemiMajorAxis);
            key.Add(rec.TerminalOrbitEccentricity);
            key.Add(rec.StartCrew?.Count ?? 0);
            if (rec.StartCrew != null)
            {
                foreach (KeyValuePair<string, int> crew in rec.StartCrew)
                {
                    key.Add(crew.Key);
                    key.Add(crew.Value);
                }
            }
            key.Add(rec.CrewSeatings?.Count ?? 0);
            for (int i = 0; i < (rec.CrewSeatings?.Count ?? 0); i++)
            {
                key.Add(rec.CrewSeatings[i].UT);
                key.Add(rec.CrewSeatings[i].Seats.Count);
            }
            // What a window says does not change once it is closed.
            key.Add(rec.RouteConnectionWindows?.Count ?? 0);
            for (int i = 0; i < (rec.RouteConnectionWindows?.Count ?? 0); i++)
            {
                key.Add(rec.RouteConnectionWindows[i]?.WindowId);
                key.Add(rec.RouteConnectionWindows[i]?.UndockUT ?? 0);
            }
            key.Add(rec.FlightNotes?.Count ?? 0);
            for (int i = 0; i < (rec.FlightNotes?.Count ?? 0); i++)
            {
                key.Add((long)rec.FlightNotes[i].Kind);
                key.Add(rec.FlightNotes[i].UT);
                key.Add(rec.FlightNotes[i].Value);
            }
            return key.ToString();
        }

        /// <summary>
        /// One number out of many. Every snapshot makes the key of every flight, and a key of text would leave some kilobytes of each to
        /// be tidied; two contents of one flight have the same number once in 10^19.
        /// </summary>
        private struct Mark
        {
            private ulong mixed;

            internal void Add(long value)
            {
                unchecked
                {
                    mixed = (mixed + 0x632BE59BD9B4E019UL ^ (ulong)value) * 0x9E3779B97F4A7C15UL;
                    mixed ^= mixed >> 32;
                }
            }

            internal void Add(double value) => Add(BitConverter.DoubleToInt64Bits(value));

            internal void Add(string text)
            {
                Add((long)(text?.Length ?? -1));
                for (int i = 0; i < (text?.Length ?? 0); i++)
                    Add((long)text[i]);
            }

            public override string ToString() => mixed.ToString("x16", CultureInfo.InvariantCulture);
        }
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
        private readonly Func<string, FlightBody> bodyOf;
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
        internal FlightFactsPass(IEnumerable<Recording> flights, FlightFactsMemory memory, Func<string, FlightBody> bodyOf, Func<string, double> densityOf = null)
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
        internal static FlightFactsWalk Open(Recording rec, Func<string, FlightBody> bodyOf, out FlightFacts facts, Func<string, double> densityOf = null)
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
