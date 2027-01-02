using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using CommNet;
using UnityEngine;

namespace Parsek
{
    // The watch over the flown ship (plan R9, section 2, layer 1): what the running game knows of it and a recording does not. What is noted
    // and when is FlightNoteWatch's; this file holds the live reads and writes into the tree recording, as the delta-v snapshots do.
    public partial class FlightRecorder
    {
        private const string NotesTag = "FlightNotes";

        /// <summary>
        /// Off unless the loaded save records the facts that only a race reads (<see cref="FactCapture.Armed"/>, which the entry layer sets and the
        /// next load clears), or a test asks for it. Asked as a recording begins.
        /// </summary>
        private static bool NotesAreOn => FactCapture.Armed || NotesOnForTesting;

        internal static bool NotesOnForTesting;

        private readonly FlightNoteWatch noteWatch = new FlightNoteWatch();
        private LiveNotedShip notedShip;
        private string notesRecordingId;
        private bool notesSubscribed;
        private FlightNoteCost noteCost;

        private void BeginFlightNotes(Vessel v, bool isPromotion)
        {
            EndFlightNotes();
            if (!NotesAreOn || v == null || v.isEVA)
                return;
            notesRecordingId = ActiveTree?.ActiveRecordingId;
            Recording target = NotesRecording();
            if (target == null)
            {
                ParsekLog.Verbose(NotesTag, "No watch: tree recording '" + (notesRecordingId ?? "(none)") + "' not found");
                return;
            }
            notedShip = new LiveNotedShip(v);
            noteCost = new FlightNoteCost();
            noteWatch.Begin(notedShip, target.FlightNotes, WriteFlightNote, ReadDeltaVUniversalTime(), !isPromotion && IsAtLaunch(v));
            ParsekLog.Verbose(NotesTag, NotesBeganLine(notesRecordingId, v.vesselName, notedShip.PartCount, isPromotion,
                target.FlightNotes?.Count - noteWatch.Written ?? 0, noteWatch.Written));
        }

        internal static string NotesBeganLine(string recordingId, string vesselName, int parts, bool isPromotion, int had, int wrote)
        {
            return string.Format(CultureInfo.InvariantCulture, "Watch began: rec={0} vessel=\"{1}\" parts={2} promotion={3} had={4} wrote={5}",
                recordingId, vesselName, parts, isPromotion, had, wrote);
        }

        /// <summary>Each physics tick, on rails too.</summary>
        private void TickFlightNotes(Vessel v)
        {
            if (!noteWatch.IsOn || v == null || v.persistentId != RecordingVesselId || !ReferenceEquals(v, notedShip.Vessel))
                return;
            long began = Stopwatch.GetTimestamp();
            noteWatch.Tick(ReadDeltaVUniversalTime(), ReadNotesClock());
            noteCost.Add(Stopwatch.GetTimestamp() - began);
        }

        /// <summary>Writes the exact bests, so that nothing that ends or is saved here lacks them.</summary>
        internal void FlushFlightNotes(string reason, bool isStop)
        {
            if (!noteWatch.IsOn)
                return;
            int before = noteWatch.Written;
            noteWatch.Flush(ReadDeltaVUniversalTime(), isStop && notedShip.Vessel != null);
            List<FlightNote> notes = NotesRecording()?.FlightNotes;
            string line = NotesKeptLine(notesRecordingId, reason, notes?.Count ?? 0, noteWatch.Written, noteWatch.Written - before);
            if (!isStop)
            {
                ParsekLog.Verbose(NotesTag, line);
                return;
            }
            ParsekLog.Info(NotesTag, line);
            ParsekLog.Verbose(NotesTag, noteCost.Line(notesRecordingId));
        }

        internal static string NotesKeptLine(string recordingId, string reason, int kept, int written, int now)
        {
            return string.Format(CultureInfo.InvariantCulture, "Notes of {0} ({1}): kept={2} written={3} now={4}", recordingId, reason, kept, written, now);
        }

        /// <summary>The stop of a recording keeps the watch, because a stop that was a false alarm goes on; this ends it.</summary>
        private void EndFlightNotes()
        {
            if (!noteWatch.IsOn)
                return;
            noteWatch.End();
            notedShip = null;
        }

        /// <summary>With the other events of the ship, so that a recorder that stopped hears nothing more.</summary>
        private void SubscribeNotes(bool on)
        {
            if (on == notesSubscribed || on && !NotesAreOn)
                return;
            notesSubscribed = on;
            if (on)
                GameEvents.OnScienceRecieved.Add(OnScienceForNotes);
            else
                GameEvents.OnScienceRecieved.Remove(OnScienceForNotes);
        }

        private Recording NotesRecording()
        {
            Recording rec = null;
            if (!string.IsNullOrEmpty(notesRecordingId))
                ActiveTree?.Recordings?.TryGetValue(notesRecordingId, out rec);
            return rec;
        }

        private bool WriteFlightNote(FlightNote note)
        {
            Recording target = NotesRecording();
            if (target == null)
            {
                ParsekLog.VerboseRateLimited(NotesTag, "no-target", "Note not kept: tree recording '" + notesRecordingId + "' not found", 5.0);
                return false;
            }
            return FlightNoteList.Insert(ref target.FlightNotes, note);
        }

        /// <summary>Stock pays a transmission out piece by piece and names the ship and the subject, not the antenna.</summary>
        private void OnScienceForNotes(float science, ScienceSubject subject, ProtoVessel source, bool reverseEngineered)
        {
            if (!IsRecording || notedShip == null || source == null || !ReferenceEquals(source, notedShip.Vessel.protoVessel))
                return;
            object antenna = notedShip.Sending(subject);
            float gain = HighLogic.CurrentGame.Parameters.Career.ScienceGainMultiplier;
            if (antenna != null && gain > 0)
                noteWatch.Sent(antenna, science / gain, ReadDeltaVUniversalTime());
        }

        /// <summary>A recording starts on the pad, or with the first stage.</summary>
        private static bool IsAtLaunch(Vessel v) => v.situation == Vessel.Situations.PRELAUNCH || v.missionTime < 10;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static double ReadNotesClock() => Time.realtimeSinceStartup;

        /// <summary>The flown ship in the running game. The lists of its modules are built again when it has other parts.</summary>
        internal sealed class LiveNotedShip : INotedShip
        {
            /// <summary>An orbit read off two samples is not exact, so the reading of a flight asks for this much above the air or the ground too.</summary>
            private const double OrbitMargin = 2000;
            private const string OreName = "Ore";

            internal readonly Vessel Vessel;
            private readonly List<ModuleEngines> engines = new List<ModuleEngines>();
            private readonly List<ModuleDataTransmitter> antennas = new List<ModuleDataTransmitter>();
            private readonly List<ModuleResourceHarvester> drills = new List<ModuleResourceHarvester>();
            private readonly List<Part> thermometers = new List<Part>();
            private bool hasBarometer;
            private Part gravityDetector;
            private int listedParts = -1;
            private CelestialBody namedBody;
            private string worldName;

            internal LiveNotedShip(Vessel vessel)
            {
                Vessel = vessel;
            }

            public double GForce => Vessel.geeForce;
            public bool IsDown => Vessel.LandedOrSplashed || Vessel.situation == Vessel.Situations.PRELAUNCH;
            public double SinkSpeed => -Vessel.verticalSpeed;

            /// <summary>By the name that the samples of a recording have. Unity makes a new string each time it is asked for one.</summary>
            public string World
            {
                get
                {
                    CelestialBody body = Vessel.mainBody;
                    if (!ReferenceEquals(body, namedBody))
                    {
                        namedBody = body;
                        worldName = body != null ? body.name : null;
                    }
                    return worldName;
                }
            }

            public bool InOrbit
            {
                get
                {
                    CelestialBody body = Vessel.mainBody;
                    return Vessel.situation == Vessel.Situations.ORBITING && Vessel.orbit != null && body != null
                        && Vessel.orbit.PeA >= (body.atmosphere ? body.atmosphereDepth : 0) + OrbitMargin;
                }
            }

            public int PartCount => Vessel.parts?.Count ?? 0;

            /// <summary><c>ModuleEngines.finalThrust</c> is in kN and 0 for an engine that does not run (KSP 1.12.5).</summary>
            public double Thrust
            {
                get
                {
                    ListModules();
                    double sum = 0;
                    for (int i = 0; i < engines.Count; i++)
                    {
                        if (engines[i] != null)
                            sum += engines[i].finalThrust;
                    }
                    return sum;
                }
            }

            /// <summary>Stock's <c>CanComm</c>: extended and whole. The antenna in a pod is of type INTERNAL.</summary>
            public double Antennas
            {
                get
                {
                    Vessel.Situations at = Vessel.situation;
                    if (at != Vessel.Situations.ORBITING && at != Vessel.Situations.SUB_ORBITAL && at != Vessel.Situations.ESCAPING)
                        return double.NaN;
                    ListModules();
                    int count = 0;
                    for (int i = 0; i < antennas.Count; i++)
                    {
                        if (antennas[i] != null && antennas[i].antennaType != AntennaType.INTERNAL && antennas[i].CanComm())
                            count++;
                    }
                    return count;
                }
            }

            public double Hottest => Temperature(false);
            public double Coldest => Temperature(true);

            /// <summary>What the instrument shows is the temperature of its own part (<c>ModuleEnviroSensor.FixedUpdate</c>, KSP 1.12.5).</summary>
            private double Temperature(bool least)
            {
                ListModules();
                double found = double.NaN;
                for (int i = 0; i < thermometers.Count; i++)
                {
                    if (thermometers[i] == null)
                        continue;
                    double t = thermometers[i].temperature;
                    if (double.IsNaN(found) || (least ? t < found : t > found))
                        found = t;
                }
                return found;
            }

            /// <summary>Stock's barometer shows nothing at or below 0.0001 kPa.</summary>
            public double Pressure
            {
                get
                {
                    ListModules();
                    return hasBarometer && Vessel.staticPressurekPa > 0.0001 ? Vessel.staticPressurekPa : double.NaN;
                }
            }

            /// <summary>Stock's gravity detector reads at most three radii above a world.</summary>
            public double Gravity
            {
                get
                {
                    ListModules();
                    if (gravityDetector == null || Vessel.orbit == null || Vessel.mainBody == null || Vessel.orbit.altitude > Vessel.mainBody.Radius * 3)
                        return double.NaN;
                    return FlightGlobals.getGeeForceAtPosition(gravityDetector.transform.position).magnitude;
                }
            }

            /// <summary>Where the game plays without signals, every ship has one everywhere, so there is none to measure.</summary>
            public double Signal
            {
                get
                {
                    if (!CommNetScenario.CommNetEnabled || Vessel.connection == null || !Vessel.connection.IsConnectedHome)
                        return double.NaN;
                    CelestialBody home = FlightGlobals.GetHomeBody();
                    return home != null ? (Vessel.GetWorldPos3D() - home.position).magnitude : double.NaN;
                }
            }

            /// <summary>As the drill itself asks (<c>ModuleResourceHarvester.PrepareRecipe</c>, KSP 1.12.5), which stops by itself off the ground.</summary>
            public double Ore
            {
                get
                {
                    ListModules();
                    if (ResourceMap.Instance == null || !Vessel.Landed || Vessel.mainBody == null)
                        return double.NaN;
                    for (int i = 0; i < drills.Count; i++)
                    {
                        if (drills[i] == null || !drills[i].IsActivated || drills[i].HarvesterType != (int)HarvestTypes.Planetary || drills[i].ResourceName != OreName)
                            continue;
                        return ResourceMap.Instance.GetAbundance(new AbundanceRequest
                        {
                            Altitude = Vessel.altitude, BodyId = Vessel.mainBody.flightGlobalsIndex, CheckForLock = false, Latitude = Vessel.latitude,
                            Longitude = Vessel.longitude, ResourceType = HarvestTypes.Planetary, ResourceName = OreName,
                        });
                    }
                    return double.NaN;
                }
            }

            public bool IsSending(object antenna)
            {
                var sender = antenna as ModuleDataTransmitter;
                return sender != null && sender.IsBusy();
            }

            /// <summary>The antenna that sends this subject now; null for none.</summary>
            internal object Sending(ScienceSubject subject)
            {
                ListModules();
                FieldInfo stream = typeof(ModuleDataTransmitter).GetField("commStream", BindingFlags.Instance | BindingFlags.NonPublic);
                for (int i = 0; i < antennas.Count; i++)
                {
                    if (antennas[i] != null && antennas[i].IsBusy() && ReferenceEquals((stream?.GetValue(antennas[i]) as RnDCommsStream)?.subject, subject))
                        return antennas[i];
                }
                return null;
            }

            /// <summary>
            /// The weight as stock adds it (<c>Vessel.GetTotalMass</c>), the value as stock prices a ship (<c>ShipConstruction.GetPartCosts</c>):
            /// the part as it is, less what its tanks could hold, and what they do hold. Launch clamps stay on the ground, and a caught asteroid
            /// or comet is no part of a ship: each game has its own.
            /// </summary>
            public bool Weigh(out double weight, out double value, out int parts)
            {
                weight = value = 0;
                parts = 0;
                for (int i = 0; i < PartCount; i++)
                {
                    Part part = Vessel.parts[i];
                    if (part == null || part.partInfo == null || IsNoPartOfAShip(part))
                        continue;
                    parts++;
                    weight += part.mass + part.GetResourceMass();
                    value += part.partInfo.cost + part.GetModuleCosts(part.partInfo.cost);
                    for (int r = 0; r < part.Resources.Count; r++)
                        value -= (part.Resources[r].maxAmount - part.Resources[r].amount) * part.Resources[r].info.unitCost;
                }
                return parts > 0;
            }

            private static bool IsNoPartOfAShip(Part part)
            {
                for (int i = 0; i < part.Modules.Count; i++)
                {
                    PartModule module = part.Modules[i];
                    if (module is LaunchClamp || module is ModuleAsteroid || module is ModuleComet)
                        return true;
                }
                return false;
            }

            private void ListModules()
            {
                if (listedParts == PartCount)
                    return;
                listedParts = PartCount;
                engines.Clear();
                antennas.Clear();
                drills.Clear();
                thermometers.Clear();
                hasBarometer = false;
                gravityDetector = null;
                for (int i = 0; i < listedParts; i++)
                {
                    Part part = Vessel.parts[i];
                    for (int m = 0; m < (part?.Modules?.Count ?? 0); m++)
                    {
                        PartModule module = part.Modules[m];
                        if (module is ModuleEngines engine)
                            engines.Add(engine);
                        else if (module is ModuleDataTransmitter antenna)
                            antennas.Add(antenna);
                        else if (module is ModuleResourceHarvester drill)
                            drills.Add(drill);
                        else if (module is ModuleEnviroSensor sensor)
                        {
                            if (sensor.sensorType == ModuleEnviroSensor.SensorType.TEMP)
                                thermometers.Add(part);
                            else if (sensor.sensorType == ModuleEnviroSensor.SensorType.PRES)
                                hasBarometer = true;
                            else if (sensor.sensorType == ModuleEnviroSensor.SensorType.GRAV)
                                gravityDetector = part;
                        }
                    }
                }
            }
        }
    }
}
