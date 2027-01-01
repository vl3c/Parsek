using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The limits of Real Spawn Control as the owner set them on 2026-12-31, read off the live scan with the
    /// flown ship put just inside and just outside each (lane RSC-14, <c>eva2-lko-crewed</c> plus the preset
    /// <c>stations-at-the-limits</c>): the row, and with it the main window's button, within 200 m at up to
    /// 20 m/s; the Warp under 100 m and 1 m/s; a ship pushed by 4 m/s on the way still warps to its spawn, one
    /// pushed by 6 m/s only to its departure. The numbers are written out here on purpose, not read from
    /// <see cref="ParsekFlight"/>: a changed constant must fail the cell.
    /// </summary>
    public class WarpToRealLimitsInGameTests
    {
        private const string Tag = "WarpToRealLimits";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private const string LimitShipId = "rsc14-limit";
        private const string SoftPushId = "rsc14-soft";
        private const string HardPushId = "rsc14-hard";

        private const float DrawnWaitSeconds = 20f;
        private const float ScanWaitSeconds = 10f;
        private const float SpawnWaitSeconds = 30f;
        /// <summary>Physics steps between two readings of the speed (half a second).</summary>
        private const int SampleSteps = 25;
        private const int SettleSteps = 2;
        /// <summary>How far from the cell's distance the scan may read the ship, besides what it closes in the
        /// five seconds at most before the scan: a wrong place must not pass for a right word.</summary>
        private const double PlaceToleranceMeters = 2.0, MaxReadSeconds = 5.0;

        /// <summary>One place beside a replay and what the window must say there; a null word means no row.</summary>
        private struct Cell
        {
            internal string Id;
            internal double Meters, ClosingSpeed;
            internal string Word;
            internal bool Warp;
        }

        private static readonly Cell[] Cells =
        {
            new Cell { Id = LimitShipId, Meters = 201.0, Word = null },
            new Cell { Id = LimitShipId, Meters = 199.0, Word = SpawnControlPresentation.StatusTooFarText },
            new Cell { Id = LimitShipId, Meters = 101.0, Word = SpawnControlPresentation.StatusTooFarText },
            new Cell { Id = LimitShipId, Meters = 99.0, Word = SpawnControlPresentation.StatusReadyText, Warp = true },
            new Cell { Id = LimitShipId, Meters = 60.0, ClosingSpeed = 1.1, Word = SpawnControlPresentation.StatusTooFastText },
            new Cell { Id = LimitShipId, Meters = 60.0, ClosingSpeed = 0.9, Word = SpawnControlPresentation.StatusReadyText, Warp = true },
            // Passing by: at most 4 s until the scan that is read, so the ship is between 70 and 150 m away.
            new Cell { Id = LimitShipId, Meters = 150.0, ClosingSpeed = 21.0, Word = null },
            new Cell { Id = LimitShipId, Meters = 190.0, ClosingSpeed = 19.0, Word = SpawnControlPresentation.StatusTooFarText },
            new Cell { Id = SoftPushId, Meters = 60.0, Word = SpawnControlPresentation.StatusReadyText, Warp = true },
            new Cell { Id = HardPushId, Meters = 60.0, Word = SpawnControlPresentation.StatusLeavesText, Warp = true },
        };

        [InGameTest(Category = "WarpToRealLimits", Scene = GameScenes.FLIGHT,
            Description = "Real Spawn Control's limits with the flown ship just inside and just outside each: 200 m and 20 m/s for the row, 100 m and 1 m/s for the Warp, 5 m/s of pushes for Ready; then the Warp at 99 m makes the ship real at the same distance")]
        public IEnumerator Limits_AreWhereTheOwnerSetThem()
        {
            ParsekFlight flight = ParsekFlight.Instance;
            Vessel active = FlightGlobals.ActiveVessel;
            if (flight == null || active == null
                || !GhostMapPresence.TryGetCommittedRecordingById(LimitShipId, out int index, out Recording rec))
            {
                InGameAssert.Skip("needs the recording " + LimitShipId + " (preset stations-at-the-limits)");
                yield break;
            }
            float deadline = Time.realtimeSinceStartup + DrawnWaitSeconds;
            while ((active.packed || !Drawn(flight, LimitShipId) || !Drawn(flight, SoftPushId) || !Drawn(flight, HardPushId))
                   && Time.realtimeSinceStartup < deadline)
                yield return null;
            InGameAssert.IsFalse(active.packed, "the flown ship is still on rails");
            InGameAssert.IsTrue(Drawn(flight, LimitShipId) && Drawn(flight, SoftPushId) && Drawn(flight, HardPushId),
                "the three replayed ships must be drawn");

            // Every cell is read before any is judged, so one flight tells of all the limits.
            var wrong = new List<string>();
            foreach (Cell cell in Cells)
            {
                yield return Put(flight, active, cell);
                int scan = flight.ProximityCheckGeneration;
                float scanDeadline = Time.realtimeSinceStartup + ScanWaitSeconds;
                // The first scan after the move measures the speed across it.
                while (flight.ProximityCheckGeneration < scan + 2 && Time.realtimeSinceStartup < scanDeadline)
                    yield return null;
                string seen = Read(flight, active, cell, out bool ok);
                ParsekLog.Info(Tag, seen);
                if (!ok)
                    wrong.Add(seen);
            }
            InGameAssert.IsTrue(wrong.Count == 0, wrong.Count + " limit(s) are not where they must be: " + string.Join(" | ", wrong));

            Cell press = Cells[3];
            yield return Put(flight, active, press);
            int before = flight.ProximityCheckGeneration;
            float pressDeadline = Time.realtimeSinceStartup + ScanWaitSeconds;
            while (flight.ProximityCheckGeneration < before + 2 && Time.realtimeSinceStartup < pressDeadline)
                yield return null;
            double apart = Apart(flight, active, LimitShipId).magnitude;
            flight.WarpToRecordingEnd(index, LimitShipId);
            double landed = Planetarium.GetUniversalTime();
            float spawnDeadline = Time.realtimeSinceStartup + SpawnWaitSeconds;
            while (rec.SpawnedVesselPersistentId == 0 && Time.realtimeSinceStartup < spawnDeadline)
                yield return null;
            Vessel real = FlightGlobals.Vessels.Find(v => v != null && v.persistentId == rec.SpawnedVesselPersistentId);
            // On rails a ship's GetWorldPos3D can still read the place from before the jump.
            while (real != null && (real.packed || active.packed) && Time.realtimeSinceStartup < spawnDeadline)
                yield return null;
            for (int i = 0; i < 3; i++)
                yield return new WaitForFixedUpdate();
            InGameAssert.IsTrue(real == null || (!real.packed && !active.packed), "the two ships did not come off rails after the Warp");
            double realApart = real != null ? Vector3d.Distance(real.GetWorldPos3D(), active.GetWorldPos3D()) : double.NaN;
            ParsekLog.Info(Tag, string.Format(IC, "press at={0:F1}m landedAt={1:F1} end={2:F1} real={3} realAt={4:F1}m",
                apart, landed, rec.EndUT, real != null, realApart));
            InGameAssert.IsTrue(Math.Abs(landed - rec.EndUT) < 0.5, "the Warp at 99 m did not reach the ship's end");
            InGameAssert.IsTrue(real != null, "the ship did not become real after the Warp at 99 m");
            InGameAssert.IsTrue(Math.Abs(realApart - apart) < 5.0, string.Format(IC,
                "the real ship stands at {0:F1} m, the replay stood at {1:F1} m", realApart, apart));
        }

        private static bool Drawn(ParsekFlight flight, string id)
            => flight.SpawnHost.TryGetDrawnGhostWorldPosition(id).HasValue;

        /// <summary>From the replay to the flown ship, by the two positions the scan itself reads.</summary>
        private static Vector3d Apart(ParsekFlight flight, Vessel active, string id)
        {
            Vector3d? ghost = flight.SpawnHost.TryGetDrawnGhostWorldPosition(id);
            InGameAssert.IsTrue(ghost.HasValue, "the replay " + id + " is not drawn any more");
            return active.GetWorldPos3D() - ghost.Value;
        }

        /// <summary>
        /// Puts the flown ship at the cell's distance on the side it came from, closing at the cell's speed. Twice:
        /// the first pass takes away the metres per second between two places on one orbit, the second what
        /// that left.
        /// </summary>
        private static IEnumerator Put(ParsekFlight flight, Vessel active, Cell cell)
        {
            for (int pass = 0; pass < 2; pass++)
            {
                // GetWorldPos3D is stock's cached CoMD, which a physics step renews: read at once after the first
                // pass's SetPosition it is the place from before the move, and the speed kilometres a second off.
                for (int i = 0; i < SettleSteps; i++)
                    yield return new WaitForFixedUpdate();
                yield return null;
                Vector3d from = Apart(flight, active, cell.Id);
                double fromUT = Planetarium.GetUniversalTime();
                for (int i = 0; i < SampleSteps; i++)
                    yield return new WaitForFixedUpdate();
                yield return null;
                Vector3d to = Apart(flight, active, cell.Id);
                double seconds = Planetarium.GetUniversalTime() - fromUT;
                InGameAssert.IsTrue(seconds > 0.1, "the clock stands still");
                Vector3d outward = to.normalized;
                Vector3d wanted = outward * -cell.ClosingSpeed;
                active.ChangeWorldVelocity(wanted - (to - from) / seconds);
                active.SetPosition((Vector3d)active.transform.position + outward * cell.Meters - to);
            }
        }

        private static string Read(ParsekFlight flight, Vessel active, Cell cell, out bool ok)
        {
            string word = null;
            bool warp = false, departure = false;
            double meters = Apart(flight, active, cell.Id).magnitude, speed = double.NaN;
            foreach (NearbySpawnCandidate c in flight.NearbySpawnCandidates)
            {
                if (c.drawnKey != cell.Id)
                    continue;
                SpawnCandidateRowPresentation row = SpawnControlPresentation.BuildRowPresentation(
                    c, Planetarium.GetUniversalTime(), ParsekFlight.SpawnWarpRadius, ParsekFlight.MaxRelativeSpeed, null);
                word = row.StatusText;
                warp = row.WarpButtonEnabled;
                departure = row.UsesDepartureWarp;
                meters = c.distance;
                speed = c.relativeSpeed;
            }
            int rows = flight.NearbySpawnCandidates.Count;
            bool placed = Math.Abs(meters - cell.Meters) <= PlaceToleranceMeters + cell.ClosingSpeed * MaxReadSeconds;
            ok = placed && word == cell.Word && warp == cell.Warp && rows == (cell.Word == null ? 0 : 1)
                && departure == (cell.Word == SpawnControlPresentation.StatusLeavesText);
            return string.Format(IC,
                "cell ship={0} put={1:F1}m closing={2:F1}m/s rows={3} status='{4}' warp={5} departure={6} "
                + "scan={7:F2}m {8:F3}m/s placed={9} expected='{10}' ok={11}",
                cell.Id, cell.Meters, cell.ClosingSpeed, rows, word ?? "none", warp, departure, meters, speed, placed,
                cell.Word ?? "none", ok);
        }
    }
}
