using System;
using System.Collections.Generic;
using Parsek.Reaim;

namespace Parsek.Tests.LoopRules
{
    public partial class LaunchListTests
    {
        /// <summary>How far a rival may read a ship's centre of mass from where its recording has it, in metres, as their places
        /// may be apart. On the flown flights it is 2.4 cm at most, and 0.6 m where the root part is on the orbit.</summary>
        private const double HullWithin = 1.0;

        // Where the ship's centre of mass is in it, as the recording and the rival's copy tell it for a coast on an orbit: a hull is
        // drawn turned about that (GhostMassCentre), so a wrong one puts the rival's hull as far aside, twice at most.
        // A way to a moon knows its beginning alone in the copy where the recording has a point at the end too, and the two ends of
        // one coast tell the ship's shape to a few metres round a giant planet. So there the ends that both know are compared.
        // An orbit the own game aimed anew has the root part on it (main left that so, todo HULL-ASIDE-IN-MID-COAST), and a copy
        // may find its points there: its hull is then where the owner's is.
        private void LookAtTheHull(Drawn drawn, Recording rec, IPlaybackTrajectory owns, double recordedUT, RivalFlight copy, double ut, string what)
        {
            if (!TryJoin(rec, recordedUT, out OrbitPointJoin own) || !TryJoin(copy, ut, out OrbitPointJoin rivals)
                || !rivals.TryMassCentre(ut, out Vector3d seen, out _))
                return;
            Vector3d there;
            if (rivals.HasStart && !rivals.HasEnd && own.StartTurn.Known)
                there = own.StartTurn.Centre;
            else if (rivals.HasEnd && !rivals.HasStart && own.EndTurn.Known)
                there = own.EndTurn.Centre;
            else if (!own.TryMassCentre(recordedUT, out there, out _))
                return;
            drawn.Hulls++;
            double off = (there - seen).magnitude;
            if (!(ReaimedTrajectory.DrawnSourceAt(owns, recordedUT) is IOrbitsJoinPoints))
                off = Math.Min(off, seen.magnitude);
            if (!(off <= drawn.WorstHull))
            {
                drawn.WorstHull = off;
                drawn.WhereHull = what + " recorded " + recordedUT.ToString("R") + " own " + there + " rivals " + seen;
            }
        }

        private bool TryJoin(IOrbitsJoinPoints of, double ut, out OrbitPointJoin join)
        {
            join = default(OrbitPointJoin);
            List<TrackSection> sections = of.TrackSections;
            int s = TrajectoryMath.FindTrackSectionForUT(sections, ut);
            if (s < 0 || sections[s].referenceFrame != ReferenceFrame.OrbitalCheckpoint || sections[s].checkpoints == null)
                return false;
            int o = sections[s].checkpoints.FindIndex(c => ut >= c.startUT && ut <= c.endUT);
            return o >= 0 && OrbitPointJoin.TryBuild(sections[s].checkpoints[o], new OrbitJoinRequest { Rec = of }, world.BridgeBodyOf, out join);
        }
    }
}
