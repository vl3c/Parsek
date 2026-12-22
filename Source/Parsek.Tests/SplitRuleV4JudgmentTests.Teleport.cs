using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo CHEAT-TELEPORT-ONRAILS-CROSSBODY-SPLIT-V4 (design-split-rule-v4.md 3.1 FENCE, the
    /// teleport kind): a recorded teleport to another body leaves a
    /// <see cref="SegmentEventType.CrossBodyTeleport"/> marker, and the version-4 judgment reads
    /// it as a fence, so the body change behind it is not an SOI reach and the burn before it
    /// keeps its kind. A recording without the marker (every recording made before it existed)
    /// is judged as before.
    /// </summary>
    public partial class SplitRuleV4JudgmentTests
    {
        // LKO coast, a 60 s burn that leaves an LKO, an LKO coast, then a zero-time jump to a
        // Mun orbit at 6060: a teleport's shape, identical to an on-rails SOI change.
        private static Recording TeleportShape(string id, bool marker, bool seamOnTheMun = false)
        {
            Recording rec = Build(id, 0, Lko(3000), Burn(60), Lko(3000), MunOrbit(3000));
            if (seamOnTheMun) rec.TrackSections[3] = WithSeam(rec.TrackSections[3]);
            if (marker)
                rec.SegmentEvents.Add(CrossBodyTeleportMarker.Create(6060, "Kerbin", "Mun", TeleportCause.CheatMenu));
            return rec;
        }

        private static TrackSection WithSeam(TrackSection s)
        {
            s.isBoundarySeam = true;
            return s;
        }

        // catches: the body change at a recorded teleport still read as an SOI reach of the
        // Mun (the burn before it judged O -> R, L1, a `transfer` cut that never flew).
        [Fact]
        public void Teleport_MarkerAtTheBodyChange_IsAFence_NoTransferCut()
        {
            SplitRuleV4.Judgment j = Judge(TeleportShape("tp-marker", marker: true));
            output.WriteLine(Dump(j));
            Assert.DoesNotContain(j.Verdicts, c => c.Rule != SplitRuleV4.Rule.None);
            Assert.Contains(j.Verdicts, c => c.Status == SplitRuleV4.Status.KeepsKind);
            SplitRuleV4.LineItem fence = Assert.Single(j.Items, it => it.Type == SplitRuleV4.LineItemType.Fence);
            Assert.Equal(SplitRuleV4.FenceKind.Teleport, fence.Fence.Kind);
            Assert.Equal(6060.0, fence.Fence.UT);
            Assert.Contains(logLines, l => l.Contains("[SplitRuleV4]") && l.Contains("Teleport fence:")
                && l.Contains("rec=tp-marker") && l.Contains("ut=6060.00")
                && l.Contains("from=Kerbin;to=Mun;cause=cheat"));
        }

        // catches: the teleport fence leaking into a recording with no marker (an old recording
        // or a real on-rails SOI change re-judged): the same shape keeps its L1 transfer cut.
        [Fact]
        public void Teleport_NoMarker_TheBodyChangeStillReadsAsAnSoiReach_Unchanged()
        {
            SplitRuleV4.CutCandidate c = Only(Judge(TeleportShape("tp-none", marker: false)));
            Assert.Equal(SplitRuleV4.Rule.L1, c.Rule);
            Assert.Equal(SplitRuleV4.Status.Kept, c.Status);
            Assert.Equal(3000.0, c.CutUT);
            Assert.Equal("transfer", c.Role);
            Assert.DoesNotContain(logLines, l => l.Contains("Teleport fence:"));
        }

        // The finding behind the marker: the boundary seam the off-rails teleport writes is read
        // by the version-1 / 2 body predicate only; versions 3 and 4 never read isBoundarySeam,
        // so a seam alone does not keep rule 4 from the transfer cut.
        // catches: a change that makes the version-4 judgment read the seam flag (rule 4 would
        // then move on every committed recording that carries a seam, not only new ones).
        [Fact]
        public void Teleport_SeamWithoutTheMarker_DoesNotChangeRule4()
        {
            SplitRuleV4.CutCandidate c = Only(Judge(TeleportShape("tp-seam", marker: false, seamOnTheMun: true)));
            Assert.Equal(SplitRuleV4.Rule.L1, c.Rule);
            Assert.Equal(SplitRuleV4.Status.Kept, c.Status);
        }

        // catches: the fence reaching the judgment but not the real pass (a row cut at the burn
        // start under the `transfer` role), or the marker-free twin losing its cut.
        [Fact]
        public void Teleport_ThroughTheRealVersion4Pass_OneRow_ItsTwinWithoutTheMarkerCut()
        {
            RecordingTree marked = CommitAtVersion4(Shape(TeleportShape("tp-pass-m", marker: true)));
            RecordingTree plain = CommitAtVersion4(Shape(TeleportShape("tp-pass-p", marker: false)));
            CommittedListOptimizer.RunOptimizationPass();

            RecordingTree storedMarked = Stored(marked.Id);
            RecordingTree storedPlain = Stored(plain.Id);
            output.WriteLine(RowsWithFlags(storedMarked));
            output.WriteLine(RowsWithFlags(storedPlain));
            Assert.Empty(RowCuts(storedMarked));
            Recording only = storedMarked.Recordings.Values.Single();
            Assert.Contains(only.SegmentEvents, e => e.type == SegmentEventType.CrossBodyTeleport);
            Assert.NotEqual("transfer", only.SegmentRole);
            Assert.Equal(new SortedSet<string>(StringComparer.Ordinal) { F3(3000) }, RowCuts(storedPlain));
            Assert.Contains(storedPlain.Recordings.Values, r => r.SegmentRole == "transfer");
        }

        // The mirror direction: a Mun orbit, a burn that keeps it, then a jump down to Kerbin's
        // parent side (child -> parent). Without the marker the Mun coast reads Kerbin reached by
        // its own SOI change (an escape the burn never made); with it the burn keeps its kind.
        // catches: the fence guarding only a jump into a child body.
        [Fact]
        public void Teleport_MarkerFromAMoonToItsPlanet_IsAFence_NoLeavingCut()
        {
            Func<bool, Recording> make = marker =>
            {
                Recording r = Build(marker ? "tp-up-m" : "tp-up-p", 0,
                    MunOrbit(3000), Burn(60, "Mun"), MunOrbit(3000), Lko(3000));
                if (marker)
                    r.SegmentEvents.Add(CrossBodyTeleportMarker.Create(6060, "Mun", "Kerbin", TeleportCause.CheatMenu));
                return r;
            };
            SplitRuleV4.Judgment plain = Judge(make(false));
            SplitRuleV4.Judgment marked = Judge(make(true));
            output.WriteLine("plain: " + Dump(plain));
            output.WriteLine("marked: " + Dump(marked));
            Assert.Contains(plain.Verdicts, c => c.Rule != SplitRuleV4.Rule.None);
            Assert.DoesNotContain(marked.Verdicts, c => c.Rule != SplitRuleV4.Rule.None);
        }

        // catches: the marker carried by two pieces of one line (a chain overlap) read as two
        // fences, or the fence list depending on which piece carries it.
        [Fact]
        public void TeleportFences_OnePerMarker_EvenWhenTwoPiecesCarryIt()
        {
            Recording a = TeleportShape("tp-a", marker: true);
            Recording b = Build("tp-b", 6060, MunOrbit(1000));
            b.SegmentEvents.Add(CrossBodyTeleportMarker.Create(6060, "Kerbin", "Mun", TeleportCause.CheatMenu));
            var line = new SplitRuleV4.LineInput { Key = "t/tp-a", TreeId = "t" };
            line.Pieces.Add(new SplitRuleV4.LinePiece { Rec = a });
            line.Pieces.Add(new SplitRuleV4.LinePiece { Rec = b, EntersByChain = true });
            List<SplitRuleV4.Fence> fences = SplitRuleV4.TeleportFences(line, log: false);
            SplitRuleV4.Fence f = Assert.Single(fences);
            Assert.Equal(SplitRuleV4.FenceKind.Teleport, f.Kind);
            Assert.True(f.RecordingContinues);

            Assert.Empty(SplitRuleV4.TeleportFences(Line(TeleportShape("tp-c", marker: false)), log: false));
        }
    }
}
