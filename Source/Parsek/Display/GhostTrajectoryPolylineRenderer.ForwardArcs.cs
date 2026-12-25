using System;
using System.Collections.Generic;
using UnityEngine;
using Vectrosity;

namespace Parsek.Display
{
    // Forward legs and arcs: the arc cache key, the forward-leg gate, chain-run member collection, the descent-transfer data-end clamp and forward-arc segment selection.
    internal static partial class GhostTrajectoryPolylineRenderer
    {
        internal static string ForwardArcDictKey(string recordingId, bool boundaryOverlapSecondary)
            => (boundaryOverlapSecondary && !string.IsNullOrEmpty(recordingId))
                ? recordingId + ForwardSecondaryCacheSuffix
                : recordingId;

        /// <summary>The <c>forwardArcCache</c> key of a recording's stay ellipse
        /// (design-map-lines-by-section.md 3.5): its own namespace beside the run arcs.</summary>
        internal static string StayEllipseDictKey(string recordingId)
            => string.IsNullOrEmpty(recordingId) ? recordingId : recordingId + StayEllipseCacheSuffix;

        /// <summary>Pure inverse of <see cref="StayEllipseDictKey"/>: true when
        /// <paramref name="dictKey"/> is a stay ellipse key, with <paramref name="recordingId"/>
        /// the id it was built from; otherwise false and the key itself.</summary>
        internal static bool IsStayEllipseDictKey(string dictKey, out string recordingId)
        {
            recordingId = dictKey;
            if (string.IsNullOrEmpty(dictKey)
                || dictKey.Length <= StayEllipseCacheSuffix.Length
                || !dictKey.EndsWith(StayEllipseCacheSuffix, StringComparison.Ordinal))
                return false;
            recordingId = dictKey.Substring(0, dictKey.Length - StayEllipseCacheSuffix.Length);
            return true;
        }

        /// <summary>
        /// Forward-window overlap leg-gate (Step 3 B', forward-trajectory-render plan): should this
        /// non-orbital leg be drawn as part of the FORWARD chain ahead of the icon? True when the leg's
        /// recorded [<paramref name="legStartUT"/>, <paramref name="legEndUT"/>] span OVERLAPS the forward
        /// render window <c>(<paramref name="forwardWindowStartUT"/>, <paramref name="forwardStopUT"/>]</c>
        /// AND the leg is NOT the CURRENT leg (the one already drawn in full by the head-gated current-leg
        /// pass via <see cref="ShouldDrawLegAtHeadUT"/>). Excluding the current leg keeps the forward pass
        /// PURELY ADDITIVE: the current element renders exactly as today (and publishes ownership exactly as
        /// today), and the forward legs only extend the line ahead. An empty forward range
        /// (<c>forwardStopUT &lt;= forwardWindowStartUT</c>, e.g. the icon sits on a full-loop closed orbit)
        /// draws no forward leg. Pure so the contract is xUnit-testable without Unity.
        /// </summary>
        /// <param name="legStartUT">Leg's first recorded UT.</param>
        /// <param name="legEndUT">Leg's last recorded UT.</param>
        /// <param name="forwardWindowStartUT">The current element's startUT (window lower bound).</param>
        /// <param name="forwardStopUT">The forward stop UT (window upper bound, exclusive of the next-SOI /
        /// full-loop element).</param>
        /// <param name="headUT">The ghost's current playback UT, used to identify and EXCLUDE the current
        /// leg (drawn by the head-gated pass).</param>
        internal static bool ShouldDrawForwardLeg(
            double legStartUT, double legEndUT,
            double forwardWindowStartUT, double forwardStopUT, double headUT)
        {
            // Empty forward range -> nothing forward to draw.
            if (forwardStopUT <= forwardWindowStartUT) return false;
            // The current leg is already drawn in full by the head-gated pass; never double-draw it here.
            if (ShouldDrawLegAtHeadUT(legStartUT, legEndUT, headUT)) return false;
            // Overlap test against the half-open forward window (legStart < stop && legEnd > windowStart).
            return legStartUT < forwardStopUT && legEndUT > forwardWindowStartUT;
        }

        /// <summary>
        /// PURE draw stop (owner ruling 2026-12-01, option B): the forward pass draws the element the
        /// ghost is on plus the non-orbital stretch right after it (the climb to orbit, a burn, the
        /// descent to the ground), never a future orbit or transfer arc. Returns the start of the
        /// first ORBIT that begins after <paramref name="headUT"/>, or <paramref name="runStopUT"/>
        /// when that comes first or none exists. Two kinds of later segment are not a new orbit and
        /// never stop the line: a conic whose periapsis is below the surface (a suborbital coast or
        /// descent heading for the ground, recorded or predicted alike; not the recorded hyperbola the map
        /// draws as an orbit, <see cref="IsRecordedHyperbolaAboveSurface"/>), and a segment that is the
        /// same orbit as the one the head is on (a predicted continuation of the current coast,
        /// which coalescing keeps apart from the recorded fragment). Assumes a time-sorted list. A
        /// NaN head leaves the run stop unchanged.
        /// </summary>
        internal static double ResolveDrawStopUT(
            IReadOnlyList<OrbitSegment> segments, double headUT, double runStopUT,
            BodySurfaceProvider surface)
        {
            if (segments == null || double.IsNaN(headUT)) return runStopUT;
            bool haveCurrent = false;
            OrbitSegment current = default(OrbitSegment);
            for (int i = 0; i < segments.Count; i++)
            {
                OrbitSegment seg = segments[i];
                if (seg.endUT <= seg.startUT) continue;
                if (seg.startUT <= headUT)
                {
                    // Passed, or the one the ghost is on (kept to recognise its continuation).
                    if (headUT < seg.endUT)
                    {
                        current = seg;
                        haveCurrent = true;
                    }
                    continue;
                }
                if (seg.startUT >= runStopUT) break;
                // Heading for the ground; an approach or escape drawn as an orbit is a new orbit.
                if (IsOrbitSegmentBelowSurface(seg, surface) && !IsRecordedHyperbolaAboveSurface(seg, surface)) continue;
                if (haveCurrent && TrajectoryMath.AreOrbitSegmentsEquivalentForMapDisplay(current, seg))
                {
                    current = seg; // the same orbit continues
                    continue;
                }
                return seg.startUT;
            }
            return runStopUT;
        }

        /// <summary>What the forward pass draws this frame (design-map-lines-by-section.md 3.1,
        /// 3.2): whether it goes on at all, the window <c>[From, Stop]</c> its legs, arcs and seam
        /// bridges read, and the inputs of every leg clip of the run (<see cref="DecideRunLegClip"/>):
        /// the head's group (null on a fallback), whether an ellipse stands for the head's stay
        /// this frame, and the run's data end. One value per run per frame, so the head's leg
        /// and the legs ahead read the answer that decided the window.</summary>
        internal struct ForwardRunWindow
        {
            public bool Draw;
            public double From;
            public double Stop;
            public bool FromProfile;
            public MapLineGroup Group;
            public bool StayEllipse;
            public double RunDataEndUT;
        }

        /// <summary>
        /// PURE window decision of the forward pass (design-map-lines-by-section.md 3.1). A head
        /// before the run's data never draws. With no <paramref name="group"/> it is today's
        /// window exactly: no draw unless <paramref name="window"/> has a forward range, then from
        /// <see cref="ForwardRenderWindow.ResolveDrawFromUT"/> to <see cref="ResolveDrawStopUT"/>.
        /// With a group no other early return fires (<see cref="MapLineGroups.KeepsForwardRun"/>)
        /// and the window is <see cref="MapLineGroups.ResolveMapDrawWindow"/>'s: from the head to
        /// the group's drawing stop, clamped to <paramref name="runDataEndUT"/>. The C4 descent
        /// clamp is the caller's, applied after.
        ///
        /// The leg clip's inputs (3.2) ride on the answer: the group, the run data end, and
        /// <c>StayEllipse</c>, true when a full ellipse stands for the head's stay this frame:
        /// the head sits on a stored conic that spans a full period (today's
        /// <c>IconOnClosedOrbit</c>: stock's line over a period or more, or the forward pass's
        /// current arc of a ghost with no map vessel, sampled over the same span), or
        /// <paramref name="stockLineFullAtHead"/> (step 6: the arc Prefix draws the stock line
        /// that holds the head as its full ellipse, <see cref="DecideStockLineFullAtHead"/>).
        /// A run that does not draw carries no group, so its legs draw as today.
        /// </summary>
        internal static ForwardRunWindow DecideForwardRunWindow(
            ForwardRenderWindow.ForwardWindow window, MapLineGroup group,
            IReadOnlyList<OrbitSegment> windowSegs, double headUT, double runDataEndUT,
            BodySurfaceProvider surface, bool stockLineFullAtHead = false)
        {
            if (window.Reason == ForwardRenderWindow.ForwardStopReason.BeforeDataStart
                || !MapLineGroups.KeepsForwardRun(group, window.HasForwardRange))
                return new ForwardRunWindow
                {
                    Draw = false, From = double.NaN, Stop = double.NaN, RunDataEndUT = runDataEndUT,
                };
            double fallbackFrom = double.NaN;
            double fallbackStop = double.NaN;
            if (group == null)
            {
                fallbackFrom = ForwardRenderWindow.ResolveDrawFromUT(window.RunStartUT, headUT);
                fallbackStop = ResolveDrawStopUT(windowSegs, headUT, window.StopUT, surface);
            }
            MapDrawWindow w = MapLineGroups.ResolveMapDrawWindow(
                group, headUT, fallbackFrom, fallbackStop, runDataEndUT);
            return new ForwardRunWindow
            {
                Draw = true, From = w.From, Stop = w.Stop, FromProfile = w.FromProfile,
                Group = group, RunDataEndUT = runDataEndUT,
                StayEllipse = group != null
                    && (window.Reason == ForwardRenderWindow.ForwardStopReason.IconOnClosedOrbit
                        || stockLineFullAtHead),
            };
        }

        /// <summary>
        /// PURE: is the stock line that holds the head drawn as its full ellipse this frame
        /// (design-map-lines-by-section.md 3.3, step 6)? The one decision for the stay: the
        /// forward pass stores its answer (the vessel's pid) and the arc Prefix follows it, so the
        /// line and the head's leg never disagree. Read on the conic the proto line is built
        /// from: the map display's conic at the head in the member's own segments
        /// (<see cref="TrajectoryMath.TryGetOrbitWindowForMapDisplay"/>, the rule the visible
        /// bounds use, so a head in a brief gap between equivalent conics reads the conic before
        /// it), under the visible bounds (<paramref name="boundsFound"/>, read only, holding the
        /// head) and the vessel's fallback facts (<paramref name="facts"/>, the arc Prefix's).
        /// True when <see cref="MapLineGroups.ResolveGhostArcClip"/> with the head's group answers
        /// <see cref="MapArcClipMode.FullEllipse"/>: a bound, clear ellipse in an orbit group, or
        /// a line stored over a period or more. False with no group, a fallback fact, no bounds
        /// holding the head, no map display conic at the head, or no body facts for its body.
        /// When true, <paramref name="staySma"/> / <paramref name="stayEcc"/> are the shape of the
        /// conic it read, which the arc Prefix compares with the live orbit before it draws the
        /// stay whole (<see cref="MapLineGroups.IsSameConicShape"/>); NaN otherwise.
        /// </summary>
        internal static bool DecideStockLineFullAtHead(MapLineGroup group, List<OrbitSegment> memberSegs,
            double headUT, MapLineGroups.ArcPidFacts facts, bool boundsFound, double boundsStartUT,
            double boundsEndUT, Func<string, RecordingOptimizer.BodyFacts> bodyFacts,
            out double staySma, out double stayEcc, out OrbitSegment stayConic)
        {
            staySma = double.NaN;
            stayEcc = double.NaN;
            stayConic = default(OrbitSegment);
            if (group == null || memberSegs == null || bodyFacts == null) return false;
            if (MapLineGroups.ArcFallbackReason(facts, true, headUT, headUT) != null) return false;
            if (!boundsFound || !(headUT >= boundsStartUT && headUT < boundsEndUT)) return false;
            if (!TrajectoryMath.TryGetOrbitWindowForMapDisplay(memberSegs, headUT, out OrbitSegment s,
                    out _, out _, out _, out _, out _))
                return false;
            RecordingOptimizer.BodyFacts f = bodyFacts(s.bodyName);
            if (!f.Known) return false;
            bool hyperbolic = s.eccentricity > 1.0;
            double period = !hyperbolic && s.semiMajorAxis > 0 && f.GravParameter > 0
                ? 2.0 * Math.PI * Math.Sqrt(s.semiMajorAxis * s.semiMajorAxis * s.semiMajorAxis / f.GravParameter)
                : double.NaN;
            bool boundClear = MapLineGroups.IsStayConic(group, s.semiMajorAxis, s.eccentricity, f.Radius,
                f.AtmosphereDepth, f.SoiRadius);
            if (MapLineGroups.ResolveGhostArcClip(boundsStartUT, boundsEndUT, headUT, group, period,
                    hyperbolic, boundClear).Mode != MapArcClipMode.FullEllipse)
                return false;
            staySma = s.semiMajorAxis;
            stayEcc = s.eccentricity;
            stayConic = s;
            return true;
        }

        /// <summary>What the stay test read of the head member's map vessel this frame
        /// (design-map-lines-by-section.md 3.3, 3.5): one read, by the renderer's
        /// <c>StockLineFullAtHead</c>, for the stay test, the stored run answer and the stay
        /// ellipse decision (<see cref="DecideStayEllipse"/>).</summary>
        internal struct StayStockRead
        {
            /// <summary>The chain run member whose span holds the head; null when none does.</summary>
            public string MemberId;
            /// <summary>Its map vessel's pid; 0 when it has none.</summary>
            public uint Pid;
            /// <summary>No map vessel, and its ending can never have one (a crash, a landing):
            /// <see cref="ShouldForwardDrawCurrentArc"/>, the forward pass's current-arc test.</summary>
            public bool NoMapVesselEver;
            /// <summary>The map vessel has an arc fallback fact (an overlap instance, a loop
            /// shift): its line is today's.</summary>
            public bool FallbackFact;
            /// <summary>The map vessel's stock line shows at the head this frame
            /// (<see cref="DecideStockLineShowsAtHead"/>, the line Postfix's own predicates).</summary>
            public bool StockLineShows;
            /// <summary>The pid when the stay test counted its stock line as the full stay, else 0.</summary>
            public uint StockLinePid;
            /// <summary>The shape of the conic the stay test read; NaN without a stay.</summary>
            public double StaySma;
            public double StayEcc;
            /// <summary>The conic the stay test read (with <see cref="StockLinePid"/> set).</summary>
            public OrbitSegment StayConic;
            /// <summary>The map vessel's live orbit shape, the one its stock line draws; NaN
            /// unless <see cref="StockLinePid"/> is set and the orbit was read.</summary>
            public double LiveSma;
            public double LiveEcc;
        }

        /// <summary>What <c>GhostOrbitLinePatch.Postfix</c> reads of a map vessel to show or hide
        /// its stock line, read for the head (design-map-lines-by-section.md 3.5).</summary>
        internal struct StockLineShowFacts
        {
            /// <summary>The Director's TracedPath owns the vessel this frame
            /// (<c>ShadowRenderDriver.IsTracedPathOwnedThisFrame</c>).</summary>
            public bool TracedPathOwned;
            /// <summary>The vessel's recording draws its current non-orbital leg at the head this
            /// frame (<c>GhostMapPresence.IsPolylineOwningGhostPhase</c>).</summary>
            public bool HeadLegDraws;
            /// <summary>The map vessel's orbit is below its body's atmosphere top
            /// (<c>GhostMapPresence.IsOrbitLineBelowAtmosphere</c>, the Postfix's first hide).</summary>
            public bool BelowAtmosphere;
            /// <summary>The visible (applied) bounds, read only.</summary>
            public bool AppliedBoundsFound;
            public double AppliedStartUT;
            public double AppliedEndUT;
            /// <summary>The Director drives the vessel's StockConic this frame.</summary>
            public bool DirectorDriveActive;
            /// <summary>The body-frame bounds; read only when the line's first show test fails.</summary>
            public bool BodyFrameBoundsFound;
            public double BodyFrameStartUT;
            public double BodyFrameEndUT;
            /// <summary>A parking-conic line hold is stamped for the head.</summary>
            public bool ParkingHoldActive;
            /// <summary>The live orbit is finite and elliptical.</summary>
            public bool LiveOrbitFiniteElliptical;
            /// <summary>The Director tracks the vessel this frame (drive or TracedPath).</summary>
            public bool DirectorTracking;
        }

        /// <summary>
        /// PURE (3.5): does a map vessel's stock line show at <paramref name="ut"/> this frame?
        /// <c>GhostOrbitLinePatch.Postfix</c>'s branches in their order: hidden while the Director's
        /// TracedPath owns the vessel or its recording draws its current leg (every traced sample
        /// between two conics is a leg, so the line hides on a traced stretch whatever bounds the
        /// map display carries across it); hidden while the map vessel's orbit is below the
        /// atmosphere top (checked before the Director's show, as the Postfix does: a closed conic
        /// stored over a period counts as a full stay whatever its periapsis,
        /// <c>MapLineGroups.ResolveArcClip</c>, so without it an atmosphere-dipping stay read as
        /// stock's full line while the Postfix hid it); shown while the applied bounds hold the head and the
        /// Director drives the conic; else by the body-frame bounds: outside them hidden unless a
        /// parking-conic hold keeps a finite ellipse past their end, inside them hidden only while
        /// applied bounds miss the head (a stale segment awaiting its reseed), else shown; with no
        /// body-frame bounds hidden while the Director tracks the vessel, else shown. Not read: the
        /// post-release grace (a 1.5 s real-time hide after a leg lets go; with no body-frame
        /// bounds only).
        /// </summary>
        internal static bool DecideStockLineShowsAtHead(StockLineShowFacts f, double ut)
        {
            if (f.TracedPathOwned || f.HeadLegDraws || f.BelowAtmosphere) return false;
            bool appliedCover = f.AppliedBoundsFound && ut >= f.AppliedStartUT && ut <= f.AppliedEndUT;
            if (appliedCover && f.DirectorDriveActive) return true;
            if (f.BodyFrameBoundsFound)
            {
                bool pastEnd = ut > f.BodyFrameEndUT;
                bool beforeStart = ut < f.BodyFrameStartUT;
                if (pastEnd || beforeStart)
                    return pastEnd && !beforeStart && f.ParkingHoldActive && f.LiveOrbitFiniteElliptical;
                return !(f.AppliedBoundsFound && !appliedCover);
            }
            return !f.DirectorTracking;
        }

        /// <summary>Who draws the head's stay this frame (design-map-lines-by-section.md 3.5):
        /// the stored elements of the stay piece the head is on, and whether the forward pass
        /// draws their full ellipse because no stock line can show the stay.</summary>
        internal struct StayEllipsePlan
        {
            /// <summary>The head is on a stay piece with stored, bound, clear elements.</summary>
            public bool HasStayOrbit;
            /// <summary>Those elements: the orbit any full ellipse of this stay shows.</summary>
            public OrbitSegment StayOrbit;
            /// <summary>The index of the stored conic that gave them in the run's segments, -1
            /// for the group's start orbit.</summary>
            public int PieceIndex;
            /// <summary>The forward pass draws the ellipse this frame.</summary>
            public bool Draw;
            /// <summary>The elements are the group's measured start orbit lowered to the stored
            /// frame (<see cref="MeasuredOrbitStoredFrame.TryToStoredFrameSegment"/>), not a stored set.</summary>
            public bool Measured;
            /// <summary>Why the measured start orbit could not be lowered (a
            /// <see cref="MeasuredOrbit"/> refusal, or <see cref="StayMeasuredNotInOrbit"/> /
            /// <see cref="StayMeasuredNotStay"/>); null when the tier was not tried.</summary>
            public string MeasuredRefusal;
            /// <summary>Why it is drawn (<c>no-map-vessel</c>, <c>traced-stretch</c>,
            /// <c>stock-not-live</c>) or not (the other <c>StayEllipse*</c> reasons).</summary>
            public string Reason;
        }

        internal const string StayEllipseNoMapVessel = "no-map-vessel";
        internal const string StayEllipseTracedStretch = "traced-stretch";
        internal const string StayEllipseStockNotLive = "stock-not-live";
        internal const string StayEllipseStockLine = "stock-line";
        internal const string StayEllipseMapVesselPending = "map-vessel-pending";
        internal const string StayEllipseFallbackFact = "fallback-fact";
        internal const string StayEllipseNotOrbit = "not-orbit";
        internal const string StayEllipseOrbitChange = "orbit-change";
        internal const string StayEllipseOpenPiece = "open-piece";
        internal const string StayEllipseNoElements = "no-elements";
        internal const string StayEllipseMeasuredOnly = "measured-only";
        // Why a measured start orbit gives no ellipse besides a MeasuredOrbit refusal.
        internal const string StayMeasuredNotInOrbit = "not-in-orbit";
        internal const string StayMeasuredNotStay = "not-stay";
        internal const string StayMeasuredNoRotation = "no-rotation-source";

        /// <summary>
        /// PURE (design-map-lines-by-section.md 3.4, 3.5): the ellipse of the head's stay when no
        /// stock line can show it. The head must be on a stay piece of an orbit group, before the
        /// group's closing orbit change begins (from its first burn's start the ghost flies the
        /// change, drawn from the head as an open leg, 3.2): on a stored conic that
        /// <see cref="MapLineGroups.IsStayConic"/> passes (a falling conic is an open piece, drawn
        /// from the head as the current arc, 3.4), or on a traced stretch of the stay, whose
        /// elements are the first stay conic of the piece in <paramref name="segs"/>, else the
        /// group's start orbit when it carries stored elements that pass the same test, else
        /// the group's measured start orbit (Profile step 3) lowered to the stored frame with
        /// the body's initial rotation added back to its node
        /// (<see cref="TryMeasuredStayElements"/>). A measured orbit that cannot be lowered or is
        /// not a stay gives no ellipse to draw (<see cref="StayEllipseMeasuredOnly"/>, with
        /// <see cref="StayEllipsePlan.MeasuredRefusal"/>); its stretch keeps its traced line (3.2).
        /// When the stay test counted the stock line as the full stay, the elements are the conic
        /// it read (<see cref="StayStockRead.StayConic"/>), so the ellipse is the one stock should
        /// be drawing.
        ///
        /// The forward pass draws it only when no stock line can show the stay this frame, read
        /// with the line's own predicates: no map vessel and none can come
        /// (<see cref="StayStockRead.NoMapVesselEver"/>, or a measured stay, whose stretch no map
        /// vessel can show; a pid of 0 with an ending that will have
        /// one, or whose real vessel is drawn by stock, is left alone), or a map vessel whose
        /// stock line is hidden at the head this frame (<see cref="StayStockRead.StockLineShows"/>
        /// false: a traced stretch, where a drawn leg hides the line even when the map display
        /// carries the bounds across it), or a
        /// stock line the stay test counted as the full stay whose live orbit is another conic
        /// (<see cref="MapLineGroups.IsSameConicShape"/> on the same stored stay and live orbit
        /// the arc Prefix compares in the same frame: the Prefix then draws the stale orbit
        /// clipped from the head, 3.3, and this ellipse stands for the stay until the map
        /// lifecycle applies the stay conic, at most one lifecycle tick). A live orbit that could
        /// not be read counts as the stock line's (no ellipse: the Prefix reads the same orbit
        /// object, so an unread one is not a line it draws whole). A map vessel with an
        /// arc fallback fact keeps today's line and gets none.
        /// </summary>
        internal static StayEllipsePlan DecideStayEllipse(MapLineGroup group, IReadOnlyList<OrbitSegment> segs,
            double headUT, StayStockRead stock, Func<string, RecordingOptimizer.BodyFacts> bodyFacts,
            Func<string, double> initialRotationDeg = null)
        {
            var plan = new StayEllipsePlan { PieceIndex = -1 };
            if (group == null || group.Rule != MapGroupRule.Orbit || bodyFacts == null)
            {
                plan.Reason = StayEllipseNotOrbit;
                return plan;
            }
            double pieceEnd = MapLineGroups.StayPieceEndUT(group);
            if (!(headUT >= group.StartUT && headUT < pieceEnd))
            {
                plan.Reason = StayEllipseOrbitChange;
                return plan;
            }
            int n = segs?.Count ?? 0;
            int headSeg = -1;
            for (int i = 0; i < n; i++)
            {
                OrbitSegment s = segs[i];
                if (s.endUT > s.startUT && headUT >= s.startUT && headUT < s.endUT)
                {
                    headSeg = i;
                    break;
                }
            }
            if (headSeg >= 0)
            {
                if (!IsStayElements(group, segs[headSeg], bodyFacts))
                {
                    plan.Reason = StayEllipseOpenPiece;
                    return plan;
                }
                plan.StayOrbit = segs[headSeg];
                plan.PieceIndex = headSeg;
            }
            else
            {
                for (int i = 0; i < n && plan.PieceIndex < 0; i++)
                {
                    OrbitSegment s = segs[i];
                    if (s.endUT > s.startUT && s.startUT >= group.StartUT && s.startUT < pieceEnd
                        && IsStayElements(group, s, bodyFacts))
                    {
                        plan.StayOrbit = s;
                        plan.PieceIndex = i;
                    }
                }
                if (plan.PieceIndex < 0)
                {
                    ProfileOrbit start = group.StartOrbit;
                    if (start.HasElements && IsStayElements(group, start.Elements, bodyFacts))
                        plan.StayOrbit = start.Elements;
                    else if (start.IsMeasuredOnly)
                    {
                        if (!TryMeasuredStayElements(group, start, bodyFacts, initialRotationDeg,
                                out OrbitSegment measured, out plan.MeasuredRefusal))
                        {
                            plan.Reason = StayEllipseMeasuredOnly;
                            return plan;
                        }
                        plan.StayOrbit = measured;
                        plan.Measured = true;
                    }
                    else
                    {
                        plan.Reason = StayEllipseNoElements;
                        return plan;
                    }
                }
            }
            if (stock.StockLinePid != 0u)
            {
                plan.StayOrbit = stock.StayConic;
                plan.Measured = false;
            }
            plan.HasStayOrbit = true;

            if (stock.Pid == 0u)
            {
                // A measured stay has no stored conic, so no map vessel can show it while the head
                // is in it (the Tracking Station makes none before the terminal orbit, lane FRM-4
                // 2026-12-06_1838; flight's state-vector one hides its line on the traced stretch
                // and this ellipse stands for it there too): a pending map vessel waits for nothing.
                plan.Draw = stock.NoMapVesselEver || plan.Measured;
                plan.Reason = plan.Draw ? StayEllipseNoMapVessel : StayEllipseMapVesselPending;
            }
            else if (stock.FallbackFact)
                plan.Reason = StayEllipseFallbackFact;
            else if (!stock.StockLineShows)
            {
                plan.Draw = true;
                plan.Reason = StayEllipseTracedStretch;
            }
            else if (stock.StockLinePid != 0u && !double.IsNaN(stock.LiveSma)
                && !MapLineGroups.IsSameConicShape(stock.StaySma, stock.StayEcc, stock.LiveSma, stock.LiveEcc))
            {
                plan.Draw = true;
                plan.Reason = StayEllipseStockNotLive;
            }
            else
                plan.Reason = StayEllipseStockLine;
            return plan;
        }

        /// <summary>
        /// PURE (3.5, todo MAP-STAY-ELLIPSE-FROM-MEASURED-ORBIT): the group's measured start orbit
        /// as stay elements: in orbit by the Profile's margin-aware reading
        /// (<see cref="ProfileOrbit.Kind"/>, 2.3), lowered to the stored frame with the body's
        /// initial rotation added back to the node (<see cref="MeasuredOrbitStoredFrame.TryToStoredFrameSegment"/>),
        /// and a stay conic by the map's one test on the lowered elements. False, with the reason
        /// in <paramref name="refusal"/>, otherwise.
        /// </summary>
        internal static bool TryMeasuredStayElements(MapLineGroup group, ProfileOrbit start,
            Func<string, RecordingOptimizer.BodyFacts> bodyFacts, Func<string, double> initialRotationDeg,
            out OrbitSegment elements, out string refusal)
        {
            elements = default(OrbitSegment);
            refusal = null;
            if (initialRotationDeg == null)
            {
                refusal = StayMeasuredNoRotation;
                return false;
            }
            if (start.Kind != ProfileOrbitKind.InOrbit)
            {
                refusal = StayMeasuredNotInOrbit;
                return false;
            }
            string body = !string.IsNullOrEmpty(start.Body) ? start.Body : group.Body;
            RecordingOptimizer.BodyFacts f = string.IsNullOrEmpty(body)
                ? default(RecordingOptimizer.BodyFacts) : bodyFacts(body);
            if (!f.Known)
            {
                refusal = MeasuredOrbit.RefuseBodyUnknown;
                return false;
            }
            if (!MeasuredOrbitStoredFrame.TryToStoredFrameSegment(start.Measured, body, f.GravParameter,
                    initialRotationDeg(body), out elements, out refusal))
                return false;
            if (!IsStayElements(group, elements, bodyFacts))
            {
                elements = default(OrbitSegment);
                refusal = StayMeasuredNotStay;
                return false;
            }
            return true;
        }

        // A stored orbit that can stand for the group's stay: on the group's body, and a stay
        // conic by the map's one test (2.5).
        private static bool IsStayElements(MapLineGroup group, OrbitSegment s,
            Func<string, RecordingOptimizer.BodyFacts> bodyFacts)
        {
            if (string.IsNullOrEmpty(s.bodyName)
                || (!string.IsNullOrEmpty(group.Body) && !string.Equals(s.bodyName, group.Body, StringComparison.Ordinal)))
                return false;
            RecordingOptimizer.BodyFacts f = bodyFacts(s.bodyName);
            return f.Known && MapLineGroups.IsStayConic(group, s.semiMajorAxis, s.eccentricity, f.Radius,
                f.AtmosphereDepth, f.SoiRadius);
        }

        /// <summary>The cache identity of one stay ellipse (3.5): the group, the piece and a hash
        /// of the elements. Compared as a value, so a steady frame builds no key string.</summary>
        internal struct StayEllipseKey
        {
            public int GroupIndex;
            public int PieceIndex;
            public long ElementsHash;

            public bool SameAs(StayEllipseKey other)
                => GroupIndex == other.GroupIndex && PieceIndex == other.PieceIndex
                   && ElementsHash == other.ElementsHash;

            public override string ToString()
                => string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "stay|g{0}|p{1}|{2:x16}", GroupIndex, PieceIndex, ElementsHash);
        }

        /// <summary>PURE: a hash of the elements that fix an ellipse's shape and place (body,
        /// semi-major axis, eccentricity, inclination, node, argument of periapsis), the elements
        /// part of a stay ellipse's cache key (3.5). The anomaly and epoch move only where the
        /// ghost is on the ellipse, never the ellipse. The node is read to a hundredth of a degree,
        /// as the arcs' turns are (<see cref="AppendForwardArcTurnToken"/>): a turned loop's comes
        /// from the live clock and moves in its last bits from frame to frame.</summary>
        internal static long StayElementsHash(OrbitSegment e)
        {
            unchecked
            {
                long h = 1469598103934665603L;
                h = (h ^ (e.bodyName == null ? 0 : StringComparer.Ordinal.GetHashCode(e.bodyName))) * 1099511628211L;
                h = (h ^ BitConverter.DoubleToInt64Bits(e.semiMajorAxis)) * 1099511628211L;
                h = (h ^ BitConverter.DoubleToInt64Bits(e.eccentricity)) * 1099511628211L;
                h = (h ^ BitConverter.DoubleToInt64Bits(e.inclination)) * 1099511628211L;
                h = (h ^ (long)Math.Round(e.longitudeOfAscendingNode * 100.0)) * 1099511628211L;
                h = (h ^ BitConverter.DoubleToInt64Bits(e.argumentOfPeriapsis)) * 1099511628211L;
                return h;
            }
        }

        /// <summary>
        /// PURE (3.4): the UT of every sample of an arc <c>OrbitArcSampler.SampleSegmentArc</c>
        /// took at equal steps of eccentric (hyperbolic) anomaly from <paramref name="fromE"/> to
        /// <paramref name="toE"/>, the first at <paramref name="startUT"/>, by Kepler's equation
        /// (M = E - e sin E; for a hyperbola M = e sinh H - H) and the mean motion. Computed once,
        /// when the arc is sampled, so a partial draw is a binary search
        /// (<see cref="MapLineGroups.ForwardArcSampleIndex"/>). False (nothing written) for a
        /// count the buffer cannot hold, a mean motion that is not positive, a parabola, a
        /// non-finite input or an arc that does not move forward in anomaly.
        /// </summary>
        internal static bool FillArcSampleUTs(double fromE, double toE, double eccentricity, double meanMotion,
            double startUT, double[] outUTs, int count)
        {
            if (outUTs == null || count < 2 || count > outUTs.Length) return false;
            if (!(meanMotion > 0) || double.IsInfinity(meanMotion) || eccentricity == 1.0
                || double.IsNaN(eccentricity) || double.IsNaN(fromE) || double.IsNaN(toE)
                || double.IsNaN(startUT) || double.IsInfinity(startUT) || !(toE > fromE))
                return false;
            bool hyperbolic = eccentricity > 1.0;
            double m0 = MeanAnomalyOf(fromE, eccentricity, hyperbolic);
            double step = (toE - fromE) / (count - 1);
            for (int i = 0; i < count; i++)
                outUTs[i] = startUT + (MeanAnomalyOf(fromE + step * i, eccentricity, hyperbolic) - m0) / meanMotion;
            return true;
        }

        /// <summary>
        /// PURE (3.4): is a conic stored over at least one revolution (an ellipse whose span times
        /// its mean motion reaches 2 pi)? Its arc's samples cover one lap's anomaly range from its
        /// start, while the ghost goes around again, so a head past the first lap has no sample of
        /// its own: such an arc gets no sample UTs and draws whole, as before the head clip.
        /// </summary>
        internal static bool ArcSpansARevolution(double eccentricity, double meanMotion, double startUT, double endUT)
            => eccentricity < 1.0 && meanMotion > 0 && !double.IsInfinity(meanMotion)
               && (endUT - startUT) * meanMotion >= 2.0 * Math.PI;

        private static double MeanAnomalyOf(double e, double ecc, bool hyperbolic)
            => hyperbolic ? ecc * Math.Sinh(e) - e : e - ecc * Math.Sin(e);

        /// <summary>
        /// PURE (3.4): the first sample a forward arc draws this frame. With a group the run is
        /// drawn from the head, so the head's own arc (the current arc of a ghost with no map
        /// vessel, an open piece) starts at the last sample at or before the head
        /// (<see cref="MapLineGroups.ForwardArcSampleIndex"/> on the UTs taken at sampling) and an
        /// arc ahead at its first sample. With no group (today's window, C8) or no sample UTs the
        /// whole arc draws.
        /// </summary>
        internal static int DecideForwardArcDrawStart(bool grouped, double[] sampleUTs, double headUT)
            => grouped && sampleUTs != null
                ? MapLineGroups.ForwardArcSampleIndex(sampleUTs, sampleUTs.Length, headUT)
                : 0;

        /// <summary>
        /// PURE leg clip of a run (design-map-lines-by-section.md 3.2): the part of one traced
        /// leg to draw, from the run's <see cref="ForwardRunWindow"/> (the answer that decided its
        /// window this frame) through <see cref="MapLineGroups.ResolveLegClip"/>, with the stop
        /// read from the same group and data end as the window's. The head's leg
        /// (<paramref name="headOnLeg"/>) always draws, from the head (or as its bracket pair
        /// when an ellipse stands for the stay); a leg ahead may not draw (behind the head, past
        /// the stop, or a same-orbit coast inside a stay drawn as an ellipse). With no group it
        /// is the whole leg, today's draw. NaN bounds are the leg's own ends.
        /// </summary>
        internal static MapLegClip DecideRunLegClip(ForwardRunWindow run, bool headOnLeg,
            double legStartUT, double legEndUT, double headUT)
            => MapLineGroups.ResolveLegClip(run.Group, run.StayEllipse, headOnLeg, legStartUT, legEndUT,
                headUT, headUT, headUT, run.RunDataEndUT);

        /// <summary>
        /// PURE (design-map-lines-by-section.md 3.8): is this traced leg of the run drawn where each
        /// of its samples was in space, instead of glued to the turning planet? Yes for a coast on
        /// one orbit of the head's group (<see cref="MapLineGroups.IsCoastOnOneOrbit"/>) and for a
        /// stretch that leads into an orbit of it (<see cref="MapLineGroups.LeadsIntoOrbit"/>: glued
        /// to the planet its end would miss that orbit by the planet's turn since the head), when its
        /// own recording's conics (<paramref name="ownSegs"/>) do not bracket it: the conic anchor
        /// (<see cref="IsRunLegAnchorCandidate"/>) places one they do. No with no group.
        /// </summary>
        internal static bool DecideLegInSpace(ForwardRunWindow run, List<OrbitSegment> ownSegs,
            string bodyName, double legStartUT, double legEndUT)
            => run.Group != null
               && (MapLineGroups.IsCoastOnOneOrbit(run.Group, bodyName, legStartUT, legEndUT)
                   || MapLineGroups.LeadsIntoOrbit(run.Group, bodyName, legStartUT, legEndUT))
               && !IsRunLegAnchorCandidate(ownSegs, bodyName, legStartUT, legEndUT);

        /// <summary>The role of the run made of <paramref name="members"/> on its line, with
        /// <paramref name="headPiece"/> from <see cref="MapLinePieces.FindHeadPiece"/>.</summary>
        internal static MapLineRunRole ResolveLineRunRole(IReadOnlyList<MapLinePiece> pieces, int headPiece,
            IReadOnlyList<(int index, Recording rec)> members, double headUT)
        {
            if (headPiece < 0 || members == null || members.Count == 0) return MapLineRunRole.OwnPiecesOnly;
            if (RunHoldsRecording(members, pieces[headPiece].RecordingId)) return MapLineRunRole.HoldsHead;
            bool ahead = false;
            for (int i = 0; i < members.Count; i++)
            {
                Recording rec = members[i].rec;
                if (rec == null) continue;
                if (rec.StartUT > headUT) ahead = true;
                else if (headUT <= rec.EndUT) return MapLineRunRole.OwnPiecesOnly;
            }
            return ahead ? MapLineRunRole.NotReached : MapLineRunRole.OwnPiecesOnly;
        }

        /// <summary>
        /// Adds to <paramref name="members"/> (the run that holds the head) the committed
        /// recordings of the pieces drawn ahead of <paramref name="headPiece"/>
        /// (<see cref="MapLinePieces.NextDrawnPiece"/>), and keeps the members in run order (by
        /// start). A piece already in the run is passed over; one no longer committed, or replayed
        /// on a loop clock, ends the walk: it is not flown at this head.
        /// </summary>
        internal static void AddLinePiecesAhead(IReadOnlyList<MapLinePiece> pieces, int headPiece, double stopUT,
            IReadOnlyList<Recording> committed, GhostPlaybackLogic.LoopUnitSet loopUnits,
            List<(int index, Recording rec)> members)
        {
            int own = members.Count;
            for (int at = MapLinePieces.NextDrawnPiece(pieces, headPiece, stopUT); at >= 0;
                 at = MapLinePieces.NextDrawnPiece(pieces, at, stopUT))
            {
                if (RunHoldsRecording(members, pieces[at].RecordingId)) continue;
                int index = CommittedIndexOf(committed, pieces[at].RecordingId);
                if (index < 0
                    || (loopUnits != null && loopUnits.IsMember(index))
                    || IsOnOwnOrSyncedLoopClock(committed[index], index, committed, loopUnits))
                    break;
                members.Add((index, committed[index]));
            }
            if (members.Count > own) members.Sort(MembersByStart);
        }

        private static readonly Comparison<(int index, Recording rec)> MembersByStart =
            (a, b) => a.rec.StartUT.CompareTo(b.rec.StartUT);

        private static int CommittedIndexOf(IReadOnlyList<Recording> committed, string recordingId)
        {
            for (int i = 0; committed != null && i < committed.Count; i++)
                if (committed[i] != null
                    && string.Equals(committed[i].RecordingId, recordingId, StringComparison.Ordinal))
                    return i;
            return -1;
        }

        internal static bool RunHoldsRecording(IReadOnlyList<(int index, Recording rec)> members, string recordingId)
        {
            for (int i = 0; i < members.Count; i++)
                if (members[i].rec != null
                    && string.Equals(members[i].rec.RecordingId, recordingId, StringComparison.Ordinal))
                    return true;
            return false;
        }

        /// <summary>
        /// Is <paramref name="member"/> one of the recordings the run of <paramref name="rec"/>
        /// collected for itself (its own, or its chain's, <see cref="CollectChainRunMembers"/>), not a
        /// piece taken from further along the line? Pure.
        /// </summary>
        internal static bool IsOwnRunMember(Recording member, Recording rec)
            => ReferenceEquals(member, rec)
               || (rec.IsChainRecording && string.Equals(member.ChainId, rec.ChainId, StringComparison.Ordinal));

        /// <summary>
        /// The order the forward pass asks a chain run's members for the head's group (design
        /// 2.6): the first member whose span holds <paramref name="headUT"/>, then every other
        /// member in run order. Clear-and-fill into <paramref name="candidates"/>; pure and
        /// allocation-free (the renderer passes its per-frame scratch).
        /// </summary>
        internal static void CollectMapGroupCandidates(
            IReadOnlyList<(int index, Recording rec)> members, double headUT, List<MapGroupCandidate> candidates)
        {
            if (candidates == null) return;
            candidates.Clear();
            int n = members?.Count ?? 0;
            int headMember = -1;
            for (int mi = 0; mi < n; mi++)
            {
                Recording rec = members[mi].rec;
                if (rec != null && headUT >= rec.StartUT && headUT <= rec.EndUT)
                {
                    headMember = mi;
                    break;
                }
            }
            if (headMember >= 0)
                candidates.Add(new MapGroupCandidate(
                    members[headMember].rec.TreeId, ShipRowId.Recorded(members[headMember].rec.RecordingId)));
            for (int mi = 0; mi < n; mi++)
            {
                Recording rec = members[mi].rec;
                if (mi == headMember || rec == null) continue;
                candidates.Add(new MapGroupCandidate(rec.TreeId, ShipRowId.Recorded(rec.RecordingId)));
            }
        }

        /// <summary>
        /// The loop facts of a chain run this frame (design-map-lines-by-section.md 2.8): a loop
        /// unit naming any member (<c>LoopUnit</c>: a mission loop unit, a re-aim unit, a supply
        /// route's backing unit; the live set, so a unit before its first instance is not one),
        /// any member on a loop clock of its own or its loop-synced parent's (<c>Loop</c>,
        /// <see cref="IsOnOwnOrSyncedLoopClock"/>), and, for a looped run without a unit, an
        /// overlap recording (<c>Overlap</c>). Every overlap recording loops (both halves of the
        /// predicate test <c>ShouldLoopPlayback</c>), so the overlap fact is asked only of a
        /// looped member, through <see cref="GhostMapPresence.IsStandaloneOverlapRecording"/> (the
        /// predicate itself, or its allocation-free twin for an auto-queue loop). Read every frame
        /// for every forward run, so a loop toggled after the groups were built falls back the
        /// same frame (C7). Pure and allocation-free.
        /// </summary>
        internal static MapGroupFrameFacts ResolveRunLoopFacts(
            IReadOnlyList<(int index, Recording rec)> members,
            GhostPlaybackLogic.LoopUnitSet loopUnits, IReadOnlyList<Recording> committed)
        {
            var facts = new MapGroupFrameFacts();
            int n = members?.Count ?? 0;
            for (int mi = 0; mi < n; mi++)
            {
                (int index, Recording rec) member = members[mi];
                if (member.rec == null) continue;
                if (loopUnits != null && loopUnits.TryGetUnitForMember(member.index, out _))
                    facts.LoopUnit = true;
                if (!facts.Loop && IsOnOwnOrSyncedLoopClock(member.rec, member.index, committed, loopUnits))
                    facts.Loop = true;
            }
            if (facts.LoopUnit || !facts.Loop) return facts;
            for (int mi = 0; mi < n && !facts.Overlap; mi++)
            {
                (int index, Recording rec) member = members[mi];
                if (member.rec == null || !member.rec.LoopPlayback) continue;
                if (GhostMapPresence.IsStandaloneOverlapRecording(member.rec, member.index, committed, loopUnits))
                    facts.Overlap = true;
            }
            return facts;
        }

        /// <summary>
        /// Does this member replay on a loop clock that is not a loop unit's (2.8)? Its own
        /// loop (<see cref="GhostPlaybackEngine.ShouldLoopPlayback"/>: the Recordings-tab loop
        /// with any interval unit, auto included, overlapping or not, in every cycle including
        /// the first: cycle 0 is a loop cycle to the engine and to the standalone loop clock,
        /// which hides the ghost before its schedule start), or a loop-synced child whose parent
        /// loops or is a live unit member (the parent half of
        /// <see cref="GhostPlaybackLogic.ResolveLoopingLike"/>, the engine's
        /// <c>TryUpdateLoopSyncedDebris</c> dispatch). A loop that is switched off, or set on a
        /// trajectory too short to loop, plays at its recorded time and answers false.
        /// Allocation-free.
        /// </summary>
        internal static bool IsOnOwnOrSyncedLoopClock(
            Recording rec, int index, IReadOnlyList<Recording> committed,
            GhostPlaybackLogic.LoopUnitSet loopUnits)
        {
            if (rec == null) return false;
            if (GhostPlaybackEngine.ShouldLoopPlayback(rec)) return true;
            int parentIdx = rec.LoopSyncParentIdx;
            if (committed == null || parentIdx < 0 || parentIdx >= committed.Count || parentIdx == index)
                return false;
            Recording parent = committed[parentIdx];
            if (parent == null) return false;
            return GhostPlaybackEngine.ShouldLoopPlayback(parent)
                || (loopUnits != null && loopUnits.IsMember(parentIdx));
        }

        /// <summary>Where a chain's recorded data starts and how many pieces it has.</summary>
        internal struct ChainDataStart
        {
            public double StartUT;
            public int Members;
        }

        /// <summary>
        /// Every chain's data start over <paramref name="committed"/>, into <paramref name="into"/>
        /// (cleared first): one walk for a whole map pass instead of one per chain
        /// (todo PER-FRAME-COSTS-2026-12-22). Pure.
        /// </summary>
        internal static void CollectChainDataStarts(
            IReadOnlyList<Recording> committed, Dictionary<string, ChainDataStart> into)
        {
            into.Clear();
            if (committed == null) return;
            for (int i = 0; i < committed.Count; i++)
            {
                Recording m = committed[i];
                if (m == null || string.IsNullOrEmpty(m.RecordingId) || !m.IsChainRecording) continue;
                double startUT = m.StartUT;
                if (into.TryGetValue(m.ChainId, out ChainDataStart known) && known.StartUT < startUT)
                    startUT = known.StartUT;
                into[m.ChainId] = new ChainDataStart { StartUT = startUT, Members = known.Members + 1 };
            }
        }

        /// <summary>
        /// The head has not reached <paramref name="rec"/>'s run (its own data, or its chain's): the
        /// answer the forward pass reaches after collecting the run
        /// (<see cref="ForwardRenderWindow.ForwardStopReason.BeforeDataStart"/>). A chain start
        /// taken over pieces the run leaves out is only earlier, so this never says so too soon.
        /// Pure.
        /// </summary>
        internal static bool IsRunNotStarted(
            Recording rec, double headUT, Dictionary<string, ChainDataStart> chainStarts, out ChainDataStart run)
        {
            if (!rec.IsChainRecording || !chainStarts.TryGetValue(rec.ChainId, out run))
                run = new ChainDataStart { StartUT = rec.StartUT, Members = 1 };
            return ForwardRenderWindow.IsBeforeDataStart(headUT, run.StartUT);
        }

        /// <summary>
        /// Chain-aware run membership (playtest-4 chain-boundary fix): the recordings whose legs/arcs
        /// participate in ONE render run. A chain (shared <c>Recording.ChainId</c>) splits one logical
        /// flight across multiple recordings at handoff seams, so a run computed over a single member
        /// cannot span the seam: a launch segment that hands off before reaching orbit carries ZERO
        /// OrbitSegments (no window at all while the icon rides it, so the ascent leg draws alone), and
        /// after the handoff the next member's run only reaches its OWN legs (the ascent leg vanishes) -
        /// exactly the playtest-4 symptom. Returns every committed member of <paramref name="rec"/>'s
        /// chain ordered by StartUT (chain members partition one shared recorded-UT axis, so run-window
        /// boundaries computed over the concatenated effective segments are directly comparable), or just
        /// <paramref name="rec"/> itself for a standalone recording. Fills the caller's scratch list
        /// (clear-and-fill, per-frame hot path). Pure; xUnit-testable without Unity.
        /// </summary>
        internal static void CollectChainRunMembers(
            IReadOnlyList<Recording> committed, Recording rec, int recordingIndex,
            List<(int index, Recording rec)> members,
            GhostPlaybackLogic.LoopUnitSet loopUnits = null)
        {
            if (members == null) return;
            members.Clear();
            if (rec == null) return;
            if (!rec.IsChainRecording || committed == null)
            {
                // DESCENT TRIGGER: a standalone (chain=none) descent member must NOT be added to the run -
                // it is drawn solely by its own trigger-gated primary pass at the re-anchored head. The
                // chain-member exclusion loop below never runs for a non-chain rec, so the exclusion has to
                // be applied on this direct-add path too (the live leak: a chain=none descent member like
                // "Merger Kerman" drew its descent leg on the visible member's loop clock). Leave members
                // empty for it. A non-descent standalone recording is unaffected (guard false).
                if (!IsDescentTriggerMember(recordingIndex, loopUnits))
                    members.Add((recordingIndex, rec));
                return;
            }
            for (int i = 0; i < committed.Count; i++)
            {
                var m = committed[i];
                if (m == null || string.IsNullOrEmpty(m.RecordingId)) continue;
                if (!string.Equals(m.ChainId, rec.ChainId, StringComparison.Ordinal)) continue;
                // DESCENT TRIGGER: a descent-set member renders ONLY via its own trigger-gated primary pass
                // (hidden during the loiter, drawn at the re-anchored head during its rotation-aligned window).
                // Exclude it from the chain RUN entirely: the run draws sibling members' body-fixed legs against
                // the VISIBLE (transfer) member's LOOP-CLOCK head, so a descent member left in the run would draw
                // its descent line on the loop clock every pass over its recorded slot - desynced from the
                // trigger-controlled icon (the descent line painted on the loiter while the icon still waits).
                // Its legs AND arcs stay out of the run, matching the descent member's intended full hide.
                if (IsDescentTriggerMember(i, loopUnits))
                    continue;
                members.Add((i, m));
            }
            if (members.Count == 0)
            {
                // Defensive: rec itself was not in the committed list (caller passed a detached
                // recording) - fall back to the single-member run so the pass still works.
                // Mirror the exclusion: never re-add a descent-trigger member here either (a
                // chain=none descent member reaches this fallback because the chain-member loop
                // above matched none, and re-adding it would draw its descent leg on the run's
                // loop-clock head - exactly the leak the descent member's own trigger-gated
                // primary pass already covers). Leave members empty so its legs/arcs/bridges
                // stay out of the run.
                if (!IsDescentTriggerMember(recordingIndex, loopUnits))
                    members.Add((recordingIndex, rec));
                return;
            }
            members.Sort((a, b) => a.rec.StartUT.CompareTo(b.rec.StartUT));
        }

        /// <summary>
        /// True when committed index <paramref name="index"/> is a descent-set member of a re-aim looped
        /// arrival (its owning unit <see cref="GhostPlaybackLogic.LoopUnit.HasDescentTrigger"/> and the index
        /// is in its descent set). A descent member renders ONLY via its own trigger-gated primary pass (drawn
        /// at the re-anchored rotation-aligned head, hidden during the loiter); it must be kept out of EVERY
        /// forward-run leg/arc/bridge path, which all draw against the VISIBLE member's raw LOOP-CLOCK head and
        /// would otherwise paint the descent line on the loiter while the icon still waits. The single seam for
        /// the three forward-run exclusion sites (chain run membership, the head-leg bridge candidate, and the
        /// per-member run loop) so they cannot drift apart. <c>loopUnits == null</c> / non-member / no descent
        /// trigger -> false (byte-identical to the no-trigger path). Pure; xUnit-testable without Unity.
        /// </summary>
        internal static bool IsDescentTriggerMember(int index, GhostPlaybackLogic.LoopUnitSet loopUnits)
        {
            return loopUnits != null
                && loopUnits.TryGetUnitForMember(index, out GhostPlaybackLogic.LoopUnit du)
                && du.HasDescentTrigger && du.IsDescentMember(index);
        }

        /// <summary>
        /// Clamp B (re-aim descent trigger): cap a forward-run window's <paramref name="chainDataEndUT"/> at the
        /// unit's SHIFTED parking-conic end (<c>RecordedDeorbitUT + CaptureShiftSeconds</c>, captureShift NEGATIVE)
        /// when <paramref name="recordingIndex"/> is the DESTINATION transfer member
        /// (<see cref="GhostPlaybackLogic.LoopUnit.TransferMemberIndex"/>) of a descent-trigger
        /// unit. PR #1177 shifts that member's destination parking conics ~|captureShift| EARLIER to meet the
        /// early-arriving re-aimed transfer, so the rendered conics end at <c>deorbit+captureShift</c>. Leaving the
        /// forward-run window at the UNSHIFTED <c>rec.EndUT</c> (~the seam, ~|captureShift| later) lets the
        /// <see cref="ForwardRenderWindow"/> past-end branch (<c>currentUT &lt;= dataEndUT + 1</c>) fire once the
        /// loiter icon passes the shifted conic end and paint the member's OWN unshifted recorded approach tail
        /// plus a ~|captureShift|-gap bridge — the spurious "second path" the icon cannot follow. Capping at the
        /// shifted conic end makes that guard FAIL the moment the icon leaves the shifted conic, killing the leak;
        /// the shifted parking conic the icon rides is untouched. Byte-identical (returns
        /// <paramref name="chainDataEndUT"/> unchanged) when: <paramref name="loopUnits"/> is null, the index is
        /// not a unit member, the unit has no descent trigger, the index is NOT the destination transfer member
        /// (the owner, every ride-along in a different/unshifted frame whose forward window must not be clipped at
        /// the transfer member's geometry, or a descent-set member whose line comes only from its own trigger-gated
        /// pass), RecordedDeorbitUT/CaptureShiftSeconds is NaN, captureShift is not negative, or the window already
        /// ends at/before the shifted conic end. Pure; xUnit-testable without Unity.
        /// </summary>
        internal static double ClampChainDataEndForDescentTransfer(
            double chainDataEndUT, int recordingIndex, GhostPlaybackLogic.LoopUnitSet loopUnits,
            double liveUT = double.NaN)
        {
            if (loopUnits != null
                && loopUnits.TryGetUnitForMember(recordingIndex, out GhostPlaybackLogic.LoopUnit unit)
                && unit.HasDescentTrigger && recordingIndex == unit.TransferMemberIndex
                && !double.IsNaN(unit.RecordedDeorbitUT) && !double.IsNaN(unit.CaptureShiftSeconds))
            {
                // The window's own applied shift (W1 landings PR A3): a faithful parking-path window
                // draws the recorded conic, so it is not clipped. liveUT NaN keeps the build value.
                double shiftedConicEndUT = unit.RecordedDeorbitUT
                    + GhostPlaybackLogic.ResolveDescentCaptureShiftSeconds(
                        unit, GhostPlaybackLogic.ResolveDescentShiftCycleAt(unit, liveUT));
                if (shiftedConicEndUT < unit.RecordedDeorbitUT && chainDataEndUT > shiftedConicEndUT)
                    return shiftedConicEndUT;
            }
            return chainDataEndUT;
        }

        /// <summary>
        /// Run-arc cache key (Step 3 Cache bullet): the run-arc VectorLine set is re-sampled only when the
        /// SELECTED segment set (the indices <see cref="SelectForwardArcSegmentIndices"/> returned) or the
        /// re-aim synodic WINDOW changes. Keying on the actual selected set (not currentElementIndex) is
        /// required by the revised run rule: with PAST arcs included, the same currentElementIndex maps to
        /// different selections as the icon crosses element boundaries within a run (the excluded current arc
        /// changes), so an index-only key would serve a stale arc set. The recorded segment geometry is
        /// static, but a re-aim window rollover swaps the EFFECTIVE geometry without changing the recorded
        /// segment count, so <paramref name="reaimWindowIndex"/> (the <c>ResolveEffectiveMapOrbitSegments</c>
        /// out window index, also the <c>ShadowRenderDriver.BuildChainSignature</c> discriminator) MUST be
        /// part of the key or a stale wrong-aimed arc would survive the rollover. A window number names a
        /// window of one schedule only (a loop started again counts from 0), so
        /// <paramref name="reaimWindowDigest"/> (<see cref="GhostMapPresence.ResolveReaimWindowDigest"/>,
        /// 0 outside a re-aimed window) is part of it too. The selected indices are
        /// emitted in ascending order (the selector scans ascending), so the key is order-stable. Pure;
        /// xUnit-testable.
        /// </summary>
        internal static string BuildForwardArcKey(
            List<int> selectedSegmentIndices, long reaimWindowIndex, ulong reaimWindowDigest = 0UL)
        {
            string indices = selectedSegmentIndices == null || selectedSegmentIndices.Count == 0
                ? "-"
                : string.Join(",", selectedSegmentIndices);
            return reaimWindowDigest == 0UL
                ? string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "{0}|{1}", indices, reaimWindowIndex)
                : string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "{0}|{1}:{2:x}", indices, reaimWindowIndex, reaimWindowDigest);
        }

        /// <summary>
        /// <paramref name="key"/> with the R4b planet turn of a looped ground-ending predicted tail
        /// appended (<c>|turn=</c> the turn in hundredths of a degree), so a set of arcs sampled
        /// turned is rebuilt when the loop's turn moves by a hundredth of a degree (a loop cycle
        /// rollover, or a loop clock that runs at another rate than the live one) and never served
        /// to an unturned draw. The key itself for no turn, so an unturned set keeps its key. Pure.
        /// </summary>
        internal static string AppendForwardArcTurnToken(string key, double turnDegrees)
        {
            if (turnDegrees == 0.0 || double.IsNaN(turnDegrees) || double.IsInfinity(turnDegrees))
                return key;
            return key + "|turn=" + Math.Round(turnDegrees * 100.0).ToString(
                "R", System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// PURE forward-arc segment selector (Step 3 C). Given the EFFECTIVE (re-aim-resolved) orbit
        /// segments, the computed forward window <c>(<paramref name="forwardWindowStartUT"/>,
        /// <paramref name="forwardStopUT"/>]</c>, and the ghost's current <paramref name="headUT"/>, returns
        /// the INDICES of the segments to draw as FORWARD arcs ahead of the icon. A segment is selected when
        /// it:
        ///   - overlaps the forward window (<c>seg.startUT &lt; forwardStopUT &amp;&amp;
        ///     seg.endUT &gt; forwardWindowStartUT</c>),
        ///   - is NOT the segment the icon currently sits on (the CURRENT arc is drawn in full by the stock
        ///     <c>OrbitRenderer</c> + <c>GhostOrbitArcPatch</c>, so the forward pass must never double-draw
        ///     it - this keeps "the current element renders exactly as today"),
        ///   - is ABOVE the surface (<see cref="IsOrbitSegmentBelowSurface"/> false): a descent that dips
        ///     below the surface is drawn as a forward LEG (B'), not an arc (Step 3 / FIX #27),
        ///   - has a positive span (<c>endUT &gt; startUT</c>).
        /// An empty forward range (<c>forwardStopUT &lt;= forwardWindowStartUT</c>) selects nothing. Pure
        /// (the only KSP coupling, the below-surface test, is injected via <paramref name="surface"/>); the
        /// live Driver then samples each selected segment's Kepler conic. xUnit-testable.
        /// </summary>
        internal static List<int> SelectForwardArcSegmentIndices(
            List<OrbitSegment> effectiveSegments,
            double forwardWindowStartUT, double forwardStopUT, double headUT,
            BodySurfaceProvider surface, bool includeCurrentArc = false,
            bool skipStayOrbit = false, OrbitSegment stayOrbit = default(OrbitSegment))
        {
            var indices = new List<int>();
            SelectForwardArcSegmentIndices(
                effectiveSegments, forwardWindowStartUT, forwardStopUT, headUT, surface, indices,
                includeCurrentArc, skipStayOrbit, stayOrbit);
            return indices;
        }

        /// <summary>
        /// PURE: should the forward pass draw the arc the head sits on itself? Exactly when no stock
        /// line shows it this frame (map icons plan step 7). A recording with no map ProtoVessel
        /// (<paramref name="ghostPid"/> 0) has a stock line only once a vessel comes, which never
        /// happens when the presence gate refuses its ending (a recovery, a boarding; since step 9
        /// a crash or a landing keeps a vessel): then its current coast is this pass's to draw, or
        /// it goes undrawn for the whole predicted tail. A recording with a map vessel has the vessel's line unless
        /// <paramref name="stockLineShownThisFrame"/> says otherwise: the line is held off on a frame
        /// the placement record is not Conic (a conic under the ground with no clip, a line hidden
        /// for any other reason), and this pass draws the arc then, so no frame has neither line.
        /// </summary>
        internal static bool ShouldForwardDrawCurrentArc(
            uint ghostPid, TerminalState? eligibilityTerminal, bool stockLineShownThisFrame)
        {
            if (ghostPid == 0)
                return !GhostMapPresence.IsTerminalStateEligibleForGhostProtoPresence(eligibilityTerminal);
            return !stockLineShownThisFrame;
        }

        /// <summary>
        /// PURE: <see cref="ShouldForwardDrawCurrentArc(uint, TerminalState?, bool)"/> at decide
        /// time, before the placement pass has decided the frame: a map vessel's line counts as
        /// shown, so only a recording with no map vessel draws its current arc unconditionally; a
        /// map vessel's current arc is selected and decided in the draw pass from the frame's
        /// placement record.
        /// </summary>
        internal static bool ShouldForwardDrawCurrentArc(uint ghostPid, TerminalState? eligibilityTerminal)
        {
            return ShouldForwardDrawCurrentArc(ghostPid, eligibilityTerminal, stockLineShownThisFrame: true);
        }

        /// <summary>
        /// PURE: is the head on this arc, the one stock's line draws for the map vessel? The same
        /// half-open test the arc selection uses for the current arc.
        /// </summary>
        internal static bool IsHeadOnArc(double arcStartUT, double arcEndUT, double headUT)
        {
            return headUT >= arcStartUT && headUT < arcEndUT;
        }

        /// <summary>
        /// PURE: the map vessel pid a selected arc's draw waits on (map icons plan step 7): the
        /// member's <paramref name="currentArcPid"/> on the arc the head sits on, so the draw pass
        /// decides it from this frame's placement record; 0 on every other arc, drawn whatever the
        /// placement says.
        /// </summary>
        internal static uint DecidePendingCurrentArcPid(
            uint currentArcPid, double arcStartUT, double arcEndUT, double headUT)
        {
            return IsHeadOnArc(arcStartUT, arcEndUT, headUT) ? currentArcPid : 0u;
        }

        /// <summary>
        /// PURE: is a selected arc drawn as decided, so the decide pass counts it in the
        /// <c>Render run:</c> line's <c>runArcs+=</c> and logs its <c>Forward arc clipped:</c>?
        /// Only an arc whose draw waits on no placement record. The head's own arc of a map
        /// vessel is drawn only on a frame its stock line is held, which the draw pass decides
        /// after this pass; counted here it read as a run arc on every frame stock draws that conic
        /// (a transfer coast, a hyperbola: todo MAP-TRANSFER-COAST-FORWARD-ARC-AFTER-ICONS-STEP7),
        /// so the draw pass counts and logs it when it draws it.
        /// </summary>
        internal static bool IsRunArcDecidedAtSelection(uint pendingCurrentArcPid)
        {
            return pendingCurrentArcPid == 0u;
        }

        /// <summary>
        /// Hot-path overload (forward-render review finding): fills the caller-provided
        /// <paramref name="indices"/> buffer (clear-and-fill) instead of allocating a fresh
        /// <c>List&lt;int&gt;</c> each call. The Driver's forward decide pass runs this once per
        /// leg-bearing committed recording per frame on the multi-ghost map path, so it reuses a single
        /// per-Driver scratch list to avoid sustained Gen-0 churn proportional to the ghost count. The
        /// allocating overload above wraps this for tests / one-shot callers. Pure selection logic is
        /// unchanged: same current-arc exclusion, below-surface skip, and half-open window overlap test.
        ///
        /// Inside a stay drawn as an ellipse (design-map-lines-by-section.md 3.4,
        /// <paramref name="skipStayOrbit"/>: stock's full stay or the forward pass's own, 3.5) a
        /// conic of the same stay as <paramref name="stayOrbit"/>
        /// (<see cref="MapLineGroups.IsSameStayShape"/>, the group's own rule for one stay) is not
        /// selected: the ellipse already draws it, the head's own conic included.
        /// </summary>
        internal static void SelectForwardArcSegmentIndices(
            List<OrbitSegment> effectiveSegments,
            double forwardWindowStartUT, double forwardStopUT, double headUT,
            BodySurfaceProvider surface, List<int> indices, bool includeCurrentArc = false,
            bool skipStayOrbit = false, OrbitSegment stayOrbit = default(OrbitSegment))
        {
            if (indices == null) return;
            indices.Clear();
            if (effectiveSegments == null) return;
            if (forwardStopUT <= forwardWindowStartUT) return;
            for (int i = 0; i < effectiveSegments.Count; i++)
            {
                var seg = effectiveSegments[i];
                if (seg.endUT <= seg.startUT) continue;
                // The CURRENT arc (icon's element) is drawn by stock; never forward-draw it,
                // unless there is no stock line for it (ShouldForwardDrawCurrentArc).
                if (!includeCurrentArc && headUT >= seg.startUT && headUT < seg.endUT) continue;
                // Below-surface descent conic -> drawn as a forward leg, not an arc.
                if (IsSegmentExcludedFromOrbitOwnership(seg, surface)) continue;
                // A conic of the stay the ellipse already draws.
                if (skipStayOrbit && MapLineGroups.IsSameStayShape(stayOrbit, seg)) continue;
                // Overlap the half-open forward window.
                if (seg.startUT < forwardStopUT && seg.endUT > forwardWindowStartUT)
                    indices.Add(i);
            }
        }

        /// <summary>
        /// Constructs a fresh forward-arc <c>LineType.Continuous</c> VectorLine sized to hold exactly the
        /// arc's sample count (Step 3 C). One line PER forward segment (same Draw3D drawStart/drawEnd
        /// constraint as legs). Identical orbit-line style to the legs via
        /// <see cref="ApplyStockOrbitLineStyle"/> so the forward arc reads as one continuous line with the
        /// current stock arc and the legs.
        /// </summary>
        internal static VectorLine BuildForwardArcVectorLine(
            string recordingId, int arcIndex, int pointCount)
        {
            return BuildContinuousMapLine(
                "ParsekGhostForwardArc-" + recordingId + "-arc" + arcIndex, pointCount);
        }
    }
}
