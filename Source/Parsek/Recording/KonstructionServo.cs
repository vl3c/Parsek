using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>One transform a Konstruction servo moves, and by how much for each unit of the servo's
    /// value: degrees about its own axes, or metres along them.</summary>
    internal struct KonstructionServoMove
    {
        public string transform;
        public Vector3 perUnit;
    }

    /// <summary>
    /// The moving arms of Konstruction (<c>ModuleServo</c>, read from 112.0.1): cranes, claws, forklifts,
    /// folding wheels. One servo turns or slides several transforms INSIDE its part, each by its own
    /// step per unit of speed, and saves how far each has gone from the model's rest. The value recorded
    /// is that way for the first of them; the others stand in the ratio of the steps. Unlike a Breaking
    /// Ground servo it moves no other part: what is attached to the arm stays where it is.
    /// </summary>
    internal static class KonstructionServo
    {
        internal const string ServoModuleName = "ModuleServo";
        /// <summary>Part config: ten items a transform (name, least xyz, most xyz, step xyz).</summary>
        internal const string ConfigField = "transformConfig";
        /// <summary>Saved, and rewritten on every step: four items a transform (name, way xyz).</summary>
        internal const string DeltasField = "transformDeltas";
        internal const string ModeField = "mode";
        internal const string RotateMode = "rotate";
        private const int ConfigItems = 10;

        /// <summary>The recorder's source label.</summary>
        internal const string ValueSource = DeltasField;

        internal static bool IsServoModuleName(string moduleName)
            => string.Equals(moduleName, ServoModuleName, StringComparison.Ordinal);

        /// <summary>The live module; false for another mod's module of that name.</summary>
        internal static bool TryReadLive<TFields>(TFields fields, out float value, out bool turns)
            where TFields : IModuleFieldValues
        {
            value = 0f;
            turns = true;
            if (!fields.TryGetString(ConfigField, out string config) || string.IsNullOrEmpty(config)) return false;
            if (fields.TryGetString(ModeField, out string mode)) turns = Turns(mode);
            // A servo that never moved has saved nothing: it stands at rest.
            return !fields.TryGetString(DeltasField, out string deltas) || string.IsNullOrEmpty(deltas)
                || TryReadDeltas(deltas, out value);
        }

        internal static bool Turns(string mode)
            => string.IsNullOrEmpty(mode) || string.Equals(mode, RotateMode, StringComparison.Ordinal);

        /// <summary>The way of the first transform. Every servo of the mod moves it along one axis, so
        /// the other two numbers are 0 and the sum is that way.</summary>
        internal static bool TryReadDeltas(string deltas, out float value)
        {
            value = 0f;
            int at = deltas?.IndexOf(',') ?? -1;
            if (at < 0) return false;
            float sum = 0f;
            for (int i = 0; i < 3; i++)
            {
                if (at >= deltas.Length || deltas[at++] != ',' || !TryReadFixed(deltas, ref at, out float way)) return false;
                sum += way;
            }
            value = sum;
            return true;
        }

        /// <summary>A number as the mod writes it (<c>ToString("n6")</c> of at most three digits), read in
        /// place: the recorder reads every servo each physics tick and must leave no garbage.</summary>
        private static bool TryReadFixed(string text, ref int at, out float value)
        {
            while (at < text.Length && text[at] == ' ') at++;
            bool negative = at < text.Length && text[at] == '-';
            if (negative) at++;
            double number = 0.0, unit = 1.0;
            bool any = false, fraction = false;
            for (; at < text.Length && text[at] != ','; at++)
            {
                char c = text[at];
                if (c == '.' && !fraction) fraction = true;
                else if (c >= '0' && c <= '9')
                {
                    any = true;
                    number = number * 10.0 + (c - '0');
                    if (fraction) unit *= 10.0;
                }
                else
                {
                    value = 0f;
                    return false;
                }
            }
            value = (float)(negative ? -number / unit : number / unit);
            return any;
        }

        /// <summary>The transforms of a servo's config, or null when it cannot be read.</summary>
        internal static List<KonstructionServoMove> ParseConfig(string config)
        {
            string[] items = config?.Split(',');
            if (items == null || items.Length < ConfigItems) return null;
            var moves = new List<KonstructionServoMove>();
            float lead = 0f;
            for (int i = 0; i + ConfigItems <= items.Length; i += ConfigItems)
            {
                if (!TryParse(items[i + 7], out float x) || !TryParse(items[i + 8], out float y)
                    || !TryParse(items[i + 9], out float z)) return null;
                if (i == 0) lead = z != 0f ? z : y != 0f ? y : x;
                if (lead == 0f) return null;
                moves.Add(new KonstructionServoMove
                {
                    transform = items[i].Trim(), perUnit = new Vector3(x / lead, y / lead, z / lead),
                });
            }
            return moves;
        }

        private static bool TryParse(string text, out float value)
            => float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
                && !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
