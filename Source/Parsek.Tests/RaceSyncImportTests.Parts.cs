using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    // The parts that keep a flight from scoring, a standing's rows against the files it names (multiplayer R3E-25;
    // design 7.12): who left one out is found out, and nobody else is.
    public partial class RaceSyncImportTests
    {
        private const string Accused = "rival's flight has a part that its standing does not say", GuidA = "0123456789abcdef0123456789abcdef",
            GuidB = "fedcba9876543210fedcba9876543210";
        private static readonly string PartsMark = WitnessLog.Mark(WitnessLog.WordParts);

        /// <summary>The reader as the game has it, and what it was asked to read.</summary>
        private sealed class CountedReader : IPayloadPathNodes
        {
            private readonly PayloadPathNodes real;
            internal readonly List<string> Opened = new List<string>();
            /// <summary>What opening a file takes, in milliseconds.</summary>
            internal int Takes;

            internal CountedReader(RaceFolderBuilder race)
            {
                real = new PayloadPathNodes(race.Content, race.Manifest.PartSets);
            }

            public UncountedPathWalk PathWalk => real.PathWalk;

            public IEnumerator<string> Read(RaceFileKind kind, string id, byte[] file, PayloadPaths into)
            {
                Opened.Add(kind + " " + id);
                Thread.Sleep(Takes);
                return real.Read(kind, id, file, into);
            }
        }

        /// <summary>A flight with a craft of these parts (<see cref="RaceExportUncountedTests.Craft"/>).</summary>
        private static RecordingBuilder Ship(string id, double start, double end, params string[] parts)
        {
            return RaceFolderBuilder.Flight(id, start, end).WithGhostVisualSnapshot(RaceExportUncountedTests.Craft(parts)).WithVesselPersistentId(7);
        }

        private static RecordingBuilder Piece(RecordingBuilder flight, string chain, int index)
        {
            return flight.WithChainId(chain).WithChainIndex(index);
        }

        private static RecordingBuilder Ended(RecordingBuilder flight)
        {
            return flight.WithTerminalState((int)TerminalState.Landed);
        }

        private static RecordingBuilder Places(RecordingBuilder flight, double ut, uint id, string part)
        {
            return flight.AddPartEvent(ut, id, (int)PartEventType.InventoryPartPlaced, part);
        }

        private static BranchPoint Joint(string id, BranchPointType type, double ut, string parents, string children)
        {
            return new BranchPoint
            {
                Id = id, UT = ut, Type = type, ParentRecordingIds = parents.Split(' ').ToList(), ChildRecordingIds = children.Split(' ').ToList(),
            };
        }

        /// <summary>A race whose content table is the made-up one, and in which parts of mods do not count.</summary>
        private static RaceFolderBuilder WithTable()
        {
            var race = new RaceFolderBuilder { Content = SyntheticRaceContent.Table() };
            race.Manifest.PartSets = new[] { RacePartSets.MakingHistory };
            return race;
        }

        /// <summary>Ana shares a flight of counted parts, then a mission in which a stage of a mod's booster flew on.</summary>
        private RacePlayerBuilder AnaFliesAMod()
        {
            race = WithTable();
            payload = new CountedReader(race);
            return race.Player("Ana").Fly(Ended(Ship("a1", 100, 150, "probeCore"))).Share("2026-12-22T18:30:00Z")
                .Fly(Ship("a2", 200, 260, "probeCore", "mod.booster"), Ended(Ship("a4", 260, 400, "probeCore")))
                .Joined("a2", Joint("bp", BranchPointType.Undock, 260, "a2", "a4")).Share("2026-12-22T19:00:00Z");
        }

        /// <summary>The import's own steps over a player's newest standing and all files of it: by flight what they show.</summary>
        private static Dictionary<string, List<StandingMark>> ShownBy(RacePlayerBuilder player, PayloadPathNodes reader)
        {
            SortedDictionary<string, byte[]> files = player.Files();
            var shown = new Dictionary<string, List<StandingMark>>();
            List<RivalFile> named = RivalFile.Of(player.Newest);
            foreach (RivalFile tree in named.Where(f => f.IsTree))
            {
                PayloadPaths mission = Read(reader, tree.FileKind, tree.Id, files["payload/trees/" + tree.Name]);
                Assert.Null(mission.Reason);
                var flights = new Dictionary<string, List<PayloadPaths>>();
                foreach (IGrouping<string, RivalFile> flight in named.Where(f => f.TreeName == tree.Name).GroupBy(f => f.Id))
                    flights[flight.Key] = flight.Select(f => Read(reader, f.FileKind, f.Id, files["payload/" + f.Name])).ToList();
                Assert.All(flights.Values.SelectMany(f => f), f => Assert.Null(f.Reason));
                foreach (KeyValuePair<string, List<StandingMark>> marks in RivalImport.Shown(mission, flights, reader.PathWalk))
                    shown.Add(marks.Key, marks.Value);
            }
            return shown;
        }

        /// <summary>To its end or its first reason, as the import reads it.</summary>
        private static PayloadPaths Read(IPayloadPathNodes reader, RaceFileKind kind, string id, byte[] file, int steps = 5000)
        {
            var read = new PayloadPaths();
            try
            {
                IEnumerator<string> all = reader.Read(kind, id, file, read);
                while (read.Reason == null && all.MoveNext())
                {
                    read.Reason = all.Current;
                    Assert.True(steps-- > 0, "it does not end");
                }
            }
            catch (Exception ex)
            {
                read.Reason = ex.GetType().Name;
            }
            return read;
        }

        private static string Rows(IEnumerable<StandingMark> marks)
        {
            return string.Join(", ", marks.Select(m => m.Detail + "@" + Math.Round(m.UT, 1).ToString("R", CultureInfo.InvariantCulture)));
        }

        private int Accusations()
        {
            return logLines.Count(l => l.Contains(Accused));
        }

        // ------------------------------------------------------------------ who is honest

        /// <summary>
        /// Every shape of <see cref="RaceExportUncountedTests"/>, one mission each, all in one standing: what its owner's
        /// game lists from the own recordings, and what the shared files show.
        /// </summary>
        private static RacePlayerBuilder EveryShape(RaceFolderBuilder race)
        {
            RecordingBuilder engineer = Places(Piece(Ended(Ship("c2", 220, 240, "probeCore", "mod.antenna")), "attached", 1), 230, 2, "mod.antenna");
            RecordingBuilder off = Piece(Ship("d1", 210, 220, "probeCore", "mod.antenna"), "taken-off", 0)
                .AddPartEvent(215, 2, (int)PartEventType.InventoryPartRemoved, "mod.antenna");
            var replaced = Places(Piece(Ship("j2", 250, 290, "probeCore", "mod.lamp"), "again", 1), 270, 2, "mod.lamp");
            return race.Player("Ana")
                .Fly(Ended(Ship("a1", 10, 20, "probeCore", "mod_engine_4294", "mod.clamp:LaunchClamp", "probeCore[mod.chip]", "liquidEngineT91[rtg]", "rotor")))
                .Fly(Piece(Ship("c1", 210, 220, "probeCore", "mod.antenna"), "attached", 0), engineer)
                .Fly(off, Places(Piece(Ended(Ship("d2", 220, 240, "probeCore", "mod.antenna")), "taken-off", 1), 230, 2, "mod.antenna"))
                .Fly(Places(Places(Ended(Ship("e1", 10, 40, "probeCore")), 12, 99, "unknown"), 25, 97, "mod_lamp"))
                .Fly(Ship("f1", 10, 80, "probeCore").WithRecordedVesselGuid(GuidA), Ship("f2", 5, 80, "mod.lab", "mod.booster").WithRecordedVesselGuid(GuidB),
                    Ended(Ship("f3", 80, 90, "probeCore", "mod.lab")).WithRecordedVesselGuid(GuidA))
                .Joined("f1", Joint("bp", BranchPointType.Dock, 80, "f2 f1", "f3"))
                .Fly(Ended(Ship("g1", 10, 40, "mod.pack[mod.lamp]")), Ended(Ship("g2", 20, 40, "rtg")), Ended(Ship("g3", 30, 40, "rtg")))
                .Joined("g1", Joint("bp1", BranchPointType.InventoryTransfer, 20, "g1", "g2"), Joint("bp2", BranchPointType.GroundPartPlaced, 30, "g1", "g3"))
                // The part an engineer attached in the half that was replaced is in the snapshot of the half that was kept.
                .Fly(Piece(Ship("j1", 210, 250, "probeCore", "mod.lamp"), "again", 0), replaced, Ended(Ship("j3", 250, 295, "probeCore")))
                .Joined("j1", Joint("bp", BranchPointType.Undock, 250, "j2", "j3")).Replaces("j2", "j3")
                .Fly(Ship("k1", 10, 50, "rtg").WithToolUse(ToolKind.ContentDiffers, "part:rtg", 12.5), Ended(Ship("k2", 50, 60, "probeCore")))
                .Joined("k1", Joint("bp", BranchPointType.Undock, 50, "k1", "k2"))
                .Fly(Ended(RaceFolderBuilder.Flight("l1", 10, 20).WithGhostVisualSnapshot((ConfigNode)null).WithVesselSnapshot(RaceExportUncountedTests.Craft("mod.engine"))))
                .Share("2026-12-22T18:30:00Z");
        }

        [Fact]
        public void TheFilesShowWhatTheOwnerLists_ButWhatIsStowedAndWhatWasReplaced()
        {
            race = WithTable();
            RacePlayerBuilder ana = EveryShape(race);
            Dictionary<string, List<StandingMark>> shown = ShownBy(ana, new PayloadPathNodes(race.Content, race.Manifest.PartSets));
            string[] both = ana.Newest.Recordings.OrderBy(r => r.Id, StringComparer.Ordinal).Select(r =>
            {
                List<StandingMark> marks;
                return r.Id + ": " + Rows(r.Uncounted) + " | " + (shown.TryGetValue(r.Id, out marks) ? Rows(marks) : "");
            }).ToArray();
            Assert.Equal(new[]
            {
                "a1: mod.chip@10, mod.engine@10, rotor@10 | mod.engine@10, rotor@10",
                "c1:  | ",
                "c2: mod.antenna@230 | mod.antenna@230",
                "d1: mod.antenna@210 | mod.antenna@210",
                "d2: mod.antenna@210 | mod.antenna@210",
                "e1: mod.lamp@25 | mod.lamp@25",
                "f1:  | ",
                "f2: mod.booster@5, mod.lab@5 | mod.booster@5, mod.lab@5",
                "f3: mod.lab@80 | mod.lab@80",
                "g1: mod.lamp@10, mod.pack@10 | mod.pack@10",
                "g2:  | ",
                "g3: mod.lamp@10, mod.pack@10 | mod.pack@10",
                "j1:  | ",
                "j3:  | ",
                "k1: rtg@12.5 | ",
                "k2: rtg@12.5 | ",
                "l1: mod.engine@10 | mod.engine@10",
            }, both);
        }

        [Fact]
        public void AnHonestPlayer_IsNotAccused_WhateverWasFlown()
        {
            race = WithTable();
            payload = new CountedReader(race);
            EveryShape(race);
            WriteShared();
            Poll(3);
            Assert.StartsWith("Applied 1 ", Said(Ana));
            Assert.Empty(VerdictOf(Ana).Marks);
            Assert.Single(logLines, l => l.Contains("[INFO][RaceSync] parts checked: player=" + Ana + " seq=1 flights=17 uncounted=10 ms="));
            Assert.Equal(0, Warnings());
            Assert.Equal(payload.Opened.Distinct().Count(), payload.Opened.Count);
        }

        /// <summary>A part of a mod the creator ticked is a part like any other (multiplayer R1-28).</summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void APartOfTheGamesMod_IsListedByNobody(bool ticked)
        {
            race = WithTable();
            if (ticked)
            {
                RaceContentTable table;
                string reason;
                Assert.True(RaceContentTable.TryParse(RaceGameTableTests.Bytes(SyntheticRaceContent.Seen(), "MechJeb2"), RaceGameTable.MaxLines, true,
                    out table, out reason), reason);
                race.Content = table;
            }
            payload = new CountedReader(race);
            RacePlayerBuilder ana = race.Player("Ana").Fly(Ended(Ship("a1", 10, 20, "probeCore", "mumech.box"))).Share("2026-12-22T18:30:00Z");
            Assert.Equal(ticked ? "" : "mumech.box@10", Rows(ana.Newest.Recordings.Single().Uncounted));
            WriteShared();
            Poll(3);
            Assert.StartsWith("Applied 1 ", Said(Ana));
            Assert.Empty(VerdictOf(Ana).Marks);
            Assert.Equal(0, Accusations());
        }

        /// <summary>
        /// Missions nobody would think of: chains, stages, docks and flights flown again, parts attached and taken off at any
        /// time. Whatever a file shows, its owner's game listed at that date or before.
        /// </summary>
        [Theory]
        [InlineData(4000)]
        [InlineData(4003)]
        [InlineData(4006)]
        [InlineData(4009)]
        public void NoMission_ShowsMoreInItsFiles_ThanItsOwnerListed(int firstSeed)
        {
            race = WithTable();
            var reader = new PayloadPathNodes(race.Content, race.Manifest.PartSets);
            int found = 0, same = 0, replaced = 0;
            for (int seed = firstSeed; seed < firstSeed + 3; seed++)
            {
                var random = new Random(seed);
                RacePlayerBuilder player = race.Player("Ana");
                var plain = new HashSet<string>();
                for (int mission = 0; mission < 10; mission++)
                {
                    if (new RandomMission(random, "m" + mission + "x").FlyBy(player))
                        plain.Add("tree-m" + mission + "x0");
                    else
                        replaced++;
                }
                player.Share("2026-12-22T18:30:00Z");
                race.Players.Clear();
                Dictionary<string, List<StandingMark>> shown = ShownBy(player, reader);
                foreach (StandingRecording row in player.Newest.Recordings)
                {
                    List<StandingMark> marks;
                    string what = "seed " + seed + " " + row.Id + ": " + Rows(row.Uncounted) + " | ";
                    if (shown.TryGetValue(row.Id, out marks))
                    {
                        found++;
                        Assert.True(row.Uncounted.Count > 0 && row.Uncounted[0].UT <= marks[0].UT + PathDates.Slack, what + Rows(marks));
                    }
                    if (!plain.Contains(row.TreeId))
                        continue;
                    // Nothing was replaced and every launch is known: then the files show all of it.
                    Assert.Equal(what + Rows(row.Uncounted), what + (marks != null ? Rows(marks) : ""));
                    same++;
                }
            }
            Assert.True(found > 100 && same > 50 && replaced > 10, found + " " + same + " " + replaced);
        }

        private sealed class RandomMission
        {
            private sealed class Line
            {
                internal readonly List<RecordingBuilder> Pieces = new List<RecordingBuilder>();
                internal double Start, End;
                internal string Guid;
                internal uint Pid;
                internal bool IsEnded;
                internal string Last => Pieces[Pieces.Count - 1].GetRecordingId();
            }

            private readonly Random random;
            private readonly string prefix;
            private readonly List<Line> lines = new List<Line>();
            private readonly List<BranchPoint> joints = new List<BranchPoint>();
            private readonly List<string[]> again = new List<string[]>();
            private int flights;
            private bool isPlain = true;

            internal RandomMission(Random random, string prefix)
            {
                this.random = random;
                this.prefix = prefix;
            }

            private bool Chance(double of) => random.NextDouble() < of;

            /// <summary>False when a flight was replaced or a launch is not known: then the files show less.</summary>
            internal bool FlyBy(RacePlayerBuilder player)
            {
                Add(100, null, 7);
                for (int i = random.Next(6); i > 0; i--)
                    GoOn(lines[random.Next(lines.Count)]);
                foreach (Line line in lines.Where(l => !l.IsEnded))
                    Ended(line.Pieces[line.Pieces.Count - 1]);
                RecordingBuilder[] mission = lines.SelectMany(l => l.Pieces).ToArray();
                // A recording names the last of the branch points it is a parent at.
                player.Fly(mission).Joined(mission[0].GetRecordingId(), joints.OrderBy(j => j.UT).ToArray());
                again.ForEach(pair => player.Replaces(pair[0], pair[1]));
                return isPlain;
            }

            private void GoOn(Line from)
            {
                double cut = from.Start + 10 + random.NextDouble() * (from.End - from.Start - 10);
                int what = random.Next(5);
                if (what == 0)
                {
                    // The ship flies on: a stage, or debris.
                    Line stage = Add(cut, null, Pid());
                    Join(Chance(0.5) ? BranchPointType.JointBreak : BranchPointType.Breakup, cut, new[] { PieceAt(from, cut) }, stage);
                }
                else if (from.IsEnded)
                {
                    return;
                }
                else if (what == 1)
                {
                    from.IsEnded = true;
                    Line one = Add(from.End, from.Guid, from.Pid), other = Add(from.End, null, Pid());
                    Join(Chance(0.5) ? BranchPointType.Undock : BranchPointType.EVA, from.End, new[] { from.Last }, one, other);
                }
                else if (what == 2)
                {
                    Line partner = Add(from.End - 30, null, Pid(), from.End);
                    if (partner.Pieces.Count == 0)
                        return;
                    partner.IsEnded = from.IsEnded = true;
                    Line docked = Add(from.End, from.Guid, from.Pid);
                    Join(BranchPointType.Dock, from.End, new[] { from.Last, partner.Last }, docked);
                }
                else if (from.Pieces.Count > 1)
                {
                    // Flown again from a separation in it: the piece after the cut is replaced, the ones before it are kept.
                    isPlain = false;
                    from.IsEnded = true;
                    string old = from.Last;
                    double at = from.Pieces[from.Pieces.Count - 1].GetStartUT();
                    Line flown = Add(at, from.Guid, from.Pid);
                    Join(BranchPointType.Undock, at, new[] { old }, flown);
                    again.Add(new[] { old, flown.Pieces[0].GetRecordingId() });
                }
            }

            // Two crafts of one file are common.
            private uint Pid() => Chance(0.5) ? 7u : (uint)random.Next(8, 12);

            private string PieceAt(Line line, double ut)
            {
                return line.Pieces.Last(p => p.GetStartUT() <= ut).GetRecordingId();
            }

            private void Join(BranchPointType type, double ut, string[] parents, params Line[] children)
            {
                joints.Add(new BranchPoint
                {
                    Id = prefix + "bp" + joints.Count, UT = ut, Type = type, ParentRecordingIds = parents.ToList(),
                    ChildRecordingIds = children.Select(c => c.Pieces[0].GetRecordingId()).ToList(),
                });
            }

            private Line Add(double start, string guid, uint pid, double? end = null)
            {
                var line = new Line { Start = start, End = end ?? start + 40 + random.Next(60), Guid = guid ?? new Guid(random.Next(), 1, 1, new byte[8]).ToString("N"), Pid = pid };
                lines.Add(line);
                bool isKnown = !Chance(0.1);
                isPlain &= isKnown;
                var parts = new List<string> { "probeCore" };
                var moves = new List<PartMove>();
                for (int i = random.Next(5); i > 0; i--)
                {
                    string name = Chance(0.3) ? "rtg" : "mod.p" + random.Next(6);
                    parts.Add(name);
                    double at = start + random.NextDouble() * (line.End - start);
                    // Attached later; and some of those had been taken off first, so they were there from the start.
                    if (Chance(0.6))
                        moves.Add(new PartMove { PartId = (uint)parts.Count, Name = name, UT = at, IsPlaced = true });
                    if (Chance(0.2))
                        moves.Add(new PartMove { PartId = (uint)parts.Count, Name = name, UT = start + (at - start) * random.NextDouble(), IsPlaced = false });
                }
                int pieces = 1 + random.Next(3);
                double length = (line.End - start) / pieces;
                for (int i = 0; i < pieces; i++)
                {
                    double from = start + i * length, to = i == pieces - 1 ? line.End : from + length;
                    RecordingBuilder piece = Ship(prefix + flights++, from, to, parts.ToArray()).WithVesselPersistentId(pid);
                    if (isKnown)
                        piece.WithRecordedVesselGuid(line.Guid);
                    if (pieces > 1)
                        Piece(piece, prefix + "chain" + lines.Count, i);
                    foreach (PartMove move in moves.Where(m => m.UT >= from && (m.UT < to || i == pieces - 1)))
                        piece.AddPartEvent(move.UT, move.PartId, (int)(move.IsPlaced ? PartEventType.InventoryPartPlaced : PartEventType.InventoryPartRemoved), move.Name);
                    line.Pieces.Add(piece);
                }
                return line;
            }
        }

        /// <summary>A part that is stowed, or a flight that was replaced, is in no file.</summary>
        [Fact]
        public void APartThatNoFileShows_IsNotHeldAgainstThePlayer_AndAChangedOneIsNotChecked()
        {
            AnaFliesAMod().Says(s =>
            {
                s.Recordings.Single(r => r.Id == "a1").Uncounted.Add(new StandingMark { MarkKind = UncountedPathWalk.WhyOutside, Detail = "mod.stowed", UT = 100 });
                s.Recordings.Single(r => r.Id == "a4").Uncounted.Insert(0, new StandingMark { MarkKind = UncountedPathWalk.WhyChanged, Detail = "probeCore", UT = 90 });
            });
            WriteShared();
            Poll(2);
            Assert.StartsWith("Applied 2 ", Said(Ana));
            Assert.Single(logLines, l => l.Contains("parts checked: player=" + Ana + " seq=2 flights=3 uncounted=2 ms="));
            Assert.Equal(0, Warnings());
        }

        [Theory]
        [MemberData(nameof(EveryFault))]
        public void AFaultOfTheFolder_AccusesNobodyOfAPart(string name)
        {
            AnaFliesAMod().With((RaceFault)Enum.Parse(typeof(RaceFault), name));
            WriteShared();
            Poll(4);
            Assert.Equal(0, Accusations());
        }

        // ------------------------------------------------------------------ who is not

        [Theory]
        [InlineData(double.NaN, "a2")]
        [InlineData(200.5, "a2")]
        [InlineData(200.5, "a4")]
        [InlineData(double.NaN, "a4")]
        public void AStandingThatLeavesAPartOut_IsWithdrawn_UntilThePlayerSharesARightOne(double said, string flight)
        {
            RacePlayerBuilder ana = AnaFliesAMod();
            WriteShared();
            ana.Says(s =>
            {
                List<StandingMark> rows = s.Recordings.Single(r => r.Id == flight).Uncounted;
                StandingMark row = rows.Single();
                rows.Clear();
                if (!double.IsNaN(said))
                {
                    row.UT = said;
                    rows.Add(row);
                }
            });
            WriteShared();
            Poll();
            Assert.Equal("KeptPrevious 1 3/3", Said(Ana));
            Assert.Equal(new[] { PartsMark }, VerdictOf(Ana).Marks);
            Assert.Single(logLines, l => l.Contains("[WARN][RaceSync] " + Accused + ": player=" + Ana + " seq=2 recording=" + flight + " part=mod.booster ut=200"));
            Assert.Single(logLines, l => l.Contains("[WARN][RaceSync] rival's standing withdrawn: player=" + Ana + " seq=2 file=000002.pstd reason=" + WitnessLog.WordParts));
            Assert.Contains(logLines, l => l.Contains("[INFO][RaceSync] parts checked: player=" + Ana + " seq=2 flights=3 uncounted=2 ms="));
            // The board's note comes of it (RacePlayerNotes).
            Assert.Equal(new[] { PartsMark }, board.Players.Single(p => p.PlayerId == Ana).Marks);

            // Said once, and it stays out: over more looks, in the next game, and in a scene load from the cache alone.
            int warnings = Warnings(), opened = payload.Opened.Count;
            Poll(3);
            StartGame();
            Poll(3);
            Assert.Equal("KeptPrevious 1 3/3", Said(Ana));
            Assert.Equal(new[] { PartsMark }, VerdictOf(Ana).Marks);
            Assert.Equal(warnings, Warnings());
            Assert.Equal(opened, payload.Opened.Count);
            AssertTheCacheAloneSaysTheSame();

            // Her game never wrote it, so her next share says it again.
            ana.Fly(Ended(Ship("a5", 500, 550, "probeCore"))).Share("2026-12-22T20:00:00Z");
            WriteShared();
            Poll();
            Assert.StartsWith("Applied 3 ", Said(Ana));
            Assert.Empty(VerdictOf(Ana).Marks);
            Assert.Equal(1, Accusations());
        }

        /// <summary>More of them than have their turn in one look: each is found out once, and none comes back.</summary>
        [Fact]
        public void ManyStandingsThatLeaveAPartOut_AreEachWithdrawnOnce()
        {
            RacePlayerBuilder ana = AnaFliesAMod().Says(s => s.Recordings.ForEach(r => r.Uncounted.Clear()));
            for (int i = 1; i <= 6; i++)
                ana.Fly(Ended(Ship("b" + i, 500 + 100 * i, 550 + 100 * i, "probeCore"))).Share("2026-12-22T20:0" + i + ":00Z")
                    .Says(s => s.Recordings.ForEach(r => r.Uncounted.Clear()));
            WriteShared();
            Poll(8);
            Assert.Equal("KeptPrevious 1 3/3", Said(Ana));
            Assert.Equal(new[] { PartsMark }, VerdictOf(Ana).Marks);
            Assert.Equal(7, Accusations());
            Assert.DoesNotContain(logLines, l => l.Contains("rival's mark cleared"));
            Assert.Equal(payload.Opened.Distinct().Count(), payload.Opened.Count);
        }

        /// <summary>The board has the standing for as long as its files are on their way, and the check needs them all.</summary>
        [Fact]
        public void ALateFile_IsWaitedFor_AndTheStandingCountsUntilThen()
        {
            AnaFliesAMod().Says(s => s.Recordings.Single(r => r.Id == "a4").Uncounted.Clear()).With(RaceFault.Placeholder);
            WriteShared();
            Poll();
            Assert.StartsWith("Applied 2 ", Said(Ana));
            Assert.NotNull(board);
            Assert.Empty(payload.Opened);
            for (int look = 0; look < 6 && Accusations() == 0; look++)
                Poll();
            Assert.Equal("KeptPrevious 1 3/3", Said(Ana));
        }

        [Theory]
        [InlineData(nameof(RaceFault.MissingPayload))]
        [InlineData(nameof(RaceFault.NewerRaceFormat))]
        [InlineData(nameof(RaceFault.NewerRecording))]
        [InlineData(nameof(RaceFault.DamagedTree))]
        [InlineData(nameof(RaceFault.DamagedGhost))]
        [InlineData(nameof(RaceFault.GhostUnpacksPastItsLength))]
        [InlineData(nameof(RaceFault.TrajectoryUnpacksPastTheLimit))]
        [InlineData(nameof(RaceFault.TooLargeGhost))]
        [InlineData(nameof(RaceFault.WrongTree))]
        [InlineData(nameof(RaceFault.NoProofs))]
        [InlineData(nameof(RaceFault.TwiceInTree))]
        [InlineData(nameof(RaceFault.WrongRecording))]
        [InlineData(nameof(RaceFault.TooMuchWork))]
        public void WhatCannotBeRead_IsNoFinding(string fault)
        {
            AnaFliesAMod().Says(s => s.Recordings.ForEach(r => r.Uncounted.Clear())).With((RaceFault)Enum.Parse(typeof(RaceFault), fault));
            WriteShared();
            Poll(5);
            Assert.Equal(0, Accusations());
            Assert.DoesNotContain(PartsMark, VerdictOf(Ana).Marks);
        }

        [Fact]
        public void WithoutAContentTable_NothingIsChecked()
        {
            AnaFliesAMod().Says(s => s.Recordings.ForEach(r => r.Uncounted.Clear()));
            payload = null;
            WriteShared();
            Poll(2);
            Assert.StartsWith("Applied 2 ", Said(Ana));
            Assert.DoesNotContain(logLines, l => l.Contains("parts checked"));
        }

        /// <summary>The one that the final board is made of is checked as well, though a newer one is in effect.</summary>
        [Fact]
        public void TheStandingFromBeforeTheEnd_IsCheckedToo()
        {
            RacePlayerBuilder ana = AnaFliesAMod().Says(s => s.Recordings.ForEach(r => r.Uncounted.Clear()));
            race.EndsAt("2026-12-22T20:00:00Z");
            ana.Fly(Ended(Ship("a5", 500, 550, "probeCore"))).Share("2026-12-22T21:00:00Z");
            WriteShared();
            Poll(2);
            Assert.Single(logLines, l => l.Contains(Accused + ": player=" + Ana + " seq=2 "));
            Assert.Equal("KeptPrevious 3 11/11", Said(Ana));
            Assert.Equal(new[] { PartsMark }, VerdictOf(Ana).Marks);
            Assert.Null(VerdictOf(Ana).Kept(2));
            Assert.Equal(1, VerdictOf(Ana).Kept(1).Seq);

            // Its own bytes are the ones that were seen, and that settles nothing.
            Poll(3);
            StartGame();
            Poll(3);
            Assert.Equal(new[] { PartsMark }, VerdictOf(Ana).Marks);
            Assert.Null(VerdictOf(Ana).Kept(2));
            Assert.Equal(1, Accusations());
        }

        // ------------------------------------------------------------------ what it costs

        [Fact]
        public void AFrame_OpensOneFile_AndNoneIsOpenedTwice()
        {
            RacePlayerBuilder ana = AnaFliesAMod();
            WriteShared();
            RaceSyncDriver driver = Begin();
            for (int before = 0; driver.Step(); before = payload.Opened.Count)
                Assert.InRange(payload.Opened.Count - before, 0, 1);
            driver.Stop();
            Assert.Equal(new[] { "Tree tree-a1", "Tree tree-a2", "Trajectory a1", "Ghost a1", "Trajectory a2", "Ghost a2", "Trajectory a4", "Ghost a4" }.OrderBy(o => o),
                payload.Opened.OrderBy(o => o));

            // A longer race: only the new mission's files.
            payload.Opened.Clear();
            ana.Fly(Ended(Ship("a5", 500, 550, "probeCore"))).Share("2026-12-22T20:00:00Z");
            WriteShared();
            Poll(2);
            Assert.Equal(new[] { "Tree tree-a5", "Trajectory a5", "Ghost a5" }, payload.Opened);

            // And of a standing that was checked none in the next game.
            payload.Opened.Clear();
            StartGame();
            Poll(2);
            Assert.StartsWith("Applied 3 ", Said(Ana));
            Assert.Empty(payload.Opened);
            Assert.Contains("partsChecked = True", Encoding.UTF8.GetString(folder.Files[AnaCache + RacePaths.WitnessFileName]));
        }

        /// <summary>A later build may read it, so it is tried again in the next game, once.</summary>
        [Fact]
        public void AStandingWithAFileOfNoUse_IsTriedOnceInAGame()
        {
            AnaFliesAMod().With(RaceFault.NewerRecording);
            WriteShared();
            Poll(3);
            Assert.Single(logLines, l => l.Contains("parts checked: player=" + Ana + " seq=2 flights=1 uncounted=0 ms=") && l.EndsWith(" missionsNotRead=1"));
            int opened = payload.Opened.Count;
            StartGame();
            Poll(3);
            Assert.Equal(2 * opened, payload.Opened.Count);
            Assert.DoesNotContain("partsChecked", Encoding.UTF8.GetString(folder.Files[AnaCache + RacePaths.WitnessFileName]));
        }

        /// <summary>A small file can be made to unpack to a great deal: each stands the game still, so there is an end to them.</summary>
        [Fact]
        public void FilesThatTakeLong_AreGivenUpForTheVisit()
        {
            RacePlayerBuilder ana = AnaFliesAMod();
            WriteShared();
            payload.Takes = 1100;
            Poll(3);
            Assert.Equal(2, payload.Opened.Count);
            Assert.Single(logLines, l => l.Contains("not read for their parts any more") && l.Contains("player=" + Ana));
            Assert.Single(logLines, l => l.Contains("parts checked: player=" + Ana) && l.EndsWith(" missionsNotRead=1"));
            ana.Fly(Ended(Ship("a5", 500, 550, "probeCore"))).Share("2026-12-22T20:00:00Z");
            WriteShared();
            Poll(2);
            Assert.Equal(2, payload.Opened.Count);
            Assert.StartsWith("Applied 3 ", Said(Ana));
            Assert.Equal(0, Accusations());
        }

        /// <summary>Comparing a mission is one step, so what goes into it has a limit well above any game's.</summary>
        [Fact]
        public void AMissionMadeOfChanges_IsLeftAlone_AndNothingOfItIsKept()
        {
            var reader = new PayloadPathNodes(SyntheticRaceContent.Table(), null);
            PayloadPaths mission = Read(reader, RaceFileKind.Tree, "t", TreeFile(Head, 590, i => Row(i)));
            var moves = new PayloadPaths();
            for (uint i = 0; i < 169; i++)
                moves.Moves.Add(new PartMove { Name = "mod.x" + i, PartId = i, UT = 1.5, IsPlaced = true });
            var files = mission.Flights.ToDictionary(f => f.Node.Id, f => new List<PayloadPaths> { moves });
            Assert.NotNull(RivalImport.Shown(mission, files.Take(400).ToDictionary(f => f.Key, f => f.Value), reader.PathWalk));
            mission.Flights.ForEach(f => f.Moves = new PartMove[0]);
            moves.Moves.Add(moves.Moves[0]);
            Assert.Null(RivalImport.Shown(mission, files, reader.PathWalk));
            Assert.All(mission.Flights, f => Assert.Empty(f.Moves));
        }

        // ------------------------------------------------------------------ files that no Parsek wrote

        private static byte[] TreeFile(string head, int flights, Func<int, string> rowOf, string more = "")
        {
            var text = new StringBuilder("RECORDING_TREE\n{\n" + head);
            for (int i = 0; i < flights; i++)
                text.Append("RECORDING\n{\n").Append(rowOf(i)).Append("}\n");
            return Encoding.UTF8.GetBytes(text.Append(more).Append("}\n").ToString());
        }

        private static readonly string Head = "id = t\ntreeFormatVersion = " + RecordingTree.CurrentTreeFormatVersion.ToString(CultureInfo.InvariantCulture)
            + "\nrecordingSchemaGeneration = " + RecordingSchema.CurrentRecordingSchemaGeneration.ToString(CultureInfo.InvariantCulture) + "\n";

        private static string Row(int i, string more = "")
        {
            return "recordingId = r" + i.ToString("D4", CultureInfo.InvariantCulture) + "\nexplicitStartUT = 1\nexplicitEndUT = 2\nvesselPersistentId = 7\n" + more;
        }

        [Fact]
        public void AnOddTreeFile_IsOfNoUse_AndAHugeOneEnds()
        {
            var reader = new PayloadPathNodes(SyntheticRaceContent.Table(), null);
            Func<byte[], string> reason = file => Read(reader, RaceFileKind.Tree, "t", file).Reason;
            Assert.Null(reason(TreeFile(Head, 2, i => Row(i))));
            Assert.Equal(PayloadPathNodes.ReasonUnreadable, reason(new byte[] { 1, 2, 3 }));
            Assert.Equal(PayloadPathNodes.ReasonUnreadable, reason(Encoding.UTF8.GetBytes("OTHER\n{\n}\n")));
            Assert.Equal(PayloadPathNodes.ReasonOther, reason(TreeFile(Head.Replace("id = t\n", "id = u\n"), 1, i => Row(i))));
            Assert.Equal(PayloadPathNodes.ReasonNewerFormat, reason(TreeFile(Head.Replace("treeFormatVersion = ", "treeFormatVersion = 9"), 1, i => Row(i))));
            Assert.Equal(PayloadPathNodes.ReasonDuplicate, reason(TreeFile(Head, 2, i => Row(0))));
            Assert.Equal(PayloadPathNodes.ReasonBadNumber, reason(TreeFile(Head, 1, i => Row(i).Replace("explicitStartUT = 1", "explicitStartUT = NaN"))));
            Assert.Equal(PayloadPathNodes.ReasonBadNumber, reason(TreeFile(Head, 1, i => Row(i, "chainIndex = many\n"))));
            Assert.Equal(RacePayloadLimits.ReasonTooLarge, reason(TreeFile(Head, RacePayloadLimits.MaxTreeFlights + 1, i => Row(i))));
            string joint = "BRANCH_POINT\n{\nid = b\ntype = 0\nut = 1\n" + string.Concat(Enumerable.Repeat("parentId = r0000\n", 9)) + "}\n";
            Assert.Equal(RacePayloadLimits.ReasonTooLarge, reason(TreeFile(Head, 1, i => Row(i), joint)));

            // The most flights a mission may have, all in one chain, every one its own ancestor as well.
            PayloadPaths all = Read(reader, RaceFileKind.Tree, "t", TreeFile(Head, RacePayloadLimits.MaxTreeFlights,
                i => Row(i, "chainId = c\nchainIndex = " + i + "\nparentBranchPointId = b\nterminalState = 1\n"),
                "BRANCH_POINT\n{\nid = b\ntype = 0\nut = 1\nparentId = r1999\n}\n"));
            Assert.Null(all.Reason);
            var aboard = new PayloadPaths();
            for (uint i = 0; i < 40; i++)
                aboard.Aboard.Add(new OutsidePart { Name = "mod.x" + i, PartId = i });
            var files = all.Flights.ToDictionary(f => f.Node.Id, f => new List<PayloadPaths> { aboard });
            Assert.Equal(RacePayloadLimits.MaxTreeFlights, RivalImport.Shown(all, files, reader.PathWalk).Count);
            // More than a mission of a game ever has: left alone.
            for (uint i = 0; i < PayloadPathNodes.MaxParts; i++)
                aboard.Aboard.Add(new OutsidePart { Name = "mod.y" + i, PartId = i });
            Assert.Null(RivalImport.Shown(all, files, reader.PathWalk));
        }

        /// <summary>The owner's game knew every launch, and then only the way of the ship that went on is followed.</summary>
        [Theory]
        [InlineData(GuidA, GuidA, GuidB, 2)]
        [InlineData(null, GuidA, GuidB, 0)]
        [InlineData(GuidA, GuidA, null, 0)]
        [InlineData(GuidA, null, GuidB, 0)]
        public void ADockWhoseLaunchesTheFileDoesNotAllSay_IsNoWay(string child, string one, string other, int parents)
        {
            string[] launches = { child, one, other };
            PayloadPaths read = Read(new PayloadPathNodes(SyntheticRaceContent.Table(), null), RaceFileKind.Tree, "t", TreeFile(Head, 3,
                i => Row(i, (launches[i] != null ? "recordedVesselGuid = " + launches[i] + "\n" : "") + (i == 0 ? "parentBranchPointId = b\n" : "")),
                "BRANCH_POINT\n{\nid = b\ntype = 2\nut = 1\nparentId = r0001\nparentId = r0002\n}\n"));
            Assert.Null(read.Reason);
            Assert.Equal(parents, read.Flights[0].Node.ParentIds?.Count ?? 0);
        }

        [Fact]
        public void AnOddFlightFile_IsOfNoUse_AndAHugeCraftEnds()
        {
            var reader = new PayloadPathNodes(SyntheticRaceContent.Table(), null);
            Func<string[], PayloadPaths> ghost = parts => Read(reader, RaceFileKind.Ghost, "a", SnapshotSidecarCodec.Encode(RaceExportUncountedTests.Craft(parts)));
            Assert.Equal(new[] { "mod.a" }, ghost(new[] { "probeCore", "mod.a" }).Aboard.Select(p => p.Name));
            Assert.Equal(PayloadPathNodes.ReasonUnreadable, Read(reader, RaceFileKind.Ghost, "a", new byte[0]).Reason);
            byte[] cut = SnapshotSidecarCodec.Encode(RaceExportUncountedTests.Craft("mod.a"));
            Assert.Equal(PayloadPathNodes.ReasonUnreadable, Read(reader, RaceFileKind.Ghost, "a", cut.Take(cut.Length - 4).ToArray()).Reason);
            Assert.Equal(RacePayloadLimits.ReasonTooLarge, ghost(Enumerable.Range(0, RacePayloadLimits.MaxPartNames + 1).Select(i => "mod.a" + i).ToArray()).Reason);
            Assert.Equal(RacePayloadLimits.ReasonTooLarge, ghost(Enumerable.Repeat("mod.a", PayloadPathNodes.MaxParts + 1).ToArray()).Reason);
            Assert.Equal(4000, ghost(Enumerable.Repeat("mod.a", 4000).ToArray()).Aboard.Count);
            Assert.Equal(RacePayloadLimits.ReasonTooLarge, ghost(new[] { "mod." + new string('a', PayloadPathNodes.MaxNameLength) }).Reason);
            Func<int, string, PayloadPaths> engineer = (moves, part) =>
            {
                RecordingBuilder flight = Ship("a", 10, 5000, "probeCore");
                for (int i = 0; i < moves; i++)
                    Places(flight, 11 + i, 5, part);
                RacePlayerBuilder player = WithTable().Player("Ana").Fly(Ended(flight)).Share("2026-12-22T18:30:00Z");
                return Read(reader, RaceFileKind.Trajectory, "a", player.Files().Single(f => f.Key.EndsWith(".prec")).Value);
            };
            Assert.Equal(PayloadPathNodes.MaxMoves, engineer(PayloadPathNodes.MaxMoves, "mod.a").Moves.Count);
            Assert.Equal(RacePayloadLimits.ReasonTooLarge, engineer(PayloadPathNodes.MaxMoves + 1, "mod.a").Reason);
            Assert.Equal(RacePayloadLimits.ReasonTooLarge, engineer(1, new string('a', PayloadPathNodes.MaxNameLength + 1)).Reason);
            foreach (byte[] odd in new[] { new byte[0], new byte[] { 1, 2, 3 }, cut })
                Assert.Equal(PayloadPathNodes.ReasonUnreadable, Read(reader, RaceFileKind.Trajectory, "a", odd).Reason);
        }
    }
}
