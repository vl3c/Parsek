using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>The committed fixture flights as the public payload jobs read them.</summary>
    internal static class PublicPayloadFixtures
    {
        internal struct Flight
        {
            internal string Save;
            internal string Id;
            internal string Path;
            internal string Hash;
            internal bool FromVessel;
            public override string ToString() => System.IO.Path.GetFileName(Save) + "/" + Id;
        }

        private static IEnumerable<string> RecordingFolders()
        {
            // The files at the head of recording-quarantine-ksc are damaged or strayed copies on purpose.
            return FixtureCorpus.SaveDirs().Where(d => System.IO.Path.GetFileName(d) != "recording-quarantine-ksc")
                .Select(d => System.IO.Path.Combine(d, "Parsek", "Recordings")).Where(Directory.Exists);
        }

        private static List<Flight> Distinct(IEnumerable<Flight> flights)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var distinct = new List<Flight>();
            foreach (Flight flight in flights)
            {
                Flight named = flight;
                named.Hash = SidecarContentHash.ComputeFile(flight.Path);
                if (seen.Add(named.Hash + named.Id))
                    distinct.Add(named);
            }
            return distinct;
        }

        /// <summary>Every recording's look: its ghost file, or its vessel file when it has no other.</summary>
        internal static List<Flight> Ghosts(bool distinct = true)
        {
            IEnumerable<Flight> all = RecordingFolders().SelectMany(folder =>
            {
                string save = System.IO.Path.GetDirectoryName(System.IO.Path.GetDirectoryName(folder));
                return Directory.GetFiles(folder, "*.prec").OrderBy(p => p, StringComparer.Ordinal).Select(prec =>
                {
                    string id = System.IO.Path.GetFileNameWithoutExtension(prec);
                    string ghost = System.IO.Path.Combine(folder, id + "_ghost.craft");
                    bool fromVessel = !File.Exists(ghost);
                    return new Flight { Save = save, Id = id, FromVessel = fromVessel,
                        Path = fromVessel ? System.IO.Path.Combine(folder, id + "_vessel.craft") : ghost };
                });
            }).Where(f => File.Exists(f.Path) && SnapshotSidecarCodec.HasBinaryMagic(f.Path));
            return distinct ? Distinct(all) : all.Select(f => { f.Hash = SidecarContentHash.ComputeFile(f.Path); return f; }).ToList();
        }

        /// <summary>Every snapshot file, a craft's beside its own ghost's too: any of them can be the look
        /// of a flight whose ghost is the craft.</summary>
        internal static List<Flight> Snapshots()
        {
            return Distinct(RecordingFolders().SelectMany(folder => Directory.GetFiles(folder, "*.craft")
                .OrderBy(p => p, StringComparer.Ordinal).Where(SnapshotSidecarCodec.HasBinaryMagic)
                .Select(path => new Flight
                {
                    Save = System.IO.Path.GetDirectoryName(System.IO.Path.GetDirectoryName(folder)),
                    Id = System.IO.Path.GetFileNameWithoutExtension(path), Path = path,
                })));
        }

        internal static List<Flight> Trajectories()
        {
            return Distinct(RecordingFolders().SelectMany(folder => Directory.GetFiles(folder, "*.prec")
                .OrderBy(p => p, StringComparer.Ordinal).Select(prec => new Flight
                {
                    Save = System.IO.Path.GetDirectoryName(System.IO.Path.GetDirectoryName(folder)),
                    Id = System.IO.Path.GetFileNameWithoutExtension(prec), Path = prec,
                })));
        }

        /// <summary>Runs the job to its end; the time of its longest step.</summary>
        internal static double Run(PublicPayloadJob job, string save)
        {
            RecordingPaths.SaveRootOverrideForTesting = save;
            try
            {
                double longest = 0;
                bool done;
                do
                {
                    var watch = Stopwatch.StartNew();
                    done = job.Step();
                    longest = Math.Max(longest, watch.Elapsed.TotalMilliseconds);
                }
                while (!done);
                return longest;
            }
            finally
            {
                RecordingPaths.SaveRootOverrideForTesting = null;
            }
        }

        internal static double GravParameterOf(string body)
        {
            return RecordingOptimizer.StockBodyFacts(body).GravParameter;
        }

        internal static PublicTrajectoryJob Trajectory(string id, string hash, bool parentAnchored = false)
        {
            return new PublicTrajectoryJob(id, hash, parentAnchored, GravParameterOf);
        }

        internal static PublicGhostJob Ghost(Flight flight)
        {
            var job = new PublicGhostJob(flight.Id, flight.FromVessel, flight.Hash);
            Run(job, flight.Save);
            Assert.True(job.Reason == null, flight + ": " + job.Reason);
            return job;
        }

        /// <summary>Every kerbal the save knows.</summary>
        internal static string[] Kerbals(string save)
        {
            ConfigNode game = FixtureCorpus.LoadTextNode(System.IO.Path.Combine(save, "persistent.sfs"));
            ConfigNode roster = (game.GetNode("GAME") ?? game).GetNode("ROSTER");
            return roster == null ? new string[0]
                : roster.GetNodes("KERBAL").Select(k => k.GetValue("name")).Where(n => !string.IsNullOrEmpty(n)).ToArray();
        }
    }

    /// <summary>
    /// The ghost file as rivals get it (multiplayer R3E-03; design 4.3, 7.6): the look and nothing
    /// private, the same bytes on every machine. That the rival's loader takes the file is
    /// <see cref="PublicPayloadRoundTripTests"/>'s.
    /// </summary>
    [Collection("Sequential")]
    public class PublicGhostProjectionTests : IDisposable
    {
        private readonly string temp = Path.Combine(Path.GetTempPath(), "parsek-public-ghost-" + Guid.NewGuid().ToString("N"));

        public PublicGhostProjectionTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => { };
            ParsekLog.VerboseOverrideForTesting = true;
            Directory.CreateDirectory(Path.Combine(temp, "Parsek", "Recordings"));
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            RecordingPaths.SaveRootOverrideForTesting = null;
            Directory.Delete(temp, true);
        }

        private static string Project(string text, out string reason, int step = int.MaxValue)
        {
            var projection = new PublicGhostProjection(Encoding.UTF8.GetBytes(text));
            while (!projection.Step(step)) { }
            reason = projection.Reason;
            return reason == null ? Encoding.UTF8.GetString(projection.ToArray()) : null;
        }

        private static string Snapshot(string vessel)
        {
            return "SNAPSHOT_SIDECAR\n{\nVESSEL\n{\n" + vessel + "\n}\n}\n";
        }

        private const string Part = "PART\n{\nname = mk1pod\n}";

        private ConfigNode Craft(string shared)
        {
            string path = Path.Combine(temp, "shared.txt");
            File.WriteAllText(path, shared);
            return FixtureCorpus.LoadTextNode(path).GetNode("SNAPSHOT_SIDECAR").GetNode("VESSEL");
        }

        private PublicGhostJob Job(string id, bool fromVessel, ConfigNode snapshot)
        {
            string path = Path.Combine(temp, "Parsek", "Recordings", id + (fromVessel ? "_vessel.craft" : "_ghost.craft"));
            SnapshotSidecarCodec.Write(path, snapshot);
            var job = new PublicGhostJob(id, fromVessel, SidecarContentHash.ComputeFile(path));
            PublicPayloadFixtures.Run(job, temp);
            return job;
        }

        private ConfigNode Load(byte[] file)
        {
            string path = Path.Combine(temp, "shared.craft");
            File.WriteAllBytes(path, file);
            ConfigNode node;
            SnapshotSidecarProbe probe;
            Assert.True(SnapshotSidecarCodec.TryLoad(path, out node, out probe), probe.FailureReason);
            return node;
        }

        // ------------------------------------------------------------------ what is in it

        [Fact]
        public void OfACraftWithCrewNotesAndScience_OnlyTheLookComesOut()
        {
            ConfigNode craft = VesselSnapshotBuilder.FleaRocket("Jebediah's Ride", "Jebediah Kerman", 42)
                .WithCrewInventory("Jebediah Kerman", "evaScienceKit")
                .AddModuleToPart(0, "ModuleLight", ("isOn", "True"), ("lightR", "0.5"), ("uiWriteLock", "secret"))
                .AddModuleToPart(0, "ModuleScienceExperiment", ("Deployed", "True"), ("experimentID", "secret"))
                .AddModuleToPart(0, "KOSNameTag", ("nameTag", "secret"))
                .Build();
            ConfigNode part = craft.GetNodes("PART")[0];
            part.AddValue("state", "secret");
            part.AddNode("ACTIONS").AddValue("isOn", "secret");
            ConfigNode science = part.GetNodes("MODULE").Last(m => m.GetValue("name") == "ModuleScienceExperiment").AddNode("ScienceData");
            science.AddValue("name", "secret");
            craft.AddNode("ACTIONGROUPS").AddValue("Light", "secret");
            craft.AddNode("VESSELMODULES").AddNode("X").AddNode("PART").AddValue("name", "secret");

            PublicGhostJob job = Job("a", false, craft);
            Assert.Null(job.Reason);
            string text = Encoding.UTF8.GetString(PortableDeflateTests.Inflate(job.Bytes.Skip(25).ToArray()));
            Assert.DoesNotContain("Jebediah", text);
            Assert.DoesNotContain("secret", text);
            ConfigNode shared = Load(job.Bytes);
            Assert.Equal("VESSEL", shared.name);
            Assert.Null(shared.GetValue("name"));
            Assert.Equal(craft.GetValue("root"), shared.GetValue("root"));
            Assert.Equal(craft.GetNodes("PART").Length, shared.GetNodes("PART").Length);
            ConfigNode sharedPart = shared.GetNodes("PART")[0];
            foreach (string key in new[] { "name", "persistentId", "parent", "position", "rotation" })
                Assert.Equal(part.GetValue(key), sharedPart.GetValue(key));
            // The n-th module of the snapshot is the n-th of the prefab, so each keeps its place.
            Assert.Equal(part.GetNodes("MODULE").Select(m => m.GetValue("name")),
                sharedPart.GetNodes("MODULE").Select(m => m.GetValue("name")));
            ConfigNode lamp = sharedPart.GetNodes("MODULE").Last(m => m.GetValue("name") == "ModuleLight");
            Assert.Equal("True 0.5", lamp.GetValue("isOn") + " " + lamp.GetValue("lightR"));
        }

        /// <summary>A kerbal's packs are drawn by the parts he carries; what a craft carries is its own business.</summary>
        [Fact]
        public void AKerbalsPacksComeOut_AndACraftsCargoDoesNot()
        {
            const string inventory = "MODULE\n{\nname = ModuleInventoryPart\nSTOREDPARTS\n{\nSTOREDPART\n{\nslotIndex = 0\n"
                + "partName = evaJetpack\nquantity = 1\nPART\n{\nname = evaJetpack\ncrew = secret\n}\n}\n"
                + "STOREDPART\n{\npartName = evaChute\n}\n}\n}\n}\n";
            string reason;
            string shared = Project(Snapshot("PART\n{\nname = kerbalEVA\ncrew = secret\n" + inventory
                + "PART\n{\nname = cargoContainer\n" + inventory), out reason);
            Assert.Null(reason);
            Assert.DoesNotContain("secret", shared);
            ConfigNode[] parts = Craft(shared).GetNodes("PART");
            Assert.Equal(new[] { "evaJetpack", "evaChute" }, GhostVisualBuilder.ReadEvaStoredPartNames(parts[0]));
            Assert.Empty(GhostVisualBuilder.ReadEvaStoredPartNames(parts[1]));
        }

        /// <summary>An Infernal Robotics joint and a resized part of it stand for a rival as at home.</summary>
        [Fact]
        public void AnInfernalRoboticsJoint_ReadsTheSame()
        {
            string reason;
            string shared = Project(Snapshot("PART\n{\nname = IR.Rotatron\nMODULE\n{\nname = ModuleIRServo_v3\nswap = True\n"
                + "commandedPosition = 12.5\ncorrection_0 = 3\ncorrection_1 = -4\nservoName = secret\n}\n"
                + "MODULE\n{\nname = ModuleIRVariant\ncurrentFactor = 1.5\n}\n}\n"), out reason);
            Assert.Null(reason);
            Assert.DoesNotContain("secret", shared);
            ConfigNode part = Craft(shared).GetNodes("PART")[0];
            InfernalRoboticsServoState joint;
            Assert.True(InfernalRoboticsServo.TryReadSaved(part.GetNodes("MODULE")[0], out joint));
            Assert.Equal(-19.5f, joint.JointValue);
            Assert.Equal(1.5f, GhostPartScale.Resolve(part).Factor);
        }

        /// <summary>The choices the part packs save stand for a rival as at home: a look's choice left out
        /// would show the config's own.</summary>
        [Fact]
        public void ThePartPacksChoices_ReadTheSame()
        {
            string reason;
            string shared = Project(Snapshot("PART\n{\nname = pack\n"
                + "MODULE\n{\nname = FSmeshSwitch\nselectedObject = 2\nother = secret\n}\n"
                + "MODULE\n{\nname = InterstellarTextureSwitch2\nselectedTexture = 1\n}\n"
                + "MODULE\n{\nname = ModuleBdbSymmetricalPart\nisSideA = False\n}\n"
                + "MODULE\n{\nname = " + GhostMeshSwitches.TundraSoot + "\nselectedIndex = 3\ntoggleSoot = True\nFlag1Active = True\n"
                + "Flag1TexturePath = Tundra/logo\nFlagNote = secret\n}\n"
                + "MODULE\n{\nname = ModuleSimpleAdjustableFairing\ndeployed = True\nnumSegments = 4\n}\n"
                + "MODULE\n{\nname = FSpropellerTweak\nbladeNumber = 5\nbladeLengthSlider = 1.5\nengineLengthSlider = 0.5\n}\n"
                + "MODULE\n{\nname = " + KspWheelModule.SidedModelModuleName + "\n" + ProceduralPartShape.MirroredKey + " = True\n}\n"
                + "MODULE\n{\nname = ModuleKPBSModelSwitch\nnumModel = 2\n}\n"
                + "MODULE\n{\nname = ModuleKPBSMeshToggle\ntransformsVisible = False\n}\n"
                + "MODULE\n{\nname = FSanimateManually\ninvertMotion = True\n}\n"
                + "MODULE\n{\nname = FSengine\nEngineIgnited = True\nflameout = True\n}\n"
                + "MODULE\n{\nname = ModuleBdbJettison\nisJettisoned = True\nparsekPanelKept = True\n}\n}\n"), out reason);
            Assert.Null(reason);
            Assert.DoesNotContain("secret", shared);
            foreach (string kept in new[]
            {
                "selectedObject = 2", "selectedTexture = 1", "isSideA = False", "selectedIndex = 3", "toggleSoot = True",
                "Flag1Active = True", "Flag1TexturePath = Tundra/logo", "deployed = True", "numSegments = 4",
                "bladeNumber = 5", "bladeLengthSlider = 1.5", "engineLengthSlider = 0.5", "invertMotion = True",
                "numModel = 2", "transformsVisible = False",
                "EngineIgnited = True", "flameout = True", "isJettisoned = True", "parsekPanelKept = True",
                "isClone = True",
            })
                Assert.Contains("\t" + kept + "\n", shared);
        }

        /// <summary>A part painted in the editor or in flight has its paint for a rival too, and nothing else of the
        /// paint module: Textures Unlimited and Technicolor.</summary>
        [Fact]
        public void APaintedPart_KeepsItsPaint()
        {
            string reason;
            string own = Snapshot("PART\n{\nname = tank\n"
                + "MODULE\n{\nname = KSPTextureSwitch\ncurrentTextureSet = Metal\npersistentData = 1,0,0,0.5,0,1;0,1,0,0.5,0,1\nnote = secret\n}\n"
                + "MODULE\n{\nname = TUPartVariant\nvariantName = Dark\npersistentData = 0,0,1,0.5,0,1\nnote = secret\n}\n"
                + "MODULE\n{\nname = " + TechnicolorPaint.ModuleName + "\nnote = secret\n" + TechnicolorPaint.SavedZoneNode
                + "\n{\nName = main\nPrimarySwatch = red\nSecondarySwatch = blue\nnote = secret\n}\n}\n}");
            string shared = Project(own, out reason);
            Assert.Null(reason);
            Assert.DoesNotContain("secret", shared);
            ConfigNode part = Craft(shared).GetNodes("PART")[0];
            Assert.Equal(PartPaint.TextOf(Craft(own).GetNodes("PART")[0]), PartPaint.TextOf(part));
            Assert.Contains("Metal", PartPaint.TextOf(part));
            ConfigNode zone = TechnicolorPaint.SavedZone(part.GetNodes("MODULE")[2], "main");
            Assert.Equal("red blue", zone.GetValue(TechnicolorPaint.PrimaryKey) + " " + zone.GetValue(TechnicolorPaint.SecondaryKey));
            Assert.DoesNotContain("persistentData", Project(own.Replace("name = KSPTextureSwitch", "name = ModuleOther")
                .Replace("name = TUPartVariant", "name = ModuleOther"), out reason));
        }

        /// <summary>
        /// What the list lets through of the modules in the committed saves. A line that changes is a
        /// decision: the value is needed for the look and tells a rival nothing the player keeps.
        /// </summary>
        private const string KeptInFixtures =
            "FXModuleAnimateRCS animStates\nFXModuleAnimateThrottle animState\nFXModuleThrottleEffects state\n"
            + "FlagDecal flagDisplayed isMirrored\nKerbalEVA lampOn state thrustPercentage\nLaunchClamp height\nModuleAblator nominalAmountRecip\n"
            + "ModuleAeroSurface aeroDeployAngle deploy deployAngle ignorePitch ignoreRoll ignoreYaw\nModuleAnchoredDecoupler isDecoupled\n"
            + "ModuleAnimateGeneric animSwitch animTime deployPercent\nModuleAnimationGroup isDeployed\nModuleColorChanger animState\n"
            + "ModuleControlSurface deploy deployAngle ignorePitch ignoreRoll ignoreYaw\nModuleDecouple isDecoupled\nModuleDeployableAntenna deployState\n"
            + "ModuleDeployableSolarPanel deployState\nModuleDockingNode inverted state targetAngle\nModuleDynamicNodes NodeSetIdx\n"
            + "ModuleEngines independentThrottle thrustPercentage\nModuleEnginesFX independentThrottle thrustPercentage\n"
            + "ModuleEvaChute animTime persistentState\nModuleJettison activejettisonName isJettisoned shroudHideOverride\n"
            + "ModuleLight blinkRate isBlinking isOn lightB lightG lightR movementTransformName pitchAngle rotationAngle\n"
            + "ModuleParachute animTime persistentState\nModulePartVariants selectedVariant\nModuleProceduralFairing fsm nArcs\n"
            + "ModuleRCSFX thrustPercentage\nModuleReactionWheel stateString\nModuleRestockLaunchClamp height\nModuleStructuralNode spawnState visibilityState\n"
            + "ModuleStructuralNodeToggle showMesh\nModuleWheelDamage isDamaged\nModuleWheelDeployment stateString\n"
            + "RetractableLadder StateName";

        /// <summary>Keys the ghost's sources name although the look does not need them from a snapshot.</summary>
        private static readonly Dictionary<string, string> NamedButCut = new Dictionary<string, string>
        {
            { "MODULE/EngineIgnited", "a B9 intake's first pose; a rival's opens with the engine's first event" },
            { "MODULE/intakeEnabled", "a B9 intake the player closed by hand; a rival's is drawn open" },
            { "MODULE/position", "a landing leg's own; the literal is the part's place" },
            { "PART/crew", "a kerbal's name; the relay of an own ghost counts its pilots, a rival's has no relay" },
            { "PART/state", "the literal is a module's key" },
            { "MODULE/deployAltitude", "the recorder's, for a chute it watches" },
            { "MODULE/dockUId", "the ship's own number of the part a port is docked to; without it the port's parent is taken" },
            { "MODULE/isEnabled", "read of a procedural part's shapes, which share it" },
            { "MODULE/launchUT", "a solar panel's own; the literal is the launch of an own ship that goes over to a new path" },
        };

        private static string TextOf(string path)
        {
            byte[] text;
            SnapshotSidecarProbe probe;
            Assert.True(SnapshotSidecarCodec.TryReadVerifiedPayload(path, out text, out probe), path + ": " + probe.FailureReason);
            return Encoding.UTF8.GetString(text);
        }

        /// <summary>The snapshot's lines by the node they stand in, the vessel's own being "".</summary>
        private static void Walk(string text, Action<string, string, string> value)
        {
            var path = new List<string>();
            string name = null;
            foreach (string raw in text.Split('\n'))
            {
                string line = raw.Trim();
                int equals = line.IndexOf('=');
                if (line == "{")
                    path.Add(name);
                else if (line == "}")
                    path.RemoveAt(path.Count - 1);
                else if (equals < 0)
                    name = line;
                else
                    value(string.Join("/", path.Skip(2)), line.Substring(0, equals).Trim(), line.Substring(equals + 1).Trim());
            }
        }

        [Fact]
        public void EveryModuleKeyOfTheFixtures_IsKeptOrCutOnPurpose()
        {
            var literals = new HashSet<string>(StringComparer.Ordinal);
            string source = Path.Combine(FixtureCorpus.RepoRoot(), "Source", "Parsek");
            foreach (string file in Directory.GetFiles(Path.Combine(source, "Ghost"), "*.cs")
                .Concat(Directory.GetFiles(Path.Combine(source, "Recording"), "PartStateSeeder*.cs"))
                .Concat(Directory.GetFiles(Path.Combine(source, "Recording"), "ParachuteProto*.cs")))
                foreach (Match read in Regex.Matches(SourceTextCache.ReadAllText(file), "(?:Value|Values|Or|Bool|Float|Int|Node|Nodes)\\([^;\"]*\"(\\w+)\""))
                    literals.Add(read.Groups[1].Value);
            Assert.Contains("persistentState", literals);

            var kept = new SortedDictionary<string, SortedSet<string>>(StringComparer.Ordinal);
            var cutButNamed = new SortedSet<string>(StringComparer.Ordinal);
            // The smallest saves hold no module the others lack; one file of each content is enough.
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (PublicPayloadFixtures.Flight flight in PublicPayloadFixtures.Snapshots())
            {
                if (!seen.Add(flight.Hash))
                    continue;
                string text = TextOf(flight.Path);
                string reason;
                string shared = Project(text, out reason);
                Assert.True(reason == null, flight + ": " + reason);
                var inShared = new HashSet<string>(StringComparer.Ordinal);
                string module = null;
                Walk(shared, (node, key, value) =>
                {
                    if (node == "PART/MODULE" && key == "name")
                        module = value;
                    inShared.Add(node == "PART/MODULE" ? module + "/" + key : node + "/" + key);
                    if (node != "PART/MODULE" || key == "name")
                        return;
                    if (!kept.ContainsKey(module))
                        kept.Add(module, new SortedSet<string>(StringComparer.Ordinal));
                    kept[module].Add(key);
                });
                Walk(text, (node, key, value) =>
                {
                    if (node == "PART/MODULE" && key == "name")
                        module = value;
                    if (node != "" && node != "PART" && node != "PART/MODULE" || !literals.Contains(key)
                        || inShared.Contains(node == "PART/MODULE" ? module + "/" + key : node + "/" + key))
                        return;
                    if (node != "")
                        cutButNamed.Add(node.Substring(node.LastIndexOf('/') + 1) + "/" + key);
                });
            }
            Assert.Equal(KeptInFixtures, string.Join("\n", kept.Select(m => m.Key + " " + string.Join(" ", m.Value))));
            Assert.Equal(string.Join(" ", NamedButCut.Keys.OrderBy(k => k, StringComparer.Ordinal)), string.Join(" ", cutButNamed));
        }

        /// <summary>Files of the ghost's sources that read other things than a craft: Waterfall's templates,
        /// the replay state kept in the save, a mod's own object, the marks of an own recording, a part's config,
        /// the ways over of the own ships in the save.</summary>
        private static readonly string[] NoCraftRead =
            { "Waterfall", "RemovedReplayFlags", "PlaybackScopeTracker", "GhostRenderTrace", "GhostMapVessels", "VesselGhoster",
                "GhostTileMod", "GhostMarkState", "KasLinkConfig", "GhostSmokeScreenPlume",
                "BesideStationPaths" };

        // How the ghost's sources call what they read a saved craft from. The second row are names that also
        // stand for a part's config, so what is read from the config through them is listed below.
        private const string CraftVariables = @"(?:\w*[sS]nap\w*|saved\w*|partNode|partNodes|partData|stored|moduleValues|canopy|canopies|inventory|resource\w*"
            + "|module|modules|moduleNode|moduleNodes|node|nodes|engineModuleNode|fairingModule|variantModule|n|m)";

        /// <summary>
        /// Read from a part's config, or not for the ghost's look. A new name goes here only when no saved craft
        /// has it; else it goes into <see cref="PublicGhostProjection"/>'s list, or a rival's craft shows the
        /// part's first look where the owner chose another. The one exception is <c>crew</c>, a kerbal's name: a
        /// rival kerbal's chute pack shows as if the kerbal may use it. <c>isEnabled</c> is read of a procedural
        /// part's modules alone, which share it (<see cref="AProceduralPart_KeepsItsShape"/>). Two more are cut on
        /// purpose: <c>EngineIgnited</c> (<see cref="NamedButCut"/>), and <c>ScienceData</c>, which would tell what
        /// science a rival has aboard, for one lamp. <c>dockUId</c> names a part by the flight's own number: without
        /// it the ghost turns a docking port against its parent, which is the part it is docked to but for a craft
        /// whose root was changed after it was docked; there the turn is not seen. <c>useCustomFlag</c> is shared as
        /// a decal's yes/no value (<see cref="ATiledShieldAndADecal_KeepTheirLook"/>).
        /// </summary>
        private static readonly string[] NotOfASavedCraft = (
            "BaseTransformName CANOPY_MODEL CANOPY_TEXTURE CAP CASE_TEXTURE CModuleLinkedMesh COLOR COLORANIMATORFX CONE "
            + "CONSTRAINFX CONSTRAINLOOKFX CONSTRAINT CZ10BLaunchErector DATA DangerousFuel DefaultPrimarySwatchName "
            + "DefaultSecondarySwatchName EngineIgnited ExtenderMax ExtenderMin ExtenderTransformName FLOAT FeetPointOutwards "
            + "FootTransformName ID IDENTIFIER InnerNode LensTransform LightOffset LightRotation MetalBlend Metalness "
            + "MovePulseVFX PARAMETERS PLUMEFX PULSEFX PulseAnimation PulseDuration PulseInterval PulseSpeed PulseVFXDistance "
            + "PulseVFXTransformName ResourceName SUBTYPE SafeFuel ScalarModuleID ScienceData SmoothBlend Smoothness SpotAngle "
            + "TEXTURE TRANSFORM WALL WALL_BASE WHEEL activeColor allowFlip allowInvert alphaCurve alphaOnly anchorTransform animRate "
            + "animationExponent animationLayer animationName animationSpeed animatorIDs axis baseHeight baseModuleIndex baseTransform "
            + "blueColor blueCurve blurredRotorName blurredRotorRPM bodyLocation bottomCapHeight bottomTransform brakeDeployInvert "
            + "cableCenterDrop colorOff colorOn colorPanelName colorScale controllerName count crew criticalColor "
            + "criticalThreshold crossfeedOffSource crossfeedOnSource ctrlSurfaceRange dataColor deployAltitude deployEnd "
            + "deployStart deploymentAlt diameter disabledColor displaceVelocity displayName dockUId duplicatedBlades emission "
            + "emissiveColorAnimatorID emissiveName emptyColor enableEmissiveLight enabled enabledColor energy engineID "
            + "engineerColor evaChuteModel evenDiameterGrowth excludedRenderer experimentID fixedMesh fuelModuleID greenColor greenCurve "
            + "guideDropDistance heightSegmentLength hideStockPacksWhenWorn hideTransformsWhenWorn highColor "
            + "highThreshold hookRetractionDegrees idleState idleThreshold "
            + "inactiveColor includedRenderer includedTransformList indexInDuplicates intakeClosedState intensity "
            + "invertAnimation isEnabled isLocal layer lightBlue lightDuration lightGreen lightIntensityCurve "
            + "lightMatPropertyName lightMeshRendererName lightMultiplier lightRange lightRed lightTransforms localScale "
            + "lowColor lowThreshold lowValueColor machCurve machCurvePrimary machCurveSecondary mainAxis mainBodyHeight "
            + "mainStrutRetractedAngle maskTransform matchPosition matchRotation materialsNames maxExtension maxHeightSegments "
            + "maxPulseTime maxRotationSpeed maxSegments maxSpeed maxSteeringAngle maximumRatio mediumColor meshTransform minPulseTime "
            + "minRotationSpeed minThrustRotorBlur minimumAperture mirrorBladesName modelHeightSegments moduleActive "
            + "moduleIndex mover moversName movingMesh normalColor numSlices offColor onColor originFraction otherColor "
            + "particleLife pilotColor pilotOnlyColor positionOffset primaryModeRange problemColor propellerName redColor redCurve renderType "
            + "resourceName responseSpeed retractedPosition rootNames rootOffset rotationOffset rotatorsName "
            + "rotorDiscFadeInStart rotorDiscName rotorDiscSpeed rotorRPM rotorRotationAxis rotorTransformName "
            + "runningEffectName sasOnlyColor scale scaleOffset scientistColor secAxis secStrutRetractedAngle secondaryWheels "
            + "segmentLength sequenceID sequential shaderProperty shockAnimationName shutdownState sideMode sit smrIndex "
            + "snapshot speed speedChangeRate standardBladesName steeringName stretchAxis stretchTextures suspensionName "
            + "suspensionOffset suspensionTravel swatchPrimary swatchSecondary target targetName targetObject templateName "
            + "templateTransform textureSets textureURL throttleCurvePrimary throttleCurveSecondary timeIntensityCurve "
            + "toggleInFlight toggleName top topTransform touristColor trackDir trackLength transform transformIndex "
            + "transformName transformNames types useCustomFlag useDeployModule useMaterialsList useRate useRotorDiscSwap "
            + "wasteModuleID waterfallControllerName waterfallModuleID wheelBogeyRetractedAngle wheelColliderName wheelIndex "
            + "wheelMeshName wheelRadius wrap").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);

        /// <summary>
        /// The fixtures hold no part pack, so <see cref="EveryModuleKeyOfTheFixtures_IsKeptOrCutOnPurpose"/>
        /// cannot see a key that only a pack saves. This one reads the sources: every name asked of a node that
        /// can be a saved craft's is shared or listed above. It does not see a name kept in an array or a table row
        /// (<see cref="TheFieldsOfAModModule_ComeFromItsTable"/> has the mod modules' table).
        /// </summary>
        [Fact]
        public void EveryNameTheGhostReadsFromACraft_IsSharedOrListed()
        {
            string source = Path.Combine(FixtureCorpus.RepoRoot(), "Source", "Parsek");
            string Code(string file) => Regex.Replace(SourceTextCache.ReadAllText(file), "//[^\n]*", "");
            string[] recording = Directory.GetFiles(Path.Combine(source, "Recording"), "*.cs");
            string[] ghost = Directory.GetFiles(Path.Combine(source, "Ghost"), "*.cs");
            var constants = ghost.Concat(recording)
                .SelectMany(f => Regex.Matches(Code(f), "const string (\\w+)\\s*=\\s*\"(\\w+)\"").Cast<Match>())
                .ToLookup(m => m.Groups[1].Value, m => m.Groups[2].Value);

            const string name = "(?:\"(?<key>\\w+)\"|(?:\\w+\\.)*(?<constant>[A-Z]\\w*(?:Key|Name|Field)))";
            string variable = "(?<![\\w.])" + CraftVariables + "(?:\\[\\w+\\])?";
            var reads = new[]
            {
                // saved?.GetValue("key")
                new Regex(variable + "\\??\\s*\\.\\s*(?:GetValues?|HasValue|GetNodes?|HasNode)\\(\\s*" + name),
                // ReadFloat(saved, "key"), Number(config, saved, "key"), ReadPersistedBool(saved, config, "key") and
                // ReadIndex("key", config, saved), but not FindModuleNode(partNode, "ModuleX")
                new Regex("\\b(?!Add|Set|\\w*Log|\\w*Module)[A-Z]\\w*\\(\\s*(?:\\w+\\s*,\\s*)?" + variable + "(?:\\s*,\\s*\\w+)*\\s*,\\s*" + name + "\\s*[,)]"),
                new Regex("\\b(?!Add|Set|\\w*Log|\\w*Module)[A-Z]\\w*\\(\\s*" + name + "(?:\\s*,\\s*\\w+)*\\s*,\\s*" + variable + "\\s*[,)]"),
            };
            var asked = new SortedSet<string>(StringComparer.Ordinal);
            foreach (string file in ghost.Where(f => !NoCraftRead.Any(n => Path.GetFileName(f).StartsWith(n, StringComparison.Ordinal)))
                .Concat(recording.Where(f => Regex.IsMatch(Path.GetFileName(f), "^(PartStateSeeder|ParachuteProto|InfernalRobotics)"))))
                foreach (Match read in reads.SelectMany(r => r.Matches(Code(file)).Cast<Match>()))
                    asked.UnionWith(read.Groups["key"].Success ? new[] { read.Groups["key"].Value } : constants[read.Groups["constant"].Value]);
            Assert.Contains("selectedObject", asked);

            var shared = new HashSet<string>(StringComparer.Ordinal);
            void Collect(PublicGhostProjection.PublicKeys keys)
            {
                shared.UnionWith(keys.Values);
                foreach (KeyValuePair<string, PublicGhostProjection.PublicKeys> node in keys.Nodes)
                {
                    shared.Add(node.Key);
                    Collect(node.Value);
                }
            }
            Collect(PublicGhostProjection.Vessel);
            shared.UnionWith(PartPaint.Rows.SelectMany(row => PublicGhostProjection.FieldsOf(row.Module)));
            shared.UnionWith(PublicGhostProjection.FieldsOf(SupercavityModule.DrawerModuleName));
            asked.ExceptWith(shared);
            string undecided = string.Join(" ", asked.Except(NotOfASavedCraft));
            Assert.True(undecided == "", "Read by the ghost, neither shared nor listed: " + undecided);
            string gone = string.Join(" ", NotOfASavedCraft.Except(asked));
            Assert.True(gone == "", "Listed and no longer read, or shared now: " + gone);
        }

        /// <summary>The readers of the ghost's first state see the same craft in both.</summary>
        [Fact]
        public void TheSnapshotReaders_ReadTheSame()
        {
            int parts = 0, stated = 0;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (PublicPayloadFixtures.Flight flight in PublicPayloadFixtures.Ghosts()
                .GroupBy(f => f.Save).Select(g => g.OrderByDescending(f => new FileInfo(f.Path).Length).First()))
            {
                if (!seen.Add(flight.Hash))
                    continue;
                ConfigNode own = Load(File.ReadAllBytes(flight.Path)), shared = Load(PublicPayloadFixtures.Ghost(flight).Bytes);
                Assert.Equal(GhostVisualBuilder.ReadSnapshotMainThrottle(own), GhostVisualBuilder.ReadSnapshotMainThrottle(shared));
                Assert.Equal(GhostVisualBuilder.ReadSnapshotUT(own), GhostVisualBuilder.ReadSnapshotUT(shared));
                ConfigNode[] ownParts = own.GetNodes("PART"), sharedParts = shared.GetNodes("PART");
                Assert.Equal(ownParts.Length, sharedParts.Length);
                for (int i = 0; i < ownParts.Length; i++, parts++)
                {
                    bool fromModule;
                    Assert.Equal(GhostVisualBuilder.ResolveVariantNameFromSnapshot(ownParts[i], out fromModule),
                        GhostVisualBuilder.ResolveVariantNameFromSnapshot(sharedParts[i], out fromModule));
                    string state = Said(GhostVisualBuilder.TryParseSnapshotPartBaseline(ownParts[i], null));
                    Assert.Equal(state, Said(GhostVisualBuilder.TryParseSnapshotPartBaseline(sharedParts[i], null)));
                    if (state != "")
                        stated++;
                }
            }
            Assert.True(parts > 500 && stated > 100, parts + " parts, " + stated + " with a state");
        }

        private static string Said(object baseline)
        {
            return baseline == null ? "" : string.Join(" ", baseline.GetType().GetFields().Select(f =>
            {
                object value = f.GetValue(baseline);
                var many = value as System.Collections.IEnumerable;
                return f.Name + "=" + (many == null || value is string ? value : string.Join(",", many.Cast<object>()));
            }));
        }

        // ------------------------------------------------------------------ the same bytes everywhere

        [Fact]
        public void AGhostThatIsTheCraft_AndOneWithItsOwnFile_AreTheSameFile()
        {
            ConfigNode craft = VesselSnapshotBuilder.ProbeShip("Probe", 7).Build();
            PublicGhostJob alias = Job("a", true, craft), own = Job("a", false, craft), renamed = null;
            craft.SetValue("name", "Another name");
            StandingDigestTests.UnderOddCulture(() => renamed = Job("a", false, craft));
            Assert.NotEqual(own.SourceHash, renamed.SourceHash);
            Assert.Equal(alias.Bytes, own.Bytes);
            // A new name for the craft is no new look.
            Assert.Equal(alias.Name, renamed.Name);
            Assert.Equal(RaceHash.Name64(alias.Bytes), alias.Name);
            Assert.Equal("_ghost.craft", alias.Suffix);
        }

        [Fact]
        public void TheLineEnds_AndTheSizeOfTheSteps_DoNotShow()
        {
            string text = Snapshot("type = Ship\nCoM = 0,1.5,0\nCTRLSTATE\n{\nmainThrottle = 1\npitch = 0\n}\n" + Part);
            string reason;
            string shared = Project(text, out reason);
            Assert.Equal("SNAPSHOT_SIDECAR\n{\n\tVESSEL\n\t{\n\t\ttype = Ship\n\t\tCoM = 0,1.5,0\n\t\tCTRLSTATE\n\t\t{\n"
                + "\t\t\tmainThrottle = 1\n\t\t}\n\t\tPART\n\t\t{\n\t\t\tname = mk1pod\n\t\t}\n\t}\n}\n", shared);
            Assert.Equal(shared, Project(text.Replace("\n", "\r\n\t"), out reason));
            Assert.Equal(shared, Project(text, out reason, 1));
        }

        // ------------------------------------------------------------------ what is not shared, and what a value may hold

        [Theory]
        [InlineData("", "ghost-unreadable")]
        [InlineData("SNAPSHOT_SIDECAR\n{\nVESSEL\n{\n" + Part, "ghost-unreadable")]
        [InlineData("SNAPSHOT_SIDECAR\n{\nVESSEL\n{\n" + Part + "\n}\n}\n}\n", "ghost-unreadable")]
        [InlineData("SNAPSHOT_SIDECAR\n{\nVESSEL\n{\n{\n}\n" + Part + "\n}\n}\n", "ghost-unreadable")]
        [InlineData("SNAPSHOT_SIDECAR\n{\nVESSEL\n{\ntype = Ship\n}\n}\n", "ghost-no-parts")]
        [InlineData("SNAPSHOT_SIDECAR\n{\nVESSEL\n{\nCoM = 0,NaN,0\n" + Part + "\n}\n}\n", "ghost-bad-number")]
        [InlineData("SNAPSHOT_SIDECAR\n{\nVESSEL\n{\nPART\n{\nname = a\nposition = 0,1e400,0\n}\n}\n}\n", "ghost-bad-number")]
        public void ASnapshotThatCannotBeShared_SaysWhy(string text, string expected)
        {
            string reason;
            Assert.Null(Project(text, out reason));
            Assert.Equal(expected, reason);
        }

        [Fact]
        public void AValueTheReaderWouldMisread_IsLeftOut()
        {
            // The braces are text here, as the writer put them; stock's reader ends the value at one.
            string reason;
            string shared = Project(Snapshot("note = a { b\ntype = Sh{ip\n" + Part.Replace("mk1pod",
                "mk1pod\nflag = a//b\nnote = }\nMODULE\n{\nname = ModuleLight\nlightR = NaN\nlightG = 1\n}")), out reason);
            Assert.Null(reason);
            Assert.Equal("SNAPSHOT_SIDECAR|VESSEL|PART|name = mk1pod|MODULE|name = ModuleLight|lightG = 1",
                string.Join("|", shared.Split('\n').Select(l => l.Trim()).Where(l => l != "" && l != "{" && l != "}")));
        }

        [Fact]
        public void ANameThatReadsLikeANumber_IsAName_AndABadShapeFallsBack()
        {
            string reason;
            string shared = Project(Snapshot("lastUT = NaN\n" + Part.Replace("mk1pod",
                "1e400\nPARTDATA\n{\npos = 0,NaN,0\n}\nMODULE\n{\nname = Infinity\n}")), out reason);
            Assert.Null(reason);
            Assert.Equal("SNAPSHOT_SIDECAR|VESSEL|PART|name = 1e400|PARTDATA|MODULE|name = Infinity",
                string.Join("|", shared.Split('\n').Select(l => l.Trim()).Where(l => l != "" && l != "{" && l != "}")));
        }

        [Fact]
        public void TheFieldsOfAModModule_ComeFromItsTable()
        {
            string reason;
            Func<string, string> module = name => Project(Snapshot(Part.Replace("mk1pod",
                "a\nMODULE\n{\nname = " + name + "\nDeployed = True\nRotating = False\nother = 1\n}")), out reason);
            string shared = module(ModPartModuleTable.CentrifugeModuleName);
            Assert.Contains("Deployed = True", shared);
            Assert.Contains("Rotating = False", shared);
            Assert.DoesNotContain("other", shared);
            Assert.DoesNotContain("Deployed", module("ModuleScienceExperiment"));
            // Where a Firespitter wing's flaps and slats stand, and which side it is on.
            string wing = Project(Snapshot(Part.Replace("mk1pod", "a\nMODULE\n{\nname = "
                + ModPartModuleTable.FirespitterWingModuleName + "\nflapTarget = 15\nleadingEdgeExtended = True"
                + "\nwingIsPointingLeft = True\npositionOnVesselSet = True\nflapSpeed = 1\n}")), out reason);
            foreach (string kept in new[] { "flapTarget = 15", "leadingEdgeExtended = True", "wingIsPointingLeft = True",
                "positionOnVesselSet = True" })
                Assert.Contains(kept, wing);
            Assert.Contains("flapSpeed = 1", wing);
            // A lab's arm and a docking ring stand by what they save beside their target.
            foreach (ModPartModuleRow row in ModPartModuleTable.RowsOf(ModPartModuleTable.MepLabModuleName))
                Assert.True(row.SavedStateKey == null
                    || PublicGhostProjection.FieldsOf(ModPartModuleTable.MepLabModuleName).Contains(row.SavedStateKey), row.SavedStateKey);
            // Every name the ghost's readers of a saved pose take from the table is in the list.
            string poses = SourceTextCache.ReadAllText(Path.Combine(FixtureCorpus.RepoRoot(), "Source", "Parsek", "Recording", "ModPartPoses.cs"))
                + SourceTextCache.ReadAllText(Path.Combine(FixtureCorpus.RepoRoot(), "Source", "Parsek", "Ghost", "GhostVisualBuilder.ModPartPoses.cs"));
            string list = SourceTextCache.ReadAllText(Path.Combine(FixtureCorpus.RepoRoot(), "Source", "Parsek", "RaceExport", "PublicGhostProjection.cs"));
            string[] read = Regex.Matches(poses, "(?:GetValue\\(|TryReadSaved\\(saved, module, )pose\\.(\\w+)").Cast<Match>()
                .Select(m => m.Groups[1].Value).Distinct().ToArray();
            Assert.Contains("standField", read);
            foreach (string field in read)
                Assert.True(list.Contains("pose." + field), field);
        }

        /// <summary>
        /// Procedural Parts 2.8.0, Procedural Fairings 6.8.1, B9-PWings-Modified 0.46.1 and Decoupler Shroud 0.9.2: the shape key the
        /// ghost builder makes of the shared craft is the owner's own, and no other text of the modules is in it.
        /// </summary>
        [Theory]
        [InlineData((int)ProceduralPartKind.ProceduralPart, "ProceduralPart",
            "shapeName = Bezier Cone;textureSet = Saturn;forceLegacyTextures = False;costPerkL = 1.5E+01")]
        [InlineData((int)ProceduralPartKind.ProceduralPart, "ProceduralShapeBezierCone",
            "isEnabled = True;topDiameter = 1.25;length = 3.5;selectedShape = Custom;shapePoints = 0.3,0.3,0.7,-0.7")]
        [InlineData((int)ProceduralPartKind.ProceduralPart, "ProceduralSRB", "selectedBellName = Vacuum;thrust = 250;thrustDeflection = -5")]
        [InlineData((int)ProceduralPartKind.ProceduralPart, "ProceduralHeatshield", "fairingTextureSet = Original")]
        [InlineData((int)ProceduralPartKind.FairingBase, "ProceduralFairingBase", "mode = Adapter;baseSize = 2.5;topSize = 1.25;height = 4")]
        [InlineData((int)ProceduralPartKind.FairingSide, "ProceduralFairingSide",
            "maxRad = 1.7;cylEnd = 4;noseHeightRatio = 2;inlineHeight = 0;meshPos = 0,1,0;meshRot = 0,0,0,1;usePreset = True;shapePreset = Conic")]
        [InlineData((int)ProceduralPartKind.Wing, "WingProcedural", "sharedBaseLength = 4;sharedColorEdgeHue = 0.2;mirrorTexturing = True")]
        [InlineData((int)ProceduralPartKind.DecouplerShroud, ProceduralPartShape.ShroudModuleName,
            "nSides = 24;shroudEnabled = True;topWidth = 1.25;botWidth = 2.5;thickness = 0.1;height = 2;vertOffset = -0.1;"
            + "textureName = LogoHawk7;turdRecolor = False;shroudFlagURL = Squad/Flags/default;segments = 3;collPerSegment = 4;"
            + "jettisoned = False;invisibleShroud = False")]
        [InlineData((int)ProceduralPartKind.DecouplerShroud, ProceduralPartShape.DecouplerSizeModuleName, "diameter = 3.75")]
        [InlineData((int)ProceduralPartKind.BoatHull, ProceduralPartShape.HullModuleName,
            "hullLength = 10;beam = 4;hullDepth = 2;bowRake = 1;sideFlare = 45;roundedBow = True;railingHeight = 0.3")]
        public void AProceduralPart_KeepsItsShape(int kind, string module, string fields)
        {
            string main = ((ProceduralPartKind)kind) == ProceduralPartKind.ProceduralPart && module != "ProceduralPart"
                ? "MODULE\n{\nname = ProceduralPart\nshapeName = Bezier Cone\n}\n" : "";
            string own = Snapshot("PART\n{\nname = tank\n" + main + "MODULE\n{\nname = " + module + "\n"
                + fields.Replace(";", "\n") + "\nEVENTS\n{\nactive = True\n}\n}\n}");
            string reason;
            string shared = Project(own.Replace("EVENTS", "note = my secret\nplayer1 = Bob 1\nEVENTS"), out reason);
            Assert.Null(reason);
            Assert.DoesNotContain("secret", shared);
            Assert.DoesNotContain("Bob", shared);
            string Key(string text) => ProceduralPartShape.ShapeKey((ProceduralPartKind)kind, "tank", Craft(text).GetNodes("PART")[0]);
            Assert.NotNull(Key(own));
            Assert.Equal(Key(own), Key(shared));
            Assert.True(RacePayloadLimits.IsProceduralShapeModule(module));
            Assert.DoesNotContain("selectedBellName", Project(own.Replace("name = " + module, "name = ModuleOther"), out reason));
        }

        /// <summary>Sunk Works Maritime's gas bubble: what its two modules save of its look.</summary>
        [Fact]
        public void ASupercavitatorsBubble_KeepsItsLook()
        {
            string reason;
            string shared = Project(Snapshot("PART\n{\nname = nose\nMODULE\n{\nname = " + ModPartModuleTable.SupercavitatorModuleName
                + "\nmaximumCavityRadius = 1.5\nnote = my secret\n}\nMODULE\n{\nname = " + SupercavityModule.DrawerModuleName
                + "\nshowFoamAnimation = False\ncavityOpacity = 0.3\nnote = my secret\n}\n}"), out reason);
            Assert.Null(reason);
            Assert.Equal(new[] { "1.5", "False 0.3" }, Craft(shared).GetNodes("PART")[0].GetNodes("MODULE")
                .Select(m => string.Join(" ", m.values.Cast<ConfigNode.Value>().Skip(1).Select(v => v.value))));
        }

        /// <summary>Procedural Tiled Heatshield and Conformal Decals: the mod itself draws the tiles or the picture
        /// from the shared values. The words of a text decal are the player's own and stay at home.</summary>
        [Theory]
        [InlineData(GhostTilePlan.ShieldModuleName,
            "pattern = Hex;hullForm = Exact;rccMode = On;textureName = AblatorDecals/Textures/a;tileSize = 0.1;seed = 734512;keepWindows = False")]
        [InlineData(GhostTilePlan.FinishModuleName, "finish = White")]
        [InlineData(GhostDecalPlan.DecalModuleName, "scale = 0.2;depth = 0.2;opacity = 1;cutoff = 0.5;projectMultiple = True")]
        [InlineData(GhostDecalPlan.FlagModuleName, "flagUrl = Squad/Flags/default;useCustomFlag = True")]
        [InlineData(GhostDecalPlan.TextModuleName, "fontName = Noto Sans;fillColor = #000000FF;outlineColor = #FFFFFFFF;fillEnabled = True")]
        public void ATiledShieldAndADecal_KeepTheirLook(string module, string fields)
        {
            string reason;
            string shared = Project(Snapshot("PART\n{\nname = plate\nMODULE\n{\nname = " + module + "\n"
                + fields.Replace(";", "\n") + "\nnote = my secret\ntext = 1234\nseats = 1e17\n}\n}"), out reason);
            Assert.Null(reason);
            ConfigNode kept = Craft(shared).GetNodes("PART")[0].GetNodes("MODULE")[0];
            Assert.Equal("name = " + module + ";" + fields,
                string.Join(";", kept.values.Cast<ConfigNode.Value>().Select(v => v.name + " = " + v.value)));
        }

        /// <summary>Starship Expansion: which engines and covers of a booster the player took off. The sets are
        /// found by their place, so an empty one stays.</summary>
        [Fact]
        public void TheEnginesOfABooster_AreKept_AndNothingElseInTheirPlace()
        {
            string Booster(string module) => Snapshot("PART\n{\nname = booster\nMODULE\n{\nname = " + module
                + "\nactiveEngineType = 2\nState\n{\nversion = 3\nKeys\n{\nkey = Covers\nkey = Outer\n}\nValues\n{\n"
                + "ValueType\n{\nnote = my secret\n}\nValueType\n{\nRB_0 = True\nEngine Numbers = False\nRB_1 = 7\n}\n}\n}\n}\n}");
            string reason;
            string shared = Project(Booster(GhostMeshSwitches.StarshipEngineSet), out reason);
            Assert.Null(reason);
            Assert.Equal("SNAPSHOT_SIDECAR|VESSEL|PART|name = booster|MODULE|name = " + GhostMeshSwitches.StarshipEngineSet
                + "|activeEngineType = 2|State|Keys|key = Covers|key = Outer|Values|ValueType|ValueType|RB_0 = True|Engine Numbers = False",
                string.Join("|", shared.Split('\n').Select(l => l.Trim()).Where(l => l != "" && l != "{" && l != "}")));
            Assert.DoesNotContain("State", Project(Booster("ModuleOther"), out reason));
        }

        [Fact]
        public void HowAPartWasSetUp_IsShared_ButNotWhomItIsDockedTo()
        {
            const string look = "lightRangeOverride = 40;spotAngleOverride = 25;spotLight = False;Color = 1,0,0;Range = 10;"
                + "Interval = 1.5;baseDiameter = 2.5;height = 3;maxScale = 4;ignoreRoll = True;lampOn = True";
            string reason;
            string shared = Project(Snapshot("PART\n{\nname = lamp\nuid = 77\nattm = 1\nMODULE\n{\nname = ModuleNavLight\n"
                + look.Replace(";", "\n") + "\ndockUId = 4242\n}\n}"), out reason);
            Assert.Null(reason);
            foreach (string kept in look.Split(';').Concat(new[] { "attm = 1" }))
                Assert.Contains(kept, shared);
            Assert.DoesNotContain("4242", shared);
            Assert.DoesNotContain("77", shared);
        }

        /// <summary>A rival's thrown shroud does not show, also in the moment when the decoupler has fired and the
        /// mod has not thrown it yet: what <c>ShowsShroud</c> reads of the part and its decoupler is shared.</summary>
        [Theory]
        [InlineData("False", "ModuleDecouple", "False", "top, 0", true)]
        [InlineData("False", "ModuleDecouple", "True", "top, 0", true)]
        [InlineData("False", "ModuleDecouple", "False", "top, -1", true)]
        [InlineData("False", "ModuleDecouple", "True", "top, -1", false)]
        [InlineData("False", "USDecouple", "True", "InnerNode, -1", false)]
        [InlineData("True", "ModuleDecouple", "True", "top, -1", false)]
        [InlineData("True", "ModuleDecouple", "False", "top, 0", false)]
        public void AThrownShroud_IsGoneFromTheSharedCraftToo(string jettisoned, string decoupler, string fired, string node, bool shown)
        {
            string own = Snapshot("PART\n{\nname = ring\nattN = bottom, 0\nattN = " + node + "\nMODULE\n{\nname = " + decoupler
                + "\nisDecoupled = " + fired + "\n}\nMODULE\n{\nname = " + ProceduralPartShape.ShroudModuleName
                + "\nshroudEnabled = True\nsegments = 2\njettisoned = " + jettisoned + "\ninvisibleShroud = False\n}\n}");
            string shared = Project(own, out string reason);
            Assert.Null(reason);
            Assert.Equal(shown, ProceduralPartShape.ShowsShroud(Craft(own).GetNodes("PART")[0]));
            Assert.Equal(shown, ProceduralPartShape.ShowsShroud(Craft(shared).GetNodes("PART")[0]));
        }

        /// <summary>The builder on the other PC makes what the numbers say, so one no part needs stays here.</summary>
        [Fact]
        public void ASizeNoPartHas_IsNotShared()
        {
            string reason;
            string shared = Project(Snapshot("PART\n{\nname = side\nMODULE\n{\nname = ProceduralFairingSide\nnumSegs = 10000000\n"
                + "noseConeSegments = 7\nmaxRad = 1e17\ncylEnd = 4\n}\n}"), out reason);
            Assert.Null(reason);
            Assert.DoesNotContain("numSegs", shared);
            Assert.DoesNotContain("maxRad", shared);
            Assert.Contains("noseConeSegments = 7", shared);
            Assert.Contains("cylEnd = 4", shared);
            shared = Project(Snapshot("PART\n{\nname = weight\nMODULE\n{\nname = " + GhostTestWeightSize.ModuleName
                + "\nbaseDiameter = 1e30\nheight = 1e17\n}\nMODULE\n{\nname = " + KerBalloonModule.ModuleName + "\nminScale = 1e17\nmaxScale = 5\n"
                + "minAtmoPressure = 0.5\nmaxAtmoPressure = 1e-30\n}\n}"), out reason);
            Assert.Null(reason);
            foreach (string gone in new[] { "baseDiameter", "height", "minScale", "maxAtmoPressure" })
                Assert.DoesNotContain(gone, shared);
            Assert.Contains("maxScale = 5", shared);
            Assert.Contains("minAtmoPressure = 0.5", shared);
        }

        [Fact]
        public void TheModulesThatShapeAPart_AreTheGhostBuildersOwn()
        {
            foreach (string module in typeof(ProceduralPartShape).GetFields(System.Reflection.BindingFlags.Static
                    | System.Reflection.BindingFlags.NonPublic).Where(f => f.IsLiteral && f.Name.Contains("Module")
                    // It paints the part and does not shape it: PublicGhostProjection.FieldsOf shares its paint.
                    && f.Name != nameof(ProceduralPartShape.PaintModuleName))
                .Select(f => (string)f.GetRawConstantValue()))
                Assert.True(RacePayloadLimits.IsProceduralShapeModule(module), module);
            foreach (string module in new[] { GhostTilePlan.ShieldModuleName, GhostTilePlan.FinishModuleName,
                GhostDecalPlan.DecalModuleName, GhostDecalPlan.FlagModuleName, GhostDecalPlan.TextModuleName })
                Assert.True(RacePayloadLimits.IsProceduralShapeModule(module), module);
            Assert.False(RacePayloadLimits.IsProceduralShapeModule("ModuleProceduralFairing"));
            Assert.False(RacePayloadLimits.IsProceduralShapeModule(null));
        }

        // ------------------------------------------------------------------ the jobs, the pass and the names

        [Fact]
        public void AFileThatIsNotTheOneNamed_IsNotShared()
        {
            var gone = new PublicGhostJob("gone", false, "00ff00ff00ff00ff");
            PublicPayloadFixtures.Run(gone, temp);
            Assert.Equal("file-missing", gone.Reason);
            string path = Path.Combine(temp, "Parsek", "Recordings", "text_ghost.craft");
            File.WriteAllText(path, "VESSEL { }");
            var text = new PublicGhostJob("text", false, SidecarContentHash.ComputeFile(path));
            PublicPayloadFixtures.Run(text, temp);
            Assert.Equal("ghost-unreadable", text.Reason);
            Assert.Null(text.Bytes);
            // The file may be there another time; the same bytes will not read better.
            Assert.True(gone.CanPass);
            Assert.False(text.CanPass);
        }

        // ------------------------------------------------------------------ every committed flight

        [Fact]
        public void EveryCommittedFlight_HasAGhost_WithNoKerbalInIt()
        {
            List<PublicPayloadFixtures.Flight> flights = PublicPayloadFixtures.Ghosts();
            var kerbals = new Dictionary<string, string[]>();
            int aliases = 0;
            long before = 0, after = 0;
            double longest = 0;
            foreach (PublicPayloadFixtures.Flight flight in flights)
            {
                var job = new PublicGhostJob(flight.Id, flight.FromVessel, flight.Hash);
                longest = Math.Max(longest, PublicPayloadFixtures.Run(job, flight.Save));
                Assert.True(job.Reason == null, flight + ": " + job.Reason);
                if (!kerbals.ContainsKey(flight.Save))
                    kerbals.Add(flight.Save, PublicPayloadFixtures.Kerbals(flight.Save));
                string text = Encoding.UTF8.GetString(PortableDeflateTests.Inflate(job.Bytes.Skip(25).ToArray()));
                foreach (string kerbal in kerbals[flight.Save])
                    Assert.False(text.Contains(kerbal), flight + " names " + kerbal);
                aliases += flight.FromVessel ? 1 : 0;
                before += new FileInfo(flight.Path).Length;
                after += job.Bytes.Length;
            }
            Console.WriteLine("public ghosts: " + flights.Count + " (" + aliases + " from the craft), " + before + " -> " + after
                + " bytes, longest step " + longest.ToString("F1") + " ms");
            Assert.True(flights.Count > 300 && aliases > 10, flights.Count + " flights, " + aliases + " aliases");
            Assert.True(kerbals.Values.Sum(k => k.Length) > 100);
        }
    }
}
