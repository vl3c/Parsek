using System;
using System.Collections.Generic;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Live proof of the race exchange (multiplayer R3E-01): the local race folder does on the real
    /// disk, under the running game's own path, what the exchange asks of it. Hosted by RACE-9 (a
    /// race save); R3E-24 adds the exchange check.
    /// </summary>
    public class RaceExchangeTests
    {
        private const string Tag = "RaceExchangeInGame";

        [InGameTest(Category = "RaceExchange", Scene = GameScenes.SPACECENTER,
            Description = "In a race save two files written to the local race folder are listed, one is "
                + "moved, a taken name is refused and both are removed again; player ids that begin "
                + "alike get different short ids.")]
        public void LocalFolderAndShortIds()
        {
            if (RaceSession.Current == null)
            {
                InGameAssert.Skip("requires a loaded race save (RACE-9) with Parsek running in it");
                return;
            }
            IRaceFolder folder = RaceFolder.ForCurrentSave();
            // Like a temporary file, which every reader of the folder passes over.
            string token = "exchange-check-" + Guid.NewGuid().ToString("N");
            string first = "own/" + token + "-1.tmp", second = "own/" + token + "-2.tmp", moved = "own/" + token + "-3.tmp";
            string reason;
            try
            {
                InGameAssert.IsTrue(folder.SafeWriteNew(first, new byte[] { 1 }, out reason), "write 1: " + reason);
                InGameAssert.IsTrue(folder.SafeWriteNew(second, new byte[] { 2, 2 }, out reason), "write 2: " + reason);
                InGameAssert.AreEqual(2, CountListed(folder, token), "both files must be listed");
                InGameAssert.IsFalse(folder.Move(first, second, out reason), "a move onto a taken name");
                InGameAssert.AreEqual(RaceReadReasons.AlreadyExists, reason, "why it was refused");
                InGameAssert.IsTrue(folder.Move(first, moved, out reason), "move: " + reason);
                InGameAssert.IsFalse(folder.Exists(first), "the old name after the move");
                InGameAssert.IsTrue(folder.Exists(moved), "the new name after the move");
                byte[] bytes;
                InGameAssert.IsTrue(folder.TryRead(moved, 1, out bytes, out reason) && bytes[0] == 1,
                    "the moved file's bytes: " + reason);
            }
            finally
            {
                foreach (string path in new[] { first, second, moved })
                    folder.Delete(path, out reason);
            }
            InGameAssert.AreEqual(0, CountListed(folder, token), "nothing of the check may stay");

            var taken = new HashSet<string>();
            foreach (string end in new[] { "0000", "0001", "1000" })
                taken.Add(RaceIds.ShortId("p_abcdef" + new string('0', 22) + end, taken));
            InGameAssert.AreEqual(3, taken.Count, "three ids that begin alike must get three short ids");
            ParsekLog.Info(Tag, "LocalFolderAndShortIds: short ids " + string.Join(", ", new List<string>(taken).ToArray()));
        }

        /// <summary>
        /// The texts and their grammar are stock's, so only the game can say whether the exporter
        /// recognizes the names stock makes (<c>RecoverAsset.VesselName</c>, <c>Vessel.AutoRename</c>).
        /// </summary>
        [InGameTest(Category = "RaceExchange", Scene = GameScenes.SPACECENTER,
            Description = "Every name stock can give the ship of a kerbal to be rescued, and its debris, "
                + "is shared without the kerbal's name.")]
        public void RescueShipsAreSharedWithoutTheKerbal()
        {
            var flight = new Recording { RecordingId = "check", EvaCrewName = "Rayvan Kerman" };
            var mission = new RecordingTree { Id = "check" };
            mission.AddOrReplaceRecording(flight);
            var names = new RacePublicNames(new[] { mission }, KSP.Localization.Localizer.Format);
            string shared = null;
            foreach (ProtoCrewMember.Gender gender in new[] { ProtoCrewMember.Gender.Male, ProtoCrewMember.Gender.Female })
            {
                string kerbal = FinePrint.Utilities.StringUtilities.ShortKerbalName("Rayvan Kerman".LocalizeName(gender));
                for (int word = 6100036; word <= 6100045; word++)
                {
                    string ship = KSP.Localization.Localizer.Format("#autoLOC_6100052", kerbal,
                        KSP.Localization.Localizer.Format("#autoLOC_" + word));
                    string debris = KSP.Localization.Localizer.Format("#autoLOC_7001353", ship + "^N");
                    foreach (string name in new[] { ship, debris })
                    {
                        shared = names.Of(name);
                        InGameAssert.IsTrue(name.Contains("Rayv"), "stock's name must hold the kerbal's: " + name);
                        InGameAssert.IsFalse(shared.Contains("Rayv"), "'" + name + "' is shared as '" + shared + "'");
                    }
                }
            }
            ParsekLog.Info(Tag, "RescueShipsAreSharedWithoutTheKerbal: the last one is shared as '" + shared + "'");
        }

        private static int CountListed(IRaceFolder folder, string token)
        {
            string[] names;
            string reason;
            InGameAssert.IsTrue(folder.TryList("own", 10000, out names, out reason), "list: " + reason);
            return Array.FindAll(names, n => n.StartsWith(token, StringComparison.Ordinal)).Length;
        }
    }
}
