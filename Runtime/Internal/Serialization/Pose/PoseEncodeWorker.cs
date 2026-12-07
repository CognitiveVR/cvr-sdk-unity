using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;

namespace Cognitive3D.Serialization
{
    /// <summary>
    /// Optional background thread that runs the pose block encode + compression off the main thread, so the
    /// once-per-second encode+zip spike (which scales with the number of rigs) doesn't land on a game frame.
    ///
    /// Design: the main thread snapshots the just-closed sample buffer and enqueues a job here; a single
    /// worker processes jobs FIFO (so each object's blocks stay in order, which the delta table requires),
    /// encodes + compresses, and pushes the finished block to an output queue; the main thread drains that
    /// queue each frame and runs the existing callback (manifest + envelope + POST stay on the main thread,
    /// because UnityWebRequest is main-thread-only). Manifest resets are queued as markers so they apply in
    /// order on the worker, never touching the encoder from the main thread.
    ///
    /// Enabled by <c>DynamicManager.PoseEncodeOffThread</c>. When off, none of this runs and the encode is
    /// synchronous as before.
    /// </summary>
    internal static class PoseEncodeWorker
    {
        internal struct Job
        {
            internal PoseBlockEncoder Encoder;
            internal PoseSampleBuffer Buffer;    // null for a reset marker
            internal List<(int sampleIndex, int enabled)> Events;
            internal uint Seq;
            internal bool ResetBefore;
            internal bool Keyframe;              // write every group in full + set the prefix keyframe flag
            internal bool IsReset;               // true = reset the encoder (manifest sent), no block
            internal Action<PoseBlockEncoder.Result, bool, uint> OnBlock;
            internal PoseBlockRecorder Owner;    // returns the snapshot buffer to its pool after draining
        }

        struct Done
        {
            internal Action<PoseBlockEncoder.Result, bool, uint> OnBlock;
            internal PoseBlockEncoder.Result Result;
            internal bool ResetBefore;
            internal uint Seq;
            internal PoseSampleBuffer Buffer;
            internal PoseBlockRecorder Owner;
        }

        static BlockingCollection<Job> input;
        static readonly ConcurrentQueue<Done> output = new ConcurrentQueue<Done>();
        static Thread thread;
        static int inFlight; // block jobs enqueued but not yet drained on the main thread
        static readonly object startLock = new object();

        static void EnsureStarted()
        {
            if (thread != null) { return; }
            lock (startLock)
            {
                if (thread != null) { return; }
                input = new BlockingCollection<Job>();
                thread = new Thread(Loop) { IsBackground = true, Name = "Cognitive3D Pose Encode" };
                thread.Start();
            }
        }

        /// <summary>Main thread: hand a block (or a reset marker) to the worker.</summary>
        internal static void Enqueue(Job job)
        {
            EnsureStarted();
            if (!job.IsReset) { Interlocked.Increment(ref inFlight); }
            input.Add(job);
        }

        static void Loop()
        {
            foreach (var job in input.GetConsumingEnumerable())
            {
                try
                {
                    if (job.IsReset) { job.Encoder.Reset(); continue; }
                    var result = job.Encoder.EncodeBlock(job.Buffer, job.Events, job.Keyframe);
                    output.Enqueue(new Done
                    {
                        OnBlock = job.OnBlock, Result = result, ResetBefore = job.ResetBefore,
                        Seq = job.Seq, Buffer = job.Buffer, Owner = job.Owner,
                    });
                }
                catch (Exception e)
                {
                    Interlocked.Decrement(ref inFlight);
                    UnityEngine.Debug.LogError("[POSE] encode worker error: " + e);
                }
            }
        }

        /// <summary>Main thread, once per frame: run the callback (manifest + envelope + POST) for finished blocks.</summary>
        internal static void DrainResults()
        {
            Done d;
            while (output.TryDequeue(out d))
            {
                if (d.OnBlock != null) { d.OnBlock(d.Result, d.ResetBefore, d.Seq); }
                if (d.Owner != null && d.Buffer != null) { d.Owner.ReturnBuffer(d.Buffer); }
                Interlocked.Decrement(ref inFlight);
            }
        }

        /// <summary>Main thread, on session end: wait for queued blocks to finish, then drain + POST them.</summary>
        internal static void FlushAndDrain()
        {
            if (input == null) { return; }
            int guard = 0; // never spin forever if something wedged
            while (Interlocked.CompareExchange(ref inFlight, 0, 0) > 0 && guard++ < 5000)
            {
                DrainResults();
                Thread.Sleep(1);
            }
            DrainResults();
        }
    }
}
