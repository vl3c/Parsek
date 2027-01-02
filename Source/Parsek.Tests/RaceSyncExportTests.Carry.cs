using System;
using System.Linq;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    // A mission that cannot be shared as it is now stays as it was last shared (multiplayer R3E-27; design
    // 6.3): {held for any reason, gone} x {shared before, new}.
    public partial class RaceSyncExportTests
    {
        private readonly FakePublicState.Flight c = new FakePublicState.Flight { Id = "c", Tree = "t3" };

        /// <summary>The names in a standing and every key of its rows of one mission.</summary>
        private static string Rows(Standing s, string tree)
        {
            return string.Join("|", s.Trees.Where(t => t.Id == tree).Select(t => t.Hash + " " + t.Proof + " " + s.MissionNames[t.Id])
                .Concat(s.Recordings.Where(r => r.TreeId == tree).Select(r => string.Join(" ", r.Id, r.StartUT, r.EndUT, r.Prec, r.Ghost,
                    r.FormatVersion, r.SchemaGeneration, s.VesselNames[r.Id]))));
        }

        private string FileOf(string id, string suffix)
        {
            return folder.Files.Keys.Single(k => k.Contains("/" + id + ".") && k.EndsWith(suffix));
        }

        // Every kind of reason the source gives: what is known of the mission's flights differs.
        [Theory]
        [InlineData("inert")]
        [InlineData("files-dirty")]
        [InlineData("not-merged")]
        [InlineData("trajectory-unreadable")]
        public void AMissionThatWasShared_AndIsHeld_StaysAsItWas(string reason)
        {
            b.EndUT = 700;
            source.Flights.Add(b);
            string before = Rows(SessionAt(At(18, 0)), "t2");

            // Whatever is known of it now is not what was shared.
            source.Held["t2"] = reason;
            b.Name = "Renamed";
            b.EndUT = 600;
            b.Version = 2;
            for (int scene = 0; scene < 3; scene++)
            {
                Assert.Equal(1, SessionAt(At(18, 10 + scene)).Seq);
                AssertNothingWritten("nothing new: digest=");
                Assert.Single(logLines, l => l.Contains("[INFO][RaceSync] carried trees=1 reasons=" + reason) && l.EndsWith(reason));
                if (scene == 1)
                    StartGame();
                source.Held["t2"] = reason;
            }

            // Another flight is new all the same, and dated by itself. (Not a launch: the number of those would be news at the end.)
            c.LaunchSite = null;
            source.Flights.Add(c);
            Standing s = SessionAt(At(19, 0));
            Assert.Equal(2, s.Seq);
            Assert.Equal(new[] { "a", "b", "c" }, Ids(s));
            Assert.Equal(new[] { "t1", "t2", "t3" }, s.Trees.Select(t => t.Id));
            Assert.Equal(before, Rows(s, "t2"));
            Assert.Equal(700, s.FrontierUT);
            Assert.Equal(At(19, 0), s.ExportedRealTime);
            Assert.Null(s.ShareNote);
            Assert.Single(logLines, l => l.Contains("carried trees="));

            // Readable again with the same content: nothing is new.
            source.Held.Clear();
            b.Name = "Ship";
            b.EndUT = 700;
            b.Version = 1;
            Session();
            AssertNothingWritten("nothing new: digest=");
            Assert.DoesNotContain(logLines, l => l.Contains("carried"));
        }

        /// <summary>Flight b's rows stay as they were shared, and flight a's change beside them.</summary>
        [Theory]
        [InlineData("inert")]
        [InlineData("files-dirty")]
        [InlineData("not-merged")]
        public void WhatAHeldMissionLeftStanding_StaysAsItWas(string reason)
        {
            source.Flights.Add(b);
            // Of the lower id last: the rows are in the order of the ids.
            source.Leftovers.Add(new StandingLeftover { RecordingId = "b", FromUT = 100, UntilUT = 200, TypeName = "Station" });
            source.Flags.Add(Flag("b", 210));
            SessionAt(At(18, 0));
            source.Held["t2"] = reason;
            source.Leftovers[0] = new StandingLeftover { RecordingId = "b", FromUT = 100, TypeName = "Ship" };
            source.Flags[0] = Flag("b");
            Session();
            AssertNothingWritten("nothing new: digest=");
            a.EndUT = 150;
            source.Leftovers.Add(new StandingLeftover { RecordingId = "a", FromUT = 150, TypeName = "Lander" });
            source.Flags.Add(Flag("a"));
            Assert.Equal(At(19, 0), SessionAt(At(19, 0)).ExportedRealTime);
            Assert.Equal("a:Lander- b:Station-200 a:Site- b:Site-210", Stands());
            Session();
            AssertNothingWritten("nothing new: digest=");

            source.Held.Clear();
            Assert.Equal(At(20, 0), SessionAt(At(20, 0)).ExportedRealTime);
            Assert.Equal("a:Lander- b:Ship- a:Site- b:Site-", Stands());
        }

        /// <summary>The flight that ended the stand is in a mission that the own model does not have now.</summary>
        [Theory]
        [InlineData("inert", true)]
        [InlineData("not-merged", true)]
        [InlineData("files-dirty", false)]
        public void AnEndThatWasShared_Stays_WhileAMissionCannotBeRead(string reason, bool unread)
        {
            source.Flights.Add(b);
            source.Flights.Add(c);
            source.Leftovers.Add(new StandingLeftover { RecordingId = "a", FromUT = 100, UntilUT = 200, TypeName = "Station" });
            source.Flags.Add(Flag("a", 210));
            SessionAt(At(18, 0));
            Assert.Equal("a:Station-200 a:Site-210", Stands());

            // Flight b recovered the vessel, took the flag and flew c's vessel on.
            source.Held["t2"] = reason;
            source.Leftovers[0] = new StandingLeftover { RecordingId = "a", FromUT = 100, TypeName = "Station" };
            source.Leftovers.Add(new StandingLeftover { RecordingId = "c", FromUT = 100, TypeName = "Ship" });
            source.Flags[0] = Flag("a");
            SessionAt(At(19, 0));
            if (!unread)
            {
                // Its flights are read, so what they ended is known: that the end is gone is true.
                Assert.Equal("a:Station- c:Ship- a:Site-", Stands());
                return;
            }
            AssertNothingWritten("nothing new: digest=");

            // An earlier end is new, a later one is not.
            source.Leftovers[0] = new StandingLeftover { RecordingId = "a", FromUT = 100, UntilUT = 180, TypeName = "Station" };
            source.Flags[0] = Flag("a", 250);
            SessionAt(At(19, 10));
            Assert.Equal("a:Station-180 a:Site-210", Stands());

            // Flown on: another flight, of which nothing was shared.
            c.EndUT = 300;
            source.Leftovers[1] = new StandingLeftover { RecordingId = "c", FromUT = 300, TypeName = "Ship" };
            SessionAt(At(19, 20));
            Assert.Equal("a:Station-180 c:Ship- a:Site-210", Stands());

            source.Held.Clear();
            source.Leftovers[0] = new StandingLeftover { RecordingId = "a", FromUT = 100, TypeName = "Station" };
            source.Flags[0] = Flag("a");
            SessionAt(At(19, 30));
            Assert.Equal("a:Station- c:Ship- a:Site-", Stands());
        }

        [Theory]
        [InlineData("inert")]
        [InlineData("files-dirty")]
        [InlineData("not-merged")]
        [InlineData("trajectory-unreadable")]
        public void AMissionThatWasNeverShared_AndIsHeld_IsLeftOut(string reason)
        {
            Session();
            source.Flights.Add(b);
            source.Held["t2"] = reason;
            Session();
            AssertNothingWritten("nothing new: digest=");
            Assert.DoesNotContain(logLines, l => l.Contains("carried"));
            source.Flights.Add(c);
            Session();
            Assert.Equal(new[] { "a", "c" }, Ids(Newest()));
            source.Held.Clear();
            Session();
            Assert.Equal(new[] { "a", "b", "c" }, Ids(Newest()));
        }

        [Fact]
        public void AMissionThatIsGone_Leaves_AlsoBesideOneThatIsHeld()
        {
            source.Flights.Add(b);
            source.Flights.Add(c);
            Session();
            source.Held["t2"] = "files-dirty";
            source.Flights.Remove(c);
            Session();
            Assert.Equal(new[] { "a", "b" }, Ids(Newest()));
            Assert.Equal(new[] { "t1", "t2" }, Newest().Trees.Select(t => t.Id));
            // Held no more, because it was discarded.
            source.Held.Clear();
            source.Flights.Remove(b);
            Session();
            Assert.Equal(new[] { "a" }, Ids(Newest()));
            Assert.Equal(3, Newest().Seq);
        }

        /// <summary>A Re-Fly replaced one of its flights, or an older save without it was loaded.</summary>
        [Theory]
        [InlineData("inert", false)]
        [InlineData("files-dirty", false)]
        [InlineData("not-merged", true)]
        public void AFlightThatIsGoneFromAHeldMission_IsNotCarried(string reason, bool cannotBeTold)
        {
            var second = new FakePublicState.Flight { Id = "b2", Tree = "t2", EndUT = 500 };
            source.Flights.Add(b);
            source.Flights.Add(second);
            string tree = SessionAt(At(18, 0)).Trees.Single(t => t.Id == "t2").Proof;
            source.Held["t2"] = reason;
            source.Flights.Remove(second);
            Standing s = SessionAt(At(19, 0));
            Assert.Equal(cannotBeTold ? 1 : 2, s.Seq);
            Assert.Equal(cannotBeTold ? new[] { "a", "b", "b2" } : new[] { "a", "b" }, Ids(s));
            Assert.Equal(tree, s.Trees.Single(t => t.Id == "t2").Proof);
            if (cannotBeTold)
                return;
            Assert.Equal(At(19, 0), s.ExportedRealTime);
            Assert.Equal(100, s.FrontierUT);
            Assert.False(s.VesselNames.ContainsKey("b2"));
            Session();
            AssertNothingWritten("nothing new: digest=");

            // None of what was shared is left, so nothing of the mission is.
            source.Flights.Remove(b);
            source.Flights.Add(new FakePublicState.Flight { Id = "b3", Tree = "t2" });
            Session();
            Assert.Equal(new[] { "a" }, Ids(Newest()));
            Assert.Equal(new[] { "t1" }, Newest().Trees.Select(t => t.Id));
            Assert.Equal(new[] { "t1" }, Newest().MissionNames.Keys);
        }

        [Fact]
        public void AMissionFlownOnAndHeld_GoesOutLater_WithTheTimeItWasFirstSeen()
        {
            source.Flights.Add(b);
            SessionAt(At(18, 0));
            b.EndUT = 300;
            b.Version = 2;
            source.Held["t2"] = "files-dirty";
            source.Flights.Add(c);
            Standing s = SessionAt(At(19, 58));
            Assert.Equal(new[] { "a", "b", "c" }, Ids(s));
            Assert.Equal(100, s.Recordings[1].EndUT);
            Assert.Equal(At(19, 58), s.ExportedRealTime);
            Assert.Equal(2, SessionAt(At(20, 1)).Seq);

            source.Held.Clear();
            s = SessionAt(At(20, 3));
            Assert.Equal(300, s.Recordings[1].EndUT);
            Assert.Equal(At(19, 58), s.ExportedRealTime);
            Assert.Equal(3, s.Seq);
            // What went out is forgotten: its next change has its own time.
            b.Version = 3;
            Assert.Equal(At(20, 9), SessionAt(At(20, 9)).ExportedRealTime);
        }

        [Fact]
        public void AFlightThatWaited_KeepsItsTime_WhileItsMissionCannotBeAsked()
        {
            source.Flights.Add(b);
            SessionAt(At(18, 0));
            source.Flights.Add(new FakePublicState.Flight { Id = "b2", Tree = "t2" });
            source.Held["t2"] = "files-dirty";
            SessionAt(At(19, 58));
            source.Held["t2"] = "not-merged";
            SessionAt(At(20, 1));
            source.Held.Clear();
            Assert.Equal(At(19, 58), SessionAt(At(20, 3)).ExportedRealTime);
        }

        [Fact]
        public void AFlightThatWaited_AndIsUnchangedAfterAll_KeepsNoTime()
        {
            source.Flights.Add(b);
            SessionAt(At(18, 0));
            source.Held["t2"] = "files-dirty";
            SessionAt(At(19, 0));
            source.Held.Clear();
            // Another mission that cannot be asked is there all the while.
            source.AlsoHeld.Add(new PublicTreeNotReady { TreeId = "t9", Reason = "not-merged" });
            SessionAt(At(19, 10));
            b.Version = 2;
            Assert.Equal(At(20, 3), SessionAt(At(20, 3)).ExportedRealTime);
        }

        [Theory]
        [InlineData(".prec", false)]
        [InlineData(".prec", true)]
        [InlineData("_ghost.craft", false)]
        [InlineData("_ghost.craft", true)]
        [InlineData("tree", false)]
        [InlineData("tree", true)]
        public void AHeldMissionWhoseSharedFileIsBroken_HoldsTheExport_AndSaysWhy(string kind, bool damaged)
        {
            source.Flights.Add(b);
            Session();
            string path = kind == "tree" ? folder.Files.Keys.Single(k => k.Contains("/trees/t2.")) : FileOf("b", kind);
            byte[] good = folder.Files[path];
            if (damaged)
                folder.Files[path] = good.Concat(new byte[] { 1 }).ToArray();
            else
                folder.Files.Remove(path);
            StartGame();
            source.Held["t2"] = "inert";
            // Nothing is to be written, so nothing is in the way.
            Assert.False(Begin().Step());
            AssertNothingWritten("nothing new: digest=");

            source.Flights.Add(c);
            RaceSyncDriver driver = Begin();
            while (driver.Step()) { }
            Assert.Equal(1, Newest().Seq);
            Assert.DoesNotContain(folder.Writes, p => p.Contains("/trees/") || p.Contains("/standings/"));
            Assert.Contains(logLines, l => l.EndsWith("[INFO][RaceSync] not shared: reason=shared-tree:inert:"
                + path.Substring(path.LastIndexOf('/') + 1) + ":" + (damaged ? "other-bytes" : "not-found")));
            Assert.DoesNotContain(logLines, l => l.Contains("carried"));

            folder.Files[path] = good;
            Session();
            Assert.Equal(new[] { "a", "b", "c" }, Ids(Newest()));
            Assert.Contains(path, folder.Reads);
            // Once a game.
            c.Name = "Other";
            Session();
            Assert.Equal(3, Newest().Seq);
            Assert.DoesNotContain(path, folder.Reads);
            // It was right, and is gone now.
            folder.Files.Remove(path);
            c.Name = "Third";
            Assert.False(Begin().Step());
            AssertNothingWritten(":not-found");
        }

        /// <summary>That a mission is held is no change, so the day it begins dates nothing.</summary>
        [Theory]
        [InlineData("inert")]
        [InlineData("not-merged")]
        [InlineData("no-ghost")]
        public void AMissionThatBeginsToWait_DatesNoOther(string reason)
        {
            source.Flights.Add(b);
            SessionAt(At(18, 0));
            source.Flights.Add(c);
            source.Held["t3"] = "files-dirty";
            SessionAt(At(19, 0));
            source.Held["t2"] = reason;
            SessionAt(At(19, 30));
            source.Held.Remove("t3");
            Standing s = SessionAt(At(19, 40));
            Assert.Equal(new[] { "a", "b", "c" }, Ids(s));
            Assert.Equal(At(19, 0), s.ExportedRealTime);
        }

        [Fact]
        public void AStampAheadOfTheClock_IsSetRight_WithTheHeldMissionInIt()
        {
            source.Flights.Add(b);
            string before = Rows(SessionAt(At(20, 6)), "t2");
            source.Held["t2"] = "inert";
            Assert.Equal(1, SessionAt(At(20, 2)).Seq);
            string prec = FileOf("b", ".prec");
            byte[] good = folder.Files[prec];
            folder.Files.Remove(prec);
            clock.SetUtc(At(20, 0));
            Assert.False(Begin().Step());
            AssertNothingWritten("not shared: reason=shared-tree:inert:");
            folder.Files[prec] = good;
            Standing s = SessionAt(At(20, 0));
            Assert.Equal(2, s.Seq);
            Assert.Equal("clock-set-right", s.ShareNote);
            Assert.Equal(At(20, 0), s.ExportedRealTime);
            Assert.Equal(before, Rows(s, "t2"));
            Assert.Equal(2, SessionAt(At(20, 0)).Seq);
        }

        /// <summary>A second row of one id would make a standing that nobody can read.</summary>
        [Fact]
        public void AMissionOrFlightThatIsSharedAsItIs_IsNotCarriedBeside()
        {
            source.Flights.Add(b);
            Session();
            // Kept from the load under the id of a mission that is there, and named twice.
            for (int i = 0; i < 2; i++)
            {
                source.AlsoHeld.Add(new PublicTreeNotReady { TreeId = "t1", Reason = "inert", FlightIds = new[] { "a" } });
                source.AlsoHeld.Add(new PublicTreeNotReady { TreeId = "t2", Reason = "inert", FlightIds = new[] { "b" } });
            }
            source.Flights.Remove(b);
            a.Name = "New";
            Session();
            Assert.Equal(new[] { "a", "b" }, Ids(Newest()));
            Assert.Equal("New", Newest().VesselNames["a"]);
            Assert.Contains(logLines, l => l.EndsWith("carried trees=1 reasons=inert"));
            // The flight is in another mission now.
            b.Tree = "t5";
            source.Flights.Add(b);
            Session();
            Assert.Equal(new[] { "t1", "t5" }, Newest().Trees.Select(t => t.Id));
            Assert.Equal(new[] { "a", "b" }, Ids(Newest()));
        }

        [Fact]
        public void TheReasons_AreSaidOnceEach()
        {
            source.Flights.Add(b);
            source.Flights.Add(c);
            Session();
            source.Held["t1"] = source.Held["t3"] = "no-ghost";
            source.Held["t2"] = "bad-orbit";
            Session();
            AssertNothingWritten("nothing new: digest=");
            Assert.Contains(logLines, l => l.EndsWith("[INFO][RaceSync] carried trees=3 reasons=bad-orbit,no-ghost"));
        }

        [Fact]
        public void AnOpenReFly_StillHoldsEverything()
        {
            Session();
            source.NotReady = "re-fly";
            source.Flights.Add(b);
            Session();
            AssertNothingWritten("not shared: reason=re-fly");
        }
    }
}
