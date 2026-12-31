using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Parsek.Tests.Generators;
using Parsek.Tests.Race.Sim;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The copy between the shared folder and the save's race directory over real files (multiplayer
    /// R3E-16; design 15.9): whole files or none, nothing written over, patience with locks, the budgets
    /// of a frame and a poll, and files a sync program keeps online. Time is the test's.
    /// </summary>
    [Collection("Sequential")]
    public class RaceMainThreadTransportTests : IDisposable
    {
        private sealed class SlowFiles : RaceFileCalls
        {
            internal RaceMainThreadTransportTests Test;
            /// <summary>The files of which only the name is here, by the end of their path.</summary>
            internal readonly HashSet<string> Online = new HashSet<string>();
            internal readonly List<string> Pins = new List<string>(), Opened = new List<string>();
            internal readonly Dictionary<string, double> OpenTakes = new Dictionary<string, double>();
            internal double CallTakes, FlushTakes;
            /// <summary>The files whose bytes were sent to the disk, each while it had no name of its own yet.</summary>
            internal readonly List<string> Flushed = new List<string>();
            /// <summary>Happens before the next open.</summary>
            internal Action BeforeOpen;

            private static string NameOf(string path)
            {
                return Path.GetFileName(path);
            }

            internal override bool TryGetAttributes(string path, out int attributes)
            {
                bool there = base.TryGetAttributes(path, out attributes);
                if (Online.Contains(NameOf(path)))
                    attributes |= 0x400000;
                return there;
            }

            internal override void Pin(string path)
            {
                Pins.Add(NameOf(path));
            }

            internal override void FlushToDisk(FileStream stream)
            {
                Assert.True(stream.Length > 0 && stream.Name.EndsWith(RaceFileNames.PartSuffix) && File.Exists(stream.Name), stream.Name);
                Flushed.Add(NameOf(stream.Name.Substring(0, stream.Name.Length - RaceFileNames.PartSuffix.Length)));
                Test.ms += FlushTakes;
                base.FlushToDisk(stream);
            }

            internal override Stream OpenRead(string path)
            {
                BeforeOpen?.Invoke();
                double takes;
                Test.ms += OpenTakes.TryGetValue(NameOf(path), out takes) ? takes : CallTakes;
                Opened.Add(NameOf(path));
                Online.Remove(NameOf(path));
                return base.OpenRead(path);
            }
        }

        // In memory where there is such a folder: each arriving file is flushed to its disk, and 2000 of them took 24 s on a busy one.
        private readonly string top = Path.Combine(Directory.Exists("/dev/shm") ? "/dev/shm" : Path.GetTempPath(), "parsek-transport-" + Guid.NewGuid().ToString("N"));
        private readonly string shared, local;
        private readonly List<string> logLines = new List<string>();
        private readonly SlowFiles files;
        private RaceMainThreadTransport transport;
        private double ms;
        /// <summary>Every look at the clock finds a frame's time gone, so a step does one operation.</summary>
        private bool oneOperation;

        public RaceMainThreadTransportTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            RaceGate.Clear(out _);
            RaceFreeze.ResetForTesting();
            shared = Path.Combine(top, "shared");
            local = Path.Combine(top, "local");
            Directory.CreateDirectory(shared);
            Directory.CreateDirectory(local);
            files = new SlowFiles { Test = this };
            NewTransport();
            transport.BeginPoll();
        }

        public void Dispose()
        {
            transport.Stop();
            RaceMainThreadTransport.HeldOffline = false;
            Directory.Delete(top, true);
            RaceFreeze.ResetForTesting();
            RaceGate.Clear(out _);
            ParsekLog.ResetTestOverrides();
        }

        private void NewTransport()
        {
            transport = new RaceMainThreadTransport(shared, new RaceFolder(local), files, () => oneOperation ? ms += RaceMainThreadTransport.FrameMs : ms);
        }

        private static byte[] Bytes(int length, byte first = 1)
        {
            var bytes = new byte[length];
            for (int i = 0; i < length; i++)
                bytes[i] = (byte)(first + i * 7);
            return bytes;
        }

        private static void Put(string root, string path, byte[] bytes)
        {
            path = Path.Combine(root, path);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllBytes(path, bytes);
        }

        private static string[] FilesIn(string root)
        {
            return Directory.GetFiles(root, "*", SearchOption.AllDirectories).Select(p => p.Substring(root.Length + 1).Replace('\\', '/'))
                .OrderBy(p => p, StringComparer.Ordinal).ToArray();
        }

        private void Out(string path, string proof = null, int maxBytes = 1 << 24)
        {
            transport.RequestCopy(new RaceCopyRequest { Direction = RaceCopyDirection.ToShared, SharedPath = "p/" + path, LocalPath = "own/" + path, Proof = proof, MaxBytes = maxBytes });
        }

        private void In(string path, string proof = null, int maxBytes = 1 << 24)
        {
            transport.RequestCopy(new RaceCopyRequest { Direction = RaceCopyDirection.ToLocal, SharedPath = path, LocalPath = "in/" + path, Proof = proof, MaxBytes = maxBytes });
        }

        /// <summary>Frames of a sixtieth of a second until nothing more is to be done in this poll.</summary>
        private List<RaceArrival> Run(int maxFrames = 100000)
        {
            var all = new List<RaceArrival>();
            while (transport.HasWork && maxFrames-- > 0)
            {
                transport.Step();
                all.AddRange(transport.Drain());
                ms += 16;
            }
            return all;
        }

        private static string Said(IEnumerable<RaceArrival> arrivals)
        {
            return string.Join(" ", arrivals.Select(a => a.SharedPath + ":" + (a.Reason ?? "ok")));
        }

        // ------------------------------------------------------------------ the rules of the port

        /// <summary>The real transport and the one of the simulated machines answer alike.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ThePort_AnswersByOneSetOfRules(bool fake)
        {
            byte[] one = Bytes(300, 1), two = Bytes(300, 2);
            string proof = RaceHash.Proof256(one);
            var ownFiles = new Dictionary<string, byte[]> { { "own/new", one }, { "own/same", one }, { "own/other", one }, { "own/longer", one }, { "own/bad", two }, { "own/named", one }, { "own/misnamed", two },
                { "in/kept", one }, { "in/spoilt", new byte[300] }, { "in/grown", one.Concat(two).ToArray() }, { "in/lost", two } };
            var sharedFiles = new Dictionary<string, byte[]> { { "p/same", one }, { "p/other", two }, { "p/longer", one.Concat(two).ToArray() }, { "race", one },
                { "kept", two }, { "spoilt", one }, { "grown", one } };
            IRaceTransport port;
            Func<string, byte[]> readShared, readLocal;
            FakeRaceTransport asFake = null;
            if (fake)
            {
                var store = new FakeSyncedStore(SimSchedule.FromSeed(1));
                store.AddMachine("m");
                var folder = new InMemoryRaceFolder();
                foreach (KeyValuePair<string, byte[]> f in ownFiles) folder.Files[f.Key] = f.Value;
                foreach (KeyValuePair<string, byte[]> f in sharedFiles) store.Write("m", f.Key, f.Value);
                port = asFake = new FakeRaceTransport(store, "m", folder);
                readShared = p => { byte[] b; store.TryOpen("m", p, out b, out _); return b; };
                readLocal = p => folder.Files.ContainsKey(p) ? folder.Files[p] : null;
            }
            else
            {
                foreach (KeyValuePair<string, byte[]> f in ownFiles) Put(local, f.Key, f.Value);
                foreach (KeyValuePair<string, byte[]> f in sharedFiles) Put(shared, f.Key, f.Value);
                port = transport;
                readShared = p => File.Exists(Path.Combine(shared, p)) ? File.ReadAllBytes(Path.Combine(shared, p)) : null;
                readLocal = p => File.Exists(Path.Combine(local, p)) ? File.ReadAllBytes(Path.Combine(local, p)) : null;
            }

            port.BeginPoll();
            foreach (string name in new[] { "new", "new", "same", "other", "longer", "bad", "gone" })
                port.RequestCopy(new RaceCopyRequest { Direction = RaceCopyDirection.ToShared, SharedPath = "p/" + name, LocalPath = "own/" + name, MaxBytes = 1000, Proof = proof });
            // No proof is known, and the hash in the name is.
            foreach (string name in new[] { "named", "misnamed" })
                port.RequestCopy(new RaceCopyRequest { Direction = RaceCopyDirection.ToShared, SharedPath = "p/" + name, LocalPath = "own/" + name, MaxBytes = 1000, Name64 = RaceHash.Name64(one) });
            foreach (string name in new[] { "race", "none" })
                port.RequestCopy(new RaceCopyRequest { Direction = RaceCopyDirection.ToLocal, SharedPath = name, LocalPath = "in/" + name, MaxBytes = 300 });
            port.RequestCopy(new RaceCopyRequest { Direction = RaceCopyDirection.ToLocal, SharedPath = "p/longer", LocalPath = "in/longer", MaxBytes = 599 });
            port.RequestCopy(new RaceCopyRequest { Direction = RaceCopyDirection.ToLocal, SharedPath = "p/other", LocalPath = "in/other", MaxBytes = 300, Proof = proof });
            // One that is here already: with the right bytes nobody looks at the shared one.
            foreach (string name in new[] { "kept", "spoilt", "grown", "lost" })
                port.RequestCopy(new RaceCopyRequest { Direction = RaceCopyDirection.ToLocal, SharedPath = name, LocalPath = "in/" + name, MaxBytes = 300, Proof = proof });
            var all = new List<RaceArrival>();
            while (port.HasWork)
            {
                port.Step();
                all.AddRange(port.Drain());
                ms += 16;
            }
            Assert.Equal("p/new:ok p/same:ok p/other:already-exists p/longer:already-exists p/bad:other-bytes p/gone:not-found p/named:ok p/misnamed:other-bytes race:ok none:not-found "
                + "p/longer:too-large p/other:other-bytes kept:ok spoilt:ok grown:ok lost:not-found", Said(all));
            // Of other bytes too: whether they are the same ones as the last time says whether the file still arrives.
            string other = RaceHash.Proof256(two);
            Assert.All(all, a => Assert.Equal(a.Reason == null ? proof : a.Reason == RaceReadReasons.OtherBytes ? other : null, a.Proof));
            Assert.Equal(one, readShared("p/new"));
            Assert.Equal(two, readShared("p/other"));
            Assert.Null(readShared("p/bad"));
            Assert.Equal(one, readShared("p/named"));
            Assert.Null(readShared("p/misnamed"));
            Assert.Equal(one, readLocal("in/race"));
            Assert.Null(readLocal("in/longer"));
            Assert.Null(readLocal("in/other"));
            foreach (string name in new[] { "kept", "spoilt", "grown" })
                Assert.Equal(one, readLocal("in/" + name));
            Assert.Null(readLocal("in/lost"));

            port.RequestListing("p", 5);
            port.RequestListing("players/x", 5);
            port.RequestListing("p", 5);
            port.Step();
            List<RaceArrival> listed = port.Drain();
            Assert.Equal(new[] { "longer", "named", "new", "other", "same" }, listed[0].Names);
            Assert.Empty(listed[1].Names);
            Assert.Equal(2, listed.Count);
            Assert.All(listed, l => Assert.True(l.IsListing && l.Reason == null));
            port.RequestListing("p", 4);
            port.Step();
            Assert.Equal("p:too-many-entries", Said(port.Drain()));
            foreach (string name in new[] { "p/same", "p/none", "nowhere/none", "p/same" })
                port.RequestDeletion(name);
            port.Step();
            List<RaceArrival> deleted = port.Drain();
            Assert.Equal("p/same:ok p/none:ok nowhere/none:ok", Said(deleted));
            Assert.All(deleted, d => Assert.True(d.IsDeletion && !d.IsListing));
            Assert.Null(readShared("p/same"));
            Assert.Equal(one, readShared("p/new"));

            port.RequestListing("p", 5);
            foreach (RaceCopyDirection direction in new[] { RaceCopyDirection.ToLocal, RaceCopyDirection.ToShared })
                port.RequestCopy(new RaceCopyRequest { Direction = direction, SharedPath = "p/same", LocalPath = direction == RaceCopyDirection.ToLocal ? "in/same" : "own/same", MaxBytes = 300 });
            foreach (string name in new[] { "p", "p/same", "never-asked" })
                port.Forget(name);
            port.Step();
            Assert.Equal("p/same:ok", Said(port.Drain()));
            Assert.Null(readLocal("in/same"));
            Assert.False(port.HasWork);

            if (asFake != null)
                asFake.Missing = true;
            else
                Directory.Delete(shared, true);
            port.RequestListing("p", 4);
            port.RequestCopy(new RaceCopyRequest { Direction = RaceCopyDirection.ToShared, SharedPath = "p/new", LocalPath = "own/new", MaxBytes = 1000 });
            port.Step();
            Assert.Equal("p:offline p/new:offline", Said(port.Drain()));
            Assert.False(port.HasWork);
            Assert.False(Directory.Exists(shared) && !fake);
        }

        /// <summary>What a player's own files are looked at and put back with (R3E-20), by both.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ThePort_SaysWhetherAFileIsRight_AndWritesOverOneOnlyWhenTold(bool fake)
        {
            byte[] one = Bytes(300, 1), two = Bytes(300, 2);
            string proof = RaceHash.Proof256(one);
            var sharedFiles = new Dictionary<string, byte[]> { { "p/right", one }, { "p/wrong", two }, { "p/long", one.Concat(two).ToArray() }, { "p/away", one }, { "p/sub/x", one } };
            IRaceTransport port = transport;
            Func<string, byte[]> readShared = p => File.Exists(Path.Combine(shared, p)) ? File.ReadAllBytes(Path.Combine(shared, p)) : null;
            Action<string, byte[]> write = (p, bytes) => Put(shared, p, bytes);
            Func<bool> isStillOnline = () => files.Online.Contains("away") && files.Pins.Count == 0;
            if (fake)
            {
                var store = new FakeSyncedStore(SimSchedule.FromSeed(1));
                store.AddMachine("m");
                var folder = new InMemoryRaceFolder();
                folder.Files["own/one"] = one;
                folder.Files["own/bad"] = two;
                port = new FakeRaceTransport(store, "m", folder);
                readShared = p => { byte[] b; store.TryPeek("m", p, out b); return b; };
                write = (p, bytes) => store.Write("m", p, bytes);
                isStillOnline = () => store.IsPlaceholder("m", "p/away");
                foreach (KeyValuePair<string, byte[]> f in sharedFiles) write(f.Key, f.Value);
                store.MakePlaceholder("m", "p/away");
            }
            else
            {
                foreach (KeyValuePair<string, byte[]> f in sharedFiles) write(f.Key, f.Value);
                Put(local, "own/one", one);
                Put(local, "own/bad", two);
                files.Online.Add("away");
            }
            Func<List<RaceArrival>> run = () =>
            {
                var all = new List<RaceArrival>();
                while (port.HasWork)
                {
                    port.Step();
                    all.AddRange(port.Drain());
                    ms += 16;
                }
                return all;
            };
            Func<Dictionary<string, string>> stamps = () =>
            {
                port.RequestListing("p", 9, true);
                RaceArrival listed = run().Single();
                Assert.Equal(listed.Names.Length, listed.Stamps.Length);
                return listed.Names.Select((n, i) => new KeyValuePair<string, string>(n, listed.Stamps[i])).ToDictionary(p => p.Key, p => p.Value);
            };
            port.BeginPoll();
            port.RequestListing("p", 9, false);
            Assert.Null(run().Single().Stamps);
            Dictionary<string, string> before = stamps();
            Assert.Equal(new[] { "away", "long", "right", "sub", "wrong" }, before.Keys.OrderBy(n => n, StringComparer.Ordinal));
            Assert.Equal("", before["sub"]);
            Assert.All(before.Where(s => s.Key != "sub"), s => Assert.Matches("^[0-9]+-[0-9]+$", s.Value));
            Assert.Equal(before, stamps());

            foreach (string name in new[] { "right", "right", "wrong", "long", "away", "none" })
                port.RequestProof(new RaceCopyRequest { SharedPath = "p/" + name, MaxBytes = 300, Proof = proof });
            List<RaceArrival> looked = run();
            Assert.Equal("p/away:kept-online p/long:too-large p/none:not-found p/right:ok p/wrong:other-bytes", Said(looked.OrderBy(a => a.SharedPath, StringComparer.Ordinal)));
            Assert.All(looked, a => Assert.True(a.IsProof && !a.IsListing && !a.IsDeletion));
            Assert.Equal(proof, looked.Single(a => a.Reason == null).Proof);
            Assert.True(isStillOnline());
            foreach (string name in new[] { "right", "wrong" })
                port.RequestProof(new RaceCopyRequest { SharedPath = "p/" + name, MaxBytes = 300, Name64 = RaceHash.Name64(one) });
            Assert.Equal("p/right:ok p/wrong:other-bytes", Said(run().OrderBy(a => a.SharedPath, StringComparer.Ordinal)));

            Action<string, string, RaceIfThere> send = (from, to, ifThere) => port.RequestCopy(new RaceCopyRequest
                { Direction = RaceCopyDirection.ToShared, SharedPath = "p/" + to, LocalPath = "own/" + from, MaxBytes = 300, Proof = proof, IfThere = ifThere });
            send("one", "wrong", RaceIfThere.Leave);
            send("one", "right", RaceIfThere.Leave);
            send("one", "new", RaceIfThere.Leave);
            Assert.Equal("p/new:ok p/right:already-exists p/wrong:already-exists", Said(run().OrderBy(a => a.SharedPath, StringComparer.Ordinal)));
            Assert.Equal(two, readShared("p/wrong"));
            Assert.Equal(one, readShared("p/new"));
            // What is damaged here takes nobody's place.
            send("bad", "long", RaceIfThere.Replace);
            send("one", "wrong", RaceIfThere.Replace);
            send("one", "newer", RaceIfThere.Replace);
            Assert.Equal("p/long:other-bytes p/newer:ok p/wrong:ok", Said(run().OrderBy(a => a.SharedPath, StringComparer.Ordinal)));
            Assert.Equal(600, readShared("p/long").Length);
            Assert.Equal(one, readShared("p/wrong"));
            Assert.Equal(one, readShared("p/newer"));
            write("p/right", one.Concat(two).ToArray());
            Dictionary<string, string> after = stamps();
            Assert.Equal(new[] { "away", "long", "new", "newer", "right", "sub", "wrong" }, after.Keys.OrderBy(n => n, StringComparer.Ordinal));
            Assert.NotEqual(before["right"], after["right"]);
            Assert.Equal(before["long"], after["long"]);
        }

        /// <summary>
        /// Every scene that ends stops the transport, and until R3E-17 each scene is one poll. A file that is
        /// kept online for good still arrives in the fourth poll that looks at it.
        /// </summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ThePort_CountsThePollsOfAFileKeptOnline_AcrossAStop(bool fake)
        {
            IRaceTransport port = transport;
            if (fake)
            {
                var store = new FakeSyncedStore(SimSchedule.FromSeed(1));
                store.AddMachine("m");
                store.Policy("m").PlaceholderPerMille = 1000;
                store.ForeignEdit("race", Bytes(300));
                store.DeliverDue();
                Assert.True(store.List("m", "").Single().IsPlaceholder);
                port = new FakeRaceTransport(store, "m", new InMemoryRaceFolder());
            }
            else
            {
                Put(shared, "race", Bytes(300));
                files.Online.Add("race");
            }
            Action ask = () =>
            {
                port.BeginPoll();
                port.RequestCopy(new RaceCopyRequest { Direction = RaceCopyDirection.ToLocal, SharedPath = "race", LocalPath = "in/race", MaxBytes = 300 });
                Assert.True(port.HasWork);
            };
            // Two scenes that ended before a frame of them came: nobody has looked at the file.
            for (int scene = 0; scene < 2; scene++)
            {
                ask();
                port.Stop();
            }
            for (int scene = 0; scene < RaceMainThreadTransport.PinPolls; scene++)
            {
                ask();
                while (port.HasWork)
                    port.Step();
                Assert.Empty(port.Drain());
                port.Stop();
                Assert.False(port.HasWork);
            }
            ask();
            while (port.HasWork)
            {
                port.Step();
                if (port.Drain().Any(a => a.SharedPath == "race" && a.Reason == null))
                    return;
            }
            Assert.True(false, "it never arrives");
        }

        [Fact]
        public void APathThatLeavesTheFolders_IsRefused_AndAFolderThatIsNoneIsNotOpened()
        {
            In("../x");
            transport.RequestCopy(new RaceCopyRequest { Direction = RaceCopyDirection.ToLocal, SharedPath = "x", LocalPath = "../x", MaxBytes = 1 });
            transport.RequestListing("..", 1);
            Assert.True(transport.HasWork);
            Assert.Equal("../x:unsafe-path x:unsafe-path ..:unsafe-path", Said(transport.Drain()));
            Assert.Null(RaceMainThreadTransport.Open("Sync", new RaceFolder(local)));
            Assert.Null(RaceMainThreadTransport.Open(null, new RaceFolder(local)));
            Assert.NotNull(RaceMainThreadTransport.Open(shared, new RaceFolder(local)));
        }

        [Fact]
        public void AnArrivedFile_TakesThePlaceOfTheOneBefore()
        {
            Put(shared, "race.cfg", Bytes(700000));
            Put(local, "in/race.cfg", Bytes(5));
            In("race.cfg");
            Assert.Equal("race.cfg:ok", Said(Run()));
            Assert.Equal(Bytes(700000), File.ReadAllBytes(Path.Combine(local, "in", "race.cfg")));
            Assert.Equal(new[] { "in/race.cfg" }, FilesIn(local));
        }

        /// <summary>After a power cut a name with nothing behind it would pass for the file.</summary>
        [Fact]
        public void BothWays_TheBytesAreOnTheDisk_BeforeTheFileHasItsName()
        {
            Put(shared, "f", Bytes(10));
            Put(local, "own/g", Bytes(10));
            files.FlushTakes = 30;
            In("f");
            Out("g");
            double before = ms;
            transport.Step();
            // The disk's time counts: nothing else begins in this frame.
            Assert.Equal(30, ms - before);
            Assert.Equal(new[] { "f" }, files.Flushed);
            Assert.Equal("f:ok p/g:ok", Said(Run()));
            Assert.Equal(new[] { "f", "g" }, files.Flushed);
        }

        [Fact]
        public void ADamagedLocalFile_IsSaid_AndOneThatIsHeldIsLeft()
        {
            string proof = RaceHash.Proof256(Bytes(700000));
            Put(shared, "a", Bytes(700000));
            Put(local, "in/a", Bytes(700000, 9));
            string kept = Path.Combine(local, "in", "a");
            using (new FileStream(kept, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                In("a", proof);
                Assert.StartsWith("a:io:", Said(Run()));
            }
            Assert.Equal(Bytes(700000, 9), File.ReadAllBytes(kept));
            In("a", proof);
            Assert.Equal("a:ok", Said(Run()));
            Assert.Equal(Bytes(700000), File.ReadAllBytes(kept));
            Assert.Equal(1, logLines.Count(l => l.Contains("[WARN][RaceSync] kept file is damaged, it is copied again: file=in/a")));
        }

        [Fact]
        public void OneThatIsHereAndRight_DoesNotBringTheSharedOneFromItsSyncProgram()
        {
            Put(shared, "far", Bytes(10));
            Put(local, "in/far", Bytes(10));
            files.Online.Add("far");
            In("far", RaceHash.Proof256(Bytes(10)));
            Assert.Equal("far:ok", Said(Run()));
            Assert.Empty(files.Pins);
            Assert.Empty(files.Flushed);
        }

        [Fact]
        public void NoNameThisLeaves_IsLongerThanTheLongestPathCounts()
        {
            Assert.InRange(RaceFileNames.PartSuffix.Length, 1, RacePaths.TemporarySuffixLength);
        }

        // ------------------------------------------------------------------ cut off

        [Fact]
        public void ACopyThatIsCutOff_LeavesOnlyAPart_WhichTheNextOneReplaces()
        {
            byte[] big = Bytes(3 * RaceMainThreadTransport.ChunkBytes + 5);
            Put(local, "own/big", big);
            for (int steps = 1; steps <= 7; steps++)
            {
                NewTransport();
                transport.BeginPoll();
                Out("big");
                oneOperation = true;
                for (int i = 0; i < steps; i++)
                {
                    transport.Step();
                    Assert.True(FilesIn(shared).All(f => f == "p/big.parsek-part") || steps >= 6 && i >= 5, string.Join(",", FilesIn(shared)));
                }
                // The game dies here: what it held is let go and nobody tidies up.
                byte[] part = File.Exists(Path.Combine(shared, "p/big.parsek-part")) ? ReadShared("p/big.parsek-part") : null;
                oneOperation = false;
                transport.Stop();
                Assert.DoesNotContain("p/big.parsek-part", FilesIn(shared));
                if (part != null)
                    Put(shared, "p/big.parsek-part", part.Concat(Bytes(9)).ToArray());
                NewTransport();
                Out("big");
                Assert.Equal("p/big:ok", Said(Run()));
                Assert.Equal(new[] { "p/big" }, FilesIn(shared));
                Assert.Equal(big, File.ReadAllBytes(Path.Combine(shared, "p", "big")));
                File.Delete(Path.Combine(shared, "p", "big"));
            }
        }

        [Fact]
        public void ACopyThatIsForgottenInTheMiddle_LeavesNothing_AndCanBeAskedForAgain()
        {
            byte[] big = Bytes(3 * RaceMainThreadTransport.ChunkBytes);
            Put(shared, "big", big);
            oneOperation = true;
            In("big");
            transport.Step();
            transport.Step();
            Assert.Equal(new[] { "in/big.parsek-part" }, FilesIn(local));
            transport.Forget("big");
            Assert.False(transport.HasWork);
            Assert.Empty(FilesIn(local));
            In("big");
            Assert.Equal("big:ok", Said(Run()));
            Assert.Equal(big, File.ReadAllBytes(Path.Combine(local, "in", "big")));
        }

        private static byte[] Read(string path)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                var bytes = new byte[stream.Length];
                stream.Read(bytes, 0, bytes.Length);
                return bytes;
            }
        }

        private byte[] ReadShared(string path)
        {
            try
            {
                return Read(Path.Combine(shared, path));
            }
            catch (IOException)
            {
                // It is held without sharing; what it holds does not matter here.
                return Bytes(3);
            }
        }

        // ------------------------------------------------------------------ locks

        [Fact]
        public void AFileThatIsHeld_IsTriedAgain_ThreeTimes()
        {
            Put(local, "own/a", Bytes(10));
            Put(local, "own/b", Bytes(10));
            Put(shared, "p/a", Bytes(10));
            string held = Path.Combine(shared, "p", "a");
            using (new FileStream(held, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                Out("a");
                Out("b");
                double start = ms;
                List<RaceArrival> all = Run();
                // The other one does not wait for it.
                Assert.StartsWith("p/b:ok p/a:io:", Said(all));
                Assert.InRange(ms - start, 6200, 6400);
                Out("a");
                Assert.Equal("", Said(Run(20)));
            }
            Assert.Equal("p/a:ok", Said(Run()));
            Assert.Equal(new[] { "p/a", "p/b" }, FilesIn(shared));
        }

        [Fact]
        public void AFreeze_AnswersEverythingWithItsReason()
        {
            Put(local, "own/a", Bytes(10));
            RaceFreeze.Install(() => true);
            Out("a");
            Assert.Equal("p/a:frozen:rewatch", Said(Run()));
            Assert.Empty(FilesIn(shared));
        }

        // ------------------------------------------------------------------ the budgets

        /// <summary>And a large cache is proven again at the same speed.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ThousandsOfFilesThatAreHere_ArriveInOnePoll_EightMillisecondsAFrame(bool cached)
        {
            const int count = 2000;
            for (int i = 0; i < count; i++)
                Put(cached ? local : shared, (cached ? "in/f/" : "f/") + i, new byte[] { (byte)i });
            files.CallTakes = 1;
            for (int i = 0; i < count; i++)
                In("f/" + i, RaceHash.Proof256(new byte[] { (byte)i }));
            int arrived = 0, frames = 0;
            while (transport.HasWork)
            {
                double before = ms;
                transport.Step();
                Assert.InRange(ms - before, 0, RaceMainThreadTransport.FrameMs);
                List<RaceArrival> got = transport.Drain();
                Assert.All(got, a => Assert.Null(a.Reason));
                arrived += got.Count;
                Assert.True(got.Count > 0 || !transport.HasWork);
                frames++;
                ms += 8;
            }
            Assert.Equal(count, arrived);
            Assert.InRange(frames, count / 8, count / 7);
        }

        [Fact]
        public void AFileThatTakesLong_IsLeftAloneInTheNextPoll_Once()
        {
            Put(shared, "slow", Bytes(10));
            Put(shared, "quick", Bytes(10));
            files.OpenTakes["slow"] = 400;
            In("slow");
            In("quick");
            Assert.Equal("quick:ok", Said(Run()));
            Assert.Contains(logLines, l => l.Contains("[INFO][RaceSync] slow: ms=400 file=slow"));
            transport.BeginPoll();
            Assert.False(transport.HasWork);
            transport.BeginPoll();
            Assert.Equal("slow:ok", Said(Run()));
        }

        // ------------------------------------------------------------------ kept online

        [Fact]
        public void AFileKeptOnline_IsAskedFor_AndArrivesUnopenedWhenItsProgramBringsIt()
        {
            foreach (string name in new[] { "far", "far2", "here" })
            {
                Put(shared, name, Bytes(10));
                In(name);
            }
            files.Online.UnionWith(new[] { "far", "far2" });
            Assert.Equal("here:ok", Said(Run()));
            Assert.Equal(new[] { "shared", "far", "far2" }, files.Pins);
            Assert.Equal(new[] { "here" }, files.Opened);
            Assert.Equal(1, logLines.Count(l => l.Contains("files are kept online only") && l.Contains("first=far")));

            files.Online.Remove("far");
            transport.BeginPoll();
            Assert.Equal("far:ok", Said(Run()));
            Assert.Equal(new[] { "here", "far" }, files.Opened);
            // Asked once, however often it is seen.
            Assert.Equal(3, files.Pins.Count);
            Assert.DoesNotContain(logLines, l => l.Contains("opened a file kept online"));
        }

        [Fact]
        public void OnesThatAreNotBrought_AreOpenedInTheFourthPoll_AsManyAsItsTimeAllows()
        {
            for (int i = 0; i < 5; i++)
            {
                Put(shared, "far" + i, Bytes(10));
                files.Online.Add("far" + i);
                files.OpenTakes["far" + i] = 20;
                In("far" + i);
            }
            for (int poll = 0; poll < 3; poll++)
            {
                Assert.Empty(Run());
                Assert.Empty(files.Opened);
                transport.BeginPoll();
            }
            Put(shared, "here", Bytes(10));
            In("here");
            // Three opens make 60 ms, and the third began before 50 were spent.
            Assert.Equal("here:ok far0:ok far1:ok far2:ok", Said(Run()));
            Assert.Contains(logLines, l => l.Contains("[INFO][RaceSync] opened a file kept online: ms=20 file=far0"));
            transport.BeginPoll();
            Assert.Equal("far3:ok far4:ok", Said(Run()));
        }

        /// <summary>A new job looks like one of a file that is here until it was looked at.</summary>
        [Fact]
        public void InANewScene_OnesThatHadTheirPolls_StillComeAfterWhatIsHere_WithinThePollsTime()
        {
            Action ask = () =>
            {
                for (int i = 0; i < 5; i++)
                    In("far" + i);
            };
            for (int i = 0; i < 5; i++)
            {
                Put(shared, "far" + i, Bytes(10));
                files.Online.Add("far" + i);
                files.OpenTakes["far" + i] = 20;
            }
            for (int poll = 0; poll < 3; poll++)
            {
                ask();
                Assert.Empty(Run());
                transport.Stop();
                transport.BeginPoll();
            }
            Put(shared, "here", Bytes(10));
            ask();
            In("here");
            Assert.Equal("here:ok far0:ok far1:ok far2:ok", Said(Run()));
            // Asked for once, the folder and each of them.
            Assert.Equal(6, files.Pins.Count);
        }

        // ------------------------------------------------------------------ a folder that goes away

        [Fact]
        public void AFolderThatGoesAwayInTheMiddleOfACopy_IsNotMadeAnew()
        {
            string drive = Path.Combine(top, "drive"), root = Path.Combine(drive, "sync");
            Directory.CreateDirectory(root);
            Put(local, "own/a", Bytes(10));
            foreach (string gone in new[] { root, drive })
            {
                transport = new RaceMainThreadTransport(root, new RaceFolder(local), files, () => ms);
                transport.BeginPoll();
                Out("a");
                files.BeforeOpen = () => Directory.Move(gone, gone + "-away");
                transport.Step();
                files.BeforeOpen = null;
                Assert.False(Directory.Exists(gone));
                Assert.Equal("p/a:offline", Said(Run()));
                Assert.False(Directory.Exists(gone));
                Directory.Move(gone + "-away", gone);
                Assert.Empty(FilesIn(drive));
            }
            Out("a");
            Assert.Equal("p/a:ok", Said(Run()));
        }

        [Fact]
        public void HeldOffline_EverythingReadsAsGone_AndNoFileIsTouched()
        {
            Put(local, "own/a", Bytes(10));
            Put(shared, "here", Bytes(10));
            RaceMainThreadTransport.HeldOffline = true;
            Out("a");
            In("here");
            Assert.Equal("p/a:offline here:offline", Said(Run()));
            Assert.Equal(new[] { "here" }, FilesIn(shared));
            Assert.Equal(new[] { "own/a" }, FilesIn(local));

            RaceMainThreadTransport.HeldOffline = false;
            Out("a");
            In("here");
            Assert.Equal("p/a:ok here:ok", Said(Run()));
        }

        [Fact]
        public void TheRealAttributes_AreAskedWithoutHarm()
        {
            var calls = new RaceFileCalls();
            Put(shared, "a", Bytes(10));
            int attributes;
            Assert.True(calls.TryGetAttributes(Path.Combine(shared, "a"), out attributes));
            Assert.Equal(0, attributes & RaceFileCalls.OnlineOnly);
            Assert.True(calls.TryGetAttributes(shared, out attributes));
            Assert.False(calls.TryGetAttributes(Path.Combine(shared, "none"), out attributes));
            Assert.False(calls.TryGetAttributes(Path.Combine(shared, "none", "none"), out attributes));
            calls.Pin(Path.Combine(shared, "a"));
            calls.Pin(shared);
            calls.Pin(Path.Combine(shared, "none"));
            Assert.Equal(Bytes(10), File.ReadAllBytes(Path.Combine(shared, "a")));
            Assert.Equal(new[] { "a" }, FilesIn(shared));
        }
    }
}
