using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>A body of the running game, as far as the reading of a flight needs it.</summary>
    internal struct FlightBody
    {
        internal string Name;
        /// <summary>The body it goes around; null for the sun.</summary>
        internal string Around;
        internal double Radius;
        internal double GravParameter;
        /// <summary>Of one turn about its axis against the stars, in seconds.</summary>
        internal double RotationSeconds;
        /// <summary>0 with no air.</summary>
        internal double AirHeight;
        /// <summary>How far its pull reaches; +Infinity for the sun.</summary>
        internal double SphereRadius;
        internal bool HasGround;
        internal bool HasSea;
        /// <summary>Its own way round <see cref="Around"/>.</summary>
        internal OrbitSegment Orbit;
    }

    /// <summary>What the recorder said of a sample: it is late by up to three seconds at a touch of the ground and at a start.</summary>
    internal enum SampleLabel
    {
        /// <summary>Landed or splashed.</summary>
        Down,
        /// <summary>The same, and it stood still.</summary>
        Still,
        Air,
        Space,
        /// <summary>A flight of a build that did not save it.</summary>
        Unknown,
    }

    /// <summary>One moment of a flight, freed of what is not true of the ship.</summary>
    internal struct FlightSample
    {
        internal FlightPlace Place;
        internal FlightBody Body;
        internal SampleLabel Label;
        /// <summary>The height of the ground right below, below 0 for the floor of a sea; NaN when it was not saved.</summary>
        internal double GroundHeight;
        /// <summary>Nothing may be measured from the sample before to this one: another way of saving, a jump, a part that broke off.</summary>
        internal bool IsNewStart;
        /// <summary>Metres a second over the ground since the sample half a second or more ago; NaN when it cannot be told now.</summary>
        internal double GroundSpeed;
        /// <summary>The same, upward.</summary>
        internal double ClimbSpeed;
        /// <summary>The same, against the stars.</summary>
        internal double OrbitSpeed;
        /// <summary>A path from the last places, as a ship on rails would go on; only with <see cref="OrbitSpeed"/>.</summary>
        internal Vector3d OrbitPosition, OrbitVelocity;

        internal double UT => Place.UT;

        /// <summary>Above the ground or the sea; NaN when the ground is not known.</summary>
        internal double Above => Place.Altitude - (Body.HasSea ? Math.Max(0, GroundHeight) : GroundHeight);
        internal bool IsDown => Label == SampleLabel.Down || Label == SampleLabel.Still;
    }

    /// <summary>A time on rails.</summary>
    internal struct FlightOrbit
    {
        internal double FromUT;
        internal double UntilUT;
        internal FlightBody Body;
        internal OrbitSegment Elements;

        internal double PeriapsisRadius => Elements.semiMajorAxis * (1 - Elements.eccentricity);
        /// <summary>+Infinity for a path that leaves.</summary>
        internal double ApoapsisRadius => Elements.eccentricity < 1 ? Elements.semiMajorAxis * (1 + Elements.eccentricity) : double.PositiveInfinity;

        /// <summary>As stock names a ship ORBITING (decompiled <c>Vessel.updateSituation</c>).</summary>
        internal static bool IsStable(FlightBody body, double periapsisRadius, double apoapsisRadius, double margin)
        {
            return apoapsisRadius > 0 && apoapsisRadius < body.SphereRadius && periapsisRadius - body.Radius >= body.AirHeight + margin;
        }

        internal bool Stable => IsStable(Body, PeriapsisRadius, ApoapsisRadius, 0);
    }

    /// <summary>
    /// One measure of a flight. All of them share one walk over it: a new measure is a new reader, and the walk does not change. At one
    /// date the events come before the sample.
    /// </summary>
    internal abstract class FlightReader
    {
        protected FlightRead Read { get; private set; }
        protected FlightFacts Facts => Read.Facts;

        internal void Begin(FlightRead read)
        {
            Read = read;
            OnBegin();
        }

        protected virtual void OnBegin() { }

        /// <summary><see cref="FlightRead.Craft"/> has it already.</summary>
        internal virtual void Event(PartEvent happened) { }
        internal virtual void Sample(ref FlightSample sample) { }
        internal virtual void Orbit(ref FlightOrbit orbit) { }
        internal virtual void End() { }
    }

    /// <summary>What the readers of one flight share.</summary>
    internal sealed class FlightRead
    {
        internal Recording Rec;
        internal FlightFacts Facts;
        internal FlightCraft Craft;
        internal Func<string, FlightBody?> BodyOf;
        /// <summary>Tonnes of one unit of a resource, NaN for one the game does not have; null where nobody can say.</summary>
        internal Func<string, double> DensityOf;
    }

    /// <summary>
    /// Goes over one recording once and hands clean samples to the readers, so that no reader has to know the traps: the saved velocity
    /// does not say whether it is over the ground or against the stars, so speeds come from the places; a stretch saved relative to another
    /// ship has its own true places beside, or is a gap; a time on rails is its orbit, not the samples in it; what Parsek predicted is
    /// left out.
    /// </summary>
    internal sealed class FlightFactsWalk
    {
        /// <summary>Of the places that a speed is taken from. Shorter times turn a shift of a few centimetres into a speed.</summary>
        private const double SpeedSeconds = 0.5;
        /// <summary>A longer way between two samples says little of the speed, which the orbit tells better.</summary>
        private const double LongestSpeedSeconds = 30;
        private const double JumpMetres = 1;
        /// <summary><see cref="TrajectoryPoint.flags"/>: taken at a split or a dock, where the middle of the ship shifts.</summary>
        private const byte StructuralFlag = 1;

        private readonly FlightRead read;
        private readonly IReadOnlyList<FlightReader> readers;
        private readonly List<PartEvent> events;
        private readonly IList<TrackSection> sections;
        private int nextEvent, section = -1, at;
        private List<TrajectoryPoint> frames;
        private SampleLabel label;
        private FlightBody body;
        private bool isBodyKnown, isNewStart = true, isFinished;
        private double lastUT = double.NegativeInfinity;
        private FlightPlace from;
        private bool hasFrom;
        private TrackSection? before;

        internal int Samples { get; private set; }

        internal FlightFactsWalk(FlightRead read, IReadOnlyList<FlightReader> readers)
        {
            this.read = read;
            this.readers = readers;
            events = new List<PartEvent>(read.Rec.PartEvents ?? new List<PartEvent>());
            for (int i = 1; i < events.Count; i++)
            {
                if (events[i].ut < events[i - 1].ut)
                {
                    SortByDate(events);
                    break;
                }
            }
            sections = read.Rec.TrackSections != null && read.Rec.TrackSections.Count > 0 ? read.Rec.TrackSections : null;
            foreach (FlightReader reader in readers)
                reader.Begin(read);
        }

        // In place would mix up what happened at one date.
        private static void SortByDate(List<PartEvent> list)
        {
            var order = new List<KeyValuePair<int, PartEvent>>();
            for (int i = 0; i < list.Count; i++)
                order.Add(new KeyValuePair<int, PartEvent>(i, list[i]));
            order.Sort((a, b) => a.Value.ut != b.Value.ut ? a.Value.ut.CompareTo(b.Value.ut) : a.Key.CompareTo(b.Key));
            for (int i = 0; i < list.Count; i++)
                list[i] = order[i].Value;
        }

        /// <summary>Reads on for so many samples; false when the flight is read.</summary>
        internal bool Step(int samples)
        {
            for (int i = 0; i < samples && !isFinished; i++)
            {
                if (frames != null && at < frames.Count)
                    Sample(frames[at++]);
                else if (!NextSection())
                    Finish();
            }
            return !isFinished;
        }

        private void Finish()
        {
            isFinished = true;
            EventsUntil(double.PositiveInfinity);
            foreach (FlightReader reader in readers)
                reader.End();
        }

        private bool NextSection()
        {
            frames = null;
            at = 0;
            section++;
            if (sections == null)
                return section == 0 && OpenWithoutSections();
            if (section >= sections.Count)
                return false;
            TrackSection now = sections[section];
            if (now.source == TrackSectionSource.Predicted)
                return true;
            label = LabelOf(now.environment);
            if (now.referenceFrame == ReferenceFrame.OrbitalCheckpoint)
                Orbits(now.checkpoints, now.startUT, now.endUT);
            else
            {
                frames = now.referenceFrame == ReferenceFrame.Relative ? now.bodyFixedFrames : now.frames;
                if (before == null || before.Value.source != now.source || before.Value.referenceFrame != now.referenceFrame || now.boundaryDiscontinuityMeters > JumpMetres)
                    isNewStart = true;
                before = now;
            }
            return true;
        }

        // Few flights have none, and nothing says then what was ground and what was air.
        private bool OpenWithoutSections()
        {
            label = SampleLabel.Unknown;
            frames = read.Rec.Points;
            Orbits(read.Rec.OrbitSegments, double.NegativeInfinity, double.PositiveInfinity);
            lastUT = double.NegativeInfinity;
            return true;
        }

        private static SampleLabel LabelOf(SegmentEnvironment environment)
        {
            switch (environment)
            {
                case SegmentEnvironment.SurfaceMobile: return SampleLabel.Down;
                case SegmentEnvironment.SurfaceStationary: return SampleLabel.Still;
                case SegmentEnvironment.Atmospheric:
                case SegmentEnvironment.Approach: return SampleLabel.Air;
                default: return SampleLabel.Space;
            }
        }

        private void EventsUntil(double ut)
        {
            for (; nextEvent < events.Count && events[nextEvent].ut <= ut; nextEvent++)
            {
                PartEvent happened = events[nextEvent];
                read.Craft.Apply(happened);
                foreach (FlightReader reader in readers)
                    reader.Event(happened);
            }
        }

        private bool EnterBody(string name)
        {
            if (isBodyKnown && body.Name == name)
                return true;
            FlightBody? entered = name == null ? null : read.BodyOf(name);
            isBodyKnown = entered != null;
            isNewStart = true;
            if (isBodyKnown)
                body = entered.Value;
            return isBodyKnown;
        }

        private void Orbits(List<OrbitSegment> paths, double fromUT, double untilUT)
        {
            foreach (OrbitSegment path in paths ?? new List<OrbitSegment>())
            {
                double start = Math.Max(path.startUT, fromUT), end = Math.Min(path.endUT, untilUT);
                if (path.isPredicted || !(end > start) || end <= lastUT || !EnterBody(path.bodyName) || double.IsNaN(path.semiMajorAxis + path.eccentricity))
                    continue;
                EventsUntil(start);
                var orbit = new FlightOrbit { FromUT = start, UntilUT = end, Body = body, Elements = path };
                Samples++;
                foreach (FlightReader reader in readers)
                    reader.Orbit(ref orbit);
                lastUT = end;
                isNewStart = true;
            }
        }

        private void Sample(TrajectoryPoint point)
        {
            // Two sections that meet both have the sample they meet at.
            if (!(point.ut >= lastUT) || !EnterBody(point.bodyName))
                return;
            EventsUntil(point.ut);
            lastUT = point.ut;
            Samples++;
            var sample = new FlightSample
            {
                Place = new FlightPlace { UT = point.ut, Latitude = point.latitude, Longitude = point.longitude, Altitude = point.altitude },
                Body = body, Label = label, GroundHeight = point.altitude - point.recordedGroundClearance,
                GroundSpeed = double.NaN, ClimbSpeed = double.NaN, OrbitSpeed = double.NaN,
                IsNewStart = isNewStart || (point.flags & StructuralFlag) != 0,
            };
            isNewStart = false;
            Measure(ref sample);
            foreach (FlightReader reader in readers)
                reader.Sample(ref sample);
        }

        private void Measure(ref FlightSample sample)
        {
            double seconds = sample.UT - from.UT;
            if (!hasFrom || sample.IsNewStart || seconds > LongestSpeedSeconds)
            {
                hasFrom = true;
                from = sample.Place;
                return;
            }
            if (seconds < SpeedSeconds)
                return;
            Vector3d a = At(from, 0), b = At(sample.Place, 0);
            sample.GroundSpeed = (b - a).magnitude / seconds;
            sample.ClimbSpeed = (sample.Place.Altitude - from.Altitude) / seconds;
            // The world turned under it meanwhile.
            Vector3d c = At(sample.Place, sample.Body.RotationSeconds == 0 ? 0 : 360 * seconds / sample.Body.RotationSeconds);
            sample.OrbitVelocity = (c - a) / seconds;
            sample.OrbitPosition = (c + a) / 2;
            sample.OrbitSpeed = sample.OrbitVelocity.magnitude;
            from = sample.Place;
        }

        private Vector3d At(FlightPlace place, double eastDegrees)
        {
            const double toRadians = Math.PI / 180;
            double north = place.Latitude * toRadians, east = (place.Longitude + eastDegrees) * toRadians, r = body.Radius + place.Altitude;
            return new Vector3d(r * Math.Cos(north) * Math.Cos(east), r * Math.Cos(north) * Math.Sin(east), r * Math.Sin(north));
        }
    }
}
