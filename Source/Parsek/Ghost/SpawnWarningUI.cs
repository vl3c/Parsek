using System;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Pure static text builder for the ghost chain-status line (the Status cell's hover).
    /// All methods are internal static for testability, with no Unity dependencies beyond
    /// what callers provide.
    /// <para>The pre-spawn PROXIMITY WARNING pair that used to live here
    /// (<c>ShouldShowWarning</c> / <c>FormatWarningText</c>, with
    /// <c>SpawnCollisionDetector.CheckWarningProximity</c> behind them) was deleted
    /// 2026-09-11: it had no call site, and this header used to claim "OnGUI rendering is
    /// handled by ParsekFlight", which was never true. Nothing rendered it, so the
    /// "move vessel to clear" advice a player would most want never reached the game
    /// (GUI census D2). It is not wired up instead because there is nowhere to put it: the
    /// Real Spawn Control window warps, it does not confirm a spawn - the spawn itself is
    /// automatic - and no spawn-confirm dialog exists anywhere in the mod. Bringing the
    /// warning back is a feature with a surface decision, not a wiring job; the census's
    /// exposure gaps carry it.</para>
    /// </summary>
    internal static class SpawnWarningUI
    {
        private const string Tag = "SpawnWarning";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private const float LabelWidth = 250f;
        private const float LabelHeight = 40f;

        /// <summary>Where the label of a ghost goes, in GUI units; false when the ghost is behind the
        /// camera or off the screen.</summary>
        /// <param name="screenPos">From <c>Camera.WorldToScreenPoint</c>: y counts from the bottom.</param>
        internal static bool TryPlaceGhostLabel(Vector3 screenPos, float screenWidth, float screenHeight, out Rect rect)
        {
            rect = new Rect(screenPos.x - LabelWidth / 2f, screenHeight - screenPos.y - LabelHeight, LabelWidth, LabelHeight);
            return screenPos.z >= 0f && screenPos.x >= 0f && screenPos.x <= screenWidth
                && screenPos.y >= 0f && screenPos.y <= screenHeight;
        }

        /// <summary>The owner's text S2-G6 (2026-12-29).</summary>
        internal const string StatusSpawnBlocked =
            "Spawn blocked: something stands on its spot. It appears when the spot is clear.";

        internal const string TerminatedStatus =
            "Ghost: this ship was lost, recovered or dismantled later, so it does not come back.";

        /// <summary>
        /// Pure: compute chain status text for display in the recording list UI.
        /// Active chain: "Ghost until {date}, then the real ship appears."
        /// Terminated chain (Destroyed, Recovered or Disassembled,
        /// <c>GhostChainWalker.IsChainTerminatingTerminal</c>): "Ghost: this ship was lost, ..."
        /// (both owner, 2026-12-29)
        /// Blocked chain: <see cref="StatusSpawnBlocked"/>
        /// </summary>
        /// <param name="formatDate">Writes a game time as a calendar date.</param>
        internal static string FormatChainStatus(
            GhostChain chain, string vesselName, Func<double, string> formatDate)
        {
            if (chain == null)
            {
                ParsekLog.Verbose(Tag, "FormatChainStatus: null chain");
                return null;
            }

            string name = string.IsNullOrEmpty(vesselName) ? "(unknown)" : vesselName;
            string status;

            if (chain.SpawnBlocked)
            {
                // Also after an exhausted walkback: the ghost stays and the spawn retries until the
                // spot is clear (operator ruling 2026-10-01).
                status = StatusSpawnBlocked;
            }
            else if (chain.IsTerminated)
            {
                status = TerminatedStatus;
            }
            else
            {
                string date = formatDate?.Invoke(chain.SpawnUT);
                status = string.IsNullOrEmpty(date)
                    ? "Ghost until the real ship appears."
                    : "Ghost until " + date + ", then the real ship appears.";
            }

            ParsekLog.VerboseRateLimited(Tag, "chain-status",
                string.Format(IC,
                    "FormatChainStatus: vessel={0} spawnUT={1} terminated={2} blocked={3} walkbackExhausted={4} -> \"{5}\"",
                    name, chain.SpawnUT.ToString("F0", IC), chain.IsTerminated, chain.SpawnBlocked,
                    chain.WalkbackExhausted, status));

            return status;
        }
    }
}
