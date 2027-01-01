using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.Serialization;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Characterization of <see cref="GhostPlaybackLogic.ApplyPartEvents"/>, written against the
    /// original method before its switch and its frame tail were extracted.
    ///
    /// ApplyPartEvents returns early unless the state holds a live ghost. A headless test cannot build a
    /// GameObject, so the "live" ghost here is an uninitialized GameObject whose native pointer field is
    /// set to a non-zero value: Unity's managed null check reads that pointer and nothing else, so the
    /// method runs past its guard and every arm whose handler stays on managed code for an empty state
    /// runs exactly as it does in game. An arm whose handler reaches a native call ends the call on mono's
    /// refusal, which the transcript records. The fake ghost is only ever compared against null. Unity's
    /// managed null check itself runs on every host; what the Windows .NET Framework host refuses on entry
    /// is a method whose body makes an internal call (<c>SetActive</c>, <c>get_gameObject</c>,
    /// <c>get_transform</c>), and the arm handlers and the visibility refresh hold such calls, as can any
    /// caller the Release JIT inlines one of them into. So every cell that runs those bodies is a
    /// <see cref="UnityEntryFactAttribute"/> (mono, which CI runs, carries it); only the cells that stop at
    /// the early returns, and the walk-finish cells, are plain facts.
    ///
    /// The transcript holds every log line, the rate-limit keys each call touched, the cursor, the
    /// looped-audio cap calls and the deployable transition list after each call.
    /// </summary>
    [Collection("Sequential")]
    public class PartEventApplyCharacterizationTests : IDisposable
    {
        private readonly List<string> transcript = new List<string>();

        public PartEventApplyCharacterizationTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line =>
            {
                if (!line.Contains("[Settings]"))
                    transcript.Add("LOG " + line);
            };
            ParsekLog.VerboseOverrideForTesting = true;
            GhostPlaybackLogic.ResetForTesting();
            GhostPlaybackLogic.EnforceLoopedAudioPlaybackCapOverrideForTesting = s =>
            {
                transcript.Add("CAP enforce");
                return true;
            };
        }

        public void Dispose()
        {
            GhostPlaybackLogic.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ------------------------------------------------------------------
        // Fixtures
        // ------------------------------------------------------------------

        /// <summary>
        /// A GameObject that Unity's managed equality reads as alive: no constructor ran (that is
        /// native), and the cached native pointer is non-zero, which is the first thing
        /// <c>Object.IsNativeObjectAlive</c> checks. Never dereferenced by the cells that hold one
        /// except through calls that end on mono's refusal.
        /// </summary>
        internal static GameObject FakeLiveGhost()
        {
            var go = (GameObject)FormatterServices.GetUninitializedObject(typeof(GameObject));
            FieldInfo ptr = typeof(UnityEngine.Object).GetField(
                "m_CachedPtr", BindingFlags.Instance | BindingFlags.NonPublic);
            ptr.SetValue(go, new IntPtr(1));
            return go;
        }

        private static PartEvent Evt(double ut, PartEventType type, uint pid, float value = 0.5f)
            => new PartEvent
            {
                ut = ut,
                partPersistentId = pid,
                eventType = type,
                partName = "test.part",
                value = value,
                moduleIndex = 0,
            };

        private static MockTrajectory Rec(params PartEvent[] events)
        {
            var rec = new MockTrajectory();
            rec.PartEvents = new List<PartEvent>(events);
            return rec;
        }

        private static string Describe(GhostPlaybackState state)
        {
            string transitions = state.activeDeployableTransitions == null
                ? "null"
                : state.activeDeployableTransitions.Count.ToString(CultureInfo.InvariantCulture);
            string logical = state.logicalPartIds == null
                ? "null"
                : state.logicalPartIds.Count.ToString(CultureInfo.InvariantCulture);
            return "cursor=" + state.partEventIndex.ToString(CultureInfo.InvariantCulture)
                + " transitions=" + transitions + " logical=" + logical;
        }

        // Todo FAR-GHOST-KEEPS-DROPPED-STAGES: in the reduced tier only a frame where a part leaves
        // (or joins) runs the walk.
        [Fact]
        public void PartsChangeDue_OnlyOnceADropIsReached_AndNotAfterTheWalkPassedIt()
        {
            var rec = Rec(Evt(10, PartEventType.EngineIgnited, 1), Evt(20, PartEventType.Decoupled, 2),
                Evt(25, PartEventType.EngineThrottle, 1), Evt(30, PartEventType.FairingJettisoned, 3));
            var state = new GhostPlaybackState { ghost = FakeLiveGhost() };
            Assert.False(GhostPlaybackEngine.IsPartsChangeFrame(rec, state, 15));
            Assert.True(GhostPlaybackEngine.IsPartsChangeFrame(rec, state, 20));
            state.anchorRetiredThisFrame = true;
            Assert.False(GhostPlaybackEngine.IsPartsChangeFrame(rec, state, 20));
            state.anchorRetiredThisFrame = false;

            state.partEventIndex = 2;
            Assert.False(GhostPlaybackEngine.IsPartsChangeFrame(rec, state, 29));
            Assert.True(GhostPlaybackEngine.IsPartsChangeFrame(rec, state, 31));
            state.partEventIndex = 4;
            Assert.False(GhostPlaybackEngine.IsPartsChangeFrame(rec, state, 99));

            // The next cycle, and another recording's events on the same state.
            state.partEventIndex = 0;
            Assert.True(GhostPlaybackEngine.IsPartsChangeFrame(rec, state, 21));
            Assert.False(GhostPlaybackEngine.IsPartsChangeFrame(Rec(Evt(10, PartEventType.LightOn, 1)), state, 21));
        }

        // A cut states a dropped stage's engine as burning again at the start of the later piece. The
        // part is gone by then; its sound hangs on the camera pivot and would play all the same.
        [UnityEntryFact]
        public void AnIgnitionOnAPartThatLeft_LightsNothing()
        {
            var gone = new AudioGhostInfo { partPersistentId = 1 };
            var aboard = new AudioGhostInfo { partPersistentId = 2 };
            var state = new GhostPlaybackState
            {
                ghost = FakeLiveGhost(),
                audioMuted = true,
                logicalPartIds = new HashSet<uint> { 2, 3 },
                audioInfos = new Dictionary<ulong, AudioGhostInfo>
                {
                    [FlightRecorder.EncodeEngineKey(1, 0)] = gone,
                    [FlightRecorder.EncodeEngineKey(2, 0)] = aboard,
                },
            };
            PartEvent Burn(uint pid, PartEventType type, float value)
            {
                PartEvent evt = Evt(10, type, pid);
                evt.value = value;
                return evt;
            }
            var rec = Rec(Burn(1, PartEventType.EngineIgnited, 1f), Burn(1, PartEventType.EngineThrottle, 0.5f),
                Burn(2, PartEventType.EngineIgnited, 1f));

            GhostPlaybackLogic.ApplyPartEvents(0, rec, 11, state);

            Assert.Equal(3, state.partEventIndex);
            Assert.Equal(0f, gone.currentPower);
            Assert.Equal(1f, aboard.currentPower);
        }

        [Theory]
        [InlineData(1u, 1f, true)]
        [InlineData(1u, 0f, false)]
        [InlineData(2u, 1f, false)]
        public void IsFiringOnAPartThatLeft_OnlyAFiringPartTheGhostNoLongerHas(uint pid, float power, bool expected)
        {
            var state = new GhostPlaybackState { logicalPartIds = new HashSet<uint> { 2 } };
            Assert.Equal(expected, GhostPlaybackLogic.IsFiringOnAPartThatLeft(state, pid, power));
            Assert.False(GhostPlaybackLogic.IsFiringOnAPartThatLeft(new GhostPlaybackState(), pid, power));
        }

        private static readonly MethodInfo FrameVisuals = typeof(GhostPlaybackEngine).GetMethod(
            "ApplyFrameVisuals", BindingFlags.Instance | BindingFlags.NonPublic);

        // Red before the fix: the skipped walk left the cursor at 0 and the dropped stage drawn.
        [UnityEntryFact]
        public void ReducedTierFrame_WalksTheEventsWhenAStageDrops_AndOnlyThen()
        {
            var rec = Rec(Evt(10, PartEventType.EngineIgnited, 1), Evt(20, PartEventType.Decoupled, 2));
            var state = new GhostPlaybackState { ghost = FakeLiveGhost() };
            Assert.Equal(0, ReducedTierFrame(rec, state, 15));
            Assert.Equal(0, state.partEventIndex);
            Assert.Equal(1, ReducedTierFrame(rec, state, 20));
        }

        // How many walks of the part events the frame started (the headless ghost refuses to finish one
        // that hides a part, so the cursor alone does not tell).
        private static int ReducedTierFrame(IPlaybackTrajectory rec, GhostPlaybackState state, double ut)
        {
            var harmony = new HarmonyLib.Harmony("parsek.tests.reduced-tier-walk");
            walks = 0;
            harmony.Patch(typeof(GhostPlaybackEngine).GetMethod("ApplyPartStateForFrame",
                    BindingFlags.Static | BindingFlags.NonPublic),
                prefix: new HarmonyLib.HarmonyMethod(typeof(PartEventApplyCharacterizationTests).GetMethod(
                    nameof(CountWalk), BindingFlags.Static | BindingFlags.NonPublic)));
            try
            {
                // The FX teardown that follows the walk needs a running game.
                Record.Exception(() => FrameVisuals.Invoke(new GhostPlaybackEngine(null),
                    new object[] { 0, rec, state, ut, 1f, true, true, true }));
            }
            finally
            {
                harmony.UnpatchAll("parsek.tests.reduced-tier-walk");
            }
            Assert.False(lateEffects);
            return walks;
        }

        private static int walks;
        private static bool lateEffects;
        private static bool CountWalk(bool allowTransientEffects)
        {
            walks++;
            lateEffects = allowTransientEffects;
            return false;
        }

        private void Apply(
            string label, int recIdx, IPlaybackTrajectory rec, double ut, GhostPlaybackState state,
            bool allowTransientEffects = true)
        {
            ParsekLog.ResetRateLimitsForTesting();
            transcript.Add("CALL " + label + " #" + recIdx.ToString(CultureInfo.InvariantCulture)
                + " ut=" + ut.ToString("R", CultureInfo.InvariantCulture)
                + " transient=" + allowTransientEffects + " " + Describe(state));
            try
            {
                GhostPlaybackLogic.ApplyPartEvents(recIdx, rec, ut, state, allowTransientEffects);
                transcript.Add("RET " + Describe(state));
            }
            catch (Exception ex) when (IsHeadlessUnityRefusal(ex))
            {
                transcript.Add("RET unity-native-refused " + Describe(state));
            }
            transcript.Add("KEYS " + string.Join(" | ", RateLimitKeys()));
        }

        // The rate-limit keys this call touched (the store is reset before each call), sorted.
        private static List<string> RateLimitKeys()
        {
            PropertyInfo prop = typeof(ParsekLog).GetProperty(
                "rateLimitStateByKey", BindingFlags.Static | BindingFlags.NonPublic);
            var dict = (System.Collections.IDictionary)prop.GetValue(null);
            var keys = new List<string>();
            foreach (object k in dict.Keys)
                keys.Add(k.ToString());
            keys.Sort(StringComparer.Ordinal);
            return keys;
        }

        private static bool IsHeadlessUnityRefusal(Exception ex)
            => ex is MissingMethodException || ex is SecurityException || ex is MethodAccessException;

        private static readonly Regex NumberPattern = new Regex(
            @"-?\d+(\.\d+)?(E[+-]?\d+)?", RegexOptions.CultureInvariant);

        // Every number becomes the hex of its double bits, so runtime "R" formatting cannot move the
        // digest while a changed value still does.
        private static string Canonical(string text)
            => NumberPattern.Replace(text, m =>
            {
                double v = double.Parse(m.Value, NumberStyles.Float, CultureInfo.InvariantCulture);
                return BitConverter.DoubleToInt64Bits(v).ToString("X16", CultureInfo.InvariantCulture);
            });

        private static string Fnv1a64(string s)
        {
            ulong h = 14695981039346656037UL;
            byte[] bytes = Encoding.UTF8.GetBytes(s);
            for (int i = 0; i < bytes.Length; i++)
            {
                h ^= bytes[i];
                h *= 1099511628211UL;
            }
            return h.ToString("X16", CultureInfo.InvariantCulture);
        }

        private void AssertGolden(string expectedDigest, int expectedLines)
        {
            string text = string.Join("\n", transcript);
            string actual = "digest=" + Fnv1a64(Canonical(text)) + " lines=" + transcript.Count;
            string expected = "digest=" + expectedDigest + " lines=" + expectedLines;
            Assert.True(expected == actual, "golden mismatch\nexpected " + expected + "\nactual   " + actual
                + "\n--- transcript ---\n" + text);
        }

        private void AssertTranscript(params string[] expected)
        {
            string text = string.Join("\n", transcript);
            Assert.True(string.Join("\n", expected) == text,
                "transcript mismatch\n--- expected ---\n" + string.Join("\n", expected)
                + "\n--- actual ---\n" + text);
        }

        // ------------------------------------------------------------------
        // Early returns (no live ghost needed)
        // ------------------------------------------------------------------

        [Fact]
        public void NoEvents_ReturnsBeforeTheGhostCheck_AndRunsNoFrameTail()
        {
            // A queued deployable transition the frame tail would drop: it survives, so the tail never ran.
            var state = new GhostPlaybackState
            {
                activeDeployableTransitions = new List<DeployableGhostInfo> { null },
            };
            var nullList = new MockTrajectory { PartEvents = null };

            Apply("null-list", 3, nullList, 100.0, state);
            Apply("empty-list", 3, Rec(), 100.0, state);

            AssertTranscript(
                "CALL null-list #3 ut=100 transient=True cursor=0 transitions=1 logical=null",
                "RET cursor=0 transitions=1 logical=null",
                "KEYS ",
                "CALL empty-list #3 ut=100 transient=True cursor=0 transitions=1 logical=null",
                "RET cursor=0 transitions=1 logical=null",
                "KEYS ");
        }

        [Fact]
        public void NullGhost_LogsUnderTheRecordingKey_AndKeepsTheCursor()
        {
            var state = new GhostPlaybackState
            {
                activeDeployableTransitions = new List<DeployableGhostInfo> { null },
            };
            var rec = Rec(Evt(10.0, PartEventType.Docked, 100000u));

            Apply("null-ghost", 7, rec, 100.0, state);

            AssertTranscript(
                "CALL null-ghost #7 ut=100 transient=True cursor=0 transitions=1 logical=null",
                "LOG [Parsek][VERBOSE][Flight] ApplyPartEvents: ghost is null for recording #7",
                "RET cursor=0 transitions=1 logical=null",
                "KEYS Flight|apply-part-events-null-ghost-7");
        }

        // ------------------------------------------------------------------
        // Live ghost: the cursor walk and the frame tail
        // ------------------------------------------------------------------

        [UnityEntryFact]
        public void CursorWalk_ConsumesEventsAtOrBeforeUT_StopsAtTheFirstLaterOne_AndRunsTheTailEveryCall()
        {
            var state = new GhostPlaybackState { ghost = FakeLiveGhost() };
            // Docked (default arm) and the two parachute arms stay on managed code with an empty state.
            // The 40 s event sits before the 30 s one: the walk stops at 40 and never reaches 30 until
            // the clock passes 40.
            var rec = Rec(
                Evt(10.0, PartEventType.Docked, 100000u),
                Evt(20.0, PartEventType.ParachuteCut, 101111u),
                Evt(20.0, PartEventType.ParachuteCut, 102222u),
                Evt(20.0, PartEventType.Undocked, 100000u),
                Evt(40.0, PartEventType.ParachuteRepacked, 101111u),
                Evt(30.0, PartEventType.Docked, 103333u));

            state.activeDeployableTransitions = new List<DeployableGhostInfo> { null };
            Apply("before-first", 5, rec, 5.0, state);
            state.activeDeployableTransitions = new List<DeployableGhostInfo> { null };
            Apply("at-twenty", 5, rec, 20.0, state);
            Apply("caught-up", 5, rec, 35.0, state);
            Apply("past-all", 5, rec, 50.0, state);
            Apply("again", 5, rec, 60.0, state);

            AssertTranscript(
                "CALL before-first #5 ut=5 transient=True cursor=0 transitions=1 logical=null",
                "RET cursor=0 transitions=0 logical=null",
                "KEYS ",
                "CALL at-twenty #5 ut=20 transient=True cursor=0 transitions=1 logical=null",
                "LOG [Parsek][VERBOSE][Flight] Applied 4 part events for ghost #5 (evtIdx now 4)",
                "LOG [Parsek][VERBOSE][GhostPartEvents] apply family=Docked surface=visibility rec=5 pid=100000 applied=0 skipped=1 reason=unhandled-event-type",
                "LOG [Parsek][VERBOSE][GhostPartEvents] apply family=ParachuteCut surface=parachute rec=5 pid=101111 applied=0 skipped=2 reason=no-family-state",
                "LOG [Parsek][VERBOSE][GhostPartEvents] apply family=Undocked surface=visibility rec=5 pid=100000 applied=0 skipped=1 reason=unhandled-event-type",
                "RET cursor=4 transitions=0 logical=null",
                "KEYS Flight|part-events-5",
                "CALL caught-up #5 ut=35 transient=True cursor=4 transitions=0 logical=null",
                "RET cursor=4 transitions=0 logical=null",
                "KEYS ",
                "CALL past-all #5 ut=50 transient=True cursor=4 transitions=0 logical=null",
                "LOG [Parsek][VERBOSE][Flight] Applied 2 part events for ghost #5 (evtIdx now 6)",
                "LOG [Parsek][VERBOSE][GhostPartEvents] apply family=ParachuteRepacked surface=parachute rec=5 pid=101111 applied=0 skipped=1 reason=no-family-state",
                "LOG [Parsek][VERBOSE][GhostPartEvents] apply family=Docked surface=visibility rec=5 pid=103333 applied=0 skipped=1 reason=unhandled-event-type",
                "RET cursor=6 transitions=0 logical=null",
                "KEYS Flight|part-events-5",
                "CALL again #5 ut=60 transient=True cursor=6 transitions=0 logical=null",
                "RET cursor=6 transitions=0 logical=null",
                "KEYS ");
        }

        [UnityEntryFact]
        public void EngineAudioTouched_EnforcesTheLoopedAudioCapOnce_AfterTheWalk()
        {
            const uint pid = 100000u;
            var state = new GhostPlaybackState
            {
                ghost = FakeLiveGhost(),
                audioMuted = true,
                audioInfos = new Dictionary<ulong, AudioGhostInfo>
                {
                    { FlightRecorder.EncodeEngineKey(pid, 0), new AudioGhostInfo { partPersistentId = pid } },
                },
            };
            var rec = Rec(
                Evt(10.0, PartEventType.EngineIgnited, pid, 0.75f),
                Evt(11.0, PartEventType.EngineThrottle, pid, 0.25f),
                Evt(12.0, PartEventType.EngineShutdown, pid, 0f));

            Apply("engine", 2, rec, 12.0, state);

            Assert.Equal(0f, state.audioInfos[FlightRecorder.EncodeEngineKey(pid, 0)].currentPower);
            AssertTranscript(
                "CALL engine #2 ut=12 transient=True cursor=0 transitions=null logical=null",
                "CAP enforce",
                "LOG [Parsek][VERBOSE][Flight] Applied 3 part events for ghost #2 (evtIdx now 3)",
                "LOG [Parsek][VERBOSE][GhostPartEvents] apply family=EngineIgnited surface=engine-fx rec=2 pid=100000 applied=0 skipped=1 reason=no-family-state",
                "LOG [Parsek][VERBOSE][GhostPartEvents] apply family=EngineIgnited surface=engine-audio rec=2 pid=100000 applied=1 skipped=0 reason=applied",
                "LOG [Parsek][VERBOSE][GhostPartEvents] apply family=EngineThrottle surface=engine-fx rec=2 pid=100000 applied=0 skipped=1 reason=no-family-state",
                "LOG [Parsek][VERBOSE][GhostPartEvents] apply family=EngineThrottle surface=engine-audio rec=2 pid=100000 applied=1 skipped=0 reason=applied",
                "LOG [Parsek][VERBOSE][GhostPartEvents] apply family=EngineShutdown surface=engine-fx rec=2 pid=100000 applied=0 skipped=1 reason=no-family-state",
                "LOG [Parsek][VERBOSE][GhostPartEvents] apply family=EngineShutdown surface=engine-audio rec=2 pid=100000 applied=1 skipped=0 reason=applied",
                "RET cursor=3 transitions=null logical=null",
                "KEYS Flight|part-events-2 | GhostPartEvents|apply-2-EngineThrottle-engine-audio"
                    + " | GhostPartEvents|apply-2-EngineThrottle-engine-fx");
        }

        /// <summary>
        /// Every PartEventType member, one event each, on a fresh state with a live ghost and an
        /// empty part set. Pins which family and surface each arm tallies, the outcome each handler
        /// reports for a ghost that carries nothing, the arms that reach a native call (recorded as a
        /// refusal), and the aggregate line, run once with transient effects on and once off.
        /// </summary>
        [UnityEntryFact]
        public void EveryFamily_OneEventOnAnEmptyLiveGhost_TalliesItsArm()
        {
            foreach (bool transient in new[] { true, false })
            {
                foreach (PartEventType family in Enum.GetValues(typeof(PartEventType)))
                {
                    // Members past the digest's measurement are pinned by their own cells below,
                    // so the digest stays the one the mono host measured.
                    if (PinnedApartFromTheDigest.Contains(family)) continue;
                    var state = new GhostPlaybackState
                    {
                        ghost = FakeLiveGhost(),
                        logicalPartIds = new HashSet<uint> { 100000u, 101111u },
                    };
                    var rec = Rec(Evt(100.0, family, 100000u, 0.5f));
                    Apply(family.ToString(), 9, rec, 100.0, state, transient);
                }
            }

            // The transient Decoupled arm logs one DecoupleFx decision ("Joint break draws nothing",
            // reason=no-snapshot: the fake ghost carries no snapshot) before the native refusal.
            // The EvaJetpackThrustStarted arm logs one "EVA jetpack puff burst skipped" line in each
            // pass (a thrust start edge with the pack stowed, todo GHOST-EVA-JETPACK-PUFFS-INVISIBLE).
            AssertGolden("79DB605CB42A6191", 449);
        }

        private static readonly HashSet<PartEventType> PinnedApartFromTheDigest =
            new HashSet<PartEventType>
            {
                PartEventType.RCSNozzles, PartEventType.ModuleSpinStarted, PartEventType.ModuleSpinStopped,
                PartEventType.ModuleClipPlayed, PartEventType.ModulePoseSet,
                PartEventType.RoboticSpinRate, PartEventType.DockedEndSwitched,
                PartEventType.EvaMotionChanged, PartEventType.PartRepainted, PartEventType.DeployLimitSet,
                PartEventType.KerbalHelmetSet, PartEventType.ConvertersChanged,
                PartEventType.DrainValveOpened, PartEventType.DrainValveClosed,
            };

        /// <summary>ConvertersChanged (59) is read by the no-change check of a visit and drawn by nothing.</summary>
        [UnityEntryFact]
        public void ConvertersChanged_IsNotDrawn()
        {
            var tally = new GhostPartEventApplyTally();
            bool visibilityChanged = false, needsReentryMeshRebuild = false, audioPowerTouched = false;
            GhostPlaybackLogic.ApplyOnePartEvent(
                tally, new GhostPlaybackState(), null, null, null,
                Evt(10.0, PartEventType.ConvertersChanged, 100000u, 3f), 10.0, true,
                ref visibilityChanged, ref needsReentryMeshRebuild, ref audioPowerTouched);
            string line = Assert.Single(Rendered(tally, 9));
            Assert.Contains("surface=converter-loop", line);
            Assert.Contains("reason=ignored-recorded-signal", line);
            Assert.False(visibilityChanged);
        }

        /// <summary>The rotor speed (54) and the arm that changes ends (55) go to the robotic surface.</summary>
        [UnityEntryFact]
        public void InfernalRobotics_OneEventOnAGhostWithoutItsParts_TalliesTheRoboticSurface()
        {
            var tally = new GhostPartEventApplyTally();
            var state = new GhostPlaybackState();
            bool visibilityChanged = false, needsReentryMeshRebuild = false, audioPowerTouched = false;
            foreach (PartEventType type in new[] { PartEventType.RoboticSpinRate, PartEventType.DockedEndSwitched })
                GhostPlaybackLogic.ApplyOnePartEvent(
                    tally, state, null, null, null, Evt(10.0, type, 100000u, 1f), 10.0, true,
                    ref visibilityChanged, ref needsReentryMeshRebuild, ref audioPowerTouched);

            List<string> lines = Rendered(tally, 9);
            Assert.Equal(2, lines.Count);
            Assert.All(lines, l => Assert.Contains("surface=" + "robotic", l));
            Assert.All(lines, l => Assert.Contains("reason=no-family-state", l));
            Assert.False(visibilityChanged);
        }

        /// <summary>
        /// RCSNozzles (48): the RCS arm, on a ghost with no RCS state, reports no-family-state on
        /// the rcs-fx surface and, as a per-frame family, takes a rate-limit key, with transient
        /// effects on and off.
        /// </summary>
        [UnityEntryFact]
        public void RcsNozzles_OneEventOnAnEmptyLiveGhost_TalliesTheRcsArm()
        {
            foreach (bool transient in new[] { true, false })
            {
                var state = new GhostPlaybackState
                {
                    ghost = FakeLiveGhost(),
                    logicalPartIds = new HashSet<uint> { 100000u, 101111u },
                };
                Apply("RCSNozzles", 9, Rec(Evt(100.0, PartEventType.RCSNozzles, 100000u, 5f)), 100.0, state, transient);
            }

            var expected = new List<string>();
            foreach (string transient in new[] { "True", "False" })
            {
                expected.Add("CALL RCSNozzles #9 ut=100 transient=" + transient + " cursor=0 transitions=null logical=2");
                expected.Add("LOG [Parsek][VERBOSE][Flight] Applied 1 part events for ghost #9 (evtIdx now 1)");
                expected.Add("LOG [Parsek][VERBOSE][GhostPartEvents] apply family=RCSNozzles surface=rcs-fx rec=9 pid=100000 applied=0 skipped=1 reason=no-family-state");
                expected.Add("RET cursor=1 transitions=null logical=2");
                expected.Add("KEYS Flight|part-events-9 | GhostPartEvents|apply-9-RCSNozzles-rcs-fx");
            }
            AssertTranscript(expected.ToArray());
        }

        /// <summary>The mod spin pair (49, 50), the mod clip (51) and the mod pose (52), on a ghost with
        /// nothing to move, report no-family-state on their own surfaces; a kerbal's motion (53) is left
        /// to the animator that draws it every frame.</summary>
        [UnityEntryFact]
        public void ModuleMotion_OneEventOnAnEmptyLiveGhost_TalliesItsOwnArm()
        {
            var expected = new List<string>();
            foreach (PartEventType type in new[]
            {
                PartEventType.ModuleSpinStarted, PartEventType.ModuleSpinStopped, PartEventType.ModuleClipPlayed,
                PartEventType.ModulePoseSet, PartEventType.EvaMotionChanged, PartEventType.PartRepainted,
                PartEventType.DeployLimitSet, PartEventType.KerbalHelmetSet,
                PartEventType.DrainValveOpened, PartEventType.DrainValveClosed,
            })
            {
                string surface = type == PartEventType.EvaMotionChanged || type == PartEventType.KerbalHelmetSet ? "eva"
                    : type == PartEventType.PartRepainted ? "paint"
                    : type == PartEventType.DeployLimitSet ? "deployable"
                    : DrainValveEvents.IsEvent(type) ? "drain-valve"
                    : type == PartEventType.ModulePoseSet ? "module-pose"
                    : type == PartEventType.ModuleClipPlayed ? "module-clip" : "module-spin";
                var state = new GhostPlaybackState
                {
                    ghost = FakeLiveGhost(),
                    logicalPartIds = new HashSet<uint> { 100000u, 101111u },
                };
                Apply(type.ToString(), 9, Rec(Evt(100.0, type, 100000u, 1f)), 100.0, state);
                expected.Add("CALL " + type + " #9 ut=100 transient=True cursor=0 transitions=null logical=2");
                expected.Add("LOG [Parsek][VERBOSE][Flight] Applied 1 part events for ghost #9 (evtIdx now 1)");
                expected.Add("LOG [Parsek][VERBOSE][GhostPartEvents] apply family=" + type
                    + " surface=" + surface + " rec=9 pid=100000 applied=0 skipped=1 reason="
                    + (type == PartEventType.EvaMotionChanged ? "deferred-to-driver" : "no-family-state"));
                expected.Add("RET cursor=1 transitions=null logical=2");
                expected.Add("KEYS Flight|part-events-9");
            }
            AssertTranscript(expected.ToArray());
        }

        // ------------------------------------------------------------------
        // The extracted units, driven directly
        // ------------------------------------------------------------------

        private static List<string> Rendered(GhostPartEventApplyTally tally, int recIdx)
        {
            List<string> lines = tally.RenderLines(recIdx);
            lines.Sort(StringComparer.Ordinal);
            return lines;
        }

        [UnityEntryFact]
        public void ApplyOnePartEvent_UnhandledType_TalliesTheVisibilitySurface_AndLeavesTheFlags()
        {
            var tally = new GhostPartEventApplyTally();
            var state = new GhostPlaybackState();
            bool visibilityChanged = true, needsReentryMeshRebuild = false, audioPowerTouched = false;

            foreach (PartEventType type in new[] { PartEventType.Docked, PartEventType.Undocked, (PartEventType)9977 })
            {
                GhostPlaybackLogic.ApplyOnePartEvent(
                    tally, state, null, null, null, Evt(10.0, type, 100000u), 10.0, true,
                    ref visibilityChanged, ref needsReentryMeshRebuild, ref audioPowerTouched);
            }

            Assert.True(visibilityChanged);
            Assert.False(needsReentryMeshRebuild);
            Assert.False(audioPowerTouched);
            Assert.Equal(new List<string>
            {
                "apply family=9977 surface=visibility rec=4 pid=100000 applied=0 skipped=1 reason=unhandled-event-type",
                "apply family=Docked surface=visibility rec=4 pid=100000 applied=0 skipped=1 reason=unhandled-event-type",
                "apply family=Undocked surface=visibility rec=4 pid=100000 applied=0 skipped=1 reason=unhandled-event-type",
            }, Rendered(tally, 4));
            Assert.Empty(transcript);
        }

        [UnityEntryFact]
        public void ApplyOnePartEvent_InventoryPlaced_AddsToTheLogicalParts_AndMarksVisibility()
        {
            var tally = new GhostPartEventApplyTally();
            var state = new GhostPlaybackState();
            var logical = new HashSet<uint>();
            bool visibilityChanged = false, needsReentryMeshRebuild = false, audioPowerTouched = false;

            GhostPlaybackLogic.ApplyOnePartEvent(
                tally, state, null, logical, null, Evt(10.0, PartEventType.InventoryPartPlaced, 101111u),
                10.0, true, ref visibilityChanged, ref needsReentryMeshRebuild, ref audioPowerTouched);
            GhostPlaybackLogic.ApplyOnePartEvent(
                tally, state, null, logical, null, Evt(11.0, PartEventType.InventoryPartPlaced, 102222u),
                11.0, true, ref visibilityChanged, ref needsReentryMeshRebuild, ref audioPowerTouched);

            Assert.Equal(new[] { 101111u, 102222u }, new List<uint>(logical));
            Assert.True(visibilityChanged);
            Assert.False(needsReentryMeshRebuild);
            Assert.False(audioPowerTouched);
            Assert.Equal(new List<string>
            {
                "apply family=InventoryPartPlaced surface=inventory rec=1 pid=101111 applied=0 skipped=2 reason=no-info-for-part",
            }, Rendered(tally, 1));
        }

        [UnityEntryFact]
        public void ApplyOnePartEvent_EngineWithTrackedAudio_SetsAudioPowerTouched_AndTalliesBothSurfaces()
        {
            const uint pid = 100000u;
            var tally = new GhostPartEventApplyTally();
            var state = new GhostPlaybackState
            {
                audioMuted = true,
                audioInfos = new Dictionary<ulong, AudioGhostInfo>
                {
                    { FlightRecorder.EncodeEngineKey(pid, 0), new AudioGhostInfo { partPersistentId = pid } },
                },
            };
            bool visibilityChanged = false, needsReentryMeshRebuild = false, audioPowerTouched = false;

            GhostPlaybackLogic.ApplyOnePartEvent(
                tally, state, null, null, null, Evt(10.0, PartEventType.EngineIgnited, pid, 0.75f),
                10.0, true, ref visibilityChanged, ref needsReentryMeshRebuild, ref audioPowerTouched);

            Assert.True(audioPowerTouched);
            Assert.False(visibilityChanged);
            Assert.Equal(0.75f, state.audioInfos[FlightRecorder.EncodeEngineKey(pid, 0)].currentPower);
            Assert.Equal(new List<string>
            {
                "apply family=EngineIgnited surface=engine-audio rec=0 pid=100000 applied=1 skipped=0 reason=applied",
                "apply family=EngineIgnited surface=engine-fx rec=0 pid=100000 applied=0 skipped=1 reason=no-family-state",
            }, Rendered(tally, 0));
            // The cap is the walk's job (FinishPartEventWalk), never the arm's.
            Assert.DoesNotContain("CAP enforce", transcript);
        }

        [Fact]
        public void FinishPartEventWalk_AdvancesTheCursor_CapsAudio_ThenLogsTheAggregateAndEachFamily()
        {
            var state = new GhostPlaybackState { partEventIndex = 2 };
            var tally = new GhostPartEventApplyTally();
            tally.Record(PartEventType.Docked, GhostPartEventSurface.Visibility, 100000u,
                GhostPartEventOutcome.UnhandledEventType);

            GhostPlaybackLogic.FinishPartEventWalk(6, state, 5, true, tally);

            Assert.Equal(5, state.partEventIndex);
            AssertTranscript(
                "CAP enforce",
                "LOG [Parsek][VERBOSE][Flight] Applied 3 part events for ghost #6 (evtIdx now 5)",
                "LOG [Parsek][VERBOSE][GhostPartEvents] apply family=Docked surface=visibility rec=6 pid=100000 applied=0 skipped=1 reason=unhandled-event-type");
            Assert.Equal(new List<string> { "Flight|part-events-6" }, RateLimitKeys());
        }

        [Fact]
        public void FinishPartEventWalk_NothingConsumed_WritesNoLine_AndNoCap()
        {
            var state = new GhostPlaybackState { partEventIndex = 4 };

            GhostPlaybackLogic.FinishPartEventWalk(6, state, 4, false, null);

            Assert.Equal(4, state.partEventIndex);
            Assert.Empty(transcript);
            Assert.Empty(RateLimitKeys());
        }

        [UnityEntryFact]
        public void RefreshGhostAfterPartVisibilityChange_KeepsAnEarlierRebuildRequest_AndAddsNoneOfItsOwn()
        {
            // No compound parts and no live ghost: neither compound pass reports a change, so the
            // request comes only from the walk, and the pivot pass returns on the null ghost.
            var state = new GhostPlaybackState();

            bool rebuild = false;
            GhostPlaybackLogic.RefreshGhostAfterPartVisibilityChange(state, null, ref rebuild);
            Assert.False(rebuild);

            rebuild = true;
            GhostPlaybackLogic.RefreshGhostAfterPartVisibilityChange(state, null, ref rebuild);
            Assert.True(rebuild);
            Assert.Empty(transcript);
        }
    }
}
