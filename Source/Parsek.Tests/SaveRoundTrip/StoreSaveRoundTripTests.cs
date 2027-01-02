using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.SaveRoundTrip
{
    /// <summary>
    /// Field-level save/load round-trip of the static stores the scenario node persists
    /// (missions, vessel names, UI groups, crew replacements, rewind vessel holds, the ledger
    /// held window, the stock-shadow take-back, the stock pool reference). Every static field of
    /// a store is filled with distinct values, the store is saved, reset, loaded under a
    /// comma-decimal culture, and each static field is diffed against what was written. The
    /// per-store specs name each field that is deliberately not saved (indexes rebuilt on load,
    /// runtime counters, session flags) with the reason.
    /// </summary>
    [Collection("Sequential")]
    [SaveRoundTripCovers(typeof(MissionStore))]
    [SaveRoundTripCovers(typeof(Mission))]
    [SaveRoundTripCovers(typeof(VesselNameStore))]
    [SaveRoundTripCovers(typeof(GroupHierarchyStore))]
    [SaveRoundTripCovers(typeof(CrewReservationManager))]
    [SaveRoundTripCovers(typeof(RewindVesselHold))]
    [SaveRoundTripCovers(typeof(ReFlyInvokeHold))]
    [SaveRoundTripCovers(typeof(LedgerHeldWindow))]
    [SaveRoundTripCovers(typeof(PlaybackScopeTracker))]
    [SaveRoundTripCovers(typeof(RemovedReplayFlags))]
    [SaveRoundTripCovers(typeof(ShipyardBuilds))]
    [SaveRoundTripCovers(typeof(AwayDriveLog))]
    [SaveRoundTripCovers(typeof(RescueAcceptDeferrals))]
    [SaveRoundTripCovers(typeof(AlarmShipLinks))]
    [SaveRoundTripCovers(typeof(DamagedShips))]
    [SaveRoundTripCovers(typeof(UnrecordedDepartures))]
    [SaveRoundTripCovers(typeof(RestoredWorldCarry))]
    [SaveRoundTripCovers(typeof(StockShadowTakeBack))]
    [SaveRoundTripCovers(typeof(CareerSettingsLock))]
    [SaveRoundTripCovers(typeof(StockPoolReference))]
    [SaveRoundTripCovers(typeof(GameStateStore))]
    [SaveRoundTripCovers(typeof(MilestoneStore))]
    [SaveRoundTripCovers(typeof(ParsekSettingsPersistence))]
    public class StoreSaveRoundTripTests : IDisposable
    {
        public StoreSaveRoundTripTests()
        {
            ParsekLog.SuppressLogging = true;
            ResetAll();
        }

        public void Dispose()
        {
            ResetAll();
            ParsekLog.ResetTestOverrides();
        }

        private static void ResetAll()
        {
            MissionStore.ResetForTesting();
            VesselNameStore.ResetForTesting();
            GroupHierarchyStore.ResetForTesting();
            CrewReservationManager.ResetReplacementsForTesting();
            RewindVesselHold.ResetForTesting();
            LedgerHeldWindow.ResetForTesting();
            PlaybackScopeTracker.ResetForTesting();
            RemovedReplayFlags.ResetForTesting();
            ShipyardBuilds.Forget();
            AwayDriveLog.ResetForTesting();
            RescueAcceptDeferrals.ResetForTesting();
            AlarmShipLinks.ResetForTesting();
            DamagedShips.ResetForTesting();
            UnrecordedDepartures.ResetForTesting();
            RestoredWorldCarry.ResetForTesting();
            StockShadowTakeBack.ResetForTesting();
            CareerSettingsLock.ResetForTesting();
            StockPoolReference.ResetForTesting();
            GameStateStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            ParsekSettingsPersistence.ResetForTesting();
            try { System.IO.File.Delete(SettingsPath); } catch { }
        }

        /// <summary>The install-wide settings file lives outside the save; the test points it at a temp file.</summary>
        private static readonly string SettingsPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(),
            "parsek-settings-roundtrip-" + System.Diagnostics.Process.GetCurrentProcess().Id + ".cfg");

        private static void SaveSettingsFile()
        {
            ParsekSettingsPersistence.SetFilePathOverrideForTesting(SettingsPath);
            typeof(ParsekSettingsPersistence)
                .GetMethod("Save", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)
                .Invoke(null, null);
        }

        /// <summary>One static store: its save, its reset, its load, and its field contract.</summary>
        public sealed class StoreCase
        {
            internal string Name;
            internal Type Store;
            internal Action<ConfigNode> Save;
            internal Action Reset;
            internal Action<ConfigNode> Load;
            internal Func<FieldSpec> Spec;
            internal Func<IEnumerable<FieldSpec>> NestedSpecs = () => Enumerable.Empty<FieldSpec>();
            public override string ToString() => Name;
        }

        internal static readonly StoreCase[] Stores =
        {
            new StoreCase
            {
                Name = "MissionStore", Store = typeof(MissionStore),
                Save = MissionStore.Save, Reset = MissionStore.ResetForTesting, Load = MissionStore.Load,
                Spec = () => new FieldSpec(typeof(MissionStore))
                    .Derived("test-only logging switch", "SuppressLogging"),
                NestedSpecs = () => new[]
                {
                    new FieldSpec(typeof(Mission))
                        .NotPersisted("supply route render mask, set only on a route-owned Mission that is never stored",
                            "RouteHiddenPartPidsByRecordingId", "RouteHiddenRecordingIds")
                        .NotPersisted("the stations a supply route knows, set only on a route-owned Mission that is never stored",
                            "KnownTrip")
                        .NotPersisted("supply route mining-start floor, set only on a route-owned Mission that is never stored",
                            "SpanStartFloorUT")
                        .NotPersisted("supply route docked time left out of the loop, set only on a route-owned Mission that is never stored",
                            "DockedStayCuts", "DockedStayLeadCuts")
                        .NotPersisted("marks a route-owned Mission, which is never stored",
                            "IsRouteOwned")
                        .NotPersisted("the launches of all ships of a tour, set only on the copy one ship's loop unit is built from",
                            "FurtherShipOf")
                        .Fill("FurtherShipOf", () => ((Parsek.Reaim.TourLaunches)null, 1))
                        .NotPersisted("the search a loop-unit build waits for, asked for again by the first build after a load",
                            "AwaitsRunOf106", "AwaitsSavedRun")
                        .Fill("AwaitsRunOf106", () => ((Parsek.MissionRelaunchSchedule)null, 1.0))
                        .Fill("AwaitsSavedRun", () => ((Parsek.MissionRelaunchSchedule)null, 1.0))
                        .NotPersisted("cache of the docked time a looped mission leaves out, planned again by the next loop-unit build",
                            "StayCutPlan")
                        .NotPersisted("supply route docked wait and way back, set only on a route-owned Mission that is never stored",
                            "RouteGoesBack", "RouteLadderStay", "RouteNextDockUT", "RouteLandsAfterNext")
                        .NotPersisted("supply route station ladder base, copied from the route by BuildMission on a route-owned Mission that is never stored",
                            "RouteCarriesLaunchChain", "RouteLadderBase", "RouteLadderNext", "RouteLadderNextSet", "RouteLadderBaseDeferred",
                            "RouteLadderBuildUT")
                        .NotPersisted("supply route whose ship did not leave, set anew on every selection of the drawn missions",
                            "WaitsForLaunch", "HeldLaunchUTs", "HeldFromUT", "LaunchesAtHome")
                        .NotPersisted("when a supply route's further ships leave, copied from the route by BuildMission on a route-owned Mission that is never stored",
                            "RouteShipsFromUT")
                        .NotPersisted("supply route launched from the ground, set by BuildMission on a route-owned Mission that is never stored",
                            "RouteLaunchesFromGround")
                        .NotPersisted("clock the route's cursors count, copied from the route by BuildMission on a route-owned Mission that is never stored",
                            "EarlierCadenceSeconds", "EarlierPhaseAnchorUT"),
                },
            },
            new StoreCase
            {
                Name = "VesselNameStore", Store = typeof(VesselNameStore),
                Save = VesselNameStore.Save, Reset = VesselNameStore.ResetForTesting, Load = VesselNameStore.Load,
                Spec = () => new FieldSpec(typeof(VesselNameStore))
                    .Derived("guid index rebuilt from the decisions on load", "byGuid")
                    .Derived("moves on every store change, including the load itself", "Version")
                    .NotPersisted("self-heal bookkeeping of the last apply pass; restarts each session",
                        "lastAppliedStateVersion", "lastLiveTreeSignature", "nextLiveTreeCheckRealtime")
                    .NotPersisted("one-shot request for the next apply pass; a load re-applies anyway", "linkApplyDue")
                    .NotPersisted("revert-undo state is memory only by design (design-vessel-and-mission-names.md)",
                        "undoEntries", "lastPostInitState", "reFlyEpochSessionId", "FlightEpoch")
                    .NotPersisted("display type cache (covered leg -> chosen type); rebuilt from the decisions when Version moves",
                        "displayTypeByLeg", "displayTypeCacheVersion")
                    .Fill("links", () => KeyedLinks())
                    .Fill("dockAbsorbs", () => KeyedDockAbsorbs()),
                NestedSpecs = () => new[]
                {
                    new FieldSpec(typeof(VesselNameDecision))
                        .NotPersisted("revert-undo epoch of the session that decided it; memory only", "FlightEpoch")
                        .NotPersisted("revert-undo row origin; memory only, a load sets it to the decision's own seq",
                            "NameRowSeq"),
                    // A chosen type and a prior type are never a refused kind (ruling 11): the
                    // codec drops one on load, so the fill picks ship kinds.
                    new FieldSpec(typeof(VesselTypeRow))
                        .NotPersisted("revert-undo row origin; memory only, a load sets it to the decision's own seq",
                            "OriginSeq")
                        .Fill("Type", () => VesselType.Relay)
                        .Fill("PriorTypes", () => new List<VesselType> { VesselType.Probe, VesselType.Ship }),
                },
            },
            new StoreCase
            {
                Name = "GroupHierarchyStore", Store = typeof(GroupHierarchyStore),
                // WriteInto: SaveInto first prunes groups no committed recording names, which with an
                // empty recording store is every filled group.
                Save = n => GroupHierarchyStore.WriteInto(n), Reset = GroupHierarchyStore.ResetForTesting,
                Load = n => { GroupHierarchyStore.LoadGroupHierarchy(n); GroupHierarchyStore.LoadHiddenGroups(n); },
                Spec = () => new FieldSpec(typeof(GroupHierarchyStore))
                    .Derived("the folder id registry: ids are minted for every folder the save writes and "
                             + "re-read from FOLDERS; FolderMembershipTests pins the ids across a round trip",
                        "folderIdsByName")
                    .Derived("FOLDERS rec ids no loaded recording carries, re-read from FOLDERS on load and "
                             + "narrowed by the cold tree load (FolderMembershipTests.UnknownRecordingIds_*)",
                        "retainedFolderMembership"),
            },
            new StoreCase
            {
                Name = "CrewReservationManager", Store = typeof(CrewReservationManager),
                Save = CrewReservationManager.SaveCrewReplacements,
                Reset = CrewReservationManager.ResetReplacementsForTesting,
                Load = CrewReservationManager.LoadCrewReplacements,
                Spec = () => new FieldSpec(typeof(CrewReservationManager)),
            },
            new StoreCase
            {
                Name = "RewindVesselHold", Store = typeof(RewindVesselHold),
                Save = n => RewindVesselHold.SaveInto(n), Reset = RewindVesselHold.ResetForTesting,
                Load = n =>
                {
                    RewindVesselHold.Replace(RewindVesselHold.LoadFrom(n), "round-trip test");
                    RewindVesselHold.ReplaceRevertLaunches(
                        RewindVesselHold.LoadRevertLaunchesFrom(n), "round-trip test");
                },
                Spec = () => new FieldSpec(typeof(RewindVesselHold)),
                NestedSpecs = () => new[]
                {
                    new FieldSpec(typeof(RewindVesselHold.Hold)).Fill("Snapshot", () => VesselNode())
                        .Fill("Beside", () => new List<CapturedWorldVessel> { RewindVesselHold.PlaceOf(BesideNode()) })
                        .NotPersisted("whether the hold misses parts of this install, asked again by every scan", "WaitsForParts")
                        .NotPersisted("a mark for the one load that brings the hold over: written by the splice alone, never by a game save", "InLandedSave", "Carried"),
                    new FieldSpec(typeof(ReFlyHoldEntry))
                        .NotPersisted("read only while new entries are merged with the chain holds", "LaterDamage"),
                },
            },
            new StoreCase
            {
                Name = "LedgerHeldWindow", Store = typeof(LedgerHeldWindow),
                Save = LedgerHeldWindow.SaveInto, Reset = LedgerHeldWindow.ResetForTesting,
                Load = n => LedgerHeldWindow.InstallAfterLoad(0, LedgerHeldWindow.ReadSaved(n), "round-trip test"),
                Spec = () => new FieldSpec(typeof(LedgerHeldWindow)),
            },
            new StoreCase
            {
                Name = "PlaybackScopeTracker", Store = typeof(PlaybackScopeTracker),
                Save = PlaybackScopeTracker.SaveInto, Reset = PlaybackScopeTracker.ResetForTesting,
                Load = n => PlaybackScopeTracker.InstallFromSave(n, "round-trip test"),
                Spec = () => new FieldSpec(typeof(PlaybackScopeTracker)),
            },
            new StoreCase
            {
                Name = "RemovedReplayFlags", Store = typeof(RemovedReplayFlags),
                Save = n => RemovedReplayFlags.SaveInto(n), Reset = RemovedReplayFlags.ResetForTesting,
                Load = n => RemovedReplayFlags.Replace(RemovedReplayFlags.LoadFrom(n), "round-trip test"),
                Spec = () => new FieldSpec(typeof(RemovedReplayFlags))
                    .NotPersisted("re-entry guard held only for the length of a Die() call", "parsekRemovalDepth"),
                NestedSpecs = () => new[] { new FieldSpec(typeof(RemovedReplayFlags.Tombstone)) },
            },
            new StoreCase
            {
                Name = "ShipyardBuilds", Store = typeof(ShipyardBuilds),
                Save = ShipyardBuilds.SaveInto, Reset = ShipyardBuilds.Forget,
                Load = n => ShipyardBuilds.LoadFrom(n, "round-trip test"),
                Spec = () => new FieldSpec(typeof(ShipyardBuilds))
                    .NotPersisted("the craft on its way onto its dock, a few frames", "attachingGuid"),
                NestedSpecs = () => new[]
                {
                    new FieldSpec(typeof(ShipyardBuild))
                        // Not in the save: a loaded build always waits for its first change.
                        .Fill("StartTried", () => true),
                },
            },
            new StoreCase
            {
                Name = "AwayDriveLog", Store = typeof(AwayDriveLog),
                Save = n => AwayDriveLog.SaveInto(n), Reset = AwayDriveLog.ResetForTesting,
                Load = n => AwayDriveLog.Replace(AwayDriveLog.LoadFrom(n), AwayDriveLog.LoadOrdersFrom(n), "round-trip test"),
                Spec = () => new FieldSpec(typeof(AwayDriveLog)),
                NestedSpecs = () => new[]
                {
                    new FieldSpec(typeof(AwayDrive))
                        .NotPersisted("a load keeps the newest point as it is and starts a new stretch", "last", "lastDistance"),
                    new FieldSpec(typeof(AwayDrivePoint)),
                    new FieldSpec(typeof(AwayDriveOrderChange)),
                },
            },
            new StoreCase
            {
                Name = "RescueAcceptDeferrals", Store = typeof(RescueAcceptDeferrals),
                Save = n => RescueAcceptDeferrals.SaveInto(n), Reset = RescueAcceptDeferrals.ResetForTesting,
                Load = n => RescueAcceptDeferrals.Replace(RescueAcceptDeferrals.LoadFrom(n), "round-trip test"),
                // The codec keeps only contract guids, in their canonical form.
                Spec = () => new FieldSpec(typeof(RescueAcceptDeferrals))
                    .Fill("pending", () => new List<string>
                    {
                        "e8ba5ea6-570c-4b7f-99b4-44c9dee51030", "0c1d2e3f-4a5b-4c6d-8e7f-901234567890",
                    }),
            },
            new StoreCase
            {
                Name = "AlarmShipLinks", Store = typeof(AlarmShipLinks),
                Save = n => AlarmShipLinks.SaveInto(n), Reset = AlarmShipLinks.ResetForTesting,
                Load = n => AlarmShipLinks.Replace(AlarmShipLinks.LoadFrom(n), "round-trip test"),
                Spec = () => new FieldSpec(typeof(AlarmShipLinks))
                    .NotPersisted("the tick's own counters, new with every load", "missingTicks", "lastTickRealtime"),
                // The codec keeps only launch guids, in their normalized "N" form.
                NestedSpecs = () => new[]
                {
                    new FieldSpec(typeof(AlarmShip)).Fill("Guid", () => "e8ba5ea6570c4b7f99b444c9dee51030"),
                },
            },
            new StoreCase
            {
                Name = "DamagedShips", Store = typeof(DamagedShips),
                Save = n => DamagedShips.SaveInto(n), Reset = DamagedShips.ResetForTesting,
                Load = n => DamagedShips.Replace(DamagedShips.LoadFrom(n), "round-trip test"),
                Spec = () => new FieldSpec(typeof(DamagedShips)),
                NestedSpecs = () => new[]
                {
                    new FieldSpec(typeof(DamagedShip))
                        .Fill("Guid", () => "e8ba5ea6570c4b7f99b444c9dee51030")
                        .NotPersisted("log text of the flight that saw it", "Source")
                        .NotPersisted("a later stay in flight measures its own ships", "Cause"),
                },
            },
            new StoreCase
            {
                Name = "UnrecordedDepartures", Store = typeof(UnrecordedDepartures),
                Save = n => UnrecordedDepartures.SaveInto(n), Reset = UnrecordedDepartures.ResetForTesting,
                Load = n => UnrecordedDepartures.Replace(UnrecordedDepartures.LoadFrom(n),
                    UnrecordedDepartures.LoadAbsorptionsFrom(n), "round-trip test"),
                Spec = () => new FieldSpec(typeof(UnrecordedDepartures))
                    .NotPersisted("a stock revert's targets: the departures at the flight entry and at the fresh launch, "
                        + "memory only like the ledger's flight entry rows", "flightEntrySnapshot", "prelaunchSnapshot"),
                // The codec keeps only launch guids, in their normalized "N" form.
                NestedSpecs = () => new[]
                {
                    new FieldSpec(typeof(UnrecordedDepartures.Entry))
                        .Fill("Guid", () => "e8ba5ea6570c4b7f99b444c9dee51030"),
                    new FieldSpec(typeof(UnrecordedDepartures.Absorption))
                        .Fill("Guid", () => "0c1d2e3f4a5b4c6d8e7f901234567890"),
                },
            },
            new StoreCase
            {
                Name = "RestoredWorldCarry", Store = typeof(RestoredWorldCarry),
                Save = n => RestoredWorldCarry.SaveInto(n), Reset = RestoredWorldCarry.ResetForTesting,
                Load = n =>
                {
                    RestoredWorldCarry.LoadFrom(n, out var k, out var c, out int skipped);
                    RestoredWorldCarry.Replace(k, c, "round-trip test");
                },
                // The codec writes each node under its fixed child name (KERBAL / SCIENCECLUSTER).
                Spec = () => new FieldSpec(typeof(RestoredWorldCarry))
                    .Fill("kerbals", () => new Dictionary<string, ConfigNode>(StringComparer.Ordinal)
                    {
                        { "Valentina Kerman", CarryNode(RestoredWorldCarry.KerbalNodeName, "Valentina Kerman") },
                        { "Bill Kerman", CarryNode(RestoredWorldCarry.KerbalNodeName, "Bill Kerman") },
                    })
                    .Fill("clusters", () => new Dictionary<ClusterStationKey, ConfigNode>
                    {
                        { new ClusterStationKey(2708531065u, new Guid("6f1c2d3e4a5b4c6d8e7f901234567890")),
                            CarryNode(GroundScienceClusterCopy.ClusterNodeName, "2708531065") },
                        { new ClusterStationKey(2708531065u, new Guid("0a1b2c3d4e5f40718293a4b5c6d7e8f9")),
                            CarryNode(GroundScienceClusterCopy.ClusterNodeName, "2708531065b") },
                        { new ClusterStationKey(41u, Guid.Empty), CarryNode(GroundScienceClusterCopy.ClusterNodeName, "41") },
                    }),
            },
            new StoreCase
            {
                Name = "StockShadowTakeBack", Store = typeof(StockShadowTakeBack),
                Save = StockShadowTakeBack.SaveInto, Reset = StockShadowTakeBack.ResetForTesting,
                Load = n => StockShadowTakeBack.LoadFrom(n, "round-trip test"),
                Spec = () => new FieldSpec(typeof(StockShadowTakeBack)),
            },
            new StoreCase
            {
                Name = "CareerSettingsLock", Store = typeof(CareerSettingsLock),
                Save = CareerSettingsLock.SaveInto, Reset = CareerSettingsLock.ResetForTesting,
                Load = n => CareerSettingsLock.LoadFrom(n, "round-trip test"),
                Spec = () => new FieldSpec(typeof(CareerSettingsLock)),
            },
            new StoreCase
            {
                Name = "StockPoolReference", Store = typeof(StockPoolReference),
                Save = StockPoolReference.SaveTo, Reset = StockPoolReference.ResetForTesting,
                Load = n => StockPoolReference.LoadFrom(n, "round-trip test"),
                Spec = () => new FieldSpec(typeof(StockPoolReference)),
            },
            new StoreCase
            {
                // OnSave's layout: the events node (events, contract snapshots, science subjects)
                // and a BASELINES node of one PARSEK_BASELINE per baseline, both read back by
                // the cold load from GAME_STATE.
                Name = "GameStateStore", Store = typeof(GameStateStore),
                Save = n =>
                {
                    n.AddNode(GameStateStore.BuildEventsNode(null).Root);
                    var baselinesNode = n.AddNode(ParsekScenario.BaselinesNodeName);
                    foreach (GameStateBaseline b in GameStateStore.Baselines)
                        baselinesNode.AddNode(GameStateStore.BuildBaselineNode(b));
                },
                Reset = GameStateStore.ResetForTesting,
                Load = n =>
                {
                    Assert.True(GameStateStore.LoadEventsFromSaveNode(n.GetNode(GameStateStore.EventsNodeName)));
                    Assert.True(GameStateStore.LoadBaselinesFromSaveNode(n.GetNode(ParsekScenario.BaselinesNodeName)));
                },
                Spec = () => new FieldSpec(typeof(GameStateStore))
                    .Derived("once-per-folder load guard; the load itself sets it", "initialLoadDone", "lastSaveFolder")
                    .Derived("test-only logging switch", "SuppressLogging")
                    .NotPersisted("what this process last wrote to each mirror file; a write-skip cache, cleared by a Cold load", "lastMirrorWrites")
                    .Fill("unreadableEventNodes", () => new List<ConfigNode> { UnreadableEventNode("a"), UnreadableEventNode("b") })
                    .Compare("baselines", CompareBaselines),
                NestedSpecs = ScenarioRecordSaveRoundTripTests.Specs,
            },
            new StoreCase
            {
                // OnSave writes the milestones node plus one MILESTONE_STATE per milestone on the
                // scenario node; the load reads the node and then RestoreMutableState, so a lost
                // replay index in either half reds.
                Name = "MilestoneStore", Store = typeof(MilestoneStore),
                Save = n =>
                {
                    n.AddNode(MilestoneStore.BuildMilestonesNode());
                    MilestoneStore.SaveMutableState(n);
                },
                Reset = MilestoneStore.ResetForTesting,
                Load = n =>
                {
                    Assert.True(MilestoneStore.LoadMilestonesFromSaveNode(n.GetNode(MilestoneStore.MilestonesNodeName)));
                    MilestoneStore.RestoreMutableState(n);
                },
                Spec = () => new FieldSpec(typeof(MilestoneStore))
                    .Derived("once-per-folder load guard; the load itself sets it", "initialLoadDone", "lastSaveFolder")
                    .Derived("held only when a newer build wrote the node (SaveFormatHoldTests); a filled hold "
                        + "would replace the milestones this round-trip writes",
                        "heldNewerMilestonesNode", "heldNewerMutableStateNodes")
                    .Fill("heldNewerMilestonesNode", () => null)
                    .Fill("heldNewerMutableStateNodes", () => null),
                NestedSpecs = ScenarioRecordSaveRoundTripTests.Specs,
            },
            new StoreCase
            {
                // The install-wide settings file: saved to a temp file, forgotten, re-read.
                Name = "ParsekSettingsPersistence", Store = typeof(ParsekSettingsPersistence),
                Save = n => SaveSettingsFile(),
                Reset = ParsekSettingsPersistence.ForgetLoadedStateForTesting,
                Load = n => ParsekSettingsPersistence.LoadIfNeeded(),
                Spec = () => new FieldSpec(typeof(ParsekSettingsPersistence))
                    .Derived("test-only redirect of the file location", "filePathOverrideForTesting")
                    .Derived("load latch; the load itself sets it", "loaded")
                    .Fill("storedSamplingDensity", () => (int?)2)
                    .Fill("storedGhostAudioVolume", () => (float?)0.75f),
            },
        };

        /// <summary>A game-state event of a type id no build defines: kept verbatim by the store.</summary>
        internal static ConfigNode UnreadableEventNode(string tag)
        {
            var n = new ConfigNode("GAME_STATE_EVENT");
            n.AddValue("ut", "12.5");
            n.AddValue("type", "9999");
            n.AddValue("futureKey", "future-" + tag);
            return n;
        }

        /// <summary>The load sorts baselines by UT; compare by saved form in that order.</summary>
        private static string CompareBaselines(object written, object read)
        {
            Func<object, List<string>> forms = list => ((IEnumerable<GameStateBaseline>)list)
                .OrderBy(b => b.ut)
                .Select(b => GameStateStore.BuildBaselineNode(b).ToString())
                .ToList();
            List<string> a = forms(written), b2 = forms(read);
            if (a.Count != b2.Count) return "wrote " + a.Count + " baselines, read " + b2.Count;
            for (int i = 0; i < a.Count; i++)
                if (a[i] != b2[i]) return "baseline " + i + " saved form differs after load";
            return null;
        }

        /// <summary>A carried kerbal or cluster node, named as the codec writes it.</summary>
        private static ConfigNode CarryNode(string nodeName, string id)
        {
            var n = new ConfigNode(nodeName);
            n.AddValue("name", id);
            n.AddValue("totalScienceGenerated", "12.5");
            return n;
        }

        /// <summary>A held vessel's snapshot is saved as a VESSEL child and read back by that name.</summary>
        private static ConfigNode BesideNode()
        {
            var n = new ConfigNode("VESSEL");
            n.AddValue("persistentId", "77");
            n.AddValue("pid", "77777777777777777777777777777777");
            n.AddValue("sit", "LANDED");
            n.AddValue("lat", "1.5");
            n.AddValue("lon", "-70.25");
            n.AddValue("rot", "0,0,0,1");
            n.AddNode("ORBIT").AddValue("REF", "1");
            return n;
        }

        private static ConfigNode VesselNode()
        {
            var n = new ConfigNode(RewindVesselHold.SnapshotNodeName);
            n.AddValue("pid", Guid.NewGuid().ToString("N"));
            n.AddValue("name", "Held Ship");
            return n;
        }

        /// <summary>Link rows are keyed by their own normalized launch guid.</summary>
        private static Dictionary<string, VesselIdentityLink> KeyedLinks()
        {
            var d = new Dictionary<string, VesselIdentityLink>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < 2; i++)
            {
                string from = new Guid(0x100 + i, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10).ToString("N");
                string to = new Guid(0x200 + i, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10).ToString("N");
                d[from] = new VesselIdentityLink { Guid = from, ToGuid = to, Kind = (VesselIdentityLinkKind)(i + 1) };
            }
            return d;
        }

        /// <summary>Dock-absorb rows are keyed by the absorbed root part uid and carry a launch guid.</summary>
        private static Dictionary<uint, DockAbsorbRow> KeyedDockAbsorbs()
        {
            var d = new Dictionary<uint, DockAbsorbRow>();
            for (uint i = 0; i < 2; i++)
                d[7000 + i] = new DockAbsorbRow
                {
                    RootPartUId = 7000 + i,
                    Guid = new Guid(0x300 + (int)i, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10).ToString("N"),
                };
            return d;
        }

        /// <summary>Covered types this class reaches through a store's fields rather than as a store of their own.</summary>
        private static readonly Dictionary<Type, Type> ReachedThrough = new Dictionary<Type, Type>
        {
            [typeof(Mission)] = typeof(MissionStore),
            [typeof(ReFlyInvokeHold)] = typeof(RewindVesselHold), // Hold.Entry, via SaveEntry / LoadEntry
        };

        [Fact]
        public void EveryCoveredType_IsExercisedByAStoreCase()
        {
            // The coverage gate only sees the attribute; this keeps each attribute honest.
            var stores = new HashSet<Type>(Stores.Select(s => s.Store));
            var unexercised = typeof(StoreSaveRoundTripTests)
                .GetCustomAttributes(typeof(SaveRoundTripCoversAttribute), false)
                .Cast<SaveRoundTripCoversAttribute>()
                .Select(a => a.Type)
                .Where(t => !stores.Contains(t)
                    && !(ReachedThrough.TryGetValue(t, out Type via) && stores.Contains(via)))
                .Select(t => t.Name)
                .ToList();
            Assert.True(unexercised.Count == 0,
                "[SaveRoundTripCovers] names type(s) no StoreCase exercises: " + string.Join(", ", unexercised));
        }

        public static IEnumerable<object[]> AllStores() => Stores.Select(s => new object[] { s });

        [Theory]
        [MemberData(nameof(AllStores))]
        public void Store_RoundTripsEveryStaticField(StoreCase c)
        {
            FieldRoundTrip.UnderCommaCulture(() =>
            {
                FieldSpec spec = c.Spec();
                var rt = new FieldRoundTrip(new[] { spec }.Concat(c.NestedSpecs()));
                StaticRoundTrip.Fill(c.Store, rt, spec);
                Dictionary<string, object> written = StaticRoundTrip.Capture(c.Store);

                var node = new ConfigNode("PARSEK");
                c.Save(node);
                c.Reset();
                c.Load(node);

                List<string> problems = StaticRoundTrip.Diff(c.Store, written, rt, spec);
                Assert.True(problems.Count == 0, FieldRoundTrip.Report(c.Name, problems));
            });
        }
    }
}
