using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    internal static partial class RecordingOptimizer
    {
        /// <summary>
        /// Who is beside whom in a flight, for the boring-tail trim. Cutting a ship's quiet end while a kerbal
        /// stands on its hull, holds on to its ladder or floats beside it, or while a ship that has just left it is
        /// still recorded against it, would take it away from them on every replay, so the trim asks here first.
        /// Two witnesses, the later one counts:
        /// <list type="bullet">
        /// <item>a Relative track section that names the ship's recording;</item>
        /// <item>a kerbal outside who is within range of the ship by both recorded places. A section cannot name
        /// a recording younger than its own (<c>AnchorDetector.IsRecordingAnchorDAGOrderEligible</c>), and the ship
        /// gets a younger one each time another kerbal goes out or in.</item>
        /// </list>
        /// Only recordings of one flight count, never debris or a superseded recording (it is not played). On
        /// the ground neither holds anything: the real ship stands where the replayed one stood. A kerbal's own
        /// recording is held by nobody.
        /// </summary>
        internal sealed class RecordedBeside
        {
            /// <summary>The longest gap between two samples of a ship its place is read across.</summary>
            internal const double MaxSampleGapSeconds = 10.0;

            private readonly IReadOnlyList<Recording> recordings;
            // Metres between two places over the ground; NaN when they cannot be compared.
            private readonly Func<TrajectoryPoint, TrajectoryPoint, double> distance;
            private readonly Dictionary<string, Recording> byId =
                new Dictionary<string, Recording>(StringComparer.Ordinal);
            // The ship (its chain of recordings) -> the rows recorded as an offset from it.
            private readonly Dictionary<string, List<int>> beside =
                new Dictionary<string, List<int>>(StringComparer.Ordinal);
            private readonly List<int> kerbals = new List<int>();

            internal RecordedBeside(
                IReadOnlyList<Recording> recordings, IReadOnlyList<RecordingSupersedeRelation> supersedes,
                Func<TrajectoryPoint, TrajectoryPoint, double> distance)
            {
                this.recordings = recordings;
                this.distance = distance;
                for (int i = 0; i < recordings.Count; i++)
                {
                    Recording rec = recordings[i];
                    if (rec != null && !string.IsNullOrEmpty(rec.RecordingId))
                        byId[rec.RecordingId] = rec;
                }
                for (int i = 0; i < recordings.Count; i++)
                {
                    Recording rec = recordings[i];
                    if (rec == null || rec.IsDebris || rec.TrackSections == null
                        || IsSupersededForOptimizer(rec, supersedes))
                        continue;
                    if (IsKerbal(rec))
                        kerbals.Add(i);
                    for (int s = 0; s < rec.TrackSections.Count; s++)
                    {
                        string ship = AnchorLine(rec, rec.TrackSections[s]);
                        if (ship == null)
                            continue;
                        if (!beside.TryGetValue(ship, out List<int> rows))
                            beside[ship] = rows = new List<int>();
                        if (rows.Count == 0 || rows[rows.Count - 1] != i)
                            rows.Add(i);
                    }
                }
            }

            /// <summary>
            /// The list positions in the order the trim takes them: the kerbals, then whoever is recorded
            /// beside a ship before the ship, so that their own quiet end, cut first, holds nothing.
            /// </summary>
            internal List<int> TrimOrder()
            {
                var order = new List<int>(recordings.Count);
                var seen = new bool[recordings.Count];
                for (int i = 0; i < kerbals.Count; i++)
                {
                    seen[kerbals[i]] = true;
                    order.Add(kerbals[i]);
                }
                for (int i = 0; i < recordings.Count; i++)
                    AddAfterCompanions(i, seen, order);
                return order;
            }

            private void AddAfterCompanions(int index, bool[] seen, List<int> order)
            {
                if (seen[index])
                    return;
                seen[index] = true;
                Recording rec = recordings[index];
                if (rec != null && beside.TryGetValue(Line(rec), out List<int> rows))
                {
                    for (int i = 0; i < rows.Count; i++)
                        AddAfterCompanions(rows[i], seen, order);
                }
                order.Add(index);
            }

            /// <summary>
            /// The last moment another recording of the flight is beside this ship, and that recording;
            /// NaN and null when none is. Read from the recordings as they are now, after the trims made so far.
            /// </summary>
            internal double LastUT(Recording ship, out Recording companion)
            {
                companion = null;
                double lastUT = double.NaN;
                if (ship == null || IsKerbal(ship))
                    return lastUT;
                string line = Line(ship);
                if (beside.TryGetValue(line, out List<int> rows))
                {
                    for (int i = 0; i < rows.Count; i++)
                    {
                        Recording rec = recordings[rows[i]];
                        for (int s = rec.TrackSections.Count - 1; s >= 0; s--)
                        {
                            if (!string.Equals(AnchorLine(rec, rec.TrackSections[s]), line, StringComparison.Ordinal))
                                continue;
                            double endUT = Math.Min(rec.TrackSections[s].endUT, rec.EndUT);
                            if (double.IsNaN(lastUT) || endUT > lastUT)
                            {
                                lastUT = endUT;
                                companion = rec;
                            }
                        }
                    }
                }

                if (!EndsCoastingInSpace(ship))
                    return lastUT;
                List<TrajectoryPoint> shipPlaces = null;
                for (int i = 0; i < kerbals.Count; i++)
                {
                    Recording kerbal = recordings[kerbals[i]];
                    if (!string.Equals(kerbal.TreeId, ship.TreeId, StringComparison.Ordinal)
                        || kerbal.EndUT <= ship.StartUT || kerbal.EndUT <= lastUT)
                        continue;
                    shipPlaces = shipPlaces ?? Places(ship);
                    double untilUT = LastUTInRange(kerbal, shipPlaces, lastUT);
                    if (double.IsNaN(untilUT))
                        continue;
                    lastUT = untilUT;
                    companion = kerbal;
                }
                return lastUT;
            }

            // The kerbal's samples from the last one back, to the first in range of the ship: she is beside it until
            // her next sample, or to her end when both go on rails (time warp) and have no more. Going on rails
            // the two write their last samples one after the other, so one of hers just past the ship's last says
            // nothing. NaN when that is no later than knownUT.
            private double LastUTInRange(Recording kerbal, List<TrajectoryPoint> ship, double knownUT)
            {
                if (ship.Count < 2)
                    return double.NaN;
                double range = AnchorDetector.RelativeFrameRangeLimit(currentlyRelative: true);
                double nextUT = kerbal.EndUT;
                double shipLastUT = ship[ship.Count - 1].ut;
                List<TrajectoryPoint> places = Places(kerbal);
                for (int i = places.Count - 1; i >= 0; i--)
                {
                    TrajectoryPoint place = places[i];
                    if (nextUT <= knownUT || place.ut < ship[0].ut)
                        return double.NaN;
                    if (TryPlaceAt(ship, place.ut, out TrajectoryPoint at))
                    {
                        if (distance(at, place) <= range)
                            return nextUT;
                    }
                    else if (place.ut > shipLastUT && place.ut - shipLastUT <= MaxSampleGapSeconds)
                    {
                        continue;
                    }
                    nextUT = place.ut;
                }
                return double.NaN;
            }

            // Where the samples put the ship over the ground at ut. False outside them and in a long gap.
            private static bool TryPlaceAt(List<TrajectoryPoint> places, double ut, out TrajectoryPoint at)
            {
                at = default;
                int low = 0, high = places.Count - 1;
                if (!(ut >= places[low].ut) || !(ut <= places[high].ut))
                    return false;
                while (high - low > 1)
                {
                    int middle = (low + high) / 2;
                    if (places[middle].ut <= ut) low = middle;
                    else high = middle;
                }
                TrajectoryPoint before = places[low], after = places[high];
                double gap = after.ut - before.ut;
                if (gap > MaxSampleGapSeconds
                    || !string.Equals(before.bodyName, after.bodyName, StringComparison.Ordinal))
                    return false;
                double part = gap > 0.0 ? (ut - before.ut) / gap : 0.0;
                double turn = after.longitude - before.longitude;
                turn -= 360.0 * Math.Round(turn / 360.0);
                at = before;
                at.ut = ut;
                at.latitude += (after.latitude - before.latitude) * part;
                at.longitude += turn * part;
                at.altitude += (after.altitude - before.altitude) * part;
                return true;
            }

            // The samples that are places over the ground: a Relative section's own are offsets in metres,
            // its body-fixed ones are not.
            private static List<TrajectoryPoint> Places(Recording rec)
            {
                var places = new List<TrajectoryPoint>();
                for (int s = 0; s < rec.TrackSections.Count; s++)
                {
                    TrackSection section = rec.TrackSections[s];
                    List<TrajectoryPoint> samples =
                        section.referenceFrame == ReferenceFrame.Absolute ? section.frames
                        : section.referenceFrame == ReferenceFrame.Relative ? section.bodyFixedFrames
                        : null;
                    for (int i = 0; samples != null && i < samples.Count; i++)
                    {
                        if (places.Count == 0 || samples[i].ut >= places[places.Count - 1].ut)
                            places.Add(samples[i]);
                    }
                }
                return places;
            }

            private static bool EndsCoastingInSpace(Recording ship)
            {
                int count = ship.TrackSections?.Count ?? 0;
                return count > 0 && ship.TrackSections[count - 1].environment == SegmentEnvironment.ExoBallistic;
            }

            private static bool IsKerbal(Recording rec)
            {
                return !string.IsNullOrEmpty(rec.EvaCrewName);
            }

            private string AnchorLine(Recording rec, TrackSection section)
            {
                if (section.referenceFrame != ReferenceFrame.Relative
                    || string.IsNullOrEmpty(section.anchorRecordingId)
                    || !byId.TryGetValue(section.anchorRecordingId, out Recording anchor)
                    || !string.Equals(anchor.TreeId, rec.TreeId, StringComparison.Ordinal))
                    return null;
                string line = Line(anchor);
                return string.Equals(line, Line(rec), StringComparison.Ordinal) ? null : line;
            }

            // A split gives the later half of a ship's recording another id, and a section goes on naming
            // the first half: the resolver follows the chain (RelativeAnchorResolver,
            // TryFindSameChainContinuationRecording), and so does this.
            private static string Line(Recording rec)
            {
                return string.IsNullOrEmpty(rec.ChainId) || rec.ChainIndex < 0
                    ? "recording|" + rec.RecordingId
                    : "chain|" + rec.TreeId + "|" + rec.ChainId + "|"
                        + rec.ChainBranch.ToString(CultureInfo.InvariantCulture);
            }
        }

        /// <summary>Where a ship ends that was last in company at <paramref name="ut"/>: at its next sample, so
        /// that it ends no sample before the other. On rails the next sample can be the end of the mission,
        /// months later; then its orbit is cut at <paramref name="ut"/> itself.</summary>
        internal static double CutUTAfterCompany(Recording rec, double ut)
        {
            for (int i = 0; i < rec.Points.Count; i++)
            {
                if (rec.Points[i].ut >= ut)
                    return rec.Points[i].ut - ut <= RecordedBeside.MaxSampleGapSeconds ? rec.Points[i].ut : ut;
            }
            return ut;
        }

        /// <summary>The samples up to and including <paramref name="trimUT"/>; 0 when none lies past it.</summary>
        private static int CountPointsToKeep(Recording rec, double trimUT)
        {
            for (int i = 0; i < rec.Points.Count; i++)
            {
                if (rec.Points[i].ut > trimUT)
                    return i;
            }
            return 0;
        }
    }
}
