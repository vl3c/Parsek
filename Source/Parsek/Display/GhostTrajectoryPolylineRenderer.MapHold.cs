using System.Globalization;
using UnityEngine;

namespace Parsek.Display
{
    // The flight-path lines while another mod flies the map camera (MapPictureHold).
    internal static partial class GhostTrajectoryPolylineRenderer
    {
        internal sealed partial class Driver
        {
            private int mapHoldFrames;
            private int mapHoldStillShown;

            /// <summary>
            /// The draw pass of a frame on which the lines are held off: nothing the walk decided is
            /// drawn and every line of the frames before goes off (Draw3D is one-shot, a line stays
            /// until it is switched off). The walk itself runs on, so who owns which line is as ever.
            /// It runs after every LateUpdate, so it also counts, for the log, the replays whose
            /// stock line or icon is still on for this picture; that count must stay 0.
            /// </summary>
            private void HoldMapLines(int frame)
            {
                if (precullDrawnFrame == frame) return;
                precullDrawnFrame = frame;
                pendingDraws.Clear();
                pendingForwardArcs.Clear();
                pendingBridges.Clear();
                int legs = RunDeactivationSweep(frame);
                lastSweepDeactivatedCount = legs;
                int arcs = RunForwardArcDeactivationSweep(frame);
                int bridges = RunBridgeDeactivationSweep(frame);
                mapHoldStillShown = Mathf.Max(mapHoldStillShown, CountStockLinesShown());
                if (mapHoldFrames++ == 0)
                    ParsekLog.Info(DriverTag, string.Format(CultureInfo.InvariantCulture,
                        "Map lines off while another mod flies the camera: by={0} scene={1} legs={2} arcs={3} bridges={4}",
                        MapPictureHold.Current().By, HighLogic.LoadedScene, legs, arcs, bridges));
            }

            private void NoteMapLinesBack()
            {
                if (mapHoldFrames == 0 || MapPictureHold.LinesHidden) return;
                ParsekLog.Info(DriverTag, string.Format(CultureInfo.InvariantCulture,
                    "Map lines no longer held off: frames={0} stockStillShown={1} scene={2}",
                    mapHoldFrames, mapHoldStillShown, HighLogic.LoadedScene));
                mapHoldFrames = 0;
                mapHoldStillShown = 0;
            }

            private static int CountStockLinesShown()
            {
                int shown = 0;
                foreach (uint pid in GhostMapPresence.ghostMapVesselPids)
                {
                    if (!FlightGlobals.FindVessel(pid, out Vessel v) || v == null || v.orbitRenderer == null)
                        continue;
                    var line = v.orbitRenderer.OrbitLine;
                    if ((line != null && line.active)
                        || v.orbitRenderer.drawIcons != OrbitRendererBase.DrawIcons.NONE)
                        shown++;
                }
                return shown;
            }

            /// <summary>Hides every seam bridge line not drawn this frame. Entries are classes, so the
            /// in-place change never invalidates the enumerator.</summary>
            private int RunBridgeDeactivationSweep(int frame)
            {
                int deactivated = 0;
                foreach (var kvp in bridgeLineByRecording)
                {
                    var entry = kvp.Value;
                    if (entry.line != null && entry.line.active && entry.lastDrawnFrame != frame)
                    {
                        entry.line.active = false;
                        deactivated++;
                    }
                }
                return deactivated;
            }
        }
    }
}
