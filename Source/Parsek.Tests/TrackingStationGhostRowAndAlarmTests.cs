using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using KSP.UI;
using KSP.UI.Screens;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Map icons step 4 (Tracking Station rows, alarm, popup text): the ghost selection
    /// message names an orbit only for an orbiting ghost, a list row click arms the same
    /// popup intent as an icon click, and both stock alarm switches strip the ghosts before
    /// stock's <c>FlightGlobals.Vessels.IndexOf</c> outside FLIGHT.
    /// </summary>
    [Collection("Sequential")]
    public class TrackingStationGhostRowAndAlarmTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public TrackingStationGhostRowAndAlarmTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            GhostTrackingStationSelection.ClearSelectedGhostForTesting();
        }

        public void Dispose()
        {
            GhostTrackingStationSelection.ClearSelectedGhostForTesting();
            ParsekLog.ResetTestOverrides();
        }

        // ----- popup wording -----

        [Fact]
        public void SelectedMessage_Orbiting_NamesTheOrbit_AndDropsTheGhostPrefix()
        {
            string text = GhostTrackingSetVesselPatch.BuildGhostSelectedMessage(
                "Ghost: Kerbal X", Vessel.Situations.ORBITING);

            Assert.Equal("<b>Kerbal X</b> is a ghost: it shows the predicted orbit of a recorded vessel.", text);
        }

        [Theory]
        [InlineData(Vessel.Situations.SUB_ORBITAL)]
        [InlineData(Vessel.Situations.ESCAPING)]
        [InlineData(Vessel.Situations.FLYING)]
        [InlineData(Vessel.Situations.LANDED)]
        [InlineData(Vessel.Situations.SPLASHED)]
        [InlineData(Vessel.Situations.PRELAUNCH)]
        [InlineData(Vessel.Situations.DOCKED)]
        public void SelectedMessage_NotOrbiting_SaysNothingAboutAnOrbit(Vessel.Situations situation)
        {
            string text = GhostTrackingSetVesselPatch.BuildGhostSelectedMessage("Ghost: Hopper", situation);

            Assert.Equal("<b>Hopper</b> is a ghost: it replays a recorded flight.", text);
            Assert.DoesNotContain("orbit", text, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void SelectedMessage_NoName_FallsBackToTheGhostLabel_AndIsPlainAscii()
        {
            string text = GhostTrackingSetVesselPatch.BuildGhostSelectedMessage(null, Vessel.Situations.SUB_ORBITAL);

            Assert.Equal("<b>(ghost)</b> is a ghost: it replays a recorded flight.", text);
            Assert.All(GhostTrackingSetVesselPatch.BuildGhostSelectedMessage("Ghost: X", Vessel.Situations.ORBITING),
                c => Assert.True(c < 128, "non-ASCII character in the message"));
        }

        // ----- row click popup intent -----

        [Fact]
        public void RowClick_NoIntent_Arms()
        {
            Assert.True(GhostTrackingStationSelection.ShouldArmRowClickPopupIntent(365u, 100));
        }

        [Fact]
        public void RowClick_IconClickArmedThisFrame_LeavesTheIconIntent()
        {
            GhostTrackingStationSelection.RememberSetVesselPopupIntent(
                365u, GhostTrackingVesselIconClickPatch.Source, 100);

            Assert.False(GhostTrackingStationSelection.ShouldArmRowClickPopupIntent(365u, 100));

            Assert.True(GhostTrackingStationSelection.ShouldShowPopupForSetVessel(365u, 101, out string source));
            Assert.Equal("vessel icon click", source);
        }

        [Theory]
        [InlineData(365u, 101)] // an icon intent from an earlier frame: a fresh row click re-arms
        [InlineData(366u, 100)] // another ghost's intent on this frame
        public void RowClick_OtherIntent_Arms(uint pid, int frame)
        {
            GhostTrackingStationSelection.RememberSetVesselPopupIntent(
                365u, GhostTrackingVesselIconClickPatch.Source, 100);

            Assert.True(GhostTrackingStationSelection.ShouldArmRowClickPopupIntent(pid, frame));
        }

        [Fact]
        public void RowClick_ZeroPid_NeverArms()
        {
            Assert.False(GhostTrackingStationSelection.ShouldArmRowClickPopupIntent(0u, 100));
        }

        [Fact]
        public void RowClickIntent_OpensThePopupOnTheFollowingSetVessel()
        {
            GhostTrackingStationSelection.RememberSetVesselPopupIntent(
                365u, GhostTrackingRequestVesselPatch.Source, 100);

            Assert.True(GhostTrackingStationSelection.ShouldShowPopupForSetVessel(365u, 101, out string source));
            Assert.Equal("vessel list row click", source);
            Assert.Contains(logLines, l => l.Contains("[GhostMap]")
                && l.Contains("Applied Tracking Station ghost popup intent to SetVessel")
                && l.Contains("source=vessel list row click"));
        }

        [Theory]
        [InlineData("ghost:365:before-end", 365u, true)]
        [InlineData("ghost:365:endpoint", 365u, true)]
        [InlineData("ghost:365:before-end", 36u, false)]
        [InlineData("ghost:36:before-end", 365u, false)]
        [InlineData("recording:rec-1:before-end", 365u, false)]
        [InlineData(null, 365u, false)]
        [InlineData("ghost:0:before-end", 0u, false)]
        public void PopupKey_NamesOnlyItsOwnGhost(string key, uint pid, bool expected)
        {
            Assert.Equal(expected, ParsekTrackingStation.IsGhostPopupKeyForGhost(key, pid));
        }

        [Fact]
        public void RowAndIconPatches_TargetTheStockClickPath()
        {
            // Decompiled KSP 1.12.5: ConstructUIList binds each row's TrackingStationWidget
            // click handler to RequestVessel; onVesselIconClick calls RequestVessel too.
            Assert.NotNull(AccessTools.Method(typeof(SpaceTracking), "RequestVessel", new[] { typeof(Vessel) }));
            Assert.NotNull(AccessTools.Method(typeof(SpaceTracking), "onVesselIconClick", new[] { typeof(Vessel) }));
            Assert.NotNull(AccessTools.Method(typeof(SpaceTracking), "buildVesselsList"));
            Assert.NotNull(AccessTools.Field(typeof(SpaceTracking), "vesselWidgets"));
            FieldInfo handler = AccessTools.Field(typeof(TrackingStationWidget), "onClickEventHandler");
            Assert.NotNull(handler);
            Assert.Equal(typeof(Callback<Vessel>), handler.FieldType);

            var request = typeof(GhostTrackingRequestVesselPatch).GetCustomAttributes(typeof(HarmonyPatch), false)
                .Cast<HarmonyPatch>().Single();
            Assert.Equal(typeof(SpaceTracking), request.info.declaringType);
            Assert.Equal("RequestVessel", request.info.methodName);

            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            Assert.NotNull(typeof(GhostTrackingRequestVesselPatch).GetMethod("Prefix", flags));
            Assert.NotNull(typeof(GhostTrackingVesselIconClickPatch).GetMethod("Prefix", flags));
            Assert.NotNull(typeof(GhostTrackingVesselIconClickPatch).GetMethod("Postfix", flags));
        }

        [Fact]
        public void RowReclickPatch_ClearsTheStockSelectedFlagBeforeOnToggle()
        {
            // Decompiled KSP 1.12.5: TrackingStationWidget.onToggle(bool st) invokes the row's
            // click handler only while `selected` is false and `hover` is true; a ghost row's
            // `selected` is never cleared by stock (SetVessel is blocked for ghosts).
            MethodInfo onToggle = AccessTools.Method(typeof(TrackingStationWidget), "onToggle", new[] { typeof(bool) });
            Assert.NotNull(onToggle);
            Assert.Equal(typeof(bool), AccessTools.Field(typeof(TrackingStationWidget), "selected")?.FieldType);
            Assert.Equal(typeof(bool), AccessTools.Field(typeof(TrackingStationWidget), "hover")?.FieldType);

            var patch = typeof(GhostTrackingRowReclickPatch).GetCustomAttributes(typeof(HarmonyPatch), false)
                .Cast<HarmonyPatch>().Single();
            Assert.Equal(typeof(TrackingStationWidget), patch.info.declaringType);
            Assert.Equal("onToggle", patch.info.methodName);

            MethodInfo prefix = typeof(GhostTrackingRowReclickPatch).GetMethod(
                "Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.NotNull(prefix);
            ParameterInfo[] ps = prefix.GetParameters();
            Assert.Equal("___selected", ps[1].Name);
            Assert.True(ps[1].ParameterType.IsByRef);
            Assert.Equal("___hover", ps[2].Name);
        }

        /// <summary>The color of a rival's list icon goes on the one image stock's row draws, and a rival's ghost carries it.</summary>
        [Fact]
        public void ARivalsRow_HasStocksIconImage_AndTheOwnerItsStyle()
        {
            Assert.Equal("UnityEngine.UI.Image", GhostTrackingRowColorPatch.IconImage?.FieldType.FullName);
            Assert.NotNull(AccessTools.Method(typeof(TrackingStationWidget), nameof(TrackingStationWidget.SetVessel)));
            var style = new PlaybackTrajectoryStyle(new UnityEngine.Color(1f, 0.5f, 0f), "Ana: ");
            GhostMapVessels.Register(9091u, new GhostMapVesselOwner("ana", "rec", style));
            GhostMapVessels.Register(9092u, GhostMapVesselOwner.OwnTimeline);
            Assert.True(GhostMapVessels.TryGetForeignOwner(9091u, out GhostMapVesselOwner owner));
            Assert.Same(style, owner.Style);
            Assert.False(GhostMapVessels.TryGetForeignOwner(9092u, out _));
            GhostMapVessels.Unregister(9091u);
            GhostMapVessels.Unregister(9092u);
        }

        /// <summary>A rival's map vessel stands in none of the own lists, so the strip needs a call of its own for it.</summary>
        [Fact]
        public void TheStripBeforeStockIndexOf_TakesTheRivalsToo()
        {
            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            MethodInfo strip = typeof(GhostMapPresence).GetMethod("RemoveAllGhostVesselsBeforeStockFly", flags);
            MethodInfo rivals = typeof(GhostMapPresence).GetMethod("RemoveAllForeignGhostVessels", flags);
            Assert.NotNull(rivals);
            Assert.Contains(CallSites(strip), c => c.Value.Equals(rivals));
        }

        // ----- alarm switch index strip (already fixed by GC-13; pinned here) -----

        [Fact]
        public void BothAlarmSwitches_OutsideFlight_StripGhostsBeforeStockIndexOf()
        {
            // Decompiled KSP 1.12.5: AlarmClockMessageDialog.OnJump and
            // AlarmClockUIFrame.OnSwitchTo both, outside FLIGHT, SaveGame("persistent") and then
            // StartAndFocusVessel("persistent", FlightGlobals.Vessels.IndexOf(alarm.Vessel)).
            // The mod Kerbal Alarm Clock's JumpToVessel does the same over a save of its own.
            // Every Prefix reaches PrepareNonFlightSwitch, whose first call is the ghost strip.
            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            MethodInfo prepare = typeof(AlarmJumpSwitchPatch).GetMethod("PrepareNonFlightSwitch", flags);
            MethodInfo strip = typeof(GhostMapPresence).GetMethod("RemoveAllGhostVesselsBeforeStockFly", flags);
            MethodInfo arm = typeof(ParsekScenario).GetMethod("ArmStockActionIntent",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            Assert.NotNull(prepare);
            Assert.NotNull(strip);
            Assert.NotNull(arm);

            List<KeyValuePair<int, MethodBase>> prepareCalls = CallSites(prepare);
            Assert.NotEmpty(prepareCalls);
            Assert.Equal(strip, prepareCalls[0].Value);
            Assert.Contains(prepareCalls, c => c.Value.Equals(arm));

            foreach (Type patch in new[] { typeof(AlarmJumpSwitchPatch), typeof(AlarmAppSwitchToPatch), typeof(KerbalAlarmClockJumpPatch) })
            {
                MethodInfo prefix = patch.GetMethod("Prefix", flags);
                Assert.NotNull(prefix);
                Assert.True(CallSites(prefix).Any(c => c.Value.Equals(prepare)),
                    patch.Name + ".Prefix does not reach PrepareNonFlightSwitch");
            }

            var targets = new[] { typeof(AlarmJumpSwitchPatch), typeof(AlarmAppSwitchToPatch) }
                .Select(t => t.GetCustomAttributes(typeof(HarmonyPatch), false).Cast<HarmonyPatch>().Single().info)
                .Select(i => i.declaringType.Name + "." + i.methodName)
                .ToArray();
            Assert.Equal(new[] { "AlarmClockMessageDialog.OnJump", "AlarmClockUIFrame.OnSwitchTo" }, targets);
        }

        [Theory]
        // live list (ghosts 11.., real 800..), target, expected index in the ghost-free saved file
        [InlineData(new uint[] { 11u, 12u, 800u, 900u }, 900u, 1)]
        [InlineData(new uint[] { 800u, 11u, 900u, 12u }, 900u, 1)]
        [InlineData(new uint[] { 900u, 11u, 12u }, 900u, 0)]
        public void AlarmSwitch_StrippedLiveIndex_IsTheSavedFileIndex(uint[] live, uint target, int savedIndex)
        {
            var ghosts = new HashSet<uint> { 11u, 12u };
            int unstrippedIndex = Array.IndexOf(live, target);
            int drift = GhostMapPresence.ComputeFlyIndexDrift(live, ghosts, target);
            var stripped = live.Where(p => !ghosts.Contains(p)).ToList();

            Assert.Equal(savedIndex, stripped.IndexOf(target));
            Assert.Equal(savedIndex, unstrippedIndex - drift);
        }

        /// <summary>Resolved call / callvirt targets of <paramref name="method"/>, in IL order.</summary>
        private static List<KeyValuePair<int, MethodBase>> CallSites(MethodInfo method)
        {
            var result = new List<KeyValuePair<int, MethodBase>>();
            var body = method.GetMethodBody();
            if (body == null) return result;
            byte[] il = body.GetILAsByteArray();
            Module module = method.Module;
            for (int i = 0; i + 4 < il.Length; i++)
            {
                if (il[i] != 0x28 && il[i] != 0x6F) continue;
                int token = BitConverter.ToInt32(il, i + 1);
                if ((token >> 24) != 0x06 && (token >> 24) != 0x0A && (token >> 24) != 0x2B) continue;
                MethodBase resolved;
                try
                {
                    resolved = module.ResolveMethod(token);
                }
                catch (ArgumentException) { continue; }
                catch (BadImageFormatException) { continue; }
                if (resolved == null) continue;
                result.Add(new KeyValuePair<int, MethodBase>(i, resolved));
                i += 4;
            }
            return result;
        }
    }
}
