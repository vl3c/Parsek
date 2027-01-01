using System.Collections.Generic;

namespace Parsek
{
    internal enum RouteConnectionKind
    {
        None = 0,
        DockingPort = 1,
        Grapple = 2,
        StockCrossfeed = 3,
        Unknown = 4
    }

    internal struct RouteEndpoint
    {
        public uint VesselPersistentId;
        // The endpoint vessel's ROOT PART flightID, when known. Launch-unique and not
        // craft-baked, so it identifies a physical vessel where a persistentId cannot.
        // Set for a start-docked origin (where no pid is knowable at capture); zero for
        // KSC origins, dock-window endpoints and pre-2026-09-02 routes, which keep the
        // pid + proximity resolution they always had.
        public uint RootPartUId;
        // KSP's per-launch Vessel.id guid for VesselPersistentId, normalized, when the site
        // that stamped the pid could read one. Null/empty means UNKNOWN and never "a
        // different launch" (the VesselLaunchIdentity contract). It exists so the resolver's
        // PID step can be guid-gated: a persistentId is craft-baked and is reused verbatim on
        // every launch of the same .craft, so a bare pid match can name a DIFFERENT launch
        // standing where the depot was (RESOLVER-PID-STEP-NOT-GUID-GATED). Sparse on disk and
        // deliberately NOT hashed (see RouteProofHasher), so learning a second name for the
        // same vessel cannot re-key a route.
        public string LaunchGuid;
        public string BodyName;
        public double Latitude;
        public double Longitude;
        public double Altitude;
        public bool IsSurface;
    }

    internal sealed class InventoryPayloadItem
    {
        /// <summary>
        /// The stored part's KIND key, not a per-instance fingerprint (operator
        /// ruling 2026-09-02: parts inside an inventory are generic cargo; identity
        /// matters only while a part is PART OF A VESSEL). Computed by
        /// <see cref="VesselSnapshotOps.ComputeInventoryPayloadKindKey"/> from part
        /// name + variant + per-resource fill bucket, and by nothing else - module
        /// state is ignored entirely. The FIELD NAME and its serialized key
        /// (<c>identityHash</c> in RouteProofCodec / RouteCodec / GameAction) are
        /// unchanged from the pre-ruling contract so no persisted format moved and
        /// no schema generation was bumped; the codecs recompute this value from
        /// each item's STOREDPART snapshot on load instead
        /// (<see cref="VesselSnapshotOps.NormalizeLoadedInventoryPayloadItems"/>).
        /// </summary>
        public string IdentityHash;
        public string PartName;
        public string VariantName;
        public int Quantity;
        public int SlotsTaken;
        public Dictionary<string, ResourceAmount> StoredResources;
        public ConfigNode StoredPartSnapshot;

        /// <summary>The stored parts of <paramref name="inventory"/>, counted one by one (a
        /// manifest names equal parts once, with their quantity).</summary>
        internal static int CountUnits(List<InventoryPayloadItem> inventory)
        {
            int units = 0;
            for (int i = 0; inventory != null && i < inventory.Count; i++)
                units += inventory[i] != null && inventory[i].Quantity > 1 ? inventory[i].Quantity : 1;
            return units;
        }

        internal InventoryPayloadItem DeepClone()
        {
            return new InventoryPayloadItem
            {
                IdentityHash = IdentityHash,
                PartName = PartName,
                VariantName = VariantName,
                Quantity = Quantity,
                SlotsTaken = SlotsTaken,
                StoredResources = RouteProofMetadata.CloneResourceManifest(StoredResources),
                StoredPartSnapshot = StoredPartSnapshot != null ? StoredPartSnapshot.CreateCopy() : null
            };
        }
    }

    internal sealed class RouteConnectionWindow
    {
        public string WindowId;
        public double DockUT = double.NaN;
        public double UndockUT = double.NaN;
        public uint TransferTargetVesselPid;
        /// <summary>
        /// The ENDPOINT vessel's root part <c>flightID</c> at the dock, when it could be
        /// read; 0 otherwise. A <c>flightID</c> is assigned per launch and is NOT baked into
        /// the <c>.craft</c>, so this is the launch-unique identity that
        /// <see cref="TransferTargetVesselPid"/> and <see cref="EndpointPartPersistentIds"/>
        /// (both craft-baked) cannot supply. Read by the predecessor-window pickup evidence
        /// to prove the window's partner is the SAME PHYSICAL vessel now being named as an
        /// origin; unknown on either side degrades to the part-pid overlap, exactly as every
        /// other identity site here degrades on an unknown launch guid.
        /// </summary>
        public uint EndpointRootPartUId;
        public RouteConnectionKind TransferKind;
        public List<uint> TransportPartPersistentIds;
        public List<uint> EndpointPartPersistentIds;
        public Dictionary<string, ResourceAmount> DockTransportResources;
        public Dictionary<string, ResourceAmount> UndockTransportResources;
        public Dictionary<string, ResourceAmount> DockEndpointResources;
        public Dictionary<string, ResourceAmount> UndockEndpointResources;
        public List<InventoryPayloadItem> DockTransportInventory;
        public List<InventoryPayloadItem> UndockTransportInventory;
        public List<InventoryPayloadItem> DockEndpointInventory;
        public List<InventoryPayloadItem> UndockEndpointInventory;
        public RouteEndpoint? EndpointAtDock;
        public int TransferEndpointSituation = -1;

        internal bool IsComplete => !double.IsNaN(UndockUT);

        internal RouteConnectionWindow DeepClone()
        {
            return new RouteConnectionWindow
            {
                WindowId = WindowId,
                DockUT = DockUT,
                UndockUT = UndockUT,
                TransferTargetVesselPid = TransferTargetVesselPid,
                EndpointRootPartUId = EndpointRootPartUId,
                TransferKind = TransferKind,
                TransportPartPersistentIds = TransportPartPersistentIds != null
                    ? new List<uint>(TransportPartPersistentIds)
                    : null,
                EndpointPartPersistentIds = EndpointPartPersistentIds != null
                    ? new List<uint>(EndpointPartPersistentIds)
                    : null,
                DockTransportResources = RouteProofMetadata.CloneResourceManifest(DockTransportResources),
                UndockTransportResources = RouteProofMetadata.CloneResourceManifest(UndockTransportResources),
                DockEndpointResources = RouteProofMetadata.CloneResourceManifest(DockEndpointResources),
                UndockEndpointResources = RouteProofMetadata.CloneResourceManifest(UndockEndpointResources),
                DockTransportInventory = RouteProofMetadata.CloneInventoryPayloadItems(DockTransportInventory),
                UndockTransportInventory = RouteProofMetadata.CloneInventoryPayloadItems(UndockTransportInventory),
                DockEndpointInventory = RouteProofMetadata.CloneInventoryPayloadItems(DockEndpointInventory),
                UndockEndpointInventory = RouteProofMetadata.CloneInventoryPayloadItems(UndockEndpointInventory),
                EndpointAtDock = EndpointAtDock,
                TransferEndpointSituation = TransferEndpointSituation
            };
        }
    }

    /// <summary>
    /// One half of the start-docked seam PAIR, as that half's own
    /// <c>ModuleDockingNode.vesselInfo</c> recorded it, plus the part set that half owns on
    /// the merged vessel. Both halves are captured; NEITHER is labelled origin or transport
    /// at capture - the undock binds that (P12).
    ///
    /// <para><see cref="RootPartUId"/> / <see cref="VesselName"/> / <see cref="VesselType"/>
    /// are PERSISTED identity, the type informationally only: nothing decides on a vessel
    /// type any more. The part set and the start manifests are WORKING DATA for the bind: they
    /// scope the transport half's manifests there, and are saved only while the pair waits for
    /// it (a quickload can come between).</para>
    /// </summary>
    internal sealed class StartDockedSeamHalf
    {
        public uint RootPartUId;
        public string VesselName;
        public int VesselType = -1; // (int)VesselType; -1 = unknown. INFORMATIONAL ONLY.
        // Saved while the bind is pending: this half's part persistentIds on the merged vessel,
        // derived by cutting the seam edge in the merged part tree.
        public List<uint> PartPersistentIds;
        // Saved while the bind is pending: this half's own start manifests, so whichever half
        // turns out to be the transport gets TRANSPORT-SCOPED start manifests at the bind.
        public Dictionary<string, ResourceAmount> StartResources;
        public List<InventoryPayloadItem> StartInventory;

        internal StartDockedSeamHalf DeepClone()
        {
            return new StartDockedSeamHalf
            {
                RootPartUId = RootPartUId,
                VesselName = VesselName,
                VesselType = VesselType,
                PartPersistentIds = PartPersistentIds != null ? new List<uint>(PartPersistentIds) : null,
                StartResources = RouteProofMetadata.CloneResourceManifest(StartResources),
                StartInventory = RouteProofMetadata.CloneInventoryPayloadItems(StartInventory)
            };
        }
    }

    /// <summary>
    /// The settled dock seam captured at recording start, BOTH halves, with the origin
    /// choice deferred to the undock. Half A is the near half (the node scanned on the
    /// merged vessel), half B the far half (the docked partner part's node); those labels
    /// are scan order and carry NO semantics.
    /// </summary>
    internal sealed class StartDockedSeamPair
    {
        public StartDockedSeamHalf HalfA;
        public StartDockedSeamHalf HalfB;

        internal StartDockedSeamPair DeepClone()
        {
            return new StartDockedSeamPair
            {
                HalfA = HalfA?.DeepClone(),
                HalfB = HalfB?.DeepClone()
            };
        }
    }

    /// <summary>
    /// Lifecycle of a start-docked origin proof. The ONLY state that names an origin is
    /// <see cref="BoundAtUndock"/>; every other state is a captured pair with no origin, and
    /// <c>RouteAnalysisEngine.HasDockedOriginProof</c> refuses it.
    ///
    /// <para><see cref="PairPendingBinding"/> is deliberately 0 so a proof recorded before
    /// P12 (which named an origin by vessel TYPE) deserializes as "not an origin" rather than
    /// as a bound one, and so the hasher's sparse append emits nothing for it.</para>
    /// </summary>
    internal enum StartDockedOriginBindState
    {
        /// <summary>Both halves captured, no origin chosen. Not an origin.</summary>
        PairPendingBinding = 0,
        /// <summary>An undock split bound the origin to the half the run was NOT flying.</summary>
        BoundAtUndock = 1,
        /// <summary>The recording ended while still docked; no undock ever separated the pair.</summary>
        UnboundAtStop = 2,
    }

    /// <summary>
    /// How the pickup was witnessed across the docked span (recording start -> undock), on
    /// the TRANSPORT half's own manifests. Design 19.2.2 item 2 ("Loaded": a recorded
    /// connection window in which cargo flowed FROM another vessel ONTO the transport) plus
    /// its workflow sentence "start the supply run docked to the origin (making it a Loaded
    /// provenance via the start-docked window)".
    /// </summary>
    internal enum OriginPickupKind
    {
        /// <summary>No transport-half manifest at the undock: unevaluable, so not validated.</summary>
        NoUndockManifest = 0,
        /// <summary>At least one admitted resource rose across the docked span. The strong witness.</summary>
        Gain = 1,
        /// <summary>No rise, but the transport leaves the seam carrying admitted cargo.</summary>
        Carried = 2,
        /// <summary>The transport leaves the seam with no admitted cargo at all.</summary>
        None = 3,
        /// <summary>
        /// No rise inside THIS recording, but the PREVIOUS recording of the same launch
        /// holds the connection window that bracketed the load, and the transport half's
        /// admitted cargo rose across it. The inflow was witnessed - just not by this
        /// recording, whose start baseline already includes the cargo (dock, load, fly
        /// something else, come back through stock Fly / Switch-To - which starts a NEW
        /// recording in the same tree - then undock). VALIDATING, exactly like
        /// <see cref="Gain"/>: the same flow test, measured on the same transport half,
        /// against the same partner. See
        /// <c>docs/dev/research/pickup-predating-the-recording.md</c>.
        /// </summary>
        GainFromPredecessorWindow = 4,
    }

    internal sealed class RouteOriginProof
    {
        // The origin depot's LIVE vessel pid. ZERO at capture: Part.Couple destroys the
        // absorbed half's Vessel so its pid is unrecoverable, and the merged pid names
        // whichever half stock made dominant. The UNDOCK binds it, behind the launch-guid
        // gate in RouteProofCapture.DecideOriginPidStamp (P12).
        public uint StartDockedOriginVesselPid;
        // The launch guid the bind READ when it stamped that pid, normalized; null when the
        // pid was refused, when no live vessel resolved, or when the guid was unreadable.
        // It is the persisted half of the decision DecideOriginPidStamp already makes, and it
        // exists so the built route's origin endpoint can carry a launch-unique
        // corroboration for its craft-baked pid (RESOLVER-PID-STEP-NOT-GUID-GATED). Written
        // sparsely beside the pid and NOT hashed - it names the same vessel the pid and the
        // root already name.
        public string StartDockedOriginVesselGuid;
        // Origin depot identity. ZERO until an undock binds it; at the bind it is the
        // rootPartUId of the seam half the RUN was not flying. rootPartUId is a KSP
        // part flightID: assigned per launch and NOT craft-baked, so unlike persistentId it
        // is a launch-unique key. Rule and derivation:
        // docs/dev/research/origin-proof-partner-identity-memo.md.
        public uint StartDockedOriginRootPartUId;
        public string StartDockedOriginVesselName;
        public int StartDockedOriginVesselType = -1; // (int)VesselType; -1 = unknown. INFORMATIONAL.
        // The transport half of the same pair, stamped at the bind so a reader can see which
        // half the run was flying without re-deriving the binding. Equal to
        // StartDockedOriginRootPartUId means a SELF-ORIGIN, which
        // RouteAnalysisEngine.IsSelfOriginProof refuses at the read.
        public uint StartDockedTransportRootPartUId;
        public int StartDockedTransportVesselType = -1; // (int)VesselType; -1 = unknown. INFORMATIONAL.
        // BOTH halves as captured at recording start, with no origin chosen. Present from
        // capture until (and after) the bind; null on a pre-P12 proof.
        public StartDockedSeamPair StartDockedPair;
        public StartDockedOriginBindState StartDockedOriginBindState =
            StartDockedOriginBindState.PairPendingBinding;
        // The transfer validation stamped at the bind. A proof with PickupValidated == false
        // is captured and persisted but is NOT an origin (RouteAnalysisEngine gate).
        public bool StartDockedOriginPickupValidated;
        public OriginPickupKind StartDockedOriginPickupKind = OriginPickupKind.NoUndockManifest;
        // Origin endpoint descriptor (M1): the docked origin partner's body +
        // body-fixed coordinates + situation at recording start. Captured
        // additively; old proofs simply lack the fields (empty body name,
        // zero coords, situation -1). Deliberately EXCLUDED from
        // RouteProofHasher; see the intent comment there (D5).
        public string StartDockedOriginBodyName;
        public double StartDockedOriginLatitude;
        public double StartDockedOriginLongitude;
        public double StartDockedOriginAltitude;
        public bool StartDockedOriginIsSurface;
        public int StartDockedOriginSituation = -1; // (int)Vessel.Situations; -1 = unknown (diagnostic)
        public Dictionary<string, ResourceAmount> StartTransportResources;
        public Dictionary<string, ResourceAmount> EndTransportResources;
        public List<InventoryPayloadItem> StartTransportInventory;
        public List<InventoryPayloadItem> EndTransportInventory;

        internal RouteOriginProof DeepClone()
        {
            return new RouteOriginProof
            {
                StartDockedOriginVesselPid = StartDockedOriginVesselPid,
                StartDockedOriginVesselGuid = StartDockedOriginVesselGuid,
                StartDockedOriginRootPartUId = StartDockedOriginRootPartUId,
                StartDockedOriginVesselName = StartDockedOriginVesselName,
                StartDockedOriginVesselType = StartDockedOriginVesselType,
                StartDockedTransportRootPartUId = StartDockedTransportRootPartUId,
                StartDockedTransportVesselType = StartDockedTransportVesselType,
                StartDockedPair = StartDockedPair?.DeepClone(),
                StartDockedOriginBindState = StartDockedOriginBindState,
                StartDockedOriginPickupValidated = StartDockedOriginPickupValidated,
                StartDockedOriginPickupKind = StartDockedOriginPickupKind,
                StartDockedOriginBodyName = StartDockedOriginBodyName,
                StartDockedOriginLatitude = StartDockedOriginLatitude,
                StartDockedOriginLongitude = StartDockedOriginLongitude,
                StartDockedOriginAltitude = StartDockedOriginAltitude,
                StartDockedOriginIsSurface = StartDockedOriginIsSurface,
                StartDockedOriginSituation = StartDockedOriginSituation,
                StartTransportResources = RouteProofMetadata.CloneResourceManifest(StartTransportResources),
                EndTransportResources = RouteProofMetadata.CloneResourceManifest(EndTransportResources),
                StartTransportInventory = RouteProofMetadata.CloneInventoryPayloadItems(StartTransportInventory),
                EndTransportInventory = RouteProofMetadata.CloneInventoryPayloadItems(EndTransportInventory)
            };
        }
    }

    /// <summary>
    /// Full-run transport-scoped cargo manifest (M2 / plan D3). One per
    /// Recording, presence-gated: old recordings simply lack it and analyze
    /// exactly as today.
    ///
    /// Lifecycle contract:
    /// - The START half (scope pid set + start resources) is captured ONCE at
    ///   the recording's BIRTH (root/user start, undock-split child, dock-merge
    ///   child, chain-segment birth) and written onto the tree recording
    ///   immediately. It is NEVER re-captured on BG-promotion or quickload
    ///   resume (a re-captured mid-run baseline would fold prior gains into
    ///   "start cargo" and bypass the gain check).
    /// - The END half completes only on ACTIVE stops (BuildCaptureRecording
    ///   paths) and is overwrite-per-active-stop: a chain-boundary stop
    ///   abandoned by ResumeAfterFalseAlarm leaves a stale END that the
    ///   eventual real stop replaces. ForceStop leaves the END absent.
    /// - A recording that transits BACKGROUND has its manifest VOIDED.
    /// - <see cref="EndCaptured"/> is the explicit completion marker so a
    ///   complete manifest is distinguishable from a start-only one even when
    ///   the extracted end manifest is null (resource-less vessel). The
    ///   analysis presence gate (M2 Phase 4) requires BOTH halves.
    ///
    /// No inventory fields in M2 - deferred to M3 (plan review finding 13).
    /// </summary>
    internal sealed class RouteRunCargoManifest
    {
        // Scope set captured at recording start (identical scope rule to the
        // start-docked origin proof). END extraction is scoped to this set, so
        // parts decoupled mid-run drop out of the END manifest (losses, which
        // M2 does not check).
        public List<uint> TransportPartPersistentIds;
        public Dictionary<string, ResourceAmount> StartTransportResources;
        public Dictionary<string, ResourceAmount> EndTransportResources;
        // True once an active stop completed the END half. Null
        // EndTransportResources with EndCaptured=true means "captured, vessel
        // had no resource-bearing parts" - still a complete manifest.
        public bool EndCaptured;

        internal bool HasStartHalf =>
            TransportPartPersistentIds != null && TransportPartPersistentIds.Count > 0;

        internal bool IsComplete => HasStartHalf && EndCaptured;

        internal RouteRunCargoManifest DeepClone()
        {
            return new RouteRunCargoManifest
            {
                TransportPartPersistentIds = TransportPartPersistentIds != null
                    ? new List<uint>(TransportPartPersistentIds)
                    : null,
                StartTransportResources = RouteProofMetadata.CloneResourceManifest(StartTransportResources),
                EndTransportResources = RouteProofMetadata.CloneResourceManifest(EndTransportResources),
                EndCaptured = EndCaptured
            };
        }
    }

    /// <summary>
    /// One witnessed harvest window (M2 / plan D4): the span during which at
    /// least one <c>BaseConverter</c>-derived module (stock and modded
    /// harvesters, converters, asteroid/comet drills) was activated on the
    /// recorded transport. Opened/closed on activity threshold crossings, at
    /// recording start (converter already running), at recording stop, and at
    /// rails transitions (warp re-baseline). The harvested manifest of a
    /// window is the per-resource POSITIVE delta end-minus-start; an
    /// activated-but-stalled drill nets 0 harmlessly.
    ///
    /// The open-time location fields and <see cref="ActiveConverters"/> are
    /// diagnostic / endpoint-resolution metadata, deliberately EXCLUDED from
    /// <c>RouteProofHasher</c> (plan D10): the hash pins the witnessed
    /// quantities only.
    /// </summary>
    internal sealed class RouteHarvestWindow
    {
        public string WindowId;
        public double StartUT = double.NaN;
        public double EndUT = double.NaN; // NaN while open
        public bool OpenedAtRecordingStart;
        public bool ClosedAtRecordingStop;
        public Dictionary<string, ResourceAmount> StartTransportResources;
        public Dictionary<string, ResourceAmount> EndTransportResources;
        // Diagnostic: "partPid:moduleClass:ConverterName" per active converter
        // at open time. Hash-excluded.
        public List<string> ActiveConverters;
        // Open-time location for the M2 Phase 5 harvest-origin endpoint.
        // Hash-excluded.
        public string BodyName;
        public double Latitude;
        public double Longitude;
        public double Altitude;
        public int SituationAtOpen = -1; // (int)Vessel.Situations; -1 = unknown
        // Plausibility bound (HARVEST-ROUTE-PLAUSIBILITY-CAP): the most each
        // routable resource could gain per second from the transport's whole
        // converter set (units/s). Null = unbounded (a converter the bound
        // does not model, or a window recorded before the bound existed): the
        // window's harvest is then credited uncapped. Hash-excluded.
        public Dictionary<string, double> PlausibleRates;
        // What a gas scoop's resources were gathered at when it was sampled (units/s, with what
        // the other converters make of them): they have no limit in PlausibleRates (infinite
        // there, GasScoops), so the production at the window's edges is read from here. Null
        // without a scoop. Sparse codec node, hash-excluded.
        public Dictionary<string, double> UncappedRates;
        // Stock's Infinite propellant or Infinite electricity cheat was on at some
        // poll of this window (CHEAT-INFINITE-PROPELLANT-SUPPLY-ROUTE): stock's
        // ResourceConverter then skips its input check and produces from nothing,
        // so the route analysis credits none of this window's harvest. Sparse codec
        // key, hash-excluded (set at capture, read only by the analysis).
        public bool FreeInputsCheat;
        // The input resource names of the transport's converters that make a
        // routable output (owner ruling 2026-12-19, "Charge the converted input";
        // RouteHarvestCapture.AddConverterInputNames), the union of the samples
        // taken where PlausibleRates is sampled. Only losses of these resources are
        // read as input converted into route cargo, so a fuel cell's propellant
        // (its output is ElectricCharge) is never charged. Null = unknown (a window
        // recorded before this field): the window charges no converted input.
        // Sparse codec node, hash-excluded (set at capture, read only by the analysis).
        public List<string> ConverterInputs;

        internal bool IsOpen => double.IsNaN(EndUT);

        /// <summary>
        /// True when the ship ended the window with more of a resource than it began it with, those
        /// that are never cargo (<see cref="Logistics.EnergyResources"/>) aside. Unlike <see cref="RouteHarvestCapture.ComputeWindowHarvestedManifest"/>
        /// it does not ask whether the game still knows the resource. Pure.
        /// </summary>
        internal bool GainedCargo
        {
            get
            {
                if (EndTransportResources == null)
                    return false;
                foreach (KeyValuePair<string, ResourceAmount> end in EndTransportResources)
                {
                    ResourceAmount start = default(ResourceAmount);
                    StartTransportResources?.TryGetValue(end.Key, out start);
                    if (end.Value.amount > start.amount && !Logistics.EnergyResources.IsNeverCargo(end.Key))
                        return true;
                }
                return false;
            }
        }

        internal RouteHarvestWindow DeepClone()
        {
            return new RouteHarvestWindow
            {
                WindowId = WindowId,
                StartUT = StartUT,
                EndUT = EndUT,
                OpenedAtRecordingStart = OpenedAtRecordingStart,
                ClosedAtRecordingStop = ClosedAtRecordingStop,
                StartTransportResources = RouteProofMetadata.CloneResourceManifest(StartTransportResources),
                EndTransportResources = RouteProofMetadata.CloneResourceManifest(EndTransportResources),
                ActiveConverters = ActiveConverters != null ? new List<string>(ActiveConverters) : null,
                BodyName = BodyName,
                Latitude = Latitude,
                Longitude = Longitude,
                Altitude = Altitude,
                SituationAtOpen = SituationAtOpen,
                PlausibleRates = PlausibleRates != null
                    ? new Dictionary<string, double>(PlausibleRates)
                    : null,
                UncappedRates = UncappedRates != null
                    ? new Dictionary<string, double>(UncappedRates)
                    : null,
                FreeInputsCheat = FreeInputsCheat,
                ConverterInputs = ConverterInputs != null ? new List<string>(ConverterInputs) : null
            };
        }
    }

    internal static class RouteProofMetadata
    {
        internal static Dictionary<string, ResourceAmount> CloneResourceManifest(
            Dictionary<string, ResourceAmount> source)
        {
            return source != null ? new Dictionary<string, ResourceAmount>(source) : null;
        }

        internal static Dictionary<string, InventoryItem> CloneInventoryManifest(
            Dictionary<string, InventoryItem> source)
        {
            return source != null ? new Dictionary<string, InventoryItem>(source) : null;
        }

        internal static Dictionary<string, int> CloneCrewManifest(Dictionary<string, int> source)
        {
            return source != null ? new Dictionary<string, int>(source) : null;
        }

        internal static List<InventoryPayloadItem> CloneInventoryPayloadItems(
            List<InventoryPayloadItem> source)
        {
            if (source == null)
                return null;

            var clone = new List<InventoryPayloadItem>(source.Count);
            for (int i = 0; i < source.Count; i++)
                clone.Add(source[i]?.DeepClone());
            return clone;
        }

        internal static List<RouteConnectionWindow> CloneConnectionWindows(
            List<RouteConnectionWindow> source)
        {
            if (source == null)
                return null;

            var clone = new List<RouteConnectionWindow>(source.Count);
            for (int i = 0; i < source.Count; i++)
                clone.Add(source[i]?.DeepClone());
            return clone;
        }

        internal static List<RouteHarvestWindow> CloneHarvestWindows(
            List<RouteHarvestWindow> source)
        {
            if (source == null)
                return null;

            var clone = new List<RouteHarvestWindow>(source.Count);
            for (int i = 0; i < source.Count; i++)
                clone.Add(source[i]?.DeepClone());
            return clone;
        }

        /// <summary>
        /// Merges a stop capture's harvest windows into a recording's list by window
        /// identity (<see cref="RouteHarvestWindow.WindowId"/>, else the open UT when a
        /// window carries no id): a captured window the row already holds replaces that
        /// entry in place (a stop the recorder resumed from forwards its windows again,
        /// with a reopened window closed later), any other is appended as a deep clone in
        /// capture order, and every row window the capture does not name is kept. A
        /// recorder that resumes a recording starts with an empty window list, so its
        /// capture names only the windows it recorded itself. Returns the merged list
        /// (<paramref name="existing"/> unchanged when <paramref name="captured"/> is
        /// empty); the counts say how many row windows were kept untouched, replaced and
        /// added.
        /// </summary>
        internal static List<RouteHarvestWindow> MergeHarvestWindows(
            List<RouteHarvestWindow> existing,
            List<RouteHarvestWindow> captured,
            out int kept,
            out int replaced,
            out int added)
        {
            kept = 0;
            replaced = 0;
            added = 0;
            if (captured == null || captured.Count == 0)
            {
                kept = existing?.Count ?? 0;
                return existing;
            }

            var merged = existing != null
                ? new List<RouteHarvestWindow>(existing)
                : new List<RouteHarvestWindow>(captured.Count);
            int existingCount = merged.Count;
            var touched = new bool[existingCount];
            for (int i = 0; i < captured.Count; i++)
            {
                RouteHarvestWindow window = captured[i];
                if (window == null)
                    continue;
                int match = -1;
                for (int j = 0; j < merged.Count; j++)
                {
                    if (SameHarvestWindow(merged[j], window))
                    {
                        match = j;
                        break;
                    }
                }
                if (match < 0)
                {
                    merged.Add(window.DeepClone());
                    added++;
                }
                else
                {
                    merged[match] = window.DeepClone();
                    if (match < existingCount && !touched[match])
                    {
                        touched[match] = true;
                        replaced++;
                    }
                }
            }
            kept = existingCount - replaced;
            return merged;
        }

        private static bool SameHarvestWindow(RouteHarvestWindow a, RouteHarvestWindow b)
        {
            if (a == null || b == null)
                return false;
            if (!string.IsNullOrEmpty(a.WindowId) || !string.IsNullOrEmpty(b.WindowId))
                return string.Equals(a.WindowId, b.WindowId, System.StringComparison.Ordinal);
            return a.StartUT.Equals(b.StartUT);
        }
    }
}
