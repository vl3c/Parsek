using System.Collections.Generic;
using System.Linq;
using System.Text;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The files that a rival's standing names, and what its own bytes are good for (multiplayer R3E-18;
    /// design 6.3). The whole table of faults is in <see cref="RaceSyncImportTests"/>.
    /// </summary>
    [Collection("Sequential")]
    public class RivalFileTests
    {
        private static readonly string Ana = InMemoryRaceFolder.PlayerId('1');

        private static KeyValuePair<string, byte[]> Newest(out InMemoryRaceFolder folder)
        {
            var race = new RaceFolderBuilder();
            race.Player("Ana")
                .Fly(RaceFolderBuilder.Flight("a1", 100, 150), RaceFolderBuilder.Flight("a2", 110, 400)).Share("2026-12-22T18:30:00Z")
                .Fly(RaceFolderBuilder.Flight("a3", 200, 260)).Share("2026-12-22T19:00:00Z");
            folder = new InMemoryRaceFolder();
            foreach (KeyValuePair<string, byte[]> file in race.Files())
                folder.Files[file.Key] = file.Value;
            return folder.Files.Single(f => f.Key.EndsWith("/000002.pstd"));
        }

        [Fact]
        public void TheTreesComeFirst_ThenTheFlightThatEndedLast()
        {
            Standing standing;
            Assert.True(StandingCodec.TryRead(Newest(out _).Value, out standing, out _));
            List<RivalFile> files = RivalFile.Of(standing);
            Assert.Equal(new[] { "a2", "a2", "a3", "a3", "a1", "a1" }, files.SkipWhile(f => f.IsTree).Select(f => f.Id));
            Assert.Equal(2, files.Count(f => f.IsTree));
            Assert.All(files, f => Assert.Equal(f.IsTree, f.Proof != null));
            Assert.All(files.Where(f => !f.IsTree), f => Assert.Contains(files, t => t.IsTree && t.Name == f.TreeName));
        }

        [Fact]
        public void ARowThatIsNoProof_IsLeftOut_AndTheOthersCount()
        {
            InMemoryRaceFolder folder;
            Standing standing;
            Assert.True(StandingCodec.TryRead(Newest(out folder).Value, out standing, out _));
            List<RivalFile> files = RivalFile.Of(standing);
            string tree = files.Single(f => f.Id == "a1" && f.FileKind == RaceFileKind.Trajectory).TreeName, reason;
            byte[] bytes = folder.Files["players/" + Ana + "/payload/trees/" + tree];
            Dictionary<string, string> proofs = RivalFile.ReadProofs(bytes, files, tree, out reason);
            // Another mission's flight is not proved by this file.
            Assert.Equal(files.Where(f => f.Id == "a1" || f.Id == "a2").Select(f => f.Name).OrderBy(n => n), proofs.Keys.OrderBy(n => n));
            Assert.All(proofs, p => Assert.Equal(p.Value, RaceHash.Proof256(folder.Files["players/" + Ana + "/payload/" + p.Key])));

            string gone = files.Single(f => f.Id == "a1" && f.FileKind == RaceFileKind.Trajectory).Name;
            byte[] edited = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(bytes).Replace(proofs[gone], proofs[gone].ToUpperInvariant()));
            Assert.Equal(proofs.Keys.Where(n => n != gone).OrderBy(n => n), RivalFile.ReadProofs(edited, files, tree, out reason).Keys.OrderBy(n => n));
            Assert.Null(RivalFile.ReadProofs(Encoding.ASCII.GetBytes("A\n{\n"), files, tree, out reason));
            Assert.NotNull(reason);
        }

        [Fact]
        public void AStandingApplies_OnlyWithEveryNameThere_InItsOwnFolder_UnderItsOwnNumber()
        {
            InMemoryRaceFolder folder;
            byte[] bytes = Newest(out folder).Value;
            Standing standing;
            string reason;
            Assert.Equal(RivalStandingUse.Applies, RivalStandingCheck.Judge(bytes, Ana, 2, n => true, out standing, out reason));
            Assert.Equal(3, standing.Recordings.Count);
            foreach (RivalFile file in RivalFile.Of(standing))
            {
                Assert.Equal(RivalStandingUse.StillArriving, RivalStandingCheck.Judge(bytes, Ana, 2, n => n != file.Name, out standing, out reason));
                Assert.Null(standing);
                Assert.Equal(RivalStandingCheck.FileNotTherePrefix + file.Name, reason);
            }
            Assert.Equal(RivalStandingUse.Refused, RivalStandingCheck.Judge(bytes, Ana, 3, n => true, out standing, out reason));
            Assert.Equal(OwnMirror.ReasonOtherSeq, reason);
            Assert.Equal(RivalStandingUse.Refused, RivalStandingCheck.Judge(bytes, InMemoryRaceFolder.PlayerId('2'), 2, n => true, out standing, out reason));
            Assert.Equal(OwnMirror.ReasonOtherPlayer, reason);
            Assert.Null(standing);
        }
    }
}
