using System;
using System.Collections.Generic;
using HarmonyLib;

namespace Parsek.Patches
{
    /// <summary>
    /// The crew the stock game seats by itself: every such seat is filled by
    /// <c>KerbalRoster.DefaultCrewForVessel(ConfigNode, VesselCrewManifest, bool, bool)</c> (KSP
    /// 1.12.5: the editor's start, its Reset button, a part added to the ship, a launch without a
    /// manifest and the launch site's ship window), and no seat the player fills is. A kerbal whose
    /// next flight closes a Re-Fly for good (rewind design 1.8, rule 10,
    /// <see cref="ReFlyClosingCrew"/>) gives such a seat to somebody else while anybody is free. One
    /// who already sat in the manifest the player had (<c>previous</c>) stays: the player saw his row
    /// and kept him, or chose him.
    /// </summary>
    [HarmonyPatch(typeof(KerbalRoster), nameof(KerbalRoster.DefaultCrewForVessel))]
    internal static class CrewDefaultManifestPatch
    {
        private const string Tag = "CrewAutoAssign";

        static void Postfix(KerbalRoster __instance, VesselCrewManifest __result, VesselCrewManifest previous)
        {
            if (__result == null) return;
            if (ParsekGameModeGate.CheckInert("CrewDefaultManifestPatch.Postfix")) return; // S9 game-mode gate
            try
            {
                ReFlyClosingCrew.Refresh(CommittedFutureIndexCache.CurrentUT(), "default-crew");
                GiveSeatsToOthers(__instance, __result, previous);
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited(Tag, "default-crew-failed",
                    $"default crew check failed ({ex.GetType().Name}: {ex.Message}) - stock's crew stays");
            }
        }

        /// <summary>Replaces each such kerbal in <paramref name="manifest"/>. Returns how many.</summary>
        internal static int GiveSeatsToOthers(
            KerbalRoster roster, VesselCrewManifest manifest, VesselCrewManifest previous)
        {
            int replaced = 0, kept = 0;
            List<string> free = null;
            foreach (PartCrewManifest part in manifest.PartManifests)
            {
                if (part?.partCrew == null) continue;
                for (int i = 0; i < part.partCrew.Length; i++)
                {
                    string name = part.partCrew[i];
                    ProtoCrewMember seated = string.IsNullOrEmpty(name) ? null : roster[name];
                    if (seated == null || !ReFlyClosingCrew.Closes(name)
                        || (previous != null && previous.Contains(seated)))
                        continue;
                    if (free == null)
                        free = CrewAutoAssignPatch.FreeKerbals(roster, LedgerOrchestrator.Kerbals, manifest, previous);
                    string other = CrewAutoAssignPatch.PickNextFree(free, n => roster[n].trait == KerbalRoster.pilotTrait,
                        seated.trait == KerbalRoster.pilotTrait, ReFlyClosingCrew.Closes);
                    if (other == null || ReFlyClosingCrew.Closes(other))
                    {
                        kept++;
                        continue;
                    }
                    free.Remove(other);
                    part.RemoveCrewFromSeat(i);
                    part.AddCrewToSeat(roster[other], i);
                    replaced++;
                    ParsekLog.Verbose(Tag,
                        $"Seated '{other}' instead of '{name}' in part '{part.PartInfo?.title ?? "unknown"}' " +
                        $"seat {i}: a flight of '{name}' would close a Re-Fly");
                }
            }
            if (replaced + kept > 0)
                ParsekLog.Info(Tag, $"Default crew: {replaced} kerbal(s) whose flight closes a Re-Fly replaced, " +
                    $"{kept} kept because nobody else is free");
            return replaced;
        }
    }
}
