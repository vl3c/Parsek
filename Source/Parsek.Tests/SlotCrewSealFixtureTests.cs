using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Every committed fixture save with a rewind point, read under rule 10 of rewind design 1.8: the
    /// slots a later flight of their crew closes. The lanes that re-fly these saves name their slots,
    /// so a slot this list gains is a lane that no longer starts its Re-Fly.
    /// </summary>
    [Collection("Sequential")]
    public class SlotCrewSealFixtureTests
    {
        // Recorded before the seat record existed (2026-11-03, before release 1.0.0), when a stand-in
        // was saved under the name of the kerbal he stood in for: nobody can tell any more who sat
        // there, and a doubt seals. No lane re-flies one of these slots.
        private static readonly string[] Expected =
        {
            "bdock-recorded rp_72ebafb509b943b6a353fa86eb3a4225 slot=0 Bill Kerman in 5157d6555bd3499592c46d8508dbedf4",
            "bdock-recorded-career rp_72ebafb509b943b6a353fa86eb3a4225 slot=0 Bill Kerman in 5157d6555bd3499592c46d8508dbedf4",
            "bdock-relative-recorded rp_06a0becd635042e69544c9ef8113a9f4 slot=0 Bill Kerman in 9e845284983e4482b784e16f565cd7a3",
            "bdock-second-dock-recorded rp_1df613c7a9b74aad8c60b483ba221dde slot=0 Bill Kerman in 30b49a24c3214903aa9e1f61a1f3b258",
            "bdock-second-dock-recorded rp_1df613c7a9b74aad8c60b483ba221dde slot=1 Bill Kerman in 30b49a24c3214903aa9e1f61a1f3b258",
            "bdock-second-dock-recorded rp_72ebafb509b943b6a353fa86eb3a4225 slot=0 Bill Kerman in 5157d6555bd3499592c46d8508dbedf4",
            "bdock-second-dock-recorded rp_f4edbb9721bc43649a6c1727dca67b1e slot=0 Bill Kerman in 30b49a24c3214903aa9e1f61a1f3b258",
        };

        [Fact]
        public void TheSlotsClosedByTheirCrew()
        {
            var closed = new List<string>();
            int slots = 0, crewed = 0;
            foreach (string dir in FixtureCorpus.FixturesWithTrees()
                .Select(name => Path.Combine(FixtureCorpus.HarnessSavesRoot(), Path.GetFileName(name))))
            {
                ConfigNode scenario = FixtureCorpus.ScenarioNode(dir);
                ConfigNode[] points = scenario?.GetNode("REWIND_POINTS")?.GetNodes("POINT");
                if (points == null || points.Length == 0) continue;
                List<RecordingTree> trees = scenario.GetNodes("RECORDING_TREE").Select(RecordingTree.Load).ToList();
                foreach (Recording rec in trees.SelectMany(t => t.Recordings.Values))
                {
                    string sidecar = Path.Combine(dir, "Parsek", "Recordings", rec.RecordingId);
                    FixtureCorpus.LoadSnapshotSidecars(rec, sidecar + "_vessel.craft", sidecar + "_ghost.craft");
                }
                var supersedes = (scenario.GetNode("RECORDING_SUPERSEDES")?.GetNodes("ENTRY") ?? new ConfigNode[0])
                    .Select(RecordingSupersedeRelation.LoadFrom).ToList();
                foreach (RewindPoint rp in points.Select(RewindPoint.LoadFrom))
                    foreach (ChildSlot slot in rp.ChildSlots)
                    {
                        slots++;
                        Recording origin = trees.SelectMany(t => t.Recordings.Values)
                            .FirstOrDefault(r => r.RecordingId == slot.OriginChildRecordingId);
                        if (origin == null) continue;
                        RecordingTree tree = trees.First(t => t.Recordings.ContainsKey(origin.RecordingId));
                        if (SlotInteractionSeal.ReadSlotCrew(origin, tree, rp.UT, rp.BranchPointId,
                                r => EffectiveState.WhoFlew(r)).Count > 0)
                            crewed++;
                        SlotInteractionSeal.SealingClaim claim;
                        if (SlotInteractionSeal.TryFindCrewClaim(rp.UT, new[] { origin }, origin.RecordingId, tree.Id,
                                trees, supersedes, rp.BranchPointId, null, r => EffectiveState.WhoFlew(r), out claim))
                            closed.Add(Path.GetFileName(dir) + " " + rp.RewindPointId + " slot=" + slot.SlotIndex + " "
                                + claim.CrewName + " in " + claim.ClaimantRecordingId);
                    }
            }
            Assert.True(slots > 40 && crewed > 10, "slots=" + slots + " crewed=" + crewed);
            closed.Sort(StringComparer.Ordinal);
            Assert.Equal(Expected, closed);
        }
    }
}
