using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using Parsek.Display;
using Parsek.Patches;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The placement pass of the map icons plan, step 6: once per frame, before stock draws the
    /// map, decide for every ghost map vessel how it is shown (<see cref="GhostIconMode"/>), write
    /// the pose when the stock icon is to stand somewhere other than on its conic, set the stock
    /// renderer accordingly and record the decision (<see cref="GhostIconPlacement"/>) that every
    /// other surface reads.
    ///
    /// <para>Order: <see cref="DefaultExecutionOrderAttribute"/> -45, after the polyline Driver's
    /// decide pass (-50, which publishes the drawn heads and the "polyline owns the phase" set) and
    /// before stock <c>OrbitRendererBase.LateUpdate</c> (0), which reads the icon's position and
    /// visibility (<c>drawIcons</c>) in <c>DrawNodes</c>. The line Postfix runs after stock and only
    /// enforces <c>line.active == (mode == Conic)</c> from the same record.</para>
    ///
    /// <para>Per ghost: the line classifier (<see cref="GhostOrbitLinePatch.ClassifyForPass"/>)
    /// names the branch; a conic branch whose icon the drive placed is Conic (the terminal branch
    /// only when no recorded pose is at the head); any other frame takes a pose from, in order, the
    /// published polyline head while Parsek's line owns the phase, the flight ghost model, and the
    /// recorded samples at the loop-mapped sample UT (<see cref="GhostMapPlacementResolver"/>, the
    /// rules the plain markers read). A pose the Placed writer accepts is Placed; one it refuses,
    /// or a resolver refusal other than "not started", is Fallback (the plain marker draws); before
    /// the recording starts or loop-hidden is Hidden. Runs in FLIGHT (map open or not) and the
    /// TRACKSTATION. A ghost the pass cannot map to a recording keeps the classifier's own
    /// decision: Conic, or Fallback off the conic. A foreign lane's ghost has no committed
    /// recording: its pose comes from that lane's provider
    /// (<see cref="GhostMapVessels.TryGetForeignPose"/>) and everything after the pose is the
    /// same.</para>
    /// </summary>
    [DefaultExecutionOrder(-45)]
    [KSPAddon(KSPAddon.Startup.Instantly, true /* once */)]
    internal sealed class GhostIconPlacementPass : MonoBehaviour
    {
        internal const string Tag = "GhostIconPlace";

        private static readonly CultureInfo ic = CultureInfo.InvariantCulture;
        private static GhostIconPlacementPass instance;

        private readonly GhostMapPlacementResolver flightResolver = new GhostMapPlacementResolver(
            Tag, "Icon placement", "icon-place-flight-", TryReadFlightGhostMesh);
        private readonly GhostMapPlacementResolver trackingResolver = new GhostMapPlacementResolver(
            Tag, "Icon placement", "icon-place-ts-", null);
        private readonly Dictionary<int, int> cachedIndices = new Dictionary<int, int>();
        // Loop turn-back bodies per committed index (todo LOOP-BODY-FIXED-PHASE-MISMATCH).
        private readonly LoopTurnBackBodiesCache loopTurnBackCache =
            new LoopTurnBackBodiesCache();
        private readonly Dictionary<uint, OrbitRendererBase.DrawMode> savedDrawModes =
            new Dictionary<uint, OrbitRendererBase.DrawMode>();
        private readonly List<uint> pidBuffer = new List<uint>();
        private readonly List<Vessel> vesselBuffer = new List<Vessel>();

        // Map icons step 10: the frame's icon-carrier decision and the list-hidden set it gives,
        // kept across frames so a ghost entering it hands its target and camera off once and a
        // change rebuilds stock's lists once.
        private readonly List<GhostIconCarrier.Member> carrierMembers = new List<GhostIconCarrier.Member>();
        private readonly Dictionary<uint, GhostIconGroupVisibility> visibilityByPid =
            new Dictionary<uint, GhostIconGroupVisibility>();
        private readonly Dictionary<GhostIconCarrier.GroupKey, uint> carrierByGroup =
            new Dictionary<GhostIconCarrier.GroupKey, uint>(GhostIconCarrier.GroupKeyComparer.Instance);
        private readonly Dictionary<GhostIconCarrier.GroupKey, uint> lastCarrierByGroup =
            new Dictionary<GhostIconCarrier.GroupKey, uint>(GhostIconCarrier.GroupKeyComparer.Instance);
        private readonly Dictionary<GhostIconCarrier.GroupKey, GhostIconCarrier.GroupTally> carrierTallyScratch =
            new Dictionary<GhostIconCarrier.GroupKey, GhostIconCarrier.GroupTally>(GhostIconCarrier.GroupKeyComparer.Instance);
        private readonly List<GhostIconCarrier.GroupKey> goneGroupsScratch = new List<GhostIconCarrier.GroupKey>();
        private readonly Dictionary<uint, GhostIconCarrier.GroupKey> groupByPid =
            new Dictionary<uint, GhostIconCarrier.GroupKey>();
        private HashSet<uint> listHiddenThisFrame = new HashSet<uint>();
        private HashSet<uint> listHiddenLastFrame = new HashSet<uint>();
        private HashSet<uint> seenThisFrame = new HashSet<uint>();
        private HashSet<uint> seenLastFrame = new HashSet<uint>();
        private GameScenes lastScene = GameScenes.LOADING;
        private ParsekTrackingStation cachedTrackingStation;

        /// <summary>The pose the pass resolved for one ghost on one frame.</summary>
        internal struct PoseResolution
        {
            public GhostIconPoseKind Kind;
            public GhostMapPlacementResolver.PlacementSource Source;
            public CelestialBody Body;
            public Vector3d BodyRelative;

            /// <summary>The recorded-clock instant the pose is for (the head UT or the sample
            /// UT).</summary>
            public double SampleUT;

            /// <summary>The recording the pose is of (its playback row's id).</summary>
            public string RecordingId;
        }

        void Awake()
        {
            if (instance != null && instance != this)
            {
                Destroy(this);
                return;
            }
            instance = this;
            DontDestroyOnLoad(gameObject);
        }

        void LateUpdate()
        {
            try
            {
                long frameCostPlacementT0 = FrameCostProbe.Begin();
                RunPass();
                FrameCostProbe.End(FrameCostSection.Placement, frameCostPlacementT0);
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited(Tag, "pass-error",
                    "Icon placement pass failed: " + ex.GetType().Name + ": " + ex.Message, 30.0);
            }
        }

        // ---- pure ----

        /// <summary>
        /// PURE: the frame's placement record for one ghost, from the line branch, the resolved
        /// pose and whether the writer accepted it. The mode is
        /// <see cref="GhostIconPlacement.ResolveMode"/>'s; the pose travels with the record when the
        /// mode is Placed or Fallback (the situation policy reads its body and altitude).
        /// </summary>
        internal static GhostIconPlacement BuildRecord(
            uint pid,
            int frame,
            double ut,
            string branch,
            bool conicBranch,
            bool conicIconShown,
            bool terminalBranch,
            PoseResolution pose,
            bool writerAccepted)
        {
            return BuildRecord(pid, frame, ut, branch, conicBranch, conicIconShown, terminalBranch, pose,
                writerAccepted,
                conicBranch ? GhostStockLineRule.AboveSurface : GhostStockLineRule.NotAsked);
        }

        /// <summary>
        /// PURE: <see cref="BuildRecord(uint, int, double, string, bool, bool, bool, PoseResolution, bool)"/>
        /// under the stock line rule's answer (step 7): a held line turns a conic branch into a frame
        /// off the conic, which takes its pose like any other.
        /// </summary>
        internal static GhostIconPlacement BuildRecord(
            uint pid,
            int frame,
            double ut,
            string branch,
            bool conicBranch,
            bool conicIconShown,
            bool terminalBranch,
            PoseResolution pose,
            bool writerAccepted,
            GhostStockLineRule lineRule)
        {
            conicBranch = GhostIconPlacement.IsConicAfterLineRule(conicBranch, lineRule);
            GhostIconMode mode = GhostIconPlacement.ResolveMode(
                conicBranch, conicIconShown, terminalBranch, pose.Kind, writerAccepted);
            bool hasPose = (mode == GhostIconMode.Placed || mode == GhostIconMode.Fallback)
                && (pose.Kind == GhostIconPoseKind.Recorded || pose.Kind == GhostIconPoseKind.Tail)
                && !ReferenceEquals(pose.Body, null);
            return new GhostIconPlacement
            {
                Pid = pid,
                Frame = frame,
                Mode = mode,
                Shown = mode == GhostIconMode.Placed
                    || (mode == GhostIconMode.Conic && conicIconShown),
                Branch = branch,
                LineRule = lineRule,
                PoseKind = pose.Kind,
                HasPose = hasPose,
                Body = hasPose ? pose.Body : null,
                BodyRelative = hasPose ? pose.BodyRelative : Vector3d.zero,
                Altitude = hasPose ? pose.BodyRelative.magnitude - BodyRadius(pose.Body) : double.NaN,
                UT = ut,
                SampleUT = hasPose ? pose.SampleUT : double.NaN,
                Source = hasPose ? GhostMapPlacementResolver.SourceToken(pose.Source) : null,
            };
        }

        // A reference test and a plain field read: a headless test body carries its radius too.
        private static double BodyRadius(CelestialBody body)
        {
            return ReferenceEquals(body, null) ? 0.0 : body.Radius;
        }

        /// <summary>
        /// PURE: the pose kind a resolver answer gives. A placement on the orbit tail (or slid onto
        /// it) is the tail; every other placement is recorded. A refusal outside the recording is
        /// "not started" before its start and "past the end" after; any other refusal is a refusal.
        /// </summary>
        internal static GhostIconPoseKind ClassifyResolverAnswer(
            bool placed,
            GhostMapPlacementResolver.PlacementSource source,
            GhostMapPlacementResolver.PlacementRefusal refusal,
            double sampleUT,
            double recordingStartUT)
        {
            if (placed)
            {
                return source == GhostMapPlacementResolver.PlacementSource.OrbitTail
                    || source == GhostMapPlacementResolver.PlacementSource.TailSlide
                    ? GhostIconPoseKind.Tail
                    : GhostIconPoseKind.Recorded;
            }
            if (refusal == GhostMapPlacementResolver.PlacementRefusal.OutsideRecording)
                return sampleUT < recordingStartUT ? GhostIconPoseKind.BeforeStart : GhostIconPoseKind.PastEnd;
            return GhostIconPoseKind.Refused;
        }

        // ---- the pass ----

        private void RunPass()
        {
            loopTurnBackCache.BeginFrame();
            GameScenes scene = HighLogic.LoadedScene;
            if (scene != lastScene)
            {
                ResetSceneState(lastScene, scene);
                lastScene = scene;
            }
            if (scene != GameScenes.FLIGHT && scene != GameScenes.TRACKSTATION)
                return;
            if (GhostMapPresence.ghostMapVesselPids.Count == 0 && seenLastFrame.Count == 0)
                return;

            int frame = Time.frameCount;
            double ut = Planetarium.GetUniversalTime();
            bool flight = scene == GameScenes.FLIGHT;
            GhostPlaybackLogic.LoopUnitSet loopUnits = ResolveLoopUnits(flight);

            pidBuffer.Clear();
            foreach (uint pid in GhostMapPresence.ghostMapVesselPids)
                pidBuffer.Add(pid);

            int conic = 0, placed = 0, fallback = 0, hidden = 0, skipped = 0;
            seenThisFrame.Clear();
            vesselBuffer.Clear();
            for (int i = 0; i < pidBuffer.Count; i++)
            {
                uint pid = pidBuffer[i];
                if (!FlightGlobals.FindVessel(pid, out Vessel v) || v == null || v.orbitRenderer == null)
                {
                    skipped++;
                    vesselBuffer.Add(null);
                    continue;
                }
                vesselBuffer.Add(v);
            }

            int contested = DecideCarriers(ut, loopUnits);

            int loopHidden = 0, carrierHidden = 0;
            listHiddenThisFrame.Clear();
            for (int i = 0; i < pidBuffer.Count; i++)
            {
                Vessel v = vesselBuffer[i];
                if (v == null)
                    continue;
                uint pid = pidBuffer[i];
                seenThisFrame.Add(pid);
                if (!visibilityByPid.TryGetValue(pid, out GhostIconGroupVisibility visibility))
                    visibility = GhostIconGroupVisibility.Shown;
                GhostIconMode mode = PlaceOneGuarded(v, pid, frame, ut, loopUnits, flight, visibility);
                switch (mode)
                {
                    case GhostIconMode.Conic: conic++; break;
                    case GhostIconMode.Placed: placed++; break;
                    case GhostIconMode.Fallback: fallback++; break;
                    default: hidden++; break;
                }
                if (mode == GhostIconMode.Hidden && GhostIconCarrier.IsListHidden(visibility))
                {
                    listHiddenThisFrame.Add(pid);
                    if (visibility == GhostIconGroupVisibility.LoopHidden)
                        loopHidden++;
                    else
                        carrierHidden++;
                }
            }
            ForgetVanished();
            ApplyListHiddenChanges(scene);

            ParsekLog.VerboseRateLimitedComposed(Tag, SummaryKey,
                new PassSummary
                {
                    Scene = scene, Ghosts = pidBuffer.Count, ConicCount = conic, PlacedCount = placed,
                    FallbackCount = fallback, HiddenCount = hidden, Skipped = skipped,
                    LoopHiddenCount = loopHidden, CarrierHiddenCount = carrierHidden, Contested = contested,
                },
                SummaryFormatter, 5.0);
        }

        private struct PassSummary
        {
            public GameScenes Scene;
            public int Ghosts, ConicCount, PlacedCount, FallbackCount, HiddenCount, Skipped;
            public int LoopHiddenCount, CarrierHiddenCount, Contested;
        }

        private static readonly string SummaryKey = ParsekLog.ComposeKey(Tag, "pass-summary");

        private static readonly Func<PassSummary, string> SummaryFormatter = p => string.Format(ic,
            "Icon placement pass: scene={0} ghosts={1} conic={2} placed={3} fallback={4} hidden={5} skipped={6} loopHidden={7} carrierHidden={8} contestedGroups={9}",
            p.Scene, p.Ghosts, p.ConicCount, p.PlacedCount, p.FallbackCount, p.HiddenCount, p.Skipped,
            p.LoopHiddenCount, p.CarrierHiddenCount, p.Contested);

        /// <summary>
        /// Map icons step 10: the icon-carrier decision for every ghost the pass sees this frame
        /// (<see cref="GhostIconCarrier.Decide"/>), into <see cref="visibilityByPid"/>. A carrier
        /// change is logged once per group. Returns the number of groups with more than one member
        /// in window (each of which still shows one icon).
        /// </summary>
        private int DecideCarriers(double ut, GhostPlaybackLogic.LoopUnitSet loopUnits)
        {
            carrierMembers.Clear();
            groupByPid.Clear();
            bool anyGroup = false, anyOutOfWindow = false;
            for (int i = 0; i < pidBuffer.Count; i++)
            {
                if (vesselBuffer[i] == null)
                    continue;
                if (!GhostMapPresence.TryDescribeIconCarrierMember(
                        pidBuffer[i], ut, loopUnits, out GhostIconCarrier.Member member))
                    continue;
                carrierMembers.Add(member);
                if (!member.InWindow)
                    anyOutOfWindow = true;
                if (!member.GroupKey.IsNone)
                {
                    anyGroup = true;
                    groupByPid[member.Pid] = member.GroupKey;
                }
            }

            int descentCarrier = -1, contested = 0;
            if (anyGroup || anyOutOfWindow)
            {
                descentCarrier = anyGroup ? GhostMapPresence.ResolveIconCarrierDescentIndex(ut, loopUnits) : -1;
                contested = GhostIconCarrier.Decide(
                    carrierMembers, descentCarrier, visibilityByPid, carrierByGroup, carrierTallyScratch);
            }
            else
            {
                // No group and every member in window: every ghost is Shown (the default a
                // missing entry reads), so the decision has nothing to say.
                visibilityByPid.Clear();
                carrierByGroup.Clear();
            }

            foreach (var kv in carrierByGroup)
            {
                if (lastCarrierByGroup.TryGetValue(kv.Key, out uint previous) && previous == kv.Value)
                    continue;
                ParsekLog.Verbose(Tag, string.Format(ic,
                    "Icon carrier: group={0} carrier=pid {1} #{2} previous={3} descentCarrier=#{4} ut={5:F1}",
                    kv.Key, kv.Value, GhostMapPresence.FindRecordingIndexByVesselPid(kv.Value),
                    lastCarrierByGroup.ContainsKey(kv.Key) ? previous.ToString(ic) : "-",
                    descentCarrier, ut));
                lastCarrierByGroup[kv.Key] = kv.Value;
            }
            if (lastCarrierByGroup.Count > carrierByGroup.Count)
            {
                goneGroupsScratch.Clear();
                foreach (var kv in lastCarrierByGroup)
                {
                    if (!carrierByGroup.ContainsKey(kv.Key))
                        goneGroupsScratch.Add(kv.Key);
                }
                for (int i = 0; i < goneGroupsScratch.Count; i++)
                {
                    ParsekLog.Verbose(Tag, string.Format(ic,
                        "Icon carrier: group={0} has no member in window ut={1:F1}", goneGroupsScratch[i], ut));
                    lastCarrierByGroup.Remove(goneGroupsScratch[i]);
                }
                goneGroupsScratch.Clear();
            }
            return contested;
        }

        /// <summary>
        /// Map icons step 10: acts on the change of the list-hidden set since the last frame. A
        /// ghost entering it hands the navigation target and the map camera off
        /// (<see cref="GhostMapPresence.HandOffFocusFromListHiddenGhost"/>: to its group's carrier,
        /// else cleared); any change rebuilds the Tracking Station list and recounts the map filter
        /// buttons, whose patches drop the list-hidden ghosts.
        /// </summary>
        private void ApplyListHiddenChanges(GameScenes scene)
        {
            int entered = 0, left = 0;
            foreach (uint pid in listHiddenThisFrame)
            {
                if (listHiddenLastFrame.Contains(pid))
                    continue;
                entered++;
                HandOffFromHidden(pid);
            }
            foreach (uint pid in listHiddenLastFrame)
            {
                if (!listHiddenThisFrame.Contains(pid))
                    left++;
            }
            HashSet<uint> swap = listHiddenLastFrame;
            listHiddenLastFrame = listHiddenThisFrame;
            listHiddenThisFrame = swap;
            if (entered == 0 && left == 0)
                return;

            ParsekLog.Verbose(Tag, string.Format(ic,
                "List-hidden ghosts changed: scene={0} entered={1} left={2} now={3}",
                scene, entered, left, listHiddenLastFrame.Count));
            RefreshStockLists(scene == GameScenes.TRACKSTATION);
        }

        private void HandOffFromHidden(uint pid)
        {
            int idx = pidBuffer.IndexOf(pid);
            Vessel hidden = idx >= 0 ? vesselBuffer[idx] : null;
            if (hidden == null)
                return;
            Vessel carrier = null;
            if (groupByPid.TryGetValue(pid, out GhostIconCarrier.GroupKey group)
                && carrierByGroup.TryGetValue(group, out uint carrierPid)
                && carrierPid != pid)
            {
                int carrierIdx = pidBuffer.IndexOf(carrierPid);
                carrier = carrierIdx >= 0 ? vesselBuffer[carrierIdx] : null;
            }
            GhostMapPresence.HandOffFocusFromListHiddenGhost(hidden, carrier,
                visibilityByPid.TryGetValue(pid, out GhostIconGroupVisibility v)
                    && v == GhostIconGroupVisibility.CarrierHidden
                    ? "icon-carrier-hidden"
                    : "icon-loop-hidden");
        }

        // Rebuilds the Tracking Station list (its ConstructUIList Prefix drops the list-hidden
        // ghosts) and recounts the map filter buttons (the CountVessels Postfix does the same).
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RefreshStockLists(bool trackingStation)
        {
            if (trackingStation)
                GhostMapPresence.TryRefreshLiveTrackingStationVesselList("icon-list-hidden-changed");
            MapViewFiltering filtering = MapViewFiltering.Instance;
            if (filtering == null)
                return;
            try
            {
                HarmonyLib.AccessTools.Method(typeof(MapViewFiltering), "RefreshCounts")?.Invoke(filtering, null);
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited(Tag, "filter-refresh-error",
                    "Map filter count refresh failed: " + ex.GetType().Name + ": " + ex.Message, 30.0);
            }
        }

        /// <summary>
        /// One ghost, its failure contained: a ghost whose placement throws gets no record this frame
        /// (the line Postfix and the marker then decide as before the pass existed) and its held
        /// conic back, so one bad ghost never stalls the others or keeps a carrier orbit.
        /// </summary>
        private GhostIconMode PlaceOneGuarded(
            Vessel v, uint pid, int frame, double ut, GhostPlaybackLogic.LoopUnitSet loopUnits, bool flight,
            GhostIconGroupVisibility visibility)
        {
            try
            {
                if (visibility != GhostIconGroupVisibility.Shown)
                    return PlaceHidden(v, v.orbitRenderer, pid, frame, ut, visibility);
                return PlaceOne(v, v.orbitRenderer, pid, frame, ut, loopUnits, flight);
            }
            catch (Exception ex)
            {
                GhostIconPlacement.Forget(pid);
                try
                {
                    GhostIconPlacedWriter.ReleaseIfHeld(v, pid);
                }
                catch (Exception)
                {
                    GhostIconPlacedWriter.Forget(pid);
                }
                ParsekLog.WarnRateLimited(Tag, "place-error",
                    "Icon placement failed for pid=" + pid.ToString(ic) + ": "
                        + ParsekLog.DescribeException(ex),
                    30.0);
                return GhostIconMode.Hidden;
            }
        }

        /// <summary>
        /// In-game test seam: runs the pass for one flight ghost now, inside the caller's frame, so
        /// a test can stage a conic -> line -> conic handoff with no physics step between its steps.
        /// Returns false when the pass addon or the ghost's renderer is missing.
        /// </summary>
        internal static bool TryPlaceOneForTesting(Vessel v, double ut, out GhostIconMode mode)
        {
            mode = GhostIconMode.Hidden;
            if (instance == null || v == null || v.orbitRenderer == null)
                return false;
            mode = instance.PlaceOne(v, v.orbitRenderer, v.persistentId, Time.frameCount, ut,
                ResolveLoopUnitsFlight(), flight: true);
            return true;
        }

        /// <summary>
        /// PURE: the record of a ghost kept Hidden on purpose (map icons step 10): mode Hidden,
        /// no pose, the branch naming the reason (<c>loop-hidden</c> or <c>carrier-hidden</c>), the
        /// pose kind "before start" for a member outside its loop window.
        /// </summary>
        internal static GhostIconPlacement BuildHiddenRecord(
            uint pid, int frame, double ut, GhostIconGroupVisibility visibility)
        {
            return new GhostIconPlacement
            {
                Pid = pid,
                Frame = frame,
                Mode = GhostIconMode.Hidden,
                Shown = false,
                Branch = visibility == GhostIconGroupVisibility.CarrierHidden
                    ? HiddenBranchCarrier
                    : HiddenBranchLoop,
                LineRule = GhostStockLineRule.NotAsked,
                PoseKind = visibility == GhostIconGroupVisibility.LoopHidden
                    ? GhostIconPoseKind.BeforeStart
                    : GhostIconPoseKind.None,
                HasPose = false,
                Body = null,
                BodyRelative = Vector3d.zero,
                Altitude = double.NaN,
                UT = ut,
                SampleUT = double.NaN,
                Visibility = visibility,
            };
        }

        internal const string HiddenBranchLoop = "loop-hidden";
        internal const string HiddenBranchCarrier = "carrier-hidden";

        /// <summary>
        /// A ghost kept Hidden on purpose this frame (map icons step 10): it stays a map vessel
        /// (no teardown, no rebuild next cycle) with its line and icon off and no plain marker. The
        /// line classifier does not run: when the ghost is shown again its previous mode is not
        /// Conic, so <see cref="PlaceOne"/> marks it suppressed and the reveal drives it on its
        /// conic before stock shows it.
        /// </summary>
        private GhostIconMode PlaceHidden(
            Vessel v, OrbitRendererBase renderer, uint pid, int frame, double ut, GhostIconGroupVisibility visibility)
        {
            bool hadPrevious = GhostIconPlacement.TryGetLatest(pid, out GhostIconPlacement previous);
            GhostIconPlacedWriter.ReleaseIfHeld(v, pid);
            GhostIconPlacement record = BuildHiddenRecord(pid, frame, ut, visibility);
            ApplyToRenderer(renderer, pid, GhostIconMode.Hidden, OrbitRendererBase.DrawIcons.NONE);
            GhostIconPlacement.Record(record);
            if (!hadPrevious || GhostIconPlacement.IsLoggedChange(previous, record))
                LogModeChange(record, hadPrevious, previous.Mode);
            return GhostIconMode.Hidden;
        }

        private GhostIconMode PlaceOne(
            Vessel v, OrbitRendererBase renderer, uint pid, int frame, double ut,
            GhostPlaybackLogic.LoopUnitSet loopUnits, bool flight)
        {
            // A ghost that was not on its conic last frame has not been placed on it since: mark it
            // hidden so a conic branch's reveal drives it before showing it. A Placed ghost gets its
            // conic back first: the classifier and the reveal read the conic, not the carrier orbit
            // the Placed writer reseeded.
            bool hadPrevious = GhostIconPlacement.TryGetLatest(pid, out GhostIconPlacement previous);
            if (hadPrevious && previous.Mode != GhostIconMode.Conic)
            {
                GhostMapPresence.ghostsWithSuppressedIcon.Add(pid);
                if (previous.Mode == GhostIconMode.Placed)
                    GhostIconPlacedWriter.RestoreHeldConic(v, pid);
            }

            GhostOrbitLinePatch.LineBranchDecision d;
            GhostIconPlacedWriter.BeginClassify(pid);
            try
            {
                d = GhostOrbitLinePatch.ClassifyForPass(renderer, pid, ut, frame);
            }
            finally
            {
                GhostIconPlacedWriter.EndClassify();
            }

            bool conicShown = d.Icons != OrbitRendererBase.DrawIcons.NONE;
            GhostStockLineRule stockRule = ResolveLineRule(renderer, pid, d.LineActive, frame, ut);
            GhostStockLineRule lineRule = HoldShortPiece(stockRule,
                conicShown && d.HasBounds, d.EndUT, hadPrevious, previous, frame, ut);
            // Parsek's line takes the arc only where the forward pass queued it (a stay orbit counts
            // the stock line as drawn and queues none): anywhere else the stock line is the only one.
            if (lineRule == GhostStockLineRule.HeldShortPiece
                && !Parsek.Display.GhostTrajectoryPolylineRenderer.IsCurrentArcQueuedOnFrame(pid, frame))
                lineRule = stockRule;
            bool conicBranch = GhostIconPlacement.IsConicAfterLineRule(d.LineActive, lineRule);
            PoseResolution pose = default(PoseResolution);
            if (GhostIconPlacement.NeedsPose(conicBranch, conicShown, d.Terminal))
                pose = ResolvePose(v, pid, frame, ut, loopUnits, flight);
            if (GhostIconPlacement.ShouldPlaceAtFinalPose(
                    pose.Kind, GhostMapPresence.IsPlacedFinalPoseHoldPid(pid)))
                pose = ResolveFinalPose(pid, pose, flight);

            GhostIconMode intended = GhostIconPlacement.ResolveMode(
                conicBranch, conicShown, d.Terminal, pose.Kind, writerAccepted: true);
            bool accepted = intended == GhostIconMode.Placed
                && GhostIconPlacedWriter.TryWrite(v, pid, pose.Body, pose.BodyRelative, ut,
                    pose.RecordingId, pose.SampleUT);
            GhostIconPlacement record = BuildRecord(
                pid, frame, ut, d.Reason, d.LineActive, conicShown, d.Terminal, pose, accepted, lineRule);
            if (record.Mode != GhostIconMode.Placed)
                GhostIconPlacedWriter.ReleaseIfHeld(v, pid);
            else if (GhostIconPlacement.IsOnHeldConic(record.Mode, lineRule)
                && GhostIconPlacedWriter.TryGetHeldConic(pid, out GhostIconPlacedWriter.Elements held))
                record = record.WithPathConic(held.Body, held.SemiMajorAxis, held.Eccentricity);
            if (record.Mode == GhostIconMode.Conic && d.RevealPending)
                RevealOnConic(renderer, pid, d.Reason, ut);

            ApplyToRenderer(renderer, pid, record.Mode, d.Icons);
            GhostIconPlacement.Record(record);
            if (!hadPrevious || GhostIconPlacement.IsLoggedChange(previous, record))
                LogModeChange(record, hadPrevious, previous.Mode);
            return record.Mode;
        }

        /// <summary>
        /// The stock line rule (map icons plan step 7) for a ghost whose line branch draws the
        /// conic: the low point of the conic the line would draw against its body's radius, and,
        /// only when it is under the ground, whether the arc clip will run when stock draws this
        /// frame (<see cref="GhostOrbitArcPatch.PredictClipThisFrame"/>, in the draw mode the
        /// renderer will have once a Conic frame restores it). A conic above the ground costs one
        /// multiply. A Placed carrier orbit (map icons step 8) is never the path: its rule is Carrier.
        /// </summary>
        private GhostStockLineRule ResolveLineRule(
            OrbitRendererBase renderer, uint pid, bool conicBranch, int frame, double ut)
        {
            if (!conicBranch)
                return GhostStockLineRule.NotAsked;
            if (GhostMapPresence.IsPlacedCarrierGhostPid(pid))
                return GhostIconPlacement.ResolveLineRule(true, false, false, carrierOrbit: true);
            Orbit orbit = renderer.driver?.orbit;
            CelestialBody body = orbit?.referenceBody;
            bool above = orbit != null && body != null
                && GhostIconPlacement.IsLowPointAboveSurface(orbit.semiMajorAxis, orbit.eccentricity, body.Radius);
            bool clip = !above && orbit != null
                && GhostOrbitArcPatch.PredictClipThisFrame(pid, orbit, ut, frame, DrawModeAtStock(renderer, pid),
                    sampleBufferLength: renderer.OrbitPoints?.Length ?? 0);
            return GhostIconPlacement.ResolveLineRule(true, above, clip, carrierOrbit: false,
                lineFadedOut: clip && StockLineOpacity.TryPredictAtDraw(renderer, orbit, out float opacity) && opacity <= 0f);
        }

        /// <summary>
        /// PURE: the stock line rule once a short piece is held
        /// (<see cref="GhostIconPlacement.IsConicTooShortToLight"/>). Only a line that would show,
        /// with its icon on the conic and known bounds, is held; every other answer stands.
        /// </summary>
        internal static GhostStockLineRule HoldShortPiece(
            GhostStockLineRule rule, bool boundedConicWithIcon, double conicEndUT,
            bool hadPrevious, GhostIconPlacement previous, int frame, double ut)
        {
            if (!hadPrevious || !boundedConicWithIcon
                || (rule != GhostStockLineRule.AboveSurface && rule != GhostStockLineRule.Clipped))
                return rule;
            return GhostIconPlacement.IsConicTooShortToLight(
                    GhostIconPlacement.IsStockLineShownByPlacement(true, previous.Mode, previous.LineRule),
                    previous.LineRule == GhostStockLineRule.HeldShortPiece,
                    previous.Frame, previous.UT, frame, ut, conicEndUT)
                ? GhostStockLineRule.HeldShortPiece
                : rule;
        }

        // The draw mode stock will read on a Conic frame: the renderer's own, or, when a frame off
        // the conic turned it OFF, the one ApplyToRenderer restores.
        private OrbitRendererBase.DrawMode DrawModeAtStock(OrbitRendererBase renderer, uint pid)
        {
            if (renderer.drawMode != OrbitRendererBase.DrawMode.OFF)
                return renderer.drawMode;
            return savedDrawModes.TryGetValue(pid, out OrbitRendererBase.DrawMode saved)
                ? saved
                : OrbitRendererBase.DrawMode.REDRAW_AND_RECALCULATE;
        }

        // The drive of a ghost back on its conic, as the classifier's own reveal runs it: the drive
        // Prefix must propagate the conic, not re-apply the last Placed pose.
        private static void RevealOnConic(OrbitRendererBase renderer, uint pid, string branch, double ut)
        {
            GhostIconPlacedWriter.BeginClassify(pid);
            try
            {
                GhostOrbitLinePatch.DriveRevealForPass(renderer, pid, branch, ut);
            }
            finally
            {
                GhostIconPlacedWriter.EndClassify();
            }
        }

        /// <summary>
        /// Writes the mode to the stock renderer before it draws: the line off (drawMode OFF and the
        /// line flag) on every frame that is not Conic, the icon OBJ on a Placed frame, none on a
        /// Fallback or Hidden one, the branch's icon on a Conic one; and the suppressed-icon set
        /// (read by the probes and the watch camera) follows whether the stock icon is shown.
        /// </summary>
        private void ApplyToRenderer(
            OrbitRendererBase renderer, uint pid, GhostIconMode mode, OrbitRendererBase.DrawIcons conicIcons)
        {
            if (MapPictureHold.LinesHidden)
            {
                // The mod that hides the lines has set the draw mode and puts it back itself.
                if (renderer.OrbitLine != null)
                    renderer.OrbitLine.active = false;
                renderer.drawIcons = OrbitRendererBase.DrawIcons.NONE;
                return;
            }
            if (mode == GhostIconMode.Conic)
            {
                if (renderer.drawMode == OrbitRendererBase.DrawMode.OFF)
                {
                    renderer.drawMode = savedDrawModes.TryGetValue(pid, out OrbitRendererBase.DrawMode saved)
                        ? saved
                        : OrbitRendererBase.DrawMode.REDRAW_AND_RECALCULATE;
                }
                savedDrawModes.Remove(pid);
                renderer.drawIcons = conicIcons;
                return;
            }
            if (renderer.drawMode != OrbitRendererBase.DrawMode.OFF)
            {
                savedDrawModes[pid] = renderer.drawMode;
                renderer.drawMode = OrbitRendererBase.DrawMode.OFF;
            }
            if (renderer.OrbitLine != null)
                renderer.OrbitLine.active = false;
            if (mode == GhostIconMode.Placed)
            {
                renderer.drawIcons = OrbitRendererBase.DrawIcons.OBJ;
                GhostMapPresence.ghostsWithSuppressedIcon.Remove(pid);
            }
            else
            {
                renderer.drawIcons = OrbitRendererBase.DrawIcons.NONE;
                GhostMapPresence.ghostsWithSuppressedIcon.Add(pid);
            }
        }

        /// <summary>
        /// PURE apart from the provider call: the pose a foreign lane gives for its ghost, as the
        /// resolution an own recording would give. False for an own ghost and for a foreign one
        /// nobody answers for; both then take the committed-recording path. A recorded or tail pose
        /// with no body or a position that is not finite, and any kind outside the contract, is a
        /// refusal, so the writer never sees it.
        /// </summary>
        internal static bool TryResolveForeignPose(uint pid, double ut, out PoseResolution pose)
        {
            pose = default(PoseResolution);
            if (!GhostMapVessels.TryGetForeignPose(pid, ut, out ForeignGhostPose answer))
                return false;
            pose.Kind = GhostIconPoseKind.Refused;
            switch (answer.Kind)
            {
                case GhostIconPoseKind.BeforeStart:
                case GhostIconPoseKind.PastEnd:
                    pose.Kind = answer.Kind;
                    return true;
                case GhostIconPoseKind.Recorded:
                case GhostIconPoseKind.Tail:
                    double radius = answer.BodyRelative.magnitude;
                    if (ReferenceEquals(answer.Body, null) || double.IsNaN(radius) || double.IsInfinity(radius))
                        return true;
                    pose.Kind = answer.Kind;
                    pose.Source = answer.Kind == GhostIconPoseKind.Tail
                        ? GhostMapPlacementResolver.PlacementSource.OrbitTail
                        : GhostMapPlacementResolver.PlacementSource.Samples;
                    pose.Body = answer.Body;
                    pose.BodyRelative = answer.BodyRelative;
                    pose.SampleUT = answer.SampleUT;
                    return true;
                default:
                    return true;
            }
        }

        internal PoseResolution ResolvePose(
            Vessel v, uint pid, int frame, double ut, GhostPlaybackLogic.LoopUnitSet loopUnits, bool flight)
        {
            if (TryResolveForeignPose(pid, ut, out PoseResolution foreign))
                return foreign;
            var pose = new PoseResolution { Kind = GhostIconPoseKind.Refused };
            // An overlap instance replays its own cycle, which the per-recording sample clock below
            // does not know: it keeps the classifier's own decision (Conic, or Fallback with its
            // per-instance marker), as before the pass. Step 10 of the plan gives overlap groups
            // their icon carrier.
            if (GhostMapPresence.IsOverlapInstanceVesselPid(pid))
                return pose;
            if (GhostMapPresence.TryGetHeldShipPlace(pid, out GhostMapPresence.HeldShipPlace held))
                return ResolveHeldShipPose(held, ut);
            if (!GhostMapPresence.TryGetCommittedTrajectoryForPid(pid, out IPlaybackTrajectory trajectory, out int idx))
                return pose;
            Recording rec = trajectory as Recording;
            if (rec == null)
                return pose;
            GhostMapPlacementResolver resolver = flight ? flightResolver : trackingResolver;

            // The published polyline head while Parsek's line owns the phase: the icon sits where
            // the line is drawn to.
            if (GhostMapPresence.IsPolylineOwningGhostPhase(pid))
            {
                string headId = GhostMapPresence.FindRecordingIdByVesselPid(pid) ?? rec.RecordingId;
                Parsek.Display.PolylineHeadRead read = Parsek.Display.GhostTrajectoryPolylineRenderer
                    .TryGetPublishedHead(headId, frame, out Parsek.Display.PolylineHeadPoint head);
                if (resolver.TryResolvePolylineHead(rec, idx, frame, read, head,
                        out GhostMapPlacementResolver.GhostMapPlacement headPlacement))
                {
                    pose.Kind = GhostIconPoseKind.Recorded;
                    pose.Source = headPlacement.Source;
                    pose.Body = headPlacement.Body;
                    pose.BodyRelative = headPlacement.BodyRelative;
                    pose.SampleUT = head.HeadUT;
                    pose.RecordingId = rec.RecordingId;
                    return pose;
                }
            }

            double sampleUT = GhostPlaybackLogic.ResolveTrackingStationSampleUT(
                idx, rec.StartUT, rec.EndUT, ut, loopUnits, out bool loopHidden);
            if (loopHidden)
            {
                pose.Kind = GhostIconPoseKind.BeforeStart;
                return pose;
            }
            double shift = GhostPlaybackLogic.ComputeUnitMemberBodyFixedShiftSeconds(
                idx, ut, sampleUT, loopUnits);
            LoopTurnBack turnBack = GhostMapPresence.ResolveCommittedSampleLoopTurnBack(
                idx, ut, sampleUT, loopUnits, loopTurnBackCache);
            if (!cachedIndices.TryGetValue(idx, out int cachedIndex))
                cachedIndex = -1;
            pose = ResolveRecordedPose(resolver, GhostPlaybackLogic.DrawnRecording(loopUnits, idx, rec, ut, headUT: sampleUT), idx, sampleUT, shift, ref cachedIndex, turnBack,
                GhostMapPresence.AimedOrbitAt(idx, rec, sampleUT, ut, loopUnits));
            cachedIndices[idx] = cachedIndex;
            if (pose.Kind != GhostIconPoseKind.Recorded && pose.Kind != GhostIconPoseKind.Tail)
                return pose;

            // The flight ghost model, positioned this frame and visible, is where the ghost is
            // drawn in 3D; the polyline phase keeps it out (its transform is stale between reseeds).
            if (flight)
            {
                bool polylinePhase = GhostMapPresence.IsPolylineRecentlyOwningGhostPhase(
                    pid, GhostOrbitLinePatch.PolylineReleaseGraceSeconds);
                pose = ApplyFlightMeshPose(pose, resolver, idx, !polylinePhase, frame);
            }
            return pose;
        }

        /// <summary>
        /// A ship held back for a later flight stands where the rewind save's copy of it stands
        /// (<see cref="GhostMapPresence.HeldShipPlace"/>), turning with its body: no recording places it.
        /// </summary>
        private static PoseResolution ResolveHeldShipPose(GhostMapPresence.HeldShipPlace held, double ut)
        {
            return new PoseResolution
            {
                Kind = GhostIconPoseKind.Recorded,
                Source = GhostMapPlacementResolver.PlacementSource.Samples,
                Body = held.Body,
                BodyRelative = held.Body.GetWorldSurfacePosition(held.Lat, held.Lon, held.Alt) - held.Body.position,
                SampleUT = ut,
            };
        }

        /// <summary>
        /// The flight model rule over a recorded pose: the ghost model's position replaces the
        /// recorded one only when the engine placed the model on <paramref name="frame"/>
        /// (<see cref="GhostMapPlacementResolver.TryResolveMeshPose"/>); a stale or hidden model,
        /// or the polyline phase, keeps the recorded pose. Headless with a resolver built on a probe.
        /// </summary>
        internal static PoseResolution ApplyFlightMeshPose(
            PoseResolution pose, GhostMapPlacementResolver resolver, int recordingIndex,
            bool meshPoseAllowed, int frame)
        {
            if (pose.Kind != GhostIconPoseKind.Recorded && pose.Kind != GhostIconPoseKind.Tail)
                return pose;
            if (ReferenceEquals(pose.Body, null)
                || !resolver.TryResolveMeshPose(recordingIndex, meshPoseAllowed, frame, out Vector3d meshPos))
                return pose;
            pose.Source = GhostMapPlacementResolver.PlacementSource.MeshPose;
            pose.BodyRelative = meshPos - pose.Body.position;
            return pose;
        }

        /// <summary>
        /// The final recorded pose of a ghost past its end (map icons step 9): its recording's pose
        /// at its end, else at its last sample (<see cref="GhostIconPlacement.ResolveFinalPoseUTs"/>).
        /// Read for a ghost held for a pending real spawn and for a terminal-branch ghost whose
        /// conic line is held under the ground, so neither has a frame with no icon. Returns
        /// <paramref name="pastEnd"/> unchanged when neither instant places it.
        /// </summary>
        private PoseResolution ResolveFinalPose(uint pid, PoseResolution pastEnd, bool flight)
        {
            if (!GhostMapPresence.TryGetCommittedTrajectoryForPid(pid, out IPlaybackTrajectory trajectory, out int idx))
                return pastEnd;
            Recording rec = trajectory as Recording;
            if (rec == null || rec.Points == null || rec.Points.Count == 0)
                return pastEnd;
            GhostMapPlacementResolver resolver = flight ? flightResolver : trackingResolver;
            double[] instants = GhostIconPlacement.ResolveFinalPoseUTs(rec.EndUT, rec.Points[rec.Points.Count - 1].ut);
            for (int i = 0; i < instants.Length; i++)
            {
                int cachedIndex = -1;
                PoseResolution final = ResolveRecordedPose(resolver, rec, idx, instants[i], 0.0, ref cachedIndex);
                if (final.Kind == GhostIconPoseKind.Recorded || final.Kind == GhostIconPoseKind.Tail)
                {
                    final.Kind = GhostIconPoseKind.Recorded;
                    return final;
                }
            }
            return pastEnd;
        }

        /// <summary>
        /// The pose the recording itself gives at <paramref name="sampleUT"/>: the shared resolver's
        /// answer (samples, docking frames, the orbit tail and its slide) as a pose kind, body and
        /// body-relative position. Headless with a resolver built on a body lookup.
        /// </summary>
        internal static PoseResolution ResolveRecordedPose(
            GhostMapPlacementResolver resolver, Recording rec, int recordingIndex,
            double sampleUT, double bodyFixedShiftSeconds, ref int cachedIndex,
            LoopTurnBack turnBack = default(LoopTurnBack), OrbitSegment? aimedOrbit = null)
        {
            bool placed = resolver.TryResolve(rec, recordingIndex, sampleUT, bodyFixedShiftSeconds,
                ref cachedIndex, out GhostMapPlacementResolver.GhostMapPlacement placement, turnBack, aimedOrbit);
            var pose = new PoseResolution
            {
                Kind = ClassifyResolverAnswer(placed, placement.Source, placement.Refusal, sampleUT, rec.StartUT),
            };
            if (!placed)
                return pose;
            pose.Source = placement.Source;
            pose.Body = placement.Body;
            pose.BodyRelative = placement.WorldPos - placement.Body.position;
            pose.SampleUT = sampleUT;
            pose.RecordingId = rec.RecordingId;
            return pose;
        }

        private static GhostPlaybackLogic.LoopUnitSet ResolveLoopUnitsFlight()
        {
            return ParsekFlight.Instance?.Engine?.CurrentLoopUnits ?? GhostPlaybackLogic.LoopUnitSet.Empty;
        }

        private GhostPlaybackLogic.LoopUnitSet ResolveLoopUnits(bool flight)
        {
            if (flight)
                return ResolveLoopUnitsFlight();
            if (cachedTrackingStation == null)
                cachedTrackingStation = FindObjectOfType<ParsekTrackingStation>();
            return cachedTrackingStation != null
                ? cachedTrackingStation.CurrentCachedLoopUnits
                : GhostPlaybackLogic.LoopUnitSet.Empty;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool TryReadFlightGhostMesh(int recordingIndex, out Vector3d worldPos, out int positionedFrame)
        {
            worldPos = Vector3d.zero;
            positionedFrame = -1;
            ParsekFlight flight = ParsekFlight.Instance;
            if (flight == null || flight.Engine == null
                || !flight.Engine.ghostStates.TryGetValue(recordingIndex, out GhostPlaybackState state)
                || state == null || state.ghost == null || !state.ghost.activeSelf)
                return false;
            Vector3 position = state.ghost.transform.position;
            if (position.sqrMagnitude <= 1f)
                return false;
            worldPos = position;
            positionedFrame = state.positionedFrame;
            return true;
        }

        private void ForgetVanished()
        {
            foreach (uint pid in seenLastFrame)
            {
                if (seenThisFrame.Contains(pid))
                    continue;
                GhostIconPlacement.Forget(pid);
                GhostIconPlacedWriter.Forget(pid);
                savedDrawModes.Remove(pid);
            }
            HashSet<uint> swap = seenLastFrame;
            seenLastFrame = seenThisFrame;
            seenThisFrame = swap;
        }

        private void ResetSceneState(GameScenes from, GameScenes to)
        {
            GhostIconPlacement.Clear();
            GhostIconPlacedWriter.Clear();
            GhostOrbitLinePatch.ClearPassDecisions();
            GhostOrbitArcPatch.ClearClipStamps();
            savedDrawModes.Clear();
            cachedIndices.Clear();
            seenThisFrame.Clear();
            seenLastFrame.Clear();
            listHiddenThisFrame.Clear();
            listHiddenLastFrame.Clear();
            lastCarrierByGroup.Clear();
            visibilityByPid.Clear();
            carrierByGroup.Clear();
            carrierTallyScratch.Clear();
            groupByPid.Clear();
            cachedTrackingStation = null;
            ParsekLog.Verbose(Tag, string.Format(ic,
                "Icon placement state cleared on scene change {0} -> {1}", from, to));
        }

        // Logged on a change of mode, branch or pose kind only (the caller tests that against the
        // ghost's previous record), so a steady ghost builds no string.
        private static void LogModeChange(GhostIconPlacement record, bool hadPrevious, GhostIconMode previous)
        {
            if (!ParsekLog.IsVerboseEnabled)
                return;
            ParsekLog.Verbose(Tag, string.Format(ic,
                "Icon placement: pid={0} mode={1} branch={2} pose={3} shown={4} body={5} alt={6:F0} ut={7:F1} previous={8} lineRule={9} visibility={10} source={11}",
                record.Pid, record.Mode, record.Branch ?? "-", record.PoseKind, record.Shown,
                record.HasPose && record.Body != null ? record.Body.name : "-",
                record.Altitude, record.UT, hadPrevious ? previous.ToString() : "-",
                GhostIconPlacement.LineRuleToken(record.LineRule), record.Visibility,
                record.Source ?? "-"));
        }
    }
}
