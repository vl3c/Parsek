using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// S2-G1: lost parts leave a snapshot with every remaining link still naming the part it named.
    /// The ship is the 27-part mining rover of a committed fixture, as stock saved it.
    /// </summary>
    public class SnapshotPartRemovalTests
    {
        internal const uint RootUid = 1765263169u;
        internal const uint DrillUid = 260218621u, DrillTwinUid = 3187959142u;
        internal const uint TankUid = 2847531628u;
        internal const uint AdapterUid = 36096262u;
        internal const int RoverParts = 27;

        /// <summary>A fresh copy of the rover's VESSEL node.</summary>
        internal static ConfigNode Rover()
        {
            return FixtureCorpus.LoadTextNode(
                    Path.Combine(FixtureCorpus.HarnessSavesRoot(), "miner-rover-watched", "persistent.sfs"))
                .GetNode("GAME").GetNode("FLIGHTSTATE").GetNodes("VESSEL")
                .Single(v => v.GetValue("name") == "Mining Rover RC");
        }

        internal static ConfigNode PartOf(ConfigNode ship, uint uid)
            => ship.GetNodes("PART").SingleOrDefault(p => p.GetValue("uid") == uid.ToString(CultureInfo.InvariantCulture));

        private static bool Remove(ConfigNode ship, out int removed, out string reason, params uint[] uids)
            => SnapshotPartRemoval.TryRemoveParts(ship, uids.Contains, out removed, out reason);

        private static string UidAt(ConfigNode[] parts, string index)
        {
            int i = int.Parse(index, CultureInfo.InvariantCulture);
            return i < 0 ? "-" : parts[i].GetValue("uid");
        }

        /// <summary>Each part's links with every position replaced by the uid found there.</summary>
        private static Dictionary<string, List<string>> LinksByUid(ConfigNode ship)
        {
            ConfigNode[] parts = ship.GetNodes("PART");
            var links = new Dictionary<string, List<string>>();
            foreach (ConfigNode part in parts)
            {
                var own = new List<string>();
                foreach (ConfigNode.Value line in part.values)
                {
                    if (line.name == "parent" || line.name == "sym")
                        own.Add(line.name + ">" + UidAt(parts, line.value));
                    else if (line.name == "srfN" || line.name == "attN")
                    {
                        string[] f = line.value.Split(',');
                        own.Add(line.name + " " + f[0] + ">" + UidAt(parts, f[1].Trim())
                            + (f.Length > 2 ? ">" + f[2] : ""));
                    }
                }
                links.Add(part.GetValue("uid"), own);
            }
            return links;
        }

        /// <summary>What the links must read once <paramref name="lost"/> are gone.</summary>
        private static Dictionary<string, List<string>> Without(
            Dictionary<string, List<string>> before, ICollection<string> lost)
        {
            var after = new Dictionary<string, List<string>>();
            foreach (KeyValuePair<string, List<string>> part in before)
            {
                if (lost.Contains(part.Key)) continue;
                var own = new List<string>();
                foreach (string link in part.Value)
                {
                    string[] f = link.Split('>');
                    if (!lost.Contains(f[1])) own.Add(link);
                    else if (f[0] != "sym") own.Add(f[0] + ">-");
                }
                after.Add(part.Key, own);
            }
            return after;
        }

        private static void AssertLinksKept(ConfigNode ship, Dictionary<string, List<string>> before, ICollection<string> lost)
        {
            Dictionary<string, List<string>> expected = Without(before, lost), actual = LinksByUid(ship);
            Assert.Equal(expected.Keys, actual.Keys); // the order of the parts too
            foreach (string uid in expected.Keys)
                Assert.Equal(expected[uid], actual[uid]);
        }

        [Fact]
        public void ALostTank_TakesEverythingOnIt_AndTheRestKeepsItsLinks()
        {
            ConfigNode ship = Rover();
            string[] uids = ship.GetNodes("PART").Select(p => p.GetValue("uid")).ToArray();
            Assert.Equal(RoverParts, uids.Length);
            Assert.Equal("fuelTankSmall", PartOf(ship, TankUid).GetValue("name"));
            Dictionary<string, List<string>> before = LinksByUid(ship);

            Assert.True(Remove(ship, out int removed, out string reason, TankUid), reason);

            // The tank is part 7; the tanks, wheels and generators on it are parts 8 to 15.
            Assert.Equal(9, removed);
            Assert.Equal(RoverParts - 9, ship.GetNodes("PART").Length);
            AssertLinksKept(ship, before, new HashSet<string>(uids.Skip(7).Take(9)));
            Assert.Equal("0", ship.GetValue("root"));
            Assert.Equal(new[] { "bottom, 1", "top, 17" }, PartOf(ship, RootUid).GetValues("attN"));
        }

        [Fact]
        public void ALostLeaf_LeavesAnEmptyNode()
        {
            ConfigNode ship = Rover();
            Dictionary<string, List<string>> before = LinksByUid(ship);

            Assert.True(Remove(ship, out int removed, out _, AdapterUid));

            Assert.Equal(1, removed);
            AssertLinksKept(ship, before, new[] { AdapterUid.ToString(CultureInfo.InvariantCulture) });
            Assert.Equal(new[] { "bottom, 1", "top, -1" }, PartOf(ship, RootUid).GetValues("attN"));
        }

        [Fact]
        public void OneOfAPair_LeavesItsTwinWithoutASymmetryLine()
        {
            ConfigNode ship = Rover();
            Dictionary<string, List<string>> before = LinksByUid(ship);
            Assert.Equal("4", PartOf(ship, DrillUid).GetValue("sym"));

            Assert.True(Remove(ship, out int removed, out _, DrillUid));

            Assert.Equal(1, removed);
            AssertLinksKept(ship, before, new[] { DrillUid.ToString(CultureInfo.InvariantCulture) });
            Assert.False(PartOf(ship, DrillTwinUid).HasValue("sym"));
            // The tank moved up one place; what hangs on it follows, mesh name kept.
            Assert.Equal("srfAttach, 6,Cyl12", ship.GetNodes("PART")[7].GetValue("srfN"));
        }

        [Fact]
        public void TheRoot_IsRefused_AndTheNodeIsNotTouched()
        {
            ConfigNode ship = Rover();
            string text = ship.ToString();

            Assert.False(Remove(ship, out int removed, out string reason, AdapterUid, RootUid));

            Assert.Equal(0, removed);
            Assert.Equal("root-part-lost", reason);
            Assert.Equal(text, ship.ToString());
        }

        [Fact]
        public void NothingMatched_ChangesNothing()
        {
            ConfigNode ship = Rover();
            string text = ship.ToString();

            Assert.True(Remove(ship, out int removed, out string reason, 1u, 2u));

            Assert.Equal(0, removed);
            Assert.Null(reason);
            Assert.Equal(text, ship.ToString());
        }

        [Theory]
        [InlineData("parent", "27")]
        [InlineData("parent", "-1")]
        [InlineData("parent", "two")]
        [InlineData("sym", "27")]
        [InlineData("srfN", "srfAttach, 27,hex_COLLIDER")]
        [InlineData("srfN", "srfAttach")]
        [InlineData("srfN", "srfAttach, x")]
        [InlineData("root", "27")]
        [InlineData("root", "none")]
        public void ABrokenIndex_IsRefused_AndTheNodeIsNotTouched(string key, string value)
        {
            ConfigNode ship = Rover();
            ConfigNode holder = key == "root" ? ship : PartOf(ship, DrillTwinUid);
            Assert.True(holder.SetValue(key, value));
            string text = ship.ToString();

            Assert.False(Remove(ship, out int removed, out string reason, DrillUid));

            Assert.Equal(0, removed);
            Assert.Contains(key, reason);
            Assert.Equal(text, ship.ToString());
        }

        // ---------------- what names a part by id ----------------

        private static ConfigNode Part(ConfigNode ship, uint uid, int parent)
        {
            ConfigNode part = ship.AddNode("PART");
            part.AddValue("uid", uid.ToString(CultureInfo.InvariantCulture));
            part.AddValue("persistentId", (uid + 1000u).ToString(CultureInfo.InvariantCulture));
            part.AddValue("parent", parent.ToString(CultureInfo.InvariantCulture));
            return part;
        }

        private static ConfigNode ThreeParts(out ConfigNode middle)
        {
            var ship = new ConfigNode("VESSEL");
            ship.AddValue("root", "0");
            Part(ship, 1u, 0).AddValue("srfN", "srfAttach, 2,COL");
            middle = Part(ship, 2u, 0);
            Part(ship, 3u, 0);
            return ship;
        }

        // A ship rooted anew hangs on its own child by the surface node.
        [Fact]
        public void ASurfaceLinkToALostPart_IsEmptied_WithItsMesh()
        {
            ConfigNode ship = ThreeParts(out _);
            Assert.True(Remove(ship, out _, out _, 3u));
            Assert.Equal("srfAttach, -1", PartOf(ship, 1u).GetValue("srfN"));
        }

        [Theory]
        [InlineData(3u, "Ready", "0", 0)]
        [InlineData(99u, "Grappled", "99", 1)]
        public void AClaw_LetsGoOfALostPart_Only(uint grabbed, string state, string dockUid, int dockNodes)
        {
            ConfigNode ship = ThreeParts(out ConfigNode middle);
            ConfigNode claw = middle.AddNode("MODULE");
            claw.AddValue("name", "ModuleGrappleNode");
            claw.AddValue("state", "Grappled");
            claw.AddValue("dockUId", grabbed.ToString(CultureInfo.InvariantCulture));
            claw.AddNode("DOCKEDVESSEL").AddValue("rootUId", "3");

            Assert.True(Remove(ship, out _, out _, 3u));

            Assert.Equal(state, claw.GetValue("state"));
            Assert.Equal(dockUid, claw.GetValue("dockUId"));
            Assert.Equal(dockNodes, claw.GetNodes("DOCKEDVESSEL").Length);
        }

        [Fact]
        public void AControllerEntry_OfALostPart_PassesToItsTwin_OrGoes()
        {
            ConfigNode ship = ThreeParts(out ConfigNode middle);
            Part(ship, 4u, 0);
            ConfigNode controller = middle.AddNode("MODULE");
            controller.AddValue("name", "ModuleRoboticController");
            ConfigNode axes = controller.AddNode("CONTROLLEDAXES");
            ConfigNode withTwin = axes.AddNode("AXIS");
            withTwin.AddValue("persistentId", "1003");
            withTwin.AddValue("moduleId", "55");
            withTwin.AddNode("SYMPARTS").AddValue("symPersistentId", "1004");
            axes.AddNode("AXIS").AddValue("persistentId", "1003");
            ConfigNode actions = controller.AddNode("CONTROLLEDACTIONS");
            actions.AddNode("ACTION").AddValue("persistentId", "1003");
            actions.AddNode("ACTION").AddValue("persistentId", "1004");

            Assert.True(Remove(ship, out _, out _, 3u));

            ConfigNode kept = Assert.Single(axes.GetNodes("AXIS"));
            Assert.Equal("1004", kept.GetValue("persistentId"));
            Assert.Equal("0", kept.GetValue("moduleId"));
            Assert.Equal("1004", Assert.Single(actions.GetNodes("ACTION")).GetValue("persistentId"));
        }
    }
}
