using UnityEngine;

namespace Cognitive3D.Serialization
{
    /// <summary>
    /// Fixed-capacity, reusable buffer holding one object's raw pose samples for a single block (one
    /// interval). Allocated once and reused across blocks so capture adds no per-frame allocations.
    /// Capture is dense and full-precision: every joint is written every frame as float - quantization,
    /// delta encoding and change filtering are the encoder's responsibility, not this buffer's. Stored
    /// sample-major (one row per frame); the encoder transposes to joint-major. Each joint is 10 floats:
    /// position(3), rotation(4), scale(3). Joint 0 is the root and holds world-space position/rotation;
    /// joints 1..J-1 hold local values.
    /// </summary>
    internal class PoseSampleBuffer
    {
        internal const int FloatsPerJoint = 10; // pos(3) + rot(4) + scale(3)

        internal int JointCount { get; private set; }
        internal int Capacity { get; private set; }   // max samples (rows) this buffer holds
        internal int Count { get; private set; }       // samples written so far this block

        readonly long[] times;    // one timestamp (microseconds) per sample
        readonly float[] values;  // Capacity * JointCount * FloatsPerJoint

        internal PoseSampleBuffer(int jointCount, int capacitySamples)
        {
            JointCount = jointCount;
            Capacity = capacitySamples;
            times = new long[capacitySamples];
            values = new float[capacitySamples * jointCount * FloatsPerJoint];
            Count = 0;
        }

        internal bool IsFull { get { return Count >= Capacity; } }

        /// <summary>
        /// Copies another buffer's samples into this one (same JointCount, Capacity >= src.Count). Used to
        /// snapshot the live buffer at block close so it can be handed to the background encode thread while
        /// the live buffer keeps being written on the main thread.
        /// </summary>
        internal void CopyFrom(PoseSampleBuffer src)
        {
            Count = src.Count;
            System.Array.Copy(src.times, times, src.Count);
            System.Array.Copy(src.values, values, src.Count * JointCount * FloatsPerJoint);
        }

        /// <summary>
        /// Begins a new sample row for this frame and records its timestamp. Returns false if the buffer is
        /// full, in which case the caller should flush the current block and start a fresh one. Follow with
        /// SetJoint for each joint, in manifest order (0 = root).
        /// </summary>
        internal bool BeginSample(long timeMicroseconds)
        {
            if (Count >= Capacity) { return false; }
            times[Count] = timeMicroseconds;
            Count++;
            return true;
        }

        /// <summary>
        /// Write one joint's values into the current (most recent) row.
        /// For joint 0 (root) pass world position/rotation; for the rest pass local.
        /// </summary>
        internal void SetJoint(int jointIndex, Vector3 position, Quaternion rotation, Vector3 scale)
        {
            int baseIndex = ((Count - 1) * JointCount + jointIndex) * FloatsPerJoint;
            values[baseIndex + 0] = position.x;
            values[baseIndex + 1] = position.y;
            values[baseIndex + 2] = position.z;
            values[baseIndex + 3] = rotation.x;
            values[baseIndex + 4] = rotation.y;
            values[baseIndex + 5] = rotation.z;
            values[baseIndex + 6] = rotation.w;
            values[baseIndex + 7] = scale.x;
            values[baseIndex + 8] = scale.y;
            values[baseIndex + 9] = scale.z;
        }

        /// <summary>Timestamp (microseconds) of sample i.</summary>
        internal long GetTime(int sampleIndex) { return times[sampleIndex]; }

        /// <summary>
        /// Index into the raw values array for (sample, joint). The 10 floats at this offset are
        /// pos(3), rot(4), scale(3). Used by the encoder when it transposes to joint-major.
        /// </summary>
        internal int ValueOffset(int sampleIndex, int jointIndex)
        {
            return (sampleIndex * JointCount + jointIndex) * FloatsPerJoint;
        }

        /// <summary>Direct access to the backing float array (encoder reads this; do not resize).</summary>
        internal float[] Values { get { return values; } }

        /// <summary>Clears the sample count to reuse the buffer for the next block; keeps the allocated arrays.</summary>
        internal void Reset()
        {
            Count = 0;
        }
    }
}
