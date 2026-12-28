using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// When Parsek put a ship into the world, so that at the Space Center and in the Tracking Station
    /// a failed spawn can be told from a ship the world destroys later (design 12.9.6). In flight
    /// <see cref="ParsekPlaybackPolicy.IsFreshSpawn"/> answers, from when it saw the ship stand.
    /// </summary>
    internal static class PutBackShips
    {
        /// <summary>How long a ship put back can still die of the spawn itself; see
        /// <c>VesselSpawner.SpawnDeathPhysicsWindowSeconds</c>, which is this in flight.</summary>
        internal const double SpawnDeathSeconds = 5.0;

        /// <summary>
        /// Outside flight every ship is unloaded and only the ground half of stock's
        /// <c>Vessel.CheckKill</c> can destroy one, for the first time 25 frames after it was made
        /// (decompiled <c>Vessel.PhysicsHoldExpired</c>). In time warp that is long after
        /// <see cref="SpawnDeathSeconds"/>, so these frames count too. More than 25 because the check
        /// runs in the physics step, which at a high frame rate comes only every few frames.
        /// </summary>
        internal const int FirstKillCheckFrames = 60;

        private static readonly Dictionary<uint, (double ut, int frame)> moments =
            new Dictionary<uint, (double ut, int frame)>();

        /// <summary>Test seam for the current frame (Unity's <c>Time.frameCount</c> otherwise).</summary>
        internal static Func<int> FrameForTesting;

        internal static void Note(uint pid, double ut)
        {
            int frame = CurrentFrame();
            foreach (uint old in moments.Where(m => !IsFresh(m.Value.ut, m.Value.frame, ut, frame))
                         .Select(m => m.Key).ToList())
                moments.Remove(old);
            moments[pid] = (ut, frame);
        }

        /// <summary>Would the loss of <paramref name="pid"/> now, at <paramref name="ut"/>, be a
        /// death of the spawn itself?</summary>
        internal static bool IsFresh(uint pid, double ut)
            => moments.TryGetValue(pid, out var at) && IsFresh(at.ut, at.frame, ut, CurrentFrame());

        /// <summary>Pure half. A clock behind the put-back was turned back by a load.</summary>
        internal static bool IsFresh(double putBackUT, int putBackFrame, double ut, int frame)
            => ut >= putBackUT
               && (ut - putBackUT < SpawnDeathSeconds
                   || frame - putBackFrame <= FirstKillCheckFrames);

        private static int CurrentFrame() => FrameForTesting != null ? FrameForTesting() : UnityFrame();

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int UnityFrame() => Time.frameCount;

        internal static void ResetForTesting()
        {
            moments.Clear();
            FrameForTesting = null;
        }
    }
}
