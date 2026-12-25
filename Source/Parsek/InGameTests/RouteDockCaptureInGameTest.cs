using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using Parsek.Logistics;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The self-provisioning DOCKING-PORT sibling of
    /// <see cref="GrappleCaptureInGameTest"/>, and the machinery that makes the
    /// roadmap's Tier B supply-route subjects (autotest-roadmap.md, "The
    /// supply-route coverage program", items 4-8) producible WITHOUT a manual
    /// flight.
    ///
    /// <para><b>Shape, shared by every cell.</b> Spawn a <c>dockingPort2</c>
    /// through the production spawn path and couple it into the ACTIVE vessel
    /// pre-recording (the claw cell's move, so the transport gains a real
    /// docking node without touching the committed craft). Spawn a PARTNER rig
    /// - a <c>dockingPort2</c> root plus, per cell, an LF tank and a cargo
    /// container, assembled by pre-recording couples so it is ONE vessel with
    /// ONE pid. Record. Couple the partner port into the transport port: both
    /// endpoints carry <c>ModuleDockingNode</c>, so
    /// <see cref="ConnectionProducerClassifier"/> stamps
    /// <see cref="RouteConnectionKind.DockingPort"/> on the REAL
    /// <c>onPartCouple</c> and a live <c>RouteConnectionWindow</c> is captured.
    /// Move cargo while docked. Undock through <c>Part.Undock</c>, which fires
    /// the real <c>onVesselsUndocking</c> split and completes the window.</para>
    ///
    /// <para><b>Why the classifier is satisfied without the docking FSM.</b>
    /// <c>ConnectionProducerClassifier.Classify</c> returns
    /// <c>DockingPort</c> iff BOTH event parts carry a
    /// <c>ModuleDockingNode</c>; it never consults the FSM state. So the
    /// residual here is the same one the claw cell records: the stock capture
    /// FSM (magnetic acquire, <c>ModuleDockingNode</c>'s own DOCKEDVESSEL
    /// bookkeeping and its synthetic joint) is NOT exercised - everything
    /// Parsek-side is.</para>
    ///
    /// <para><b>KSP fact that shaped the drift cell.</b> <c>Part.Couple</c>
    /// fires <c>onPartCouple</c> UNCONDITIONALLY and destroys the absorbed
    /// vessel (decompiled <c>Part.Couple</c>, KSP 1.12.5), so ANY second
    /// couple inside an open docked window opens a SECOND route window whose
    /// transport pid set already spans the partner - and the later undock then
    /// fails its disjoint-set verifier instead of completing. Real EVA
    /// construction does NOT go through <c>Part.Couple</c>: the attach path is
    /// <c>EVAConstructionModeEditor.AttachPart</c> -> <c>Part.OnAttachFlight(parent)</c>,
    /// which sets <c>parent</c> / <c>vessel</c> and adds the part to
    /// <c>vessel.Parts</c> with NO coupling event. The drift cell therefore
    /// drives <c>OnAttachFlight</c> - the production primitive - which is both
    /// the faithful subject and the only one that leaves the window
    /// completable.</para>
    ///
    /// <para><b>Second KSP fact, and it decides the round-trip assertion.</b>
    /// <c>Part.Undock</c> builds a brand-new <c>Vessel</c> component on the
    /// split half, whose <c>persistentId</c> starts at 0, so
    /// <c>Vessel.Initialize</c> stamps a FRESH
    /// <c>FlightGlobals.GetUniquepersistentId()</c> on it (decompiled, KSP
    /// 1.12.5). Re-docking the same physical partner therefore produces a
    /// window with a DIFFERENT <c>TransferTargetVesselPid</c>. The round-trip
    /// cell asserts sameness on the endpoint PART pids, which do survive the
    /// split, and logs both vessel pids so the first flight records the
    /// change.</para>
    ///
    /// <para><b>Third KSP/Parsek fact, and FLIGHT 1 FOUND IT THE HARD WAY: the
    /// partner rig MUST be trackable.</b> <c>ParsekFlight.DeferredUndockBranch</c>
    /// filters the backgrounded half through
    /// <c>ParsekFlight.IsTrackableVessel</c> - true only for
    /// <c>VesselType.SpaceObject</c>, an EVA kerbal, or a vessel carrying at
    /// least one part with a <c>ModuleCommand</c> (crewed pod or probe core).
    /// An untrackable half logs
    /// <c>"DeferredUndockBranch: vessel pid=... is not trackable (debris),
    /// resuming recording"</c>, resumes the split recorder and returns, so
    /// <c>CreateSplitBranch</c> never runs and
    /// <c>RouteProofCapture.TryCompleteLatestRouteConnectionWindow</c> - which
    /// lives INSIDE it - is never reached. The window then stays open forever.
    /// Flight 1 (2026-09-01_2206) authored the rig as port + tank + container,
    /// with no command part, and all five capture cells failed on exactly that:
    /// the couple, the <c>DockingPort</c> classification, the window capture and
    /// the cargo moves all worked, and the undock-completion wait timed out.
    /// Every rig is therefore rooted on a <c>probeCoreOcto2.v2</c>; the docking
    /// port, tank and container hang off it as children, which is also what the
    /// operator's rover looked like. THIS IS A STANDING REQUIREMENT FOR ANY
    /// FUTURE SELF-PROVISIONED UNDOCK SUBJECT, not a detail of this file: an
    /// undock that produces debris produces no branch and no window
    /// completion.</para>
    ///
    /// <para><b>Which part is coupled, and which is the vessel root.</b> They
    /// are deliberately DIFFERENT. The rig's vessel root is the probe core (so
    /// the split half is trackable and reads as a real craft), while the part
    /// that is coupled and later undocked is the docking PORT.
    /// <c>Part.Couple</c> begins with <c>SetHierarchyRoot(this)</c>, which
    /// re-roots the coupling part's own subtree at itself, so coupling a CHILD
    /// port is well-defined and carries the whole rig across. The undock passes
    /// the probe core's <c>flightID</c> as
    /// <c>DockedVesselInfo.rootPartUId</c>, which is what stock's DOCKEDVESSEL
    /// bookkeeping does, so the split half re-roots at the command part; if
    /// that lookup ever fails, <c>Part.Undock</c> falls back to rooting at the
    /// undocked part itself and the rig is STILL trackable, because the probe
    /// core rides along as a descendant either way.</para>
    ///
    /// <para><b>Isolation.</b> Isolated tier only, every cell: they spawn
    /// vessels, mutate the ACTIVE vessel's part tree and resources, and drive
    /// live recordings. Everything is torn down in <c>finally</c>; the
    /// per-test baseline quickload is the outer net.</para>
    /// </summary>
    public sealed partial class RouteDockCaptureInGameTest
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        // THE TRACKABILITY PART, and it is load-bearing rather than decorative -
        // see the class remarks. `ParsekFlight.IsTrackableVessel` admits a
        // vessel only when it is a SpaceObject, an EVA kerbal, or carries a
        // part with a `ModuleCommand`; without one the undocked half is debris,
        // `DeferredUndockBranch` returns before `CreateSplitBranch`, and the
        // route window never completes. `probeCoreOcto2.v2` is the same probe
        // core the committed `logi-cargo-pad` rig is rooted on, so its presence
        // in `PartLoader` is already proven on this host.
        private const string CommandPartName = "probeCoreOcto2.v2";
        private const string DockPortPartName = "dockingPort2";
        private const string TankPartName = "fuelTank";
        private const string ContainerPartName = "smallCargoContainer";
        // Resource-less by design: a drift part carrying a RESOURCE node would
        // show up as an endpoint resource GAIN across the window and read as a
        // phantom delivery, which is the opposite of what B6 pins.
        private const string DriftPartName = "strutOcto";

        private const string TransferResourceName = "LiquidFuel";
        private const double RequestedTransferUnits = 20.0;

        // Along-track / along-parallel spawn offsets, in the claw cell's proven
        // 15 m spacing (its two fixtures sat at +30 m and +45 m and both
        // settled in 76 frames on the pad host, and flight 1 measured the same
        // here for seven spawns). The transport's own docking port sits
        // closest; each partner part gets its own slot so no two spawns overlap
        // a hull. Four slots per rig, in build order: command core, docking
        // port, tank, container.
        private const double TransportPortOffsetMeters = 20.0;
        private static readonly double[] PartnerAOffsetsMeters = { 35.0, 50.0, 65.0, 80.0 };
        private static readonly double[] PartnerBOffsetsMeters = { 95.0, 110.0, 125.0, 140.0 };
        private const double DriftPartOffsetMeters = 155.0;

        private const float SpawnLoadTimeoutSeconds = 30f;
        private const float RecordingStartTimeoutSeconds = 5f;
        private const float CoupleEventTimeoutSeconds = 15f;
        private const float UndockEventTimeoutSeconds = 15f;
        private const int SettleFrames = 3;

        private const string IsolatedOnlyBatchSkipReason =
            "Isolated-run only - spawns vessels, couples docking ports into the ACTIVE vessel, moves " +
            "resources and cargo between live parts, and drives a live recording. Use Run All + " +
            "Isolated or the row play button in a disposable FLIGHT session; the baseline quickload " +
            "restores the active vessel afterwards.";

        // ==================================================================
        // (a) B5 delivery half
        // ==================================================================

        [InGameTest(Category = "RouteDockCapture", Scene = GameScenes.FLIGHT,
            AllowBatchExecution = false,
            RestoreBatchFlightBaselineAfterExecution = true,
            BatchSkipReason = IsolatedOnlyBatchSkipReason,
            Description = "Tier B item 5 (delivery half), self-provisioned: couples a spawned dockingPort2 " +
                "partner rig into a dockingPort2 attached to the active vessel during a live recording, " +
                "moves LiquidFuel transport->partner AND stores a stock cargo item transport->partner while " +
                "docked, then undocks. Asserts the live onPartCouple stamps kind=DockingPort, the route " +
                "window completes on the real onVesselsUndocking split, and BOTH delivery manifests (resource " +
                "+ inventory) carry what was moved")]
        public IEnumerator DockCapture_LiveRecordedDockingPortCouple_StampsDockingPortWindowWithDelivery()
        {
            var ctx = new CellContext("delivery");
            IEnumerator pre = ctx.Begin();
            while (pre.MoveNext()) yield return pre.Current;

            try
            {
                IEnumerator port = ctx.AttachTransportDockPort();
                while (port.MoveNext()) yield return port.Current;

                var rig = new PartnerRig("A");
                IEnumerator build = ctx.BuildPartnerRig(
                    rig, PartnerAOffsetsMeters, withTank: true, withContainer: true);
                while (build.MoveNext()) yield return build.Current;

                // The partner tank spawns FULL from its prefab; drain the
                // delivered resource so the endpoint has free capacity for it.
                ctx.SetResourceAmount(rig.Tank, TransferResourceName, 0.0);

                IEnumerator rec = ctx.StartRecordingAndWait();
                while (rec.MoveNext()) yield return rec.Current;

                IEnumerator dock = ctx.CoupleAndAwaitWindow(rig);
                while (dock.MoveNext()) yield return dock.Current;

                double lfMoved = ctx.TransferResource(
                    ctx.TransportTank, rig.Tank, TransferResourceName, RequestedTransferUnits);
                InGameAssert.IsGreaterThan(lfMoved, 0.0,
                    "the transport must be able to move " + TransferResourceName +
                    " into the drained partner tank (source amount / destination capacity)");

                string storedHash = ctx.MoveOneStoredCargoItem(
                    fromEndpointSide: false, rig: rig, out string moveSkipReason);
                if (storedHash == null)
                    InGameAssert.Skip(moveSkipReason);

                yield return null;
                yield return null;

                IEnumerator undock = ctx.UndockAndAwaitCompletion(rig);
                while (undock.MoveNext()) yield return undock.Current;

                RouteConnectionWindow window = ctx.Windows[0];
                InGameAssert.AreEqual(RouteConnectionKind.DockingPort, window.TransferKind,
                    "the live port-to-port window must be stamped DockingPort");
                InGameAssert.IsTrue(window.IsComplete,
                    "the window must be complete after the undock split");

                Dictionary<string, double> deliveredRes =
                    RouteAnalysisEngine.BuildResourceDeliveryManifest(
                        window, ctx.WindowRecordingId, RouteAnalysisLogMode.Diagnostic);
                InGameAssert.IsTrue(
                    deliveredRes != null && deliveredRes.ContainsKey(TransferResourceName),
                    "the delivery manifest must carry " + TransferResourceName +
                    " (moved=" + lfMoved.ToString("F2", IC) + ")");
                InGameAssert.ApproxEqual(lfMoved, deliveredRes[TransferResourceName], 0.5,
                    "the delivered " + TransferResourceName +
                    " must match the amount actually moved across the window");

                List<InventoryPayloadItem> deliveredInv =
                    RouteAnalysisEngine.BuildInventoryDeliveryManifest(window);
                InGameAssert.IsTrue(
                    deliveredInv != null && ContainsHash(deliveredInv, storedHash),
                    "the inventory delivery manifest must carry the stored cargo item moved across " +
                    "the window (hash=" + storedHash + ")");

                ctx.RunAnalysisAndPass(
                    completeWindows: 1,
                    kind: window.TransferKind,
                    deliveryResources: deliveredRes.Count,
                    deliveryInventory: deliveredInv.Count,
                    pickupResources: 0,
                    pickupInventory: 0,
                    detail: "lfMoved=" + lfMoved.ToString("F2", IC) + ";item=" + storedHash);
            }
            finally
            {
                ctx.Teardown();
            }
        }

        // ==================================================================
        // (b) B5 pickup + mixed direction
        // ==================================================================

        [InGameTest(Category = "RouteDockCapture", Scene = GameScenes.FLIGHT,
            AllowBatchExecution = false,
            RestoreBatchFlightBaselineAfterExecution = true,
            BatchSkipReason = IsolatedOnlyBatchSkipReason,
            Description = "Tier B item 5 (pickup + mixed half), self-provisioned: one docked window that " +
                "moves LiquidFuel partner->transport (pickup) AND a stock cargo item transport->partner " +
                "(delivery). Asserts BOTH the load manifest and the delivery manifest are populated off the " +
                "same completed window - the mixed-direction shape no committed fixture carries")]
        public IEnumerator DockCapture_PickupAndMixedDirection_ManifestsBothWays()
        {
            var ctx = new CellContext("mixed");
            IEnumerator pre = ctx.Begin();
            while (pre.MoveNext()) yield return pre.Current;

            try
            {
                IEnumerator port = ctx.AttachTransportDockPort();
                while (port.MoveNext()) yield return port.Current;

                var rig = new PartnerRig("A");
                IEnumerator build = ctx.BuildPartnerRig(
                    rig, PartnerAOffsetsMeters, withTank: true, withContainer: true);
                while (build.MoveNext()) yield return build.Current;

                // Pickup direction: the partner keeps its full prefab tank and
                // the TRANSPORT supplies the free capacity (the committed rig
                // ships a partially filled tank, which is exactly the shape
                // build_logi_craft.py's L3 property guarantees).
                IEnumerator rec = ctx.StartRecordingAndWait();
                while (rec.MoveNext()) yield return rec.Current;

                IEnumerator dock = ctx.CoupleAndAwaitWindow(rig);
                while (dock.MoveNext()) yield return dock.Current;

                double lfPicked = ctx.TransferResource(
                    rig.Tank, ctx.TransportTank, TransferResourceName, RequestedTransferUnits);
                InGameAssert.IsGreaterThan(lfPicked, 0.0,
                    "the partner must be able to move " + TransferResourceName +
                    " onto the transport (the committed rig's tank ships partially filled)");

                string storedHash = ctx.MoveOneStoredCargoItem(
                    fromEndpointSide: false, rig: rig, out string moveSkipReason);
                if (storedHash == null)
                    InGameAssert.Skip(moveSkipReason);

                yield return null;
                yield return null;

                IEnumerator undock = ctx.UndockAndAwaitCompletion(rig);
                while (undock.MoveNext()) yield return undock.Current;

                RouteConnectionWindow window = ctx.Windows[0];
                Dictionary<string, double> loaded = RouteAnalysisEngine.BuildResourceLoadManifest(
                    window, ctx.WindowRecordingId, RouteAnalysisLogMode.Diagnostic);
                InGameAssert.IsTrue(
                    loaded != null && loaded.ContainsKey(TransferResourceName),
                    "the PICKUP (load) manifest must carry " + TransferResourceName);
                InGameAssert.ApproxEqual(lfPicked, loaded[TransferResourceName], 0.5,
                    "the picked-up " + TransferResourceName + " must match what was actually moved");

                List<InventoryPayloadItem> deliveredInv =
                    RouteAnalysisEngine.BuildInventoryDeliveryManifest(window);
                InGameAssert.IsTrue(
                    deliveredInv != null && ContainsHash(deliveredInv, storedHash),
                    "the DELIVERY manifest must carry the stored cargo item in the same window - " +
                    "that pairing IS the mixed-direction shape");

                ctx.RunAnalysisAndPass(
                    completeWindows: 1,
                    kind: window.TransferKind,
                    deliveryResources: 0,
                    deliveryInventory: deliveredInv.Count,
                    pickupResources: loaded.Count,
                    pickupInventory: 0,
                    detail: "mixed-direction;lfPicked=" + lfPicked.ToString("F2", IC)
                        + ";item=" + storedHash);
            }
            finally
            {
                ctx.Teardown();
            }
        }

        // ==================================================================
        // (c) B6 EVA-construction drift
        // ==================================================================

        [InGameTest(Category = "RouteDockCapture", Scene = GameScenes.FLIGHT,
            AllowBatchExecution = false,
            RestoreBatchFlightBaselineAfterExecution = true,
            BatchSkipReason = IsolatedOnlyBatchSkipReason,
            Description = "Tier B item 6, self-provisioned: attaches a third part to the PARTNER's exterior " +
                "mid-window through Part.OnAttachFlight - the primitive stock EVA construction actually " +
                "uses, which fires no onPartCouple - then undocks. Asserts the 'Route window part-set drift " +
                "on undock' warning fires (its first firing outside unit tests), the window still completes, " +
                "and the moved part appears in NO manifest: the documented contract")]
        public IEnumerator DockCapture_EvaConstructionDrift_WarnsButRouteStillBuilds()
        {
            var ctx = new CellContext("drift");
            IEnumerator pre = ctx.Begin();
            while (pre.MoveNext()) yield return pre.Current;

            try
            {
                if (PrefabPart(DriftPartName) == null)
                    InGameAssert.Skip("Drift prefab '" + DriftPartName + "' not in PartLoader");

                IEnumerator port = ctx.AttachTransportDockPort();
                while (port.MoveNext()) yield return port.Current;

                var rig = new PartnerRig("A");
                IEnumerator build = ctx.BuildPartnerRig(
                    rig, PartnerAOffsetsMeters, withTank: true, withContainer: false);
                while (build.MoveNext()) yield return build.Current;

                IEnumerator rec = ctx.StartRecordingAndWait();
                while (rec.MoveNext()) yield return rec.Current;

                IEnumerator dock = ctx.CoupleAndAwaitWindow(rig);
                while (dock.MoveNext()) yield return dock.Current;

                // The EVA-construction attach: a spawned part is re-homed onto
                // the PARTNER's subtree via the production primitive. No
                // onPartCouple fires, so no second route window opens and the
                // pending window stays completable - see the class remarks.
                IEnumerator attach = ctx.AttachDriftPartTo(rig.Root);
                while (attach.MoveNext()) yield return attach.Current;
                uint driftPid = ctx.DriftPartPid;
                if (driftPid == 0u)
                    InGameAssert.Skip("The EVA-construction drift part never became live; nothing to measure");

                int beforeUndock = ctx.CapturedCount;
                IEnumerator undock = ctx.UndockAndAwaitCompletion(rig);
                while (undock.MoveNext()) yield return undock.Current;

                RouteConnectionWindow window = ctx.Windows[0];
                bool driftWarn = ctx.FindFrom(beforeUndock,
                    l => l.Contains("Route window part-set drift on undock"));
                bool inWindowPidSets =
                    (window.TransportPartPersistentIds != null
                        && window.TransportPartPersistentIds.Contains(driftPid))
                    || (window.EndpointPartPersistentIds != null
                        && window.EndpointPartPersistentIds.Contains(driftPid));

                string verdict = RouteDockCaptureMath.ClassifyDriftObservation(
                    driftWarn, window.IsComplete, inWindowPidSets);

                InGameAssert.IsTrue(window.IsComplete,
                    "the route window must still complete despite the part-set drift " +
                    "(the disjoint verifier passes; the warning is observational)");
                InGameAssert.IsTrue(driftWarn,
                    "the undock must emit 'Route window part-set drift on undock' - the warning path " +
                    "this cell exists to fire for the first time outside unit tests");
                InGameAssert.IsFalse(inWindowPidSets,
                    "the EVA-constructed part must appear in NEITHER recorded part-pid set, so it can " +
                    "carry no manifest term (pid=" + driftPid.ToString(IC) + ")");
                InGameAssert.AreEqual(
                    "drift-warned-window-complete-part-unmanifested", verdict,
                    "the documented drift contract did not hold end to end");

                ctx.RunAnalysisAndPass(
                    completeWindows: 1,
                    kind: window.TransferKind,
                    deliveryResources: 0,
                    deliveryInventory: 0,
                    pickupResources: 0,
                    pickupInventory: 0,
                    detail: verdict + ";driftPid=" + driftPid.ToString(IC));
            }
            finally
            {
                ctx.Teardown();
            }
        }

        // ==================================================================
        // (d) B7 multi-stop
        // ==================================================================

        [InGameTest(Category = "RouteDockCapture", Scene = GameScenes.FLIGHT,
            AllowBatchExecution = false,
            RestoreBatchFlightBaselineAfterExecution = true,
            BatchSkipReason = IsolatedOnlyBatchSkipReason,
            Description = "Tier B item 7, self-provisioned: two spawned partner rigs docked, delivered to and " +
                "undocked from IN TURN inside one recording tree. Asserts two COMPLETE windows ordered by " +
                "DockUT (they live on different dock-merged children of the same tree, which is what " +
                "AnalyzeTree's M4a collection walks) and pins the status + stop count the engine returns")]
        public IEnumerator DockCapture_TwoPartnersSequential_TwoWindowsOneRecording()
        {
            var ctx = new CellContext("multi-stop");
            IEnumerator pre = ctx.Begin();
            while (pre.MoveNext()) yield return pre.Current;

            try
            {
                IEnumerator port = ctx.AttachTransportDockPort();
                while (port.MoveNext()) yield return port.Current;

                var rigA = new PartnerRig("A");
                IEnumerator buildA = ctx.BuildPartnerRig(
                    rigA, PartnerAOffsetsMeters, withTank: true, withContainer: false);
                while (buildA.MoveNext()) yield return buildA.Current;
                ctx.SetResourceAmount(rigA.Tank, TransferResourceName, 0.0);

                var rigB = new PartnerRig("B");
                IEnumerator buildB = ctx.BuildPartnerRig(
                    rigB, PartnerBOffsetsMeters, withTank: true, withContainer: false);
                while (buildB.MoveNext()) yield return buildB.Current;
                ctx.SetResourceAmount(rigB.Tank, TransferResourceName, 0.0);

                IEnumerator rec = ctx.StartRecordingAndWait();
                while (rec.MoveNext()) yield return rec.Current;

                IEnumerator dockA = ctx.CoupleAndAwaitWindow(rigA);
                while (dockA.MoveNext()) yield return dockA.Current;
                double movedA = ctx.TransferResource(
                    ctx.TransportTank, rigA.Tank, TransferResourceName, RequestedTransferUnits);
                yield return null;
                IEnumerator undockA = ctx.UndockAndAwaitCompletion(rigA);
                while (undockA.MoveNext()) yield return undockA.Current;

                IEnumerator dockB = ctx.CoupleAndAwaitWindow(rigB);
                while (dockB.MoveNext()) yield return dockB.Current;
                double movedB = ctx.TransferResource(
                    ctx.TransportTank, rigB.Tank, TransferResourceName, RequestedTransferUnits);
                yield return null;
                IEnumerator undockB = ctx.UndockAndAwaitCompletion(rigB);
                while (undockB.MoveNext()) yield return undockB.Current;

                InGameAssert.AreEqual(2, ctx.Windows.Count,
                    "the run must carry exactly two route windows, one per partner");
                InGameAssert.IsTrue(ctx.Windows[0].IsComplete && ctx.Windows[1].IsComplete,
                    "both windows must be complete after their own undock");
                InGameAssert.IsTrue(ctx.Windows[1].DockUT > ctx.Windows[0].DockUT,
                    "the second stop's DockUT must strictly follow the first's - AnalyzeTree rejects " +
                    "MultipleConnectionWindows on a duplicate or non-finite DockUT");
                InGameAssert.AreNotEqual(
                    ctx.Windows[0].TransferTargetVesselPid, ctx.Windows[1].TransferTargetVesselPid,
                    "the two stops must name different endpoint vessels");
                InGameAssert.IsGreaterThan(movedA, 0.0, "stop A must have moved cargo");
                InGameAssert.IsGreaterThan(movedB, 0.0, "stop B must have moved cargo");

                ctx.RunAnalysisAndPass(
                    completeWindows: 2,
                    kind: ctx.Windows[0].TransferKind,
                    deliveryResources: ManifestCount(RouteAnalysisEngine.BuildResourceDeliveryManifest(
                        ctx.Windows[0], ctx.WindowRecordingId, RouteAnalysisLogMode.Diagnostic))
                        + ManifestCount(RouteAnalysisEngine.BuildResourceDeliveryManifest(
                        ctx.Windows[1], ctx.WindowRecordingId, RouteAnalysisLogMode.Diagnostic)),
                    deliveryInventory: 0,
                    pickupResources: 0,
                    pickupInventory: 0,
                    detail: "movedA=" + movedA.ToString("F2", IC)
                        + ";movedB=" + movedB.ToString("F2", IC));
            }
            finally
            {
                ctx.Teardown();
            }
        }

        // ==================================================================
        // (e) B8 round-trip pair
        // ==================================================================

        [InGameTest(Category = "RouteDockCapture", Scene = GameScenes.FLIGHT,
            AllowBatchExecution = false,
            RestoreBatchFlightBaselineAfterExecution = true,
            BatchSkipReason = IsolatedOnlyBatchSkipReason,
            Description = "Tier B item 8, self-provisioned: the SAME partner docked twice in one recording - " +
                "deliver on the first window, pick up on the second. Asserts two complete windows naming the " +
                "same PHYSICAL partner (on the endpoint PART pids - Part.Undock stamps a fresh vessel " +
                "persistentId on the split half, so the vessel pid legitimately differs between legs) with " +
                "OPPOSITE manifest directions (delivery then load), the round-trip shape")]
        public IEnumerator DockCapture_RoundTripPair_SamePartnerTwice()
        {
            var ctx = new CellContext("round-trip");
            IEnumerator pre = ctx.Begin();
            while (pre.MoveNext()) yield return pre.Current;

            try
            {
                IEnumerator port = ctx.AttachTransportDockPort();
                while (port.MoveNext()) yield return port.Current;

                var rig = new PartnerRig("A");
                IEnumerator build = ctx.BuildPartnerRig(
                    rig, PartnerAOffsetsMeters, withTank: true, withContainer: false);
                while (build.MoveNext()) yield return build.Current;
                // Half-empty so BOTH directions have somewhere to go.
                ctx.SetResourceAmountToHalf(rig.Tank, TransferResourceName);
                // PHYSICAL identity is the PART pid, not the vessel pid.
                // `Part.Undock` builds a brand-new Vessel component whose
                // persistentId defaults to 0, so `Vessel.Initialize` stamps a
                // FRESH `FlightGlobals.GetUniquepersistentId()` on the split
                // half (decompiled `Part.Undock` / `Vessel.Initialize`, KSP
                // 1.12.5). The second leg of a round trip therefore names a
                // DIFFERENT `TransferTargetVesselPid` than the first even
                // though it is the same physical craft - the part pids are
                // what survive the split.
                uint partnerRootPartPid = rig.Root.persistentId;

                IEnumerator rec = ctx.StartRecordingAndWait();
                while (rec.MoveNext()) yield return rec.Current;

                IEnumerator dock1 = ctx.CoupleAndAwaitWindow(rig);
                while (dock1.MoveNext()) yield return dock1.Current;
                double delivered = ctx.TransferResource(
                    ctx.TransportTank, rig.Tank, TransferResourceName, RequestedTransferUnits);
                yield return null;
                IEnumerator undock1 = ctx.UndockAndAwaitCompletion(rig);
                while (undock1.MoveNext()) yield return undock1.Current;

                IEnumerator dock2 = ctx.CoupleAndAwaitWindow(rig);
                while (dock2.MoveNext()) yield return dock2.Current;
                double pickedUp = ctx.TransferResource(
                    rig.Tank, ctx.TransportTank, TransferResourceName, RequestedTransferUnits);
                yield return null;
                IEnumerator undock2 = ctx.UndockAndAwaitCompletion(rig);
                while (undock2.MoveNext()) yield return undock2.Current;

                InGameAssert.AreEqual(2, ctx.Windows.Count,
                    "the round trip must produce exactly two route windows");
                InGameAssert.IsTrue(
                    ctx.Windows[0].EndpointPartPersistentIds != null
                        && ctx.Windows[0].EndpointPartPersistentIds.Contains(partnerRootPartPid)
                        && ctx.Windows[1].EndpointPartPersistentIds != null
                        && ctx.Windows[1].EndpointPartPersistentIds.Contains(partnerRootPartPid),
                    "both legs must name the same PHYSICAL partner - asserted on the endpoint PART " +
                    "pid (" + partnerRootPartPid.ToString(IC) + "), which survives the undock split, " +
                    "NOT on TransferTargetVesselPid, which does not");
                InGameAssert.IsGreaterThan(delivered, 0.0, "the outbound leg must deliver");
                InGameAssert.IsGreaterThan(pickedUp, 0.0, "the return leg must pick up");

                Dictionary<string, double> outboundDelivery =
                    RouteAnalysisEngine.BuildResourceDeliveryManifest(
                        ctx.Windows[0], ctx.WindowRecordingId, RouteAnalysisLogMode.Diagnostic);
                Dictionary<string, double> returnLoad =
                    RouteAnalysisEngine.BuildResourceLoadManifest(
                        ctx.Windows[1], ctx.WindowRecordingId, RouteAnalysisLogMode.Diagnostic);
                InGameAssert.IsTrue(
                    outboundDelivery != null && outboundDelivery.ContainsKey(TransferResourceName),
                    "the FIRST window must carry a delivery manifest");
                InGameAssert.IsTrue(
                    returnLoad != null && returnLoad.ContainsKey(TransferResourceName),
                    "the SECOND window must carry a load (pickup) manifest - the opposite direction");

                ctx.RunAnalysisAndPass(
                    completeWindows: 2,
                    kind: ctx.Windows[0].TransferKind,
                    deliveryResources: outboundDelivery.Count,
                    deliveryInventory: 0,
                    pickupResources: returnLoad.Count,
                    pickupInventory: 0,
                    detail: "delivered=" + delivered.ToString("F2", IC)
                        + ";pickedUp=" + pickedUp.ToString("F2", IC)
                        + ";partnerPartPid=" + partnerRootPartPid.ToString(IC)
                        + ";leg1TargetPid=" + ctx.Windows[0].TransferTargetVesselPid.ToString(IC)
                        + ";leg2TargetPid=" + ctx.Windows[1].TransferTargetVesselPid.ToString(IC));
            }
            finally
            {
                ctx.Teardown();
            }
        }

        // ==================================================================
        // The origin-proof CAPTURE CELL (the B4 regression gate)
        // ==================================================================

        [InGameTest(Category = "RouteDockCapture", Scene = GameScenes.FLIGHT,
            AllowBatchExecution = false,
            RestoreBatchFlightBaselineAfterExecution = true,
            BatchSkipReason = IsolatedOnlyBatchSkipReason,
            Description = "REGRESSION GATE for ROUTE-ORIGIN-PROOF-PRODUCER-UNREACHABLE (CONFIRMED by this " +
                "cell's own instrument reading on H56, fixed 2026-09-02): couples a spawned dockingPort2 " +
                "partner into the active vessel, counts the parts satisfying the RETIRED predicate " +
                "(p.parent.vessel != v) to prove the fix does not depend on it, then starts a recording on " +
                "the docked vessel and asserts the producer's verdict - proofCaptured=True off the settled " +
                "dock seam on any non-PRELAUNCH host, and the ActiveVesselPrelaunch skip on a pad host. " +
                "Still logs the 'OriginProofProbe: externalParentParts=N proofCaptured=<bool> ...' " +
                "instrument line, whose values both lanes pin as a regex")]
        public IEnumerator OriginProof_SettledDockCapturesProofFromDockingNode()
        {
            var ctx = new CellContext("origin-probe");
            IEnumerator pre = ctx.Begin();
            while (pre.MoveNext()) yield return pre.Current;

            try
            {
                IEnumerator port = ctx.AttachTransportDockPort();
                while (port.MoveNext()) yield return port.Current;

                // NO DECLARED TYPE. Since P12 the pair is admitted whatever the two halves
                // are typed as (they only have to be able to own cargo at all), so this rig
                // is deliberately whatever the spawn produced - which is what a stock-built
                // base reads as, and what used to capture NOTHING.
                var rig = new PartnerRig("A");
                IEnumerator build = ctx.BuildPartnerRig(
                    rig, PartnerAOffsetsMeters, withTank: false, withContainer: false);
                while (build.MoveNext()) yield return build.Current;

                // The dock itself, OUTSIDE any recording: this probe is about
                // what the world looks like at the NEXT recording start, which
                // is exactly when the producer runs.
                Part partnerPort = rig.Port;
                uint partnerPid = rig.Vessel != null ? rig.Vessel.persistentId : 0u;
                StampStockDockBookkeeping(partnerPort, ctx.TransportPort);
                partnerPort.Couple(ctx.TransportPort);
                for (int i = 0; i < SettleFrames; i++)
                    yield return null;

                Vessel v = FlightGlobals.ActiveVessel;
                InGameAssert.IsNotNull(v, "the active vessel disappeared during the probe couple");
                InGameAssert.AreEqual(v, partnerPort.vessel,
                    "the partner must belong to the active vessel after Part.Couple");
                InGameAssert.AreEqual(v, rig.Root.vessel,
                    "the partner's command core must have come across with it");

                int externalParentParts = 0;
                for (int i = 0; i < v.parts.Count; i++)
                {
                    Part p = v.parts[i];
                    if (p == null) continue;
                    Part parent = p.parent;
                    bool parentVesselResolves = parent != null && parent.vessel != null;
                    bool parentIsSelf = parentVesselResolves && parent.vessel == v;
                    if (RouteDockCaptureMath.IsExternallyParentedPart(
                            parent != null, parentVesselResolves, parentIsSelf))
                    {
                        externalParentParts++;
                    }
                }

                // Read-back half: run the PRODUCTION producer by starting a
                // recording on the docked vessel and reading its own log
                // branch off the observer channel.
                int beforeStart = ctx.CapturedCount;
                IEnumerator rec = ctx.StartRecordingAndWait();
                while (rec.MoveNext()) yield return rec.Current;

                bool proofCaptured = ctx.FindFrom(beforeStart,
                    l => l.Contains("RouteOriginProof pair captured:"));
                string outcome = ctx.FirstMatchSuffix(beforeStart, "RouteOriginProof skipped: ")
                    ?? (proofCaptured ? "captured" : "no-producer-line");

                // THE BIND, in the same cell. The capture only records a PAIR now, so a probe
                // that stops at the capture would never exercise the half that actually names
                // an origin. Undock the partner WHILE THE RECORDING RUNS: ParsekFlight's
                // undock chain reaches CreateSplitBranch, which picks the TRANSPORT half and
                // binds the origin to the other one. THIS RIG IS THE START-DOCKED FAMILY - the
                // couple happened outside any recording, so no connection window witnessed it -
                // and the transport-half selection therefore falls back to focus, cross-checked
                // against the docked-span cargo flow. Nothing transfers here (the rig is built
                // withTank:false), so the cross-check is silent and the bind gate keeps the
                // pre-fix unvalidated Carried stamp.
                // Skipped on a PRELAUNCH host, where the producer captured nothing to bind.
                string bindLine = null;
                if (v.situation != Vessel.Situations.PRELAUNCH)
                {
                    int beforeUndock = ctx.CapturedCount;
                    partnerPort.Undock(new DockedVesselInfo
                    {
                        name = ctx.RunId + "-probe-partner",
                        vesselType = VesselType.Probe,
                        rootPartUId = rig.Root.flightID
                    });
                    for (int i = 0; i < SettleFrames; i++)
                        yield return null;
                    bindLine = ctx.FirstMatchSuffix(beforeUndock, "RouteOriginProof bound at undock: ");
                }

                string line = RouteDockCaptureMath.FormatOriginProofProbeLine(
                    externalParentParts, proofCaptured, (int)v.situation, outcome, partnerPid,
                    bound: bindLine != null);
                ParsekLog.Info("TestRunner", line);

                InGameAssert.IsTrue(ctx.Flight.IsRecording,
                    "the cell must have actually started a recording, or it measured nothing");

                // THE VERDICT. Three assertions, in the order that makes a red name
                // its own cause.
                //
                // (1) The RETIRED predicate must stay dead. Part.Couple reassigns
                //     vessel across the absorbed subtree, so a settled dock leaves
                //     zero externally parented parts - measured on both hosts before
                //     the fix. A non-zero count here would mean the fix is being
                //     carried by the OLD reading and the seam producer is untested.
                InGameAssert.AreEqual(0, externalParentParts,
                    "a settled Part.Couple must leave NO externally parented part - the retired " +
                    "p.parent.vessel != v reading is what ROUTE-ORIGIN-PROOF-PRODUCER-UNREACHABLE " +
                    "is about, and the origin proof must not come from it");

                // (2) / (3) The producer's verdict, host-aware. The resolver
                //     short-circuits on an active PRELAUNCH vessel BEFORE it walks
                //     candidates (a clamped pad vessel is not a delivery origin), so
                //     the pad lane's correct answer is the skip and the landed lane's
                //     is the capture. Both are pinned: a lane cannot pass by
                //     producing the other host's answer.
                if (v.situation == Vessel.Situations.PRELAUNCH)
                {
                    InGameAssert.IsFalse(proofCaptured,
                        "a PRELAUNCH active vessel must NOT capture an origin proof (outcome=" +
                        outcome + ")");
                    InGameAssert.AreEqual("active-vessel-PRELAUNCH", outcome,
                        "a PRELAUNCH host must take the ActiveVesselPrelaunch branch, not another skip");
                }
                else
                {
                    InGameAssert.IsTrue(proofCaptured,
                        "the settled dock seam must produce a RouteOriginProof PAIR on a " +
                        "non-PRELAUNCH host (situation=" + ((int)v.situation).ToString(IC) +
                        " outcome=" + outcome + "). 'no-external-coupling' here means the " +
                        "docking-node seam producer regressed back to the retired " +
                        "parent-vessel reading; 'unusable seam pair' means a half lost its " +
                        "identity or its cargo-owner admission");
                    InGameAssert.AreEqual("captured", outcome,
                        "the producer must report the Captured branch, not a skip");

                    // (3b) THE BIND. This is the half P12 adds, and it is the only live proof
                    // that the undock chain reaches RouteProofCapture's binder at all.
                    InGameAssert.IsNotNull(bindLine,
                        "the undock must emit 'RouteOriginProof bound at undock:' - a captured " +
                        "PAIR with no bind names no origin, which is a route silently lost");
                    InGameAssert.IsTrue(
                        bindLine.Contains("originRoot=" + rig.Root.flightID.ToString(IC)),
                        "the bound origin must be the half that LEFT (root flightID " +
                        rig.Root.flightID.ToString(IC) + "), not the half this run was " +
                        "flying. Line: " + bindLine);
                    InGameAssert.IsTrue(bindLine.Contains("pickupDelta=["),
                        "the bind line must carry the transport-half pickup delta, or the " +
                        "transfer validation has no observable evidence. Line: " + bindLine);
                    // THE START-DOCKED CONTRACT, asserted rather than assumed. No window
                    // witnessed this couple, so the gate must read dockWitnessed=0 and keep
                    // the unvalidated stamp. If a window ever DID cover this seam the gate
                    // would refuse the bind outright and the assertion above would red with
                    // no explanation - so pin the branch that makes it hold.
                    InGameAssert.IsTrue(bindLine.Contains("dockWitnessed=0"),
                        "this rig coupled OUTSIDE any recording, so no connection window can " +
                        "have witnessed the seam and the bind must read dockWitnessed=0. " +
                        "Line: " + bindLine);
                    InGameAssert.IsTrue(bindLine.Contains("transportSignal="),
                        "the bind line must name which evidence chose the transport half, or " +
                        "a focus-derived answer is indistinguishable from a run-derived one. " +
                        "Line: " + bindLine);
                }
            }
            finally
            {
                ctx.Teardown();
            }
        }

        // ==================================================================
        // RouteStartDockedOrigin - Tier B item 4, the START-DOCKED subject
        //
        // A DIFFERENT CATEGORY IN THE SAME FILE, on purpose. These two cells
        // reuse the whole RouteDockCapture rig (CellContext, PartnerRig, the
        // spawn / couple / undock helpers), which is a private nested type -
        // moving them to their own file would mean promoting that machinery to
        // a shared surface for no gain. The CATEGORY is what a batch selects
        // on, so a separate lane can fly exactly these two without touching
        // H55 / H56's pinned `RouteDockCapture` tally of 6.
        //
        // THE SUBJECT, which is what makes it a different category rather than
        // two more capture cells: every RouteDockCapture cell docks AFTER the
        // recorder is already running, so its product is a route WINDOW. These
        // two dock BEFORE it starts, so their product is the start-time
        // ORIGIN PROOF - a different producer, on a different code path, whose
        // only in-game evidence is what StartRecording emits.
        // ==================================================================

        [InGameTest(Category = "RouteStartDockedOrigin", Scene = GameScenes.FLIGHT,
            AllowBatchExecution = false,
            RestoreBatchFlightBaselineAfterExecution = true,
            BatchSkipReason = IsolatedOnlyBatchSkipReason,
            Description = "Tier B item 4: assembles a partner rig, docks the ACTIVE vessel to it BEFORE any " +
                "recording exists, starts the recording docked (the start-docked origin producer's only " +
                "live entry point), undocks, then docks a SECOND partner and delivers LiquidFuel across " +
                "that window. Asserts the origin proof was captured at start, survives onto the captured " +
                "recording with a real-coordinate surface descriptor, and that the later delivery window " +
                "completed - the whole 'starts docked at a base, undocks, delivers elsewhere' shape")]
        public IEnumerator StartDockedOrigin_StartsDockedThenUndocksAndDelivers()
        {
            var ctx = new CellContext("start-docked");
            IEnumerator pre = ctx.Begin();
            while (pre.MoveNext()) yield return pre.Current;

            try
            {
                IEnumerator port = ctx.AttachTransportDockPort();
                while (port.MoveNext()) yield return port.Current;

                // The DEPOT: partner A stands in for the landed base, and carries NO declared
                // type - since P12 nothing decides on one. The subject is the UNDOCK: this cell
                // couples the depot INTO the transport, so the depot is the child that LEAVES
                // and the merged pid names the TRANSPORT. A dominance-derived rule would name
                // the transport as its own origin here, and the binding rule - the transport
                // is the half the RUN was flying, the origin is the other one - names the
                // depot. This is the START-DOCKED family (the couple predates the recording,
                // so no connection window witnessed it), so the transport half comes from
                // focus - and the transfer below makes the docked-span cargo flow CORROBORATE
                // that reading rather than contradict it, which is what keeps the bind alive.
                // THE DEPOT CARRIES A TANK, and that is not decoration. Since the transfer
                // ruling only a GAIN validates the pickup - the transport half's admitted
                // cargo must RISE across the docked span - so a depot with nothing to give
                // would make this cell measure an unvalidated proof and assert nothing about
                // the shape it exists for.
                var depot = new PartnerRig("A");
                IEnumerator buildDepot = ctx.BuildPartnerRig(
                    depot, PartnerAOffsetsMeters, withTank: true, withContainer: false);
                while (buildDepot.MoveNext()) yield return buildDepot.Current;
                if (depot.Tank == null)
                    InGameAssert.Skip("depot rig has no tank to supply the pickup");

                // THE EXPECTED ANSWER, read off the world BEFORE the couple. This is exactly
                // what stock's DockToVessel would stamp into the depot node's vesselInfo, and
                // it is unrecoverable after Part.Couple destroys the depot's Vessel - which is
                // the same reason StampStockDockBookkeeping has to run first.
                uint depotRootFlightId = depot.Root.flightID;
                string depotVesselName = depot.Vessel.vesselName;
                int depotVesselType = (int)depot.Vessel.vesselType;
                InGameAssert.IsTrue(
                    RouteProofCapture.IsValidCargoOwnerVesselType(depotVesselType),
                    "the depot rig must be a valid cargo owner before the couple (type=" +
                    depotVesselType.ToString(IC) + "). NOTE: no Base / Station requirement " +
                    "remains - P12 deleted the typed-depot rule, and this rig deliberately " +
                    "carries whatever type the spawn produced");

                // THE DOCK HAPPENS OUTSIDE ANY RECORDING. That is the whole
                // subject: no onPartCouple window can open, so the origin has
                // to come from the world state StartRecording finds.
                StampStockDockBookkeeping(depot.Port, ctx.TransportPort);
                depot.Port.Couple(ctx.TransportPort);
                for (int i = 0; i < SettleFrames; i++)
                    yield return null;

                Vessel merged = FlightGlobals.ActiveVessel;
                InGameAssert.IsNotNull(merged, "the active vessel disappeared during the depot couple");
                InGameAssert.AreEqual(merged, depot.Port.vessel,
                    "the depot must be part of the active vessel after Part.Couple - that merge is " +
                    "exactly why the retired p.parent.vessel != v reading found nothing");
                InGameAssert.AreNotEqual(Vessel.Situations.PRELAUNCH, merged.situation,
                    "this cell needs a NON-PRELAUNCH host: the resolver short-circuits on a clamped " +
                    "pad vessel before it walks candidates, and there would be nothing to measure");
                uint mergedPid = merged.persistentId;
                int mergedSituation = (int)merged.situation;

                // THE DESTINATION RIG IS ASSEMBLED HERE, BEFORE THE RECORDING EXISTS, AND
                // THAT PLACEMENT IS THE FIX FOR ROUTE-WINDOW-SCAFFOLDING-COUPLE-WARNS-TWICE-ON-H57.
                // BuildPartnerRig couples the port and the tank onto the rig's own command core
                // with plain Part.Couple calls. Those are couples like any other, so while a
                // recording is live ParsekFlight's dock handler opens a route window for each of
                // them - transport = this run's 17-part active vessel, endpoint = the one-part
                // scaffolding vessel - and RouteProofCapture.BuildDockRouteConnectionWindow then
                // refuses to build one because the docked snapshot carries neither pid set. THE
                // GUARD IS RIGHT and is deliberately left alone: it fails closed on a real
                // endpoint whose snapshot lost its parts, which is a wrong-quantity risk.
                // Assembling the rig before the recording starts removes the couples from the
                // recorded span instead. Only the DOCK the cell is about - the destination's
                // port onto the transport's, below - now happens inside the recording, which is
                // the only couple this cell ever meant to record.
                //
                // Measured, not assumed: the two Warns in every H57 log carry
                // `transportParts=17 endpointParts=1` and sit immediately after
                // `partner-B-port` / `partner-B-tank` become live (2026-09-06_2030 KSP.log
                // :14339, :14469), so the producer is THIS rig build and not
                // AttachTransportDockPort, which already couples before any recording exists.
                var destination = new PartnerRig("B");
                IEnumerator buildDest = ctx.BuildPartnerRig(
                    destination, PartnerBOffsetsMeters, withTank: true, withContainer: false);
                while (buildDest.MoveNext()) yield return buildDest.Current;
                if (destination.Tank == null)
                    InGameAssert.Skip("destination rig has no tank to receive the delivery");
                ctx.SetResourceAmountToHalf(destination.Tank, TransferResourceName);
                ParsekLog.Info("TestRunner",
                    "RouteDockCapture destination rig assembled pre-recording: cell=" + ctx.CellName
                    + " run=" + ctx.RunId
                    + " destinationRoot=" + destination.Root.flightID.ToString(IC)
                    + " destinationParts=" + (destination.Vessel != null && destination.Vessel.parts != null
                        ? destination.Vessel.parts.Count.ToString(IC) : "?")
                    + " - the rig's own sub-part couples are OUTSIDE the recorded span, so no "
                    + "scaffolding route window is opened for them");

                int beforeStart = ctx.CapturedCount;
                IEnumerator rec = ctx.StartRecordingAndWait();
                while (rec.MoveNext()) yield return rec.Current;

                bool capturedAtStart = ctx.FindFrom(beforeStart,
                    l => l.Contains("RouteOriginProof pair captured:"));
                string outcome = ctx.FirstMatchSuffix(beforeStart, "RouteOriginProof skipped: ")
                    ?? (capturedAtStart ? "captured" : "no-producer-line");
                InGameAssert.IsTrue(capturedAtStart,
                    "starting a recording on a settled docked pair must capture a RouteOriginProof " +
                    "PAIR (outcome=" + outcome + "). 'no-external-coupling' means the docking-node " +
                    "seam producer regressed to the retired parent-vessel reading");

                // THE PICKUP, taken WHILE DOCKED and before the undock. This is the flow
                // design 19.2.2 item 2 calls a Loaded provenance ("cargo FLOWED from another
                // vessel ONTO the transport"), and it is what the bind's transfer validation
                // has to witness: the transport half's LiquidFuel must be HIGHER at the
                // undock than it was at recording start.
                double pickedUp = ctx.TransferResource(
                    depot.Tank, ctx.TransportTank, TransferResourceName, RequestedTransferUnits);
                yield return null;
                InGameAssert.IsGreaterThan(pickedUp, 0.0,
                    "the transport must actually TAKE " + TransferResourceName + " from the " +
                    "depot while docked, or the bind has no pickup to validate and the cell " +
                    "measures an unvalidated proof");

                // THE UNDOCK: the transport leaves the depot. No window can
                // complete here - none was ever opened - so this is a plain
                // Part.Undock, deliberately NOT UndockAndAwaitCompletion. It IS, however,
                // where the origin gets bound (P12): the split reaches ParsekFlight's
                // CreateSplitBranch, which binds the origin to the half the player did not
                // keep flying and validates the transport half's pickup.
                int beforeUndock = ctx.CapturedCount;
                var depotInfo = new DockedVesselInfo
                {
                    name = ctx.RunId + "-depot-left-behind",
                    vesselType = VesselType.Probe,
                    rootPartUId = depot.Root.flightID
                };
                depot.Port.Undock(depotInfo);
                for (int i = 0; i < SettleFrames; i++)
                    yield return null;
                InGameAssert.AreNotEqual(merged, depot.Port.vessel,
                    "the depot must be its own vessel again after the undock");
                if (depot.Vessel == null || depot.Vessel.state == Vessel.State.DEAD)
                    depot.Vessel = depot.Port.vessel;

                // THE BIND LINE, read off PRODUCTION output at the moment it is emitted.
                string bindLine = ctx.FirstMatchSuffix(beforeUndock, "RouteOriginProof bound at undock: ");
                InGameAssert.IsNotNull(bindLine,
                    "the undock must emit 'RouteOriginProof bound at undock:'. Nothing else in " +
                    "the product names an origin now - a captured PAIR that never binds is a " +
                    "route silently lost, and this is the only live path through the binder");
                InGameAssert.IsTrue(
                    bindLine.Contains("originRoot=" + depotRootFlightId.ToString(IC)),
                    "the bound origin must be the DEPOT (root flightID " +
                    depotRootFlightId.ToString(IC) + ") - the half that LEFT - not the " +
                    "transport this run was flying. Line: " + bindLine);
                InGameAssert.IsTrue(bindLine.Contains("dockWitnessed=0"),
                    "the depot coupled BEFORE the recording started, so no connection window " +
                    "witnessed this seam and the bind must take the start-docked branch. " +
                    "Line: " + bindLine);
                InGameAssert.IsTrue(bindLine.Contains("gate=BindGain"),
                    "the transport GAINED LiquidFuel across the docked span, so the bind gate " +
                    "must read BindGain - the only validating class. Line: " + bindLine);
                InGameAssert.IsTrue(bindLine.Contains("pickup=Gain"),
                    "the transport TOOK LiquidFuel from the depot while docked, so the pickup " +
                    "must read Gain - the only validating class. 'Carried' here means the " +
                    "transfer above did not reach the transport half's manifest, and 'None' " +
                    "means the transport left empty. Line: " + bindLine);
                InGameAssert.IsTrue(bindLine.Contains("pickupValidated=1"),
                    "a Gain must validate the pickup; pickupValidated=0 makes the proof a " +
                    "non-origin and no route can be built from it. Line: " + bindLine);
                ParsekLog.Info("TestRunner",
                    "StartDockedOriginBind: cell=" + ctx.CellName + " depotRoot=" +
                    depotRootFlightId.ToString(IC) + " line=" + bindLine);

                // DELIVER ELSEWHERE: a SECOND partner, a different endpoint vessel from the
                // origin, DOCKED while the same recording runs. The rig itself was assembled
                // before the recording started (see the note at the build site); what happens
                // here - and the only couple of this cell that belongs inside the recorded
                // span - is the dock the delivery window is measured across.
                int beforeDelivery = ctx.CapturedCount;
                IEnumerator dock = ctx.CoupleAndAwaitWindow(destination);
                while (dock.MoveNext()) yield return dock.Current;
                double delivered = ctx.TransferResource(
                    ctx.TransportTank, destination.Tank, TransferResourceName, RequestedTransferUnits);
                yield return null;
                IEnumerator undock = ctx.UndockAndAwaitCompletion(destination);
                while (undock.MoveNext()) yield return undock.Current;

                InGameAssert.IsGreaterThan(delivered, 0.0,
                    "the delivery leg must actually move LiquidFuel, or the window is vacuous");
                Dictionary<string, double> deliveryManifest =
                    RouteAnalysisEngine.BuildResourceDeliveryManifest(
                        ctx.Windows[0], ctx.WindowRecordingId, RouteAnalysisLogMode.Diagnostic);
                InGameAssert.IsTrue(
                    deliveryManifest != null && deliveryManifest.ContainsKey(TransferResourceName),
                    "the destination window must carry a LiquidFuel delivery manifest");

                // THE DESTINATION IS NEVER AN ORIGIN. Measured on the operator's 2026-09-03
                // relay: the pre-fix binder stamped the vessel the transport had just
                // DELIVERED 200 LiquidFuel to as that run's supply origin. Two things stop it
                // here and both are asserted, because either alone would let the other rot:
                // the depot bind above is pickup-validated so the write-once slot is closed,
                // AND this seam is a witnessed dock on which the transport only lost cargo, so
                // the bind gate refuses it outright. No bind line emitted after the delivery
                // leg began may name the destination's root.
                string destinationBindLine = ctx.FirstMatchSuffix(
                    beforeDelivery, "RouteOriginProof bound at undock: ");
                InGameAssert.IsTrue(
                    destinationBindLine == null
                        || !destinationBindLine.Contains(
                            "originRoot=" + destination.Root.flightID.ToString(IC)),
                    "the DELIVERY endpoint (root flightID " +
                    destination.Root.flightID.ToString(IC) + ") must never be bound as this " +
                    "run's supply origin - the transport gave cargo TO it and took nothing. " +
                    "Line: " + (destinationBindLine ?? "<none>"));

                // EVERY STATEMENT BELOW IS POST-MEASUREMENT AND HAS NO `yield`, so it can
                // live inside a try/catch. It is wrapped because H57's first two flights
                // died in exactly this tail with a bare "Object reference not set to an
                // instance of an object." - the runner records only `ex.Message`, so the
                // census carried no site at all. Now the located Warn lands immediately
                // above the runner's FAILED line, and the exception still fails the cell.
                try
                {
                    // THE READ-BACK IS ASSERTED AGAIN. Flights 1 and 2 of this lane red on
                    // exactly this and the finding was real
                    // (ROUTE-ORIGIN-PROOF-NEVER-REACHES-A-TREE-RECORDING: the start-time proof
                    // was attached to FlightRecorder.CaptureAtStop and nothing forwarded it
                    // onto a tree recording in always-tree mode). The write-once adoption in
                    // ParsekFlight.ApplyCapturedLogisticsMetadataToRecording closes it, and
                    // this cell is the only live proof that the ORDINARY stop flush - not just
                    // the split and the merge - reaches it.
                    if (ctx.Flight.IsRecording)
                        ctx.Flight.StopRecording();
                    string proofRecordingId;
                    Recording proofRecording;
                    RouteOriginProof proof = FindOriginProof(ctx.Tree, out proofRecordingId, out proofRecording);
                    ParsekLog.Info("TestRunner",
                        "StartDockedOriginForward: cell=" + ctx.CellName
                        + " treeRecordingWithProof=" + (proof != null ? (proofRecordingId ?? "<unnamed>") : "<none>")
                        + " expectedOriginRoot=" + depotRootFlightId.ToString(IC)
                        + " expectedOriginName='" + depotVesselName + "'"
                        + " actualOriginRoot=" + (proof != null ? proof.StartDockedOriginRootPartUId.ToString(IC) : "<none>")
                        + " actualOriginName='" + (proof != null ? (proof.StartDockedOriginVesselName ?? "<null>") : "<none>") + "'"
                        + " actualOriginType=" + (proof != null ? proof.StartDockedOriginVesselType.ToString(IC) : "<none>"));

                    InGameAssert.IsNotNull(proof,
                        "the start-docked origin proof must reach a TREE recording. Null here is " +
                        "ROUTE-ORIGIN-PROOF-NEVER-REACHES-A-TREE-RECORDING regressing: the proof is " +
                        "attached to FlightRecorder.CaptureAtStop and only the write-once adoption " +
                        "in ParsekFlight.ApplyCapturedLogisticsMetadataToRecording carries it across " +
                        "the tree-mode stop flush");

                    // THE PARTNER RULE, LIVE. The rig coupled the DEPOT into the transport, so
                    // the depot is the child that LEAVES and the merged pid names the
                    // transport. The proof must still name the depot - that is the whole
                    // content of the ruling, and no headless test can drive the live
                    // ModuleDockingNode pair the selection reads.
                    InGameAssert.AreEqual(depotRootFlightId, proof.StartDockedOriginRootPartUId,
                        "the persisted origin must be the DEPOT half (root flightID " +
                        depotRootFlightId.ToString(IC) + "), not the transport. A mismatch here " +
                        "means the bind chose the half the RUN was flying - the merged " +
                        "vessel in this cell IS the transport, recordedPid=" + mergedPid.ToString(IC));
                    InGameAssert.AreEqual(depotVesselName, proof.StartDockedOriginVesselName,
                        "the proof must carry the depot's PRE-dock vessel name off the docking " +
                        "node's vesselInfo");
                    InGameAssert.AreEqual(depotVesselType, proof.StartDockedOriginVesselType,
                        "the proof must carry the depot's PRE-dock vesselType. It is INFORMATIONAL " +
                        "since P12 - nothing decides on it - but it must still be the depot's own");
                    InGameAssert.AreNotEqual(depotRootFlightId, proof.StartDockedTransportRootPartUId,
                        "the transport half must be the OTHER half of the seam; equal roots mean " +
                        "the bind collapsed both halves onto one identity");
                    InGameAssert.AreEqual(
                        (int)StartDockedOriginBindState.BoundAtUndock,
                        (int)proof.StartDockedOriginBindState,
                        "the persisted proof must be BOUND: a pair still PairPendingBinding, or " +
                        "UnboundAtStop, names no origin and route analysis refuses it");
                    InGameAssert.IsTrue(proof.StartDockedOriginPickupValidated,
                        "the persisted proof must be pickup-validated, or it is not an origin");
                    InGameAssert.IsNotNull(proof.StartDockedPair,
                        "the persisted proof must still carry BOTH captured halves - the pair is " +
                        "the evidence the bind was made from");
                    InGameAssert.AreEqual("Kerbin", proof.StartDockedOriginBodyName,
                        "the persisted M1 descriptor must carry the body, or a pid-less origin " +
                        "has nothing left to resolve from");
                    InGameAssert.IsTrue(proof.StartDockedOriginIsSurface,
                        "a LANDED docked pair must persist a SURFACE-typed origin, which is what " +
                        "gives the pid-less endpoint RouteEndpointResolver's proximity fallback");

                    // THE SAVE/LOAD ROUND TRIP, DRIVEN IN-CELL, AND WHY IT HAS TO BE.
                    // `RecordingTreeRecordCodec.SaveRecordingInto` / `LoadRecordingFrom` is
                    // the exact pair `ParsekScenario.OnSave` / `OnLoad` drives for every tree
                    // recording. It is run HERE, on the live recording this cell just made,
                    // because the produced save can never carry the answer: these cells
                    // declare `RestoreBatchFlightBaselineAfterExecution`, so the batch
                    // teardown reverts persistent.sfs to its batch-start bytes and the run
                    // ends on `flushandquit: save suppressed (batch baseline already
                    // restored)` - a token this lane already pins. Measured on the
                    // 2026-09-02_1622 collection: neither of this cell's recording ids
                    // appears anywhere in the produced save, which carries exactly the five
                    // staged fixture recordings. A `ROUTE_ORIGIN_PROOF` count taken from
                    // that save is therefore an instrument that reads 0 whatever the
                    // product does.
                    var roundTripNode = new ConfigNode("RECORDING");
                    RecordingTreeRecordCodec.SaveRecordingInto(roundTripNode, proofRecording);
                    var reloaded = new Recording { RecordingId = proofRecordingId };
                    RecordingTreeRecordCodec.LoadRecordingFrom(roundTripNode, reloaded);
                    ParsekLog.Info("TestRunner",
                        "StartDockedOriginPersist: cell=" + ctx.CellName
                        + " node=" + (roundTripNode.HasNode("ROUTE_ORIGIN_PROOF") ? "present" : "absent")
                        + " reloadedOriginRoot=" + (reloaded.RouteOriginProof != null
                            ? reloaded.RouteOriginProof.StartDockedOriginRootPartUId.ToString(IC) : "<none>")
                        + " reloadedOriginType=" + (reloaded.RouteOriginProof != null
                            ? reloaded.RouteOriginProof.StartDockedOriginVesselType.ToString(IC) : "<none>")
                        + " depotRoot=" + depotRootFlightId.ToString(IC));
                    InGameAssert.IsTrue(roundTripNode.HasNode("ROUTE_ORIGIN_PROOF"),
                        "the tree recording must SERIALIZE a ROUTE_ORIGIN_PROOF node through the " +
                        "same codec ParsekScenario.OnSave uses, or the proof is in memory only");
                    InGameAssert.IsNotNull(reloaded.RouteOriginProof,
                        "the proof must survive a real OnSave/OnLoad codec round trip");
                    InGameAssert.AreEqual(depotRootFlightId, reloaded.RouteOriginProof.StartDockedOriginRootPartUId,
                        "the RELOADED origin must still be the depot half - a round trip that " +
                        "drops or renumbers the identity is the same defect as never writing it");
                    InGameAssert.AreEqual(
                        (int)StartDockedOriginBindState.BoundAtUndock,
                        (int)reloaded.RouteOriginProof.StartDockedOriginBindState,
                        "the P12 bind state must survive the codec round trip, or every reloaded " +
                        "proof reads as an unbound pair and no start-docked route can be built");
                    InGameAssert.IsTrue(reloaded.RouteOriginProof.StartDockedOriginPickupValidated,
                        "the pickup validation must survive the codec round trip");

                    // The producer's Captured line carries every descriptor field this cell
                    // is here to prove is real, and it is production output.
                    InGameAssert.IsTrue(
                        ctx.FindFrom(beforeStart, l => l.Contains("RouteOriginProof pair captured:")
                            && l.Contains("surface=1")),
                        "the start-docked capture must produce a SURFACE-typed origin endpoint on a " +
                        "LANDED docked pair - IsSurfaceOriginSituation admits LANDED and SPLASHED only, " +
                        "so surface=0 here means the descriptor lost the docked pair's situation");
                    InGameAssert.IsTrue(
                        ctx.FindFrom(beforeStart, l => l.Contains("RouteOriginProof pair captured:")
                            && l.Contains("partnerBody=Kerbin")),
                        "the M1 endpoint descriptor must carry the body name, or the origin falls back " +
                        "to the PID-only shape and loses its proximity rebuild");
                    InGameAssert.IsTrue(
                        ctx.FindFrom(beforeStart, l =>
                            l.Contains("RouteOriginProof seam scan:")
                            && l.Contains("externalParentCandidates=0")
                            && !l.Contains("settledDockSeamCandidates=0")),
                        "the capture must come from the DOCK SEAM: the retired p.parent.vessel != v " +
                        "reading must contribute zero and the seam producer must contribute at least one");

                    ParsekLog.Info("TestRunner",
                        RouteDockCaptureMath.FormatStartDockedOriginLine(
                            ctx.CellName, ctx.RunId, proofCaptured: true,
                            originVesselPid: mergedPid,
                            originBodyName: merged.mainBody != null ? merged.mainBody.bodyName : null,
                            originIsSurface: RouteProofCapture.IsSurfaceOriginSituation(mergedSituation),
                            originSituation: mergedSituation,
                            completeWindows: ctx.Windows.Count,
                            detail: "recordedPid=" + mergedPid.ToString(IC)
                                + ";treeProof=" + (proof != null ? "yes" : "no")
                                + ";originRoot=" + proof.StartDockedOriginRootPartUId.ToString(IC)
                                + ";depotRoot=" + depotRootFlightId.ToString(IC)
                                + ";delivered=" + delivered.ToString("F2", IC)));

                    ctx.RunAnalysisAndPass(
                        completeWindows: ctx.Windows.Count,
                        kind: ctx.Windows[0].TransferKind,
                        deliveryResources: deliveryManifest.Count,
                        deliveryInventory: 0,
                        pickupResources: 0,
                        pickupInventory: 0,
                        // THE NRE THAT RED FLIGHTS 1 AND 2 WAS HERE: this argument
                        // dereferenced the tree-lookup result, which was null by construction
                        // while ROUTE-ORIGIN-PROOF-NEVER-REACHES-A-TREE-RECORDING stood. The
                        // proof is now asserted non-null ABOVE, so the dereference is guarded
                        // by a named assertion rather than by luck.
                        detail: "recordedPid=" + mergedPid.ToString(IC)
                            + ";treeProof=" + (proof != null ? "yes" : "no")
                            + ";originRoot=" + proof.StartDockedOriginRootPartUId.ToString(IC)
                            + ";delivered=" + delivered.ToString("F2", IC));
                }
                catch (Exception tailEx)
                {
                    ParsekLog.Warn("TestRunner",
                        FormatFailureSite("post-measurement-tail", ctx.CellName, tailEx));
                    throw;
                }
            }
            finally
            {
                ctx.Teardown();
            }
        }

        [InGameTest(Category = "RouteStartDockedOrigin", Scene = GameScenes.FLIGHT,
            AllowBatchExecution = false,
            RestoreBatchFlightBaselineAfterExecution = true,
            BatchSkipReason = IsolatedOnlyBatchSkipReason,
            Description = "NEGATIVE CONTROL for the cell above: the same rig docks and then UNDOCKS before " +
                "the recording starts, so the docking node keeps its vesselInfo but its partner part is no " +
                "longer on this vessel. Asserts NO origin proof is captured - which is what proves the " +
                "subject cell's proof comes from a live seam rather than from any craft that ever docked")]
        public IEnumerator StartDockedOrigin_PartnerUndockedBeforeStart_CapturesNoOriginProof()
        {
            var ctx = new CellContext("undocked-before-start");
            IEnumerator pre = ctx.Begin();
            while (pre.MoveNext()) yield return pre.Current;

            try
            {
                IEnumerator port = ctx.AttachTransportDockPort();
                while (port.MoveNext()) yield return port.Current;

                var depot = new PartnerRig("A");
                IEnumerator buildDepot = ctx.BuildPartnerRig(
                    depot, PartnerAOffsetsMeters, withTank: false, withContainer: false);
                while (buildDepot.MoveNext()) yield return buildDepot.Current;

                StampStockDockBookkeeping(depot.Port, ctx.TransportPort);
                depot.Port.Couple(ctx.TransportPort);
                for (int i = 0; i < SettleFrames; i++)
                    yield return null;

                Vessel merged = FlightGlobals.ActiveVessel;
                InGameAssert.IsNotNull(merged, "the active vessel disappeared during the depot couple");
                InGameAssert.AreEqual(merged, depot.Port.vessel,
                    "the depot must be part of the active vessel before the undock, or the control " +
                    "proves nothing");

                depot.Port.Undock(new DockedVesselInfo
                {
                    name = ctx.RunId + "-depot-detached",
                    vesselType = VesselType.Probe,
                    rootPartUId = depot.Root.flightID
                });
                for (int i = 0; i < SettleFrames; i++)
                    yield return null;
                InGameAssert.AreNotEqual(merged, depot.Port.vessel,
                    "the depot must be its own vessel again before the recording starts");
                if (depot.Vessel == null || depot.Vessel.state == Vessel.State.DEAD)
                    depot.Vessel = depot.Port.vessel;

                int beforeStart = ctx.CapturedCount;
                IEnumerator rec = ctx.StartRecordingAndWait();
                while (rec.MoveNext()) yield return rec.Current;

                bool capturedAtStart = ctx.FindFrom(beforeStart,
                    l => l.Contains("RouteOriginProof pair captured:"));
                string outcome = ctx.FirstMatchSuffix(beforeStart, "RouteOriginProof skipped: ")
                    ?? (capturedAtStart ? "captured" : "no-producer-line");

                ParsekLog.Info("TestRunner",
                    RouteDockCaptureMath.FormatStartDockedOriginLine(
                        ctx.CellName, ctx.RunId, capturedAtStart,
                        originVesselPid: 0u,
                        originBodyName: null,
                        originIsSurface: false,
                        originSituation: (int)merged.situation,
                        completeWindows: 0,
                        detail: "outcome=" + outcome));

                InGameAssert.IsFalse(capturedAtStart,
                    "an UNDOCKED partner must leave no live seam: the node keeps its vesselInfo, but " +
                    "its docked partner part is on another vessel now, and IsSettledDockSeam's " +
                    "partner-resolves conjunct is what must reject it (outcome=" + outcome + "). " +
                    "STILL THE CONTROL AFTER P12: the pair rule widened what is ADMITTED, not " +
                    "what counts as a live seam");
                InGameAssert.IsFalse(
                    ctx.FindFrom(beforeStart, l => l.Contains("RouteOriginProof bound at undock:")),
                    "nothing may bind an origin when nothing was captured");
                InGameAssert.AreEqual("no-external-coupling", outcome,
                    "the producer must take the NoExternalCoupling branch, not a different skip");
            }
            finally
            {
                ctx.Teardown();
            }
        }

        [InGameTest(Category = "RouteStartDockedOrigin", Scene = GameScenes.FLIGHT,
            AllowBatchExecution = false,
            RestoreBatchFlightBaselineAfterExecution = true,
            BatchSkipReason = IsolatedOnlyBatchSkipReason,
            Description = "THE RELOAD SHAPE (ROUTE-ORIGIN-PROOF-PICKUP-PREDATING-THE-RECORDING): the " +
                "transport starts docked and TAKES NOTHING while this recording runs, so its own pickup " +
                "reads Carried - and the PREVIOUS recording of the same launch holds the connection " +
                "window that bracketed the load. Asserts the live predecessor walk finds that recording " +
                "through its branch point and the bind validates the pickup as GainFromPredecessorWindow")]
        public IEnumerator StartDockedOrigin_PredecessorWindowValidatesThePickup()
        {
            var ctx = new CellContext("predecessor-window");
            IEnumerator pre = ctx.Begin();
            while (pre.MoveNext()) yield return pre.Current;

            try
            {
                IEnumerator port = ctx.AttachTransportDockPort();
                while (port.MoveNext()) yield return port.Current;

                var depot = new PartnerRig("A");
                IEnumerator buildDepot = ctx.BuildPartnerRig(
                    depot, PartnerAOffsetsMeters, withTank: true, withContainer: false);
                while (buildDepot.MoveNext()) yield return buildDepot.Current;
                if (depot.Tank == null)
                    InGameAssert.Skip("depot rig has no tank, so it is not a plausible supply origin");

                uint depotRootFlightId = depot.Root.flightID;
                StampStockDockBookkeeping(depot.Port, ctx.TransportPort);
                depot.Port.Couple(ctx.TransportPort);
                for (int i = 0; i < SettleFrames; i++)
                    yield return null;

                Vessel merged = FlightGlobals.ActiveVessel;
                InGameAssert.IsNotNull(merged, "the active vessel disappeared during the depot couple");
                InGameAssert.AreNotEqual(Vessel.Situations.PRELAUNCH, merged.situation,
                    "this cell needs a NON-PRELAUNCH host: the resolver short-circuits on a clamped " +
                    "pad vessel before it walks candidates");

                int beforeStart = ctx.CapturedCount;
                IEnumerator rec = ctx.StartRecordingAndWait();
                while (rec.MoveNext()) yield return rec.Current;
                InGameAssert.IsTrue(
                    ctx.FindFrom(beforeStart, l => l.Contains("RouteOriginProof pair captured:")),
                    "starting a recording on a settled docked pair must capture a RouteOriginProof PAIR");

                // NOTHING IS TRANSFERRED, and that is the entire subject: this recording opened
                // with the cargo already aboard, so its own pickup reading can only be Carried,
                // and before this pass the run could not become a route at all.

                // THE PREVIOUS RECORDING, injected into the LIVE tree with a real branch-point
                // edge and real part-pid sets read off the merged craft. What is synthesised is
                // only the OTHER SESSION - a chain-boundary stop and a stock Fly re-entry cannot
                // be driven from inside one batch cell without a scene change. What is NOT
                // synthesised is anything this cell asserts: the predecessor WALK (branch point
                // -> launch-guid gate), the partner match against the live seam halves, the
                // launch-unique root-flightID check and the bind all run on production code.
                string predecessorId;
                Dictionary<string, ResourceAmount> unreducedDockManifest;
                RouteConnectionWindow injected = InjectPredecessorLoadWindow(
                    ctx.Tree, merged, depot, depotRootFlightId, ctx.RunId,
                    out predecessorId, out unreducedDockManifest);
                if (injected == null)
                    InGameAssert.Skip("could not build a predecessor window on this host (see log)");

                int beforeUndock = ctx.CapturedCount;
                depot.Port.Undock(new DockedVesselInfo
                {
                    name = ctx.RunId + "-depot-left-behind",
                    vesselType = VesselType.Probe,
                    rootPartUId = depotRootFlightId
                });
                for (int i = 0; i < SettleFrames; i++)
                    yield return null;
                InGameAssert.AreNotEqual(merged, depot.Port.vessel,
                    "the depot must be its own vessel again after the undock");
                if (depot.Vessel == null || depot.Vessel.state == Vessel.State.DEAD)
                    depot.Vessel = depot.Port.vessel;

                try
                {
                    string walkLine = ctx.FirstMatchSuffix(
                        beforeUndock, "RouteOriginProof predecessor walk: ");
                    InGameAssert.IsNotNull(walkLine,
                        "the undock must run the live predecessor walk. No line at all means the " +
                        "traversal never reached the bind site");
                    InGameAssert.IsTrue(walkLine.Contains("resolved=1"),
                        "the walk must resolve the injected predecessor through the branch point. " +
                        "Line: " + walkLine);
                    InGameAssert.IsTrue(walkLine.Contains("predecessor=" + predecessorId),
                        "the walk must name the injected predecessor. Line: " + walkLine);

                    string bindLine = ctx.FirstMatchSuffix(
                        beforeUndock, "RouteOriginProof bound at undock: ");
                    InGameAssert.IsNotNull(bindLine,
                        "the undock must emit 'RouteOriginProof bound at undock:'");
                    InGameAssert.IsTrue(bindLine.Contains("dockWitnessed=0"),
                        "the depot coupled BEFORE this recording started, so no window of ITS OWN " +
                        "witnessed the seam. Line: " + bindLine);
                    InGameAssert.IsTrue(
                        bindLine.Contains("originRoot=" + depotRootFlightId.ToString(IC)),
                        "the bound origin must be the DEPOT - the half that LEFT. Line: " + bindLine);
                    InGameAssert.IsTrue(bindLine.Contains("pickup=GainFromPredecessorWindow"),
                        "the pickup must be validated FROM THE PREDECESSOR WINDOW. 'Carried' here " +
                        "is the pre-fix reading: the rise is real but was witnessed one recording " +
                        "back. Line: " + bindLine);
                    InGameAssert.IsTrue(bindLine.Contains("pickupValidated=1"),
                        "a predecessor-window gain must validate, or the proof is not an origin and " +
                        "the run still cannot become a route. Line: " + bindLine);
                    InGameAssert.IsTrue(bindLine.Contains("gate=BindGain"),
                        "both validating spellings must open the same bind gate. Line: " + bindLine);
                    InGameAssert.IsTrue(
                        bindLine.Contains("predecessorPickup=GainFromPredecessorWindow")
                        && bindLine.Contains("predecessorWindow=" + injected.WindowId),
                        "the bind line must name the window the evidence came from, or an operator " +
                        "cannot tell a predecessor-validated origin from an in-recording one. " +
                        "Line: " + bindLine);

                    string proofRecordingId;
                    Recording proofRecording;
                    RouteOriginProof proof =
                        FindOriginProof(ctx.Tree, out proofRecordingId, out proofRecording);
                    InGameAssert.IsNotNull(proof, "the proof must reach a TREE recording");
                    InGameAssert.IsTrue(proof.StartDockedOriginPickupValidated,
                        "the persisted proof must be pickup-validated");
                    InGameAssert.AreEqual(depotRootFlightId, proof.StartDockedOriginRootPartUId,
                        "the persisted origin must be the depot half");
                    InGameAssert.IsTrue(
                        Parsek.Logistics.RouteAnalysisEngine.HasDockedOriginProof(proofRecording),
                        "route analysis must now ACCEPT this proof as a docked origin - that " +
                        "acceptance is the whole product of this pass");
                    InGameAssert.IsNotNull(proof.StartDockedPair,
                        "the persisted proof must still carry both captured halves");

                    // THE CONTROL THAT MAKES THE ASSERTIONS ABOVE MEAN SOMETHING, run on the
                    // REAL transport-half start manifest the bind just re-scoped: with the
                    // window's dock baseline left UNREDUCED there is no rise at all, so it is
                    // the seeded LiquidFuel deficit - not some unrelated resource appearing out
                    // of a partial manifest - that the classifier actually read. The undock
                    // completed the window (it is on an earlier leg of the same stay), so the
                    // span ends there, as the bind read it.
                    InGameAssert.IsTrue(injected.IsComplete,
                        "the undock must close the window of the recording before this one");
                    StartDockedSeamHalf halfA = proof.StartDockedPair.HalfA;
                    StartDockedSeamHalf halfB = proof.StartDockedPair.HalfB;
                    StartDockedSeamHalf originSide =
                        (halfA != null && halfA.RootPartUId == depotRootFlightId) ? halfA : halfB;
                    StartDockedSeamHalf transportSide =
                        ReferenceEquals(originSide, halfA) ? halfB : halfA;
                    InGameAssert.IsNotNull(transportSide, "the seam must still carry both halves");

                    RouteConnectionWindow control = injected.DeepClone();
                    control.DockTransportResources = unreducedDockManifest;
                    RouteProofCapture.PredecessorPickupEvidence controlEvidence =
                        RouteProofCapture.ClassifyPredecessorPickup(
                            new List<RouteConnectionWindow> { control },
                            transportSide.PartPersistentIds,
                            originSide.PartPersistentIds,
                            depotRootFlightId,
                            injected.UndockUT,
                            proof.StartTransportResources,
                            proof.StartTransportInventory);
                    InGameAssert.AreEqual(
                        RouteProofCapture.PredecessorPickupOutcome.NoRise.ToString(),
                        controlEvidence.Outcome.ToString(),
                        "with the seeded deficit removed the SAME window must show no rise, or " +
                        "this cell would be passing on a manifest artefact rather than on the load");

                    ParsekLog.Info("TestRunner",
                        "StartDockedOriginPredecessor: cell=" + ctx.CellName + " run=" + ctx.RunId
                        + " predecessor=" + predecessorId
                        + " window=" + injected.WindowId
                        + " depotRoot=" + depotRootFlightId.ToString(IC)
                        + " originRoot=" + proof.StartDockedOriginRootPartUId.ToString(IC)
                        + " pickup=" + proof.StartDockedOriginPickupKind
                        + " validated=" + (proof.StartDockedOriginPickupValidated ? "1" : "0")
                        + " control=" + controlEvidence.Outcome);
                }
                catch (Exception tailEx)
                {
                    ParsekLog.Warn("TestRunner",
                        FormatFailureSite("post-measurement-tail", ctx.CellName, tailEx));
                    throw;
                }
            }
            finally
            {
                ctx.Teardown();
            }
        }

        /// <summary>
        /// Builds the PREVIOUS recording of this launch into <paramref name="tree"/>: a
        /// sibling <see cref="Recording"/> carrying one OPEN
        /// <see cref="RouteConnectionWindow"/> - the transport docked to the depot and was
        /// still docked when that recording ended - linked to the live recording by a real
        /// <see cref="BranchPointType.VesselSwitchContinuation"/> branch point, which is the
        /// edge the stock Fly / Switch-To re-entry actually produces.
        ///
        /// <para>The part-pid sets and the transport manifest are read off the LIVE merged
        /// craft, so the partner match and the rise are measured on real data; only the
        /// dock-side LiquidFuel is reduced, standing for the fuel the player transferred in
        /// the previous session. Returns null (and says why) when the host cannot supply the
        /// shape.</para>
        /// </summary>
        private static RouteConnectionWindow InjectPredecessorLoadWindow(
            RecordingTree tree,
            Vessel merged,
            PartnerRig depot,
            uint depotRootFlightId,
            string runId,
            out string predecessorRecordingId,
            out Dictionary<string, ResourceAmount> unreducedDockManifest)
        {
            predecessorRecordingId = null;
            unreducedDockManifest = null;
            if (tree == null || tree.Recordings == null || merged == null || merged.parts == null)
                return null;

            Recording current;
            if (string.IsNullOrEmpty(tree.ActiveRecordingId)
                || !tree.Recordings.TryGetValue(tree.ActiveRecordingId, out current)
                || current == null)
            {
                ParsekLog.Warn("TestRunner",
                    "InjectPredecessorLoadWindow: no active tree recording to attach a predecessor to");
                return null;
            }
            if (current.VesselPersistentId == 0)
            {
                ParsekLog.Warn("TestRunner",
                    "InjectPredecessorLoadWindow: the live recording carries no vessel pid, so the "
                    + "launch-identity gate could never admit a predecessor");
                return null;
            }

            var depotPids = new List<uint>();
            var transportPids = new List<uint>();
            var transportResources = new Dictionary<string, ResourceAmount>();
            for (int i = 0; i < merged.parts.Count; i++)
            {
                Part p = merged.parts[i];
                if (p == null) continue;
                bool onDepot = false;
                Part walk = p;
                while (walk != null)
                {
                    if (walk == depot.Root || walk == depot.Port
                        || walk == depot.Tank || walk == depot.Container)
                    {
                        onDepot = true;
                        break;
                    }
                    walk = walk.parent;
                }
                if (onDepot)
                {
                    depotPids.Add(p.persistentId);
                    continue;
                }
                transportPids.Add(p.persistentId);
                if (p.Resources == null) continue;
                for (int r = 0; r < p.Resources.Count; r++)
                {
                    PartResource res = p.Resources[r];
                    if (res == null || string.IsNullOrEmpty(res.resourceName)) continue;
                    ResourceAmount running;
                    transportResources.TryGetValue(res.resourceName, out running);
                    running.amount += res.amount;
                    running.maxAmount += res.maxAmount;
                    transportResources[res.resourceName] = running;
                }
            }

            ResourceAmount transportFuel;
            if (depotPids.Count == 0 || transportPids.Count == 0
                || !transportResources.TryGetValue(TransferResourceName, out transportFuel)
                || transportFuel.amount <= 0.0)
            {
                ParsekLog.Warn("TestRunner",
                    "InjectPredecessorLoadWindow: cannot split the merged craft into two halves with "
                    + "a fuelled transport (depotParts=" + depotPids.Count.ToString(IC)
                    + " transportParts=" + transportPids.Count.ToString(IC) + ")");
                return null;
            }

            unreducedDockManifest = new Dictionary<string, ResourceAmount>(transportResources);
            var dockManifest = new Dictionary<string, ResourceAmount>(transportResources);
            double deficit = Math.Min(RequestedTransferUnits, transportFuel.amount);
            ResourceAmount reduced = transportFuel;
            reduced.amount = transportFuel.amount - deficit;
            dockManifest[TransferResourceName] = reduced;

            double dockUT = Planetarium.GetUniversalTime() - 600.0;
            var window = new RouteConnectionWindow
            {
                WindowId = "dock-prev-" + runId,
                DockUT = dockUT,
                TransferTargetVesselPid = depot.Vessel != null ? depot.Vessel.persistentId : 0u,
                EndpointRootPartUId = depotRootFlightId,
                TransferKind = RouteConnectionKind.DockingPort,
                TransportPartPersistentIds = transportPids,
                EndpointPartPersistentIds = depotPids,
                DockTransportResources = dockManifest,
                DockTransportInventory = VesselSnapshotOps.ExtractInventoryPayloadItems(
                    FlightRecorder.TryBackupSnapshot(merged), transportPids),
            };

            var predecessor = new Recording
            {
                RecordingId = runId + "-prev",
                TreeId = tree.Id,
                VesselPersistentId = current.VesselPersistentId,
                RecordedVesselGuid = current.RecordedVesselGuid,
                VesselName = "predecessor-session",
                RouteConnectionWindows = new List<RouteConnectionWindow> { window },
            };
            tree.AddOrReplaceRecording(predecessor);

            var bp = new BranchPoint
            {
                Id = runId + "-prev-bp",
                UT = dockUT,
                Type = BranchPointType.VesselSwitchContinuation,
                ParentRecordingIds = new List<string> { predecessor.RecordingId },
                ChildRecordingIds = new List<string> { current.RecordingId },
            };
            tree.BranchPoints.Add(bp);
            predecessor.ChildBranchPointId = bp.Id;
            current.ParentBranchPointId = bp.Id;

            predecessorRecordingId = predecessor.RecordingId;
            ParsekLog.Info("TestRunner",
                "InjectPredecessorLoadWindow: predecessor=" + predecessor.RecordingId
                + " window=" + window.WindowId
                + " transportParts=" + transportPids.Count.ToString(IC)
                + " depotParts=" + depotPids.Count.ToString(IC)
                + " endpointRoot=" + depotRootFlightId.ToString(IC)
                + " seededDeficit=" + deficit.ToString("F2", IC));
            return window;
        }

        /// <summary>First recording in <paramref name="tree"/> carrying a
        /// <see cref="RouteOriginProof"/>, with its id. Scanned rather than read off the
        /// active id because the cells drive an undock split, so the recording that was
        /// active at StartRecording is not the one active at the stop.</summary>
        private static RouteOriginProof FindOriginProof(
            RecordingTree tree, out string recordingId, out Recording recording)
        {
            recordingId = null;
            recording = null;
            if (tree == null || tree.Recordings == null)
                return null;
            foreach (KeyValuePair<string, Recording> kvp in tree.Recordings)
            {
                if (kvp.Value != null && kvp.Value.RouteOriginProof != null)
                {
                    recordingId = kvp.Key;
                    recording = kvp.Value;
                    return kvp.Value.RouteOriginProof;
                }
            }
            return null;
        }

        // ==================================================================
        // Shared per-cell context
        // ==================================================================

        /// <summary>
        /// One cell's world: the captured log channel, the spawned fixtures,
        /// the transport-side docking port, and the teardown ledger. Every
        /// method that yields returns an <see cref="IEnumerator"/> the cell
        /// pumps, because a cell body cannot <c>yield</c> through a helper.
        /// </summary>
        private sealed partial class CellContext
        {
            internal readonly string CellName;
            internal readonly string RunId;
            internal ParsekFlight Flight;
            internal Vessel ActiveVessel;
            internal Part TransportPort;
            internal Part TransportTank;
            internal uint DriftPartPid;
            internal readonly List<RouteConnectionWindow> Windows = new List<RouteConnectionWindow>();
            internal string WindowRecordingId;

            private readonly List<string> captured = new List<string>();
            private Action<string> priorObserver;
            private readonly List<Vessel> spawnedVessels = new List<Vessel>();
            private readonly List<Part> attachedRoots = new List<Part>();
            private RecordingTree tree;

            internal CellContext(string cellName)
            {
                CellName = cellName;
                RunId = "routedock-" + cellName + "-" + Guid.NewGuid().ToString("N").Substring(0, 8);
            }

            internal int CapturedCount => captured.Count;

            /// <summary>The tree the cell's own recording is running in, bound by
            /// <see cref="StartRecordingAndWait"/>. Read AFTER a stop to inspect what
            /// <c>BuildCaptureRecording</c> forwarded onto the captured recording.</summary>
            internal RecordingTree Tree => tree;

            internal bool FindFrom(int fromIndex, Predicate<string> predicate)
            {
                for (int i = fromIndex; i < captured.Count; i++)
                {
                    if (predicate(captured[i]))
                        return true;
                }
                return false;
            }

            /// <summary>First captured line containing <paramref name="marker"/>,
            /// returned as the first whitespace-delimited token after it (the
            /// producer's skip branches all read "skipped: &lt;reason words&gt;
            /// recId=...", so the first three words identify the branch).</summary>
            internal string FirstMatchSuffix(int fromIndex, string marker)
            {
                for (int i = fromIndex; i < captured.Count; i++)
                {
                    int at = captured[i].IndexOf(marker, StringComparison.Ordinal);
                    if (at < 0) continue;
                    string tail = captured[i].Substring(at + marker.Length);
                    int recAt = tail.IndexOf(" recId=", StringComparison.Ordinal);
                    if (recAt > 0) tail = tail.Substring(0, recAt);
                    return tail.Trim().Replace(' ', '-');
                }
                return null;
            }

            // ----------------------------------------------------------
            // Preconditions + observer arming
            // ----------------------------------------------------------

            /// <param name="needsCargo">False for a cell that moves no cargo.</param>
            internal IEnumerator Begin(bool needsCargo = true)
            {
                IEnumerator unpackWait = LogisticsOriginDebitRuntimeTests.WaitForActiveVesselUnpack();
                while (unpackWait.MoveNext())
                    yield return unpackWait.Current;

                Flight = ParsekFlight.Instance;
                if (Flight == null)
                    InGameAssert.Skip("ParsekFlight.Instance is null; FLIGHT scene controller required");
                ActiveVessel = FlightGlobals.ActiveVessel;
                if (ActiveVessel == null)
                    InGameAssert.Skip("FlightGlobals.ActiveVessel is null; need a live vessel");
                if (!(ActiveVessel.loaded && !ActiveVessel.packed))
                    InGameAssert.Skip(
                        "Active vessel '" + ActiveVessel.vesselName + "' is not loaded+unpacked " +
                        "(loaded=" + ActiveVessel.loaded + ", packed=" + ActiveVessel.packed + ")");
                if (ActiveVessel.isEVA)
                    InGameAssert.Skip(
                        "Active vessel is an EVA kerbal; a couple involving it would be EVA-suppressed " +
                        "by design - run from a normal vessel");
                if ((ActiveVessel.Landed || ActiveVessel.Splashed)
                    && Math.Abs(ActiveVessel.latitude) > 85.0)
                {
                    InGameAssert.Skip(
                        "Active vessel is landed/splashed within 5 degrees of a pole; the longitude-offset " +
                        "surface spawn math is unreliable there");
                }
                if (PrefabPart(CommandPartName) == null)
                    InGameAssert.Skip("Command prefab '" + CommandPartName + "' not in PartLoader");
                if (PrefabPart(DockPortPartName) == null)
                    InGameAssert.Skip("Docking prefab '" + DockPortPartName + "' not in PartLoader");
                if (PrefabPart(TankPartName) == null)
                    InGameAssert.Skip("Tank prefab '" + TankPartName + "' not in PartLoader");
                if (PrefabPart(ContainerPartName) == null)
                    InGameAssert.Skip("Container prefab '" + ContainerPartName + "' not in PartLoader");

                // The batch host auto-records; stop / discard the ephemeral
                // session so the cell owns the recorder (the claw cell's
                // ALL-TESTS-AUTO self-setup, verbatim in effect).
                if (Flight.IsRecording || Flight.ActiveTreeForSerialization != null)
                {
                    if (!Flight.HasActiveTree)
                    {
                        if (Flight.IsRecording)
                            Flight.StopRecording();
                    }
                    else
                    {
                        System.Reflection.MethodInfo discard = typeof(ParsekFlight).GetMethod(
                            "DiscardActiveTreeForSuppressedSceneExit",
                            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                        if (discard == null)
                            InGameAssert.Skip(
                                "ParsekFlight.DiscardActiveTreeForSuppressedSceneExit reflection surface " +
                                "unavailable");
                        try
                        {
                            discard.Invoke(Flight, new object[]
                            {
                                HighLogic.LoadedScene,
                                Planetarium.GetUniversalTime(),
                                "RouteDockCapture gate setup: discard the ephemeral auto-record session tree",
                                false
                            });
                        }
                        catch (System.Reflection.TargetInvocationException ex)
                        {
                            InGameAssert.Fail(
                                "setup: DiscardActiveTreeForSuppressedSceneExit threw " +
                                (ex.InnerException != null ? ex.InnerException.GetType().Name : ex.GetType().Name)
                                + ": " + (ex.InnerException != null ? ex.InnerException.Message : ex.Message));
                        }
                    }
                    InGameAssert.IsFalse(Flight.IsRecording,
                        "setup: the session recording must be stopped before the cell starts its own");
                    InGameAssert.IsTrue(Flight.ActiveTreeForSerialization == null,
                        "setup: the session tree must be discarded before the cell creates its own");
                }

                TransportTank = FindResourceBearingPart(ActiveVessel, TransferResourceName);
                if (TransportTank == null && needsCargo)
                {
                    InGameAssert.Skip(
                        "Active vessel carries no part with a " + TransferResourceName +
                        " resource; this category needs a transport that can move cargo");
                }

                priorObserver = ParsekLog.TestObserverForTesting;
                Action<string> prior = priorObserver;
                ParsekLog.TestObserverForTesting = line =>
                {
                    captured.Add(line);
                    if (prior != null) prior(line);
                };
                ParsekLog.Info("TestRunner",
                    "RouteDockCapture setup: cell=" + CellName + " run=" + RunId +
                    " vessel='" + ActiveVessel.vesselName + "' parts=" + ActiveVessel.parts.Count.ToString(IC));
            }

            // ----------------------------------------------------------
            // Fixture provisioning
            // ----------------------------------------------------------

            internal IEnumerator AttachTransportDockPort()
            {
                uint pid = SpawnSinglePartVessel(
                    DockPortPartName, RunId + "-tport", VesselType.Probe,
                    ActiveVessel, TransportPortOffsetMeters);
                if (pid == 0)
                    InGameAssert.Skip("Transport docking-port spawn failed (SpawnAtPosition returned 0)");

                Vessel spawned = null;
                IEnumerator wait = WaitForSpawnedVesselLive(pid, "transport-port", v => spawned = v);
                while (wait.MoveNext()) yield return wait.Current;
                if (spawned == null)
                {
                    InGameAssert.Skip(
                        "Spawned transport docking port pid=" + pid.ToString(IC) +
                        " never became loaded+unpacked within " +
                        SpawnLoadTimeoutSeconds.ToString("R", IC) + "s");
                }
                spawnedVessels.Add(spawned);

                Part port = spawned.rootPart;
                InGameAssert.IsNotNull(port, "spawned docking-port vessel must have a root part");
                InGameAssert.IsNotNull(port.FindModuleImplementing<ModuleDockingNode>(),
                    "the spawned transport port must carry ModuleDockingNode (live part, not prefab)");

                port.Couple(ActiveVessel.rootPart);
                for (int i = 0; i < SettleFrames; i++)
                    yield return null;
                InGameAssert.AreEqual(ActiveVessel, port.vessel,
                    "the transport docking port must belong to the active vessel after Part.Couple");
                TransportPort = port;
                attachedRoots.Add(port);
            }

            /// <summary>
            /// Builds one partner vessel ROOTED ON A COMMAND PART. The probe
            /// core is spawned first and becomes the rig's vessel root; the
            /// docking port, tank and container are spawned separately and
            /// coupled onto it PRE-RECORDING (so no route window opens). The
            /// command part is what makes the undocked half pass
            /// <c>ParsekFlight.IsTrackableVessel</c> - without it
            /// <c>DeferredUndockBranch</c> classifies the split as debris and
            /// the route window never completes (flight 1's failure, five cells
            /// at once). See the class remarks.
            /// </summary>
            internal IEnumerator BuildPartnerRig(
                PartnerRig rig, double[] offsets, bool withTank, bool withContainer)
            {
                uint rootPid = SpawnSinglePartVessel(
                    CommandPartName, RunId + "-p" + rig.Label + "-core", VesselType.Probe,
                    ActiveVessel, offsets[0]);
                if (rootPid == 0)
                    InGameAssert.Skip("Partner " + rig.Label + " command core spawn failed");
                Vessel partnerVessel = null;
                IEnumerator wait = WaitForSpawnedVesselLive(
                    rootPid, "partner-" + rig.Label + "-core", v => partnerVessel = v);
                while (wait.MoveNext()) yield return wait.Current;
                if (partnerVessel == null)
                    InGameAssert.Skip("Partner " + rig.Label + " command core never became loaded+unpacked");
                spawnedVessels.Add(partnerVessel);
                rig.Vessel = partnerVessel;
                rig.Root = partnerVessel.rootPart;
                InGameAssert.IsNotNull(rig.Root.FindModuleImplementing<ModuleCommand>(),
                    "the partner rig must be rooted on a part carrying ModuleCommand, or the undocked " +
                    "half is debris and DeferredUndockBranch never reaches CreateSplitBranch");

                IEnumerator addPort = AddPartToRig(
                    rig, DockPortPartName, "port", offsets[1], p => rig.Port = p);
                while (addPort.MoveNext()) yield return addPort.Current;
                InGameAssert.IsNotNull(rig.Port.FindModuleImplementing<ModuleDockingNode>(),
                    "the partner's coupling part must carry ModuleDockingNode - the classifier's " +
                    "DockingPort branch requires one on BOTH endpoints");
                attachedRoots.Add(rig.Port);

                if (withTank)
                {
                    IEnumerator addTank = AddPartToRig(
                        rig, TankPartName, "tank", offsets[2], p => rig.Tank = p);
                    while (addTank.MoveNext()) yield return addTank.Current;
                }
                if (withContainer)
                {
                    IEnumerator addBox = AddPartToRig(
                        rig, ContainerPartName, "box", offsets[3], p => rig.Container = p);
                    while (addBox.MoveNext()) yield return addBox.Current;
                }

                // NO VESSEL TYPE IS STAMPED (P12). The rig used to declare a Base-typed
                // partner because the start-docked rule selected the Base / Station half of
                // the seam. That rule is gone: bases are ordinary vessels, and the origin is
                // bound at the UNDOCK to the half the RUN was not flying. The rig
                // therefore leaves whatever type the spawn and the couples produce, which is
                // ALSO the more honest subject - it is what a stock-built base actually reads
                // as (no stock part declares Base or Station).
                InGameAssert.IsTrue(ParsekFlight.IsTrackableVessel(rig.Vessel),
                    "the assembled partner rig must be TRACKABLE before it is ever docked - the " +
                    "undock split is filtered by this exact predicate, and an untrackable half " +
                    "silently skips CreateSplitBranch and leaves the route window open");
                ParsekLog.Info("TestRunner",
                    "RouteDockCapture partner rig " + rig.Label + " built: pid=" +
                    rig.Vessel.persistentId.ToString(IC) + " parts=" + rig.Vessel.parts.Count.ToString(IC) +
                    " root=" + CommandPartName + " type=" + rig.Vessel.vesselType + " trackable=True");
            }

            /// <summary>Pre-recording couple of one extra part onto the partner
            /// root. Pre-recording by construction, so no route window opens.</summary>
            private IEnumerator AddPartToRig(
                PartnerRig rig, string partName, string label, double offset, Action<Part> assign)
            {
                uint pid = SpawnSinglePartVessel(
                    partName, RunId + "-p" + rig.Label + "-" + label, VesselType.Probe,
                    ActiveVessel, offset);
                if (pid == 0)
                    InGameAssert.Skip("Partner " + rig.Label + " " + label + " spawn failed");
                Vessel spawned = null;
                IEnumerator wait = WaitForSpawnedVesselLive(
                    pid, "partner-" + rig.Label + "-" + label, v => spawned = v);
                while (wait.MoveNext()) yield return wait.Current;
                if (spawned == null)
                    InGameAssert.Skip("Partner " + rig.Label + " " + label + " never became live");
                spawnedVessels.Add(spawned);

                Part part = spawned.rootPart;
                part.Couple(rig.Root);
                for (int i = 0; i < SettleFrames; i++)
                    yield return null;
                InGameAssert.AreEqual(rig.Vessel, part.vessel,
                    "the partner " + label + " must join the partner vessel after Part.Couple");
                assign(part);
            }

            /// <summary>
            /// The EVA-construction attach: <c>Part.OnAttachFlight</c> on a
            /// spawned part, mirroring
            /// <c>EVAConstructionModeEditor.AttachPart</c>. The donor vessel is
            /// torn down the way <c>Part.Couple</c> tears its own down, minus
            /// the coupling event that would open a second route window.
            /// </summary>
            internal IEnumerator AttachDriftPartTo(Part parentPart)
            {
                DriftPartPid = 0u;
                uint pid = SpawnSinglePartVessel(
                    DriftPartName, RunId + "-drift", VesselType.Probe,
                    ActiveVessel, DriftPartOffsetMeters);
                if (pid == 0)
                    InGameAssert.Skip("Drift part spawn failed (SpawnAtPosition returned 0)");
                Vessel spawned = null;
                IEnumerator wait = WaitForSpawnedVesselLive(pid, "drift", v => spawned = v);
                while (wait.MoveNext()) yield return wait.Current;
                if (spawned == null)
                    InGameAssert.Skip("Drift part never became loaded+unpacked");

                Part part = spawned.rootPart;
                uint driftPid = part.persistentId;
                Vessel donor = spawned;

                donor.parts.Remove(part);
                if (donor.Parts != null)
                    donor.Parts.Remove(part);
                part.OnAttachFlight(parentPart);
                try
                {
                    donor.OnJustAboutToBeDestroyed();
                }
                catch (Exception ex)
                {
                    ParsekLog.Verbose("TestRunner",
                        "RouteDockCapture drift: donor OnJustAboutToBeDestroyed threw " +
                        ex.GetType().Name + " (ignored; the vessel is being destroyed)");
                }
                UnityEngine.Object.DestroyImmediate(donor);
                spawnedVessels.Remove(spawned);

                for (int i = 0; i < SettleFrames; i++)
                    yield return null;

                DriftPartPid = driftPid;
                ParsekLog.Info("TestRunner",
                    "RouteDockCapture drift attach: part=" + DriftPartName +
                    " pid=" + driftPid.ToString(IC) +
                    " parent=" + (parentPart != null ? parentPart.partInfo.name : "<null>") +
                    " via=Part.OnAttachFlight (no onPartCouple by design)");
            }

            // ----------------------------------------------------------
            // Recording / dock / undock
            // ----------------------------------------------------------

            internal IEnumerator StartRecordingAndWait()
            {
                Flight.StartRecording(suppressStartScreenMessage: true);
                IEnumerator wait = WaitUntil(() => Flight.IsRecording,
                    RecordingStartTimeoutSeconds, "recording start");
                while (wait.MoveNext()) yield return wait.Current;
                InGameAssert.IsTrue(Flight.IsRecording,
                    "StartRecording did not start within " +
                    RecordingStartTimeoutSeconds.ToString("R", IC) + "s");
                tree = Flight.ActiveTreeForSerialization;
                InGameAssert.IsNotNull(tree, "Active tree should exist while recording");
            }

            internal IEnumerator CoupleAndAwaitWindow(PartnerRig rig)
            {
                InGameAssert.IsNotNull(TransportPort, "the transport docking port must be attached first");
                IEnumerator ready = WaitUntil(() => Flight.IsRecording,
                    RecordingStartTimeoutSeconds, "recorder ready before couple");
                while (ready.MoveNext()) yield return ready.Current;
                InGameAssert.IsTrue(Flight.IsRecording,
                    "the recorder must be recording before the dock");

                uint partnerPid = rig.Vessel != null ? rig.Vessel.persistentId : 0u;
                int before = captured.Count;
                // The PORT couples, not the rig root: `Part.Couple` begins with
                // `SetHierarchyRoot(this)`, so coupling a child port re-roots
                // the rig's own subtree at the port and carries the command
                // core across as its child.
                rig.Port.Couple(TransportPort);
                IEnumerator wait = WaitUntil(
                    () => FindFrom(before, IsWindowCapturedLine),
                    CoupleEventTimeoutSeconds, "route window capture after dock");
                while (wait.MoveNext()) yield return wait.Current;

                InGameAssert.IsTrue(
                    FindFrom(before, l =>
                        IsProducerClassifiedLine(l) && l.Contains("kind=DockingPort")
                        && l.Contains("fromPart=" + DockPortPartName)
                        && l.Contains("toPart=" + DockPortPartName)
                        && l.Contains("involvesEva=False")),
                    "the port-to-port couple must classify kind=DockingPort on the real onPartCouple " +
                    "(ModuleDockingNode on BOTH endpoints)");
                InGameAssert.IsTrue(
                    FindFrom(before, l => IsWindowCapturedLine(l) && l.Contains("kind=DockingPort")),
                    "the captured route window must log kind=DockingPort (timeout " +
                    CoupleEventTimeoutSeconds.ToString("R", IC) + "s)");

                string childId = tree.ActiveRecordingId;
                Recording child;
                InGameAssert.IsTrue(
                    !string.IsNullOrEmpty(childId)
                        && tree.Recordings.TryGetValue(childId, out child) && child != null,
                    "dock-merged child recording '" + (childId ?? "<null>") + "' not found in the tree");
                tree.Recordings.TryGetValue(childId, out child);
                InGameAssert.IsTrue(
                    child.RouteConnectionWindows != null && child.RouteConnectionWindows.Count == 1,
                    "the dock-merged child must carry exactly one route connection window, got " +
                    (child.RouteConnectionWindows != null
                        ? child.RouteConnectionWindows.Count.ToString(IC) : "0"));

                RouteConnectionWindow window = child.RouteConnectionWindows[0];
                InGameAssert.AreEqual(partnerPid, window.TransferTargetVesselPid,
                    "the window endpoint must be the docked partner vessel's pre-couple pid");
                InGameAssert.IsFalse(double.IsNaN(window.DockUT), "the window must carry a DockUT");
                InGameAssert.IsFalse(window.IsComplete, "the window must be incomplete before the undock");
                Windows.Add(window);
                WindowRecordingId = childId;
                rig.LastWindow = window;
            }

            internal IEnumerator UndockAndAwaitCompletion(PartnerRig rig)
            {
                IEnumerator ready = WaitUntil(() => Flight.IsRecording,
                    RecordingStartTimeoutSeconds, "recorder restart on dock-merged child");
                while (ready.MoveNext()) yield return ready.Current;

                int before = captured.Count;
                // `rootPartUId` names the COMMAND CORE, which is what stock's
                // DOCKEDVESSEL bookkeeping stores, so the split half re-roots
                // at a trackable part. If the lookup ever fails Part.Undock
                // roots at the undocked part instead and the core still rides
                // along, so the trackability guarantee does not depend on it.
                var info = new DockedVesselInfo
                {
                    name = RunId + "-p" + rig.Label + "-undocked",
                    vesselType = VesselType.Probe,
                    rootPartUId = rig.Root.flightID
                };
                rig.Port.Undock(info);
                IEnumerator wait = WaitUntil(
                    () => FindFrom(before, IsWindowCompletedLine),
                    UndockEventTimeoutSeconds, "route window completion after undock");
                while (wait.MoveNext()) yield return wait.Current;

                // THE CAUSE ASSERT COMES FIRST, deliberately. Flight 1 reported
                // "the undock must complete the route window ... (timeout 15s)"
                // five times, which names the SYMPTOM; the cause was one line
                // earlier in the log (`is not trackable (debris)`). Checking
                // trackability before the completion assert means a future
                // regression of the same shape says so directly.
                InGameAssert.IsFalse(
                    FindFrom(before, l => l.Contains("is not trackable (debris)")),
                    "DeferredUndockBranch classified the undocked half as DEBRIS, so CreateSplitBranch " +
                    "never ran and the route window could never complete - the rig lost its " +
                    "ModuleCommand part (ParsekFlight.IsTrackableVessel)");
                InGameAssert.IsTrue(ParsekFlight.IsTrackableVessel(rig.Port.vessel),
                    "the undocked half must still be TRACKABLE (SpaceObject, EVA, or a part carrying " +
                    "ModuleCommand) or no split branch is created at all");
                InGameAssert.IsTrue(
                    FindFrom(before, IsWindowCompletedLine),
                    "the undock must complete the route window through the real onVesselsUndocking split " +
                    "(timeout " + UndockEventTimeoutSeconds.ToString("R", IC) + "s)");
                InGameAssert.IsTrue(rig.LastWindow.IsComplete,
                    "the window must be complete after the undock");
                InGameAssert.IsTrue(rig.LastWindow.UndockUT >= rig.LastWindow.DockUT,
                    "the undock UT must not precede the dock UT");
                if (rig.Vessel == null || rig.Vessel.state == Vessel.State.DEAD)
                    rig.Vessel = rig.Port.vessel;
            }

            // ----------------------------------------------------------
            // Cargo mutation
            // ----------------------------------------------------------

            internal void SetResourceAmount(Part part, string resourceName, double amount)
            {
                PartResource res = FindResource(part, resourceName);
                if (res == null) return;
                res.amount = amount;
                ParsekLog.Verbose("TestRunner",
                    "RouteDockCapture resource set: part=" + part.partInfo.name +
                    " pid=" + part.persistentId.ToString(IC) + " " + resourceName +
                    "=" + amount.ToString("F2", IC) + "/" + res.maxAmount.ToString("F2", IC));
            }

            internal void SetResourceAmountToHalf(Part part, string resourceName)
            {
                PartResource res = FindResource(part, resourceName);
                if (res == null) return;
                SetResourceAmount(part, resourceName, res.maxAmount * 0.5);
            }

            /// <summary>Moves as much of <paramref name="resourceName"/> as both
            /// tanks allow and returns the amount ACTUALLY moved (the window's
            /// manifests are corner differences of the real tanks, so the moved
            /// amount is the expectation - never the requested one).</summary>
            internal double TransferResource(Part from, Part to, string resourceName, double requested)
            {
                PartResource src = FindResource(from, resourceName);
                PartResource dst = FindResource(to, resourceName);
                if (src == null || dst == null)
                {
                    ParsekLog.Warn("TestRunner",
                        "RouteDockCapture transfer skipped: " + resourceName +
                        " missing on " + (src == null ? "source" : "destination"));
                    return 0.0;
                }
                double moved = RouteDockCaptureMath.ResolveTransferAmount(
                    src.amount, dst.maxAmount - dst.amount, requested);
                if (moved <= 0.0)
                    return 0.0;
                src.amount -= moved;
                dst.amount += moved;
                ParsekLog.Info("TestRunner",
                    "RouteDockCapture transfer: " + resourceName + " moved=" + moved.ToString("F2", IC) +
                    " fromPid=" + from.persistentId.ToString(IC) +
                    " toPid=" + to.persistentId.ToString(IC));
                return moved;
            }

            /// <summary>
            /// Moves ONE quantity-1 stored cargo item across the docked stack
            /// through the stock API (<c>StoreCargoPartAtSlot</c> +
            /// <c>ClearPartAtSlot</c>, the pair
            /// <c>LogisticsRouteProofRuntimeTests</c> already drives live), and
            /// returns its logistics identity hash. Null (with a skip reason)
            /// when the live containers cannot supply the move.
            /// </summary>
            internal string MoveOneStoredCargoItem(bool fromEndpointSide, PartnerRig rig, out string skipReason)
            {
                skipReason = null;
                if (rig.Container == null)
                {
                    skipReason = "the partner rig carries no cargo container";
                    return null;
                }
                var destModule = rig.Container.FindModuleImplementing<ModuleInventoryPart>();
                if (destModule == null)
                {
                    skipReason = "the partner container has no ModuleInventoryPart";
                    return null;
                }
                int destSlot = destModule.FirstEmptySlot();
                if (destSlot < 0)
                {
                    skipReason = "the partner container has no empty slot";
                    return null;
                }

                Vessel merged = rig.Root.vessel;
                ConfigNode before = FlightRecorder.TryBackupSnapshot(merged);
                if (before == null)
                {
                    skipReason = "could not snapshot the merged vessel before the cargo move";
                    return null;
                }

                for (int p = 0; p < merged.parts.Count; p++)
                {
                    Part part = merged.parts[p];
                    if (part == null || part.Modules == null) continue;
                    bool onEndpointSide = IsPartOfRig(part, rig);
                    if (onEndpointSide != fromEndpointSide) continue;
                    for (int m = 0; m < part.Modules.Count; m++)
                    {
                        var module = part.Modules[m] as ModuleInventoryPart;
                        if (module == null || module.storedParts == null) continue;
                        for (int slot = 0; slot < module.InventorySlots; slot++)
                        {
                            if (!module.storedParts.ContainsKey(slot)) continue;
                            StoredPart stored = module.storedParts[slot];
                            if (stored == null || stored.quantity != 1
                                || string.IsNullOrEmpty(stored.partName) || stored.snapshot == null)
                            {
                                continue;
                            }
                            InventoryPayloadItem payload = FindUniquePayloadByPartName(
                                before, part.persistentId, stored.partName);
                            if (payload == null || string.IsNullOrEmpty(payload.IdentityHash))
                                continue;

                            if (!destModule.StoreCargoPartAtSlot(stored.snapshot, destSlot))
                                continue;
                            module.ClearPartAtSlot(slot);
                            ParsekLog.Info("TestRunner",
                                "RouteDockCapture cargo move: part=" + stored.partName +
                                " hash=" + payload.IdentityHash +
                                " fromPid=" + part.persistentId.ToString(IC) + " slot=" + slot.ToString(IC) +
                                " toPid=" + rig.Container.persistentId.ToString(IC) +
                                " slot=" + destSlot.ToString(IC));
                            return payload.IdentityHash;
                        }
                    }
                }

                skipReason = "no quantity-1 stored cargo item was found on the " +
                    (fromEndpointSide ? "endpoint" : "transport") +
                    " side of the docked stack (the host craft needs a filled ModuleInventoryPart)";
                return null;
            }

            /// <summary>
            /// Whether <paramref name="part"/> belongs to the partner rig
            /// inside the MERGED stack. The walk tests every known rig part,
            /// not just the vessel root, because Part.Couple's
            /// SetHierarchyRoot INVERTS the rig's parent links at the dock:
            /// the port becomes the local root and the command core becomes its
            /// child, so a walk that only looked for the core would miss the
            /// port and answer "transport side" for the endpoint's own parts.
            /// </summary>
            private static bool IsPartOfRig(Part part, PartnerRig rig)
            {
                Part walk = part;
                while (walk != null)
                {
                    if (walk == rig.Root || walk == rig.Port
                        || walk == rig.Tank || walk == rig.Container)
                    {
                        return true;
                    }
                    walk = walk.parent;
                }
                return false;
            }

            // ----------------------------------------------------------
            // Verdict
            // ----------------------------------------------------------

            internal void RunAnalysisAndPass(
                int completeWindows,
                RouteConnectionKind kind,
                int deliveryResources,
                int deliveryInventory,
                int pickupResources,
                int pickupInventory,
                string detail)
            {
                if (Flight.IsRecording)
                    Flight.StopRecording();

                // RE-DERIVE THE TREE HANDLE. `tree` was bound at StartRecordingAndWait,
                // and a cell that drives an undock SPLIT with the recorder running can
                // leave that handle behind: CreateSplitBranch mutates the active tree, and
                // the stop's finalize can re-point what ParsekFlight considers active. The
                // window-centric cells split once, at the end, and never notice; the
                // start-docked subject splits TWICE (the depot leaves before any window
                // exists), which is where H57's first two flights died with a bare NRE in
                // this tail. Prefer the live active tree, keep the bound one as fallback,
                // and NAME the state instead of dereferencing null.
                RecordingTree analysisTree = Flight.ActiveTreeForSerialization ?? tree;
                if (analysisTree != null && !ReferenceEquals(analysisTree, tree))
                {
                    ParsekLog.Verbose("TestRunner",
                        "RouteDockCapture analysis tree refreshed: cell=" + CellName +
                        " bound=" + (tree != null ? (tree.Id ?? "<unnamed>") : "<null>") +
                        " live=" + (analysisTree.Id ?? "<unnamed>"));
                    tree = analysisTree;
                }
                InGameAssert.IsNotNull(analysisTree,
                    "no RecordingTree to analyse: the handle bound at StartRecordingAndWait is null " +
                    "and ParsekFlight has no active tree after the stop (cell=" + CellName + ")");

                RouteAnalysisResult analysis;
                try
                {
                    analysis = RouteAnalysisEngine.AnalyzeTree(analysisTree);
                }
                catch (Exception ex)
                {
                    // THE RUNNER LOGS ONLY THE MESSAGE, so an exception raised here reaches
                    // the census as a bare "Object reference not set to an instance of an
                    // object." with no site. Name the site before rethrowing.
                    ParsekLog.Warn("TestRunner", FormatFailureSite("AnalyzeTree", CellName, ex));
                    throw;
                }
                InGameAssert.IsNotNull(analysis, "AnalyzeTree returned null");
                // The cell's OWN construction rules three statuses out: a
                // completed DockingPort window exists, so proof is present and
                // the kind is supported, and the windows carry distinct finite
                // DockUTs so the M4a ordering cannot fail. Everything else
                // (above all the origin workflow gate, which depends on how the
                // host's root recording was born) is MEASURED into the pass
                // line rather than pinned - a lane that pinned Eligible here
                // would be asserting a property of the fixture, not of the
                // capture path this category exists to gate.
                InGameAssert.AreNotEqual(RouteAnalysisStatus.MissingRouteProof, analysis.Status,
                    "a completed route window exists, so analysis must not report MissingRouteProof");
                InGameAssert.AreNotEqual(RouteAnalysisStatus.UnsupportedConnectionKind, analysis.Status,
                    "a DockingPort window must never fail closed as an unsupported producer");
                InGameAssert.AreNotEqual(RouteAnalysisStatus.MultipleConnectionWindows, analysis.Status,
                    "the windows carry distinct finite DockUTs, so they must be orderable");

                int stops = analysis.Stops != null ? analysis.Stops.Count : 0;
                ParsekLog.Info("TestRunner",
                    RouteDockCaptureMath.FormatPassLine(
                        CellName, RunId, completeWindows, kind, true,
                        deliveryResources, deliveryInventory, pickupResources, pickupInventory,
                        detail + ";analysis=" + analysis.Status + ";stops=" + stops.ToString(IC)));
            }

            // ----------------------------------------------------------
            // Teardown
            // ----------------------------------------------------------

            internal void Teardown()
            {
                ParsekLog.TestObserverForTesting = priorObserver;
                try
                {
                    if (Flight != null)
                    {
                        if (Flight.IsRecording)
                            Flight.StopRecording();
                        if (Flight.ActiveTreeForSerialization != null)
                            Flight.AutoDiscardIdleActiveTree("RouteDockCapture test cleanup");
                    }
                }
                catch (Exception ex)
                {
                    ParsekLog.Warn("TestRunner",
                        "RouteDockCapture cleanup: recording/tree teardown failed (" +
                        ex.GetType().Name + ": " + ex.Message + ")");
                }

                int detached = 0, destroyed = 0, failures = 0;
                for (int i = attachedRoots.Count - 1; i >= 0; i--)
                {
                    Part part = attachedRoots[i];
                    try
                    {
                        if (part == null || part.vessel == null) continue;
                        if (ActiveVessel != null && part.vessel == ActiveVessel)
                        {
                            part.Undock(new DockedVesselInfo
                            {
                                name = "RouteDockCapture cleanup",
                                vesselType = VesselType.Probe,
                                rootPartUId = part.flightID
                            });
                            detached++;
                        }
                        if (part.vessel != null && part.vessel != ActiveVessel)
                        {
                            part.vessel.Die();
                            destroyed++;
                        }
                    }
                    catch (Exception ex)
                    {
                        failures++;
                        ParsekLog.Warn("TestRunner",
                            "RouteDockCapture cleanup: part teardown failed (" +
                            ex.GetType().Name + ": " + ex.Message + ")");
                    }
                }
                for (int i = 0; i < spawnedVessels.Count; i++)
                {
                    try
                    {
                        Vessel v = spawnedVessels[i];
                        if (v != null && v != ActiveVessel && v.state != Vessel.State.DEAD)
                        {
                            v.Die();
                            destroyed++;
                        }
                    }
                    catch (Exception ex)
                    {
                        failures++;
                        ParsekLog.Warn("TestRunner",
                            "RouteDockCapture cleanup: spawned vessel teardown failed (" +
                            ex.GetType().Name + ": " + ex.Message + ")");
                    }
                }
                ParsekLog.Verbose("TestRunner",
                    "RouteDockCapture cleanup: cell=" + CellName +
                    " detached=" + detached.ToString(IC) + " destroyed=" + destroyed.ToString(IC) +
                    " failures=" + failures.ToString(IC) +
                    " (baseline quickload restores the active vessel)");
            }
        }

        /// <summary>
        /// One spawned partner vessel and the parts of it the cells touch.
        /// <see cref="Root"/> is the COMMAND core (the vessel root, and the
        /// reason the undocked half is trackable); <see cref="Port"/> is the
        /// docking port that is actually coupled and undocked. They are
        /// deliberately different parts - see the class remarks.
        /// </summary>
        private sealed class PartnerRig
        {
            internal readonly string Label;
            internal Vessel Vessel;
            internal Part Root;
            internal Part Port;
            internal Part Tank;
            internal Part Container;
            internal RouteConnectionWindow LastWindow;

            internal PartnerRig(string label) { Label = label; }
        }

        // ==================================================================
        // Spawn helpers (deliberate self-contained copies of the claw cell's,
        // relabelled: a shared extraction would refactor a FLOWN gate)
        // ==================================================================

        private static uint SpawnSinglePartVessel(
            string partName, string vesselName, VesselType vtype, Vessel anchor, double offsetMeters)
        {
            CelestialBody body = anchor.mainBody;
            double ut = Planetarium.GetUniversalTime();
            double lat = anchor.latitude;
            double lon = anchor.longitude;
            double alt = anchor.altitude + 1.0;

            TerminalState? terminal = null;
            Orbit spawnOrbit = null;
            if (anchor.Landed || anchor.Splashed)
            {
                double cosLat = Math.Cos(lat * Math.PI / 180.0);
                double lonOffsetDeg = offsetMeters / ((body.Radius + alt) * cosLat) * (180.0 / Math.PI);
                lon += lonOffsetDeg;
                terminal = anchor.Landed ? TerminalState.Landed : TerminalState.Splashed;
            }
            else
            {
                spawnOrbit = BuildCoOrbitalSpawnOrbit(anchor, offsetMeters, ut, out string orbitFailReason);
                if (spawnOrbit == null)
                {
                    ParsekLog.Warn("TestRunner",
                        "RouteDockCapture spawn: cannot derive a co-orbital orbit for '" + vesselName +
                        "' from anchor '" + anchor.vesselName + "' (" + orbitFailReason +
                        "); returning pid=0 so the caller skips");
                    return 0;
                }
                terminal = TerminalState.Orbiting;
            }

            uint flightId = ShipConstruction.GetUniqueFlightID(HighLogic.CurrentGame.flightState);
            ConfigNode partNode = ProtoVessel.CreatePartNode(partName, flightId);
            Orbit orbit = new Orbit(
                anchor.orbit.inclination, anchor.orbit.eccentricity, anchor.orbit.semiMajorAxis,
                anchor.orbit.LAN, anchor.orbit.argumentOfPeriapsis, anchor.orbit.meanAnomalyAtEpoch,
                anchor.orbit.epoch, body);
            ConfigNode vesselNode = ProtoVessel.CreateVesselNode(
                vesselName, vtype, orbit, 0, new[] { partNode });

            uint pid = VesselSpawner.SpawnAtPosition(
                vesselNode, body, lat, lon, alt,
                anchor.obt_velocity, ut,
                terminalState: terminal,
                orbitOverride: spawnOrbit);
            ParsekLog.Info("TestRunner",
                "RouteDockCapture spawn: part=" + partName + " vessel='" + vesselName +
                "' pid=" + pid.ToString(IC) + " offset=" + offsetMeters.ToString("F0", IC) +
                "m mode=" + (spawnOrbit != null ? "co-orbital" : "surface") +
                " lat=" + lat.ToString("F4", IC) + " lon=" + lon.ToString("F4", IC) +
                " alt=" + alt.ToString("F1", IC) +
                " terminal=" + (terminal.HasValue ? terminal.Value.ToString() : "<none>"));
            return pid;
        }

        private static Orbit BuildCoOrbitalSpawnOrbit(
            Vessel anchor, double offsetMeters, double ut, out string failReason)
        {
            Orbit src = anchor.orbit;
            if (src == null || src.referenceBody == null)
            {
                failReason = "anchor has no orbit / reference body";
                return null;
            }
            if (!TrajectoryMath.TryComputeCoOrbitalMeanAnomalyShift(
                    offsetMeters, anchor.obt_speed, src.semiMajorAxis,
                    src.referenceBody.gravParameter, out double meanAnomalyShift))
            {
                failReason = "degenerate anchor orbit";
                return null;
            }

            var orbit = new Orbit(
                src.inclination, src.eccentricity, src.semiMajorAxis, src.LAN,
                src.argumentOfPeriapsis, src.meanAnomalyAtEpoch + meanAnomalyShift,
                src.epoch, src.referenceBody);
            orbit.Init();
            orbit.UpdateFromUT(ut);
            failReason = null;
            return orbit;
        }

        private static IEnumerator WaitForSpawnedVesselLive(uint pid, string label, Action<Vessel> onLive)
        {
            float deadline = Time.realtimeSinceStartup + SpawnLoadTimeoutSeconds;
            bool hardened = false;
            int waitedFrames = 0;
            while (Time.realtimeSinceStartup < deadline)
            {
                Vessel v = FlightRecorder.FindVesselByPid(pid);
                if (v != null && v.loaded && v.parts != null && v.parts.Count > 0)
                {
                    if (!hardened)
                    {
                        GhostMapPresence.HardenGhostVesselPartPhysics(v, "RouteDockCapture " + label + " fixture");
                        hardened = true;
                    }
                    if (!v.packed)
                    {
                        ParsekLog.Verbose("TestRunner",
                            "RouteDockCapture " + label + " live after " + waitedFrames.ToString(IC) +
                            " frame(s): pid=" + pid.ToString(IC) + " parts=" + v.parts.Count.ToString(IC));
                        onLive(v);
                        yield break;
                    }
                }
                waitedFrames++;
                yield return null;
            }
            ParsekLog.Warn("TestRunner",
                "RouteDockCapture " + label + " wait timed out after " +
                SpawnLoadTimeoutSeconds.ToString("R", IC) + "s (pid=" + pid.ToString(IC) + ")");
        }

        private static IEnumerator WaitUntil(Func<bool> condition, float timeoutSeconds, string what)
        {
            float deadline = Time.realtimeSinceStartup + timeoutSeconds;
            while (Time.realtimeSinceStartup < deadline)
            {
                if (condition())
                    yield break;
                yield return null;
            }
            ParsekLog.Verbose("TestRunner",
                "RouteDockCapture wait timed out after " + timeoutSeconds.ToString("R", IC) + "s: " + what);
        }

        // ==================================================================
        // Small shared predicates
        // ==================================================================

        private static Part PrefabPart(string name)
        {
            AvailablePart info = PartLoader.getPartInfoByName(name);
            return info != null ? info.partPrefab : null;
        }

        /// <summary>
        /// Stamps the post-dock bookkeeping stock's <c>ModuleDockingNode.DockToVessel</c>
        /// writes, on both ends of a port pair that is about to be coupled with a RAW
        /// <c>Part.Couple</c>. MUST be called BEFORE the couple: <c>vesselInfo</c> records
        /// each half's PRE-dock vessel identity, which is unrecoverable afterwards.
        ///
        /// <para>Why the cells need it. <c>Part.Couple</c> is not the docking FSM - which is
        /// exactly what the five capture cells want (a port-to-port couple that the real
        /// <c>onPartCouple</c> classifies with no FSM in the way, and no magnetic acquire to
        /// drive between two spawned parts 15 m apart). But it leaves the node's own
        /// docked-partner record empty, and that record is what the start-docked origin
        /// producer reads (<c>RouteProofCapture.IsSettledDockSeam</c>). A real in-game dock
        /// always writes it, and it round-trips through the node's DOCKEDVESSEL / dockUId
        /// save keys, so a cell that skipped this step would be testing a world state the
        /// game never produces.</para>
        ///
        /// <para>The three assignments below are quoted from the decompiled
        /// <c>DockToVessel</c> (name / vesselType / rootPartUId per half) plus the FSM's own
        /// <c>dockedPartUId = otherNode.part.flightID</c>. WHAT IS DELIBERATELY NOT WRITTEN:
        /// <c>otherNode</c> and the FSM state. Assigning <c>otherNode</c> while a node sits
        /// in <c>Ready</c> arms the acquire / node-distance events, and
        /// <c>on_nodeDistance</c>'s handler nulls <c>vesselInfo</c> straight back out - so
        /// stamping it would silently undo the stamp. The producer reads neither.</para>
        ///
        /// <para>STANDING CAVEAT, stated rather than buried: the cell writes the two fields
        /// the predicate reads, so this half of the gate is a stock-contract emulation, not
        /// an independent measurement. What it still buys is the whole live producer path -
        /// walk the parts, find the node, resolve the partner ON THIS vessel, build the
        /// merged-vessel candidate, run the resolver, populate the descriptor and the
        /// manifests - which no headless test can drive.</para>
        /// </summary>
        private static void StampStockDockBookkeeping(Part portA, Part portB)
        {
            InGameAssert.IsNotNull(portA, "dock bookkeeping needs a live port A");
            InGameAssert.IsNotNull(portB, "dock bookkeeping needs a live port B");
            ModuleDockingNode nodeA = portA.FindModuleImplementing<ModuleDockingNode>();
            ModuleDockingNode nodeB = portB.FindModuleImplementing<ModuleDockingNode>();
            InGameAssert.IsNotNull(nodeA, "port A must carry ModuleDockingNode");
            InGameAssert.IsNotNull(nodeB, "port B must carry ModuleDockingNode");
            Vessel vesselA = portA.vessel;
            Vessel vesselB = portB.vessel;
            InGameAssert.IsNotNull(vesselA, "port A must still be on a live vessel (call BEFORE the couple)");
            InGameAssert.IsNotNull(vesselB, "port B must still be on a live vessel (call BEFORE the couple)");
            InGameAssert.AreNotEqual(vesselA, vesselB,
                "the two halves must still be SEPARATE vessels when the bookkeeping is stamped - " +
                "a same-vessel pair is DockToSameVessel, which writes no vesselInfo");

            nodeA.vesselInfo = new DockedVesselInfo
            {
                name = vesselA.vesselName,
                vesselType = vesselA.vesselType,
                rootPartUId = vesselA.rootPart != null ? vesselA.rootPart.flightID : portA.flightID
            };
            nodeB.vesselInfo = new DockedVesselInfo
            {
                name = vesselB.vesselName,
                vesselType = vesselB.vesselType,
                rootPartUId = vesselB.rootPart != null ? vesselB.rootPart.flightID : portB.flightID
            };
            nodeA.dockedPartUId = portB.flightID;
            nodeB.dockedPartUId = portA.flightID;

            ParsekLog.Verbose("TestRunner",
                "RouteDockCapture dock bookkeeping stamped: aPart=" + portA.flightID.ToString(IC) +
                " bPart=" + portB.flightID.ToString(IC) +
                " aVessel='" + vesselA.vesselName + "' bVessel='" + vesselB.vesselName + "'");
        }

        /// <summary>
        /// One grep-stable line naming WHERE a cell died. `InGameTestRunner` records only
        /// `ex.Message`, so a bare NRE reaches the census with no site at all - which is
        /// exactly what H57's first two flights produced. Emitted at Warn immediately
        /// before the rethrow, so the located line sits directly above the runner's
        /// FAILED line in KSP.log.
        /// </summary>
        private static string FormatFailureSite(string step, string cell, Exception ex)
        {
            string frame = "<no stack>";
            if (ex != null && !string.IsNullOrEmpty(ex.StackTrace))
            {
                string[] frames = ex.StackTrace.Split('\n');
                for (int i = 0; i < frames.Length; i++)
                {
                    string candidate = frames[i].Trim();
                    if (candidate.Length > 0)
                    {
                        frame = candidate;
                        break;
                    }
                }
            }
            return "RouteDockCapture FAILURE SITE: cell=" + cell + " step=" + step
                + " exception=" + (ex != null ? ex.GetType().Name : "<null>")
                + " message=" + (ex != null ? ex.Message : "<null>")
                + " frame=" + frame;
        }

        private static bool IsProducerClassifiedLine(string line)
        {
            return line.Contains("[Flight]") && line.Contains("OnPartCouple producer classified");
        }

        private static bool IsWindowCapturedLine(string line)
        {
            return line.Contains("[Flight]") && line.Contains("Route proof dock window captured");
        }

        private static bool IsWindowCompletedLine(string line)
        {
            return line.Contains("[Flight]") && line.Contains("Route proof dock window completed on undock");
        }

        private static PartResource FindResource(Part part, string resourceName)
        {
            if (part == null || part.Resources == null)
                return null;
            for (int i = 0; i < part.Resources.Count; i++)
            {
                PartResource res = part.Resources[i];
                if (res != null && res.resourceName == resourceName)
                    return res;
            }
            return null;
        }

        private static Part FindResourceBearingPart(Vessel vessel, string resourceName)
        {
            if (vessel?.parts == null)
                return null;
            for (int i = 0; i < vessel.parts.Count; i++)
            {
                PartResource res = FindResource(vessel.parts[i], resourceName);
                if (res != null && res.maxAmount > 0.0)
                    return vessel.parts[i];
            }
            return null;
        }

        private static int ManifestCount(Dictionary<string, double> manifest)
        {
            return manifest != null ? manifest.Count : 0;
        }

        private static bool ContainsHash(List<InventoryPayloadItem> items, string hash)
        {
            if (items == null || string.IsNullOrEmpty(hash))
                return false;
            for (int i = 0; i < items.Count; i++)
            {
                if (items[i] != null && items[i].IdentityHash == hash)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// The unique payload for <paramref name="partName"/> inside one part's
        /// inventory in <paramref name="vesselSnapshot"/>, or null when it is
        /// absent or ambiguous. Same rule
        /// <c>LogisticsRouteProofRuntimeTests</c> uses; duplicated so the two
        /// cell files stay independently readable.
        /// </summary>
        private static InventoryPayloadItem FindUniquePayloadByPartName(
            ConfigNode vesselSnapshot, uint partPersistentId, string partName)
        {
            List<InventoryPayloadItem> items = VesselSnapshotOps.ExtractInventoryPayloadItems(
                vesselSnapshot, new List<uint> { partPersistentId });
            if (items == null)
                return null;
            InventoryPayloadItem found = null;
            for (int i = 0; i < items.Count; i++)
            {
                if (items[i] == null || items[i].PartName != partName)
                    continue;
                if (found != null)
                    return null;
                found = items[i];
            }
            return found;
        }
    }
}
