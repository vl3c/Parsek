using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Threading;
using Xunit;

namespace Parsek.Tests
{
    // Stand-ins for Scatterer's types: the reader keys members by runtime type name and
    // member name, so these mirror the decompiled Scatterer 0.0908 member names exactly.
    internal sealed class FakeScattererRoot
    {
        internal static FakeScattererRoot Current;
        public static FakeScattererRoot Instance => Current;

        public bool isActive = true;
        public bool unifiedCameraMode = true;
        public object nearCamera = "near";
        public object farCamera;
        public object scaledSpaceCamera = "scaled";
        public FakeMainSettings mainSettings = new FakeMainSettings();
        public FakeConfigReader planetsConfigsReader = new FakeConfigReader();
        public FakeBodiesManager scattererCelestialBodiesManager = new FakeBodiesManager();
    }

    internal sealed class FakeMainSettings
    {
        public bool useOceanShaders = true;
        public bool overrideNearClipPlane;
        public float nearClipPlane = 0.5f;
        public bool quarterResScattering = true;
        public bool mergeDepthPrePass;
        public bool terrainShadows;
    }

    internal sealed class FakeBodiesManager
    {
        public bool underwater;
        private bool pqsEnabledOnScattererPlanet = true;
        public bool isPQSEnabledOnScattererPlanet => pqsEnabledOnScattererPlanet;
        public bool isCustomOceanEnabledOnScattererPlanet => throw new InvalidOperationException("boom");
    }

    internal sealed class FakeConfigReader
    {
        public List<FakeScattererBody> scattererCelestialBodies = new List<FakeScattererBody>();
    }

    internal sealed class FakeScattererBody
    {
        public string celestialBodyName;
        public bool isFound = true;
        public bool active;
        public bool hasOcean;
        public float currentDistanceFromCamera;
        public FakeProlandManager prolandManager;
    }

    internal sealed class FakeProlandManager
    {
        public FakeSkyNode skyNode;
        private object oceanNode;
        public FakeProlandManager(object ocean) { oceanNode = ocean; }
        public object GetOceanNode() { return oceanNode; }
    }

    internal sealed class FakeSkyNode
    {
        public bool inScaledSpace = true;
        public bool postprocessingEnabled = true;
        public int currentConfigPoint;
        public float altitude;
        public bool simulateOceanInteraction;
        private bool skyNodeInitiated = true;
        internal bool InitiatedForTest { set { skyNodeInitiated = value; } get { return skyNodeInitiated; } }
    }

    // Stand-ins for EVE's types, with the decompiled member names (private where EVE's are;
    // the reader reaches them by reflection only, hence the unused-field pragma).
#pragma warning disable CS0414
    internal sealed class FakePqsSphere
    {
        public bool isActive;
    }

    internal sealed class FakeRaymarchedVolume
    {
        private bool _enabled;
        private float volumetricLayerScaledFade = 1f;
        private float scaledFadeStartAltitude = 200000f;
        private float scaledFadeEndAltitude = 260000f;
        public bool enabled { get { return _enabled; } set { _enabled = value; } }
        public float VolumetricLayerScaledFade => volumetricLayerScaledFade;
        internal void SetFadeForTest(float fade) { volumetricLayerScaledFade = fade; }
    }

    internal sealed class FakeClouds2D
    {
    }

    internal sealed class FakeCloudsPQS
    {
        private string body;
        private object celestialBody;
        private FakePqsSphere sphere;
        private bool scaled = true;
        private FakeRaymarchedVolume layerRaymarchedVolume;
        private FakeClouds2D layer2D;

        public FakeCloudsPQS(string body, object celestialBody, FakePqsSphere sphere,
            bool scaled, FakeRaymarchedVolume volume, FakeClouds2D layer2D)
        {
            this.body = body;
            this.celestialBody = celestialBody;
            this.sphere = sphere;
            this.scaled = scaled;
            layerRaymarchedVolume = volume;
            this.layer2D = layer2D;
        }
    }

#pragma warning restore CS0414

    // A layer type with none of EVE's members, for the warn-once path.
    internal sealed class FakeBareCloudsPQS
    {
    }

    internal sealed class FakeNoInstanceRoot
    {
    }

    /// <summary>
    /// The render probe's pure half (RenderProbe, RenderProbeChangeTracker), its Scatterer
    /// reflection reader against stand-in types, and the renderProbe setting's
    /// persistence. Sequential: the persistence cells touch the settings store and the
    /// ParsekLog sink.
    /// </summary>
    [Collection("Sequential")]
    public class RenderProbeTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public RenderProbeTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.ResetRateLimitsForTesting();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekSettingsPersistence.ResetForTesting();
            FakeScattererRoot.Current = null;
        }

        public void Dispose()
        {
            FakeScattererRoot.Current = null;
            ParsekSettingsPersistence.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.ResetRateLimitsForTesting();
            ParsekLog.SuppressLogging = true;
        }

        // ------------------------------------------------------------ predicates

        [Fact]
        public void ShouldPoll_FirstPollAndIntervalAndBackwardsClock()
        {
            Assert.True(RenderProbe.ShouldPoll(10.0, double.NaN, 0.25));
            Assert.False(RenderProbe.ShouldPoll(10.1, 10.0, 0.25));
            Assert.True(RenderProbe.ShouldPoll(10.25, 10.0, 0.25));
            Assert.True(RenderProbe.ShouldPoll(5.0, 10.0, 0.25));
        }

        [Fact]
        public void IsMarkChord_NeedsBothModifiersAndTheKey()
        {
            Assert.True(RenderProbe.IsMarkChord(true, true, true));
            Assert.False(RenderProbe.IsMarkChord(false, true, true));
            Assert.False(RenderProbe.IsMarkChord(true, false, true));
            Assert.False(RenderProbe.IsMarkChord(true, true, false));
        }

        [Fact]
        public void CorrectedJump_AddsTheOriginShiftBack()
        {
            // The vessel sat at x=100; the origin shifted by refPos x=100 (everything moved
            // by -100), so it now reads x=0: it did not move.
            Assert.Equal(0.0, RenderProbe.CorrectedJumpMeters(100, 0, 0, 0, 0, 0, 100, 0, 0), 6);
            // A drone teleport of 50 km that the origin then followed: raw 0 -> ~0, shift 50 km.
            Assert.Equal(50000.0, RenderProbe.CorrectedJumpMeters(0, 0, 0, 0, 0, 0, 50000, 0, 0), 6);
        }

        [Fact]
        public void IsUnexpectedJump_SpeedExplainedMotionIsNoJump()
        {
            // 2 km/s for 0.25 s = 500 m, well inside 1.5x + slack.
            Assert.False(RenderProbe.IsUnexpectedJump(500.0, 2000.0, 0.25));
            // A 50 km jump at rest.
            Assert.True(RenderProbe.IsUnexpectedJump(50000.0, 0.0, 0.25));
            // High warp: 2 km/s x 1000x x 0.25 s of real time = 500 s of game time.
            Assert.False(RenderProbe.IsUnexpectedJump(1.0e6, 2000.0, 500.0));
            // Unusable inputs never count.
            Assert.False(RenderProbe.IsUnexpectedJump(double.NaN, 0.0, 0.25));
            Assert.False(RenderProbe.IsUnexpectedJump(50000.0, 0.0, -1.0));
        }

        [Fact]
        public void OriginShiftThreshold()
        {
            Assert.False(RenderProbe.IsOriginShiftWorthLogging(999.0));
            Assert.True(RenderProbe.IsOriginShiftWorthLogging(1000.0));
            Assert.False(RenderProbe.IsOriginShiftWorthLogging(double.NaN));
        }

        // ------------------------------------------------------------ change tracker

        [Fact]
        public void Tracker_FirstSeenEmitsThenOnlyChanges()
        {
            var t = new RenderProbeChangeTracker(1.0);
            Assert.True(t.TryEmit("warp", "index=0", 0.0, out string prev, out int held));
            Assert.Null(prev);
            Assert.False(t.TryEmit("warp", "index=0", 2.0, out prev, out held));
            Assert.True(t.TryEmit("warp", "index=3", 4.0, out prev, out held));
            Assert.Equal("index=0", prev);
            Assert.Equal(0, held);
        }

        [Fact]
        public void Tracker_BurstIsHeldAndTheFinalStateStillLogs()
        {
            var t = new RenderProbeChangeTracker(1.0);
            t.Seed("cameras", "a", 0.0);
            Assert.True(t.TryEmit("cameras", "b", 1.0, out _, out _));
            // Two more changes inside the interval are held...
            Assert.False(t.TryEmit("cameras", "c", 1.25, out _, out _));
            Assert.False(t.TryEmit("cameras", "d", 1.5, out _, out _));
            // ...and the state they ended in logs once the interval passed.
            Assert.True(t.TryEmit("cameras", "d", 2.0, out string prev, out int held));
            Assert.Equal("b", prev);
            Assert.Equal(2, held);
        }

        [Fact]
        public void Tracker_ChangeBackWithinTheIntervalLogsNothing()
        {
            var t = new RenderProbeChangeTracker(1.0);
            t.Seed("vessel", "ship", 0.0);
            Assert.True(t.TryEmit("vessel", "drone", 5.0, out _, out _));
            Assert.False(t.TryEmit("vessel", "ship", 5.25, out _, out _));
            Assert.False(t.TryEmit("vessel", "drone", 6.5, out _, out _));
        }

        [Fact]
        public void Tracker_SeedSuppressesTheFirstChangeLine()
        {
            var t = new RenderProbeChangeTracker(1.0);
            t.Seed("origin", "krakensbane=False", 0.0);
            Assert.False(t.TryEmit("origin", "krakensbane=False", 3.0, out _, out _));
        }

        [Fact]
        public void Tracker_RemoveMissing_OnlyUnderThePrefix()
        {
            var t = new RenderProbeChangeTracker(1.0);
            t.Seed("scatterer.Kerbin", "k", 0.0);
            t.Seed("scatterer.Duna", "d", 0.0);
            t.Seed("warp", "w", 0.0);
            List<string> gone = t.RemoveMissing(new HashSet<string> { "scatterer.Kerbin" }, "scatterer.");
            Assert.Equal(new[] { "scatterer.Duna" }, gone);
            // Gone channels are forgotten; a channel outside the prefix stays.
            Assert.True(t.TryEmit("scatterer.Duna", "d", 5.0, out string prev, out _));
            Assert.Null(prev);
            Assert.False(t.TryEmit("warp", "w", 5.0, out _, out _));
        }

        // ------------------------------------------------------------ formats

        [Fact]
        public void CamerasKey_SortsByDepthAndRoundsClipPlanes()
        {
            var cams = new List<RenderProbe.CameraInfo>
            {
                new RenderProbe.CameraInfo { Name = "Camera 00", Depth = 0f, Near = 0.2101f, Far = 750000f, CullingMask = 0x10, ClearFlags = "Depth" },
                new RenderProbe.CameraInfo { Name = "GalaxyCamera", Depth = -3f, Near = 0.3f, Far = 20f, CullingMask = 0x40000, ClearFlags = "Skybox" },
            };
            string key = RenderProbe.CamerasKey(cams);
            Assert.Equal(
                "enabled=2 ['GalaxyCamera' depth=-3 near=0.3 far=20 mask=0x00040000 clear=Skybox]"
                + " ['Camera 00' depth=0 near=0.21 far=7.5E+05 mask=0x00000010 clear=Depth]",
                key);
            // A clip plane drifting below three significant digits is not a change.
            cams[0] = new RenderProbe.CameraInfo { Name = "Camera 00", Depth = 0f, Near = 0.2102f, Far = 750000f, CullingMask = 0x10, ClearFlags = "Depth" };
            Assert.Equal(key, RenderProbe.CamerasKey(cams));
            Assert.Equal("enabled=0", RenderProbe.CamerasKey(new List<RenderProbe.CameraInfo>()));
        }

        [Fact]
        public void Formats_AreCultureInvariant()
        {
            CultureInfo saved = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                Assert.Equal("MARK n=3 ut=1234.50", RenderProbe.FormatMark(3, 1234.5));
                Assert.Equal("index=2 rate=10 mode=HIGH", RenderProbe.WarpKey(2, 10f, "HIGH"));
                Assert.Contains("d=1500.0 offset=(1500.0,0.0,0.0)",
                    RenderProbe.FormatOriginShift(1500, 0, 0, 0, 0, 0, 1.0));
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = saved;
            }
        }

        [Fact]
        public void VesselKey_NamesTheDrone()
        {
            string key = RenderProbe.VesselKey(true, "Parsek Camera Drone", 42u, true, true, 42u, 7u,
                false, "Kerbin", true, false);
            Assert.Equal("active='Parsek Camera Drone' pid=42 isDrone=True droneExists=True dronePid=42"
                + " shipPid=7 rewatch=False body=Kerbin packed=True map=False", key);
            Assert.Equal("active=<none> droneExists=False map=True",
                RenderProbe.VesselKey(false, null, 0u, false, false, 0u, 0u, false, null, false, true));
        }

        [Fact]
        public void ScattererBodyKey_LocalScaledAndUnknown()
        {
            var b = new RenderProbe.ScattererBodyState
            {
                Name = "Kerbin", Found = true, Active = true, HasOcean = true,
                ManagerPresent = true, SkyPresent = true, InScaledSpace = false, PostProcessing = true,
                ConfigPoint = 2, SkyInitiated = true, SimulateOceanInteraction = true, OceanPresent = true,
                Altitude = 1234.5f, DistanceFromCamera = 700000f,
            };
            Assert.Equal("found=True active=True hasOcean=True manager=True sky=True mode=local"
                + " postprocessing=True configPoint=2 skyInitiated=True oceanInteraction=True oceanNode=True",
                RenderProbe.ScattererBodyKey(b));
            Assert.Equal("distFromCamKm=700.0 skyAlt=1234.5", RenderProbe.ScattererBodyVolatile(b));
            b.InScaledSpace = true;
            Assert.Contains("mode=scaled", RenderProbe.ScattererBodyKey(b));
            b.InScaledSpace = null;
            Assert.Contains("mode=?", RenderProbe.ScattererBodyKey(b));
            Assert.Equal("scatterer.Kerbin", RenderProbe.ScattererBodyChannel("Kerbin"));
            Assert.Equal("scatterer.Mun_2", RenderProbe.ScattererBodyChannel("Mun 2"));
        }

        [Fact]
        public void FormatChange_CarriesThePreviousKeyAndHeldPolls()
        {
            Assert.Equal("change warp: index=3 | was: index=0 | heldPolls=2",
                RenderProbe.FormatChange("warp", "index=3", "index=0", 2));
            Assert.Equal("change warp: index=3 | was: <none>",
                RenderProbe.FormatChange("warp", "index=3", null, 0));
        }

        // ------------------------------------------------------------ Scatterer reader

        [Fact]
        public void FindType_ByNameOrderThenAssembly()
        {
            var asms = new List<Assembly> { typeof(string).Assembly, typeof(RenderProbeTests).Assembly };
            Assert.Equal(typeof(FakeScattererRoot),
                RenderProbeScattererReader.FindType(asms,
                    new[] { "No.Such.Type", "Parsek.Tests.FakeScattererRoot" }));
            Assert.Null(RenderProbeScattererReader.FindType(asms, RenderProbeScattererReader.RootTypeNames));
            Assert.Null(RenderProbeScattererReader.FindType(null, RenderProbeScattererReader.RootTypeNames));
        }

        [Fact]
        public void Reader_NotInstalled_ReadsNothing()
        {
            var warns = new List<string>();
            var r = new RenderProbeScattererReader(null, warns.Add);
            Assert.False(r.Installed);
            Assert.Null(r.ReadInstance());
            Assert.False(r.ReadGlobal(null).InstancePresent);
            Assert.Empty(warns);
        }

        [Fact]
        public void Reader_ReadsGlobalAndBodies_PrivateMembersAndMethodsIncluded()
        {
            var root = new FakeScattererRoot();
            var sky = new FakeSkyNode { inScaledSpace = false, currentConfigPoint = 3, altitude = 500f };
            root.planetsConfigsReader.scattererCelestialBodies.Add(new FakeScattererBody
            {
                celestialBodyName = "Kerbin", active = true, hasOcean = true, currentDistanceFromCamera = 1000f,
                prolandManager = new FakeProlandManager(new object()) { skyNode = sky },
            });
            root.planetsConfigsReader.scattererCelestialBodies.Add(new FakeScattererBody
            {
                celestialBodyName = "Duna", isFound = false,
            });
            FakeScattererRoot.Current = root;

            var warns = new List<string>();
            var r = new RenderProbeScattererReader(typeof(FakeScattererRoot), warns.Add);
            object instance = r.ReadInstance();
            Assert.Same(root, instance);

            RenderProbe.ScattererGlobalState g = r.ReadGlobal(instance);
            Assert.True(g.InstancePresent);
            Assert.Equal(true, g.UnifiedCameraMode);
            Assert.Equal("near", g.NearCamera);
            Assert.Null(g.FarCamera);
            Assert.Equal(0.5f, g.NearClipPlane);
            Assert.Equal(true, g.PqsEnabledOnScattererPlanet);
            // A getter that throws reads as unknown and warns once naming the member.
            Assert.Null(g.CustomOceanEnabledOnScattererPlanet);

            List<RenderProbe.ScattererBodyState> bodies = r.ReadBodies(instance, out int configured);
            Assert.Equal(2, configured);
            Assert.Equal(2, bodies.Count);
            RenderProbe.ScattererBodyState k = bodies[0];
            Assert.Equal("Kerbin", k.Name);
            Assert.True(k.ManagerPresent);
            Assert.True(k.SkyPresent);
            Assert.Equal(false, k.InScaledSpace);
            Assert.Equal(3, k.ConfigPoint);
            Assert.Equal(true, k.SkyInitiated);
            Assert.True(k.OceanPresent);
            Assert.Equal(false, bodies[1].Found);
            Assert.False(bodies[1].ManagerPresent);

            // Read again: the throwing member is skipped, never warned twice.
            r.ReadGlobal(instance);
            Assert.Single(warns);
            Assert.Contains("FakeBodiesManager.isCustomOceanEnabledOnScattererPlanet", warns[0]);
            Assert.Contains("skipped", warns[0]);
        }

        [Fact]
        public void Reader_MissingMemberWarnsOnceAndReadsUnknown()
        {
            var warns = new List<string>();
            var r = new RenderProbeScattererReader(typeof(FakeScattererRoot), warns.Add);
            var target = new FakeMainSettings();
            Assert.Null(r.ReadBool(target, "noSuchField"));
            Assert.Null(r.ReadBool(target, "noSuchField"));
            Assert.Null(r.Call(target, "NoSuchMethod"));
            Assert.Equal(2, warns.Count);
            Assert.Contains("FakeMainSettings.noSuchField: field or property not found", warns[0]);
            Assert.Contains("FakeMainSettings.NoSuchMethod(): method not found", warns[1]);
        }

        [Fact]
        public void Reader_RootWithoutInstanceProperty_WarnsOnce()
        {
            var warns = new List<string>();
            var r = new RenderProbeScattererReader(typeof(FakeNoInstanceRoot), warns.Add);
            Assert.True(r.Installed);
            Assert.Null(r.ReadInstance());
            Assert.Null(r.ReadInstance());
            Assert.Single(warns);
            Assert.Contains("FakeNoInstanceRoot.Instance: static property not found", warns[0]);
        }

        // ------------------------------------------------------------ space channel

        [Fact]
        public void ExpectedRotatingFrame_FollowsStocksThresholdRule()
        {
            Assert.Equal(true, RenderProbe.ExpectedRotatingFrame(true, 69999.0, 70000.0));
            // Stock keeps the flag as it was at exactly the threshold; the probe reads off.
            Assert.Equal(false, RenderProbe.ExpectedRotatingFrame(true, 70000.0, 70000.0));
            Assert.Equal(false, RenderProbe.ExpectedRotatingFrame(true, 220000.0, 70000.0));
            // A body that does not rotate never has a rotating frame.
            Assert.Equal(false, RenderProbe.ExpectedRotatingFrame(false, 10.0, 70000.0));
            Assert.Null(RenderProbe.ExpectedRotatingFrame(null, 10.0, 70000.0));
            Assert.Null(RenderProbe.ExpectedRotatingFrame(true, double.NaN, 70000.0));
        }

        [Fact]
        public void SyncTolerance_FloorThenRoundingAllowanceFarAway()
        {
            Assert.Equal(1000.0, RenderProbe.SyncToleranceMeters(0.0));
            // Kerbin from a 220 km orbit: the floor.
            Assert.Equal(1000.0, RenderProbe.SyncToleranceMeters(820000.0));
            Assert.Equal(1000.0, RenderProbe.SyncToleranceMeters(double.NaN));
            // Past 2^19 km the rounding allowance takes over.
            Assert.Equal(1000.0, RenderProbe.SyncToleranceMeters(524288000.0), 6);
            Assert.Equal(2000.0, RenderProbe.SyncToleranceMeters(-1048576000.0), 6);
        }

        [Fact]
        public void SyncState_OkUpToTheToleranceOffPastIt()
        {
            Assert.Equal("ok", RenderProbe.SyncState(0.0, 1000.0));
            Assert.Equal("ok", RenderProbe.SyncState(1000.0, 1000.0));
            Assert.Equal("off", RenderProbe.SyncState(1000.001, 1000.0));
            Assert.Equal("?", RenderProbe.SyncState(double.NaN, 1000.0));
            Assert.Equal("?", RenderProbe.SyncState(double.PositiveInfinity, 1000.0));
            Assert.True(RenderProbe.IsOutOfSync(5000.0, 1000.0));
            Assert.False(RenderProbe.IsOutOfSync(double.NaN, 1000.0));
        }

        [Fact]
        public void SpaceLines_Format()
        {
            Assert.Equal("body=Kerbin refBody=Kerbin rotatingFrame=False inverseRotation=False"
                + " expectedRotating=False scaledSync=ok camSync=off",
                RenderProbe.SpaceKey("Kerbin", "Kerbin", false, false, false, "ok", "off"));
            Assert.Equal("body=Kerbin refBody=? rotatingFrame=? inverseRotation=True expectedRotating=?"
                + " scaledSync=? camSync=?",
                RenderProbe.SpaceKey("Kerbin", null, null, true, null, null, null));
            Assert.Equal("body=<none>", RenderProbe.SpaceKey(null, "Kerbin", true, true, true, "ok", "ok"));

            CultureInfo saved = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                Assert.Equal("threshold=70000 scaledErrM=12.5 camErrM=nan syncTolM=1000 desyncFrames=3 at=frameEnd",
                    RenderProbe.SpaceVolatile(70000.0, 12.5, double.NaN, 1000.0, 3, "frameEnd"));
                Assert.Equal("space-desync kind=scaled body=Kerbin errM=48000.5 tolM=1000 ut=123.46",
                    RenderProbe.FormatSpaceDesync("scaled", "Kerbin", 48000.5, 1000.0, 123.456));
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = saved;
            }
        }

        // ------------------------------------------------------------ EVE

        [Fact]
        public void EveLayerChannel_StripsThePrefixAndSanitizes()
        {
            Assert.Equal("eve.Kerbin-Weather-1", RenderProbe.EveLayerChannel("EVE Clouds: Kerbin-Weather-1"));
            Assert.Equal("eve.Kerbin_High_Cirrus", RenderProbe.EveLayerChannel("EVE Clouds: Kerbin High Cirrus"));
            Assert.Equal("eve.Other_Name", RenderProbe.EveLayerChannel("Other Name"));
            Assert.Equal("eve.?", RenderProbe.EveLayerChannel(null));
            Assert.Equal("eve.?", RenderProbe.EveLayerChannel("EVE Clouds: "));
        }

        [Fact]
        public void EveLayerMatchesBody_ByReferenceElseByName()
        {
            object kerbin = new object(), mun = new object();
            Assert.True(RenderProbe.EveLayerMatchesBody(kerbin, "Kerbin", kerbin, "Kerbin"));
            // The reference wins over a matching name.
            Assert.False(RenderProbe.EveLayerMatchesBody(mun, "Kerbin", kerbin, "Kerbin"));
            // An unread celestialBody falls back to the body name.
            Assert.True(RenderProbe.EveLayerMatchesBody(null, "Kerbin", kerbin, "Kerbin"));
            Assert.False(RenderProbe.EveLayerMatchesBody(null, "Mun", kerbin, "Kerbin"));
            Assert.False(RenderProbe.EveLayerMatchesBody(null, null, kerbin, "Kerbin"));
        }

        [Fact]
        public void OrderEveChannels_SortsDedupesAndCaps()
        {
            var names = new List<string> { "eve.b", "eve.a", "eve.b", "eve.c" };
            List<KeyValuePair<int, string>> ordered = RenderProbe.OrderEveChannels(names, 16);
            Assert.Equal(new[] { "eve.a", "eve.b", "eve.b#2", "eve.c" }, ordered.ConvertAll(p => p.Value).ToArray());
            Assert.Equal(new[] { 1, 0, 2, 3 }, ordered.ConvertAll(p => p.Key).ToArray());

            List<KeyValuePair<int, string>> capped = RenderProbe.OrderEveChannels(names, 2);
            Assert.Equal(new[] { "eve.a", "eve.b" }, capped.ConvertAll(p => p.Value).ToArray());
            Assert.Empty(RenderProbe.OrderEveChannels(null, 16));
            Assert.Equal("layers=4 total=6", RenderProbe.EveGlobalKey(4, 6, 4));
            Assert.Equal("layers=20 total=20 shown=16", RenderProbe.EveGlobalKey(20, 20, 16));
        }

        [Fact]
        public void EveLayerLines_NoneUnknownAndEnabled()
        {
            var s = new RenderProbe.EveLayerState
            {
                SphereActive = true, Scaled = false, VolumePresent = true, VolumeEnabled = true,
                Layer2DPresent = true, VolumetricFade = 0.25f, FadeStartAltitude = 200000f,
                FadeEndAltitude = 260000f, SphereOffsetMeters = 0.0, CameraAltitudeMeters = 220000.0,
            };
            Assert.Equal("active=True scaled=False volume=True layer2D=True", RenderProbe.EveLayerKey(s));
            Assert.Equal("volFade=0.25 sphereOffM=0.0 camAltKm=220.0 fadeKm=200-260", RenderProbe.EveLayerVolatile(s));

            s.VolumePresent = false;
            Assert.Equal("active=True scaled=False volume=none layer2D=True", RenderProbe.EveLayerKey(s));
            Assert.Equal("volFade=none sphereOffM=0.0 camAltKm=220.0", RenderProbe.EveLayerVolatile(s));

            var unknown = new RenderProbe.EveLayerState
            {
                VolumePresent = true, SphereOffsetMeters = double.NaN, CameraAltitudeMeters = double.NaN,
            };
            Assert.Equal("active=? scaled=? volume=? layer2D=?", RenderProbe.EveLayerKey(unknown));
            Assert.Equal("volFade=? sphereOffM=nan camAltKm=nan fadeKm=?-?", RenderProbe.EveLayerVolatile(unknown));
            unknown.VolumePresent = null;
            Assert.Contains("volume=?", RenderProbe.EveLayerKey(unknown));
        }

        [Fact]
        public void EveReader_ReadsTheLayersPrivateMembers()
        {
            var warns = new List<string>();
            var r = new RenderProbeEveReader(typeof(FakeCloudsPQS), warns.Add);
            Assert.True(r.Installed);
            object kerbin = new object();
            var volume = new FakeRaymarchedVolume { enabled = true };
            volume.SetFadeForTest(0.5f);
            var layer = new FakeCloudsPQS("Kerbin", kerbin, new FakePqsSphere { isActive = true }, false,
                volume, new FakeClouds2D());

            RenderProbe.EveLayerState s = r.ReadLayer(layer);
            Assert.Same(kerbin, s.Body);
            Assert.Equal("Kerbin", s.BodyName);
            Assert.Equal(true, s.SphereActive);
            Assert.Equal(false, s.Scaled);
            Assert.Equal(true, s.VolumePresent);
            Assert.Equal(true, s.VolumeEnabled);
            Assert.Equal(0.5f, s.VolumetricFade);
            Assert.Equal(200000f, s.FadeStartAltitude);
            Assert.Equal(260000f, s.FadeEndAltitude);
            Assert.Equal(true, s.Layer2DPresent);
            Assert.True(double.IsNaN(s.SphereOffsetMeters));
            Assert.Empty(warns);

            // A 2D-only layer: no volume, which is not unknown.
            RenderProbe.EveLayerState flat = r.ReadLayer(
                new FakeCloudsPQS("Kerbin", kerbin, new FakePqsSphere(), true, null, null));
            Assert.Equal(false, flat.VolumePresent);
            Assert.Equal(false, flat.Layer2DPresent);
            Assert.Equal(false, flat.SphereActive);
            Assert.Equal("active=False scaled=True volume=none layer2D=False", RenderProbe.EveLayerKey(flat));
            Assert.Empty(warns);
        }

        [Fact]
        public void EveReader_MissingMembersWarnOnceAndReadUnknown()
        {
            var warns = new List<string>();
            var r = new RenderProbeEveReader(typeof(FakeBareCloudsPQS), warns.Add);
            RenderProbe.EveLayerState s = r.ReadLayer(new FakeBareCloudsPQS());
            Assert.Null(s.VolumePresent);
            Assert.Null(s.Layer2DPresent);
            Assert.Null(s.Scaled);
            int first = warns.Count;
            Assert.Equal(6, first);
            Assert.Contains(warns, w => w == "EVE member FakeBareCloudsPQS.layerRaymarchedVolume: field or property not found; skipped");
            r.ReadLayer(new FakeBareCloudsPQS());
            Assert.Equal(first, warns.Count);
            Assert.Equal("active=? scaled=? volume=? layer2D=?", RenderProbe.EveLayerKey(s));
        }

        [Fact]
        public void EveReader_NotInstalledAndFindType()
        {
            var r = new RenderProbeEveReader(null, null);
            Assert.False(r.Installed);
            Assert.False(r.ReadLayer(null).VolumePresent.HasValue);
            var asms = new List<Assembly> { typeof(string).Assembly, typeof(RenderProbeTests).Assembly };
            Assert.Null(RenderProbeEveReader.FindType(asms));
            Assert.Equal(typeof(FakeCloudsPQS),
                RenderProbeMemberReader.FindType(asms, new[] { "Parsek.Tests.FakeCloudsPQS" }));
        }

        [Fact]
        public void Tracker_RemoveMissing_EvePrefixLeavesScattererAlone()
        {
            var t = new RenderProbeChangeTracker(1.0);
            t.Seed("eve.Kerbin-Weather-1", "k", 0.0);
            t.Seed("scatterer.Kerbin", "s", 0.0);
            List<string> gone = t.RemoveMissing(new HashSet<string>(), RenderProbe.EveChannelPrefix);
            Assert.Equal(new[] { "eve.Kerbin-Weather-1" }, gone);
            Assert.False(t.TryEmit("scatterer.Kerbin", "s", 5.0, out _, out _));
        }

        [Fact]
        public void MemberReader_TryReadTellsNullApartFromUnknown()
        {
            var warns = new List<string>();
            var m = new RenderProbeMemberReader("EVE", warns.Add);
            var layer = new FakeCloudsPQS("Kerbin", null, null, true, null, null);
            Assert.True(m.TryRead(layer, "layer2D", out object v));
            Assert.Null(v);
            Assert.False(m.TryRead(layer, "noSuchMember", out v));
            Assert.False(m.TryRead(null, "layer2D", out v));
            Assert.Single(warns);
            Assert.StartsWith("EVE member FakeCloudsPQS.noSuchMember:", warns[0]);
        }

        // ------------------------------------------------------------ the setting

        [Fact]
        public void RenderProbeSetting_DefaultsOff()
        {
            Assert.False(new ParsekSettings().renderProbe);
            Assert.Null(ParsekSettingsPersistence.GetStoredRenderProbeForTesting());
        }

        [Fact]
        public void RecordRenderProbe_UpdatesTheStore()
        {
            ParsekSettingsPersistence.RecordRenderProbe(true);
            Assert.True(ParsekSettingsPersistence.GetStoredRenderProbeForTesting().Value);
            ParsekSettingsPersistence.ResetForTesting();
            Assert.Null(ParsekSettingsPersistence.GetStoredRenderProbeForTesting());
        }

        [Fact]
        public void ApplyTo_RestoresStoredRenderProbe()
        {
            ParsekSettingsPersistence.SetStoredRenderProbeForTesting(true);
            var settings = new ParsekSettings { renderProbe = false };

            ParsekSettingsPersistence.ApplyTo(settings);

            Assert.True(settings.renderProbe);
            Assert.Contains(logLines, l =>
                l.Contains("[SettingsStore]")
                && l.Contains("Restored renderProbe")
                && l.Contains("False -> True"));
        }
    }
}
