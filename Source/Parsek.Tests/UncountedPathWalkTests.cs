using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Which parts are on the way to a recording's vessel (multiplayer R3E-25; design 7.12). The table counts
    /// <c>probeCore</c> and <c>rtg</c>; <c>mod.*</c> is in none.
    /// </summary>
    public class UncountedPathWalkTests
    {
        private const uint Ship = 7, Station = 8;
        private const string GuidA = "0123456789abcdef0123456789abcdef";
        private const string GuidB = "fedcba9876543210fedcba9876543210";

        private static PathNode Node(string id, params PathPart[] parts)
        {
            var node = new PathNode { Id = id, VesselPid = Ship, VesselGuid = GuidA };
            node.Parts.AddRange(parts);
            return node;
        }

        private static PathPart Part(string name, double from, bool isClamp = false)
        {
            return new PathPart { Name = name, FromUT = from, IsClamp = isClamp };
        }

        private static PathNode After(PathNode node, double ut, params string[] parents)
        {
            node.ParentIds = parents;
            node.ParentUT = ut;
            return node;
        }

        private static PathNode Of(PathNode node, uint pid, string guid)
        {
            node.VesselPid = pid;
            node.VesselGuid = guid;
            return node;
        }

        private static PathNode InChain(PathNode node, int index, string chain = "chain", int branch = 0)
        {
            node.ChainId = chain;
            node.ChainIndex = index;
            node.ChainBranch = branch;
            return node;
        }

        private static Dictionary<string, List<StandingMark>> Run(params PathNode[] nodes)
        {
            return new UncountedPathWalk(SyntheticRaceContent.Table(), new[] { RacePartSets.MakingHistory }).Run(nodes);
        }

        private static string Text(Dictionary<string, List<StandingMark>> marks, string id)
        {
            List<StandingMark> rows;
            return marks.TryGetValue(id, out rows)
                ? string.Join(", ", rows.Select(m => m.MarkKind + " " + m.Detail + "@" + m.UT.ToString("R", CultureInfo.InvariantCulture)))
                : "";
        }

        [Fact]
        public void APartOutsideTheSets_MarksItsOwnRecording_AndACountedOneDoesNot()
        {
            var marks = Run(Node("a", Part("mod.engine", 10), Part("probeCore", 10), Part("liquidEngineT91", 10), Part("rotor", 10)));
            // The rotor is of a set this race does not count.
            Assert.Equal("outside mod.engine@10, outside rotor@10", Text(marks, "a"));
            Assert.False(Run(Node("a", Part("probeCore", 10))).ContainsKey("a"));
        }

        [Fact]
        public void ANameIsReadAsTheTableHasIt_AndMarkedOnce_AtItsLeastDate()
        {
            Assert.Equal("outside mod.engine@10", Text(Run(Node("a", Part("mod_engine_4294", 30), Part("mod.engine", 10), Part("mod_engine", 20))), "a"));
        }

        [Fact]
        public void ALaunchClamp_NeverMarks()
        {
            Assert.Equal("", Text(Run(Node("a", Part("mod.clamp", 10, true))), "a"));
        }

        [Fact]
        public void TheRecordingsBeforeItInItsChain_AreOnTheWay_AndTheLaterOnesAreNot()
        {
            var marks = Run(InChain(Node("c", Part("mod.late", 30)), 3), InChain(Node("a", Part("mod.first", 10)), 0),
                InChain(Node("b"), 1), InChain(Node("other", Part("mod.other", 5)), 0, "other"),
                InChain(Node("beside", Part("mod.beside", 5)), 0, "chain", 1));
            Assert.Equal("outside mod.first@10", Text(marks, "a"));
            Assert.Equal("outside mod.first@10", Text(marks, "b"));
            Assert.Equal("outside mod.first@10, outside mod.late@30", Text(marks, "c"));
        }

        [Fact]
        public void AnAncestorBehindASplit_IsOnTheWay_AndASiblingIsNot()
        {
            var marks = Run(Node("launch", Part("mod.booster", 10)), After(Of(Node("lander", Part("mod.leg", 50)), 9, GuidB), 50, "launch"),
                After(Node("stage", Part("mod.tank", 50)), 50, "launch"), After(Of(Node("kerbal"), 10, null), 70, "lander"));
            Assert.Equal("outside mod.booster@10, outside mod.leg@50", Text(marks, "lander"));
            Assert.Equal("outside mod.booster@10, outside mod.tank@50", Text(marks, "stage"));
            Assert.Equal("outside mod.booster@10, outside mod.leg@50", Text(marks, "kerbal"));
            Assert.Equal("outside mod.booster@10", Text(marks, "launch"));
        }

        /// <summary>A recording can go on past a separation: what its vessel takes on then was never aboard what left it.</summary>
        [Fact]
        public void WhatAShipTakesOnAfterTheSplit_IsNotOnTheWayOfWhatLeftIt()
        {
            var marks = Run(Node("ship", Part("mod.engine", 10), Part("mod.antenna", 60)), After(Of(Node("probe"), 9, GuidB), 50, "ship"),
                After(Of(Node("later"), 11, GuidB), 60, "ship"));
            Assert.Equal("outside mod.engine@10", Text(marks, "probe"));
            Assert.Equal("outside mod.engine@10, outside mod.antenna@60", Text(marks, "later"));
        }

        /// <summary>Two ships of one craft file have one id, so only their launches tell them apart.</summary>
        [Theory]
        [InlineData(Station)]
        [InlineData(Ship)]
        public void ADock_MarksFromTheMerge_AndNeverThroughTheAbsorbedPartnersLaunch(uint partnerPid)
        {
            var marks = Run(Node("ship", Part("mod.engine", 10)), Of(Node("partner", Part("mod.lab", 5), Part("mod.dropped", 5)), partnerPid, GuidB),
                After(Node("docked", Part("mod.lab", 80)), 80, "partner", "ship"), After(Of(Node("undocked"), 12, null), 90, "docked"));
            Assert.Equal("outside mod.engine@10, outside mod.lab@80", Text(marks, "docked"));
            Assert.Equal("outside mod.engine@10, outside mod.lab@80", Text(marks, "undocked"));
        }

        [Fact]
        public void AMergeWhoseVesselNobodyCanTell_FollowsBoth()
        {
            foreach (string guid in new[] { null, GuidA })
            {
                // Both are of the ship's launch as far as is known, or neither is.
                Assert.Equal("outside mod.b@5, outside mod.a@10", Text(Run(Of(Node("a", Part("mod.a", 10)), Ship, guid), Of(Node("b", Part("mod.b", 5)), Ship, guid),
                    After(Of(Node("m"), Ship, guid), 80, "a", "b")), "m"));
                Assert.Equal("outside mod.b@5, outside mod.a@10", Text(Run(Of(Node("a", Part("mod.a", 10)), Ship, guid), Of(Node("b", Part("mod.b", 5)), Ship, guid),
                    After(Of(Node("m"), Station, GuidB), 80, "a", "b")), "m"));
            }
        }

        [Fact]
        public void APartWithChangedValues_MarksLikeOneOutside_AndSaysWhy()
        {
            PathNode ship = Node("ship"), probe = After(Of(Node("probe", Part("mod.engine", 50)), 9, GuidB), 50, "ship");
            ship.Changed.Add(Part("rtg", 20));
            ship.Changed.Add(Part("adapter", 60));
            probe.Changed.Add(Part("rtg", 50));
            var marks = Run(ship, probe);
            Assert.Equal("changed rtg@20, changed adapter@60", Text(marks, "ship"));
            Assert.Equal("changed rtg@20, outside mod.engine@50", Text(marks, "probe"));

            // One name has one row, and of one moment the reason everybody can check.
            ship.Parts.Add(Part("rotor", 20));
            ship.Changed.Add(Part("rotor", 20));
            Assert.Equal("outside rotor@20, changed rtg@20, changed adapter@60", Text(Run(ship), "ship"));
        }

        [Fact]
        public void AParentThatIsNotThere_AndARecordingThatIsItsOwnAncestor_StopTheWay()
        {
            Assert.Equal("outside mod.a@10", Text(Run(After(Node("a", Part("mod.a", 10)), 10, "gone", null)), "a"));
            PathNode[] ring = { After(Node("a", Part("mod.a", 10)), 100, "c"), After(Node("b", Part("mod.b", 10)), 100, "a"),
                After(InChain(Node("c", Part("mod.c", 10)), 1), 100, "b", "c") };
            var marks = Run(ring);
            Assert.Equal(3, marks.Count);
            var other = Run(ring.Reverse().ToArray());
            foreach (PathNode node in ring)
            {
                Assert.Contains("outside mod." + node.Id + "@10", Text(marks, node.Id));
                Assert.Equal(Text(marks, node.Id), Text(other, node.Id));
            }
        }

        [Fact]
        public void OnlyTheEarliestFewAreListed_EachForItself()
        {
            PathNode ship = Node("a", Enumerable.Range(0, 40).Select(p => Part("mod.part" + p.ToString("D2"), 1000 - p)).ToArray());
            var marks = Run(ship, After(Node("b", Part("aa", 5)), 963, "a"));
            Assert.Equal("outside mod.part39@961, outside mod.part38@962, outside mod.part37@963, outside mod.part36@964", Text(marks, "a"));
            Assert.Equal("outside aa@5, outside mod.part39@961, outside mod.part38@962, outside mod.part37@963", Text(marks, "b"));
        }

        [Fact]
        public void AChainOfThousands_CostsLittle_AndFillsNoStack()
        {
            var nodes = new List<PathNode>();
            for (int i = 0; i < 40000; i++)
            {
                PathNode node = i % 2 == 0 ? InChain(Node("n" + i.ToString("D6")), i / 2)
                    : After(Node("n" + i.ToString("D6")), i, "n" + (i - 1).ToString("D6"));
                node.Parts.Add(Part("mod.engine", i));
                nodes.Add(node);
            }
            nodes.Reverse();
            var watch = Stopwatch.StartNew();
            var marks = Run(nodes.ToArray());
            Console.WriteLine("walk of 40000 recordings: " + watch.Elapsed.TotalMilliseconds.ToString("F0", CultureInfo.InvariantCulture) + " ms");
            Assert.True(watch.Elapsed.TotalSeconds < 5, watch.Elapsed.ToString());
            Assert.Equal(40000, marks.Count);
            Assert.All(marks.Values, rows => Assert.Equal(0, Assert.Single(rows).UT));
        }

        /// <summary>The rule is written twice, because <c>RaceCore</c> may not name a recording.</summary>
        [Fact]
        public void TheLaunchRule_IsTheOneOfTheRecordings()
        {
            var sides = (from pid in new uint[] { 0, Ship, Station }
                from guid in new[] { null, "", "  ", GuidA, GuidA.ToUpperInvariant(), new Guid(GuidA).ToString("B"), " " + GuidA, GuidB, "not a guid", Guid.Empty.ToString("N") }
                select new { pid, guid }).ToList();
            int same = 0;
            foreach (var a in sides)
            {
                foreach (var b in sides)
                {
                    bool expected = VesselLaunchIdentity.RecordingsShareLaunch(new Recording { VesselPersistentId = a.pid, RecordedVesselGuid = a.guid },
                        new Recording { VesselPersistentId = b.pid, RecordedVesselGuid = b.guid });
                    same += expected ? 1 : 0;
                    Assert.True(expected == UncountedPathWalk.ShareLaunch(Of(Node("a"), a.pid, a.guid), Of(Node("b"), b.pid, b.guid)),
                        a + " and " + b);
                }
            }
            Assert.InRange(same, 1, sides.Count * sides.Count - 1);
        }
    }
}
