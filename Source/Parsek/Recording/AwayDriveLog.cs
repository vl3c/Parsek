using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>One place a ship stood at while another mod drove it unloaded.</summary>
    internal struct AwayDrivePoint
    {
        /// <summary>About 10 cm on Kerbin, far less than a second of driving.</summary>
        private const double SamePlaceDegrees = 1e-5;

        public double UT;
        public double Latitude;
        public double Longitude;
        public double Altitude;
        /// <summary>Height of the ship's origin over the terrain, NaN on water.</summary>
        public double Clearance;

        internal bool SamePlace(AwayDrivePoint other)
            => Math.Abs(Latitude - other.Latitude) < SamePlaceDegrees
                && Math.Abs(Longitude - other.Longitude) < SamePlaceDegrees;
    }

    /// <summary>The drive of one ship that no committed recording shows yet.</summary>
    internal sealed class AwayDrive
    {
        private const int MaxCornersPerSample = 5000;

        public string Guid;
        public uint Pid;
        public string BodyName;
        public readonly List<AwayDrivePoint> Points = new List<AwayDrivePoint>();

        private enum LastPoint { Kept, Moving, Still }

        // The newest point only says where the ship is now: the next sample replaces it unless it
        // is a point of the path or the start or end of a stop. Not saved: a load keeps the point.
        private LastPoint last;
        private double lastDistance = double.NaN;

        /// <summary>The ship is loaded, or its drive ended: the next sample starts a new stretch.</summary>
        internal void Break()
        {
            last = LastPoint.Kept;
            lastDistance = double.NaN;
        }

        /// <summary>
        /// Adds where the ship is at <paramref name="sample"/>. <paramref name="distance"/> is how far
        /// it has driven along its path, whose corners stand every <paramref name="cornerSpacing"/>
        /// metres; between two corners it drives straight. The corners passed since the last sample
        /// (many under time warp) are added through <paramref name="cornerAt"/>, which may answer null.
        /// </summary>
        internal void AddSample(AwayDrivePoint sample, double distance, double cornerSpacing, Func<int, AwayDrivePoint?> cornerAt)
        {
            if (Points.Count == 0)
            {
                Points.Add(sample);
                last = LastPoint.Kept;
                lastDistance = distance;
                return;
            }
            AwayDrivePoint before = Points[Points.Count - 1];
            if (!(sample.UT > before.UT))
                return;
            if (sample.SamePlace(before))
            {
                if (last == LastPoint.Still) Points.RemoveAt(Points.Count - 1);
                Points.Add(sample);
                last = LastPoint.Still;
                lastDistance = distance;
                return;
            }
            if (last == LastPoint.Moving) Points.RemoveAt(Points.Count - 1);
            double driven = distance - lastDistance;
            if (driven > 0.0 && cornerSpacing > 0.0 && cornerAt != null)
            {
                int first = (int)Math.Floor(lastDistance / cornerSpacing) + 1;
                for (int k = first; k * cornerSpacing < distance && k - first < MaxCornersPerSample; k++)
                {
                    AwayDrivePoint? corner = cornerAt(k);
                    if (!corner.HasValue) continue;
                    AwayDrivePoint point = corner.Value;
                    point.UT = before.UT + (k * cornerSpacing - lastDistance) / driven * (sample.UT - before.UT);
                    if (point.UT > Points[Points.Count - 1].UT) Points.Add(point);
                }
            }
            Points.Add(sample);
            last = LastPoint.Moving;
            lastDistance = distance;
        }

        /// <summary>Drops the points before (or after) a UT. Returns how many went.</summary>
        internal int DropWhere(Predicate<AwayDrivePoint> gone)
        {
            int dropped = Points.RemoveAll(gone);
            if (dropped > 0) Break();
            return dropped;
        }
    }

    /// <summary>The player gave a ship a drive order, or changed or cancelled one, at <see cref="UT"/>.</summary>
    internal struct AwayDriveOrderChange
    {
        public string Guid;
        public uint Pid;
        public double UT;
    }

    /// <summary>
    /// The drives ships made while unloaded (BonVoyage, <see cref="BonVoyageBridge"/>) and that no
    /// recording shows yet (docs/dev/mod-compatibility-notes.md, "BonVoyage"). A committed
    /// recording is never changed, so a drive waits here until the player is back at the ship:
    /// the commit of that visit puts the drive into the timeline ahead of it
    /// (<see cref="AwayDriveInsert"/>) and takes it out of this log. The drive orders of the visits
    /// that are not committed yet are kept the same way: they are the only trace of an order, and
    /// the check whether a visit changed anything may come after a load.
    ///
    /// <para>The log says what the ships of the loaded world did, so it goes with the world: a cold
    /// load takes the save's copy, and a load back in time forgets what lies after the loaded
    /// world's UT (<see cref="LoadStateCategory.AwayDrives"/>).</para>
    /// </summary>
    internal static class AwayDriveLog
    {
        internal const string Tag = "AwayDrive";
        internal const string NodeName = "AWAY_DRIVES";
        internal const string EntryNodeName = "DRIVE";
        internal const string OrderNodeName = "ORDER";

        private static readonly CultureInfo ic = CultureInfo.InvariantCulture;

        private static List<AwayDrive> drives = new List<AwayDrive>();
        private static List<AwayDriveOrderChange> orderChanges = new List<AwayDriveOrderChange>();

        internal static IReadOnlyList<AwayDrive> Drives => drives;
        internal static int Count => drives.Count;

        internal static IReadOnlyList<AwayDriveOrderChange> OrderChanges => orderChanges;

        internal static void ResetForTesting()
        {
            drives = new List<AwayDrive>();
            orderChanges = new List<AwayDriveOrderChange>();
        }

        internal static void NoteOrderChange(string guid, uint pid, double ut)
            => orderChanges.Add(new AwayDriveOrderChange { Guid = VesselLaunchIdentity.NormalizeGuid(guid), Pid = pid, UT = ut });

        /// <summary>Whether an order of the ship changed at or after a UT; NaN asks for any.</summary>
        internal static bool OrderChangedSince(string guid, uint pid, double sinceUT)
            => orderChanges.Exists(c => IsOf(c, VesselLaunchIdentity.NormalizeGuid(guid), pid) && !(c.UT < sinceUT));

        /// <summary>A committed recording of the ship covers these: nothing asks for them again.</summary>
        internal static void DropOrderChangesUpTo(string guid, uint pid, double ut)
            => orderChanges.RemoveAll(c => IsOf(c, VesselLaunchIdentity.NormalizeGuid(guid), pid) && c.UT <= ut);

        // Without a guid the ship's number is all there is to go by.
        private static bool IsOf(AwayDriveOrderChange change, string guid, uint pid)
            => guid != null ? string.Equals(change.Guid, guid, StringComparison.Ordinal) : pid != 0 && change.Pid == pid;

        internal static AwayDrive Find(string guid)
        {
            string wanted = VesselLaunchIdentity.NormalizeGuid(guid);
            if (string.IsNullOrEmpty(wanted)) return null;
            for (int i = 0; i < drives.Count; i++)
                if (string.Equals(drives[i].Guid, wanted, StringComparison.Ordinal))
                    return drives[i];
            return null;
        }

        /// <summary>The ship's entry on <paramref name="bodyName"/>, a new one when there is none.</summary>
        internal static AwayDrive FindOrAdd(string guid, uint pid, string bodyName)
        {
            AwayDrive drive = Find(guid);
            if (drive != null && string.Equals(drive.BodyName, bodyName, StringComparison.Ordinal))
                return drive;
            // A ship found on another body was flown there since: nothing visited its old drive.
            if (drive != null) drives.Remove(drive);
            drive = new AwayDrive { Guid = VesselLaunchIdentity.NormalizeGuid(guid), Pid = pid, BodyName = bodyName };
            if (string.IsNullOrEmpty(drive.Guid)) return null;
            drives.Add(drive);
            return drive;
        }

        internal static void Replace(List<AwayDrive> loaded, List<AwayDriveOrderChange> loadedOrders, string reason)
        {
            int before = drives.Count, ordersBefore = orderChanges.Count;
            drives = loaded ?? new List<AwayDrive>();
            orderChanges = loadedOrders ?? new List<AwayDriveOrderChange>();
            if (before + ordersBefore + drives.Count + orderChanges.Count > 0)
                ParsekLog.Info(Tag, string.Format(ic, "Drives replaced ({0}): before={1} after={2} order changes before={3} after={4}",
                    reason, before, drives.Count, ordersBefore, orderChanges.Count));
        }

        /// <summary>Forgets what the loaded world has not seen yet: its ships drive that stretch again.</summary>
        internal static void DropAfter(double ut, string reason)
        {
            if (double.IsNaN(ut)) return;
            int orders = orderChanges.RemoveAll(c => c.UT > ut);
            if (orders > 0)
                ParsekLog.Info(Tag, string.Format(ic, "Order changes after UT {0:F1} dropped ({1}): {2}", ut, reason, orders));
            Drop(p => p.UT > ut, "after", ut, reason);
        }

        /// <summary>Takes out what a committed recording of the ship shows now.</summary>
        internal static void DropUpTo(string guid, double ut, string reason)
        {
            AwayDrive drive = Find(guid);
            if (drive == null || double.IsNaN(ut)) return;
            int dropped = drive.DropWhere(p => p.UT <= ut);
            if (drive.Points.Count == 0) drives.Remove(drive);
            ParsekLog.Info(Tag, string.Format(ic, "Drive of pid={0} up to UT {1:F1} taken out of the log ({2}): points={3} left={4}",
                drive.Pid, ut, reason, dropped, drive.Points.Count));
        }

        private static void Drop(Predicate<AwayDrivePoint> gone, string side, double ut, string reason)
        {
            int points = 0;
            for (int i = drives.Count - 1; i >= 0; i--)
            {
                points += drives[i].DropWhere(gone);
                if (drives[i].Points.Count == 0) drives.RemoveAt(i);
            }
            if (points > 0)
                ParsekLog.Info(Tag, string.Format(ic, "Drives {0} UT {1:F1} dropped ({2}): points={3} drives left={4}",
                    side, ut, reason, points, drives.Count));
        }

        /// <summary>Forgets the drives of ships that are gone from the world.</summary>
        internal static int DropGone(Predicate<string> stillThere, string reason)
        {
            orderChanges.RemoveAll(c => !stillThere(c.Guid));
            int dropped = drives.RemoveAll(d => !stillThere(d.Guid));
            if (dropped > 0)
                ParsekLog.Info(Tag, string.Format(ic, "Drives of ships that are gone dropped ({0}): {1}", reason, dropped));
            return dropped;
        }

        internal static int SaveInto(ConfigNode parsekNode)
        {
            if (parsekNode == null) return 0;
            parsekNode.RemoveNodes(NodeName);
            if (drives.Count == 0 && orderChanges.Count == 0) return 0;
            ConfigNode root = parsekNode.AddNode(NodeName);
            for (int i = 0; i < orderChanges.Count; i++)
            {
                ConfigNode n = root.AddNode(OrderNodeName);
                n.AddValue("guid", orderChanges[i].Guid ?? "");
                n.AddValue("pid", orderChanges[i].Pid.ToString(ic));
                n.AddValue("ut", orderChanges[i].UT.ToString("R", ic));
            }
            for (int i = 0; i < drives.Count; i++)
            {
                AwayDrive d = drives[i];
                ConfigNode n = root.AddNode(EntryNodeName);
                n.AddValue("guid", d.Guid ?? "");
                n.AddValue("pid", d.Pid.ToString(ic));
                n.AddValue("body", d.BodyName ?? "");
                for (int p = 0; p < d.Points.Count; p++)
                {
                    AwayDrivePoint point = d.Points[p];
                    n.AddValue("p", string.Join(" ", new[]
                    {
                        point.UT.ToString("R", ic), point.Latitude.ToString("R", ic), point.Longitude.ToString("R", ic),
                        point.Altitude.ToString("R", ic), point.Clearance.ToString("R", ic)
                    }));
                }
            }
            return drives.Count;
        }

        /// <summary>The order changes <see cref="SaveInto"/> wrote; an unreadable one is left out.</summary>
        internal static List<AwayDriveOrderChange> LoadOrdersFrom(ConfigNode parsekNode)
        {
            var result = new List<AwayDriveOrderChange>();
            ConfigNode root = parsekNode?.GetNode(NodeName);
            if (root == null) return result;
            foreach (ConfigNode n in root.GetNodes(OrderNodeName))
            {
                uint.TryParse(n.GetValue("pid"), NumberStyles.Integer, ic, out uint pid);
                string guid = VesselLaunchIdentity.NormalizeGuid(n.GetValue("guid"));
                if (!string.IsNullOrEmpty(guid) && double.TryParse(n.GetValue("ut"), NumberStyles.Float, ic, out double ut)
                    && !double.IsNaN(ut))
                    result.Add(new AwayDriveOrderChange { Guid = guid, Pid = pid, UT = ut });
                else
                    ParsekLog.Warn(Tag, "Drives: skipped an unreadable order change");
            }
            return result;
        }

        /// <summary>Reads what <see cref="SaveInto"/> wrote; an unreadable point or entry is left out.</summary>
        internal static List<AwayDrive> LoadFrom(ConfigNode parsekNode)
        {
            var result = new List<AwayDrive>();
            ConfigNode root = parsekNode?.GetNode(NodeName);
            if (root == null) return result;
            int skipped = 0;
            foreach (ConfigNode n in root.GetNodes(EntryNodeName))
            {
                string guid = VesselLaunchIdentity.NormalizeGuid(n.GetValue("guid"));
                string body = n.GetValue("body");
                uint.TryParse(n.GetValue("pid"), NumberStyles.Integer, ic, out uint pid);
                var drive = new AwayDrive { Guid = guid, Pid = pid, BodyName = body };
                foreach (string line in n.GetValues("p"))
                {
                    if (TryReadPoint(line, out AwayDrivePoint point)
                        && (drive.Points.Count == 0 || point.UT > drive.Points[drive.Points.Count - 1].UT))
                        drive.Points.Add(point);
                    else
                        skipped++;
                }
                if (string.IsNullOrEmpty(guid) || string.IsNullOrEmpty(body) || drive.Points.Count == 0)
                    skipped++;
                else
                    result.Add(drive);
            }
            if (skipped > 0)
                ParsekLog.Warn(Tag, string.Format(ic, "Drives: skipped {0} unreadable entries", skipped));
            return result;
        }

        private static bool TryReadPoint(string line, out AwayDrivePoint point)
        {
            point = default(AwayDrivePoint);
            string[] parts = line != null ? line.Split(' ') : new string[0];
            if (parts.Length != 5) return false;
            var v = new double[5];
            for (int i = 0; i < 5; i++)
                if (!double.TryParse(parts[i], NumberStyles.Float, ic, out v[i]) || double.IsInfinity(v[i])
                    || (i < 4 && double.IsNaN(v[i])))
                    return false;
            point = new AwayDrivePoint { UT = v[0], Latitude = v[1], Longitude = v[2], Altitude = v[3], Clearance = v[4] };
            return true;
        }
    }
}
