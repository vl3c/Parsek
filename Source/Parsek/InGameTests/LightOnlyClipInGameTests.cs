using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The read of a lamp clip from a part's model (<see cref="LightOnlyClips"/>, todo
    /// ANIMATED-LIGHT-COUNTS-AS-AN-ACTION) over every installed part: doors are never lamps, the labs
    /// of Station Science and the lamp clips of Lithobrake always are where they are installed.
    /// Lane PP-108 runs it on an install with mods.
    /// </summary>
    public class LightOnlyClipInGameTests
    {
        private static readonly HashSet<string> KnownLamps = new HashSet<string>(StringComparer.Ordinal)
        {
            "StnSciLab", "StnSciCyclo", "StnSciZoo", "StnSciSpectro", "LETlander2mX3", "LETbay2mOct1", "LETbay2mOct2",
        };

        private static readonly HashSet<string> KnownDoors = new HashSet<string>(StringComparer.Ordinal)
        {
            "ServiceBay.125.v2", "ServiceBay.250.v2", "mk2CargoBayS", "mk3CargoBayS", "dockingPort1",
        };

        [InGameTest(Category = "LightOnlyClips", Scene = GameScenes.SPACECENTER,
            Description = "Of all installed parts, no clip that moves the part reads as a lamp; stock bays and the shielded docking port move, the known lamp clips of mods only light")]
        public IEnumerator EveryClipOfTheInstalledParts_IsReadAsALampOrAMove()
        {
            var lamps = new List<string>();
            int clips = 0, doors = 0, known = 0, read = 0;
            List<AvailablePart> parts = PartLoader.LoadedPartsList;
            for (int i = 0; i < parts.Count; i++)
            {
                Part prefab = parts[i].partPrefab;
                if (prefab == null || prefab.Modules == null || prefab.FindModuleImplementing<ModuleAnimateGeneric>() == null)
                    continue;
                bool anyLamp = false, anyClip = false;
                for (int m = LightOnlyClips.BayClip; m < prefab.Modules.Count; m++)
                {
                    ModuleAnimateGeneric clip = LightOnlyClips.FindClip(prefab, m);
                    if (clip == null || string.IsNullOrEmpty(clip.animationName)) continue;
                    clips++;
                    anyClip = true;
                    if (!GhostVisualBuilder.ClipOnlyLights(prefab, clip.animationName)) continue;
                    anyLamp = true;
                    lamps.Add(parts[i].name + "/" + clip.animationName);
                    InGameAssert.IsTrue(GhostVisualBuilder.ClipMovesTransforms(prefab, clip.animationName) == false,
                        "the ghost builder poses " + parts[i].name + " by '" + clip.animationName + "', so it is no lamp");
                }
                if (KnownDoors.Contains(parts[i].name) && anyClip)
                {
                    doors++;
                    InGameAssert.IsFalse(anyLamp, parts[i].name + " moves, but reads as a lamp");
                }
                if (KnownLamps.Contains(parts[i].name))
                {
                    known++;
                    InGameAssert.IsTrue(anyLamp, parts[i].name + " only lights, but reads as moving");
                }
                if (++read % 10 == 0) yield return null;
            }
            ParsekLog.Info("TestRunner", string.Format(CultureInfo.InvariantCulture,
                "LightOnlyClips: clips={0} lamps={1} doorsChecked={2} knownLampsChecked={3} [{4}]",
                clips, lamps.Count, doors, known, string.Join(", ", lamps.ToArray())));
            InGameAssert.IsTrue(doors >= 3, "the stock bays and the shielded docking port are installed");
        }
    }
}
