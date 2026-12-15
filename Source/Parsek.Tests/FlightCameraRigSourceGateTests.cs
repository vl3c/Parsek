using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The flight camera hangs under the vessel or ghost it looks at, and mods hang helper
    /// renderers on the camera. A sweep that switches off "everything under this part" must leave
    /// the camera's rig alone (todo REWATCH-CLOSE-ZOOM-SCREEN-BREAKS). The walk needs live Unity
    /// objects, so lane MRW-11 proves it in game and these cells pin the wiring.
    /// </summary>
    public class FlightCameraRigSourceGateTests
    {
        private static string ReadCode(params string[] parts)
        {
            string dir = AppContext.BaseDirectory;
            for (int i = 0; i < 10 && !string.IsNullOrEmpty(dir); i++)
            {
                if (Directory.Exists(Path.Combine(dir, "scripts")) && Directory.Exists(Path.Combine(dir, "Source")))
                {
                    string src = File.ReadAllText(
                        Path.Combine(new[] { dir, "Source", "Parsek" }.Concat(parts).ToArray()));
                    src = Regex.Replace(src, @"/\*.*?\*/", "", RegexOptions.Singleline);
                    return Regex.Replace(src, @"//[^\n]*", "");
                }
                dir = Path.GetDirectoryName(dir);
            }
            throw new InvalidOperationException("repo root not found from " + AppContext.BaseDirectory);
        }

        // Fails if: the drone goes back to a renderer sweep of its own, which switched off the
        // Deferred mod's camera quad at the rewatch adopt.
        [Fact]
        public void CameraDrone_HidesItsPartsOnlyThroughTheSharedSweep()
        {
            string code = ReadCode("Controllers", "CameraDrone.cs");
            Assert.Contains("GhostMapPresence.DisableOwnCollidersAndRenderers(v,", code);
            Assert.DoesNotContain("GetComponentsInChildren<Renderer>", code);
            Assert.DoesNotContain("GetComponentsInChildren<Collider>", code);
        }

        // Fails if: the shared sweep disables a collider or renderer before asking whether it
        // belongs to the flight camera.
        [Theory]
        [InlineData("cs[c]")]
        [InlineData("rs[r]")]
        public void SharedSweep_AsksForTheCameraRigBeforeEveryDisable(string item)
        {
            string code = ReadCode("Ghost", "GhostMapPresence.ProtoVesselLifecycle.cs");
            int guard = code.IndexOf("if (IsUnderFlightCamera(" + item + ".transform))", StringComparison.Ordinal);
            int disable = code.IndexOf(item + ".enabled = false;", StringComparison.Ordinal);
            Assert.True(guard >= 0, "no camera guard for " + item);
            Assert.True(disable > guard, "the disable of " + item + " comes before its camera guard");
            Assert.Equal(disable, code.LastIndexOf(item + ".enabled = false;", StringComparison.Ordinal));
        }

        // Fails if: the reentry sheath redraws the camera's helper quad after a decouple on the
        // watched ghost rebuilds its mesh list.
        [Fact]
        public void ReentrySheath_SkipsTheCameraRig()
        {
            string code = ReadCode("Ghost", "GhostVisualBuilder.HeatAndReentryFx.cs");
            int start = code.IndexOf("List<FireShellMesh> CollectFireShellMeshes(", StringComparison.Ordinal);
            int guard = code.IndexOf("if (GhostMapPresence.IsUnderFlightCamera(mf.transform)) continue;", StringComparison.Ordinal);
            int add = code.IndexOf("shellMeshes.Add(", StringComparison.Ordinal);
            Assert.True(start >= 0 && guard > start && add > guard);
        }
    }
}
