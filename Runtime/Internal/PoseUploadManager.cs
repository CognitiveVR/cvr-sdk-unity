using System.Collections.Generic;
using Cognitive3D.Serialization;

namespace Cognitive3D
{
    /// <summary>
    /// Master upload queue for the pose stream. Every rig's finished (already compressed) 5 s block is enqueued
    /// here; the queue flushes one Cap'n Proto envelope carrying all accumulated blocks when it either reaches
    /// the byte quota or a fixed time cadence elapses, whichever comes first. One upload therefore bundles many
    /// blocks from all rigs - fewer, larger requests, with the per-envelope overhead amortized.
    ///
    /// Manifests are NOT bundled: each is critical for rendering (an object cannot be decoded without it) and
    /// small, so it is POSTed on its own the moment it is available. If a data bundle is lost the object still
    /// renders (keyframes recover it); a lost manifest would leave the object invisible until the next send.
    ///
    /// The time cadence is measured from the previous flush (not from when the first block arrives), so a steady
    /// stream bundles ~2 block-intervals of data per upload; 11 s = 2 x 5 s plus slack for compression. The byte
    /// quota is the second safety net and also caps the queue's RAM.
    ///
    /// Runs alongside the free-form rig stream; disabling <see cref="DynamicManager.CapturePoseStream"/> stops it.
    /// </summary>
    internal static class PoseUploadManager
    {
        const int ByteQuota = 5 * 1024 * 1024; // flush (and cap queue RAM) once queued compressed blocks reach ~5 MB
        const float MaxSeconds = 11f;          // send 11 s after the earliest queued block arrived (spec rule 3)

        struct Pending
        {
            internal string ManifestId;
            internal PoseBlockEncoder.Result Block;
            internal bool ResetBefore;
            internal uint Seq;
        }

        static readonly List<Pending> queue = new List<Pending>();
        static long pendingBytes;    // compressed bytes currently queued (drives the byte quota)
        static float queueStartTime; // monotonic time the earliest queued block entered the empty queue (drives the timer)
        static int part;             // per-session upload counter

        /// <summary>Reset the per-session state. Call on session begin.</summary>
        internal static void ResetSession()
        {
            queue.Clear();
            pendingBytes = 0;
            part = 0;
        }

        /// <summary>
        /// Queue a finished block for bundled upload. When the block carries a manifest (a fresh-start block),
        /// the manifest is sent immediately on its own first, so it never waits in - or is lost with - a bundle.
        /// </summary>
        internal static void Enqueue(string manifestId, PoseBlockEncoder.Result block, bool resetBefore, uint seq, PosePayloadEnvelope.Manifest manifestOrNull)
        {
            if (manifestOrNull != null)
            {
                PostEnvelope(new List<PosePayloadEnvelope.Manifest> { manifestOrNull }, null, 0, 0); // manifest alone, now (no blocks => startUs/endUs = 0)
            }

            bool wasEmpty = queue.Count == 0;
            queue.Add(new Pending { ManifestId = manifestId, Block = block, ResetBefore = resetBefore, Seq = seq });
            pendingBytes += block.Blob.Length;

            // the 11 s timer counts from when this earliest block arrives into the empty queue (spec rule 3),
            // never from the last send - so the oldest queued block always waits the full interval.
            if (wasEmpty) { queueStartTime = UnityEngine.Time.realtimeSinceStartup; }
            if (pendingBytes >= ByteQuota) { FlushBundle(); }
        }

        /// <summary>Per-frame: flush once the earliest queued block has waited the full timer interval.</summary>
        internal static void Tick()
        {
            if (queue.Count > 0 && UnityEngine.Time.realtimeSinceStartup - queueStartTime >= MaxSeconds)
            {
                FlushBundle();
            }
        }

        /// <summary>Send any queued blocks now (session end, scene change, pause).</summary>
        internal static void FlushAll()
        {
            if (queue.Count > 0) { FlushBundle(); }
        }

        static void FlushBundle()
        {
            if (queue.Count == 0) { return; }

            var blocks = new List<PosePayloadEnvelope.Block>(queue.Count);
            long partStartUs = long.MaxValue;  // earliest block start in this part (the envelope's startUs)
            long partEndUs = long.MinValue;    // latest sample time in this part, inclusive (the envelope's endUs)
            for (int i = 0; i < queue.Count; i++)
            {
                var q = queue[i];
                if (q.Block.StartMicroseconds < partStartUs) { partStartUs = q.Block.StartMicroseconds; }
                if (q.Block.EndMicroseconds > partEndUs) { partEndUs = q.Block.EndMicroseconds; }
                blocks.Add(new PosePayloadEnvelope.Block
                {
                    ManifestId = q.ManifestId,
                    StartUs = q.Block.StartMicroseconds,
                    SampleCount = (uint)q.Block.SampleCount,
                    ResetBefore = q.ResetBefore,
                    Data = q.Block.Blob,
                    Seq = q.Seq,
                });
            }
            queue.Clear();
            pendingBytes = 0;

            PostEnvelope(null, blocks, partStartUs, partEndUs);
        }

        /// <summary>
        /// Builds one Cap'n Proto envelope (manifests, blocks, or both) and POSTs it. Either list may be null.
        /// startUs/endUs are the part's time range (earliest block start, latest sample time); pass 0/0 for a
        /// part with no blocks (e.g. a manifest-only part) - the gateway reads 0 as "not sent".
        /// </summary>
        static void PostEnvelope(IList<PosePayloadEnvelope.Manifest> manifests, IList<PosePayloadEnvelope.Block> blocks, long startUs, long endUs)
        {
            if (!Cognitive3D_Manager.IsInitialized) { return; }
            var scene = Cognitive3D_Manager.TrackingScene;
            if (scene == null || string.IsNullOrEmpty(scene.SceneId)) { return; } // no scene uploaded yet

            int p = System.Threading.Interlocked.Increment(ref part);
            byte[] envelope = PosePayloadEnvelope.Build(
                Cognitive3D_Manager.DeviceId,
                Cognitive3D_Manager.SessionID,
                scene.SceneId,
                (uint)scene.VersionNumber,
                "1.0",
                (ulong)(Cognitive3D_Manager.SessionTimeStamp * 1000.0),
                Cognitive3D_Manager.SDK_VERSION,
                (uint)p,
                manifests,
                blocks, startUs, endUs);

            string url = CognitiveStatics.PostPoseData();
            NetworkManager.PostPoseEnvelope(url, envelope);
        }
    }
}
