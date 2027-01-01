using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using KSP.UI.Screens;
using ToolbarControl_NS;
using UnityEngine;

namespace Parsek
{
    // Split event detection and tree branching: split / merge branch creation, deferred split
    // checks, background map entries, breakup children and the fallback commit of a split
    // recorder.
    public partial class ParsekFlight
    {

        /// <summary>
        /// Determines whether a vessel is trackable (should get its own tree branch).
        /// Trackable = SpaceObject, EVA kerbal, OR has ModuleCommand
        /// (covers crewed pods and probe cores). Debris, spent boosters, fairings,
        /// etc. are NOT trackable. Re-Fly slots and Rewind Points read
        /// <see cref="IsReFlyControllableVessel"/> instead, which leaves the SpaceObject out.
        ///
        /// <para>
        /// EVA kerbals carry <c>KerbalEVA</c> rather than <c>ModuleCommand</c>, but
        /// they are directly controllable by the player — so for split-event
        /// classification they must count as a controllable output. Without this,
        /// an EVA split (mother vessel + kerbal) classifies as single-controllable,
        /// no <see cref="RewindPoint"/> is authored, and a destroyed EVA kerbal
        /// recording cannot satisfy <see cref="EffectiveState.IsUnfinishedFlight"/>
        /// (no RP back-reference for it to match against).
        /// </para>
        /// </summary>
        internal static bool IsTrackableVessel(Vessel v)
        {
            if (v == null) return false;

            // Space objects (asteroids, comets) are always trackable
            if (v.vesselType == VesselType.SpaceObject) return true;

            // EVA kerbals are controllable by the player even though their part
            // carries KerbalEVA rather than ModuleCommand.
            if (v.isEVA || v.vesselType == VesselType.EVA) return true;

            // Check for command capability (ModuleCommand covers both crewed pods and probe cores)
            for (int i = 0; i < v.parts.Count; i++)
            {
                Part p = v.parts[i];
                if (p.FindModuleImplementing<ModuleCommand>() != null) return true;
            }
            return false;
        }

        /// <summary>
        /// Can a vessel produced by a split be a Re-Fly slot: does it count toward a
        /// multi-controllable split (which authors a <see cref="RewindPoint"/>) and get a
        /// slot of its own? Same as <see cref="IsTrackableVessel"/> except that an asteroid
        /// or comet never qualifies (owner ruling 2026-11-15, "No Re-Fly for rocks"): a
        /// released rock still records as its own branch and spawns real at its tip, but
        /// releasing one creates no Rewind Point. A ship that carries a grabbed rock keeps
        /// its command module and stays controllable.
        /// </summary>
        internal static bool IsReFlyControllableVessel(Vessel v)
        {
            if (v == null) return false;
            bool isEva = v.isEVA || v.vesselType == VesselType.EVA;
            int partCount = v.parts != null ? v.parts.Count : 0;
            int commandParts = 0;
            int rockParts = 0;
            int shotParts = 0;
            for (int i = 0; i < partCount; i++)
            {
                Part p = v.parts[i];
                if (p == null) continue;
                // A gun's shot carries a command module but nothing that steers it: no Re-Fly slot.
                if (ParsekFlightSplitBrancher.IsShotPart(p)) shotParts++;
                else if (p.FindModuleImplementing<ModuleCommand>() != null) commandParts++;
                if (IsRockPart(p)) rockParts++;
            }

            string reason;
            bool controllable = IsReFlyControllable(
                v.vesselType, isEva, partCount, commandParts, rockParts, out reason);
            string line =
                $"Re-Fly controllability: pid={v.persistentId} name='{v.vesselName ?? "<unnamed>"}' " +
                $"type={v.vesselType} parts={partCount.ToString(CultureInfo.InvariantCulture)} " +
                $"command={commandParts.ToString(CultureInfo.InvariantCulture)} " +
                $"rock={rockParts.ToString(CultureInfo.InvariantCulture)} " +
                $"shot={shotParts.ToString(CultureInfo.InvariantCulture)} " +
                $"controllable={controllable} reason={reason}";
            if (!controllable && (v.vesselType == VesselType.SpaceObject || rockParts > 0))
                ParsekLog.Info("Rewind", line + " (asteroid / comet: no Re-Fly slot)");
            else
                ParsekLog.Verbose("Rewind", line);
            return controllable;
        }

        private static bool IsRockPart(Part p)
        {
            string name = p.partInfo != null && !string.IsNullOrEmpty(p.partInfo.name)
                ? p.partInfo.name
                : p.partName;
            if (VesselSnapshotOps.IsRockPartName(name)) return true;
            return p.FindModuleImplementing<ModuleAsteroid>() != null
                || p.FindModuleImplementing<ModuleComet>() != null;
        }

        /// <summary>
        /// Pure half of <see cref="IsReFlyControllableVessel"/>, checked in this order: an
        /// EVA kerbal is controllable (<c>eva</c>; the Rewind Point author refuses an EVA
        /// split on its own); a SpaceObject vessel is not (<c>space-object</c>), whatever it
        /// carries; a vessel whose every part is an asteroid or comet is not
        /// (<c>space-object-parts</c>, a rock whose type was changed); a vessel with a
        /// command module is (<c>command</c>, or <c>command-carrying-space-object</c> for a
        /// ship holding a grabbed rock); anything else is not (<c>no-command</c>).
        /// </summary>
        internal static bool IsReFlyControllable(
            VesselType vesselType, bool isEva, int partCount, int commandPartCount, int rockPartCount,
            out string reason)
        {
            if (isEva || vesselType == VesselType.EVA)
            {
                reason = "eva";
                return true;
            }
            if (vesselType == VesselType.SpaceObject)
            {
                reason = "space-object";
                return false;
            }
            if (partCount > 0 && rockPartCount >= partCount)
            {
                reason = "space-object-parts";
                return false;
            }
            if (commandPartCount > 0)
            {
                reason = rockPartCount > 0 ? "command-carrying-space-object" : "command";
                return true;
            }
            reason = "no-command";
            return false;
        }

        /// <summary>
        /// Does a vessel that separated from a recorded vessel get its own recorded branch (a
        /// child recording with no debris lifetime that spawns at its end), rather than being
        /// treated as debris? Every trackable vessel does (<see cref="IsTrackableVessel"/>), and so
        /// does any vessel with a kerbal aboard: a crew cabin with no command module (a
        /// Hitchhiker, a Mk1 crew cabin) cannot be flown, but its kerbal is alive in a real
        /// vessel and must not read as lost (SPLIT-OF-A-CREWED-COMMANDLESS-PART-READS-AS-DEBRIS).
        /// Recording only: Rewind Points and Re-Fly slots still need a controllable vessel and
        /// read <see cref="IsReFlyControllableVessel"/>, which also leaves out a released
        /// asteroid or comet (it records as its own branch here).
        /// </summary>
        internal static bool ShouldRecordAsOwnBranch(Vessel v)
        {
            if (v == null) return false;
            bool trackable = IsTrackableVessel(v);
            int crew = trackable ? 0 : ParsekFlightSplitBrancher.SafeCrewCount(v);
            bool own = ShouldRecordAsOwnBranch(trackable, crew);
            if (own && !trackable)
            {
                ParsekLog.Info("Flight",
                    $"Separated vessel pid={v.persistentId} name='{v.vesselName ?? "<unnamed>"}' has no " +
                    $"command module but carries crew={crew.ToString(CultureInfo.InvariantCulture)}: " +
                    "recorded as its own branch, not debris (no Re-Fly slot)");
            }
            return own;
        }

        /// <summary>Pure half of <see cref="ShouldRecordAsOwnBranch(Vessel)"/>.</summary>
        internal static bool ShouldRecordAsOwnBranch(bool trackable, int crewCount)
        {
            return trackable || crewCount > 0;
        }

        internal static bool ShouldIncludeVesselInDeferredBreakupScan(Vessel v, out string rejectReason)
        {
            rejectReason = null;
            if (v == null)
            {
                rejectReason = "null-vessel";
                return false;
            }

            if (IsSpaceObjectLikeBreakupScanReject(v.vesselType, ParsekFlightSplitBrancher.EnumeratePartNames(v), ParsekFlightSplitBrancher.EnumerateModuleNames(v),
                out rejectReason))
                return false;

            return true;
        }

        internal static bool IsSpaceObjectLikeBreakupScanReject(
            VesselType vesselType,
            IEnumerable<string> partNames,
            IEnumerable<string> moduleNames,
            out string rejectReason)
        {
            rejectReason = null;

            if (vesselType == VesselType.SpaceObject)
            {
                rejectReason = "space-object-type";
                return true;
            }

            if (ParsekFlightSplitBrancher.ContainsAsteroidOrCometPart(partNames))
            {
                rejectReason = "asteroid-comet-part";
                return true;
            }

            if (ParsekFlightSplitBrancher.ContainsAsteroidOrCometModule(moduleNames))
            {
                rejectReason = "asteroid-comet-module";
                return true;
            }

            return false;
        }

        /// <summary>
        /// Determines whether a debris vessel is significant enough to record.
        /// Filters out trivial crash fragments (single struts, panels, shroud pieces)
        /// while keeping meaningful debris like spent boosters and stages. A piece the player
        /// separated on purpose (a decoupler fired, a docking-port undock) is always kept,
        /// whatever its size (owner ruling 2026-12-12: a staged heat shield, parts a lander
        /// drops to shed weight).
        /// </summary>
        internal static bool ShouldRecordDebris(Vessel v, bool separatedOnPurpose = false)
        {
            if (v == null) return false;
            int partCount = v.parts?.Count ?? 0;
            float mass = (float)v.totalMass;
            int crewCount = v.GetCrewCount();
            bool record = ShouldRecordDebris(partCount, mass, crewCount, separatedOnPurpose);
            if (crewCount > 0)
                ParsekLog.Info("Coalescer",
                    $"ShouldRecordDebris: pid={v.persistentId} carries {crewCount} kerbal(s) " +
                    $"(parts={partCount}) - recorded so the crew keep a recording of their own");
            else if (separatedOnPurpose && !ShouldRecordDebris(partCount, mass, crewCount))
                ParsekLog.Info("Coalescer",
                    $"ShouldRecordDebris: pid={v.persistentId} name='{v.vesselName ?? "<unnamed>"}' " +
                    $"parts={partCount} mass={mass.ToString("F3", CultureInfo.InvariantCulture)}t is under the size filter " +
                    "but was separated on purpose - recorded");
            return record;
        }

        /// <summary>
        /// Pure testable overload: debris is significant if it has at least
        /// 3 parts OR at least 0.5 tons of mass, and always when it carries crew: a kerbal in a
        /// piece that survived a breakup lives on with that piece (owner ruling Q6b), so the
        /// piece needs its own recording to carry him. A piece separated on purpose is always
        /// significant (owner ruling 2026-12-12); crash fragments keep the size filter.
        /// </summary>
        internal static bool ShouldRecordDebris(int partCount, float mass, int crewCount = 0,
            bool separatedOnPurpose = false)
        {
            if (crewCount > 0)
                return true;
            if (separatedOnPurpose)
                return true;
            const int MinPartCount = 3;
            const float MinMassTons = 0.5f;
            return partCount >= MinPartCount || mass >= MinMassTons;
        }

        /// <summary>Slack around a split window when matching its Decoupled part events.</summary>
        internal const double SeparatedOnPurposeUtSlackSeconds = 0.1;

        /// <summary>
        /// Pure: whether a debris piece of a split came off on purpose. Either the window is a
        /// pre-attached docking port's clicked Undock (a JointBreak with SplitCause "UNDOCK";
        /// <see cref="CrashCoalescer"/> reads any other split in the window as a decouple or a
        /// break), or the parent recording holds a Decoupled event inside the window for one of
        /// the piece's parts that a decoupler fired (<see cref="DecoupleFireState.Fired"/>).
        /// Decompiled KSP 1.12.5: only <c>ModuleDecouple.OnDecouple</c> and
        /// <c>ModuleAnchoredDecoupler.OnDecouple</c> raise <c>onStageSeparation</c>, the fire
        /// signal <see cref="DecoupleFireWatch"/> stamps (staging, an action group, a click; a
        /// stock heat shield carries a <c>ModuleDecouple</c>). A part freed by an explosion
        /// (<c>Part.Die</c> calls <c>decouple()</c> on each child), a joint torn under force and
        /// a released launch clamp (<c>LaunchClamp.Release</c> calls <c>Part.decouple()</c>)
        /// fire none, so they keep the size filter even though the coalescer reads some of them
        /// as "DECOUPLE". The Decoupled event names the joint's child part, which is the root of
        /// the vessel <c>Part.decouple</c> creates.
        /// </summary>
        internal static bool IsSeparatedOnPurpose(
            BranchPointType type,
            string splitCause,
            IReadOnlyList<PartEvent> parentEvents,
            ICollection<uint> piecePartPids,
            double windowStartUT,
            double windowEndUT)
        {
            if (type == BranchPointType.JointBreak
                && string.Equals(splitCause, "UNDOCK", StringComparison.Ordinal))
                return true;
            if (parentEvents == null || piecePartPids == null || piecePartPids.Count == 0)
                return false;
            double lo = windowStartUT - SeparatedOnPurposeUtSlackSeconds;
            double hi = Math.Max(windowStartUT, windowEndUT) + SeparatedOnPurposeUtSlackSeconds;
            for (int i = parentEvents.Count - 1; i >= 0; i--)
            {
                PartEvent evt = parentEvents[i];
                if (evt.eventType != PartEventType.Decoupled) continue;
                if (evt.ut < lo || evt.ut > hi) continue;
                if (!piecePartPids.Contains(evt.partPersistentId)) continue;
                if (DecoupleFire.Read(evt) == DecoupleFireState.Fired)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Appends captured trajectory data (points, orbit segments, part events, flag events,
        /// segment events, track sections) from a source recording into the target, sorts
        /// part/flag/segment events by UT, and sets the target's ExplicitEndUT.
        /// If source is null, only ExplicitEndUT is set.
        /// </summary>
        internal static void AppendCapturedDataToRecording(Recording target, Recording source, double endUT)
        {
            if (source != null)
            {
                RecordedDataAppend.Append(target, source);
                if (source.ForeignAnchors != null && source.ForeignAnchors.Count > 0)
                    target.ForeignAnchors = ForeignAnchorList.Union(
                        target.ForeignAnchors, source.ForeignAnchors);
                ApplyCapturedLogisticsMetadataToRecording(
                    target,
                    source,
                    "AppendCapturedDataToRecording");
            }
            target.ExplicitEndUT = endUT;
        }

        /// <summary>
        /// Merges the capture's harvest windows into the target recording by window
        /// identity (<see cref="RouteProofMetadata.MergeHarvestWindows"/>) and logs one
        /// summary line. Returns false when the capture carries none.
        /// </summary>
        private static bool MergeCapturedHarvestWindows(
            Recording target, Recording source, string sourcePath)
        {
            return MergeHarvestWindowsInto(
                target, source.RouteHarvestWindows, source.RecordingId, sourcePath);
        }

        internal static bool MergeHarvestWindowsInto(
            Recording target, List<RouteHarvestWindow> windows, string sourceId, string sourcePath)
        {
            if (target == null || windows == null || windows.Count == 0)
                return false;
            int kept, replaced, added;
            target.RouteHarvestWindows = RouteProofMetadata.MergeHarvestWindows(
                target.RouteHarvestWindows, windows,
                out kept, out replaced, out added);
            ParsekLog.Verbose("Flight",
                $"Logistics metadata: harvest windows merged path={sourcePath ?? "<unknown>"} " +
                $"target={target.RecordingId ?? "<none>"} source={sourceId ?? "<none>"} " +
                $"kept={kept.ToString(CultureInfo.InvariantCulture)} " +
                $"replaced={replaced.ToString(CultureInfo.InvariantCulture)} " +
                $"added={added.ToString(CultureInfo.InvariantCulture)} " +
                $"total={target.RouteHarvestWindows.Count.ToString(CultureInfo.InvariantCulture)}");
            return true;
        }

        internal static bool ApplyCapturedLogisticsMetadataToRecording(
            Recording target,
            Recording source,
            string sourcePath)
        {
            if (target == null || source == null)
                return false;

            bool changed = false;

            if (target.StartResources == null && HasEntries(source.StartResources))
            {
                target.StartResources = RouteProofMetadata.CloneResourceManifest(source.StartResources);
                changed = true;
            }
            if (HasEntries(source.EndResources))
            {
                target.EndResources = RouteProofMetadata.CloneResourceManifest(source.EndResources);
                changed = true;
            }

            if (target.StartInventory == null && HasEntries(source.StartInventory))
            {
                target.StartInventory = RouteProofMetadata.CloneInventoryManifest(source.StartInventory);
                changed = true;
            }
            if (HasEntries(source.EndInventory))
            {
                target.EndInventory = RouteProofMetadata.CloneInventoryManifest(source.EndInventory);
                changed = true;
            }
            if (target.StartInventorySlots == 0 && source.StartInventorySlots != 0)
            {
                target.StartInventorySlots = source.StartInventorySlots;
                changed = true;
            }
            if (source.EndInventorySlots != 0)
            {
                target.EndInventorySlots = source.EndInventorySlots;
                changed = true;
            }

            if (target.StartCrew == null && HasEntries(source.StartCrew))
            {
                target.StartCrew = RouteProofMetadata.CloneCrewManifest(source.StartCrew);
                changed = true;
            }
            if (HasEntries(source.EndCrew))
            {
                target.EndCrew = RouteProofMetadata.CloneCrewManifest(source.EndCrew);
                changed = true;
            }

            if (source.DockTargetVesselPid != 0)
            {
                target.DockTargetVesselPid = source.DockTargetVesselPid;
                changed = true;
            }

            // M2 run manifest (plan D14): adopt-once semantics for the START
            // half, unconditional adopt for the END half. The START half is
            // write-once (captured at the recording's birth and usually already
            // written onto the tree recording by the recorder); the END half is
            // overwrite-per-active-stop - a chain-boundary stop abandoned by
            // ResumeAfterFalseAlarm leaves a stale END that the eventual real
            // stop's capture must replace.
            if (source.RouteRunManifest != null && !target.RunManifestVoided)
            {
                if (target.RouteRunManifest == null || !target.RouteRunManifest.HasStartHalf)
                {
                    target.RouteRunManifest = source.RouteRunManifest.DeepClone();
                }
                else
                {
                    target.RouteRunManifest.EndTransportResources =
                        RouteProofMetadata.CloneResourceManifest(
                            source.RouteRunManifest.EndTransportResources);
                    target.RouteRunManifest.EndCaptured = source.RouteRunManifest.EndCaptured;
                }
                changed = true;
            }
            else if (source.RouteRunManifest != null)
            {
                // Sticky void tombstone wins (M2 review follow-up): a voided
                // leg never re-adopts a manifest - the void is the fail-closed
                // verdict for the whole leg.
                ParsekLog.Verbose("Flight",
                    $"Logistics metadata: run manifest NOT adopted (target voided) " +
                    $"target={target.RecordingId ?? "<none>"} source={source.RecordingId ?? "<none>"}");
            }

            // Propagate the void tombstone itself (sticky, one-way).
            if (source.RunManifestVoided && !target.RunManifestVoided)
            {
                target.RunManifestVoided = true;
                changed = true;
            }

            // M2 harvest windows (plan D4/D14): the capture carries the windows of
            // the recorder that stopped, which starts with an empty list, so a
            // recorder that resumed this recording names only its own. Merge by
            // window identity: a re-captured window is updated in place, a new one
            // appended, and the windows an earlier recorder flushed here are kept.
            if (MergeCapturedHarvestWindows(target, source, sourcePath))
                changed = true;

            // START-DOCKED ORIGIN PROOF: WRITE-ONCE ADOPTION.
            // FlightRecorder.BuildCaptureRecording attaches the start-time proof to the
            // CAPTURE recording (RouteProofCapture.AttachEndManifestsAndForwardToCapture).
            // In always-tree mode that capture is never committed as-is, so before this the
            // proof died here on every path a flight has ever taken
            // (ROUTE-ORIGIN-PROOF-NEVER-REACHES-A-TREE-RECORDING, measured by H57's first
            // flight and corroborated by ROUTE_ORIGIN_PROOF=0 in H56's and H57's produced
            // saves).
            //
            // WHICH CALL WINS: THE FIRST ONE THAT CARRIES A PROOF. This helper is shared by
            // the ordinary tree-mode stop flush (FlushRecorderToTreeRecording, the path H57
            // red on), the undock split and the dock merge (both through
            // AppendCapturedDataToRecording). The origin is a BIRTH fact of the run, so a
            // later call must not restate it; and - the reason a bare assignment would be
            // wrong - FlightRecorder nulls pendingRouteOriginProof at EVERY recorder start,
            // so a split-then-stop sequence would otherwise blank a real proof back out.
            // Adopt only into a null slot; never clear, never overwrite.
            if (source.RouteOriginProof != null && target.RouteOriginProof == null)
            {
                target.RouteOriginProof = source.RouteOriginProof.DeepClone();
                changed = true;
                ParsekLog.Info("Flight",
                    $"Logistics metadata: RouteOriginProof adopted (write-once) " +
                    $"path={sourcePath ?? "<unknown>"} " +
                    $"target={target.RecordingId ?? "<none>"} source={source.RecordingId ?? "<none>"} " +
                    $"originRoot={target.RouteOriginProof.StartDockedOriginRootPartUId.ToString(CultureInfo.InvariantCulture)} " +
                    $"originName='{target.RouteOriginProof.StartDockedOriginVesselName ?? "<none>"}' " +
                    $"originType={target.RouteOriginProof.StartDockedOriginVesselType.ToString(CultureInfo.InvariantCulture)}");
            }
            else if (source.RouteOriginProof != null)
            {
                ParsekLog.Verbose("Flight",
                    $"Logistics metadata: RouteOriginProof NOT adopted (target already carries one) " +
                    $"path={sourcePath ?? "<unknown>"} " +
                    $"target={target.RecordingId ?? "<none>"} source={source.RecordingId ?? "<none>"} " +
                    $"targetOriginRoot={target.RouteOriginProof.StartDockedOriginRootPartUId.ToString(CultureInfo.InvariantCulture)} " +
                    $"sourceOriginRoot={source.RouteOriginProof.StartDockedOriginRootPartUId.ToString(CultureInfo.InvariantCulture)}");
            }

            // Route-window / transfer fields are NOT forwarded here: dock route windows are
            // written directly onto the merged child in CreateMergeBranch, and forwarding
            // them here too would double up that path.

            if (changed)
            {
                ParsekLog.Verbose("Flight",
                    $"Logistics metadata copied: path={sourcePath ?? "<unknown>"} " +
                    $"target={target.RecordingId ?? "<none>"} source={source.RecordingId ?? "<none>"} " +
                    $"startRes={(target.StartResources?.Count ?? 0)} endRes={(target.EndResources?.Count ?? 0)} " +
                    $"startInv={(target.StartInventory?.Count ?? 0)} endInv={(target.EndInventory?.Count ?? 0)} " +
                    $"dockTargetPid={target.DockTargetVesselPid} " +
                    $"runManifest={(target.RouteRunManifest != null ? (target.RouteRunManifest.IsComplete ? "complete" : "start-only") : "none")} " +
                    $"harvestWindows={(target.RouteHarvestWindows?.Count ?? 0)}");
            }

            return changed;
        }

        private static bool HasEntries<TKey, TValue>(Dictionary<TKey, TValue> dict)
        {
            return dict != null && dict.Count > 0;
        }

        /// <summary>
        /// When in tree mode, appends captured split data to the active tree recording
        /// instead of creating a standalone recording. Returns true if the data was
        /// successfully appended, false to fall through to the standalone path.
        /// Bug #297: FallbackCommitSplitRecorder was tree-mode-unaware and orphaned
        /// continuation data as ungrouped standalone recordings.
        /// </summary>
        internal static bool TryAppendCapturedToTree(RecordingTree tree, Recording captured)
        {
            if (tree == null || captured == null || captured.Points.Count < 2)
                return false;

            string targetId = tree.ActiveRecordingId ?? tree.RootRecordingId;
            if (targetId == null)
            {
                ParsekLog.Warn("Flight",
                    "TryAppendCapturedToTree: no active or root recording id — falling through to standalone");
                return false;
            }

            Recording targetRec;
            if (!tree.Recordings.TryGetValue(targetId, out targetRec))
            {
                ParsekLog.Warn("Flight",
                    $"TryAppendCapturedToTree: recording '{targetId}' not found in tree — falling through to standalone");
                return false;
            }

            double endUT = captured.Points[captured.Points.Count - 1].ut;
            AppendCapturedDataToRecording(targetRec, captured, endUT);

            if (captured.VesselDestroyed)
            {
                targetRec.VesselDestroyed = true;
                targetRec.StampTerminalState(TerminalState.Destroyed, "TryAppendCapturedToTree");
            }

            if (captured.MaxDistanceFromLaunch > targetRec.MaxDistanceFromLaunch)
                targetRec.MaxDistanceFromLaunch = captured.MaxDistanceFromLaunch;

            targetRec.EndBiome = captured.EndBiome;

            // #416 R-button: bridge the captured rewind save / pre-launch budget / reserved
            // budget onto the tree root. FinalizeTreeRecordings' own CopyRewindSaveToRoot is
            // gated on this.recorder != null, but when a joint break on crash moves the
            // recorder into pendingSplitRecorder the main recorder is null by the time
            // FinalizeTreeRecordings runs — so without this call, crashed-vessel recordings
            // keep the on-disk parsek_rw_*.sfs but no recording ever references it and the
            // R button disappears. First-wins semantics inside CopyRewindSaveToRoot preserve
            // any legitimate pre-existing root data.
            CopyRewindSaveToRoot(tree, captured, logTag: "TryAppendCapturedToTree");

            ParsekLog.Info("Flight",
                $"TryAppendCapturedToTree: appended {captured.Points.Count} points to " +
                $"tree recording '{targetId}' (destroyed={captured.VesselDestroyed})");
            return true;
        }

        /// <summary>
        /// Applies a late destruction callback to a stopped recorder capture. Leaves
        /// <see cref="Recording.TerminalStateValue"/> as the pre-override diagnostic
        /// value; commit paths derive the final terminal state from VesselDestroyed.
        /// </summary>
        internal static bool ApplyPendingSplitDestructionToCapturedRecording(
            Recording captured,
            bool vesselDestroyedDuringRecording,
            string source)
        {
            if (captured == null || !vesselDestroyedDuringRecording)
                return false;
            if (captured.VesselDestroyed)
                return false;

            TerminalState? priorTerminal = captured.TerminalStateValue;
            captured.VesselDestroyed = true;

            ParsekLog.Info("Flight",
                $"Pending split destruction override: capture='{captured.RecordingId ?? "(null)"}' " +
                $"source={source ?? "(null)"} priorTerminal={priorTerminal?.ToString() ?? "null"} " +
                $"points={captured.Points?.Count ?? 0} snapshot={captured.VesselSnapshot != null}");
            return true;
        }

        /// <summary>
        /// Copies a stopped split capture onto the standalone fallback recording when no
        /// active tree accepts the capture.
        /// <para>The recorded vessel pid is stamped too. The capture itself does not carry
        /// it (<c>FlightRecorder.BuildCaptureRecording</c> leaves
        /// <c>VesselPersistentId</c> at 0), and every launch-identity guard keys on it: the
        /// rewind strip scope's same-vessel route, spawn adoption in FLIGHT / KSC /
        /// Tracking Station (<c>VesselSpawner.MaterializedSourceVesselExists(Recording)</c>)
        /// and the live-vessel ghost skip. A standalone recording without it reads as "no
        /// vessel", so a rewind keeps the live vessel it records and its terminal spawn
        /// builds a second copy of that vessel on top of it.</para>
        /// </summary>
        /// <param name="recordedVesselPid">The recorder's <c>RecordingVesselId</c>; 0 falls
        /// back to the capture snapshot's <c>persistentId</c>.</param>
        internal static void ApplyCapturedSplitStateToStandaloneRecording(
            Recording rec, Recording captured, uint recordedVesselPid = 0)
        {
            if (rec == null || captured == null)
                return;

            rec.VesselPersistentId = ResolveStandaloneRecordedVesselPid(
                recordedVesselPid, captured);
            rec.VesselSnapshot = captured.VesselSnapshot;
            rec.GhostVisualSnapshot = captured.GhostVisualSnapshot;
            // The capture already carries the launch guid (FlightRecorder stamps it in
            // BuildCaptureRecording); forwarding it here means the standalone fallback
            // recording does not have to wait for the load-time snapshot backfill to learn
            // which launch it recorded.
            rec.RecordedVesselGuid = captured.RecordedVesselGuid;
            rec.VesselDestroyed = captured.VesselDestroyed;
            rec.VesselSituation = captured.VesselSituation;
            rec.DistanceFromLaunch = captured.DistanceFromLaunch;
            rec.MaxDistanceFromLaunch = captured.MaxDistanceFromLaunch;
            rec.PreLaunchFunds = captured.PreLaunchFunds;
            rec.PreLaunchScience = captured.PreLaunchScience;
            rec.PreLaunchReputation = captured.PreLaunchReputation;
            rec.RewindSaveFileName = captured.RewindSaveFileName;
            rec.RewindReservedFunds = captured.RewindReservedFunds;
            rec.RewindReservedScience = captured.RewindReservedScience;
            rec.RewindReservedRep = captured.RewindReservedRep;
            rec.CopyStartLocationFrom(captured);
            rec.EndBiome = captured.EndBiome;
            rec.Controllers = captured.Controllers != null
                ? new List<ControllerInfo>(captured.Controllers)
                : null;

            if (captured.VesselDestroyed)
            {
                rec.StampTerminalState(TerminalState.Destroyed, "FallbackCommitSplitRecorder");
                ParsekLog.Verbose("Flight", "FallbackCommitSplitRecorder: set TerminalState=Destroyed");
            }
        }

        /// <summary>
        /// The recorded vessel pid for a standalone fallback recording: the recorder's own
        /// <c>RecordingVesselId</c> when known, else the capture snapshot's top-level
        /// <c>persistentId</c>, else 0.
        /// </summary>
        internal static uint ResolveStandaloneRecordedVesselPid(uint recordedVesselPid, Recording captured)
        {
            if (recordedVesselPid != 0)
                return recordedVesselPid;
            if (captured?.VesselSnapshot == null)
                return 0u;
            uint snapshotPid;
            string raw = captured.VesselSnapshot.GetValue("persistentId");
            if (!string.IsNullOrEmpty(raw)
                && uint.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out snapshotPid))
                return snapshotPid;
            return 0u;
        }

        /// <summary>
        /// Always-tree mode: every recorder is bound to a tree (<c>StartRecording</c> wraps a
        /// lone recording in a single-node tree and every resume sets
        /// <c>recorder.ActiveTree</c>). A stopped capture whose recorder was bound to a tree
        /// while NO tree is active belongs to a tree the scene already dropped. Every
        /// tree-drop site except <c>ResetFlightReadyState</c> drops the recorder with it;
        /// that one keeps a stopped recorder, and the next <c>StartRecording</c> resolves its
        /// capture here. A standalone commit of it is never written by OnSave (only
        /// RECORDING_TREE nodes are saved), so it would live until the next cold load only
        /// while replaying the dropped session's tail: after a Rewind-to-Launch that kept
        /// the vessel it records, its terminal spawn would build a second copy of that
        /// vessel on the same spot. Returns true (and logs) when the capture must be
        /// discarded instead of committed.
        /// </summary>
        internal static bool TryDiscardCaptureOfDroppedTree(
            RecordingTree liveActiveTree,
            RecordingTree recorderTree,
            Recording captured,
            uint recordedVesselPid)
        {
            if (liveActiveTree != null || recorderTree == null)
                return false;

            ParsekLog.Info("Flight", string.Format(CultureInfo.InvariantCulture,
                "FallbackCommitSplitRecorder: discarded capture of dropped tree '{0}' (id={1}) " +
                "vessel='{2}' pid={3} points={4} - no standalone commit outside a tree",
                recorderTree.TreeName ?? "<unnamed>",
                recorderTree.Id ?? "<no-id>",
                captured?.VesselName ?? "<unnamed>",
                recordedVesselPid,
                captured?.Points?.Count ?? 0));
            return true;
        }

        /// <summary>
        /// Tags the recording's SegmentPhase and SegmentBodyName based on the vessel's current
        /// body and altitude, if not already set. No-op if SegmentPhase is already non-empty
        /// or vessel/mainBody is null.
        /// </summary>
        internal static void TagSegmentPhaseIfMissing(Recording pending, Vessel v)
        {
            if (pending != null
                && string.IsNullOrEmpty(pending.SegmentPhase)
                && SegmentPhaseClassifier.TryClassify(v, out string phase, out string bodyName))
            {
                pending.SegmentBodyName = bodyName;
                pending.SegmentPhase = phase;
            }
        }

        /// <summary>
        /// Pure data-model method: creates the BranchPoint and two child Recording objects
        /// for a vessel split. Testable without Unity.
        /// For EVA branches, evaVesselPid identifies which child is the kerbal (receives
        /// EvaCrewName and ParentRecordingId). If 0, defaults to activeVesselPid.
        /// </summary>
        internal static (BranchPoint bp, Recording activeChild, Recording backgroundChild)
            BuildSplitBranchData(
                string parentRecordingId, string treeId, double branchUT,
                BranchPointType branchType, uint activeVesselPid, string activeVesselName,
                uint backgroundVesselPid, string backgroundVesselName,
                string evaCrewName = null, uint evaVesselPid = 0,
                int parentGeneration = 0)
        {
            string activeChildId = Guid.NewGuid().ToString("N");
            string backgroundChildId = Guid.NewGuid().ToString("N");
            string bpId = Guid.NewGuid().ToString("N");

            var bp = new BranchPoint
            {
                Id = bpId,
                UT = branchUT,
                Type = branchType,
                ParentRecordingIds = new List<string> { parentRecordingId },
                ChildRecordingIds = new List<string> { activeChildId, backgroundChildId },
                // A docking-port undock carries the same cause the background recorder and the
                // coalescer (pre-attached port) write, so every Undock reads alike in the
                // Missions view and the saved tree. CreateSplitBranch stamps the undocked port's
                // part id as DecouplerPartId (this factory has no part to name).
                SplitCause = ForegroundSplitCauseFor(branchType)
            };

            // activeChild continues the same logical vessel — keep parent generation.
            // backgroundChild is the new spinoff — gets parentGeneration + 1.
            var activeChild = new Recording
            {
                RecordingId = activeChildId,
                TreeId = treeId,
                VesselPersistentId = activeVesselPid,
                VesselName = activeVesselName,
                RecordedVesselName = activeVesselName,
                ParentBranchPointId = bpId,
                ExplicitStartUT = branchUT,
                Generation = parentGeneration
            };

            var backgroundChild = new Recording
            {
                RecordingId = backgroundChildId,
                TreeId = treeId,
                VesselPersistentId = backgroundVesselPid,
                VesselName = backgroundVesselName,
                RecordedVesselName = backgroundVesselName,
                ParentBranchPointId = bpId,
                ExplicitStartUT = branchUT,
                Generation = parentGeneration + 1
            };

            // For EVA: kerbal child gets EvaCrewName and ParentRecordingId.
            // Identify kerbal by PID match (handles both active and background kerbal cases).
            if (branchType == BranchPointType.EVA && !string.IsNullOrEmpty(evaCrewName))
            {
                uint kerbalPid = evaVesselPid != 0 ? evaVesselPid : activeVesselPid;
                if (kerbalPid == activeVesselPid)
                {
                    activeChild.EvaCrewName = evaCrewName;
                    activeChild.ParentRecordingId = backgroundChildId;
                    // KSP hands focus to the kerbal, so the ship is the background child here,
                    // and it is the ship that keeps the parent's identity: the kerbal is the
                    // spinoff generation, never the ship (BackgroundRecorder's cascade cap reads it).
                    activeChild.Generation = parentGeneration + 1;
                    backgroundChild.Generation = parentGeneration;
                }
                else
                {
                    backgroundChild.EvaCrewName = evaCrewName;
                    backgroundChild.ParentRecordingId = activeChildId;
                }
            }

            return (bp, activeChild, backgroundChild);
        }

        /// <summary>
        /// Pure: the <see cref="BranchPoint.SplitCause"/> a focused split branch point of
        /// <paramref name="branchType"/> carries: "UNDOCK" for an Undock (matching the background
        /// recorder's undock), null for every other type (an EVA reads by its type).
        /// </summary>
        internal static string ForegroundSplitCauseFor(BranchPointType branchType)
        {
            return branchType == BranchPointType.Undock ? "UNDOCK" : null;
        }

        internal static SegmentEnvironment? GetEvaBackgroundInitialEnvironmentOverride(
            BranchPointType branchType,
            bool backgroundChildIsEva,
            int activeSituation,
            double backgroundSrfSpeed)
        {
            if (branchType != BranchPointType.EVA || !backgroundChildIsEva)
                return null;

            if (activeSituation == (int)Vessel.Situations.LANDED ||
                activeSituation == (int)Vessel.Situations.SPLASHED ||
                activeSituation == (int)Vessel.Situations.PRELAUNCH)
            {
                return backgroundSrfSpeed > 0.1
                    ? SegmentEnvironment.SurfaceMobile
                    : SegmentEnvironment.SurfaceStationary;
            }

            return null;
        }

        internal static bool TryResolveTrackedBackgroundParentRecording(
            RecordingTree tree,
            uint sourceVesselPid,
            out string recordingId,
            out string diagnostic)
        {
            recordingId = null;

            if (tree == null)
            {
                diagnostic = "tree-null";
                return false;
            }

            if (sourceVesselPid == 0)
            {
                diagnostic = "source-pid-zero";
                return false;
            }

            if (tree.BackgroundMap != null
                && tree.BackgroundMap.TryGetValue(sourceVesselPid, out recordingId))
            {
                diagnostic = "background-map-hit";
                return true;
            }

            if (string.IsNullOrEmpty(tree.ActiveRecordingId))
            {
                tree.RebuildBackgroundMap();
                if (tree.BackgroundMap != null
                    && tree.BackgroundMap.TryGetValue(sourceVesselPid, out recordingId))
                {
                    diagnostic = "background-map-hit-after-rebuild";
                    return true;
                }

                diagnostic = "background-map-miss-after-rebuild";
                return false;
            }

            diagnostic = "background-map-miss-active-head-present";
            return false;
        }

        internal static bool CanStartRecorderWithActiveTreeHead(
            RecordingTree tree,
            uint activeVesselPid,
            out string reason)
        {
            reason = null;

            if (tree == null)
                return true;

            if (string.IsNullOrEmpty(tree.ActiveRecordingId))
            {
                reason = "active-recording-id-missing";
                return false;
            }

            Recording activeRecording;
            if (tree.Recordings == null
                || !tree.Recordings.TryGetValue(tree.ActiveRecordingId, out activeRecording)
                || activeRecording == null)
            {
                reason = $"active-recording-not-found:{tree.ActiveRecordingId}";
                return false;
            }

            uint activeRecordingPid = ResolveLiveTreeRecordingPidForRestore(activeRecording);
            if (activeVesselPid != 0 && activeRecordingPid != 0 && activeRecordingPid != activeVesselPid)
            {
                reason = string.Format(CultureInfo.InvariantCulture,
                    "active-recording-pid-mismatch:{0}!={1}",
                    activeRecordingPid,
                    activeVesselPid);
                return false;
            }

            return true;
        }

        internal static EvaBackgroundParentRouteDecision DecideEvaBackgroundParentRoute(
            bool isRecording,
            bool pendingSplitInProgress,
            bool hasActiveTree,
            bool hasSourceVessel,
            bool trackedParentResolved,
            bool mappedRecordingExists,
            bool hasCrewName)
        {
            if (isRecording || !hasActiveTree || !hasSourceVessel)
                return EvaBackgroundParentRouteDecision.NotHandled;

            if (pendingSplitInProgress)
                return EvaBackgroundParentRouteDecision.HandledSkipPendingSplit;

            if (!trackedParentResolved)
                return EvaBackgroundParentRouteDecision.HandledUntrackedSource;

            if (!mappedRecordingExists)
                return EvaBackgroundParentRouteDecision.HandledInvalidMapEntry;

            if (!hasCrewName)
                return EvaBackgroundParentRouteDecision.HandledMissingCrewName;

            return EvaBackgroundParentRouteDecision.StartDeferredBackgroundParentBranch;
        }

        internal static EvaBackgroundParentFocusDecision DecideEvaBackgroundParentFocus(
            uint currentActivePid,
            uint evaPid,
            uint sourceVesselPid)
        {
            if (currentActivePid != 0 && evaPid != 0 && currentActivePid == evaPid)
                return EvaBackgroundParentFocusDecision.EvaKerbalActive;
            if (currentActivePid != 0 && sourceVesselPid != 0 && currentActivePid == sourceVesselPid)
                return EvaBackgroundParentFocusDecision.SourceVesselActive;
            return EvaBackgroundParentFocusDecision.Invalid;
        }

        /// <summary>
        /// Decides whether an EVA branch recording that is still parked in the tree's
        /// BackgroundMap must be promoted to the live recorder at the moment its kerbal
        /// boards a vessel, so the board merge can run.
        /// </summary>
        /// <remarks>
        /// Ordering matters. The live wrapper runs inside <c>GameEvents.onCrewBoardVessel</c>,
        /// which KSP fires BEFORE <c>FlightGlobals.SetActiveVessel</c>, so the EVA kerbal is
        /// still the active vessel; <see cref="FlightRecorder.StartRecording"/> binds to
        /// <c>FlightGlobals.ActiveVessel</c>, which is why
        /// <paramref name="activeVesselPid"/> must still equal the EVA kerbal.
        /// </remarks>
        internal static EvaBoardPromotionDecision DecideEvaBoardPromotion(
            bool hasActiveTree,
            bool restoringActiveTree,
            bool sourceIsEva,
            bool sourceIsGhostVessel,
            uint sourceVesselPid,
            bool hasLiveRecorder,
            uint liveRecorderVesselPid,
            uint activeVesselPid,
            bool sourceTrackedInBackground,
            string trackedRecordingId,
            string treeActiveRecordingId)
        {
            if (!hasActiveTree)
                return EvaBoardPromotionDecision.SkipNoTree;

            if (restoringActiveTree)
                return EvaBoardPromotionDecision.SkipRestoring;

            if (sourceVesselPid == 0 || !sourceIsEva)
                return EvaBoardPromotionDecision.SkipNotEva;

            if (sourceIsGhostVessel)
                return EvaBoardPromotionDecision.SkipGhostVessel;

            // Green path: the first-modification watcher already promoted this EVA
            // recording (or it never left the live recorder). Leave it alone.
            if (hasLiveRecorder && liveRecorderVesselPid == sourceVesselPid)
                return EvaBoardPromotionDecision.NotNeeded;

            // A live recorder on some OTHER vessel owns the tree's active recording;
            // stealing it here would corrupt that recording's continuity.
            if (hasLiveRecorder)
                return EvaBoardPromotionDecision.SkipRecorderBusy;

            if (activeVesselPid != sourceVesselPid)
                return EvaBoardPromotionDecision.SkipEvaNotActiveVessel;

            if (!sourceTrackedInBackground)
                return EvaBoardPromotionDecision.SkipNoTrackedRecording;

            // The tree still names another recording as active while no live recorder owns it.
            // On the normal EVA-board path this is null: both OnVesselSwitchComplete
            // backgrounding branches park the old recording into BackgroundMap and clear
            // ActiveRecordingId before the kerbal ever boards. A non-null, different id here
            // means an earlier start failed midway (CreateMergeBranch step 10 nulls the recorder
            // but keeps its ActiveRecordingId), and PromoteRecordingFromBackground would
            // overwrite that id without parking it back into BackgroundMap - orphaning it.
            // Fail closed: skip the promotion (the board merge is then skipped and logged)
            // rather than trade one dropped merge for a lost recording.
            if (!string.IsNullOrEmpty(treeActiveRecordingId)
                && !string.Equals(treeActiveRecordingId, trackedRecordingId, StringComparison.Ordinal))
            {
                return EvaBoardPromotionDecision.SkipTreeActiveRecordingBusy;
            }

            return EvaBoardPromotionDecision.Promote;
        }

        internal static string BuildInvalidActiveTreeHeadRateLimitKey(
            string source,
            RecordingTree tree,
            uint activeVesselPid,
            string reason)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "{0}-invalid-active-tree-head-tree={1}-activeRec={2}-activePid={3}-reason={4}",
                string.IsNullOrEmpty(source) ? "unknown" : source,
                string.IsNullOrEmpty(tree?.Id) ? "none" : tree.Id,
                string.IsNullOrEmpty(tree?.ActiveRecordingId) ? "none" : tree.ActiveRecordingId,
                activeVesselPid,
                string.IsNullOrEmpty(reason) ? "unspecified" : reason);
        }

        internal struct BackgroundMapEntrySnapshot
        {
            public uint VesselPid;
            public bool HadEntry;
            public string RecordingId;
        }

        internal static List<BackgroundMapEntrySnapshot> CaptureBackgroundMapEntries(
            RecordingTree tree,
            params uint[] vesselPids)
        {
            var snapshots = new List<BackgroundMapEntrySnapshot>();
            if (tree?.BackgroundMap == null || vesselPids == null)
                return snapshots;

            var seen = new HashSet<uint>();
            for (int i = 0; i < vesselPids.Length; i++)
            {
                uint pid = vesselPids[i];
                if (pid == 0 || !seen.Add(pid))
                    continue;

                string recordingId;
                bool hadEntry = tree.BackgroundMap.TryGetValue(pid, out recordingId);
                snapshots.Add(new BackgroundMapEntrySnapshot
                {
                    VesselPid = pid,
                    HadEntry = hadEntry,
                    RecordingId = recordingId
                });
            }

            return snapshots;
        }

        internal static void RestoreBackgroundMapEntries(
            RecordingTree tree,
            List<BackgroundMapEntrySnapshot> snapshots)
        {
            if (tree?.BackgroundMap == null || snapshots == null)
                return;

            for (int i = 0; i < snapshots.Count; i++)
            {
                var snapshot = snapshots[i];
                if (snapshot.VesselPid == 0)
                    continue;

                if (snapshot.HadEntry)
                    tree.BackgroundMap[snapshot.VesselPid] = snapshot.RecordingId;
                else
                    tree.BackgroundMap.Remove(snapshot.VesselPid);
            }
        }

        internal static void RollbackBackgroundParentBranchMutation(
            RecordingTree tree,
            string previousActiveRecordingId,
            string parentRecordingId,
            string previousParentChildBranchPointId,
            BranchPoint bp,
            Recording activeChild,
            Recording backgroundChild,
            List<BackgroundMapEntrySnapshot> previousBackgroundMapEntries)
        {
            if (tree == null)
                return;

            tree.ActiveRecordingId = previousActiveRecordingId;

            if (!string.IsNullOrEmpty(parentRecordingId)
                && tree.Recordings.TryGetValue(parentRecordingId, out Recording parentRecording)
                && parentRecording != null)
            {
                parentRecording.ChildBranchPointId = previousParentChildBranchPointId;
            }

            if (bp != null && !string.IsNullOrEmpty(bp.Id))
                tree.BranchPoints.RemoveAll(candidate => candidate != null && candidate.Id == bp.Id);

            if (activeChild != null && !string.IsNullOrEmpty(activeChild.RecordingId))
                tree.Recordings.Remove(activeChild.RecordingId);
            if (backgroundChild != null && !string.IsNullOrEmpty(backgroundChild.RecordingId))
                tree.Recordings.Remove(backgroundChild.RecordingId);

            RestoreBackgroundMapEntries(tree, previousBackgroundMapEntries);
        }

        /// <summary>
        /// Pure: the UT a Dock / Board merge branches at. The instant the stopped recorder
        /// stopped (<paramref name="recorderStopUT"/>, the clock read at the board / dock), else
        /// the live clock, never before the recorder's last trajectory sample. The last sample
        /// alone is not the merge instant: adaptive sampling skips a vessel that does not move
        /// (a kerbal standing at the hatch), so it can be seconds old, while the merge partner's
        /// background recording, the merged child and the stopped recording's own closing
        /// section all read the live clock. Every split (EVA, undock, decouple) branches at the
        /// live clock too. <paramref name="source"/> names the input used: <c>stop</c>,
        /// <c>live</c> or <c>last-sample</c>.
        /// </summary>
        internal static double ResolveMergeBranchUT(
            double recorderStopUT, double lastCapturedPointUT, double liveUT, out string source)
        {
            double ut;
            if (!double.IsNaN(recorderStopUT) && !double.IsInfinity(recorderStopUT))
            {
                ut = recorderStopUT;
                source = "stop";
            }
            else if (!double.IsNaN(liveUT) && !double.IsInfinity(liveUT))
            {
                ut = liveUT;
                source = "live";
            }
            else
            {
                ut = lastCapturedPointUT;
                source = "last-sample";
                return ut;
            }

            if (!double.IsNaN(lastCapturedPointUT) && !double.IsInfinity(lastCapturedPointUT)
                && lastCapturedPointUT > ut)
            {
                ut = lastCapturedPointUT;
                source = "last-sample";
            }
            return ut;
        }

        /// <summary>
        /// Pure data-model method: creates the BranchPoint and one child Recording object
        /// for a vessel merge (dock or board). Testable without Unity.
        /// Takes a list of parent recording IDs (1 for foreign vessel merge, 2 for two-tree merge)
        /// and returns a single child recording for the merged vessel.
        /// </summary>
        internal static (BranchPoint bp, Recording mergedChild)
            BuildMergeBranchData(
                List<string> parentRecordingIds, string treeId, double mergeUT,
                BranchPointType branchType, uint mergedVesselPid, string mergedVesselName,
                uint targetVesselPersistentId = 0,
                RouteConnectionKind transferKind = RouteConnectionKind.None,
                uint branchPartnerPid = 0,
                string branchPartnerGuid = null)
        {
            string childId = Guid.NewGuid().ToString("N");
            string bpId = Guid.NewGuid().ToString("N");
            uint routeTargetPid = targetVesselPersistentId;
            // Branch stamp decoupling (design-dock-event-graph.md 6.1): the branch
            // point carries the UNGATED couple-event partner identity when the caller
            // supplies one; legacy callers that pass only the gated route pid keep the
            // historical coupling (fallback). Route surfaces below read routeTargetPid
            // exclusively, so a stamp without route eligibility never invents proof.
            uint branchTargetPid = branchPartnerPid != 0
                ? branchPartnerPid : targetVesselPersistentId;

            var bp = new BranchPoint
            {
                Id = bpId,
                UT = mergeUT,
                Type = branchType,
                ParentRecordingIds = new List<string>(parentRecordingIds),
                ChildRecordingIds = new List<string> { childId },
                MergeCause = ParsekFlightSplitBrancher.GetMergeCauseForBranchType(branchType),
                TargetVesselPersistentId = branchTargetPid,
                // The guid names the same vessel as the pid, so it never outlives a zero pid.
                TargetVesselGuid = branchTargetPid != 0 && !string.IsNullOrEmpty(branchPartnerGuid)
                    ? branchPartnerGuid : null
            };

            var mergedChild = new Recording
            {
                RecordingId = childId,
                TreeId = treeId,
                VesselPersistentId = mergedVesselPid,
                VesselName = mergedVesselName,
                RecordedVesselName = mergedVesselName,
                ParentBranchPointId = bpId,
                ExplicitStartUT = mergeUT,
                TransferTargetVesselPid = branchType == BranchPointType.Dock ? routeTargetPid : 0,
                TransferKind = branchType == BranchPointType.Dock && routeTargetPid != 0
                    ? (transferKind != RouteConnectionKind.None ? transferKind : RouteConnectionKind.DockingPort)
                    : RouteConnectionKind.None
            };

            return (bp, mergedChild);
        }

        /// <summary>
        /// Claw producer (design-logistics-claw-producer.md 2.1): an EVA kerbal
        /// grab fires a real Part.Couple (findings 1.4) but is never a logistics
        /// transfer, so its route window is suppressed at capture by dropping
        /// the route target. Shared by both OnPartCouple paths (live and
        /// retroactive); pure except for the Info log, so unit tests pin the
        /// decision through the log sink.
        /// </summary>
        internal static uint SuppressRouteWindowForEvaGrab(
            uint routeTargetPid,
            bool involvesEva,
            RouteConnectionKind kind,
            string pathLabel)
        {
            if (!involvesEva || routeTargetPid == 0u)
                return routeTargetPid;
            ParsekLog.Info("Flight",
                $"OnPartCouple{pathLabel}: EVA grab, route window suppressed " +
                $"(kind={kind}, partnerPid={routeTargetPid})");
            return 0u;
        }

        /// <summary>
        /// The branch-point partner stamp: the couple-event partner identity, decoupled
        /// from route eligibility (design-dock-event-graph.md 6.1). Applies the same
        /// self/zero filtering as the route pid but NOT the snapshot/known-recording
        /// disjunct, so a route-ineligible dock still records who it docked with
        /// (derivable retroactively once the partner's tree commits).
        ///
        /// <para>
        /// The EVA suppression keys on the PARTNER side only
        /// (<paramref name="partnerIsEva"/>, from
        /// <see cref="ConnectionProducerClassifier.PartnerIsEvaVessel"/>): a claw grabbing
        /// a kerbal must not mint a claim keyed on the kerbal's pid, but a kerbal taking a
        /// stock external command seat (<c>KerbalEVA</c> <c>On_seatBoard</c> couples the
        /// kerbal's own part onto the seat part) is an EVA recorder merging into the
        /// partner vessel, and that vessel's stamp is the claim the chain walker and the
        /// rewind hold read. Pure; both OnPartCouple paths log the result on their
        /// resolve line.
        /// </para>
        /// </summary>
        internal static uint ResolveBranchPartnerStampPid(
            uint partnerPidFromEvent, uint selfVesselPid, bool partnerIsEva)
        {
            if (partnerIsEva || partnerPidFromEvent == 0u
                || partnerPidFromEvent == selfVesselPid)
                return 0u;
            return partnerPidFromEvent;
        }

        /// <summary>
        /// The branch-point partner stamp of a Board merge: the boarded vessel's pid and live
        /// launch guid when that vessel is outside the tree (another mission's vessel, or one
        /// no recording carries), so the chain walker and the rewind hold see the boarding as
        /// a claim on it, as they do a Dock onto it. A board onto a vessel of the same tree
        /// (its <c>BackgroundMap</c> holds it) is a two-parent merge that already closes that
        /// vessel's own line, so it stays unstamped. Pure.
        /// </summary>
        internal static uint ResolveBoardPartnerStamp(
            bool targetInTree, uint boardedVesselPid, string boardedVesselGuid, out string partnerGuid)
        {
            partnerGuid = null;
            if (targetInTree || boardedVesselPid == 0u)
                return 0u;
            partnerGuid = string.IsNullOrEmpty(boardedVesselGuid) ? null : boardedVesselGuid;
            return boardedVesselPid;
        }

        /// <summary>
        /// The launch guid to stamp beside the branch-point partner pid: the live
        /// <c>Vessel.id</c> of whichever couple-event side carries
        /// <paramref name="partnerStampPid"/>, read while both vessels still exist. The pid
        /// alone is craft-baked and freed when the partner is absorbed, so a relaunch of the
        /// same craft can reuse it; the guid keeps the chain walker and the cross-tree dock
        /// links from pooling the two launches when no recording in the claiming tree
        /// carries the partner's pid. Null when the stamp is 0 or neither side matches /
        /// has an id (the consumers then keep the pid-only resolution). Pure.
        /// </summary>
        internal static string ResolveDockPartnerGuidFromEvent(
            uint partnerStampPid, uint fromVesselPid, string fromVesselGuid,
            uint toVesselPid, string toVesselGuid)
        {
            if (partnerStampPid == 0u)
                return null;
            if (fromVesselPid == partnerStampPid && !string.IsNullOrEmpty(fromVesselGuid))
                return fromVesselGuid;
            if (toVesselPid == partnerStampPid && !string.IsNullOrEmpty(toVesselGuid))
                return toVesselGuid;
            return null;
        }

        /// <summary>
        /// PHANTOM-SUPERSEDE-RIDES-GATED-PID: resolves the pid whose committed terminal
        /// spawn a dock merge must suppress, returning 0 when the suppression does not
        /// apply.
        ///
        /// <para>
        /// The absorbed-vessel spawn suppression is a PARTNER-IDENTITY concern, not a
        /// route concern, so it reads the branch point's ungated couple-event partner
        /// stamp (<see cref="BranchPoint.TargetVesselPersistentId"/>, produced by
        /// <see cref="BuildMergeBranchData"/> from
        /// <see cref="ResolveBranchPartnerStampPid"/> with a legacy fallback to the gated
        /// route pid) rather than the route-eligibility-gated
        /// <c>routeTargetVesselPid</c>.
        /// </para>
        ///
        /// <para>
        /// <b>The newly-admitted population, stated precisely</b> — route eligibility is
        /// a DISJUNCTION (<c>pid resolvable &amp;&amp; (partnerSnapshotCaptured ||
        /// partnerKnown)</c>, both <c>OnPartCouple</c> paths), and
        /// <c>partnerSnapshotCaptured</c> is true for any partner still loaded with parts
        /// at couple time. So an ordinary physically-docking Parsek spawn WAS already
        /// eligible; "Parsek spawns were route-unknown" is too broad a claim and is not
        /// the mechanism. What the gated pid actually loses is the dock where the pid
        /// resolves but BOTH disjuncts fail: no usable pre-couple snapshot (KSP already
        /// reparented <c>data.from.vessel</c> onto <c>data.to.vessel</c> — the retroactive
        /// path's own §5.1 note — or the partner has no parts, or
        /// <c>FlightRecorder.TryBackupSnapshot</c> returned null) AND
        /// <c>IsKnownDockPartnerForRoute</c> finds nothing, since it compares ONLY against
        /// <see cref="Recording.VesselPersistentId"/> and a Parsek-spawned vessel is live
        /// under its KSP-unique <c>SpawnedVesselPersistentId</c>. That narrow set is
        /// nonetheless exactly what
        /// <see cref="TreeCommitService.MarkTerminalSpawnSupersededByDockMerge"/> matches on
        /// its spawn-pid route, so it is real phantom exposure — the change is a strict
        /// widening, never a re-aim.
        /// </para>
        ///
        /// <para>
        /// <b>Read the guid gate correctly for that population.</b> The
        /// <c>absorbedLaunchGuid</c> the call site passes has exactly one source: the
        /// pre-couple partner snapshot. For a newly-admitted dock that snapshot disjunct
        /// was false by construction, so the guid is ALWAYS null there and the
        /// <c>GuidsConclusivelyDiffer</c> gate is inert on 100% of the new population.
        /// Safety comes from a different fact: <c>!partnerKnown</c> means no committed
        /// recording carries <c>VesselPersistentId == absorbedPid</c>, so the guid-gated
        /// <c>bakedPidMatch</c> route cannot fire at all — only the collision-free
        /// <c>uniqueSpawnMatch</c> route can, and CLAUDE.md's identity rule sanctions that
        /// one as pid-only precisely because a KSP-unique spawn pid cannot collide.
        /// </para>
        ///
        /// <para>
        /// The EVA-grab carve-out survives the switch: both
        /// <see cref="ResolveBranchPartnerStampPid"/> (when the partner is the EVA kerbal)
        /// and <see cref="SuppressRouteWindowForEvaGrab"/> zero their pid, so a claw grab of
        /// a kerbal still suppresses nothing. A kerbal taking an external seat stamps the
        /// seat's vessel, which survives as the merged vessel, so it suppresses nothing
        /// either (the merged-pid check below).
        /// </para>
        /// </summary>
        internal static uint ResolveDockMergeSpawnSuppressionPid(
            BranchPointType branchType, uint branchStampPid, uint mergedVesselPid)
        {
            // Dock-only: boarding does not absorb a separate spawned / adopted committed
            // leaf (a foreign Board's stamp names the vessel that flies on as the merged child).
            if (branchType != BranchPointType.Dock) return 0u;
            // 0 = no resolvable partner; == merged means the partner survived AS the
            // merged vessel, so its terminal spawn is owned by the live continuation.
            if (branchStampPid == 0u || branchStampPid == mergedVesselPid) return 0u;
            return branchStampPid;
        }

        internal static bool TryBuildRouteEndpointFromSnapshot(
            ConfigNode snapshot,
            uint expectedVesselPersistentId,
            out RouteEndpoint endpoint,
            out int endpointSituation)
        {
            endpoint = default(RouteEndpoint);
            endpointSituation = -1;

            if (snapshot == null || expectedVesselPersistentId == 0)
                return false;

            string pidStr = snapshot.GetValue("persistentId");
            if (pidStr == null ||
                !uint.TryParse(pidStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint pid) ||
                pid != expectedVesselPersistentId)
            {
                return false;
            }

            if (!ParsekFlightSplitBrancher.TryParseRouteEndpointSituation(snapshot, out Vessel.Situations situation))
                return false;

            if (!ParsekFlightSplitBrancher.TryGetSnapshotRouteCoordinate(snapshot, "lat", "latitude", out double latitude) ||
                !ParsekFlightSplitBrancher.TryGetSnapshotRouteCoordinate(snapshot, "lon", "longitude", out double longitude) ||
                !ParsekFlightSplitBrancher.TryGetSnapshotRouteCoordinate(snapshot, "alt", "altitude", out double altitude))
            {
                return false;
            }

            LiveVesselSnapshot.TryGetSnapshotReferenceBodyName(snapshot, out string bodyName);

            // Same stamp from the SNAPSHOT path: the background parent's own VESSEL node is
            // a pre-couple record of the endpoint, so its `root` index names the launch-unique
            // part flightID. An unreadable root leaves 0, which degrades this endpoint to the
            // pid + proximity walk it always had rather than refusing it.
            VesselSnapshotOps.TryReadRootPartFlightId(snapshot, out uint snapshotRootPartUId);

            endpoint = new RouteEndpoint
            {
                VesselPersistentId = pid,
                RootPartUId = snapshotRootPartUId,
                BodyName = bodyName,
                Latitude = latitude,
                Longitude = longitude,
                Altitude = altitude,
                IsSurface = ParsekFlightSplitBrancher.IsRouteEndpointSurfaceSituation(situation)
            };
            endpointSituation = (int)situation;
            return true;
        }

        /// <summary>
        /// Pure helper: resolves the dock partner's vessel persistentId directly from
        /// the KSP couple event, independent of <c>activeTree.BackgroundMap</c>. Returns
        /// the side of the dock pair that is NOT the recorder's own vessel, or 0 when
        /// neither side qualifies. Used by the route-proof path so cross-tree partners
        /// (committed recording in a previous tree, not in the current
        /// <c>BackgroundMap</c>) still resolve correctly.
        /// </summary>
        internal static uint ResolveDockPartnerPidFromEvent(
            uint fromVesselPid,
            uint toVesselPid,
            uint selfVesselPid)
        {
            if (fromVesselPid != 0 && fromVesselPid != selfVesselPid) return fromVesselPid;
            if (toVesselPid != 0 && toVesselPid != selfVesselPid) return toVesselPid;
            return 0;
        }

        /// <summary>
        /// Pure: true when a couple event joined two OTHER vessels, neither of them the recorded
        /// one. Stock docks any two loaded ships whose ports meet, flown or not. An event whose
        /// sides cannot be told apart (an unknown pid, or both parts already on one vessel) is
        /// not proof of that and answers false.
        /// </summary>
        internal static bool IsCoupleBetweenOtherVessels(
            uint fromVesselPid, uint toVesselPid, uint recordedVesselPid)
        {
            return fromVesselPid != 0u && toVesselPid != 0u && recordedVesselPid != 0u
                && fromVesselPid != toVesselPid
                && fromVesselPid != recordedVesselPid
                && toVesselPid != recordedVesselPid;
        }

        /// <summary>
        /// Validation gate for route-eligibility of a dock partner. Returns true when
        /// the partner has a known Parsek recording — either an entry in the current
        /// <paramref name="activeTreeRecordings"/> (excluding the recorder's own
        /// vessel) or in <paramref name="committedRecordings"/>. Returns false for
        /// truly foreign vessels (KSP-visible but no Parsek recording), keeping them
        /// out of the route-proof path while still allowing the dock to merge normally.
        /// </summary>
        internal static bool IsKnownDockPartnerForRoute(
            uint partnerPid,
            uint selfVesselPid,
            IEnumerable<Recording> activeTreeRecordings,
            IReadOnlyList<Recording> committedRecordings)
        {
            if (partnerPid == 0 || partnerPid == selfVesselPid) return false;

            if (activeTreeRecordings != null)
            {
                foreach (Recording r in activeTreeRecordings)
                {
                    if (r != null && r.VesselPersistentId == partnerPid) return true;
                }
            }

            if (committedRecordings != null)
            {
                for (int i = 0; i < committedRecordings.Count; i++)
                {
                    Recording r = committedRecordings[i];
                    if (r != null && r.VesselPersistentId == partnerPid) return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Pure helper: the absorbed partner of a TARGET-side dock (our recorder's vessel
        /// survives as the merged vessel). The couple event names the partner directly
        /// (<paramref name="partnerPidFromEvent"/>); when that pid is a member of the active
        /// tree's <c>BackgroundMap</c> it is the absorbed same-tree vessel and becomes the
        /// merge's second parent. Otherwise the partner is foreign or cross-tree and the
        /// answer is 0 (single-parent merge). No shape heuristic over the map: onPartCouple
        /// fires BEFORE KSP merges the vessels, so the real partner still has all its parts,
        /// and a "vessel gone or partless" scan could only match a DIFFERENT member (an
        /// unloaded on-rails background stage reads zero parts) and dock it by mistake.
        /// </summary>
        internal static uint ResolveTargetSideAbsorbedPid(
            uint partnerPidFromEvent,
            uint mergedPid,
            ICollection<uint> backgroundMapPids)
        {
            if (partnerPidFromEvent != 0
                && partnerPidFromEvent != mergedPid
                && backgroundMapPids != null
                && backgroundMapPids.Contains(partnerPidFromEvent))
            {
                return partnerPidFromEvent;
            }
            return 0;
        }

        /// <summary>
        /// Step 2 of <see cref="CreateMergeBranch"/>: flushes the stopped recorder's captured
        /// data into the active parent recording, stamps its Docked / Boarded terminal state,
        /// and copies the recorder's rewind save to the tree root. The rewind save lives only
        /// in CaptureAtStop once the recorder stops, and the merged child's recorder starts as
        /// a promotion without one, so a tree whose first boundary is a dock or board merge
        /// keeps its R button only through this copy (the split path copies at the same seam).
        /// Returns the parent recording, or null when the tree does not hold it.
        /// </summary>
        internal static Recording FlushStoppedRecorderIntoMergeParent(
            RecordingTree tree,
            string activeParentRecordingId,
            FlightRecorder stoppedRecorder,
            BranchPointType branchType,
            double mergeUT)
        {
            if (tree == null || string.IsNullOrEmpty(activeParentRecordingId)) return null;
            Recording activeParentRec;
            if (!tree.Recordings.TryGetValue(activeParentRecordingId, out activeParentRec))
            {
                ParsekLog.Warn("Flight",
                    $"CreateMergeBranch: active parent '{activeParentRecordingId}' not in tree " +
                    $"'{tree.Id}'; captured data not flushed");
                return null;
            }

            AppendCapturedDataToRecording(activeParentRec, stoppedRecorder?.CaptureAtStop, mergeUT);
            activeParentRec.StampTerminalState(
                (branchType == BranchPointType.Dock)
                    ? TerminalState.Docked : TerminalState.Boarded,
                "MergeBranch.activeParent");
            CopyRewindSaveToRoot(tree, stoppedRecorder, logTag: "CreateMergeBranch");
            return activeParentRec;
        }

        /// <summary>
        /// Pure: the name a leg takes at its close. Only the RECORDED vessel itself may refresh
        /// it, and only on a positive identity match: the live vessel's pid equals the recorded
        /// pid AND both launch guids are known and equal. Otherwise (the vessel is gone, never
        /// resolved, or a guid is unknown or differs) the leg keeps <paramref name="existingName"/>.
        /// A name of another vessel (the stop-time active vessel) is never an input.
        /// <paramref name="source"/> is <c>recorded-vessel</c>, <c>kept-existing</c> or
        /// <c>none</c> (no live match and no existing name: the caller decides).
        /// </summary>
        internal static string ResolveRecordedVesselNameAtClose(
            string existingName,
            uint recordedPid,
            string recordedGuid,
            uint liveVesselPid,
            string liveVesselGuid,
            string liveVesselName,
            out string source)
        {
            string rg = VesselLaunchIdentity.NormalizeGuid(recordedGuid);
            string lg = VesselLaunchIdentity.NormalizeGuid(liveVesselGuid);
            bool positive = recordedPid != 0
                && liveVesselPid == recordedPid
                && rg != null && lg != null
                && string.Equals(rg, lg, StringComparison.OrdinalIgnoreCase);
            if (positive && !string.IsNullOrEmpty(liveVesselName))
            {
                source = "recorded-vessel";
                return liveVesselName;
            }
            if (!string.IsNullOrEmpty(existingName))
            {
                source = "kept-existing";
                return existingName;
            }
            source = "none";
            return null;
        }

        /// <summary>
        /// Pure: true when an undock whose background half is debris must still branch because
        /// resuming would record under the wrong vessel: focus moved to the NEW vessel (the
        /// departing half) and the half left behind is the vessel the recorder was recording.
        /// <c>ResumeAfterFalseAlarm</c> binds to the active vessel, while the tree recording keeps
        /// the recorded vessel's pid, so the departing vessel's flight would be written into the
        /// left-behind vessel's recording. The decoupler twin of this case resumes on the recorded
        /// vessel and hands focus over (VN8); an undock has its own branch type, so it branches.
        /// </summary>
        internal static bool ShouldBranchUndockWhenFocusLeftTheRecordedDebrisHalf(
            uint recordedPid,
            uint backgroundPid,
            uint activePid,
            uint newVesselPid)
        {
            return recordedPid != 0u
                && backgroundPid == recordedPid
                && activePid != 0u
                && activePid == newVesselPid
                && activePid != recordedPid;
        }

        internal IEnumerator DeferredUndockBranch(
            uint oldVesselPid,
            uint newVesselPid,
            TrajectoryPoint? backgroundInitialTrajectoryPoint = null,
            uint undockedPartPid = 0u,
            ParsekFlightSplitBrancher.UndockedHalf leavingHalf = null)
        {
            yield return null; // defer one frame for KSP to finalize the split

            try
            {
                if (BorrowedFocus.FlownVessel() == null || pendingSplitRecorder == null)
                {
                    ParsekLog.Warn("Flight", "DeferredUndockBranch: invalid state after deferral — aborting");
                    SplitBrancher.FallbackCommitSplitRecorder(pendingSplitRecorder);
                    yield break;
                }

                double branchUT = Planetarium.GetUniversalTime();

                // Resolve which side KSP gave focus to AFTER the one-frame yield. KSP keeps
                // focus on oldVessel for a normal undock, but if the player kept controlling
                // the pod that departed into the new vessel, KSP moves focus to it one frame
                // later (Vessel.WaitAndSwitchFocus). Mirror DeferredEvaBranch: the recorder
                // follows the focused side (active child), the OTHER side is backgrounded.
                Vessel activeVessel = BorrowedFocus.FlownVessel();
                uint activePid = activeVessel.persistentId;
                uint backgroundPid = SegmentBoundaryLogic.ResolveUndockBackgroundPid(
                    activePid, oldVesselPid, newVesselPid);

                if (activePid != oldVesselPid && activePid != newVesselPid)
                {
                    ParsekLog.Verbose("Flight",
                        $"DeferredUndockBranch: active vessel pid={activePid} is neither undock side " +
                        $"(old={oldVesselPid}, new={newVesselPid}); defaulting to background new, active stays current");
                }
                else
                {
                    ParsekLog.Verbose("Flight",
                        $"DeferredUndockBranch: active vessel pid={activePid} (old={oldVesselPid}, " +
                        $"new={newVesselPid}); backgrounding pid={backgroundPid}");
                }

                // Deduplication check keys on the backgrounded vessel (the new tree child).
                if (!SplitBrancher.CheckBranchDeduplication(branchUT, backgroundPid))
                {
                    SplitBrancher.ResumeSplitRecorder(pendingSplitRecorder, "undock dedup skip");
                    yield break;
                }

                // Find the vessel that goes to background.
                Vessel backgroundVessel = FlightRecorder.FindVesselByPid(backgroundPid);
                if (backgroundVessel == null)
                {
                    ParsekLog.Verbose("Flight", $"DeferredUndockBranch: vessel pid={backgroundPid} not found, debris destroyed, resuming recording");
                    SplitBrancher.ResumeSplitRecorder(pendingSplitRecorder, "undocked vessel not found");
                    yield break;
                }

                // Debris filter: a crewed vessel with no command module still gets its own
                // branch (ShouldRecordAsOwnBranch); only crewless commandless halves are debris.
                // When focus moved to the departing half and the debris half is the vessel the
                // recorder was recording (a crewed tug leaving a probe-less depot that kept the
                // root part), resuming would rebind the recorder to the focused vessel while the
                // tree recording keeps the depot's pid: branch instead, so each half is recorded
                // under its own vessel (todo UNDOCK-FOCUS-MOVE-RECORDS-UNDER-WRONG-VESSEL).
                bool backgroundIsOwnBranch = ShouldRecordAsOwnBranch(backgroundVessel);
                uint recordedPid = pendingSplitRecorder.RecordingVesselId;
                if (!backgroundIsOwnBranch
                    && ShouldBranchUndockWhenFocusLeftTheRecordedDebrisHalf(
                        recordedPid, backgroundPid, activePid, newVesselPid))
                {
                    ParsekLog.Info("Flight",
                        $"DeferredUndockBranch: focus moved to the departing vessel pid={activePid} and the " +
                        $"half left behind (pid={backgroundPid}) is the recorded vessel; branching instead of " +
                        $"resuming on the focused vessel (recordedPid={recordedPid})");
                }
                else if (!backgroundIsOwnBranch)
                {
                    ParsekLog.Verbose("Flight",
                        $"DeferredUndockBranch: vessel pid={backgroundPid} is not trackable (debris), resuming recording " +
                        $"capturedSeed={backgroundInitialTrajectoryPoint.HasValue}");
                    SplitBrancher.ResumeSplitRecorder(pendingSplitRecorder, "undocked vessel is debris");
                    SplitBrancher.RecordUndockedHalf(leavingHalf, undockedPartPid);
                    yield break;
                }

                // Recorder follows the focused vessel (active child); the other goes to background.
                SplitBrancher.CreateSplitBranch(
                    BranchPointType.Undock,
                    activeVessel,
                    backgroundVessel,
                    branchUT,
                    backgroundInitialTrajectoryPoint: backgroundInitialTrajectoryPoint,
                    undockedPartPid: undockedPartPid);
            }
            finally
            {
                pendingSplitInProgress = false;
                pendingSplitRecorder = null;
            }
        }

        internal IEnumerator DeferredEvaBranch(string kerbalName, GameEvents.FromToAction<Part, Part> evaData)
        {
            yield return null; // defer one frame for vessel switch to complete

            try
            {
                if (BorrowedFocus.FlownVessel() == null || pendingSplitRecorder == null)
                {
                    ParsekLog.Warn("Flight", "DeferredEvaBranch: invalid state after deferral — aborting");
                    SplitBrancher.FallbackCommitSplitRecorder(pendingSplitRecorder);
                    yield break;
                }

                double branchUT = Planetarium.GetUniversalTime();

                // Get the EVA kerbal vessel and the ship vessel
                Vessel evaVessel = evaData.to?.vessel;
                Vessel shipVessel = evaData.from?.vessel;

                if (evaVessel == null)
                {
                    ParsekLog.Warn("Flight", "DeferredEvaBranch: EVA vessel is null — aborting");
                    SplitBrancher.FallbackCommitSplitRecorder(pendingSplitRecorder);
                    yield break;
                }

                uint evaPid = evaVessel.persistentId;
                if (!SplitBrancher.CheckBranchDeduplication(branchUT, evaPid))
                {
                    SplitBrancher.ResumeSplitRecorder(pendingSplitRecorder, "EVA dedup skip");
                    yield break;
                }

                // Determine which vessel is active by checking FlightGlobals.ActiveVessel
                Vessel currentActive = BorrowedFocus.FlownVessel();
                Vessel activeChild;
                Vessel backgroundChild;

                if (currentActive != null && currentActive.persistentId == evaPid)
                {
                    // KSP switched to the EVA kerbal (expected)
                    activeChild = evaVessel;
                    backgroundChild = shipVessel;
                    ParsekLog.Verbose("Flight", $"DeferredEvaBranch: EVA kerbal is active (expected path), evaPid={evaPid}");
                }
                else if (currentActive != null && shipVessel != null &&
                         currentActive.persistentId == shipVessel.persistentId)
                {
                    // KSP hasn't switched yet — ship is still active
                    activeChild = shipVessel;
                    backgroundChild = evaVessel;
                    // Note: tree vessel switch handling will sort out promotion when KSP switches
                    ParsekLog.Verbose("Flight", $"DeferredEvaBranch: ship still active (KSP hasn't switched), shipPid={shipVessel.persistentId}");
                }
                else
                {
                    // Ambiguous — default to EVA kerbal as active (most common case)
                    activeChild = evaVessel;
                    backgroundChild = shipVessel;
                    ParsekLog.Verbose("Flight", $"DeferredEvaBranch: ambiguous active vessel, defaulting to EVA kerbal, activePid={currentActive?.persistentId}");
                }

                SplitBrancher.CreateSplitBranch(BranchPointType.EVA, activeChild, backgroundChild, branchUT, kerbalName, evaPid);
            }
            finally
            {
                pendingSplitInProgress = false;
                pendingSplitRecorder = null;
            }
        }

        internal IEnumerator DeferredEvaBranchFromBackgroundParent(
            string parentRecordingId,
            uint sourceVesselPid,
            string kerbalName,
            GameEvents.FromToAction<Part, Part> evaData)
        {
            yield return null; // defer one frame for vessel switch to complete

            try
            {
                if (activeTree == null)
                {
                    ParsekLog.Warn("Flight", "DeferredEvaBranchFromBackgroundParent: no active tree after deferral - aborting");
                    yield break;
                }

                // Something else that left the ship in the same frame can have ended its leg since.
                backgroundRecorder?.RunPendingSplitCheckBeforeBranchOff(sourceVesselPid);
                if (activeTree.BackgroundMap.TryGetValue(sourceVesselPid, out string currentLegId)
                    && currentLegId != parentRecordingId)
                {
                    ParsekLog.Info("Flight",
                        $"DeferredEvaBranchFromBackgroundParent: the ship goes on in a new leg, branching off that one " +
                        $"(sourcePid={sourceVesselPid} was={parentRecordingId ?? "null"} now={currentLegId})");
                    parentRecordingId = currentLegId;
                }

                if (string.IsNullOrEmpty(parentRecordingId)
                    || !activeTree.Recordings.ContainsKey(parentRecordingId))
                {
                    ParsekLog.Warn("Flight",
                        $"DeferredEvaBranchFromBackgroundParent: parent recording '{parentRecordingId ?? "null"}' " +
                        "is missing after deferral - aborting");
                    yield break;
                }

                double branchUT = Planetarium.GetUniversalTime();
                Vessel evaVessel = evaData.to?.vessel;
                Vessel shipVessel = evaData.from?.vessel;

                if (evaVessel == null || shipVessel == null)
                {
                    ParsekLog.Warn("Flight",
                        $"DeferredEvaBranchFromBackgroundParent: EVA data missing vessel " +
                        $"(eva={(evaVessel != null ? evaVessel.persistentId.ToString(CultureInfo.InvariantCulture) : "null")}, " +
                        $"ship={(shipVessel != null ? shipVessel.persistentId.ToString(CultureInfo.InvariantCulture) : "null")}) - aborting");
                    yield break;
                }

                uint evaPid = evaVessel.persistentId;
                if (!SplitBrancher.CheckBranchDeduplication(branchUT, evaPid))
                {
                    ParsekLog.Verbose("Flight",
                        $"DeferredEvaBranchFromBackgroundParent: skipping duplicate EVA branch for pid={evaPid}");
                    yield break;
                }

                Vessel currentActive = BorrowedFocus.FlownVessel();
                Vessel activeChild;
                Vessel backgroundChild;
                uint currentActivePid = currentActive?.persistentId ?? 0u;
                switch (DecideEvaBackgroundParentFocus(currentActivePid, evaPid, sourceVesselPid))
                {
                    case EvaBackgroundParentFocusDecision.EvaKerbalActive:
                        activeChild = evaVessel;
                        backgroundChild = shipVessel;
                        ParsekLog.Verbose("Flight",
                            $"DeferredEvaBranchFromBackgroundParent: EVA kerbal is active, evaPid={evaPid}");
                        break;

                    case EvaBackgroundParentFocusDecision.SourceVesselActive:
                        activeChild = shipVessel;
                        backgroundChild = evaVessel;
                        ParsekLog.Verbose("Flight",
                            $"DeferredEvaBranchFromBackgroundParent: source vessel is still active, sourcePid={sourceVesselPid}");
                        break;

                    default:
                        ParsekLog.Warn("Flight",
                            $"DeferredEvaBranchFromBackgroundParent: refusing to branch because active vessel is neither " +
                            $"EVA nor source (flightActivePid={currentActivePid}, evaPid={evaPid}, sourcePid={sourceVesselPid})");
                        yield break;
                }

                SplitBrancher.CreateSplitBranchFromBackgroundParent(
                    parentRecordingId,
                    sourceVesselPid,
                    activeChild,
                    backgroundChild,
                    branchUT,
                    kerbalName,
                    evaPid,
                    branchPath: "background-parent");
            }
            finally
            {
                pendingSplitInProgress = false;
            }
        }

        internal IEnumerator DeferredJointBreakCheck()
        {
            yield return null; // defer one frame for vessel split to finalize

            try
            {
                if (BorrowedFocus.FlownVessel() == null)
                {
                    ParsekLog.Verbose("Flight", "DeferredJointBreakCheck: no active vessel after deferral");
                    SplitBrancher.FallbackCommitSplitRecorder(pendingSplitRecorder);
                    yield break;
                }

                // If there's no pendingSplitRecorder, the recorder was re-established already
                if (pendingSplitRecorder == null)
                {
                    ParsekLog.Verbose("Flight", "DeferredJointBreakCheck: no pending split recorder");
                    yield break;
                }

                double currentUT = Planetarium.GetUniversalTime();

                // Scan for NEW vessels created by the joint break.
                // Only consider vessels whose PID was NOT in the pre-break snapshot,
                // to avoid false matches with unrelated vessels (e.g., space stations).
                uint recordedPid = pendingSplitRecorder.RecordingVesselId;

                // Collect new vessel PIDs for classification, tracking per-vessel controller status
                var newVesselPids = new List<uint>();
                var newVesselHasController = new Dictionary<uint, bool>();
                bool anyNewVesselHasController = false;

                // First, include vessels caught by onPartDeCoupleNewVesselComplete during recording.
                // Iterate the PID-keyed decoupleControllerStatus dict rather than the
                // decoupleCreatedVessels List<Vessel>, because at terminal crash time
                // KSP has already destroyed those GameObjects and Unity's overloaded ==
                // makes every element compare equal to null — the old path filtered
                // out every fragment and classified the event as WithinSegment (#362).
                if (decoupleControllerStatus != null && decoupleControllerStatus.Count > 0)
                {
                    ParsekLog.Info("Flight",
                        $"DeferredJointBreakCheck: {decoupleControllerStatus.Count} vessel(s) caught by onPartDeCouple");

                    SegmentBoundaryLogic.CollectSynchronouslyCapturedNewVesselPids(
                        recordedPid,
                        decoupleControllerStatus,
                        activeTree?.BackgroundMap,
                        newVesselPids,
                        newVesselHasController,
                        out bool anyNewFromDecouple);

                    if (anyNewFromDecouple)
                        anyNewVesselHasController = true;

                    // Log per-fragment when the live Vessel reference is gone — the fragment
                    // was captured synchronously but terminal destruction already wiped the
                    // GameObject. Classification continues on PID-only data for #362.
                    foreach (var kvp in decoupleControllerStatus)
                    {
                        uint pid = kvp.Key;
                        if (pid == recordedPid) continue;
                        if (activeTree != null && activeTree.BackgroundMap.ContainsKey(pid))
                            continue;

                        Vessel live = FlightRecorder.FindVesselByPid(pid);
                        if (live == null)
                        {
                            ParsekLog.Verbose("Flight",
                                $"DeferredJointBreakCheck: pid={pid} captured synchronously but Vessel reference " +
                                $"is destroyed at deferred-check frame — using PID-only classification (#362)");
                        }
                    }
                }

                // Only joint-break-triggered checks have a meaningful pre-break vessel snapshot.
                // For decouple-only fallback, the synchronously-captured decoupleCreatedVessels list
                // is the authoritative source of new vessels. Scanning all live vessels here would
                // misclassify unrelated or stale debris as part of the current split.
                int foreignOriginSkipped = 0;
                if (pendingDeferredSplitCheckTrigger == DeferredSplitCheckTrigger.JointBreak
                    && FlightGlobals.Vessels != null)
                {
                    for (int i = 0; i < FlightGlobals.Vessels.Count; i++)
                    {
                        Vessel v = FlightGlobals.Vessels[i];
                        if (v == null) continue;
                        DeferredScanCandidate candidate = ClassifyDeferredScanCandidate(
                            v.persistentId,
                            recordedPid,
                            preBreakVesselPids,
                            activeTree,
                            newVesselPids,
                            decoupleOriginByNewPid);
                        if (candidate == DeferredScanCandidate.ForeignOrigin)
                        {
                            foreignOriginSkipped++;
                            continue;
                        }
                        if (candidate == DeferredScanCandidate.Skip)
                            continue;

                        if (!ShouldIncludeVesselInDeferredBreakupScan(v, out string rejectReason))
                        {
                            ParsekLog.Verbose("Flight",
                                $"DeferredJointBreakCheck: ignoring unrelated new vessel pid={v.persistentId} " +
                                $"name='{v.vesselName ?? "<unnamed>"}' type={v.vesselType} reason={rejectReason}");
                            continue;
                        }

                        newVesselPids.Add(v.persistentId);

                        bool hasController = ShouldRecordAsOwnBranch(v);
                        newVesselHasController[v.persistentId] = hasController;
                        if (hasController)
                        {
                            anyNewVesselHasController = true;
                        }
                    }
                }
                ReportDeferredScanForeignOriginSkips(foreignOriginSkipped, recordedPid);

                string splitCheckSource = DescribeDeferredSplitCheckSource(pendingDeferredSplitCheckTrigger);

                // Classify the split result
                var classification = SegmentBoundaryLogic.ClassifyJointBreakResult(
                    recordedPid, newVesselPids, anyNewVesselHasController);

                double branchUT = ResolveDeferredSplitBranchUT(
                    currentUT,
                    pendingSplitTriggerUT,
                    newVesselPids,
                    decoupleCreatedTrajectoryPoints);

                ParsekLog.Info("Coalescer",
                    $"Deferred split classified: source={splitCheckSource}, result={classification}, " +
                    $"newVessels={newVesselPids.Count}, hasController={anyNewVesselHasController}, " +
                    $"recordedPid={recordedPid}");

                if (classification == JointBreakResult.WithinSegment)
                {
                    // No vessel split occurred — emit segment events and resume recording.
                    // The Decoupled PartEvent was already recorded by FlightRecorder.OnPartJointBreak.
                    // Now emit a SegmentEvent to mark this as within-segment breakage (not a DAG branch).
                    ParsekLog.Info("Coalescer",
                        "Within-segment breakage — emitting SegmentEvents and resuming recording");

                    EmitWithinSegmentBreakageSegmentEvents(pendingSplitRecorder, branchUT);

                    SplitBrancher.ResumeSplitRecorder(pendingSplitRecorder, "joint break was within-segment (no vessel split)");
                }
                else if (classification == JointBreakResult.StructuralSplit ||
                         classification == JointBreakResult.DebrisSplit)
                {
                    // Vessel physically split — feed ALL new vessels to crash coalescer.
                    // A single joint break can produce multiple new vessels (e.g., 3-way split),
                    // and each needs to be counted individually.
                    ParsekLog.Info("Coalescer",
                        $"Feeding {newVesselPids.Count} new vessel(s) to coalescer: classification={classification}");

                    foreach (var newPid in newVesselPids)
                    {
                        bool hasController = newVesselHasController.ContainsKey(newPid) && newVesselHasController[newPid];
                        FeedSplitChildToCoalescer(
                            newPid, hasController, branchUT, currentUT,
                            pendingSplitRecorder, pendingDeferredSplitCheckTrigger);
                    }

                    // Stock may already have moved focus to a vessel that came off (the
                    // control part left on it: ModuleDecouple.WaitAndSwitchFocus runs before
                    // this deferred check). The recording still belongs to the vessel it was
                    // recording, so resume on that vessel, not on the active one.
                    Vessel activeAfterSplit = BorrowedFocus.FlownVessel();
                    uint activePidAfterSplit = activeAfterSplit != null ? activeAfterSplit.persistentId : 0u;
                    bool focusLeftRecordedVessel = ShouldResumeSplitOnRecordedVessel(
                        recordedPid,
                        recordedVesselAlive: FlightRecorder.FindVesselByPid(recordedPid) != null,
                        activePidAfterSplit);
                    if (focusLeftRecordedVessel)
                    {
                        ParsekLog.Info("Flight",
                            $"DeferredJointBreakCheck: focus moved off the recorded vessel during the split " +
                            $"(recordedPid={recordedPid}, activePid={activePidAfterSplit}, " +
                            $"activeIsSplitChild={newVesselPids.Contains(activePidAfterSplit)}) - " +
                            $"resuming on the recorded vessel");
                    }

                    // Resume the recorder — the coalescer's Tick will emit the BREAKUP
                    // branch point after the coalescing window expires. The recorder needs
                    // to keep running to capture continued trajectory data.
                    SplitBrancher.ResumeSplitRecorder(pendingSplitRecorder,
                        $"joint break fed to coalescer (classification={classification})",
                        keepRecordedVessel: focusLeftRecordedVessel);

                    // Bug #263 fallback: ensure a Decoupled event exists for every new
                    // vessel's root part. When a symmetry group of radial decouplers fires,
                    // individual onPartJointBreak events race with KSP's vessel-split
                    // processing and some can be dropped mid-pipeline, leaving decoupled
                    // subtrees visible on the ghost during playback. Scanning new vessel
                    // roots post-split is deterministic — every new debris vessel has
                    // exactly one root part, and that root is the part that separated
                    // from the recording vessel. Must run AFTER ResumeSplitRecorder so
                    // the events survive ResumeAfterFalseAlarm's terminal-event trim.
                    if (recorder != null && recorder.IsRecording)
                    {
                        int fallbackAdded = SplitBrancher.EmitFallbackDecoupleEventsForNewVessels(
                            recorder, newVesselPids, branchUT);
                        if (fallbackAdded > 0)
                        {
                            ParsekLog.Info("Flight",
                                $"DeferredJointBreakCheck: added {fallbackAdded} fallback " +
                                $"Decoupled event(s) for new vessel roots at " +
                                $"UT={branchUT.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)}");
                        }
                    }

                    // The recorder resumed on a vessel that is no longer the active one: run
                    // the ordinary vessel-switch hand-off now (the stock switch already fired
                    // while the recorder was stopped, so nothing else would). It emits the
                    // pending split first, while this recording is still the active one, so
                    // the new vessel gets its own child recording; then the recorded vessel
                    // goes to the background recorder and the active vessel is handled as a
                    // switch to a tracked background member.
                    if (focusLeftRecordedVessel
                        && recorder != null && recorder.IsRecording
                        && recorder.RecordingVesselId == recordedPid
                        && BorrowedFocus.FlownVessel() != null
                        && BorrowedFocus.FlownVessel().persistentId != recordedPid)
                    {
                        ParsekLog.Info("Flight",
                            $"DeferredJointBreakCheck: handing focus over after split " +
                            $"(recordedPid={recordedPid}, activePid={BorrowedFocus.FlownVessel().persistentId})");
                        OnVesselSwitchComplete(BorrowedFocus.FlownVessel());
                    }
                }
            }
            finally
            {
                pendingSplitInProgress = false;
                deferredJointBreakCheckInFlight = false;
                pendingSplitRecorder = null;
                pendingDeferredSplitCheckTrigger = DeferredSplitCheckTrigger.None;
                pendingSplitTriggerUT = double.NaN;
                preBreakVesselPids = null;
                // Clear consumed decouple vessels (list stays alive for session, just emptied)
                decoupleCreatedVessels?.Clear();
                decoupleControllerStatus?.Clear();
                decoupleCreatedTrajectoryPoints?.Clear();
                decoupleOriginByNewPid.Clear();
            }
        }

        /// <summary>
        /// Feeds one new vessel of a split to the crash coalescer: pre-captures its snapshot and
        /// split-time trajectory point while it is still alive (#157), classifies its split cause
        /// and adds it to the coalescing window of the tree's active recording (the recording the
        /// split came off). Shared by the deferred joint-break check and the flush of decouple
        /// captures no deferred check will process (owner ruling 2026-11-18, never drop one).
        /// </summary>
        internal void FeedSplitChildToCoalescer(
            uint newPid,
            bool hasController,
            double branchUT,
            double currentUT,
            FlightRecorder splitRecorder,
            DeferredSplitCheckTrigger trigger)
        {
            // Pre-capture snapshot while the vessel is still alive (#157).
            // By coalescer emission time (0.5s later), debris may be destroyed.
            ConfigNode preSnapshot = null;
            TrajectoryPoint? preTrajectoryPoint = null;
            string trajectoryPointSource = "none";
            Vessel childVessel = FlightRecorder.FindVesselByPid(newPid);
            if (childVessel != null)
                preSnapshot = FlightRecorder.TryBackupSnapshot(childVessel);
            TrajectoryPoint capturedPoint = default;
            bool hasCapturedPoint = decoupleCreatedTrajectoryPoints != null
                && decoupleCreatedTrajectoryPoints.TryGetValue(newPid, out capturedPoint);
            if (hasCapturedPoint)
            {
                preTrajectoryPoint = capturedPoint;
                trajectoryPointSource = "decouple-callback";
            }
            else if (childVessel != null)
            {
                preTrajectoryPoint = BackgroundRecorder.CreateAbsoluteTrajectoryPointFromVessel(
                    childVessel, currentUT, preferRootPartSurfacePose: true);
                trajectoryPointSource = "deferred-live-sample";
            }
            else if (childVessel == null)
            {
                trajectoryPointSource = "destroyed-before-capture";
            }

            uint childRootPartPid = childVessel?.rootPart?.persistentId ?? 0u;
            string childSplitCause = ResolveForegroundSplitChildCause(
                newPid,
                decoupleControllerStatus,
                trigger,
                splitRecorder,
                childRootPartPid,
                out bool childWasDecoupleCreated,
                out bool triggerWasDecoupleOnly);
            // Best-available proxy for BranchPoint.DecouplerPartId: the separated
            // child's root part (the part that came off through the decoupler). KSP's
            // decouple callback does not hand us the parent-side decoupler module, and
            // this field has no behavioral consumer (serialized / logged only), so the
            // child root PID is informative without being load-bearing. 0 when unknown,
            // matching the background-recorder decouple path.
            uint childDecouplerPartId = childWasDecoupleCreated
                ? (childVessel?.rootPart?.persistentId ?? 0u)
                : 0u;

            ParsekLog.Info("Coalescer", FormatCoalescerSplitFeedLine(
                newPid,
                hasController,
                childSplitCause,
                childWasDecoupleCreated,
                triggerWasDecoupleOnly,
                childDecouplerPartId,
                preSnapshot,
                preTrajectoryPoint,
                trajectoryPointSource,
                branchUT));
            crashCoalescer.OnSplitEvent(
                branchUT, newPid, hasController,
                splitCause: childSplitCause,
                preSnapshot: preSnapshot,
                preTrajectoryPoint: preTrajectoryPoint,
                decouplerPartId: childDecouplerPartId);
            splitRecorder?.RegisterHighFidelityProximityVessel(
                newPid,
                branchUT,
                "split-child-proximity");
        }

        /// <summary>
        /// Pure: the synchronously captured decouple children (onPartDeCoupleNewVesselComplete)
        /// that no deferred joint-break check will process and that a recorder start, a save or
        /// a scene exit would otherwise clear unseen: every captured pid except the recorded
        /// vessel, a vessel the tree already tracks in the background, and the vessels of the
        /// split being created (<paramref name="excludePidA"/> / <paramref name="excludePidB"/>).
        /// Empty while a deferred joint-break check is in flight (it owns the captures) or when
        /// the recorded vessel is unknown. Sorted, so the feed order is stable.
        /// </summary>
        internal static List<uint> SelectUnprocessedDecoupleCaptures(
            uint recordedPid,
            IReadOnlyDictionary<uint, bool> decoupleControllerStatus,
            IReadOnlyDictionary<uint, string> backgroundMap,
            bool deferredJointBreakCheckInFlight,
            uint excludePidA,
            uint excludePidB)
        {
            var result = new List<uint>();
            if (deferredJointBreakCheckInFlight || recordedPid == 0u
                || decoupleControllerStatus == null || decoupleControllerStatus.Count == 0)
                return result;

            foreach (var kvp in decoupleControllerStatus)
            {
                uint pid = kvp.Key;
                if (pid == 0u || pid == recordedPid) continue;
                if (pid == excludePidA || pid == excludePidB) continue;
                if (backgroundMap != null && backgroundMap.ContainsKey(pid)) continue;
                result.Add(pid);
            }
            result.Sort();
            return result;
        }

        /// <summary>
        /// Feeds decouple children captured since the last split check, which nothing else will
        /// process, to the crash coalescer under the live recording (owner ruling 2026-11-18:
        /// every separated vessel gets its own recording). A decoupler and a docking port fired
        /// in one frame reach here: the undock owns the frame's split and the decouple's
        /// captured booster used to be cleared by the next recorder start. Clears the capture
        /// collections afterwards so no later path feeds them again. Returns how many vessels
        /// were fed.
        /// </summary>
        internal int FeedUnprocessedDecoupleCapturesToCoalescer(
            string reason,
            uint excludePidA,
            uint excludePidB,
            FlightRecorder parentRecorderHint)
        {
            int captured = decoupleControllerStatus?.Count ?? 0;
            if (captured == 0 || crashCoalescer == null)
                return 0;

            FlightRecorder splitRecorder = parentRecorderHint ?? recorder ?? pendingSplitRecorder;
            uint recordedPid = splitRecorder != null ? splitRecorder.RecordingVesselId : 0u;
            List<uint> pids = SelectUnprocessedDecoupleCaptures(
                recordedPid,
                decoupleControllerStatus,
                activeTree?.BackgroundMap,
                deferredJointBreakCheckInFlight,
                excludePidA,
                excludePidB);
            if (pids.Count == 0)
            {
                ParsekLog.Verbose("Coalescer",
                    $"Unprocessed decouple captures: none to feed ({reason}): captured={captured} " +
                    $"recordedPid={recordedPid} deferredCheckInFlight={deferredJointBreakCheckInFlight}");
                return 0;
            }

            double currentUT = Planetarium.GetUniversalTime();
            double branchUT = ResolveDeferredSplitBranchUT(
                currentUT, double.NaN, pids, decoupleCreatedTrajectoryPoints);
            ParsekLog.Info("Coalescer",
                $"Feeding {pids.Count} unprocessed decouple capture(s) to coalescer ({reason}): " +
                $"recordedPid={recordedPid} parentRec={activeTree?.ActiveRecordingId ?? "(none)"} " +
                $"branchUT={branchUT.ToString("F2", CultureInfo.InvariantCulture)} pids=[{string.Join(",", pids)}]");
            for (int i = 0; i < pids.Count; i++)
            {
                uint pid = pids[i];
                bool hasController = decoupleControllerStatus.TryGetValue(pid, out bool c) && c;
                FeedSplitChildToCoalescer(
                    pid, hasController, branchUT, currentUT,
                    splitRecorder, DeferredSplitCheckTrigger.DecoupleCreatedVessel);
            }

            decoupleCreatedVessels?.Clear();
            decoupleControllerStatus.Clear();
            decoupleCreatedTrajectoryPoints?.Clear();
            if (pendingDeferredSplitCheckTrigger == DeferredSplitCheckTrigger.DecoupleCreatedVessel)
                pendingDeferredSplitCheckTrigger = DeferredSplitCheckTrigger.None;
            return pids.Count;
        }

        /// <summary>
        /// How the deferred joint-break scan treats one live vessel: <see cref="DeferredScanCandidate.Skip"/>
        /// for the recorded vessel, a ghost map vessel, a vessel that existed before the break, a
        /// background member or a pid already captured; <see cref="DeferredScanCandidate.ForeignOrigin"/>
        /// for a fragment whose decouple origin chain never reaches the recorded vessel (the caller
        /// counts it); <see cref="DeferredScanCandidate.Consider"/> otherwise.
        /// </summary>
        internal enum DeferredScanCandidate
        {
            Consider = 0,
            Skip = 1,
            ForeignOrigin = 2,
        }

        /// <summary>
        /// The per-vessel prefilter of <see cref="DeferredJointBreakCheck"/>'s joint-break scan,
        /// over the vessel's persistent id. The live vessel checks (null, the breakup-scan type
        /// filter, the controller test) stay in the coroutine.
        /// </summary>
        internal static DeferredScanCandidate ClassifyDeferredScanCandidate(
            uint pid,
            uint recordedPid,
            HashSet<uint> preBreakVesselPids,
            RecordingTree activeTree,
            List<uint> newVesselPids,
            Dictionary<uint, uint> decoupleOriginByNewPid)
        {
            if (pid == recordedPid) return DeferredScanCandidate.Skip;
            if (GhostMapPresence.IsGhostOrDroneVessel(pid)) return DeferredScanCandidate.Skip;

            // Only consider vessels that didn't exist before the break
            if (preBreakVesselPids != null && preBreakVesselPids.Contains(pid))
                return DeferredScanCandidate.Skip;

            // Skip vessels we're already tracking in the tree
            if (activeTree != null && activeTree.BackgroundMap.ContainsKey(pid))
                return DeferredScanCandidate.Skip;

            // Skip if already captured by onVesselCreate
            if (newVesselPids.Contains(pid))
                return DeferredScanCandidate.Skip;

            // Skip a fragment that came off ANOTHER vessel in this window (e.g. a
            // spawned copy breaking on its first unpacked frame): it is not a
            // child of the recording.
            if (SegmentBoundaryLogic.IsForeignDecoupleOrigin(
                    pid, recordedPid, decoupleOriginByNewPid))
            {
                return DeferredScanCandidate.ForeignOrigin;
            }

            return DeferredScanCandidate.Consider;
        }

        /// <summary>
        /// The one summary line of the joint-break scan's foreign-origin skips; silent at zero.
        /// </summary>
        internal static void ReportDeferredScanForeignOriginSkips(int foreignOriginSkipped, uint recordedPid)
        {
            if (foreignOriginSkipped > 0)
            {
                ParsekLog.Info("Flight",
                    $"DeferredJointBreakCheck: skipped {foreignOriginSkipped} new vessel(s) " +
                    $"that came off another vessel (decouple origin chain never reaches " +
                    $"recordedPid={recordedPid})");
            }
        }

        /// <summary>
        /// The source label of a deferred split check: "decouple-only" when the decouple callback
        /// alone triggered it, "joint-break" otherwise.
        /// </summary>
        internal static string DescribeDeferredSplitCheckSource(
            DeferredSplitCheckTrigger pendingDeferredSplitCheckTrigger)
        {
            return
                pendingDeferredSplitCheckTrigger == DeferredSplitCheckTrigger.DecoupleCreatedVessel
                    ? "decouple-only"
                    : "joint-break";
        }

        /// <summary>
        /// The within-segment breakage events of a deferred split check that found no new vessel.
        /// </summary>
        internal static void EmitWithinSegmentBreakageSegmentEvents(
            FlightRecorder pendingSplitRecorder,
            double branchUT)
        {
            // Emit SegmentEvent.PartDestroyed for parts that broke off but didn't split
            // the vessel. Scan recent Decoupled PartEvents to find the broken parts.
            if (pendingSplitRecorder != null)
            {
                var recentDecoupled = pendingSplitRecorder.PartEvents;
                for (int i = recentDecoupled.Count - 1; i >= 0 && i >= recentDecoupled.Count - 5; i--)
                {
                    if (recentDecoupled[i].eventType == PartEventType.Decoupled)
                    {
                        SegmentBoundaryLogic.EmitBreakageSegmentEvents(
                            pendingSplitRecorder.SegmentEvents,
                            branchUT,
                            recentDecoupled[i].partName,
                            recentDecoupled[i].partPersistentId,
                            false, // wasController — full controller monitoring is Phase 1 low-priority
                            null);
                    }
                }
            }
        }

        /// <summary>
        /// The split cause of one foreground split child fed to the crash coalescer, with the two
        /// decouple signals it was decided from. The child's root part pid is read from the live
        /// vessel by the caller.
        /// </summary>
        internal static string ResolveForegroundSplitChildCause(
            uint newPid,
            Dictionary<uint, bool> decoupleControllerStatus,
            DeferredSplitCheckTrigger pendingDeferredSplitCheckTrigger,
            FlightRecorder pendingSplitRecorder,
            uint childRootPartPid,
            out bool childWasDecoupleCreated,
            out bool triggerWasDecoupleOnly)
        {
            // Classify decoupler-initiated (intentional staging / decoupler fire)
            // vs force-driven structural break. A child caught by
            // onPartDeCoupleNewVesselComplete (present in decoupleControllerStatus)
            // came off through Part.decouple(); a decouple-only trigger means the
            // whole split was detected via that callback. Everything else stays a
            // breakup so a genuine crash is never relabelled a decouple.
            childWasDecoupleCreated = decoupleControllerStatus != null
                && decoupleControllerStatus.ContainsKey(newPid);
            triggerWasDecoupleOnly =
                pendingDeferredSplitCheckTrigger == DeferredSplitCheckTrigger.DecoupleCreatedVessel;
            return SegmentBoundaryLogic.ClassifyForegroundSplitChildCause(
                childWasDecoupleCreated, triggerWasDecoupleOnly,
                childBrokeUnderForce: pendingSplitRecorder != null
                    && pendingSplitRecorder.JointChildBrokeUnderForce(childRootPartPid),
                childWasPreAttachedUndock: pendingSplitRecorder != null
                    && pendingSplitRecorder.PartLeftThroughPreAttachedUndock(childRootPartPid),
                childRootPartPid: childRootPartPid);
        }

        /// <summary>
        /// The "Feeding split to coalescer" line of one split child.
        /// </summary>
        internal static string FormatCoalescerSplitFeedLine(
            uint newPid,
            bool hasController,
            string childSplitCause,
            bool childWasDecoupleCreated,
            bool triggerWasDecoupleOnly,
            uint childDecouplerPartId,
            ConfigNode preSnapshot,
            TrajectoryPoint? preTrajectoryPoint,
            string trajectoryPointSource,
            double branchUT)
        {
            return
                $"Feeding split to coalescer: childPid={newPid}, childHasController={hasController}" +
                $", cause={childSplitCause}, decoupleCreated={childWasDecoupleCreated}" +
                $", triggerDecoupleOnly={triggerWasDecoupleOnly}, decouplerPartId={childDecouplerPartId}" +
                $", preSnapshot={preSnapshot != null}, preTrajectoryPoint={preTrajectoryPoint.HasValue} " +
                $"pointSource={trajectoryPointSource} " +
                $"branchUT={branchUT.ToString("F2", CultureInfo.InvariantCulture)}" +
                (preTrajectoryPoint.HasValue
                    ? $" seedUT={preTrajectoryPoint.Value.ut.ToString("F2", CultureInfo.InvariantCulture)}"
                    : string.Empty);
        }

        /// <summary>
        /// Creates a child recording for a breakup branch point. Handles snapshot capture,
        /// terminal state marking for destroyed vessels, and tree wiring.
        /// Caller is responsible for BackgroundMap registration and logging.
        /// The child inherits Generation = parentGeneration + 1, where parentGeneration
        /// is the breakup parent's recording generation (the active recording or rootRec).
        /// </summary>
        internal static void SeedBreakupChildSnapshots(
            Recording childRec,
            uint pid,
            ConfigNode liveSnapshot,
            ConfigNode preCapturedSnapshot)
        {
            if (childRec == null) return;

            // Prefer the pre-captured split-time snapshot for ghost visuals and start
            // manifests so fast-mutating debris does not spawn from its terminal wreck
            // state on playback. Keep the live snapshot for vessel-spawn state when
            // the child is still alive.
            childRec.GhostVisualSnapshot = preCapturedSnapshot != null
                ? preCapturedSnapshot.CreateCopy()
                : (liveSnapshot != null ? liveSnapshot.CreateCopy() : null);
            childRec.VesselSnapshot = liveSnapshot != null
                ? liveSnapshot.CreateCopy()
                : (preCapturedSnapshot != null ? preCapturedSnapshot.CreateCopy() : null);

            ConfigNode manifestSnapshot = childRec.GhostVisualSnapshot ?? childRec.VesselSnapshot;
            childRec.StartResources = VesselSnapshotOps.ExtractResourceManifest(manifestSnapshot);
            int childInvSlots;
            childRec.StartInventory = VesselSnapshotOps.ExtractInventoryManifest(manifestSnapshot, out childInvSlots);
            childRec.StartInventorySlots = childInvSlots;
            childRec.StartCrew = VesselSpawner.ExtractCrewManifest(manifestSnapshot);

            string snapshotSource = preCapturedSnapshot != null
                ? (liveSnapshot != null ? "pre-captured-ghost + live-vessel" : "pre-captured")
                : (liveSnapshot != null ? "live" : "none");
            ParsekLog.Info("Coalescer",
                $"CreateBreakupChildRecording: pid={pid} snapshotSource={snapshotSource} " +
                $"hasGhostSnapshot={childRec.GhostVisualSnapshot != null} " +
                $"hasVesselSnapshot={childRec.VesselSnapshot != null}");
            ParsekLog.Verbose("Coalescer",
                $"CreateBreakupChildRecording: captured {childRec.StartResources?.Count ?? 0} start resource type(s) for pid={pid}");
            ParsekLog.Verbose("Coalescer",
                $"CreateBreakupChildRecording: captured {childRec.StartInventory?.Count ?? 0} start inventory item type(s) for pid={pid}");
            ParsekLog.Verbose("Coalescer",
                $"CreateBreakupChildRecording: captured {childRec.StartCrew?.Count ?? 0} start crew trait(s) for pid={pid}");
        }

        internal static Recording CreateBreakupChildRecording(
            RecordingTree tree, BranchPoint breakupBp,
            uint pid, Vessel vessel, bool isDebris, string fallbackName,
            ConfigNode fallbackSnapshot = null,
            TrajectoryPoint? fallbackTrajectoryPoint = null,
            int parentGeneration = 0,
            string parentRecordingId = null)
        {
            string childRecId = Guid.NewGuid().ToString("N");
            string vesselName = Recording.ResolveLocalizedName(vessel?.vesselName) ?? fallbackName;

            var childRec = new Recording
            {
                RecordingId = childRecId,
                TreeId = tree.Id,
                VesselPersistentId = pid,
                VesselName = vesselName,
                RecordedVesselName = vesselName,
                ParentBranchPointId = breakupBp.Id,
                ExplicitStartUT = breakupBp.UT,
                IsDebris = isDebris,
                Generation = parentGeneration + 1,
                // Pin start-of-recording controller identity from the live breakup-moment
                // vessel. Null when the vessel was destroyed during the coalescing
                // window (no controllable identity to lose anyway — the breakup child
                // already carries TerminalStateValue=Destroyed in that path).
                Controllers = ControllerInfo.CaptureFromVessel(vessel),
                // Launch-unique identity from the same live breakup-moment vessel. Null when
                // it was destroyed during the coalescing window; the snapshot-seeded fallback
                // below covers that case whenever a snapshot exists at all.
                RecordedVesselGuid = AnchorDetector.TryReadLiveVesselGuid(vessel)
            };
            // Stamp the parent-anchor contract on the new child Recording. The breakup
            // branch point's ParentRecordingIds list can have multiple parents in
            // chain-merge cases, so passing parentRecordingId explicitly avoids
            // ambiguity; the focused recording is the right anchor. Caller-decides
            // helper: both debris (IsDebris=true) and controlled-decoupled children
            // (IsDebris=false) receive the contract here.
            Recording.ApplyParentAnchorContract(childRec, parentRecordingId);
            if (!string.IsNullOrEmpty(childRec.ParentAnchorRecordingId))
            {
                string population = childRec.IsDebris ? "debris" : "controlled-child";
                ParsekLog.Verbose("Coalescer",
                    $"Parent-anchor contract applied at breakup: childRecId={childRecId} " +
                    $"childPid={pid} population={population} " +
                    $"parentRecId={parentRecordingId ?? "(none)"}");
            }

            // Bug #419 — invariant-enforcement: before any seed-point or snapshot code
            // runs, trim any pre-existing trajectory points at or after the breakup UT.
            // Debris recordings start empty in the normal path (CreateBreakupChildRecording
            // allocates a fresh Recording via `new Recording { ... }`), so this is a no-op
            // under current callers; but if any future inheritance path grafts parent
            // samples into the child Recording before this function runs, those samples
            // would stitch onto the post-boundary sampler stream and produce the
            // Points[n].ut < Points[n-1].ut failure signature that
            // `CommittedRecordingsHaveValidData` flags. Inclusive trim at breakupBp.UT
            // guarantees the authoritative seed at breakupBp.UT (either fallbackTrajectoryPoint
            // below, or OnVesselBackgrounded's pendingInitialTrajectoryPoint) becomes
            // Points[0] cleanly. The fallbackTrajectoryPoint path supplies its own
            // post-boundary seed (captured during the coalescing window, UT > breakupBp.UT
            // in the vessel-destroyed-during-window scenario) and is applied AFTER the
            // trim, so it is never mistakenly removed.
            // Defensive: under current callers childRec.Points is empty when we reach this line,
            // so the trim is a no-op and the warn below will not fire. Kept to lock the invariant
            // against future inheritance paths that might pre-seed post-boundary samples.
            int trimmedAtBoundary = FlightRecorder.TrimPointsAtOrAfterUT(childRec.Points, breakupBp.UT);
            if (trimmedAtBoundary > 0)
            {
                ParsekLog.Warn("Coalescer",
                    $"CreateBreakupChildRecording: trimmed {trimmedAtBoundary} inherited point(s) at/after " +
                    $"breakup UT={breakupBp.UT.ToString("F2", CultureInfo.InvariantCulture)} " +
                    $"from child recId={childRec.RecordingId} (pid={pid}) to preserve monotonicity (#419)");
            }

            TrajectoryPoint? structuralSeedPoint = ApplyStructuralEventFlagToChildSeed(
                fallbackTrajectoryPoint,
                breakupBp.UT);

            if (vessel != null)
            {
                ConfigNode liveSnapshot = FlightRecorder.TryBackupSnapshot(vessel);
                SeedBreakupChildSnapshots(childRec, pid, liveSnapshot, fallbackSnapshot);
            }
            else if (fallbackSnapshot != null)
            {
                // Vessel destroyed during coalescing window — use pre-captured snapshot (#157)
                SeedBreakupChildSnapshots(childRec, pid, liveSnapshot: null, preCapturedSnapshot: fallbackSnapshot);
                childRec.StampTerminalState(
                    TerminalState.Destroyed, "CreateBreakupChildRecording.preCapturedSnapshot");
                childRec.ExplicitEndUT = breakupBp.UT;
                if (structuralSeedPoint.HasValue)
                    BackgroundRecorder.ApplyTrajectoryPointToRecording(childRec, structuralSeedPoint.Value);
                ParsekLog.Info("Coalescer",
                    $"CreateBreakupChildRecording: using pre-captured snapshot for pid={pid} (vessel destroyed)");
            }
            else
            {
                childRec.StampTerminalState(
                    TerminalState.Destroyed, "CreateBreakupChildRecording.noSnapshot");
                childRec.ExplicitEndUT = breakupBp.UT;
                if (structuralSeedPoint.HasValue)
                {
                    BackgroundRecorder.ApplyTrajectoryPointToRecording(childRec, structuralSeedPoint.Value);
                    ParsekLog.Info("Coalescer",
                        $"CreateBreakupChildRecording: using pre-captured trajectory point for pid={pid} (vessel destroyed)");
                }
            }

            // Destroyed-vessel arms: the live read above returned nothing, so take the guid
            // from whichever snapshot was seeded (its top-level `pid` IS the Vessel.id) -
            // the same value the load-time backfill reads, applied before the first save.
            // The no-vessel-AND-no-snapshot arm keeps no launch identity at all; there is
            // nothing left to read it from, and that child is stamped Destroyed at the
            // breakup UT with no trajectory of its own.
            if (childRec.AdoptRecordedVesselGuidIfEmpty(
                    VesselLaunchIdentity.TryReadVesselGuid(childRec.VesselSnapshot)
                    ?? VesselLaunchIdentity.TryReadVesselGuid(childRec.GhostVisualSnapshot)))
            {
                ParsekLog.Verbose("Coalescer",
                    $"CreateBreakupChildRecording: launch guid taken from the seeded snapshot " +
                    $"for pid={pid} recId={childRecId} guid={childRec.RecordedVesselGuid}");
            }

            tree.AddOrReplaceRecording(childRec);
            breakupBp.ChildRecordingIds.Add(childRecId);

            return childRec;
        }

        internal static string FormatVector3(Vector3 value)
        {
            var ic = CultureInfo.InvariantCulture;
            return $"({value.x.ToString("F2", ic)}," +
                   $"{value.y.ToString("F2", ic)}," +
                   $"{value.z.ToString("F2", ic)})";
        }

        internal static string FormatVector3d(Vector3d value)
        {
            var ic = CultureInfo.InvariantCulture;
            return $"({value.x.ToString("F2", ic)}," +
                   $"{value.y.ToString("F2", ic)}," +
                   $"{value.z.ToString("F2", ic)})";
        }

        /// <summary>
        /// True when a background parent must not be split again: it carries a child branch
        /// point that already continued its vessel (a same-PID child, or a merge). A
        /// breakup-continuous parent (a decouple or breakup whose children are only the stages
        /// and debris it dropped) is still its vessel's line and may be split, as the
        /// foreground <c>CreateSplitBranch</c> already does.
        /// </summary>
        internal static bool BackgroundParentAlreadySplit(Recording parentRecording, RecordingTree tree)
        {
            if (parentRecording == null || string.IsNullOrEmpty(parentRecording.ChildBranchPointId))
                return false;
            return tree == null
                || !RecordingTree.ChildBranchLeavesVesselLineOpen(
                    parentRecording, tree.Recordings, tree.BranchPoints);
        }

        /// <summary>
        /// Wires a coalescer-emitted BREAKUP branch point into the tree: the active
        /// recording becomes its parent, the tree gains the branch point, and the
        /// recording's ChildBranchPointId links to it.
        /// </summary>
        internal static void WireBreakupIntoTree(
            RecordingTree tree, string activeRecId, Recording activeRec, BranchPoint breakupBp)
        {
            breakupBp.ParentRecordingIds.Add(activeRecId);
            // The parent keeps recording past this split (read by the vessel-line rule).
            breakupBp.ParentContinues = true;
            tree.BranchPoints.Add(breakupBp);
            if (ShouldKeepEndingBranchLink(tree, activeRec, breakupBp, out double endingUT))
            {
                ParsekLog.Info("Coalescer",
                    $"WireBreakupIntoTree: parent '{activeRecId}' keeps the child branch it ends at " +
                    $"'{activeRec.ChildBranchPointId}' (ut={endingUT.ToString("F2", CultureInfo.InvariantCulture)}); " +
                    $"breakup bp={breakupBp.Id} at ut={breakupBp.UT.ToString("F2", CultureInfo.InvariantCulture)} " +
                    "is linked through its parent list only");
                return;
            }
            activeRec.ChildBranchPointId = breakupBp.Id;
        }

        /// <summary>
        /// Pure: true when <paramref name="parentRec"/> already ends at a child branch point of
        /// this tree that <paramref name="breakupBp"/> must not replace: one that sits LATER (the
        /// switch-continuation segment bind flushes a pending split under the prior recording
        /// after the segment's branch point exists), or one at the SAME time that ends the
        /// recording (a part torn off in the frame of a dock: the link names the joined ship).
        /// Two breakups at one time both leave the recording running, so the newer one takes the
        /// link as before.
        /// </summary>
        internal static bool ShouldKeepEndingBranchLink(
            RecordingTree tree, Recording parentRec, BranchPoint breakupBp, out double endingUT)
        {
            endingUT = double.NaN;
            if (tree == null || parentRec == null || breakupBp == null)
                return false;
            string existing = parentRec.ChildBranchPointId;
            if (string.IsNullOrEmpty(existing) || string.Equals(existing, breakupBp.Id, StringComparison.Ordinal))
                return false;
            for (int i = 0; i < tree.BranchPoints.Count; i++)
            {
                BranchPoint bp = tree.BranchPoints[i];
                if (bp != null && string.Equals(bp.Id, existing, StringComparison.Ordinal))
                {
                    endingUT = bp.UT;
                    return bp.UT > breakupBp.UT
                        || (bp.UT == breakupBp.UT && !bp.ParentContinues);
                }
            }
            return false;
        }
    }
}
