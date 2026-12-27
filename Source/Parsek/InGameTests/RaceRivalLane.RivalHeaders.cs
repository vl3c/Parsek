using System.Collections.Generic;
using System.Globalization;

namespace Parsek.InGameTests
{
    public partial class RaceRivalLane
    {
        [InGameTest(Category = "RaceRivalLane", Scene = GameScenes.FLIGHT,
            Description = "The header loader over the tree files the exporter makes of the save's own missions: one header per shared flight, playable against the live bodies, saying what the own recording says, with nothing added to the own list, and a file cut short refused with every flight unplayable")]
        public void RivalHeadersFromScratchTree()
        {
            PublicState shared = new RaceExportSource(new OwnMirrorIndex(), ParsekRaceBoot.GravParameterOf, ParsekRaceBoot.FlownTree, ParsekRaceBoot.HasOwnVessel).Snapshot(null).Shared;
            if (shared == null || shared.Trees.Count == 0)
            {
                InGameAssert.Skip("Needs a committed mission that can be shared (a flown and merged flight, saved since, and no open Re-Fly)");
                return;
            }
            var standing = new Standing { PlayerId = "rival-lane-test" };
            foreach (PublicRecording rec in shared.Recordings)
                standing.Recordings.Add(new StandingRecording
                {
                    Id = rec.Id, TreeId = rec.TreeId, StartUT = rec.StartUT, EndUT = rec.EndUT,
                    FormatVersion = rec.Format, SchemaGeneration = rec.Generation,
                });
            var own = new Dictionary<string, Recording>();
            foreach (Recording rec in EffectiveState.ComputeERS())
                own[rec.RecordingId] = rec;
            int committed = RecordingStore.CommittedRecordings.Count;

            int flights = 0, linkedOldTips = 0, orbits = 0;
            foreach (PublicTree tree in shared.Trees)
            {
                InGameAssert.IsTrue(RivalFlightLoader.TryReadHeaders(tree.Bytes, standing,
                    new StandingTree { Id = tree.Id, Hash = tree.Name64, Proof = tree.Proof },
                    CoastBridgePlayback.LiveBodies, out List<RivalFlightHeader> headers, out string reason),
                    "The tree file must read, got " + reason);
                foreach (RivalFlightHeader header in headers)
                {
                    Recording rec = own[header.RecordingId];
                    string id = " of " + header.RecordingId;
                    InGameAssert.IsTrue(header.Playable, "Playable" + id + ", got " + header.UnplayableReason);
                    InGameAssert.AreEqual(rec.StartUT, header.StartUT, "StartUT" + id);
                    InGameAssert.AreEqual(rec.EndUT, header.EndUT, "EndUT" + id);
                    InGameAssert.AreEqual(rec.TerminalStateValue, header.TerminalStateValue, "The ending" + id);
                    InGameAssert.AreEqual(rec.IsDebris, header.IsDebris, "IsDebris" + id);
                    InGameAssert.AreEqual(!string.IsNullOrEmpty(rec.ParentAnchorRecordingId), header.ParentAnchored,
                        "ParentAnchored" + id);
                    InGameAssert.AreEqual(LinkedOldTip.Is(rec, EffectiveState.ComputeERS()), header.EndIsLinkedOldTip,
                        "EndIsLinkedOldTip" + id);
                    InGameAssert.AreEqual(rec.EndpointBodyName ?? "", header.EndpointBodyName ?? "", "The end's body" + id);
                    // The file names an end orbit only for a flight that may leave a ship in space
                    // (RaceExportSource.MayLeaveAShipInSpace), and none that cannot be solved.
                    TerminalState? ending = rec.TerminalStateValue;
                    bool inSpace = ending == TerminalState.Orbiting || ending == TerminalState.SubOrbital;
                    if (ending.HasValue && !inSpace)
                        InGameAssert.AreEqual("", header.TerminalOrbitBody ?? "", "No orbit after its ending" + id);
                    else if (!string.IsNullOrEmpty(header.TerminalOrbitBody)
                        || (inSpace && rec.TerminalOrbitSemiMajorAxis != 0.0))
                    {
                        InGameAssert.AreEqual(rec.TerminalOrbitBody ?? "", header.TerminalOrbitBody ?? "", "The orbit's body" + id);
                        InGameAssert.AreEqual(rec.TerminalOrbitSemiMajorAxis, header.TerminalOrbitSemiMajorAxis, "The orbit" + id);
                        orbits++;
                    }
                    flights++;
                    if (header.EndIsLinkedOldTip)
                        linkedOldTips++;
                }
            }
            InGameAssert.AreEqual(shared.Recordings.Count, flights, "One header per shared flight");

            PublicTree first = shared.Trees[0];
            var half = new byte[first.Bytes.Length / 2];
            System.Array.Copy(first.Bytes, half, half.Length);
            InGameAssert.IsFalse(RivalFlightLoader.TryReadHeaders(half, standing, new StandingTree { Id = first.Id },
                CoastBridgePlayback.LiveBodies, out List<RivalFlightHeader> refused, out string why), "Half a file must be refused");
            InGameAssert.IsTrue(refused.Count > 0 && !refused.Exists(h => h.Playable || h.UnplayableReason != why),
                "Every flight of a refused file is unplayable with its reason");
            InGameAssert.AreEqual(committed, RecordingStore.CommittedRecordings.Count, "Nothing joins the own recordings");

            ParsekLog.Info(LandedTag, string.Format(CultureInfo.InvariantCulture,
                "RaceRivalLane rival headers OK: trees={0} flights={1} linkedOldTips={2} orbits={3}",
                shared.Trees.Count, flights, linkedOldTips, orbits));
        }
    }
}
