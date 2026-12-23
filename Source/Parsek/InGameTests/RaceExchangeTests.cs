using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;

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
            RaceTestContext.RequireSession();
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

        [InGameTest(Category = "RaceExchange", Scene = GameScenes.SPACECENTER,
            Description = "In a race save with a committed flight every flight's shared files are derived "
                + "in small steps, get the same names a second time, and leave the save's own files alone.")]
        public IEnumerator SharedFilesAreDerivedInSteps()
        {
            if (RaceSession.Current == null)
            {
                InGameAssert.Skip("requires a loaded race save (RACE-9) with Parsek running in it");
                yield break;
            }
            // An index of its own that knows no file yet, so every file is derived; none is written.
            var index = new OwnMirrorIndex();
            var source = new RaceExportSource(index, ParsekRaceBoot.GravParameterOf, ParsekRaceBoot.FlownTree, ParsekRaceBoot.HasOwnVessel);
            var first = new Dictionary<string, string>();
            PublicState state = source.Snapshot(null).Shared;
            if (state == null || state.Recordings.Count == 0)
            {
                InGameAssert.Skip("requires a committed flight and no open Re-Fly");
                yield break;
            }
            Func<bool> step = source.Derive(state, file =>
            {
                InGameAssert.AreEqual(RaceHash.Name64(file.Bytes), file.Hash, "a file's name is the hash of its bytes");
                first.Add(file.Id + file.Suffix, file.Hash);
                index.Add(RaceFileNames.Payload(file.Id, file.Hash, file.Suffix), RaceHash.Proof256(file.Bytes), file.From);
                return null;
            });
            // Two milliseconds of a frame, as the exchange itself takes.
            var clock = Stopwatch.StartNew();
            while (step())
            {
                if (clock.Elapsed.TotalMilliseconds < 2)
                    continue;
                yield return null;
                clock.Restart();
            }
            state = source.Snapshot(null).Shared;
            foreach (PublicRecording rec in state.Recordings)
                InGameAssert.IsTrue(rec.PrecName != null && rec.GhostName != null, "a flight without its files' names: " + rec.Id);
            foreach (PublicTreeNotReady held in state.NotReadyTrees)
                ParsekLog.Info(Tag, "SharedFilesAreDerivedInSteps: held tree " + held.TreeId + " " + held.Reason);
            InGameAssert.IsTrue(first.Count > 0, "no file was derived");

            // Another source knows no name yet, so it derives every file again.
            int same = 0;
            var other = new RaceExportSource(new OwnMirrorIndex(), ParsekRaceBoot.GravParameterOf, ParsekRaceBoot.FlownTree, ParsekRaceBoot.HasOwnVessel);
            Func<bool> again = other.Derive(other.Snapshot(null).Shared, file =>
            {
                InGameAssert.AreEqual(first[file.Id + file.Suffix], file.Hash, "the name the second time: " + file.Id);
                same++;
                return null;
            });
            while (again())
                yield return null;
            InGameAssert.AreEqual(first.Count, same, "files the second time");
            ParsekLog.Info(Tag, "SharedFilesAreDerivedInSteps: flights=" + state.Recordings.Count + " files=" + same);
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

        /// <summary>
        /// The later of two on one site moves (R1-27): the note in <c>local.cfg</c> is all it takes. Here the
        /// next scene is only asked for its site: a space center on screen cannot follow a move, because
        /// its camera stays behind.
        /// </summary>
        [InGameTest(Category = "RaceExchange", Scene = GameScenes.SPACECENTER,
            Description = "In a race save a noted move to another space center counts for the game the next "
                + "scene enters and not for the scene that stands, and is gone again with its note.")]
        public void AMoveCountsFromTheNextScene()
        {
            RaceSession session = RaceTestContext.RequireSession();
            IRaceFolder folder = RaceFolder.ForCurrentSave();
            int home = session.Link.SiteSlot, other = home == 3 ? 2 : 3;
            byte[] before, moved;
            string reason;
            ConfigNode node = null;
            InGameAssert.IsTrue(folder.TryRead(RaceManifestCodec.LocalFileName, RaceCfgText.MaxBytes, out before, out reason)
                && RaceCfgText.TryParse(before, out node, out reason), "read: " + reason);
            node.RemoveNodes(RaceManifestCodec.NodeMoved);
            node.AddNode(RaceManifestCodec.WriteMoved(session.Link.PlayerId, other));
            InGameAssert.IsTrue(RaceCfgText.TryFormat(node, out moved, out reason), "format: " + reason);
            SitesDecision due;
            try
            {
                InGameAssert.IsTrue(folder.Replace(RaceManifestCodec.LocalFileName, moved, out reason), "note: " + reason);
                due = RaceSitesPlan.Decide(ParsekRaceBoot.WantedSites(), NextSites());
                InGameAssert.AreEqual(other, due.Result.HomeSlot, "the next scene's site");
                InGameAssert.AreEqual(home, RaceGate.CurrentLink.SiteSlot, "the site of the scene that stands");
            }
            finally
            {
                InGameAssert.IsTrue(folder.Replace(RaceManifestCodec.LocalFileName, before, out reason), "put back: " + reason);
            }
            InGameAssert.AreEqual(home, NextSites().HomeSlot, "the next scene's site without the note");
            ParsekLog.Info(Tag, "AMoveCountsFromTheNextScene: from=" + home + " to=" + due.Result + " action=" + due.Action
                + " ownVessel=" + ParsekRaceBoot.HasOwnVessel());
        }

        [InGameTest(Category = "RaceEditor", Scene = GameScenes.EDITOR,
            Description = "In the editor, where stock has no live vessels, a craft that stands in the world "
                + "still counts as the player's own, so a player who has launched keeps his space center.")]
        public void ACraftInTheWorldCountsInTheEditor()
        {
            int saved = HighLogic.CurrentGame?.flightState?.protoVessels?.FindAll(v => v.vesselType == VesselType.Ship).Count ?? 0;
            if (saved == 0)
                InGameAssert.Skip("requires a ship left in the world");
            ParsekLog.Info(Tag, "ACraftInTheWorldCountsInTheEditor: ships=" + saved + " live=" + FlightGlobals.Vessels.Count
                + " ownVessel=" + ParsekRaceBoot.HasOwnVessel());
            InGameAssert.IsTrue(ParsekRaceBoot.HasOwnVessel(), "a craft in the world, asked from the editor");
        }

        private static SitesState NextSites()
        {
            RaceLink next = ParsekRaceBoot.DecideFor(ParsekRaceBoot.ReadEnteredGame(GameScenes.EDITOR)).Link;
            InGameAssert.IsTrue(next != null, "the next scene's race mark");
            return new SitesState(next.SiteTableId, next.SiteSlot);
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
