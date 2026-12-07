using System;

namespace Cognitive3D.Serialization
{
    /// <summary>
    /// Per-object block-boundary controller for the pose stream. Owns the <see cref="PoseSampleBuffer"/>,
    /// decides when a block is complete, and hands the finished buffer to <see cref="onBlockClosed"/>.
    /// Close rules (per the format spec):
    ///  - A frame joins the open block while (frameTime - blockStart) &lt; interval.
    ///  - The first frame at or past the interval closes the current block (that frame excluded) and starts
    ///    the next, so block starts track the frame clock rather than round seconds.
    ///  - A full buffer also closes the block early.
    ///  - Scene change, session end, pause, quit and object removal force-close via <see cref="Flush"/>.
    /// Timing only; encoding, compression and upload are the callback's responsibility.
    /// </summary>
    internal class PoseStreamRecorder
    {
        readonly PoseSampleBuffer buffer;
        readonly long intervalMicroseconds;
        readonly Action<PoseSampleBuffer> onBlockClosed;

        long blockStartMicroseconds;
        bool hasOpenBlock;

        internal PoseStreamRecorder(int jointCount, int capacitySamples, long intervalMicroseconds, Action<PoseSampleBuffer> onBlockClosed)
        {
            buffer = new PoseSampleBuffer(jointCount, capacitySamples);
            this.intervalMicroseconds = intervalMicroseconds;
            this.onBlockClosed = onBlockClosed;
        }

        internal PoseSampleBuffer Buffer { get { return buffer; } }

        /// <summary>
        /// Begins this frame's sample. Call once per sampled frame, then populate joints via
        /// <see cref="PoseSampleBuffer.SetJoint"/> on <see cref="Buffer"/>. If the frame is at or past the
        /// interval (or the buffer is full), the current block is closed and handed off before this frame
        /// begins the next block.
        /// </summary>
        internal void BeginFrame(long frameTimeMicroseconds)
        {
            if (hasOpenBlock && (frameTimeMicroseconds - blockStartMicroseconds >= intervalMicroseconds || buffer.IsFull))
            {
                Flush();
            }

            if (!hasOpenBlock)
            {
                blockStartMicroseconds = frameTimeMicroseconds;
                hasOpenBlock = true;
            }

            buffer.BeginSample(frameTimeMicroseconds);
        }

        /// <summary>
        /// Close and hand off the current block right now (scene change, session end, pause, quit, removal).
        /// Does nothing if there is no open block or it has no samples (the spec forbids empty blocks).
        /// </summary>
        internal void Flush()
        {
            if (!hasOpenBlock || buffer.Count == 0)
            {
                hasOpenBlock = false;
                return;
            }

            if (onBlockClosed != null) { onBlockClosed(buffer); }

            buffer.Reset();
            hasOpenBlock = false;
        }
    }
}
