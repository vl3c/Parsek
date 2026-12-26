// [ERS-exempt] The cap reads the watched ghost's recording by the watch's index into the raw
// committed list, the index space WatchModeController keys on (as FarWatchController.cs).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The watch warp cap's live half (design-far-watch.md 8.6; pure rules in
    /// <see cref="WatchWarpCap"/>). While the player watches a ghost, near or far, a Mission
    /// Rewatch included: lowers a rate above the cap every frame (unless a Rewatch jump runs,
    /// which applies the cap itself), answers the Harmony side's question "how fast may this
    /// request go" (<see cref="WatchWarpCapRatePatch"/>), and posts stock's kind of message when
    /// a warp is refused or lowered. Owned by <see cref="ParsekFlight"/>.
    /// </summary>
    internal sealed class WatchWarpCapController
    {
        private static readonly CultureInfo ic = CultureInfo.InvariantCulture;
        private readonly ParsekFlight host;

        private string cachedKey;
        private List<WatchWarpCapInterval> cachedIntervals;
        private string nextPieceKey;
        private object nextPieceShips;
        private int nextPieceIndex = -1;
        private readonly Dictionary<string, WatchWarpCapBody?> bodies = new Dictionary<string, WatchWarpCapBody?>(StringComparer.Ordinal);
        private ScreenMessage lastMessage;
        private string lastMessageText;
        private float lastMessageRealTime = float.NegativeInfinity;
        private string lastStateKey;

        internal WatchWarpCapController(ParsekFlight host)
        {
            this.host = host;
        }

        /// <summary>
        /// The watched ghost's cap window now: false when no ghost is watched or its recording
        /// cannot be read (then nothing is capped).
        /// </summary>
        internal bool TryGetWindow(out WatchWarpCapWindow window, out Recording rec)
        {
            window = new WatchWarpCapWindow { SecondsToCap = double.NaN };
            rec = null;
            WatchModeController watch = host != null ? host.WatchMode : null;
            if (watch == null || !watch.IsWatchingGhost)
                return false;
            int index = watch.WatchedRecordingIndex;
            IReadOnlyList<Recording> committed = PlaybackRows.All;
            if (committed == null || index < 0 || index >= committed.Count || committed[index] == null)
                return false;
            rec = committed[index];
            int nextIndex = NextPieceIndex(rec, committed, watch.WatchedIdentityGuid);
            Recording next = nextIndex >= 0 && nextIndex < committed.Count ? committed[nextIndex] : null;
            double playbackUT = host.ResolveGhostPlaybackUTForFarWatch(index, rec, Planetarium.GetUniversalTime());
            window = WatchWarpCap.WindowAt(IntervalsFor(rec, next), playbackUT);
            return true;
        }

        /// <summary>
        /// The piece the watch hands over to when the watched one ends (the same rule as the
        /// watch's own follow, <see cref="GhostPlaybackLogic.FindNextWatchTarget"/>, whether or not
        /// its ghost is out yet), so a rest or an orbit that is its own row still sees the
        /// take-off or the descent of the next row coming. Cached per watched piece and list version.
        /// </summary>
        private int NextPieceIndex(Recording rec, IReadOnlyList<Recording> committed, string identityGuid)
        {
            string key = rec.RecordingId + "|" + RecordingStore.StateVersion.ToString(ic) + "|" + (identityGuid ?? "");
            if (key == nextPieceKey && ReferenceEquals(nextPieceShips, PlaybackRows.ShipRowsKey))
                return nextPieceIndex;
            ParsekScenario scenario = ParsekScenario.Instance;
            IReadOnlyList<RecordingSupersedeRelation> supersedes =
                object.ReferenceEquals(null, scenario) ? null : scenario.RecordingSupersedes;
            int found = GhostPlaybackLogic.FindNextWatchTarget(rec, committed, RecordingStore.CommittedTrees,
                i => true, supersedes, identityGuid);
            nextPieceIndex = found;
            nextPieceKey = key;
            nextPieceShips = PlaybackRows.ShipRowsKey;
            ParsekLog.Verbose(WatchWarpCap.Tag, string.Format(ic, "watch warp cap next piece rec={0} next={1}",
                rec.RecordingId, found >= 0 && found < committed.Count && committed[found] != null ? committed[found].RecordingId : "none"));
            return found;
        }

        /// <summary>The highest rate index allowed now, or false when no cap applies (no watched ghost).</summary>
        internal bool TryGetAllowedRateIndex(IList<float> rates, out int allowed, out WatchWarpCapWindow window, out Recording rec)
        {
            allowed = rates != null && rates.Count > 0 ? rates.Count - 1 : 0;
            if (!TryGetWindow(out window, out rec))
                return false;
            allowed = WatchWarpCap.AllowedRateIndex(window, rates, ReadFrameBoundRealS());
            return true;
        }

        /// <summary>
        /// Every frame of the flight scene: while a ghost is watched and stock is in rails warp,
        /// a rate above the cap goes down to it at once, with the message. A Rewatch jump owns
        /// the rate while it runs and applies the cap itself (a lowered rate would read to it as
        /// the player's).
        /// </summary>
        internal void Tick()
        {
            TimeWarp tw = TimeWarp.fetch;
            WatchWarpCapWindow window;
            Recording rec;
            if (tw == null || !TryGetWindow(out window, out rec))
            {
                NoteState(null);
                return;
            }
            NoteState(rec.RecordingId + "|" + WatchWarpCap.Describe(WindowStateOnly(window)));
            if (tw.Mode != TimeWarp.Modes.HIGH || RewatchSession.IsJumpRunning || RewatchSession.IsJumpPending)
                return;
            int allowed = WatchWarpCap.AllowedRateIndex(window, tw.warpRates, ReadFrameBoundRealS());
            int current = tw.current_rate_index;
            if (current <= allowed)
            {
                float live = ReadLiveRate();
                if (!WatchWarpCap.ShouldFinishEasedStepDown(live, current, allowed, tw.warpRates))
                    return;
                ParsekLog.Info(WatchWarpCap.Tag, string.Format(ic,
                    "watch warp cap finished an eased step down rate={0}x to={1}x rec={2} vessel=\"{3}\" {4}",
                    live.ToString("0", ic), RateAt(tw.warpRates, current).ToString("0", ic),
                    rec.RecordingId, rec.VesselName, WatchWarpCap.Describe(window)));
                // Stock's own target rung, reached at once (never a rung above it).
                TimeWarp.SetRate(current, true, false);
                return;
            }
            ParsekLog.Info(WatchWarpCap.Tag, string.Format(ic,
                "watch warp cap lowered time warp from={0}x to={1}x rec={2} vessel=\"{3}\" {4}",
                RateAt(tw.warpRates, current).ToString("0", ic), RateAt(tw.warpRates, allowed).ToString("0", ic),
                rec.RecordingId, rec.VesselName, WatchWarpCap.Describe(window)));
            TimeWarp.SetRate(allowed, true, false);
            PostMessage(RateAt(tw.warpRates, allowed), rec.VesselName, window, force: true);
        }

        /// <summary>
        /// A rate request the Harmony side lowered to the cap: logged, and when stock would have
        /// shown its own message for the request (the player's key or button, not Parsek's own
        /// silent steps), the cap's message.
        /// </summary>
        internal void NoteRequestCapped(IList<float> rates, int requested, int allowed, bool postScreenMessage,
            WatchWarpCapWindow window, Recording rec)
        {
            ParsekLog.InfoRateLimited(WatchWarpCap.Tag, "request-capped-" + requested.ToString(ic) + "-" + allowed.ToString(ic),
                string.Format(ic, "watch warp cap refused a request requested={0}x granted={1}x message={2} rec={3} {4}",
                    RateAt(rates, requested).ToString("0", ic), RateAt(rates, allowed).ToString("0", ic), postScreenMessage,
                    rec != null ? rec.RecordingId : "(none)", WatchWarpCap.Describe(window)), 5.0);
            if (postScreenMessage)
                PostMessage(RateAt(rates, allowed), rec != null ? rec.VesselName : null, window, force: false);
        }

        // A message repeats only when its text changes, or after it left the screen.
        private void PostMessage(float rate, string vesselName, WatchWarpCapWindow window, bool force)
        {
            string text = WatchWarpCap.FormatMessage(rate, vesselName, window);
            float now = ReadRealTime();
            if (!force && text == lastMessageText && now - lastMessageRealTime < WatchWarpCap.MessageSeconds)
                return;
            lastMessage = ParsekLog.ReplaceScreenMessage(lastMessage, text, WatchWarpCap.MessageSeconds);
            ParsekLog.Info(WatchWarpCap.Tag, "watch warp cap message posted text=\"" + text + "\" forced=" + (force ? "true" : "false"));
            lastMessageText = text;
            lastMessageRealTime = now;
        }

        // The state line logs a change of what the cap reads, not the countdown to the next stretch.
        private static WatchWarpCapWindow WindowStateOnly(WatchWarpCapWindow w)
        {
            if (w.Now == WatchWarpCapReason.None && w.HasCap)
                w.SecondsToCap = 1.0;
            return w;
        }

        private void NoteState(string key)
        {
            if (key == lastStateKey)
                return;
            ParsekLog.Verbose(WatchWarpCap.Tag, "watch warp cap reads " + (key ?? "no watched ghost")
                + (key != null && cachedIntervals != null ? " stretches=" + cachedIntervals.Count.ToString(ic) : ""));
            lastStateKey = key;
        }

        private List<WatchWarpCapInterval> IntervalsFor(Recording rec, Recording next)
        {
            string key = ShapeKey(rec) + "||" + (next != null ? ShapeKey(next) : "none");
            if (key == cachedKey && cachedIntervals != null)
                return cachedIntervals;
            List<WatchWarpCapMoment> moments = CollectMoments(rec);
            cachedIntervals = WatchWarpCap.BuildIntervals(rec.TrackSections, rec.OrbitSegments, moments, BodyFor);
            double firstUT = WatchWarpCap.FirstStretchUT(cachedIntervals);
            int nextStretches = 0;
            if (next != null)
            {
                List<WatchWarpCapInterval> ahead = WatchWarpCap.BuildIntervals(
                    next.TrackSections, next.OrbitSegments, CollectMoments(next), BodyFor);
                nextStretches = WatchWarpCap.AppendNextPieceIntervals(cachedIntervals, ahead, rec.EndUT);
            }
            cachedKey = key;
            ParsekLog.Info(WatchWarpCap.Tag, string.Format(ic,
                "watch warp cap stretches built rec={0} vessel=\"{1}\" stretches={2} moments={3} sections={4} next={5} nextStretches={6} firstUT={7:F1}",
                rec.RecordingId, rec.VesselName, cachedIntervals.Count - nextStretches, moments.Count,
                rec.TrackSections != null ? rec.TrackSections.Count : 0,
                next != null ? next.RecordingId : "none", nextStretches, firstUT));
            return cachedIntervals;
        }

        private static string ShapeKey(Recording rec)
        {
            return rec.RecordingId + "|" + (rec.TrackSections != null ? rec.TrackSections.Count : 0).ToString(ic)
                + "|" + (rec.OrbitSegments != null ? rec.OrbitSegments.Count : 0).ToString(ic)
                + "|" + (rec.PartEvents != null ? rec.PartEvents.Count : 0).ToString(ic)
                + "|" + rec.EndUT.ToString("R", ic);
        }

        private static List<WatchWarpCapMoment> CollectMoments(Recording rec)
        {
            var moments = new List<WatchWarpCapMoment>();
            RecordingTree tree = !string.IsNullOrEmpty(rec.TreeId) ? RecordingStore.FindCommittedTreeById(rec.TreeId) : null;
            if (tree != null && tree.BranchPoints != null)
            {
                for (int i = 0; i < tree.BranchPoints.Count; i++)
                {
                    BranchPoint bp = tree.BranchPoints[i];
                    if (bp == null || (bp.Id != rec.ParentBranchPointId && bp.Id != rec.ChildBranchPointId))
                        continue;
                    WatchWarpCapReason reason = WatchWarpCap.MomentReasonFor(bp.Type);
                    if (reason != WatchWarpCapReason.None)
                        moments.Add(new WatchWarpCapMoment { UT = bp.UT, Reason = reason });
                }
            }
            if (rec.PartEvents != null)
            {
                for (int i = 0; i < rec.PartEvents.Count; i++)
                {
                    WatchWarpCapReason reason = WatchWarpCap.MomentReasonFor(rec.PartEvents[i].eventType);
                    if (reason != WatchWarpCapReason.None)
                        moments.Add(new WatchWarpCapMoment { UT = rec.PartEvents[i].ut, Reason = reason });
                }
            }
            return moments;
        }

        private WatchWarpCapBody? BodyFor(string name)
        {
            if (string.IsNullOrEmpty(name))
                return null;
            WatchWarpCapBody? known;
            if (bodies.TryGetValue(name, out known))
                return known;
            CelestialBody body = FlightGlobals.GetBodyByName(name);
            WatchWarpCapBody? facts = null;
            if (body != null)
            {
                double groundLine = body.atmosphere ? body.atmosphereDepth
                    : body.pqsController != null ? Math.Max(0.0, body.pqsController.radiusMax - body.pqsController.radius) : 0.0;
                facts = new WatchWarpCapBody
                {
                    Name = body.bodyName,
                    Radius = body.Radius,
                    GravParameter = body.gravParameter,
                    HasAtmosphere = body.atmosphere,
                    AtmosphereDepth = body.atmosphereDepth,
                    LowLineAltitude = Math.Max(groundLine, LowLineFor(body)),
                    GroundLineAltitude = groundLine,
                    Rotates = body.rotates,
                    RotationPeriod = body.rotationPeriod,
                    InitialRotationDegrees = body.initialRotation,
                };
                ParsekLog.Verbose(WatchWarpCap.Tag, string.Format(ic,
                    "watch warp cap body {0}: lowLine={1:F0} m groundLine={2:F0} m atmosphere={3}",
                    body.bodyName, facts.Value.LowLineAltitude, groundLine, body.atmosphere));
            }
            bodies[name] = facts;
            return facts;
        }

        // Stock's own 10,000x altitude line (the pre-mod snapshot, then the live table), else the
        // approach line the recorder splits on.
        private static double LowLineFor(CelestialBody body)
        {
            float stock;
            if (StockWarpAltitudeLimits.TryGetStockLimit(body.name, WatchWarpCap.StockLowLineRateIndex, out stock) && stock > 0f)
                return stock;
            float[] live = body.timeWarpAltitudeLimits;
            if (live != null && live.Length > WatchWarpCap.StockLowLineRateIndex && live[WatchWarpCap.StockLowLineRateIndex] > 0f)
                return live[WatchWarpCap.StockLowLineRateIndex];
            return FlightRecorder.ComputeApproachAltitude(body);
        }

        private static float RateAt(IList<float> rates, int idx)
        {
            if (rates == null || rates.Count == 0) return 1f;
            if (idx < 0) idx = 0;
            if (idx >= rates.Count) idx = rates.Count - 1;
            return rates[idx];
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static float ReadLiveRate()
        {
            return TimeWarp.CurrentRate;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static double ReadFrameBoundRealS()
        {
            double dt = Math.Max(Time.fixedDeltaTime, Time.maximumDeltaTime);
            return dt > 0.0 ? dt : WarpLadder.DefaultTickRealS;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static float ReadRealTime() => Time.realtimeSinceStartup;
    }
}
