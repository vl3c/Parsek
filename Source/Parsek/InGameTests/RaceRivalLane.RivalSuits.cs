using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEngine;

namespace Parsek.InGameTests
{
    public partial class RaceRivalLane
    {
        // Two of the expansions' suits, which some installs do not have: a rival's look is worn whatever suit was recorded.
        private static readonly string[] RecordedKerbals = { RaceLookTable.EvaPartFor(2, false), RaceLookTable.EvaPartFor(3, true) };

        [InGameTest(Category = "RaceRivalLane", Scene = GameScenes.FLIGHT,
            Description = "A rival's kerbals wear the rival's look: four rivals with one look each share the same flight, two kerbals recorded in the suits of the expansions; the rival lane builds a ghost for each rival, and every kerbal's body draws the stock suit of its rival's look, or the suit that stands in for it where the expansion is missing")]
        public IEnumerator RivalEvaGhostInRivalLook()
        {
            string scratch = Path.Combine(Path.GetTempPath(), "parsek-rival-suits-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(scratch);
            ParsekFlightRivalLane lane = null;
            try
            {
                var folder = new RaceFolder(scratch);
                if (!MakeRivalCaches(scratch, folder, RaceLookTable.LookCount, out List<string> playerIds,
                        out List<string> shortIds, out string why))
                {
                    InGameAssert.Skip(NeedsSharedMission + why);
                    yield break;
                }
                Recording own = NearestSharedRecording(folder.PathOf(RacePaths.RivalPayload(RacePaths.RivalFolder(shortIds[0]))));
                if (own == null)
                {
                    InGameAssert.Skip("Needs a shared flight that begins within "
                        + (NearMeters / 1000.0).ToString("F0", CultureInfo.InvariantCulture) + " km of the flown vessel");
                    yield break;
                }
                // The rivals keep the files of this one flight, and its ship becomes two kerbals.
                ConfigNode kerbals = GhostMaterialDressingInGameTests.BuildRecording(RecordedKerbals).GhostVisualSnapshot;
                foreach (string shortId in shortIds)
                    foreach (string file in Directory.GetFiles(folder.PathOf(RacePaths.RivalPayload(RacePaths.RivalFolder(shortId)))))
                        if (!IsFileOf(file, own.RecordingId))
                            File.Delete(file);
                        else if (file.EndsWith(RaceFileNames.GhostSuffix, StringComparison.Ordinal))
                            SnapshotSidecarCodec.Write(file, kerbals);

                var link = new RaceLink(1, RaceIds.NewRaceId(), RaceIds.NewPlayerId(), 0, "", "", "", "", false, "SANDBOX", "", new string[0]);
                RaceRuntime race = RaceSession.Open(link, folder).Runtime;
                ParsekFlight host = ParsekFlight.Instance;
                double ut = own.Points[0].ut + 0.1;
                ParsekFlightRivalLane.Drive(ref lane, host, race, -1e9, null);
                InGameAssert.IsFalse(lane.IsStopped, "The lane must be built");
                lane.Room.Max = int.MaxValue;
                var slots = new List<int>();
                int built = 0;
                for (int frame = 0; frame < 600 && built < RaceLookTable.LookCount; frame++)
                {
                    ParsekFlightRivalLane.Drive(ref lane, host, race, ut, null);
                    InGameAssert.IsFalse(lane.IsStopped, "The lane must not stop");
                    built = lane.Engine.CountBuiltGhosts(andBuilding: false);
                    yield return null;
                }
                for (int slot = 0; slot < lane.Flights.Count; slot++)
                    if (lane.Flights[slot].Playable)
                        slots.Add(slot);
                InGameAssert.AreEqual(RaceLookTable.LookCount, slots.Count, "One flight of each rival is left");
                InGameAssert.AreEqual(RaceLookTable.LookCount, built, "Every rival's ghost is built, the first says "
                    + lane.VerdictOf(slots[0]) + " " + lane.Flights[slots[0]].UnplayableReason);

                int stoodIn = 0;
                foreach (int slot in slots)
                {
                    int look = playerIds.IndexOf(lane.Flights[slot].Header.PlayerId);
                    lane.Engine.TryGetGhostState(slot, out GhostPlaybackState state);
                    for (int i = 0; i < RecordedKerbals.Length; i++)
                    {
                        string part = RaceLookDresser.DecideSubstitute(RecordedKerbals[i], look, GhostVisualBuilder.IsPartInstalled);
                        string instead = RaceLookDresser.SuitToPutOn(part, look);
                        string suit = instead ?? RaceLookTable.StockSuitFor(look, RaceLookTable.IsFemaleEvaPartName(RecordedKerbals[i]));
                        Material body = GhostMaterialDressingInGameTests.Body(state.ghost, i, GhostMaterialDressingInGameTests.PrefabBody(part))
                            .sharedMaterials[0];
                        Texture drawn = body.mainTexture;
                        int? dye = RaceLookTable.DyeOf(instead, look);
                        InGameAssert.IsTrue(!dye.HasValue || body.color == RaceLookDresser.ColorOf(dye.Value),
                            "Look " + look + ", recorded as " + RecordedKerbals[i] + ": must be dyed, has the color " + body.color);
                        InGameAssert.IsTrue(drawn != null && drawn == RaceLookDresser.StockSuit(suit)?.defaultSuitTexture,
                            "Look " + look + ", recorded as " + RecordedKerbals[i] + ": must wear " + suit + ", draws " + drawn?.name);
                        stoodIn += instead != null ? 1 : 0;
                    }
                }
                ParsekLog.Info(LandedTag, string.Format(CultureInfo.InvariantCulture,
                    "RaceRivalLane rival suits OK: rec={0} rivals={1} kerbals={2} stoodIn={3}",
                    own.RecordingId, slots.Count, slots.Count * RecordedKerbals.Length, stoodIn));
            }
            finally
            {
                lane?.Dispose();
                Directory.Delete(scratch, true);
            }
        }

        /// <summary>Well inside the range in which a ghost has a mesh.</summary>
        private const double NearMeters = 50000.0;

        /// <summary>The own recording whose copy lies in <paramref name="payload"/> and that begins nearest to the flown vessel.</summary>
        private static Recording NearestSharedRecording(string payload)
        {
            string[] files = Directory.GetFiles(payload);
            Recording nearest = null;
            double best = NearMeters;
            foreach (Recording rec in EffectiveState.ComputeERS())
            {
                if (rec.IsDebris || rec.Points.Count < 2 || rec.TrackSections.Exists(s => s.referenceFrame == ReferenceFrame.Relative)
                    || files.Count(f => IsFileOf(f, rec.RecordingId)) < 2)
                    continue;
                TrajectoryPoint first = rec.Points[0];
                CelestialBody body = FlightGlobals.GetBodyByName(first.bodyName);
                if (body == null)
                    continue;
                double meters = Vector3d.Distance(body.GetWorldSurfacePosition(first.latitude, first.longitude, first.altitude),
                    FlightGlobals.ActiveVessel.GetWorldPos3D());
                if (meters >= best)
                    continue;
                best = meters;
                nearest = rec;
            }
            return nearest;
        }

        private static bool IsFileOf(string file, string recordingId)
        {
            return Path.GetFileName(file).StartsWith(recordingId + ".", StringComparison.Ordinal);
        }
    }
}
