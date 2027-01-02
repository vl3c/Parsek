using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Parsek
{
    /// <summary>
    /// The craft's look as rivals get it: the snapshot of the ghost with nothing in it but what the
    /// ghost is built from (design 4.3, 7.6). The list below names what is KEPT, so a value nobody
    /// thought of stays at home: a crew member, an action group, a note, stored science, a mod's own
    /// settings.
    ///
    /// <para>It goes from text to text, a stretch at a time, and builds no node: stock's reader takes
    /// 30 ms for a large craft in one piece, and stock's writer decides about line ends and blanks,
    /// which the file's name depends on.</para>
    ///
    /// <para>The craft's own name is not in it. It can be a kerbal's, the ghost is not built from it,
    /// and the standing says it (<see cref="RacePublicNames"/>).</para>
    /// </summary>
    internal sealed class PublicGhostProjection
    {
        internal const string ReasonUnreadable = "ghost-unreadable";
        internal const string ReasonBadNumber = "ghost-bad-number";
        internal const string ReasonNoParts = "ghost-no-parts";
        internal const string ReasonUnsafeText = "ghost-unsafe-text";

        /// <summary>The names kept in a node. A child node that is not named goes with all that is in it.</summary>
        internal sealed class PublicKeys
        {
            internal readonly HashSet<string> Values;
            internal readonly Dictionary<string, PublicKeys> Nodes = new Dictionary<string, PublicKeys>(StringComparer.Ordinal);
            /// <summary>Of them, those that say where the craft or a part is: left out, the part would be
            /// somewhere else.</summary>
            internal readonly HashSet<string> Places = new HashSet<string>(StringComparer.Ordinal);

            internal PublicKeys(params string[] values)
            {
                Values = new HashSet<string>(values, StringComparer.Ordinal);
            }

            internal PublicKeys PlacedBy(params string[] places)
            {
                Values.UnionWith(places);
                Places.UnionWith(places);
                return this;
            }

            internal PublicKeys With(string node, PublicKeys kept)
            {
                Nodes.Add(node, kept);
                return this;
            }
        }

        /// <summary>One set of engines or covers of a booster (<c>GhostMeshSwitches.AddEngineSets</c>): each line
        /// is the name of an object of the model and whether the player left it on.</summary>
        private static readonly PublicKeys EngineSet = new PublicKeys();

        /// <summary>
        /// One list for every module, not one per module name: the ghost builder finds many modules by
        /// the class of the prefab's module, which a mod may derive and rename. The node of every
        /// module stays with its name, even with nothing else in it, because the n-th module of a
        /// name in the snapshot is the n-th of the prefab. The fields of the modules in
        /// <see cref="ModPartModuleTable"/> and of the paint mods (<see cref="PartPaint"/>) are added from
        /// those tables, and for those modules alone.
        /// </summary>
        private static readonly PublicKeys Module = new PublicKeys(
                "name", "moduleID",
                // Animations, deployed parts, gear, ladders, control surfaces.
                "animTime", "animSwitch", "animState", "animStates", "state", "stateString", "StateName",
                "deployState", "deployPercent", "deploy", "aeroDeployAngle", "deployAngle", "isDeployed",
                "isDamaged", "LegExtension",
                // Parachutes.
                "persistentState", "reverseOrientation", "size", "originalSize", "caseId", "depState", "currentArea",
                // Lamps.
                "isOn", "isBlinking", "blinkRate", "lightR", "lightG", "lightB", "movementTransformName",
                "rotationAngle", "pitchAngle", "lampOn", "lightRangeOverride", "spotAngleOverride",
                // Aviation Lights: how a lamp was set up in the editor.
                "Color", "Intensity", "Range", "spotLight", "FlashOn", "FlashOff", "Interval",
                // Shrouds, fairings, decouplers, structural nodes.
                "isJettisoned", "activejettisonName", "shroudHideOverride", "fsm", "nArcs", "visibilityState",
                "spawnState", "showMesh", "parsekStructureShown", "NodeSetIdx", "isDecoupled",
                // Which look of the part: variant, subtype, size, flag.
                "currentVariant", "selectedVariant", "variantName", "moduleVariantName", "currentSubtype",
                "currentScaleFactor", "currentScale", "defaultScale", "active", "available", "DryCost",
                "OriginalCrewCapacity", "currentflagUrl", "flagSize", "flagDisplayed", "displayingPortrait",
                "isMirrored", "nominalAmountRecip",
                // Engines, propellers, robotics.
                "thrustPercentage", "independentThrottle", "runningPrimary", "targetExtension", "targetAngle",
                "mirrorRotation", "reverseThrust", "inverted", "servoTransformPosition", "servoTransformRotation",
                // Infernal Robotics: how a joint stands and the part's size.
                InfernalRoboticsServo.SwapKey, InfernalRoboticsServo.CommandedPositionKey,
                InfernalRoboticsServo.Correction0Key, InfernalRoboticsServo.Correction1Key,
                InfernalRoboticsServo.SizeFactorKey,
                // The part packs: which mesh and paint is shown (GhostMeshSwitches), a fairing's walls
                // (GhostAdjustableFairing), a propeller's blades and engine (PropellerTweakPlan), a garage's
                // model and its extra meshes (GhostAttachedMeshes), the side a gear is mounted on.
                "selectedObject", "selectedTexture", "isSideA", "selectedIndex", "toggleSoot", "numSegments",
                "bladeNumber", "bladeLengthSlider", "engineLengthSlider", "invertMotion", "numModel", "transformsVisible",
                "CurrentSelection", "IsActive", "greeblesActive", "activeEngineType",
                // A test weight's size, a balloon's, the turns a control surface leaves out.
                "baseDiameter", "height", "minAtmoPressure", "maxAtmoPressure", "minScale", "maxScale",
                "ignorePitch", "ignoreYaw", "ignoreRoll",
                // A B9 clip, a wind turbine's head, a fusion engine's glow, indicator lamps.
                "animationState", "savedRotation", "currentModeIndex", "CurrentCharge", "status", "color", "slot",
                "blinkEnabled", "onMillis", "offMillis",
                // KSPWheel (KspWheelSpec): which way a gear faces and how it was set up.
                "springRating", "invertTrackTexture", "steeringLocked", "steeringLimit", "isFlipped",
                "strutRotation", "wheelRotation", "strutExtension", "ControlValue", "isClone",
                // Konstruction: how far a crane's, a claw's or a wheel's own parts have gone (KonstructionServo).
                "transformDeltas",
                // Wild Blue: the shown meshes, a decal's and a name tag's picture, a lamp's colour and strength.
                "variantApplied", "variantIndex", "isVisible", "decalURL", "isReversed", "nameTagURL",
                "currentOptionIndex", "showBracing", "showClosedMesh", "red", "green", "blue", "level",
                // KIU Pack: how long a tank and how high a tower was made, and where a recovery net's cables
                // stand and which booster's hooks they hold (GhostConfigurableTank, GhostRecoveryNet).
                "segments", "heightSegments", "railPositions", "hookRopePairs", "animatedExtraHookIds",
                // Asteroids and comets.
                "seed", "currentState", "prefabBaseURL")
            .With("XSECTION", new PublicKeys("h", "r"))
            .With("PARACHUTE", new PublicKeys("parachuteName", "baseParachuteName", "capName",
                "preDeploymentAnimation", "deploymentAnimation", "preDeploymentSpeed", "deploymentSpeed",
                "forcedOrientation", "maxRotation", "preDeployedDiameter", "deployedDiameter",
                "referenceDiameter", "canopyCount", "depState", "time"))
            .With("CHUTE", new PublicKeys("chuteID", "modelID"))
            // Technicolor: the two colours of each zone of a part (TechnicolorPaint.SavedZone).
            .With("COLORZONE_DATA", new PublicKeys("Name", "PrimarySwatch", "SecondarySwatch"))
            .With(StoredParts, new PublicKeys().With("STOREDPART", new PublicKeys("partName")))
            .With("State", new PublicKeys().With("Keys", new PublicKeys("key"))
                .With("Values", new PublicKeys().With("ValueType", EngineSet)));

        /// <summary>What an inventory holds. Kept of a kerbal alone, whose packs are drawn by it
        /// (<c>GhostVisualBuilder.ResolveEvaPackModels</c>); a craft's cargo stays at home.</summary>
        private const string StoredParts = "STOREDPARTS";

        internal static readonly PublicKeys Vessel = new PublicKeys("type", "lastUT", "lct", "root").PlacedBy("CoM")
            .With("CTRLSTATE", new PublicKeys("mainThrottle"))
            .With("PART", new PublicKeys("name", "part", "persistentId", "parent", "attN", "srfN", "sym",
                    "attm", "moduleVariantName", "flag").PlacedBy("pos", "position", "rot", "rotation")
                .With("PARTDATA", new PublicKeys("pos", "rot", "tpersID"))
                .With("RESOURCE", new PublicKeys("name", "amount", "maxAmount"))
                .With("MODULE", Module));

        private struct Frame
        {
            /// <summary>Null inside a node that is not shared.</summary>
            internal PublicKeys Keys;
            /// <summary>More that this one module keeps.</summary>
            internal HashSet<string> Also;
            /// <summary>It is the module whose decals its part's config names (<see cref="IsDecal"/>).</summary>
            internal bool HasDecals;
            /// <summary>A mod builds the part's mesh from this module's values (<see cref="IsShape"/>).</summary>
            internal bool HasShape;
            /// <summary>It is the module that keeps <see cref="EngineSet"/>s.</summary>
            internal bool HasEngineSets;
        }

        private readonly byte[] text;
        private readonly MemoryStream kept = new MemoryStream();
        private int position;
        /// <summary>The nodes around the line, the outermost first. The first is the codec's own
        /// wrapper and the second the craft.</summary>
        private readonly List<Frame> open = new List<Frame>();
        private int nameStart, nameLength;
        private bool named;
        private bool closed;
        /// <summary>The part being read is a kerbal.</summary>
        private bool kerbal;
        private readonly HashSet<string> partNames = new HashSet<string>(StringComparer.Ordinal);

        internal PublicGhostProjection(byte[] snapshotText)
        {
            text = snapshotText;
        }

        /// <summary>Why there is no text to share; null while there may be one.</summary>
        internal string Reason { get; private set; }

        /// <summary>Reads about <paramref name="maxBytes"/> more; true at the end or at a <see cref="Reason"/>.</summary>
        internal bool Step(int maxBytes)
        {
            long until = Math.Min(text.Length, (long)position + maxBytes);
            while (Reason == null && position < until)
                NextLine();
            if (Reason == null && position < text.Length)
                return false;
            if (Reason == null && !closed)
                Reason = ReasonUnreadable;
            if (Reason == null && partNames.Count == 0)
                Reason = ReasonNoParts;
            if (Reason == null && partNames.Count > RacePayloadLimits.MaxPartNames)
                Reason = RacePayloadLimits.ReasonTooLarge;
            return true;
        }

        /// <summary>The text to share, once <see cref="Step"/> is through without a <see cref="Reason"/>.</summary>
        internal byte[] ToArray()
        {
            return kept.ToArray();
        }

        // The codec writes one value, one node name or one brace to a line. So a brace inside a value
        // is that value's text here, where stock's reader would take it for a node's.
        private void NextLine()
        {
            int start = position;
            int end = Array.IndexOf(text, (byte)'\n', start);
            if (end < 0)
                end = text.Length;
            position = end + 1;
            Trim(ref start, ref end);
            if (start == end)
                return;
            if (end - start == 1 && text[start] == (byte)'{')
                Open();
            else if (end - start == 1 && text[start] == (byte)'}')
                Close();
            else
            {
                int equals = Array.IndexOf(text, (byte)'=', start, end - start);
                if (equals >= 0)
                    Value(start, equals, end);
                // After a name comes its brace and nothing else.
                bool isName = equals < 0;
                if (named || isName && closed)
                    Reason = ReasonUnreadable;
                named = isName;
                nameStart = start;
                nameLength = end - start;
            }
        }

        private void Open()
        {
            if (!named)
            {
                Reason = ReasonUnreadable;
                return;
            }
            named = false;
            var frame = new Frame();
            if (open.Count == 0)
                frame.Keys = Wrapper;
            else if (open.Count == 1)
                frame.Keys = Vessel;
            else if (open[open.Count - 1].Keys != null)
            {
                string name = Text(nameStart, nameStart + nameLength);
                if ((name != StoredParts || kerbal) && (name != "State" || open[open.Count - 1].HasEngineSets))
                    open[open.Count - 1].Keys.Nodes.TryGetValue(name, out frame.Keys);
                if (frame.Keys == Part)
                    kerbal = false;
            }
            if (frame.Keys != null)
            {
                Write(open.Count, nameStart, nameLength);
                Write(open.Count, (byte)'{');
            }
            open.Add(frame);
        }

        private static readonly PublicKeys Wrapper = new PublicKeys();
        private static readonly PublicKeys Part = Vessel.Nodes["PART"];

        private void Close()
        {
            if (named || open.Count == 0)
            {
                Reason = ReasonUnreadable;
                return;
            }
            PublicKeys ended = open[open.Count - 1].Keys;
            open.RemoveAt(open.Count - 1);
            if (ended != null)
                Write(open.Count, (byte)'}');
            closed = open.Count == 0;
        }

        private void Value(int start, int equals, int end)
        {
            if (open.Count < 2)
            {
                Reason = ReasonUnreadable;
                return;
            }
            Frame frame = open[open.Count - 1];
            if (frame.Keys == null)
                return;
            int keyEnd = equals, valueStart = equals + 1;
            Trim(ref start, ref keyEnd);
            Trim(ref valueStart, ref end);
            string key = Text(start, keyEnd);
            if (!frame.Keys.Values.Contains(key) && (frame.Also == null || !frame.Also.Contains(key))
                && !(frame.HasDecals && IsDecal(key)) && !frame.HasShape && frame.Keys != EngineSet)
                return;
            string value = Text(valueStart, end);
            if (frame.HasShape && !frame.Keys.Values.Contains(key) && !IsShape(key, value)
                || frame.Keys == EngineSet && value != "True" && value != "False")
                return;
            if (frame.Keys == Module && key == "name")
            {
                frame.Also = FieldsOf(value);
                frame.HasDecals = value == DecalModule;
                frame.HasShape = RacePayloadLimits.IsProceduralShapeModule(value);
                frame.HasEngineSets = value == EngineSetModule;
                open[open.Count - 1] = frame;
            }
            // Stock's reader ends a value at either.
            if (value.IndexOf('{') >= 0 || value.IndexOf('}') >= 0 || value.IndexOf("//", StringComparison.Ordinal) >= 0)
                return;
            // A name is a name, also one that reads like a number.
            if (key != "name" && (frame.HasShape
                ? RacePayloadLimits.HoldsBadShapeNumber(key, value)
                : RacePayloadLimits.HoldsBadNumber(key, value)))
            {
                if (frame.Keys.Places.Contains(key))
                    Reason = ReasonBadNumber;
                return;
            }
            if (frame.Keys == Part && (key == "name" || key == "part"))
            {
                // A number behind the name is the part's own, not the name's.
                int line = value.LastIndexOf('_');
                string part = line > 0 && uint.TryParse(value.Substring(line + 1), NumberStyles.None,
                    CultureInfo.InvariantCulture, out _) ? value.Substring(0, line) : value;
                partNames.Add(part);
                kerbal = RaceLookTable.IsKerbalEvaPartName(part);
            }
            Write(open.Count, start, keyEnd - start, valueStart, end - valueStart);
        }

        /// <summary><c>GhostMeshSwitches.TundraSoot</c>; this module may not name the Ghost module.</summary>
        private const string DecalModule = "ModuleTundraSoot";

        /// <summary><c>GhostMeshSwitches.StarshipEngineSet</c>.</summary>
        private const string EngineSetModule = "ModuleSEPProceduralEngineGUI";

        /// <summary>The two values <c>GhostMeshSwitches</c> reads per decal: whether it is on, and its picture.</summary>
        private static bool IsDecal(string key)
        {
            return key.StartsWith("Flag", StringComparison.Ordinal)
                && (key.EndsWith("Active", StringComparison.Ordinal) || key.EndsWith("TexturePath", StringComparison.Ordinal));
        }

        /// <summary>
        /// What a procedural part's shape is saved as: some hundred sizes, offsets and switches, which each
        /// version of the three mods names anew, so all of a module's numbers and yes/no values are kept.
        /// Of its text only the names of a shape, a bell or a paint (<see cref="ShapeNames"/>). What the player
        /// wrote on a text decal stays at home, also when it is a number.
        /// </summary>
        private static bool IsShape(string key, string value)
        {
            if (key == "text")
                return false;
            if (ShapeNames.Contains(key) || value == "True" || value == "False")
                return true;
            foreach (char c in value)
            {
                if ((c < '0' || c > '9') && "+-.,eE ".IndexOf(c) < 0)
                    return false;
            }
            return value.Length > 0;
        }

        private static readonly HashSet<string> ShapeNames = new HashSet<string>(StringComparer.Ordinal)
        {
            "shapeName", "textureSet", "selectedShape", "selectedBellName", "fairingTextureSet", "mode", "shapePreset",
            // Procedural Tiled Heatshield, Conformal Decals, then the flag on a Decoupler Shroud, whose
            // paint is a textureName too.
            "pattern", "finish", "hullForm", "rccMode", "textureName",
            "flagUrl", "fontName", "fillColor", "outlineColor",
            "shroudFlagURL"
        };

        /// <summary>What the ghost reads of the saved module of a mod, from the tables that say it.</summary>
        internal static HashSet<string> FieldsOf(string moduleName)
        {
            PartPaintRow paint = PartPaint.RowOf(moduleName);
            if (paint != null)
                return new HashSet<string>(paint.Keys, StringComparer.Ordinal);
            if (moduleName == SupercavityModule.DrawerModuleName)
                return new HashSet<string>(SupercavityModule.SavedLookFields, StringComparer.Ordinal);
            if (!ModPartModuleTable.Covers(moduleName))
                return null;
            var fields = new HashSet<string>(StringComparer.Ordinal);
            void Add(params string[] names)
            {
                foreach (string field in names)
                {
                    if (field != null)
                        fields.Add(field);
                }
            }
            foreach (ModPartModuleRow row in ModPartModuleTable.RowsOf(moduleName))
            {
                Add(row.stateField, row.SavedStateKey, row.presentField, row.brokenField, row.limitField,
                    row.savedSpinField ?? row.spinField, row.vetoField,
                    row.transformField != null ? ModPartModuleRow.PanelKeptKey : null);
                foreach (ModClipRow clip in row.clips ?? new ModClipRow[0])
                    Add(clip.levelField);
                foreach (ModPoseRow pose in row.poses ?? new ModPoseRow[0])
                {
                    Add(pose.targetField, pose.savedKey, pose.standField, pose.onlyWhileFlag, pose.savedStateField,
                        pose.leftFlag, pose.leftKnownFlag, pose.rateField, pose.reachField, pose.otherReachFlag,
                        pose.steerField, pose.steerRangeField, pose.steerPitchField, pose.steerYawField, pose.steerRollField);
                    if (pose.kind == ModPoseKind.Balloon)
                        Add(KerBalloonModule.StateFields);
                }
            }
            if (moduleName == ModPartModuleTable.SupercavitatorModuleName)
                Add(SupercavityModule.SavedSizeFields);
            return fields;
        }

        // ----- text -----

        private void Trim(ref int start, ref int end)
        {
            while (start < end && text[start] <= (byte)' ')
                start++;
            while (end > start && text[end - 1] <= (byte)' ')
                end--;
        }

        private string Text(int start, int end)
        {
            return Encoding.UTF8.GetString(text, start, end - start);
        }

        private void Write(int depth, byte brace)
        {
            Indent(depth);
            kept.WriteByte(brace);
            kept.WriteByte((byte)'\n');
        }

        private void Write(int depth, int start, int length)
        {
            Indent(depth);
            kept.Write(text, start, length);
            kept.WriteByte((byte)'\n');
        }

        private void Write(int depth, int keyStart, int keyLength, int valueStart, int valueLength)
        {
            Indent(depth);
            kept.Write(text, keyStart, keyLength);
            kept.Write(Between, 0, Between.Length);
            kept.Write(text, valueStart, valueLength);
            kept.WriteByte((byte)'\n');
        }

        private static readonly byte[] Between = { (byte)' ', (byte)'=', (byte)' ' };

        private void Indent(int depth)
        {
            for (int i = 0; i < depth; i++)
                kept.WriteByte((byte)'\t');
        }
    }
}
