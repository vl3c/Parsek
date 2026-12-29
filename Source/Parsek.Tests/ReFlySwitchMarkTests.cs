using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using HarmonyLib;
using KSP.UI.Screens.Mapview.MapContextMenuOptions;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The mark on the stock switch controls the Re-Fly switch block refuses (rewind design
    /// 6.11 "Switching during a session", plan item 22 / S5-G7): the map menu's Switch To, the
    /// Tracking Station's Fly and the Space Center marker's Fly are greyed with the reason, on
    /// the predicate the click-block reads.
    /// </summary>
    [Collection("Sequential")]
    public class ReFlySwitchMarkTests : IDisposable
    {
        private const string Reason = "Not available during a Re-Fly";

        private readonly List<string> logLines = new List<string>();

        public ReFlySwitchMarkTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            ReFlySwitchGate.ResetForTesting();
        }

        public void Dispose()
        {
            ReFlySwitchGate.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        private static Recording Rec(string id, uint pid, string eva = null)
        {
            return new Recording
            {
                RecordingId = id, VesselPersistentId = pid, EvaCrewName = eva, TreeId = "tree-1",
            };
        }

        // P (vessel 100) is re-flown; it dropped a probe (200) and put Jeb (300) out on EVA.
        private static void InstallSession()
        {
            var tree = new RecordingTree { Id = "tree-1" };
            foreach (Recording r in new[]
                { Rec("P", 100u), Rec("P2", 100u), Rec("D", 200u), Rec("V", 100u), Rec("K", 300u, "Jeb") })
                tree.Recordings[r.RecordingId] = r;
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "bp-split", Type = BranchPointType.JointBreak,
                ParentRecordingIds = new List<string> { "P" },
                ChildRecordingIds = new List<string> { "P2", "D" },
            });
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "bp-eva", Type = BranchPointType.EVA,
                ParentRecordingIds = new List<string> { "P2" },
                ChildRecordingIds = new List<string> { "V", "K" },
            });
            var marker = new ReFlySessionMarker
                { SessionId = "sess-1", TreeId = "tree-1", ActiveReFlyRecordingId = "P" };
            ReFlySwitchGate.LiveSessionProviderForTesting = () =>
                new ReFlySwitchGate.LiveSession { Marker = marker, Tree = tree };
        }

        private static FocusObject MapEntry(uint pid, DiscoveryLevels level = DiscoveryLevels.Owned)
        {
            var vessel = (Vessel)FormatterServices.GetUninitializedObject(typeof(Vessel));
            // Unity's null test reads the cached native pointer; any value reads as alive.
            typeof(UnityEngine.Object).GetField("m_CachedPtr", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(vessel, new IntPtr(1));
            vessel.persistentId = pid;
            vessel.vesselName = "Ship " + pid;
            FieldInfo info = typeof(Vessel).GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
                .Single(f => f.FieldType == typeof(DiscoveryInfo));
            info.SetValue(vessel, new DiscoveryInfo(vessel, level, double.PositiveInfinity));
            var option = (FocusObject)FormatterServices.GetUninitializedObject(typeof(FocusObject));
            typeof(FocusObject).GetField("vessel", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(option, vessel);
            option.tooltipText = string.Empty;
            return option;
        }

        /// <summary>Stock's own answer (enabled) run through every Parsek postfix on it.</summary>
        private static bool CheckEnabled(FocusObject option)
        {
            bool enabled = true;
            foreach (Type t in typeof(ParsekHarmony).Assembly.GetTypes())
            {
                foreach (HarmonyPatch attr in t.GetCustomAttributes(typeof(HarmonyPatch), false))
                {
                    if (attr.info?.declaringType != typeof(FocusObject) || attr.info.methodName != "OnCheckEnabled")
                        continue;
                    var args = new object[] { option, enabled };
                    t.GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, args);
                    enabled = (bool)args[1];
                }
            }
            return enabled;
        }

        // catches: a live Switch To that does nothing when pressed (S5-G7).
        [Fact]
        public void MapSwitchTo_OnAVesselTheReFlyRefuses_IsGreyedWithTheReason()
        {
            InstallSession();
            FocusObject option = MapEntry(200u);

            Assert.False(CheckEnabled(option));
            Assert.Equal(Reason, option.tooltipText);
            Assert.Equal(Reason, FarWatchShipSafety.ReFlyHoverText); // a greyed Watch says the same
            Assert.Contains(logLines, l => l.Contains("[ReFlySession]")
                && l.Contains("Switch control greyed path=mapSwitchTo target=200"));
            // The mark is polled each frame: the block's own refusal line is the click's alone.
            Assert.DoesNotContain(logLines, l => l.Contains("Switch refused"));
        }

        [Theory]
        [InlineData(100u)] // the re-flown vessel
        [InlineData(300u)] // its own kerbal on EVA
        public void MapSwitchTo_OnTheReFlownVesselOrItsCrew_StaysLive(uint pid)
        {
            InstallSession();
            FocusObject option = MapEntry(pid);

            Assert.True(CheckEnabled(option));
            Assert.Equal(string.Empty, option.tooltipText);
        }

        // An unowned object's entry opens the Tracking Station and switches nothing: the block
        // leaves it alone (the scene exit asks Merge / Discard), so the mark does too.
        [Fact]
        public void MapEntry_OfAnUnownedObject_StaysLive()
        {
            InstallSession();
            Assert.True(CheckEnabled(MapEntry(200u, DiscoveryLevels.Presence)));
        }

        [Fact]
        public void MapSwitchTo_WithoutASession_StaysLive_AndLosesOnlyParseksReason()
        {
            InstallSession();
            FocusObject option = MapEntry(200u);
            Assert.False(CheckEnabled(option));

            ReFlySwitchGate.LiveSessionProviderForTesting = () => new ReFlySwitchGate.LiveSession();
            Assert.True(CheckEnabled(option));
            Assert.Equal(string.Empty, option.tooltipText);

            option.tooltipText = "stock text";
            Assert.True(CheckEnabled(option));
            Assert.Equal("stock text", option.tooltipText);
        }

        private static string PatchSource(string file)
        {
            return SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..", "Source", "Parsek", "Patches", file)));
        }

        // catches: a Fly outside flight left live while its click is refused, or greyed on
        // another predicate than its click-block's. A Re-Fly outlives its flight scene when a
        // save written during it is loaded cold (LoadTimeSweep keeps a valid marker).
        [Fact]
        public void FlyOutsideFlight_IsGreyed_OnTheClickBlocksPredicate()
        {
            string marks = PatchSource("ClaimedVesselDisposalPatches.cs");
            Assert.Contains("ReFlyFlyReason(selected, ReFlySwitchGate.PathTrackingStationFly)", marks);
            Assert.Contains("ReFlyFlyReason(v, ReFlySwitchGate.PathKscMarkerFly)", marks);
            Assert.Contains("ReFlySwitchGate.IsRefused(v.persistentId, ReFlySwitchGate.PathTrackingStationFly)",
                PatchSource("GhostTrackingStationPatch.cs"));
            Assert.Contains("ReFlySwitchGate.IsRefused(v.persistentId, ReFlySwitchGate.PathKscMarkerFly)",
                PatchSource("KscVesselMarkerFlyPatch.cs"));
        }
    }
}
