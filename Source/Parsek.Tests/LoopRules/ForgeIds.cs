using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// Ids that are the same in every run and on every machine: made from what was asked of the forge, never from a computed
    /// time, whose last digits depend on the machine's maths library. A lane names a forged flight by these ids.
    /// </summary>
    internal static class ForgeIds
    {
        internal static string Key(double notBeforeUT, IEnumerable<Stop> stops)
            => notBeforeUT.ToString("G9", CultureInfo.InvariantCulture) + "|" + string.Join("|", stops.Select(s => string.Join(",",
                new[] { s.Kind.ToString(), s.Body, s.Name }.Concat(new[] { s.Lat, s.Lon, s.Altitude, s.IncDeg, s.Ecc, s.WaitSeconds, s.Laps }
                    .Select(v => v.ToString("G9", CultureInfo.InvariantCulture))).Concat(s.ProbeStays ? new[] { "probe" } : new string[0]))));

        internal static string TreeId(double notBeforeUT, IEnumerable<Stop> stops) => Id(Key(notBeforeUT, stops), 0);

        internal static string Id(string key, int salt)
        {
            ulong a = 14695981039346656037UL + (ulong)salt, b = 1099511628211UL * (ulong)(salt + 7);
            foreach (char c in key) { a = (a ^ c) * 1099511628211UL; b = (b + c) * 6364136223846793005UL + a; }
            return a.ToString("x16", CultureInfo.InvariantCulture) + b.ToString("x16", CultureInfo.InvariantCulture);
        }

        /// <summary>The commit pass gives the second half of every cut row, and every chain it starts, a random id. Gives them
        /// one of their own row, everywhere a recording's id is written.</summary>
        internal static void Settle(RecordingTree tree, List<Recording> committed, ICollection<string> written)
        {
            var to = new Dictionary<string, string>();
            foreach (Recording r in committed)
            {
                if (!written.Contains(r.RecordingId)) to[r.RecordingId] = Id(tree.Id, 5000 + to.Count);
                if (!string.IsNullOrEmpty(r.ChainId) && !to.ContainsKey(r.ChainId)) to[r.ChainId] = Id(tree.Id, 5000 + to.Count);
            }
            string New(string id) => id != null && to.TryGetValue(id, out string n) ? n : id;
            foreach (Recording r in committed)
            {
                r.RecordingId = New(r.RecordingId);
                r.ChainId = New(r.ChainId);
                r.ParentRecordingId = New(r.ParentRecordingId);
                r.ParentAnchorRecordingId = New(r.ParentAnchorRecordingId);
                r.TerminalSpawnSupersededByRecordingId = New(r.TerminalSpawnSupersededByRecordingId);
                for (int i = 0; i < r.TrackSections.Count; i++)
                {
                    TrackSection s = r.TrackSections[i];
                    s.anchorRecordingId = New(s.anchorRecordingId);
                    r.TrackSections[i] = s;
                }
            }
            tree.RootRecordingId = New(tree.RootRecordingId);
            tree.ActiveRecordingId = New(tree.ActiveRecordingId);
            foreach (BranchPoint b in tree.BranchPoints)
            {
                b.ParentRecordingIds = b.ParentRecordingIds.Select(New).ToList();
                b.ChildRecordingIds = b.ChildRecordingIds.Select(New).ToList();
            }
            tree.Recordings.Clear();
            foreach (Recording r in committed) tree.Recordings.Add(r.RecordingId, r);
            tree.RebuildBackgroundMap();
        }
    }
}
