using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Parsek.Tests.Generators
{
    /// <summary>
    /// What can be wrong with a player's shared files (design 7.15, 8). "The newest" is the player's
    /// newest standing, and the newest flight is the one in it that ends last. Where the fault is in what
    /// a file says, every proof above it is made anew, so that nothing but the content is at fault.
    /// </summary>
    internal enum RaceFault
    {
        // ----- still on its way

        /// <summary>Half of the newest standing.</summary>
        HalfSynced,
        /// <summary>The newest standing is whole, and the files that only it names are not there.</summary>
        FilesNotArrived,
        /// <summary>The trajectory of the newest flight is not there.</summary>
        MissingPayload,
        /// <summary>The newest flight's two files are listed and not on this PC; <see cref="RaceFolderBuilder.Placeholders"/>
        /// names them. A folder's bytes cannot say it, so a transport has to.</summary>
        Placeholder,

        // ----- the history

        /// <summary>The newest standing left out a number, which is no fault.</summary>
        SeqGap,
        /// <summary>The newest standing names another file than the one before it.</summary>
        BrokenChain,
        /// <summary>The standing before the newest is gone, as pruning leaves it.</summary>
        PrunedMiddle,
        DeletedLatest,
        /// <summary>The newest standing's file has the next number for a name.</summary>
        Renumbered,
        /// <summary>The standing before the newest dates a flight earlier than it was shared.</summary>
        EditedOlder,
        /// <summary>The newest does. Only who has seen the real one can tell.</summary>
        EditedNewest,
        /// <summary>The same without a new proof line.</summary>
        EditedUnproven,
        /// <summary>Another computer of the same player gave out the newest number too, without the last mission.</summary>
        TwoMachines,
        /// <summary>The newest is stamped ten years ahead.</summary>
        FutureStamp,
        /// <summary>A copy of the newest under a number that no game gave out.</summary>
        StrayNumber,
        /// <summary>The newest names another player.</summary>
        OtherPlayer,

        // ----- formats

        NewerRaceFormat,
        /// <summary>The newest flight is in a newer recording format, its file too.</summary>
        NewerRecording,

        // ----- what a standing or the join record says

        /// <summary>The newest flight's id climbs out of the folder.</summary>
        UnsafeId,
        /// <summary>It is <c>NUL</c>, which Windows gives no file.</summary>
        NulId,
        ConId,
        CapitalHash,
        DuplicateRow,
        TooManyRows,
        NaNInStanding,
        InfinityInStanding,
        /// <summary>The player's and the newest flight's name hold rich text tags and a line separator,
        /// the one line break that a cfg value can carry.</summary>
        NameWithTags,
        /// <summary>The player's name holds a line feed, so its rest is a line of its own.</summary>
        NameWithLineFeed,
        /// <summary>Half of <c>player.cfg</c>.</summary>
        HalfJoinRecord,

        // ----- the files a standing names

        NaNInTree,
        InfinityInTree,
        NaNInTrajectory,
        InfinityInTrajectory,
        /// <summary>One byte of the newest mission's tree file is another.</summary>
        DamagedTree,
        DamagedGhost,
        GhostUnpacksPastItsLength,
        TrajectoryUnpacksPastTheLimit,
        TooLargeStanding,
        TooLargeGhost,

        // ----- beside them

        /// <summary>Copies of an edited newest standing and of a trajectory as three sync programs name them.</summary>
        ConflictCopies,
        TooManyFiles,

        // ----- text that no Parsek writes; the proof fits it

        /// <summary>A <c>player.cfg</c> of no bytes.</summary>
        EmptyJoinRecord,
        StandingNotText,
        TooManyLines,
        TooDeep,
        OlderRaceFormat,
        NoPlayerId,

        // ----- a flight that cannot be played, in a standing that is sound

        OlderRecording,
        /// <summary>The newest mission's tree file holds another mission.</summary>
        WrongTree,
        /// <summary>The newest mission's tree file proves none of its flights' files.</summary>
        NoProofs,
        NotInTree,
        TwiceInTree,
        EndsBeforeItBegins,
        OrbitOfNoShape,
        UnknownBody,
        /// <summary>The newest flight's trajectory is the first one's.</summary>
        WrongRecording,
        EmptyTrajectory,
        /// <summary>Few bytes that take the reader's game long: a ghost of thousands of different parts.</summary>
        TooMuchWork,
        GhostWithoutParts,
    }

    /// <summary>
    /// Does a <see cref="RaceFault"/> to one player's files. It damages what the production writers wrote,
    /// and writes again through them.
    /// </summary>
    internal sealed class RaceDamage
    {
        private const string Standings = RacePlayerFolders.StandingsDirectoryName + "/";
        private const string Payload = "payload/";
        private const string Trees = Payload + "trees/";

        internal readonly SortedDictionary<string, byte[]> Files;
        internal readonly List<string> Placeholders = new List<string>();

        internal RaceDamage(SortedDictionary<string, byte[]> files)
        {
            Files = files;
        }

        internal void Do(RaceFault fault)
        {
            int[] seqs = Seqs();
            if (seqs.Length < 2)
                throw new InvalidOperationException(fault + " needs a player who has shared twice");
            int newest = seqs[seqs.Length - 1], before = seqs[seqs.Length - 2];
            string file = PathOf(newest);
            switch (fault)
            {
                case RaceFault.HalfSynced:
                    Files[file] = Half(Files[file]);
                    break;
                case RaceFault.FilesNotArrived:
                    HashSet<string> older = Named(seqs.Take(seqs.Length - 1));
                    foreach (string path in Named(new[] { newest }).Where(p => !older.Contains(p)))
                        Files.Remove(path);
                    break;
                case RaceFault.MissingPayload:
                    Files.Remove(TrajectoryOf(NewestFlight(Read(newest))));
                    break;
                case RaceFault.Placeholder:
                    StandingRecording late = NewestFlight(Read(newest));
                    Placeholders.Add(TrajectoryOf(late));
                    Placeholders.Add(GhostOf(late));
                    break;

                case RaceFault.SeqGap:
                    Edit(newest, s => s.Seq++);
                    Move(newest, newest + 1);
                    break;
                case RaceFault.BrokenChain:
                    Edit(newest, s => s.PrevHash = RaceHash.Proof256(new byte[0]));
                    break;
                case RaceFault.PrunedMiddle:
                    Files.Remove(PathOf(before));
                    break;
                case RaceFault.DeletedLatest:
                    Files.Remove(file);
                    break;
                case RaceFault.Renumbered:
                    Move(newest, newest + 1);
                    break;
                case RaceFault.EditedOlder:
                    Edit(before, DateEarlier);
                    break;
                case RaceFault.EditedNewest:
                    Edit(newest, DateEarlier);
                    break;
                case RaceFault.EditedUnproven:
                    byte[] honest = Files[file];
                    Edit(newest, DateEarlier);
                    Files[file] = Text(Files[file]).Concat(honest.Skip(Text(honest).Length)).ToArray();
                    break;
                case RaceFault.TwoMachines:
                    Edit(newest, WithoutTheNewestMission);
                    break;
                case RaceFault.FutureStamp:
                    Edit(newest, s => s.ExportedRealTime = s.ExportedRealTime.AddYears(10));
                    break;
                case RaceFault.StrayNumber:
                    Files[PathOf(RaceFileNames.MaxSeq)] = Files[file];
                    break;
                case RaceFault.OtherPlayer:
                    Edit(newest, s => s.PlayerId = InMemoryRaceFolder.LocalPlayerId);
                    break;

                case RaceFault.NewerRaceFormat:
                    Edit(newest, s => s.RaceFormat = RaceFormat.Current + 1);
                    break;
                case RaceFault.NewerRecording:
                    Edit(newest, s =>
                    {
                        StandingRecording rec = NewestFlight(s);
                        rec.FormatVersion = RecordingSchema.CurrentRecordingFormatVersion + 1;
                        Replace(s, rec, RaceFileNames.TrajectorySuffix, InFormat(rec.FormatVersion, rec.Id, Files[TrajectoryOf(rec)]));
                    });
                    break;

                case RaceFault.UnsafeId:
                    Edit(newest, s => NewestFlight(s).Id = "../../../persistent");
                    break;
                case RaceFault.NulId:
                    Edit(newest, s => NewestFlight(s).Id = "NUL");
                    break;
                case RaceFault.ConId:
                    Edit(newest, s => NewestFlight(s).Id = "con");
                    break;
                case RaceFault.CapitalHash:
                    // A letter is put there: a hash can be all digits.
                    Edit(newest, s => NewestFlight(s).Prec = "A" + NewestFlight(s).Prec.Substring(1));
                    break;
                case RaceFault.DuplicateRow:
                    Edit(newest, s => s.Recordings.Add(NewestFlight(s)));
                    break;
                case RaceFault.TooManyRows:
                    Edit(newest, s => NewestFlight(s).Tools.AddRange(Enumerable.Repeat(
                        new StandingMark { MarkKind = "cheat", UT = 1 }, StandingCodec.MaxRows)));
                    break;
                case RaceFault.NaNInStanding:
                    Edit(newest, s => NewestFlight(s).EndUT = double.NaN);
                    break;
                case RaceFault.InfinityInStanding:
                    Edit(newest, s => NewestFlight(s).EndUT = double.PositiveInfinity);
                    break;
                case RaceFault.NameWithTags:
                    const string tagged = "<size=80><color=red>Ana\u2028<b>First</b>";
                    Edit(newest, s =>
                    {
                        s.Look.DisplayName = tagged;
                        s.VesselNames[NewestFlight(s).Id] = tagged;
                    });
                    PlayerManifest joined = ReadJoinRecord();
                    Files[RaceManifestCodec.PlayerFileName] = RaceFolderBuilder.Cfg(RaceManifestCodec.WritePlayer(
                        joined.AsNow(tagged, joined.Look, joined.SiteSlot, joined.HasShared, joined.HasFlown)));
                    break;
                case RaceFault.NameWithLineFeed:
                    // The writer makes a blank of a line feed, so this is a file that no Parsek wrote.
                    string key = RaceManifestCodec.KeyDisplayName + " = ";
                    Files[file] = StandingCodec.WithProof(Encoding.UTF8.GetBytes(
                        Encoding.UTF8.GetString(Text(Files[file])).Replace(key, key + "Ana\n")));
                    break;
                case RaceFault.HalfJoinRecord:
                    Files[RaceManifestCodec.PlayerFileName] = Half(Files[RaceManifestCodec.PlayerFileName]);
                    break;

                case RaceFault.NaNInTree:
                    Edit(newest, s => OrbitAfterTheEnd(s, "NaN"));
                    break;
                case RaceFault.InfinityInTree:
                    Edit(newest, s => OrbitAfterTheEnd(s, "Infinity"));
                    break;
                case RaceFault.NaNInTrajectory:
                    Edit(newest, s => PlaceASample(s, double.NaN));
                    break;
                case RaceFault.InfinityInTrajectory:
                    Edit(newest, s => PlaceASample(s, double.PositiveInfinity));
                    break;
                case RaceFault.DamagedTree:
                    Standing whole = Read(newest);
                    Damage(TreePath(TreeOf(whole, NewestFlight(whole).TreeId)));
                    break;
                case RaceFault.DamagedGhost:
                    Damage(GhostOf(NewestFlight(Read(newest))));
                    break;
                case RaceFault.GhostUnpacksPastItsLength:
                    Edit(newest, s => Replace(s, NewestFlight(s), RaceFileNames.GhostSuffix,
                        SnapshotSidecarCodec.AssembleFile(new byte[1024], Deflated(new byte[1024 * 1024]))));
                    break;
                case RaceFault.TrajectoryUnpacksPastTheLimit:
                    var body = new byte[TrajectorySidecarV2.MaxBodyBytes + 1];
                    Edit(newest, s => Replace(s, NewestFlight(s), RaceFileNames.TrajectorySuffix,
                        TrajectorySidecarV2.AssembleFile(0, NewestFlight(s).Id, 0, body, Deflated(body))));
                    break;
                case RaceFault.TooLargeStanding:
                    byte[] text = Text(Files[file]);
                    byte[] comment = Encoding.ASCII.GetBytes("//" + new string(' ', StandingCodec.MaxBytes - text.Length) + "\n");
                    Files[file] = StandingCodec.WithProof(text.Concat(comment).ToArray());
                    break;
                case RaceFault.TooLargeGhost:
                    Edit(newest, s =>
                    {
                        byte[] ghost = Files[GhostOf(NewestFlight(s))];
                        Array.Resize(ref ghost, SnapshotSidecarCodec.MaxPayloadBytes + 1);
                        Replace(s, NewestFlight(s), RaceFileNames.GhostSuffix, ghost);
                    });
                    break;

                case RaceFault.ConflictCopies:
                    string trajectory = TrajectoryOf(NewestFlight(Read(newest)));
                    byte[] shared = Files[file];
                    Edit(newest, DateEarlier);
                    foreach (string mark in new[] { " (1)", " (Ana's conflicted copy 2026-12-22)", "-conflict-20261222-200000" })
                    {
                        Files[Marked(file, mark)] = Files[file];
                        Files[Marked(trajectory, mark)] = Files[trajectory];
                    }
                    Files[file] = shared;
                    break;
                case RaceFault.TooManyFiles:
                    for (int i = 0; i < OwnMirror.MaxEntries; i++)
                        Files[Standings + "desktop (" + i.ToString("D5", CultureInfo.InvariantCulture) + ").ini"] = new byte[1];
                    break;

                case RaceFault.EmptyJoinRecord:
                    Files[RaceManifestCodec.PlayerFileName] = new byte[0];
                    break;
                case RaceFault.StandingNotText:
                    Append(file, new byte[] { 0xFF, (byte)'\n' });
                    break;
                case RaceFault.TooManyLines:
                    Append(file, Enumerable.Repeat((byte)'\n', StandingCodec.MaxLines).ToArray());
                    break;
                case RaceFault.TooDeep:
                    Append(file, Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("A\n{\n", RaceCfgText.MaxDepth + 1))
                        + string.Concat(Enumerable.Repeat("}\n", RaceCfgText.MaxDepth + 1))));
                    break;
                case RaceFault.OlderRaceFormat:
                    Edit(newest, s => s.RaceFormat = 0);
                    break;
                case RaceFault.NoPlayerId:
                    Files[file] = StandingCodec.WithProof(Encoding.UTF8.GetBytes(
                        Encoding.UTF8.GetString(Text(Files[file])).Replace(RaceLinkCodec.KeyPlayerId + " = ", "somebody = ")));
                    break;

                case RaceFault.OlderRecording:
                    Edit(newest, s => NewestFlight(s).FormatVersion = 0);
                    break;
                case RaceFault.WrongTree:
                    Edit(newest, s => EditTree(s, NewestFlight(s).TreeId, tree => tree.GetNode(RaceTreeFile.NodeTree).SetValue("id", "tree-x")));
                    break;
                case RaceFault.NoProofs:
                    Edit(newest, s => EditTree(s, NewestFlight(s).TreeId, tree => tree.RemoveNode(RaceTreeFile.NodeProofs)));
                    break;
                case RaceFault.NotInTree:
                    Edit(newest, s => EditTree(s, NewestFlight(s).TreeId, tree => tree.GetNode(RaceTreeFile.NodeTree)
                        .RemoveNode(FlightNode(tree, NewestFlight(s).Id))));
                    break;
                case RaceFault.TwiceInTree:
                    Edit(newest, s => EditTree(s, NewestFlight(s).TreeId, tree => tree.GetNode(RaceTreeFile.NodeTree)
                        .AddNode(FlightNode(tree, NewestFlight(s).Id).CreateCopy())));
                    break;
                case RaceFault.EndsBeforeItBegins:
                    Edit(newest, s => EditFlight(s, node => node.SetValue("explicitEndUT", "0")));
                    break;
                case RaceFault.OrbitOfNoShape:
                    Edit(newest, s => EditFlight(s, node => node.SetValue("tOrbEcc", "1", true)));
                    break;
                case RaceFault.UnknownBody:
                    Edit(newest, s => EditFlight(s, node => node.SetValue("endpointBodyName", "Nibiru", true)));
                    break;
                case RaceFault.WrongRecording:
                    Edit(newest, s => Replace(s, NewestFlight(s), RaceFileNames.TrajectorySuffix, Files[TrajectoryOf(s.Recordings[0])]));
                    break;
                case RaceFault.EmptyTrajectory:
                    Edit(newest, s => EditTrajectory(s, flight => { flight.Points.Clear(); flight.TrackSections.Clear(); }));
                    break;
                case RaceFault.TooMuchWork:
                    var craft = new ConfigNode("VESSEL");
                    for (int i = 0; i <= RacePayloadLimits.MaxLoadWork / RivalFlightLoader.PartFoundUnits; i++)
                        craft.AddNode("PART").AddValue("name", "part" + i.ToString(CultureInfo.InvariantCulture));
                    Edit(newest, s => Replace(s, NewestFlight(s), RaceFileNames.GhostSuffix, SnapshotSidecarCodec.Encode(craft)));
                    break;
                case RaceFault.GhostWithoutParts:
                    Edit(newest, s => Replace(s, NewestFlight(s), RaceFileNames.GhostSuffix, SnapshotSidecarCodec.Encode(new ConfigNode("VESSEL"))));
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(fault), fault, "no damage for it");
            }
        }

        // ------------------------------------------------------------------ standings

        private int[] Seqs()
        {
            var seqs = new List<int>();
            foreach (string path in Files.Keys)
            {
                RaceFileName name;
                if (path.StartsWith(Standings, StringComparison.Ordinal)
                    && RaceFileNames.TryParse(path.Substring(Standings.Length), out name, out _) && name.FileKind == RaceFileKind.Standing)
                    seqs.Add(name.Seq);
            }
            seqs.Sort();
            return seqs.ToArray();
        }

        private static string PathOf(int seq)
        {
            return Standings + RaceFileNames.Standing(seq);
        }

        private Standing Read(int seq)
        {
            Standing standing;
            string reason;
            if (!StandingCodec.TryRead(Files[PathOf(seq)], out standing, out reason))
                throw new InvalidOperationException("a fault before this one left no standing to damage: " + reason);
            return standing;
        }

        private void Edit(int seq, Action<Standing> change)
        {
            Standing standing = Read(seq);
            change(standing);
            Files[PathOf(seq)] = StandingCodec.Write(standing, standing.RaceFormat);
        }

        private void Move(int from, int to)
        {
            Files[PathOf(to)] = Files[PathOf(from)];
            Files.Remove(PathOf(from));
        }

        private static StandingRecording NewestFlight(Standing s)
        {
            return s.Recordings.OrderByDescending(r => r.EndUT).First();
        }

        private static void DateEarlier(Standing s)
        {
            StandingRecording rec = NewestFlight(s);
            rec.StartUT -= 10;
            rec.EndUT -= 10;
        }

        private static void WithoutTheNewestMission(Standing s)
        {
            string tree = NewestFlight(s).TreeId;
            foreach (StandingRecording rec in s.Recordings.Where(r => r.TreeId == tree))
                s.VesselNames.Remove(rec.Id);
            s.Recordings.RemoveAll(r => r.TreeId == tree);
            s.Trees.RemoveAll(t => t.Id == tree);
            s.MissionNames.Remove(tree);
            s.FrontierUT = s.Recordings.Count > 0 ? s.Recordings.Max(r => r.EndUT) : 0;
            s.ExportedRealTime = s.ExportedRealTime.AddMinutes(7);
        }

        private PlayerManifest ReadJoinRecord()
        {
            ConfigNode node;
            PlayerManifest player;
            string reason;
            if (!RaceCfgText.TryParse(Files[RaceManifestCodec.PlayerFileName], out node, out reason)
                || !RaceManifestCodec.TryReadPlayer(node, out player, out reason))
                throw new InvalidOperationException(reason);
            return player;
        }

        // ------------------------------------------------------------------ the files a standing names

        private static StandingTree TreeOf(Standing s, string treeId)
        {
            return s.Trees.Find(t => t.Id == treeId);
        }

        private static string TreePath(StandingTree tree)
        {
            return Trees + RaceFileNames.Payload(tree.Id, tree.Hash, RaceFileNames.TreeSuffix);
        }

        private static string TrajectoryOf(StandingRecording rec)
        {
            return Payload + RaceFileNames.Payload(rec.Id, rec.Prec, RaceFileNames.TrajectorySuffix);
        }

        private static string GhostOf(StandingRecording rec)
        {
            return Payload + RaceFileNames.Payload(rec.Id, rec.Ghost, RaceFileNames.GhostSuffix);
        }

        private HashSet<string> Named(IEnumerable<int> seqs)
        {
            var named = new HashSet<string>(StringComparer.Ordinal);
            foreach (Standing s in seqs.Select(Read))
            {
                s.Trees.ForEach(t => named.Add(TreePath(t)));
                s.Recordings.ForEach(r => { named.Add(TrajectoryOf(r)); named.Add(GhostOf(r)); });
            }
            return named;
        }

        /// <summary>
        /// Gives a flight another file, under the name and with the proof of its bytes. The file before stays
        /// for the standings that name it.
        /// </summary>
        private void Replace(Standing s, StandingRecording rec, string suffix, byte[] bytes)
        {
            bool trajectory = suffix == RaceFileNames.TrajectorySuffix;
            string hash = RaceHash.Name64(bytes);
            if (trajectory)
                rec.Prec = hash;
            else
                rec.Ghost = hash;
            Files[trajectory ? TrajectoryOf(rec) : GhostOf(rec)] = bytes;
            EditTree(s, rec.TreeId, file => file.GetNode("PROOFS").GetNodes("P").Single(p => p.GetValue(StandingCodec.KeyId) == rec.Id)
                .SetValue(trajectory ? StandingCodec.KeyPrec : StandingCodec.KeyGhost, RaceHash.Proof256(bytes)));
        }

        private void EditTree(Standing s, string treeId, Action<ConfigNode> change)
        {
            ConfigNode file;
            string reason;
            if (!RaceCfgText.TryParse(Files[TreePath(TreeOf(s, treeId))], StandingCodec.MaxLines, out file, out reason))
                throw new InvalidOperationException(reason);
            change(file);
            byte[] bytes = RaceFolderBuilder.Cfg(file);
            var tree = new StandingTree { Id = treeId, Hash = RaceHash.Name64(bytes), Proof = RaceHash.Proof256(bytes) };
            s.Trees[s.Trees.FindIndex(t => t.Id == treeId)] = tree;
            Files[TreePath(tree)] = bytes;
        }

        private static ConfigNode FlightNode(ConfigNode treeFile, string id)
        {
            return treeFile.GetNode(RaceTreeFile.NodeTree).GetNodes(RaceTreeFile.NodeRecording).Single(r => r.GetValue("recordingId") == id);
        }

        /// <summary>Changes the newest flight's node in its tree file.</summary>
        private void EditFlight(Standing s, Action<ConfigNode> change)
        {
            StandingRecording rec = NewestFlight(s);
            EditTree(s, rec.TreeId, file => change(FlightNode(file, rec.Id)));
        }

        private void OrbitAfterTheEnd(Standing s, string number)
        {
            EditFlight(s, node =>
            {
                node.SetValue("tOrbBody", "Kerbin", true);
                node.SetValue("tOrbSma", number, true);
            });
        }

        private void PlaceASample(Standing s, double number)
        {
            EditTrajectory(s, flight =>
            {
                TrajectoryPoint point = flight.Points[0];
                point.latitude = number;
                flight.Points[0] = point;
            });
        }

        private void EditTrajectory(Standing s, Action<RecordingTrajectoryPayload> change)
        {
            StandingRecording rec = NewestFlight(s);
            byte[] file = Files[TrajectoryOf(rec)];
            var flight = new RecordingTrajectoryPayload();
            TrajectorySidecarV2.V2Header header = TrajectorySidecarV2.ParseHeader(file, TrajectorySidecarV2.MaxBodyBytes);
            TrajectorySidecarV2.ParseBody(TrajectorySidecarV2.InflateAndVerify(file, header), flight);
            TrajectorySidecarV2.ApplyFlatRule(flight, header);
            change(flight);
            var carrier = new Recording
            {
                RecordingId = rec.Id, Points = flight.Points, OrbitSegments = flight.OrbitSegments, PartEvents = flight.PartEvents,
                FlagEvents = flight.FlagEvents, SegmentEvents = flight.SegmentEvents, TrackSections = flight.TrackSections,
            };
            TrajectorySidecarV2.WritePlan plan = TrajectorySidecarV2.PlanWrite(carrier);
            byte[] body = TrajectorySidecarV2.EncodeBody(carrier, plan);
            Replace(s, rec, RaceFileNames.TrajectorySuffix,
                TrajectorySidecarV2.AssembleFile(0, rec.Id, plan.HeaderFlags, body, Deflated(body)));
        }

        /// <summary>The file with another number in its header.</summary>
        private static byte[] InFormat(int version, string id, byte[] file)
        {
            Func<int, byte[]> header = v =>
            {
                var stream = new MemoryStream();
                using (var writer = new BinaryWriter(stream, Encoding.UTF8))
                    TrajectorySidecarBinary.WriteHeaderPrefix(writer, v, 0, id);
                return stream.ToArray();
            };
            return header(version).Concat(file.Skip(header(RaceFormat.RecordingLayout).Length)).ToArray();
        }

        // ------------------------------------------------------------------ bytes

        /// <summary>The compressor of the export: the framework's gives other bytes on another runtime.</summary>
        private static byte[] Deflated(byte[] bytes)
        {
            var deflate = new PortableDeflate(bytes);
            while (!deflate.Step(1024 * 1024)) { }
            return deflate.ToArray();
        }

        private static byte[] Half(byte[] bytes)
        {
            return bytes.Take(bytes.Length / 2).ToArray();
        }

        /// <summary>A standing without its proof line.</summary>
        private static byte[] Text(byte[] standing)
        {
            return standing.Take(Array.LastIndexOf(standing, (byte)'\n', standing.Length - 2) + 1).ToArray();
        }

        /// <summary>More text in front of the proof line, with a new proof.</summary>
        private void Append(string standing, byte[] more)
        {
            Files[standing] = StandingCodec.WithProof(Text(Files[standing]).Concat(more).ToArray());
        }

        private void Damage(string path)
        {
            byte[] bytes = (byte[])Files[path].Clone();
            bytes[bytes.Length / 2] ^= 1;
            Files[path] = bytes;
        }

        /// <summary><c>000003.pstd</c> as <c>000003 (1).pstd</c>.</summary>
        private static string Marked(string path, string mark)
        {
            int dot = path.LastIndexOf('.');
            return path.Substring(0, dot) + mark + path.Substring(dot);
        }
    }
}
