using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Paint changed in flight (todo TEXTURES-UNLIMITED-SUPPORT): the paint as text, one event per finished
    /// repaint, and what a cut recording, a saved one and a resumed one keep of it. Drawing it needs a running
    /// game (the in-game category Repaint).
    /// </summary>
    [Collection("Sequential")]
    public class PartRepaintTests : IDisposable
    {
        private const uint Pid = 100000u;
        private const string RedText = "TexturesUnlimited|KSPTextureSwitch 0 currentTextureSet=Paint"
            + "|KSPTextureSwitch 0 persistentData=1,0,0,1,0,1;";

        public PartRepaintTests()
        {
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.SuppressLogging = false;
        }

        private static ConfigNode Module(string name, params string[] pairs)
        {
            var node = new ConfigNode("MODULE");
            node.AddValue("name", name);
            for (int i = 0; i < pairs.Length; i += 2) node.AddValue(pairs[i], pairs[i + 1]);
            return node;
        }

        private static ConfigNode Part(params ConfigNode[] modules)
        {
            var part = new ConfigNode("PART");
            part.AddValue("name", "tank");
            part.AddValue("persistentId", Pid.ToString());
            foreach (ConfigNode module in modules) part.AddNode(module);
            return part;
        }

        private static ConfigNode Switch(string set, string colours)
            => Module("KSPTextureSwitch", "currentTextureSet", set, "persistentData", colours);

        private static PartEvent Repaint(double ut, string text, uint pid = Pid)
            => new PartEvent { ut = ut, partPersistentId = pid, eventType = PartEventType.PartRepainted, partName = text };

        // ---- the paint as text ------------------------------------------------

        [Fact]
        public void TheText_NamesTheModAndTheModulesValues()
        {
            Assert.Equal(RedText, PartPaint.TextOf(Part(
                Module("ModuleCommand"), Switch("Paint", "1,0,0,1,0,1;"))));
            Assert.Null(PartPaint.TextOf(Part(Module("ModuleCommand"))));
            Assert.Null(PartPaint.TextOf((ConfigNode)null));
        }

        // The ghost is painted by the rules of TexturesUnlimitedPaint, from the values the text carries.
        [Fact]
        public void TheRows_CarryWhatTheGhostsPaintReads()
        {
            Assert.Equal(new[] { TexturesUnlimitedPaint.SwitchSetKey, TexturesUnlimitedPaint.ColoursKey },
                PartPaint.RowOf(TexturesUnlimitedPaint.SwitchModule).Keys);
            Assert.Equal(new[] { TexturesUnlimitedPaint.VariantNameKey, TexturesUnlimitedPaint.ColoursKey },
                PartPaint.RowOf(TexturesUnlimitedPaint.VariantModule).Keys);
            Assert.True(PartPaint.RowOf(TexturesUnlimitedPaint.VariantModule).WithVariant);
        }

        [Fact]
        public void APaintedNode_ReadsBackAsItsText_WhateverStandsInTheValues()
        {
            const string odd = "a|b=c/(d) 100% // e \u00e9";
            ConfigNode source = Part(Switch("Set|1", odd), Module("ModuleEngines"), Switch("Second", ""));
            string text = PartPaint.TextOf(source);
            Assert.DoesNotContain("//", text);

            ConfigNode built = Part(Switch("Plain", "0;"), Module("ModuleEngines"), Switch("Plain", "0;"));
            ConfigNode painted = PartPaint.Painted(built, text);
            Assert.Equal(text, PartPaint.TextOf(painted));
            ConfigNode[] modules = painted.GetNodes("MODULE");
            Assert.Equal(odd, modules[0].GetValue("persistentData"));
            Assert.Equal("Second", modules[2].GetValue("currentTextureSet"));
            // The node the ghost was built from stays as it is.
            Assert.Equal("Plain", built.GetNodes("MODULE")[0].GetValue("currentTextureSet"));
        }

        [Fact]
        public void AVariant_GoesIntoBothPlacesTheSnapshotKeepsIt()
        {
            ConfigNode Panel(string variant, string colours) => Part(
                Module("ModulePartVariants", "selectedVariant", variant),
                Module("TUPartVariant", "variantName", variant, "persistentData", colours));
            string text = PartPaint.TextOf(Panel("Gold", "1;"));
            Assert.EndsWith("|variant=Gold", text);

            ConfigNode painted = PartPaint.Painted(Panel("White", "0;"), text);
            Assert.Equal("Gold", painted.GetValue("moduleVariantName"));
            Assert.Equal("Gold", painted.GetNodes("MODULE")[0].GetValue("selectedVariant"));
            Assert.Equal("Gold", painted.GetNodes("MODULE")[1].GetValue("variantName"));
            Assert.Equal(text, PartPaint.TextOf(painted));

            // Saved without a variant (recorded with nothing chosen): the live part naming one is no repaint.
            string without = PartPaint.TextOf(Part(Module("TUPartVariant", "variantName", "Gold", "persistentData", "1;")));
            Assert.True(PartPaint.Same(text, without));
            Assert.False(PartPaint.Same(text, PartPaint.TextOf(Panel("White", "1;"))));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("tank")]
        [InlineData("OtherMod|OtherModule 0 colour=1")]
        [InlineData("TexturesUnlimited|KSPTextureSwitch x currentTextureSet=1")]
        [InlineData("TexturesUnlimited|KSPTextureSwitch 0 currentTextureSet")]
        public void ATextThePartCannotWear_PaintsNothing(string text)
            => Assert.Null(PartPaint.Painted(Part(Switch("Plain", "0;")), text));

        // catches: a hand-made text in a rival's file that gives a procedural part of the craft a size no file may hold.
        [Theory]
        [InlineData("TexturesUnlimited|ProceduralShapePolygon 0 cornerCount=1000000")]
        [InlineData("TexturesUnlimited|KSPTextureSwitch 0 name=ProceduralShapePolygon")]
        [InlineData("TexturesUnlimited|KSPTextureSwitch 0 cornerCount=1000000")]
        public void ATextThatIsMoreThanPaint_WritesNothing(string text)
        {
            ConfigNode part = Part(Switch("Plain", "0;"), Module("ProceduralShapePolygon", "cornerCount", "8", "length", "4"));
            Assert.Null(PartPaint.Painted(part, text));
            ConfigNode painted = PartPaint.Painted(part, text + "|KSPTextureSwitch 0 currentTextureSet=Metal");
            Assert.Equal(new[] { "KSPTextureSwitch", "ProceduralShapePolygon" }, painted.GetNodes("MODULE").Select(m => m.GetValue("name")));
            Assert.Equal("Metal 8", painted.GetNodes("MODULE")[0].GetValue("currentTextureSet") + " " + painted.GetNodes("MODULE")[1].GetValue("cornerCount"));
            Assert.Null(painted.GetNodes("MODULE")[0].GetValue("cornerCount"));
        }

        // ---- one event per finished repaint -----------------------------------

        private static List<PartEvent> Steps(string start, params (double ut, string text)[] polls)
        {
            var track = new PartPaintPoll.Track { Recorded = start };
            return polls.Select(p => PartPaintPoll.Step(track, Pid, p.text, p.ut, finish: false))
                .Where(e => e.HasValue).Select(e => e.Value).ToList();
        }

        [Fact]
        public void AColourSlider_GivesOneEvent_AtItsLastChange()
        {
            List<PartEvent> events = Steps("M|a", (10, "M|a"), (11, "M|b"), (11.5, "M|c"), (12, "M|d"),
                (12.5, "M|d"), (12.9, "M|d"), (13, "M|d"), (20, "M|d"));
            PartEvent evt = Assert.Single(events);
            Assert.Equal((12.0, PartEventType.PartRepainted, Pid, "M|d"),
                (evt.ut, evt.eventType, evt.partPersistentId, evt.partName));
        }

        [Fact]
        public void PaintedAndBackBeforeItSettled_GivesNone_LaterItGivesTwo()
        {
            Assert.Empty(Steps("M|a", (10, "M|b"), (10.5, "M|a"), (30, "M|a")));
            Assert.Equal(new[] { (10.0, "M|b"), (20.0, "M|a") },
                Steps("M|a", (10, "M|b"), (11, "M|b"), (20, "M|a"), (21, "M|a")).Select(e => (e.ut, e.partName)));
        }

        [Fact]
        public void TheRecordingsEnd_WritesARepaintThatStillSettles()
        {
            var track = new PartPaintPoll.Track { Recorded = "M|a" };
            Assert.Null(PartPaintPoll.Step(track, Pid, "M|b", 10.0, finish: false));
            Assert.Equal(10.0, PartPaintPoll.Step(track, Pid, "M|b", 10.3, finish: true).Value.ut);
            Assert.Null(PartPaintPoll.Step(track, Pid, "M|b", 10.3, finish: true));
        }

        // ---- what the recording shows already ----------------------------------

        [Fact]
        public void ANewRecorder_ComparesWithTheLastRepaint_ElseTheSnapshot()
        {
            var vessel = new ConfigNode("VESSEL");
            vessel.AddNode(Part(Switch("Paint", "1,0,0,1,0,1;")));
            var rec = new Recording { GhostVisualSnapshot = vessel };
            Assert.Equal(RedText, PartPaintPoll.Shown(rec, null, Pid));
            Assert.Null(PartPaintPoll.Shown(rec, null, 7u));
            Assert.Null(PartPaintPoll.Shown(null, null, Pid));

            rec.PartEvents.Add(Repaint(10.0, "M|b"));
            rec.PartEvents.Add(Repaint(12.0, "M|other", 7u));
            Assert.Equal("M|b", PartPaintPoll.Shown(rec, rec.PartEvents, Pid));
            // The recorder's own events, not flushed yet.
            Assert.Equal("M|c", PartPaintPoll.Shown(rec, new List<PartEvent> { Repaint(20.0, "M|c") }, Pid));
        }

        // ---- kept by a cut, a save and a resume --------------------------------

        [Fact]
        public void ACutRecording_SeedsTheLastPaintOfEachPart()
        {
            List<PartEvent> seeds = RecordingOptimizer.BuildTransientStateSeeds(new List<PartEvent>
            {
                Repaint(10.0, "M|a"), Repaint(20.0, "M|b"), Repaint(15.0, "M|c", 7u), Repaint(40.0, "M|late"),
            }, 30.0);
            Assert.Equal(new[] { (30.0, 7u, "M|c"), (30.0, Pid, "M|b") },
                seeds.OrderBy(s => s.partPersistentId).Select(s => (s.ut, s.partPersistentId, s.partName)));
            Assert.All(seeds, s => Assert.Equal(PartEventType.PartRepainted, s.eventType));
        }

        [Fact]
        public void TheTextSidecar_KeepsTheLook()
        {
            var rec = new Recording { RecordingId = "repaint" };
            rec.PartEvents.Add(Repaint(10.0, PartPaint.TextOf(Part(Switch("Set|1", "1,0,0; // {x}")))));
            var node = new ConfigNode("TEST");
            TrajectoryTextSidecarCodec.SerializeTrajectoryInto(node, rec);
            string path = Path.Combine(Path.GetTempPath(), "parsek-repaint-" + Guid.NewGuid().ToString("N") + ".cfg");
            try
            {
                node.Save(path);
                var read = new Recording();
                TrajectoryTextSidecarCodec.DeserializeTrajectoryFrom(ConfigNode.Load(path), read);
                PartEvent evt = Assert.Single(read.PartEvents);
                Assert.Equal(PartEventType.PartRepainted, evt.eventType);
                Assert.Equal(rec.PartEvents[0].partName, evt.partName);
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Fact]
        public void TheBinarySidecar_KeepsTheLook()
        {
            var rec = new Recording { RecordingId = "repaint" };
            rec.PartEvents.Add(Repaint(10.0, RedText));
            string path = Path.Combine(Path.GetTempPath(), "parsek-repaint-" + Guid.NewGuid().ToString("N") + ".prec");
            try
            {
                TrajectorySidecarBinary.Write(path, rec, sidecarEpoch: 1);
                Assert.True(TrajectorySidecarBinary.TryProbe(path, out TrajectorySidecarProbe probe));
                var read = new Recording { RecordingId = "repaint" };
                TrajectorySidecarBinary.Read(path, read, probe);
                Assert.Equal((10.0, PartEventType.PartRepainted, RedText), read.PartEvents
                    .Select(e => (e.ut, e.eventType, e.partName)).Single());
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Fact]
        public void ASwitchedToShip_IsNotChangedByPaintItAlreadyWore()
        {
            var owner = new Recording { ExplicitStartUT = 100.0, ExplicitEndUT = 200.0 };
            var passive = new SwitchSegmentNoOpClassifier.PassiveSignalTally();
            Assert.False(SwitchSegmentNoOpClassifier.IsMeaningfulPartEvent(Repaint(100.1, "M|a"), owner, ref passive));
            Assert.True(SwitchSegmentNoOpClassifier.IsMeaningfulPartEvent(Repaint(150.0, "M|a"), owner, ref passive));
        }

        [Fact]
        public void ARepaint_ChangesNoGeometry()
            => Assert.False(GhostingTriggerClassifier.IsGhostingTrigger(PartEventType.PartRepainted));

        [Fact]
        public void AConverterThatLeftAfterARepaint_KeepsItsPartName()
        {
            var events = new List<PartEvent>
            {
                new PartEvent { ut = 1.0, partPersistentId = Pid, eventType = PartEventType.ConverterActivated, partName = "ISRU" },
                Repaint(2.0, RedText),
            };
            PartEvent stop = Assert.Single(FlightRecorder.CollectDepartedConverterStops(
                new HashSet<uint> { Pid }, new HashSet<uint> { 7u }, events, 3.0));
            Assert.Equal("ISRU", stop.partName);
        }

        // ---- the ghost's entry -------------------------------------------------

        [Fact]
        public void TheGhostsEntry_IsTheSnapshotsPart()
        {
            var vessel = new ConfigNode("VESSEL");
            vessel.AddNode(Part(Switch("Paint", "")));
            GhostRepaintInfo info = GhostPlaybackLogic.RepaintInfoOf(vessel, Pid);
            Assert.Equal("tank", info.partName);
            Assert.Null(info.shownPaint);
            Assert.Null(GhostPlaybackLogic.RepaintInfoOf(vessel, 7u));
        }

        [Fact]
        public void ARepaintToThePaintItWears_ChangesNothing_AndAnUnknownPartIsNamed()
        {
            var vessel = new ConfigNode("VESSEL");
            vessel.AddNode(Part(Switch("Paint", "1,0,0,1,0,1;")));
            var state = new GhostPlaybackState();
            Assert.Equal(GhostPartEventOutcome.NoFamilyState, GhostPlaybackLogic.ApplyRepaintEvent(state, Repaint(1, RedText)));
            state.SetDecoupleSnapshot(vessel);
            Assert.Equal(GhostPartEventOutcome.AlreadyInState, GhostPlaybackLogic.ApplyRepaintEvent(state, Repaint(1, RedText)));
            Assert.Equal(GhostPartEventOutcome.NoInfoForPart, GhostPlaybackLogic.ApplyRepaintEvent(state, Repaint(1, RedText, 7u)));
        }
    }
}
