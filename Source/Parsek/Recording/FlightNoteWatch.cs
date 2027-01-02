using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// What the watch takes of the game's physics ticks, for the log: plan R9 allows it 0.05 ms a tick. The longest tick stands by itself, as
    /// it has the time of compiling in it.
    /// </summary>
    internal struct FlightNoteCost
    {
        private int ticks;
        private long all, longest;

        /// <param name="took">In ticks of <see cref="Stopwatch"/>.</param>
        internal void Add(long took)
        {
            ticks++;
            all += took;
            if (took > longest)
                longest = took;
        }

        internal string Line(string recordingId)
        {
            double ms = 1000.0 / Stopwatch.Frequency;
            return string.Format(CultureInfo.InvariantCulture, "Watch cost: rec={0} ticks={1} ms={2:F2} longestMs={3:F3} usEach={4:F1}",
                recordingId, ticks, all * ms, longest * ms, ticks > 1 ? (all - longest) * ms * 1000 / (ticks - 1) : 0);
        }
    }

    /// <summary>The flown ship as the watch asks it. A number that it cannot give now is NaN.</summary>
    internal interface INotedShip
    {
        // Read each physics tick.
        double GForce { get; }
        /// <summary>On the ground, on water or on the launch pad.</summary>
        bool IsDown { get; }
        /// <summary>How fast it comes down, in metres a second.</summary>
        double SinkSpeed { get; }
        /// <summary>The antenna still works on the same transmission.</summary>
        bool IsSending(object antenna);

        // Read a few times a second.
        string World { get; }
        /// <summary>In an orbit that meets neither air nor ground.</summary>
        bool InOrbit { get; }
        int PartCount { get; }
        double Thrust { get; }
        double Antennas { get; }
        double Hottest { get; }
        double Coldest { get; }
        double Pressure { get; }
        double Gravity { get; }
        double Signal { get; }

        /// <summary>Asks the map of the ground, so once a second is enough.</summary>
        double Ore { get; }

        /// <summary>Walks every part: only at a moment that is noted. False when there is nothing to weigh.</summary>
        bool Weigh(out double weight, out double value, out int parts);
    }

    /// <summary>
    /// Decides what of the flown ship is noted, and when (plan R9, section 2, layer 1). No Unity here: <see cref="FlightRecorder"/> ticks it
    /// with the running game behind <see cref="INotedShip"/>, a test with numbers.
    ///
    /// <para>A best is noted once it beats the noted one by <see cref="StepShare"/>; the step doubles each time its kind is full. The exact best
    /// is written by <see cref="Flush"/>. So a flight cut at any date has the best of the part before the cut, to within one step.</para>
    ///
    /// <para>A tick makes no garbage: the recorder runs it at every physics tick of a multiplayer flight.</para>
    /// </summary>
    internal sealed class FlightNoteWatch
    {
        internal const double SlowSeconds = 0.2;
        private const int OreEvery = 5;
        /// <summary>More than the 2% of a shared record's steps: a flight's notes have to stay near 1 KB in the save, and a stage, where a flight is
        /// cut most often, writes the exact bests.</summary>
        internal const double StepShare = 0.1;
        internal const double HoldSeconds = 10;
        /// <summary>The game's word for an orbit jumps back and forth as a burn ends.</summary>
        internal const double OrbitSeconds = 2;
        internal const double GForceSeconds = 1;
        /// <summary>A longer time between two ticks is a time nobody saw.</summary>
        private const double TickGapSeconds = 0.5;
        /// <summary>Of one second, at far more ticks than the game makes.</summary>
        private const int RingSize = 256;
        private static readonly int KindCount = (int)FlightNoteKind.Transmission + 1;

        private readonly double[] best = new double[KindCount];
        private readonly double[] bestUT = new double[KindCount];
        private readonly string[] bestWorld = new string[KindCount];
        private readonly double[] noted = new double[KindCount];
        private readonly double[] share = new double[KindCount];

        private INotedShip ship;
        private Func<FlightNote, bool> write;
        private double lastUT, lastSlowClock;
        private int untilOre;
        private double lastOre;
        private int parts;
        private string world;

        private bool isDown;
        private double downSince, offSince, sinkSpeed;
        private bool landingToWeigh;
        private double orbitSince;
        private bool orbitToWeigh;
        private string orbitWorld;
        private double orbitWeight, orbitValue;
        private int orbitParts;

        // The lowest g-force of the last second: dates and values that only grow, so the first is the lowest.
        private readonly double[] ringUT = new double[RingSize];
        private readonly double[] ringG = new double[RingSize];
        private int ringFirst, ringCount;
        private double aboveSince;

        private struct OpenSend
        {
            internal object Antenna;
            internal double Science;
        }

        private readonly List<OpenSend> sendings = new List<OpenSend>();

        internal bool IsOn => ship != null;
        internal int Written { get; private set; }

        /// <param name="notes">What the recording already has: one that is taken up again goes on from its bests.</param>
        /// <param name="writeNote">Keeps a note; true when its kind was full and was thinned.</param>
        internal void Begin(INotedShip flown, List<FlightNote> notes, Func<FlightNote, bool> writeNote, double ut, bool isLaunch)
        {
            ship = flown;
            write = writeNote;
            Written = 0;
            for (int i = 0; i < KindCount; i++)
            {
                FlightNote? had = FlightNoteList.IsBest((FlightNoteKind)i) ? FlightNoteList.Best(notes, (FlightNoteKind)i) : null;
                best[i] = noted[i] = had?.Value ?? double.NaN;
                bestUT[i] = had?.UT ?? double.NaN;
                bestWorld[i] = had?.World;
                share[i] = StepShare;
            }
            lastUT = ut;
            lastSlowClock = double.NaN;
            untilOre = 0;
            lastOre = double.NaN;
            parts = ship.PartCount;
            world = ship.World;
            isDown = ship.IsDown;
            downSince = ut;
            // One that is off the ground as it begins left it in another recording, or never stood.
            offSince = double.NegativeInfinity;
            sinkSpeed = double.NaN;
            landingToWeigh = false;
            orbitSince = double.NaN;
            orbitToWeigh = false;
            orbitWorld = null;
            orbitWeight = orbitValue = 0;
            orbitParts = 0;
            ringCount = 0;
            sendings.Clear();

            double weight, value;
            int count;
            if (isLaunch && FlightNoteList.Count(notes, FlightNoteKind.LaunchWeight) == 0 && ship.Weigh(out weight, out value, out count))
            {
                Write(FlightNoteKind.LaunchWeight, ut, weight);
                Write(FlightNoteKind.LaunchValue, ut, value);
            }
        }

        internal void End()
        {
            ship = null;
            write = null;
            sendings.Clear();
        }

        /// <param name="clock">Seconds of the player's time: under warp the ship is not read more often.</param>
        internal void Tick(double ut, double clock)
        {
            if (ship == null)
                return;
            double since = ut - lastUT;
            lastUT = ut;

            double g = ship.GForce;
            if (g > best[(int)FlightNoteKind.GForce] || double.IsNaN(best[(int)FlightNoteKind.GForce]))
                HoldG(ut, g, since);
            else
                ringCount = 0;

            if (ship.IsDown != isDown)
                TouchOrLeave(ut);
            if (!isDown)
                sinkSpeed = ship.SinkSpeed;
            for (int i = sendings.Count - 1; i >= 0; i--)
            {
                if (!ship.IsSending(sendings[i].Antenna))
                    sendings.RemoveAt(i);
            }

            if (clock - lastSlowClock < SlowSeconds && clock >= lastSlowClock)
                return;
            lastSlowClock = clock;
            TickSlow(ut);
        }

        private void TickSlow(double ut)
        {
            parts = ship.PartCount;
            world = ship.World;
            if (landingToWeigh && isDown && ut - downSince >= HoldSeconds)
                WeighLanding(ut);

            if (!ship.InOrbit)
            {
                orbitSince = double.NaN;
                orbitToWeigh = false;
            }
            else
            {
                if (double.IsNaN(orbitSince))
                {
                    orbitSince = ut;
                    orbitToWeigh = true;
                }
                if (orbitToWeigh && ut - orbitSince >= OrbitSeconds)
                    WeighOrbit(ut);
            }

            Offer(FlightNoteKind.Thrust, ut, ship.Thrust);
            Offer(FlightNoteKind.Antennas, ut, ship.Antennas);
            Offer(FlightNoteKind.Hottest, ut, ship.Hottest);
            Offer(FlightNoteKind.Coldest, ut, ship.Coldest);
            Offer(FlightNoteKind.Pressure, ut, ship.Pressure);
            Offer(FlightNoteKind.Gravity, ut, ship.Gravity);
            Offer(FlightNoteKind.Signal, ut, ship.Signal);
            if (--untilOre < 0)
            {
                untilOre = OreEvery - 1;
                // A drill that finds nothing stops by itself a moment later, so one look is not enough.
                double ore = ship.Ore;
                Offer(FlightNoteKind.Ore, ut, Math.Min(ore, lastOre));
                lastOre = ore;
            }
        }

        /// <summary>An antenna sent science: one piece of a transmission, which the game pays out piece by piece.</summary>
        internal void Sent(object antenna, double science, double ut)
        {
            if (ship == null || antenna == null || !(science > 0))
                return;
            int at = sendings.FindIndex(s => ReferenceEquals(s.Antenna, antenna));
            var sending = new OpenSend { Antenna = antenna, Science = science + (at >= 0 ? sendings[at].Science : 0) };
            if (at >= 0)
                sendings[at] = sending;
            else
                sendings.Add(sending);
            Offer(FlightNoteKind.Transmission, ut, sending.Science);
        }

        /// <summary>
        /// Writes the exact best of each kind: at a stop, a switch, a stage and a save. A <paramref name="isStop"/> also weighs a ship that is
        /// left before its time in orbit or on the ground is over, unless it has other parts by now: at a dock the game has made one ship of the two.
        /// </summary>
        internal void Flush(double ut, bool isStop)
        {
            if (ship == null)
                return;
            for (int i = (int)FlightNoteKind.GForce; i < KindCount; i++)
            {
                if (!double.IsNaN(best[i]) && best[i] != noted[i])
                    WriteBest(i);
            }
            if (!isStop || ship.PartCount != parts)
                return;
            if (landingToWeigh && isDown && ship.IsDown)
                WeighLanding(ut);
            if (orbitToWeigh && ship.InOrbit)
                WeighOrbit(ut);
        }

        private void TouchOrLeave(double ut)
        {
            isDown = !isDown;
            if (!isDown)
            {
                offSince = ut;
                return;
            }
            downSince = ut;
            if (ut - offSince < HoldSeconds)
                return;
            landingToWeigh = true;
            if (sinkSpeed > 0)
                Write(FlightNoteKind.Touchdown, ut, sinkSpeed);
        }

        private void WeighLanding(double ut)
        {
            landingToWeigh = false;
            double weight, value;
            int count;
            if (ship.Weigh(out weight, out value, out count))
                Write(FlightNoteKind.LandedWeight, ut, weight);
        }

        /// <summary>A ship that leaves an orbit and comes back into one is noted again only round another world, or when it has more than before.</summary>
        private void WeighOrbit(double ut)
        {
            orbitToWeigh = false;
            double weight, value;
            int count;
            if (!ship.Weigh(out weight, out value, out count))
                return;
            if (world == orbitWorld && weight <= orbitWeight && value <= orbitValue && count <= orbitParts)
                return;
            orbitWorld = world;
            orbitWeight = weight;
            orbitValue = value;
            orbitParts = count;
            Write(FlightNoteKind.OrbitWeight, ut, weight);
            Write(FlightNoteKind.OrbitValue, ut, value);
            Write(FlightNoteKind.OrbitParts, ut, count);
        }

        /// <summary>Called while the g-force is above the best one alone.</summary>
        private void HoldG(double ut, double g, double since)
        {
            if (ringCount > 0 && (since <= 0 || since > TickGapSeconds || ringCount == RingSize))
                ringCount = 0;
            if (ringCount == 0)
            {
                ringFirst = 0;
                aboveSince = ut;
            }
            while (ringCount > 0 && ringG[(ringFirst + ringCount - 1) % RingSize] >= g)
                ringCount--;
            int next = (ringFirst + ringCount) % RingSize;
            ringUT[next] = ut;
            ringG[next] = g;
            ringCount++;
            // By half a tick, as the dates of ticks do not add up to whole seconds.
            while (ringCount > 1 && ringUT[ringFirst] < ut - GForceSeconds - 0.01)
            {
                ringFirst = (ringFirst + 1) % RingSize;
                ringCount--;
            }
            if (ut - aboveSince >= GForceSeconds)
                Offer(FlightNoteKind.GForce, ut, ringG[ringFirst]);
        }

        private void Offer(FlightNoteKind kind, double ut, double value)
        {
            int i = (int)kind;
            if (!(value > 0) || !FlightNoteList.Beats(kind, value, best[i]))
                return;
            best[i] = value;
            bestUT[i] = ut;
            bestWorld[i] = world;
            if (double.IsNaN(noted[i]) || Math.Abs(value - noted[i]) >= Math.Max(share[i] * noted[i], Grain(kind)))
                WriteBest(i);
        }

        /// <summary>A smaller step than this is not worth a note.</summary>
        private static double Grain(FlightNoteKind kind)
        {
            switch (kind)
            {
                case FlightNoteKind.GForce: return 0.5;
                case FlightNoteKind.Thrust: return 10;
                case FlightNoteKind.Hottest: case FlightNoteKind.Coldest: return 20;
                case FlightNoteKind.Pressure: return 5;
                case FlightNoteKind.Gravity: return 0.5;
                case FlightNoteKind.Signal: return 1e6;
                case FlightNoteKind.Ore: return 0.005;
                case FlightNoteKind.Transmission: return 1;
                default: return 0;
            }
        }

        private void WriteBest(int i)
        {
            noted[i] = best[i];
            Written++;
            if (write(FlightNote.Of((FlightNoteKind)i, bestUT[i], best[i], bestWorld[i])))
                share[i] *= 2;
        }

        private void Write(FlightNoteKind kind, double ut, double value)
        {
            Written++;
            write(FlightNote.Of(kind, ut, value, world));
        }
    }
}
