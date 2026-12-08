using System;
using System.Collections.Generic;
using System.IO;

namespace Cognitive3D.Serialization
{
    /// <summary>
    /// Encodes one object's pose samples into version-1 pose blocks (see docs/pose/spec.md and the
    /// Python reference in c3d_stream_formatter/pose/). One instance per object: it holds the cross-block
    /// state (the "last value sent" table and the previous quantized rotation used for zero-rotation
    /// repair). <see cref="Reset"/> must be called whenever a manifest is (re)sent for the object, so the
    /// next block writes every group in full.
    ///
    /// Pipeline per block: quantize each value in float64 to integer step counts; repair all-zero
    /// rotations; choose each quaternion's sign; mark which groups changed since the last written sample;
    /// write header, times, masks, the changed groups (first value absolute, then deltas, channel-major)
    /// and the events; compress the body and prepend the prefix.
    ///
    /// Which groups a joint carries is fixed for the object's lifetime and supplied as a per-joint present
    /// mask (bit 0 position, bit 1 rotation, bit 2 scale). Dense capture (<see cref="DefaultPresence"/>):
    /// the root (joint 0) carries position + rotation in world space; joints 1..J-1 carry position,
    /// rotation and scale in local space.
    /// </summary>
    internal class PoseBlockEncoder
    {
        // group indices / mask bits (bit 0 = position, bit 1 = rotation, bit 2 = scale)
        const int P = 0, R = 1, S = 2;
        static readonly int[] GroupChannels = { 3, 4, 3 };
        static readonly int[] GroupBit = { 1, 2, 4 };
        static readonly int[] GroupSourceOffset = { 0, 3, 7 }; // offset within a joint's 10 captured floats

        internal readonly struct Result
        {
            internal readonly byte[] Blob; // prefix + compressed body: what gets uploaded/stored
            internal readonly int SampleCount;
            internal readonly long StartMicroseconds; // epoch us of the block's first sample (times[0])
            internal readonly long EndMicroseconds;   // epoch us of the block's last sample (inclusive); for the upload part's endUs
            internal Result(byte[] blob, int sampleCount, long startMicroseconds, long endMicroseconds)
            {
                Blob = blob;
                SampleCount = sampleCount;
                StartMicroseconds = startMicroseconds;
                EndMicroseconds = endMicroseconds;
            }
        }

        readonly int jointCount;
        readonly byte[] presence;          // per joint: which groups (p/r/s) the object carries, fixed for its lifetime
        readonly PoseSteps steps;
        readonly PoseBlockCodec.Codec codec;

        // (joint, group) -> last written quantized vector, for the change mask and the decoder's carry-over.
        readonly Dictionary<(int joint, int group), long[]> lastSent = new Dictionary<(int, int), long[]>();
        // per joint: the previous sample's repaired (pre-sign-fix) quaternion, carried across blocks for repair.
        readonly long[][] prevRotation;
        readonly long[] rotationIdentity;  // (0,0,0, 1/step) - used to repair the first-ever zero rotation

        internal int RepairedRotations { get; private set; }

        internal PoseBlockEncoder(int jointCount, byte[] jointGroupPresence, PoseSteps steps, PoseBlockCodec.Codec codec)
        {
            if (jointGroupPresence == null || jointGroupPresence.Length != jointCount)
            {
                throw new ArgumentException("jointGroupPresence must have one entry per joint");
            }
            this.jointCount = jointCount;
            this.presence = jointGroupPresence;
            this.steps = steps;
            this.codec = codec;
            prevRotation = new long[jointCount][];
            rotationIdentity = new long[] { 0, 0, 0, Quantize(1.0f, steps.Rot) };
        }

        /// <summary>
        /// Dense-capture presence: root (joint 0) carries position + rotation; every other joint carries
        /// position, rotation and scale. This is what the SDK samples for a rigged object.
        /// </summary>
        internal static byte[] DefaultPresence(int jointCount)
        {
            var p = new byte[jointCount];
            p[0] = (byte)(GroupBit[P] | GroupBit[R]);
            for (int j = 1; j < jointCount; j++) { p[j] = (byte)(GroupBit[P] | GroupBit[R] | GroupBit[S]); }
            return p;
        }

        /// <summary>Call on every manifest (re)send: the next block writes every present group in full.</summary>
        internal void Reset()
        {
            lastSent.Clear();
        }

        bool Has(int joint, int group) { return (presence[joint] & GroupBit[group]) != 0; }

        /// <summary>
        /// Encodes the samples currently in <paramref name="buffer"/> into one block.
        /// <paramref name="events"/> are (sampleIndex, enabled) pairs, strictly increasing by index,
        /// enabled 1 = visible / 0 = hidden. The caller handles windowing (N and start come from the
        /// buffer) and calls <see cref="Reset"/> before this when a manifest was sent.
        /// <paramref name="keyframe"/> writes every present group in full (the last-value table is replaced,
        /// not consulted) and sets the prefix keyframe flag, so a reader can start mid-session (spec rule 11).
        /// </summary>
        internal Result EncodeBlock(PoseSampleBuffer buffer, IList<(int sampleIndex, int enabled)> events, bool keyframe = false)
        {
            int n = buffer.Count;
            if (n < 1) { throw new InvalidOperationException("pose block needs at least one sample"); }

            // --- times (int32 deltas, times[0] = 0) ---
            long startUs = buffer.GetTime(0);
            long endUs = buffer.GetTime(n - 1); // last sample's epoch us; the upload part reports this as endUs
            var times = new int[n];
            times[0] = 0;
            for (int i = 1; i < n; i++)
            {
                long d = buffer.GetTime(i) - buffer.GetTime(i - 1);
                if (d < 0) { throw new InvalidOperationException("samples must be sorted by time"); }
                if (d > int.MaxValue) { throw new InvalidOperationException("time delta exceeds int32"); }
                times[i] = (int)d;
            }

            // --- validate events (strictly increasing, in range, 0/1) ---
            int prevIdx = -1;
            for (int e = 0; e < events.Count; e++)
            {
                var ev = events[e];
                if (ev.sampleIndex < 0 || ev.sampleIndex >= n || (ev.enabled != 0 && ev.enabled != 1) || ev.sampleIndex <= prevIdx)
                {
                    throw new InvalidOperationException($"bad event ({ev.sampleIndex},{ev.enabled}) for N={n}");
                }
                prevIdx = ev.sampleIndex;
            }

            // --- quantize every present group, repair rotations, choose signs ---
            // quantized[j][g] = long[n * channels], sample-major (sample i, channel c at i*channels + c); null if absent.
            var quantized = new long[jointCount][][];
            var stagedPrevRotation = new long[jointCount][]; // committed only if the whole block succeeds
            float[] values = buffer.Values;

            for (int j = 0; j < jointCount; j++)
            {
                quantized[j] = new long[3][];
                for (int g = 0; g < 3; g++)
                {
                    if (!Has(j, g)) { continue; }
                    int channels = GroupChannels[g];
                    int stepNano = g == P ? steps.Pos : (g == R ? steps.Rot : steps.Scale);
                    var q = new long[n * channels];

                    for (int i = 0; i < n; i++)
                    {
                        int src = buffer.ValueOffset(i, j) + GroupSourceOffset[g];
                        for (int c = 0; c < channels; c++)
                        {
                            q[i * channels + c] = Quantize(values[src + c], stepNano);
                        }
                    }

                    if (g == R)
                    {
                        RepairZeroRotations(j, q, n);
                        stagedPrevRotation[j] = GetSample(q, n - 1, 4); // pre-sign-fix, for the next block's repair
                        FixSigns(q, n);
                    }

                    quantized[j][g] = q;
                }
            }

            // --- masks + delta-encoded group bytes ---
            var masks = new byte[jointCount];
            var groupDeltas = new Dictionary<(int, int), long[]>();   // (j,g) -> delta array (same layout as q)
            var newEntries = new Dictionary<(int, int), long[]>();     // (j,g) -> last sample, applied on success

            for (int j = 0; j < jointCount; j++)
            {
                for (int g = 0; g < 3; g++)
                {
                    if (!Has(j, g)) { continue; }
                    int channels = GroupChannels[g];
                    long[] q = quantized[j][g];

                    long[] prev;
                    if (!keyframe && lastSent.TryGetValue((j, g), out prev) && AllSamplesEqual(q, prev, n, channels))
                    {
                        continue; // unchanged all block: skip, decoder carries it over (never skipped on a keyframe)
                    }

                    masks[j] |= (byte)GroupBit[g];

                    var deltas = new long[n * channels];
                    for (int c = 0; c < channels; c++) { deltas[c] = q[c]; } // sample 0 absolute
                    for (int i = 1; i < n; i++)
                    {
                        for (int c = 0; c < channels; c++)
                        {
                            long d = q[i * channels + c] - q[(i - 1) * channels + c];
                            if (d < int.MinValue || d > int.MaxValue) { throw new InvalidOperationException($"delta out of int32 at j={j} g={g} c={c}"); }
                            deltas[i * channels + c] = d;
                        }
                    }
                    groupDeltas[(j, g)] = deltas;
                    newEntries[(j, g)] = GetSample(q, n - 1, channels);
                }
            }

            // --- write the body ---
            byte[] body;
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                w.Write(n);               // int32 N
                w.Write(jointCount);      // int32 J
                w.Write(startUs);         // int64 start_us
                w.Write(steps.Pos);       // int32 pos_step
                w.Write(steps.Rot);       // int32 rot_step
                w.Write(steps.Scale);     // int32 scale_step

                for (int i = 0; i < n; i++) { w.Write(times[i]); }   // times[N]
                w.Write(masks, 0, jointCount);                        // masks[J]

                // joints in manifest order; within a joint in group order p, r, s; channel-major
                for (int j = 0; j < jointCount; j++)
                {
                    for (int g = 0; g < 3; g++)
                    {
                        long[] deltas;
                        if (!groupDeltas.TryGetValue((j, g), out deltas)) { continue; }
                        int channels = GroupChannels[g];
                        for (int c = 0; c < channels; c++)
                        {
                            for (int i = 0; i < n; i++) { w.Write((int)deltas[i * channels + c]); }
                        }
                    }
                }

                w.Write(events.Count);                                // int32 n_events
                for (int e = 0; e < events.Count; e++)
                {
                    w.Write(events[e].sampleIndex);                   // int32 sample_index
                    w.Write(events[e].enabled);                       // int32 enabled
                }

                w.Flush();
                body = ms.ToArray();
            }

            byte[] blob = PoseBlockCodec.Wrap(body, codec, keyframe);

            // commit cross-block state only now that the whole block succeeded (atomic, spec rule 3.9)
            foreach (var kv in newEntries) { lastSent[kv.Key] = kv.Value; }
            for (int j = 0; j < jointCount; j++)
            {
                if (stagedPrevRotation[j] != null) { prevRotation[j] = stagedPrevRotation[j]; }
            }

            return new Result(blob, n, startUs, endUs);
        }

        /// <summary>floor((double)x / step + 0.5) in double; step = stepNano * 1e-9. Rejects values that do not fit int32.</summary>
        static long Quantize(float x, int stepNano)
        {
            double step = stepNano * 1e-9;
            double q = Math.Floor((double)x / step + 0.5);
            if (q < int.MinValue || q > int.MaxValue) { throw new InvalidOperationException($"quantized value {q} out of int32 at step {stepNano}"); }
            return (long)q;
        }

        /// <summary>
        /// Replaces any all-zero quantized quaternion (Unity's default(Quaternion) is (0,0,0,0)) with the
        /// joint's previous quantized rotation, or identity if there is none, in time order across blocks.
        /// </summary>
        void RepairZeroRotations(int joint, long[] q, int n)
        {
            long[] prev = prevRotation[joint];
            for (int i = 0; i < n; i++)
            {
                int b = i * 4;
                if (q[b] == 0 && q[b + 1] == 0 && q[b + 2] == 0 && q[b + 3] == 0)
                {
                    long[] rep = prev ?? rotationIdentity;
                    q[b] = rep[0]; q[b + 1] = rep[1]; q[b + 2] = rep[2]; q[b + 3] = rep[3];
                    RepairedRotations++;
                }
                prev = new long[] { q[b], q[b + 1], q[b + 2], q[b + 3] };
            }
        }

        /// <summary>
        /// Canonicalizes sample 0 (w &gt; 0; if w == 0, first non-zero of x,y,z positive) and flips each
        /// later sample to the sign nearer the previous chosen sample (negative integer dot product).
        /// </summary>
        static void FixSigns(long[] q, int n)
        {
            if (CanonicalSign(q, 0) < 0) { Negate(q, 0); }
            for (int i = 1; i < n; i++)
            {
                long dot = q[i * 4] * q[(i - 1) * 4]
                         + q[i * 4 + 1] * q[(i - 1) * 4 + 1]
                         + q[i * 4 + 2] * q[(i - 1) * 4 + 2]
                         + q[i * 4 + 3] * q[(i - 1) * 4 + 3];
                if (dot < 0) { Negate(q, i); }
            }
        }

        static int CanonicalSign(long[] q, int sample)
        {
            int b = sample * 4;
            long w = q[b + 3], x = q[b], y = q[b + 1], z = q[b + 2]; // order (w, x, y, z)
            if (w != 0) { return w > 0 ? 1 : -1; }
            if (x != 0) { return x > 0 ? 1 : -1; }
            if (y != 0) { return y > 0 ? 1 : -1; }
            if (z != 0) { return z > 0 ? 1 : -1; }
            return 1;
        }

        static void Negate(long[] q, int sample)
        {
            int b = sample * 4;
            q[b] = -q[b]; q[b + 1] = -q[b + 1]; q[b + 2] = -q[b + 2]; q[b + 3] = -q[b + 3];
        }

        static long[] GetSample(long[] q, int sample, int channels)
        {
            var v = new long[channels];
            int b = sample * channels;
            for (int c = 0; c < channels; c++) { v[c] = q[b + c]; }
            return v;
        }

        /// <summary>True if every one of the N samples in q equals the single stored vector prev.</summary>
        static bool AllSamplesEqual(long[] q, long[] prev, int n, int channels)
        {
            for (int i = 0; i < n; i++)
            {
                int b = i * channels;
                for (int c = 0; c < channels; c++)
                {
                    if (q[b + c] != prev[c]) { return false; }
                }
            }
            return true;
        }
    }
}
