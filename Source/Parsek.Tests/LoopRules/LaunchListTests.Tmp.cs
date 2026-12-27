using System;
using System.IO;
using System.Linq;
using Xunit;
namespace Parsek.Tests.LoopRules
{
    public partial class LaunchListTests
    {
        [Fact]
        public void TmpAll()
        {
            var text = new System.Text.StringBuilder();
            foreach (string name in ForgedFlights.All.Select(e => e.Name).Concat(LaunchStretchesTests.Every().Select(o => (string)o[0])).Except(ToldRoutes))
            {
                Reset(); rows.Clear(); log.Clear(); forgedSave = null; asRoute = true;
                try
                {
                    Fly(name); Share(flight.NowUT);
                    text.AppendLine(name + " rows=" + rows.Count + " launches=" + rows.Sum(r => r.Launches.Count) + " " + string.Join(" | ", log.Where(l => l.Contains("loop not shared") || l.Contains("launch left out")).Select(l => l.Substring(l.IndexOf("reason=") < 0 ? 0 : l.IndexOf("reason="))).Distinct().Take(3)));
                }
                catch (Exception e) { text.AppendLine(name + " EX " + e.Message.Split('\n')[0]); }
                File.WriteAllText("/home/user/logs/tmpall.txt", text.ToString());
            }
        }

        [Fact]
        public void TmpX()
        {
            string outp = "/home/user/logs/tmpx.txt";
            var text = new System.Text.StringBuilder();
            string[] names = File.ReadAllLines("/home/user/logs/tmpnames.txt").Where(n => n.Trim().Length > 0).ToArray();
            foreach (string line in names)
            {
                string name = line.Trim(); bool route = name.StartsWith("r:"); if (route) name = name.Substring(2);
                Reset(); rows.Clear(); log.Clear(); asRoute = route; forgedSave = null;
                try
                {
                    Drawn d = null;
                    if (route) InASave(name, () => d = FlyBeside(name)); else d = FlyBeside(name);
                    text.AppendLine(FormattableString.Invariant($"{line} rows={rows.Count} launches={(rows.Count > 0 ? rows[0].Launches.Count : 0)} places={d.Places} unplaced={d.Unplaced} worst={d.Worst:F3} fading={d.WorstFading:F1} map={d.WorstOnMap:F3} hang={d.WorstHanging:F1} {d.Where}"));
                }
                catch (Exception e) { text.AppendLine(line + " EX " + e.Message.Split('\n')[0]); }
                foreach (string l in log.Where(l => l.Contains("loop not shared") || l.Contains("launch left out") || l.Contains("TMPX")).Select(l => l.Substring(l.IndexOf("reason=") < 0 ? 0 : l.IndexOf("reason="))).Distinct().Take(3))
                    text.AppendLine("    " + l);
                File.WriteAllText(outp, text.ToString());
            }
        }
    }
}
