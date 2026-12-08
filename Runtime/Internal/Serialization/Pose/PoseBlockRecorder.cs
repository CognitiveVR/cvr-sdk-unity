using System;
using System.Collections.Generic;
using Unity.Profiling;
using UnityEngine;

namespace Cognitive3D.Serialization
{
    /// <summary>
    /// Drives the pose-block stream for one rigged object: samples its joints each tick into the buffer,
    /// closes a block once per interval, encodes it and hands the bytes to <c>onBlock</c>. Ties together
    /// <see cref="PoseStreamRecorder"/> (windowing), <see cref="PoseBlockEncoder"/> (byte layout) and the
    /// enabled-event bookkeeping. One instance per object.
    ///
    /// This runs alongside the existing free-form rig stream; it does not replace it.
    /// </summary>
    internal class PoseBlockRecorder
    {
        static readonly DateTime UnixEpoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        static readonly ProfilerMarker SampleMarker = new ProfilerMarker("Cognitive3D.Pose.Sample");
        static readonly ProfilerMarker EncodeMarker = new ProfilerMarker("Cognitive3D.Pose.Encode");

        readonly int jointCount;
        readonly int capacity;
        readonly bool offThread;
        readonly PoseBlockEncoder encoder;
        readonly PoseStreamRecorder recorder;
        readonly Action<PoseBlockEncoder.Result, bool, uint> onBlock; // (block, resetBefore, seq)

        readonly List<(int sampleIndex, int enabled)> currentEvents = new List<(int, int)>();
        readonly Stack<PoseSampleBuffer> bufferPool = new Stack<PoseSampleBuffer>(); // spare snapshot buffers (off-thread), main-thread only
        bool currentEnabled = true;
        bool pendingRestate = true;   // first block after a manifest re-states enabled at sample 0 (spec D18)
        bool nextResetBefore = true;  // first block after a manifest carries resetBefore = true
        uint seqCounter;              // per object: 0 at the first block, +1 each; never restarts

        const long KeyframePeriodUs = 30_000_000; // K = 30 s keyframe period, fixed to the epoch clock (spec rule 11)
        long prevBlockPeriod = -1;    // floor(start_us / K) of the object's previous block; -1 = no block yet
        bool currentBlockIsKeyframe;  // set at the open block's first sample, consumed when it closes
        long lastTickUs = long.MinValue; // last sample timestamp; wall clock is not monotonic, so clamp forward-only

        internal PoseBlockRecorder(int jointCount, PoseSteps steps, PoseBlockCodec.Codec codec, long intervalUs, Action<PoseBlockEncoder.Result, bool, uint> onBlock)
        {
            this.jointCount = jointCount;
            this.onBlock = onBlock;
            offThread = DynamicManager.PoseEncodeOffThread;
            capacity = ComputeCapacity(jointCount, intervalUs);
            encoder = new PoseBlockEncoder(jointCount, PoseBlockEncoder.DefaultPresence(jointCount), steps, codec);
            recorder = new PoseStreamRecorder(jointCount, capacity, intervalUs, OnBlockClosed);
        }

        PoseSampleBuffer GetSnapshot()
        {
            return bufferPool.Count > 0 ? bufferPool.Pop() : new PoseSampleBuffer(jointCount, capacity);
        }

        /// <summary>Returns a snapshot buffer to the pool after the worker has finished with it (main thread).</summary>
        internal void ReturnBuffer(PoseSampleBuffer buffer) { bufferPool.Push(buffer); }

        // Max encoded-body bytes per block. Sized so the compressed block (4-byte prefix + zstd/gzip body) can
        // never exceed the ingest gateway's per-block stored limit of 983,616 bytes (960 KiB) - even for
        // incompressible data - so a block is never rejected and never needs splitting (spec rule 1). 960 KB
        // leaves headroom for the codec's worst-case expansion (~0.4%) and the prefix.
        const long MaxEncoderBodyBytes = 960_000;

        // Buffer capacity (= samples per block before an early close). One interval at a generous frame rate
        // (with headroom), capped by the body limit above (which also bounds per-rig RAM to < 1 MB, since a
        // dense sample is jointCount x 10 floats x 4 bytes). In VR the interval closes a block long before the
        // body cap, so the cap only bites synthetic extreme sample rates.
        static int ComputeCapacity(int jointCount, long intervalUs)
        {
            int channelSum = 7 + Math.Max(0, jointCount - 1) * 10;             // total group channels: root p+r (7), others p+r+s (10)
            int perSample = 12 + 4 * channelSum;                              // worst-case body bytes/sample: 4 time + 8 event + 4 x channels
            long maxN = Math.Max(1, (MaxEncoderBodyBytes - 28 - jointCount - 4) / perSample);
            long est = (long)Math.Ceiling(intervalUs / 1e6 * Cognitive3D_Preferences.ResolvePoseBufferFps() * 1.5); // target fps (device refresh rate or configured) x 1.5 headroom
            return (int)Math.Min(maxN, Math.Max(2, est));
        }

        /// <summary>Samples the rig this frame. rigJoints[0] is the root (world); 1..J-1 are local.</summary>
        internal void Tick(Transform[] rigJoints)
        {
            if (rigJoints == null || rigJoints.Length != jointCount) { return; }

            long tUs = (DateTime.UtcNow - UnixEpoch).Ticks / 10; // int64 microseconds since the Unix epoch
            if (tUs < lastTickUs) { tUs = lastTickUs; }          // wall clock can step backwards; keep samples non-decreasing so the encoder never rejects (drops) the block
            lastTickUs = tUs;
            recorder.BeginFrame(tUs);                            // may close + encode the previous block (timed under Encode)

            using (SampleMarker.Auto())
            {
                var buf = recorder.Buffer;
                buf.SetJoint(0, rigJoints[0].position, rigJoints[0].rotation, Vector3.one); // root: world, no scale
                for (int j = 1; j < jointCount; j++)
                {
                    Transform t = rigJoints[j];
                    buf.SetJoint(j, t.localPosition, t.localRotation, t.localScale);          // joints: local
                }

                // At the open block's first sample, decide whether it is a keyframe and re-state enabled at
                // sample 0. A block is a keyframe if it is the first after a manifest send, or its start falls
                // in a later 30 s period than the object's previous block (spec rule 11). The flag is read
                // when the block closes; the enabled event must be written here, on sample 0.
                if (buf.Count == 1)
                {
                    long period = buf.GetTime(0) / KeyframePeriodUs;
                    currentBlockIsKeyframe = pendingRestate || (prevBlockPeriod >= 0 && period > prevBlockPeriod);
                    prevBlockPeriod = period;
                    if (currentBlockIsKeyframe)
                    {
                        currentEvents.Add((0, currentEnabled ? 1 : 0)); // enabled re-stated with the value in effect
                    }
                    pendingRestate = false;
                }
            }
        }

        /// <summary>Records an enabled change (object shown/hidden). Every change rides the current full sample.</summary>
        internal void SetEnabled(bool enabled)
        {
            if (enabled == currentEnabled) { return; }
            currentEnabled = enabled;
            int idx = recorder.Buffer.Count - 1;
            if (idx < 0) { return; }
            if (currentEvents.Count > 0 && currentEvents[currentEvents.Count - 1].sampleIndex == idx)
            {
                currentEvents[currentEvents.Count - 1] = (idx, enabled ? 1 : 0); // one event per sample
            }
            else
            {
                currentEvents.Add((idx, enabled ? 1 : 0));
            }
        }

        /// <summary>Call whenever the object's manifest is (re)sent: closes the open block and re-baselines.</summary>
        internal void OnManifestSent()
        {
            recorder.Flush();        // a manifest send closes the open block first (spec rule 3.1)
            // reset the encoder's carry-over state. Off-thread, queue it as a marker so it applies in order
            // on the worker (after the block just flushed), never touching the encoder from the main thread.
            if (offThread) { PoseEncodeWorker.Enqueue(new PoseEncodeWorker.Job { Encoder = encoder, IsReset = true }); }
            else { encoder.Reset(); }
            pendingRestate = true;   // re-state enabled at the next block's first sample
            nextResetBefore = true;  // the next block carries resetBefore = true
        }

        /// <summary>Close the open block now (scene change, session end, pause, quit, object removal).</summary>
        internal void Flush()
        {
            recorder.Flush();
        }

        /// <summary>
        /// Marks the object hidden and flushes. Captures one final sample at the current pose and tags it
        /// enabled=false (the format requires every enabled change to ride a real sample), then closes the
        /// block so Session Replay knows the object is no longer visible. Used on GameObject disable/destroy.
        /// </summary>
        internal void DisableAndFlush(Transform[] rigJoints)
        {
            if (currentEnabled && rigJoints != null && rigJoints.Length == jointCount)
            {
                Tick(rigJoints);      // a final full sample at the current transform
                SetEnabled(false);    // the enabled=false event rides that sample
            }
            recorder.Flush();
        }

        void OnBlockClosed(PoseSampleBuffer buffer)
        {
            bool resetBefore = nextResetBefore;
            nextResetBefore = false;
            bool keyframe = currentBlockIsKeyframe;
            currentBlockIsKeyframe = false;
            uint seq = seqCounter++;

            if (offThread)
            {
                // snapshot the live buffer and hand it to the background worker; encode + zip run off-thread.
                // The callback (manifest + envelope + POST) still runs on the main thread when the result drains.
                PoseSampleBuffer snapshot = GetSnapshot();
                snapshot.CopyFrom(buffer);
                var events = new List<(int sampleIndex, int enabled)>(currentEvents);
                currentEvents.Clear();
                PoseEncodeWorker.Enqueue(new PoseEncodeWorker.Job
                {
                    Encoder = encoder, Buffer = snapshot, Events = events,
                    Seq = seq, ResetBefore = resetBefore, Keyframe = keyframe, OnBlock = onBlock, Owner = this,
                });
                return;
            }

            PoseBlockEncoder.Result result;
            using (EncodeMarker.Auto())
            {
                result = encoder.EncodeBlock(buffer, currentEvents, keyframe);
            }

            currentEvents.Clear();
            if (onBlock != null) { onBlock(result, resetBefore, seq); }
        }
    }
}
