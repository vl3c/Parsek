using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// What one launch flies differently from the path it has without this, put on last of all: its first coast from a real
    /// station (<see cref="StationLeaveCoast"/>), or the way over to a path that is another one since a station was moved
    /// (<see cref="PathCrossOver"/>). The flight scene and every surface of the map read it the same way: orbits, samples and
    /// views of what is flown without it, each made once.
    /// </summary>
    internal abstract class LaunchPathChange
    {
        protected static readonly TrajectoryMath.AxisTurn NoTurn = TrajectoryMath.AxisTurn.About(new Vector3d(0.0, 0.0, 1.0), 0.0);

        // One answer per list, so that every reader of a frame gets the same object.
        private readonly List<KeyValuePair<List<OrbitSegment>, List<OrbitSegment>>> orbitsMade =
            new List<KeyValuePair<List<OrbitSegment>, List<OrbitSegment>>>();
        private const int ListsKept = 6;

        /// <summary>The changed list; null when <paramref name="drawn"/> is not a list this starts from.</summary>
        protected abstract List<OrbitSegment> Changed(List<OrbitSegment> drawn);

        /// <summary>The changed coasts alone, of the list <see cref="Changed"/> gives for <paramref name="drawn"/>.</summary>
        protected abstract List<OrbitSegment> OwnCoasts(List<OrbitSegment> drawn);

        protected abstract long PathKey { get; }

        /// <summary>The samples of what is flown on the changed path; null for what stays as it is.</summary>
        protected abstract void Place(
            List<TrackSection> flown, List<TrajectoryPoint> flat, List<OrbitSegment> orbits,
            out List<TrackSection> sections, out List<TrajectoryPoint> points);

        /// <summary>Whether the ship is moved on its samples alone: its recording has no orbit the change is on.</summary>
        protected virtual bool MovesSamplesAlone => false;

        /// <summary>Puts the orbit <paramref name="circles"/> that the ship circles on while its recorded time stands at
        /// <paramref name="atUT"/>, and the one <paramref name="leftOn"/> by which its place is told that it is drawn at then, where
        /// this has them. False where it leaves them alone.</summary>
        internal virtual bool TryCircleAside(double atUT, ref OrbitSegment circles, ref OrbitSegment leftOn) => false;

        /// <summary>Names the changed path for a cache of what is made from it.</summary>
        internal virtual ulong Digest => unchecked((ulong)PathKey) | 1UL;

        /// <summary><paramref name="drawn"/>, the orbits a launch flies (turned or not), with the changed coasts in them; the
        /// list itself when it does not fly the coast they start with, or has them already.</summary>
        internal virtual List<OrbitSegment> OrbitsOf(List<OrbitSegment> drawn)
        {
            if (drawn == null || drawn.Count == 0)
                return drawn;
            foreach (KeyValuePair<List<OrbitSegment>, List<OrbitSegment>> made in orbitsMade)
                if (ReferenceEquals(made.Key, drawn) || ReferenceEquals(made.Value, drawn))
                    return made.Value;
            List<OrbitSegment> now = Changed(drawn) ?? drawn;
            DrawnTail tail = ReferenceEquals(now, drawn) ? null : DrawnTail.In(drawn);
            if (tail != null)
                DrawnTail.Name(now, tail);
            if (orbitsMade.Count >= ListsKept)
                orbitsMade.RemoveAt(0);
            orbitsMade.Add(new KeyValuePair<List<OrbitSegment>, List<OrbitSegment>>(drawn, now));
            return now;
        }

        private List<OrbitSegment> with, withCoasts;

        /// <summary>The changed coasts of the list <see cref="OrbitsOf"/> gives for <paramref name="drawn"/>, behind
        /// <paramref name="others"/>, those aimed for another reason (null for none).</summary>
        internal virtual List<OrbitSegment> CoastsWith(List<OrbitSegment> others, List<OrbitSegment> drawn)
        {
            if (withCoasts == null || !ReferenceEquals(with, others))
            {
                withCoasts = new List<OrbitSegment>(others ?? new List<OrbitSegment>());
                withCoasts.AddRange(OwnCoasts(drawn));
                with = others;
            }
            return withCoasts;
        }

        private IPlaybackTrajectory trajectoryOf, trajectory;

        /// <summary><paramref name="flown"/>, the ship's recording as a launch flies it without this, or itself.</summary>
        internal virtual IPlaybackTrajectory TrajectoryOf(IPlaybackTrajectory flown)
        {
            if (flown == null)
                return null;
            if (!ReferenceEquals(flown, trajectoryOf) && !ReferenceEquals(flown, trajectory))
            {
                trajectory = Make(flown);
                trajectoryOf = flown;
            }
            return trajectory;
        }

        private IPlaybackTrajectory Make(IPlaybackTrajectory flown)
        {
            List<OrbitSegment> orbits = OrbitsOf(flown.OrbitSegments);
            if (ReferenceEquals(orbits, flown.OrbitSegments) && !MovesSamplesAlone)
                return flown;
            // The launch side is drawn from the recording inside it.
            if (flown is Reaim.ReaimedTrajectory window)
                return window.WithLeave(Make(window.Inner), orbits);
            Place(flown.TrackSections, flown.Points, flown.OrbitSegments, out List<TrackSection> sections, out List<TrajectoryPoint> points);
            return new Reaim.ReaimedPieceTrajectory(flown, new Reaim.OrbitArrivalTurn.TurnedPieceSurface
            {
                Segments = orbits, Sections = sections, Points = points, TerminalTurn = NoTurn,
            }, 0.0, Reaim.ReaimedPieceTrajectory.TurnedConicBodiesOf(flown))
            {
                CoastBridges = CoastBridgePlayback.Bridges(flown), WithoutLeave = flown, LeftOn = OrbitAcrossShortHole.LeftOnOf(flown),
            };
        }

        /// <summary>What <see cref="TrajectoryOf"/> was made from; any other trajectory as it is.</summary>
        internal static IPlaybackTrajectory Without(IPlaybackTrajectory drawn)
        {
            IPlaybackTrajectory before = drawn is Reaim.ReaimedTrajectory window ? window.WithoutLeave
                : drawn is Reaim.ReaimedPieceTrajectory piece ? piece.WithoutLeave : null;
            // One change may stand on another.
            return before == null ? drawn : Without(before);
        }

        private readonly UnrecordedCoastBridgeCache bridges = new UnrecordedCoastBridgeCache();
        private object viewSectionsOf, viewPointsOf;
        private List<TrackSection> viewSections;
        private List<TrajectoryPoint> viewPoints;

        /// <summary><paramref name="flown"/>, the map's view of <paramref name="recorded"/> on a launch, with this.</summary>
        internal virtual Recording ViewOf(Recording recorded, Recording flown)
        {
            List<OrbitSegment> orbits = OrbitsOf(flown.OrbitSegments);
            if (ReferenceEquals(orbits, flown.OrbitSegments) && !MovesSamplesAlone)
                return flown;
            if (!ReferenceEquals(viewSectionsOf, flown.TrackSections) || !ReferenceEquals(viewPointsOf, flown.Points))
            {
                Place(flown.TrackSections, flown.Points, flown.OrbitSegments, out viewSections, out viewPoints);
                viewSectionsOf = flown.TrackSections;
                viewPointsOf = flown.Points;
            }
            return recorded.CreateReadViewWithPath(viewPoints ?? flown.Points, orbits, viewSections ?? flown.TrackSections, bridges,
                unchecked(flown.ViewPathKey * 1000003L ^ PathKey) | 1L, flown.ViewLeftOn);
        }
    }

    /// <summary>One change of a launch's path on top of another.</summary>
    internal sealed class BothPathChanges : LaunchPathChange
    {
        internal readonly LaunchPathChange First, Then;

        internal BothPathChanges(LaunchPathChange first, LaunchPathChange then)
        {
            First = first;
            Then = then;
        }

        internal override ulong Digest => unchecked(First.Digest * 1099511628211UL ^ Then.Digest) | 1UL;

        internal override bool TryCircleAside(double atUT, ref OrbitSegment circles, ref OrbitSegment leftOn)
            => First.TryCircleAside(atUT, ref circles, ref leftOn) | Then.TryCircleAside(atUT, ref circles, ref leftOn);

        internal override List<OrbitSegment> OrbitsOf(List<OrbitSegment> drawn) => Then.OrbitsOf(First.OrbitsOf(drawn));

        internal override List<OrbitSegment> CoastsWith(List<OrbitSegment> others, List<OrbitSegment> drawn)
            => Then.CoastsWith(First.CoastsWith(others, drawn), drawn);

        internal override IPlaybackTrajectory TrajectoryOf(IPlaybackTrajectory flown) => Then.TrajectoryOf(First.TrajectoryOf(flown));

        internal override Recording ViewOf(Recording recorded, Recording flown) => Then.ViewOf(recorded, First.ViewOf(recorded, flown));

        protected override long PathKey => throw new NotSupportedException();

        protected override List<OrbitSegment> Changed(List<OrbitSegment> drawn) => throw new NotSupportedException();

        protected override List<OrbitSegment> OwnCoasts(List<OrbitSegment> drawn) => throw new NotSupportedException();

        protected override void Place(
            List<TrackSection> flown, List<TrajectoryPoint> flat, List<OrbitSegment> orbits,
            out List<TrackSection> sections, out List<TrajectoryPoint> points) => throw new NotSupportedException();
    }
}
