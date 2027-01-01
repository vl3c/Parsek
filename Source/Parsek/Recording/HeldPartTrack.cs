using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>One recorded held-part event, parsed (<see cref="HeldPartTrack.ReadSamples"/>).</summary>
    internal struct HeldPartSample
    {
        public double ut;
        /// <summary>True for a <see cref="SegmentEventType.HeldPartReleased"/>; the pose fields are unset.</summary>
        public bool released;
        public string part;
        /// <summary>The held part's variant name, null when it has none.</summary>
        public string variant;
        /// <summary><see cref="HeldPartTrack.SourceInventory"/> or <see cref="HeldPartTrack.SourceConstruction"/>.</summary>
        public string source;
        /// <summary>Position in the kerbal's own frame (its vessel transform), metres.</summary>
        public Vector3 pos;
        /// <summary>Rotation in the kerbal's own frame (its vessel transform).</summary>
        public Quaternion rot;
    }

    /// <summary>What <see cref="HeldPartTrack.Evaluate"/> says the ghost kerbal holds at one UT.</summary>
    internal struct HeldPartAtUT
    {
        public bool held;
        public string part;
        public string variant;
        public string source;
        public Vector3 pos;
        public Quaternion rot;
        /// <summary>UT of the sample the pose starts from (the hold's identity for the apply log).</summary>
        public double sampleUT;
        public bool interpolated;
    }

    /// <summary>The recorder's sampling state for one EVA kerbal (<see cref="HeldPartTrack.Decide"/>).</summary>
    internal struct HeldPartSamplerState
    {
        public bool holding;
        public string part;
        public string variant;
        public string source;
        public double lastEmitUT;
        public Vector3 lastPos;
        public Quaternion lastRot;
        public double holdStartUT;
        public int samples;
    }

    internal enum HeldPartDecision
    {
        /// <summary>Nothing to write this frame.</summary>
        None,
        /// <summary>A hold begins: write a pose sample.</summary>
        Start,
        /// <summary>The held part moved past a threshold: write a pose sample.</summary>
        Pose,
        /// <summary>The kerbal now holds a different part: release the old one, then start the new one.</summary>
        Switch,
        /// <summary>The kerbal let go: write a release.</summary>
        Release
    }

    /// <summary>
    /// The part an EVA kerbal holds while placing it (design: docs/parsek-flight-recorder-design.md
    /// section 4.14). Stock keeps the part being placed as a live <c>Part</c> next to the kerbal:
    /// <c>ModuleInventoryPart.SelectedPart</c> while <c>KerbalEVA.PartPlacementMode</c> (the
    /// inventory "drag to the ground" preview, parented to the kerbal and set on the terrain in
    /// front of it every frame) and <c>EVAConstructionModeEditor.SelectedPart</c> while the kerbal
    /// is in EVA construction (the part following the pointer). Neither is a vessel, so before this
    /// the ghost kerbal walked around with nothing in front of it. The recorder writes the held
    /// part's name, variant and pose in the kerbal's own frame as
    /// <see cref="SegmentEventType.HeldPartPose"/> samples (on a change past a threshold) and a
    /// <see cref="SegmentEventType.HeldPartReleased"/> when it lets go; playback draws a copy of
    /// the part's mesh under the ghost kerbal at that pose between the two. Every sample names the
    /// part, so any sample alone is enough to draw it (a recording cut mid-hold, a loop, a seek).
    /// Pure: no live KSP calls; Unity math is only used as data (headless-safe).
    /// </summary>
    internal static class HeldPartTrack
    {
        internal const string SourceInventory = "inventory";
        internal const string SourceConstruction = "construction";

        /// <summary>No two pose samples closer than this (seconds of UT).</summary>
        internal const double MinSampleIntervalSeconds = 0.1;
        /// <summary>A small leftover change is still written once it has stood this long.</summary>
        internal const double SettleIntervalSeconds = 1.0;
        /// <summary>Playback eases between two samples of one hold only when they are at most this
        /// far apart; a longer gap means the part stood still, so the earlier pose holds until the
        /// later sample.</summary>
        internal const double MaxInterpolationGapSeconds = 0.35;
        internal const float PositionThresholdMeters = 0.03f;
        internal const float RotationThresholdDegrees = 3f;
        internal const float PositionEpsilonMeters = 0.005f;
        internal const float RotationEpsilonDegrees = 0.5f;
        /// <summary>Added to stock's construction range before a held part counts as out of reach:
        /// stock measures from the kerbal's reference transform, the samples from its vessel one.</summary>
        internal const float ReachMarginMeters = 1f;
        /// <summary>Playback skips a pose farther from its kerbal than this. Flights recorded before
        /// the recorder held such poses back start most construction holds with one, about 1 km off.</summary>
        internal const float PlaybackReachMeters = 200f;

        private static readonly CultureInfo ic = CultureInfo.InvariantCulture;

        /// <summary>
        /// Pure: has stock put the construction part near the kerbal yet? A part taken from an
        /// inventory is built wherever its snapshot says, and
        /// <c>EVAConstructionModeEditor.UpdatePartPlacementPosition</c> moves it only once the pointer
        /// is within <c>GameSettings.EVA_CONSTRUCTION_RANGE</c> of the kerbal (decompiled KSP 1.12.5),
        /// so its first frames, or a whole hold with the pointer elsewhere, read about 1 km away.
        /// </summary>
        internal static bool IsWithinReach(Vector3 localPos, float constructionRangeMeters)
        {
            return localPos.magnitude <= constructionRangeMeters + ReachMarginMeters;
        }

        internal static bool IsHeldPartEvent(SegmentEventType type)
        {
            return type == SegmentEventType.HeldPartPose || type == SegmentEventType.HeldPartReleased;
        }

        // ------------------------------------------------------------------ details codec

        /// <summary>
        /// Pure: a pose sample's details. The variant goes last because it is free text: everything
        /// after <c>variant=</c> is the variant, so a ';' or '=' in it survives.
        /// </summary>
        internal static string FormatPose(string part, string variant, string source, Vector3 pos, Quaternion rot)
        {
            return "part=" + (part ?? "")
                + ";src=" + (source ?? "")
                + ";pos=" + F(pos.x) + "," + F(pos.y) + "," + F(pos.z)
                + ";rot=" + F(rot.x) + "," + F(rot.y) + "," + F(rot.z) + "," + F(rot.w)
                + ";variant=" + (variant ?? "");
        }

        internal static string FormatRelease(string part)
        {
            return "part=" + (part ?? "");
        }

        private static string F(float v)
        {
            return v.ToString("0.#####", ic);
        }

        /// <summary>Pure: reads <see cref="FormatPose"/>. False when the part is missing or a number is
        /// missing or not finite. An empty variant reads as null.</summary>
        internal static bool TryParsePose(string details, out string part, out string variant,
            out string source, out Vector3 pos, out Quaternion rot)
        {
            part = null;
            variant = null;
            source = null;
            pos = Vector3.zero;
            rot = Quaternion.identity;
            if (string.IsNullOrEmpty(details))
                return false;

            string posRaw = null, rotRaw = null;
            int variantAt = details.IndexOf(";variant=", StringComparison.Ordinal);
            string head = variantAt >= 0 ? details.Substring(0, variantAt) : details;
            if (variantAt >= 0)
            {
                string v = details.Substring(variantAt + ";variant=".Length);
                variant = v.Length > 0 ? v : null;
            }

            string[] fields = head.Split(';');
            for (int i = 0; i < fields.Length; i++)
            {
                string f = fields[i];
                int eq = f.IndexOf('=');
                if (eq <= 0) continue;
                string key = f.Substring(0, eq);
                string val = f.Substring(eq + 1);
                if (key == "part") part = val;
                else if (key == "src") source = val;
                else if (key == "pos") posRaw = val;
                else if (key == "rot") rotRaw = val;
            }

            if (string.IsNullOrEmpty(part))
                return false;
            float[] p = ParseFloats(posRaw, 3);
            float[] r = ParseFloats(rotRaw, 4);
            if (p == null || r == null)
                return false;
            pos = new Vector3(p[0], p[1], p[2]);
            rot = Normalize(new Quaternion(r[0], r[1], r[2], r[3]));
            if (float.IsNaN(rot.w))
                return false;
            return true;
        }

        internal static bool TryParseRelease(string details, out string part)
        {
            part = null;
            if (string.IsNullOrEmpty(details) || !details.StartsWith("part=", StringComparison.Ordinal))
                return false;
            part = details.Substring("part=".Length);
            return true;
        }

        private static float[] ParseFloats(string raw, int count)
        {
            if (string.IsNullOrEmpty(raw)) return null;
            string[] parts = raw.Split(',');
            if (parts.Length != count) return null;
            var result = new float[count];
            for (int i = 0; i < count; i++)
            {
                float v;
                if (!float.TryParse(parts[i], NumberStyles.Float, ic, out v)
                    || float.IsNaN(v) || float.IsInfinity(v))
                    return null;
                result[i] = v;
            }
            return result;
        }

        /// <summary>Pure: the held-part events of a recording, in list order (the list is kept
        /// sorted by UT with a stable sort). An unreadable event is skipped and counted, and so is a
        /// pose past <see cref="PlaybackReachMeters"/>.</summary>
        internal static List<HeldPartSample> ReadSamples(
            List<SegmentEvent> events, out int unreadable, out int outOfReach)
        {
            unreadable = 0;
            outOfReach = 0;
            List<HeldPartSample> samples = null;
            if (events == null) return null;
            for (int i = 0; i < events.Count; i++)
            {
                SegmentEvent e = events[i];
                if (e.type == SegmentEventType.HeldPartPose)
                {
                    if (!TryParsePose(e.details, out string part, out string variant, out string src,
                            out Vector3 pos, out Quaternion rot))
                    {
                        unreadable++;
                        continue;
                    }
                    if (pos.magnitude > PlaybackReachMeters)
                    {
                        outOfReach++;
                        continue;
                    }
                    if (samples == null) samples = new List<HeldPartSample>();
                    samples.Add(new HeldPartSample
                    {
                        ut = e.ut, part = part, variant = variant, source = src, pos = pos, rot = rot
                    });
                }
                else if (e.type == SegmentEventType.HeldPartReleased)
                {
                    TryParseRelease(e.details, out string part);
                    if (samples == null) samples = new List<HeldPartSample>();
                    samples.Add(new HeldPartSample { ut = e.ut, released = true, part = part });
                }
            }
            return samples;
        }

        // ------------------------------------------------------------------ playback

        /// <summary>
        /// Pure: what the kerbal holds at <paramref name="ut"/>. The last sample at or before the UT
        /// decides: a release (or none) means nothing is held; a pose means its part is held, eased
        /// toward the next sample when that one continues the same hold within
        /// <see cref="MaxInterpolationGapSeconds"/>. Same-UT samples keep list order, so a part
        /// switch (release then pose at one UT) reads as the new part.
        /// </summary>
        internal static HeldPartAtUT Evaluate(List<HeldPartSample> samples, double ut)
        {
            var result = new HeldPartAtUT();
            if (samples == null || samples.Count == 0 || double.IsNaN(ut))
                return result;

            int idx = -1;
            int lo = 0, hi = samples.Count - 1;
            while (lo <= hi)
            {
                int mid = (lo + hi) >> 1;
                if (samples[mid].ut <= ut) { idx = mid; lo = mid + 1; }
                else hi = mid - 1;
            }
            if (idx < 0) return result;
            HeldPartSample a = samples[idx];
            if (a.released) return result;

            result.held = true;
            result.part = a.part;
            result.variant = a.variant;
            result.source = a.source;
            result.pos = a.pos;
            result.rot = a.rot;
            result.sampleUT = a.ut;

            if (idx + 1 < samples.Count)
            {
                HeldPartSample b = samples[idx + 1];
                double gap = b.ut - a.ut;
                if (!b.released && gap > 0.0 && gap <= MaxInterpolationGapSeconds
                    && b.part == a.part && b.variant == a.variant)
                {
                    float t = (float)Math.Max(0.0, Math.Min(1.0, (ut - a.ut) / gap));
                    result.pos = a.pos + (b.pos - a.pos) * t;
                    result.rot = Nlerp(a.rot, b.rot, t);
                    result.interpolated = true;
                }
            }
            return result;
        }

        // ------------------------------------------------------------------ recording

        /// <summary>
        /// Pure: what the recorder writes this physics frame. <paramref name="heldNow"/> false (or a
        /// null part) is "holds nothing". A hold starts and a part switch write at once; a change
        /// of pose writes when it passes <see cref="PositionThresholdMeters"/> /
        /// <see cref="RotationThresholdDegrees"/> and <see cref="MinSampleIntervalSeconds"/> has
        /// passed, or when any change past the epsilons has stood for
        /// <see cref="SettleIntervalSeconds"/>, so the last pose before a long still spell is
        /// written too.
        /// </summary>
        internal static HeldPartDecision Decide(HeldPartSamplerState s, bool heldNow, string part,
            string variant, Vector3 pos, Quaternion rot, double ut)
        {
            if (!heldNow || string.IsNullOrEmpty(part))
                return s.holding ? HeldPartDecision.Release : HeldPartDecision.None;
            if (!s.holding)
                return HeldPartDecision.Start;
            if (part != s.part || variant != s.variant)
                return HeldPartDecision.Switch;

            // A hair of slack so a frame landing on the interval to the last float bit counts.
            double dt = ut - s.lastEmitUT + 1e-6;
            float dp = (pos - s.lastPos).magnitude;
            float da = AngleDegrees(rot, s.lastRot);
            if ((dp >= PositionThresholdMeters || da >= RotationThresholdDegrees) && dt >= MinSampleIntervalSeconds)
                return HeldPartDecision.Pose;
            if ((dp >= PositionEpsilonMeters || da >= RotationEpsilonDegrees) && dt >= SettleIntervalSeconds)
                return HeldPartDecision.Pose;
            return HeldPartDecision.None;
        }

        /// <summary>Pure: the sampler state after writing a pose sample.</summary>
        internal static HeldPartSamplerState AfterPose(HeldPartSamplerState s, bool startsHold, string part,
            string variant, string source, Vector3 pos, Quaternion rot, double ut)
        {
            if (startsHold)
            {
                s.holdStartUT = ut;
                s.samples = 0;
            }
            s.holding = true;
            s.part = part;
            s.variant = variant;
            s.source = source;
            s.lastEmitUT = ut;
            s.lastPos = pos;
            s.lastRot = rot;
            s.samples++;
            return s;
        }

        internal static SegmentEvent BuildPoseEvent(double ut, string part, string variant, string source,
            Vector3 pos, Quaternion rot)
        {
            return new SegmentEvent
            {
                ut = ut,
                type = SegmentEventType.HeldPartPose,
                details = FormatPose(part, variant, source, pos, rot)
            };
        }

        internal static SegmentEvent BuildReleaseEvent(double ut, string part)
        {
            return new SegmentEvent
            {
                ut = ut,
                type = SegmentEventType.HeldPartReleased,
                details = FormatRelease(part)
            };
        }

        /// <summary>
        /// Pure: after a recording is cut at <paramref name="splitUT"/> (its events at or after the
        /// cut moved to <paramref name="second"/>), a hold still open at the cut is re-stated at the
        /// cut on the second piece, so its ghost draws the part from its first frame instead of
        /// waiting for the next change of pose. Returns true when a sample was added.
        /// </summary>
        internal static bool SeedSecondPieceAtSplit(List<SegmentEvent> first, List<SegmentEvent> second,
            double splitUT)
        {
            if (first == null || second == null) return false;
            int last = -1;
            for (int i = first.Count - 1; i >= 0; i--)
            {
                if (IsHeldPartEvent(first[i].type)) { last = i; break; }
            }
            if (last < 0 || first[last].type != SegmentEventType.HeldPartPose)
                return false;
            for (int i = 0; i < second.Count; i++)
            {
                if (!IsHeldPartEvent(second[i].type)) continue;
                if (second[i].ut <= splitUT) return false;
                break;
            }
            second.Insert(0, new SegmentEvent
            {
                ut = splitUT,
                type = SegmentEventType.HeldPartPose,
                details = first[last].details
            });
            return true;
        }

        /// <summary>
        /// Pure: a recording resumed from a save at <paramref name="resumeUT"/> (its list already
        /// trimmed there) whose last held-part event is a pose gets a release at the resume UT.
        /// Returns true, with the part's name, when one was added.
        /// </summary>
        internal static bool CloseOpenHoldAtResume(List<SegmentEvent> events, double resumeUT, out string part)
        {
            part = null;
            if (events == null) return false;
            for (int i = events.Count - 1; i >= 0; i--)
            {
                if (!IsHeldPartEvent(events[i].type)) continue;
                if (events[i].type != SegmentEventType.HeldPartPose) return false;
                TryParsePose(events[i].details, out part, out _, out _, out _, out _);
                events.Add(BuildReleaseEvent(Math.Max(resumeUT, events[events.Count - 1].ut), part));
                return true;
            }
            return false;
        }

        // ------------------------------------------------------------------ math (headless-safe)

        /// <summary>The angle between two rotations in degrees, managed math only.</summary>
        internal static float AngleDegrees(Quaternion a, Quaternion b)
        {
            double dot = Math.Abs((double)a.x * b.x + (double)a.y * b.y + (double)a.z * b.z + (double)a.w * b.w);
            if (dot >= 1.0) return 0f;
            return (float)(2.0 * Math.Acos(dot) * (180.0 / Math.PI));
        }

        /// <summary>Normalized linear interpolation on the short arc, managed math only.</summary>
        internal static Quaternion Nlerp(Quaternion a, Quaternion b, float t)
        {
            float dot = a.x * b.x + a.y * b.y + a.z * b.z + a.w * b.w;
            float sign = dot < 0f ? -1f : 1f;
            var q = new Quaternion(
                a.x + (sign * b.x - a.x) * t,
                a.y + (sign * b.y - a.y) * t,
                a.z + (sign * b.z - a.z) * t,
                a.w + (sign * b.w - a.w) * t);
            return Normalize(q);
        }

        internal static Quaternion Normalize(Quaternion q)
        {
            double n = Math.Sqrt((double)q.x * q.x + (double)q.y * q.y + (double)q.z * q.z + (double)q.w * q.w);
            if (n < 1e-9 || double.IsNaN(n)) return new Quaternion(float.NaN, float.NaN, float.NaN, float.NaN);
            return new Quaternion((float)(q.x / n), (float)(q.y / n), (float)(q.z / n), (float)(q.w / n));
        }

        internal static string FormatPoseForLog(Vector3 pos, Quaternion rot)
        {
            return "pos=(" + pos.x.ToString("0.###", ic) + "," + pos.y.ToString("0.###", ic) + ","
                + pos.z.ToString("0.###", ic) + ") rot=(" + rot.x.ToString("0.###", ic) + ","
                + rot.y.ToString("0.###", ic) + "," + rot.z.ToString("0.###", ic) + ","
                + rot.w.ToString("0.###", ic) + ")";
        }
    }
}
