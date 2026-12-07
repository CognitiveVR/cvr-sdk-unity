using System;
using System.IO;
using System.IO.Compression;
using ZstdSharp;

namespace Cognitive3D.Serialization
{
    /// <summary>
    /// Pose-stream block framing + compression (see "Pose stream: 1-second binary block format").
    ///
    /// A finished block is:  [ 4-byte uncompressed prefix ][ compressed body ]
    ///
    /// The prefix is read before decompressing, so it is never compressed:
    ///   byte 0  magic    0xC3   (wrong first byte fails fast instead of decoding garbage)
    ///   byte 1  version  1      (bumped on any layout change; old blocks stay readable)
    ///   byte 2  codec    0 none (tests only) / 1 zstd / 2 lz4 / 3 gzip
    ///   byte 3  flags    bit 0 = keyframe (rule 11); bits 1-7 reserved, written 0
    ///
    /// Every shipped codec carries its own integrity check so a corrupted blob fails
    /// instead of decoding to a wrong pose (gzip has a built-in CRC32; zstd uses its
    /// content checksum). Codec 0 (none) has no checksum and must never ship - production
    /// decoders reject it; it exists for tests and hex dumps only.
    ///
    /// This class only frames and (de)compresses the body bytes. Building the body itself
    /// (header, times, masks, joints, events) is a separate step.
    /// </summary>
    internal static class PoseBlockCodec
    {
        internal const byte Magic = 0xC3;
        internal const byte Version = 1;

        internal enum Codec : byte
        {
            None = 0, // tests/hex dumps only - no integrity check, never shipped
            Zstd = 1, // default once the native/managed lib is wired in
            Lz4 = 2,  // not implemented yet
            Gzip = 3, // built into .NET, no plugin - available everywhere today
        }

        internal const int PrefixLength = 4;

        internal const int ZstdLevel = 3; // format default (D7); provisional until the Quest encode-cost test

        // Keyframe flag (prefix bit 0). Keyframe blocks write 0x01 in the prefix flags byte so a reader can
        // seek to them; every other block writes 0x00. The ingest gateway accepts the flag as of the backend
        // update confirmed 2026-10-16.
        internal static bool EmitKeyframeFlag = true;

        /// <summary>
        /// Compresses <paramref name="body"/> with <paramref name="codec"/> and returns the full block
        /// (4-byte prefix followed by the compressed body). <paramref name="keyframe"/> sets prefix bit 0
        /// when <see cref="EmitKeyframeFlag"/> is enabled.
        /// </summary>
        internal static byte[] Wrap(byte[] body, Codec codec, bool keyframe = false)
        {
            if (body == null) { throw new ArgumentNullException(nameof(body)); }

            byte[] compressed = Compress(body, codec);

            var block = new byte[PrefixLength + compressed.Length];
            block[0] = Magic;
            block[1] = Version;
            block[2] = (byte)codec;
            block[3] = (keyframe && EmitKeyframeFlag) ? (byte)0x01 : (byte)0x00; // flags: bit 0 = keyframe
            Buffer.BlockCopy(compressed, 0, block, PrefixLength, compressed.Length);
            return block;
        }

        /// <summary>
        /// Validates the prefix and returns the decompressed body. Used by round-trip tests.
        /// </summary>
        internal static byte[] Unwrap(byte[] block)
        {
            if (block == null || block.Length < PrefixLength) { throw new ArgumentException("block too short"); }
            if (block[0] != Magic) { throw new InvalidDataException($"bad magic 0x{block[0]:X2} (expected 0x{Magic:X2})"); }
            if (block[1] != Version) { throw new InvalidDataException($"unknown version {block[1]}"); }

            var codec = (Codec)block[2];
            var compressed = new byte[block.Length - PrefixLength];
            Buffer.BlockCopy(block, PrefixLength, compressed, 0, compressed.Length);
            return Decompress(compressed, codec);
        }

        static byte[] Compress(byte[] body, Codec codec)
        {
            switch (codec)
            {
                case Codec.None:
                    return body;
                case Codec.Gzip:
                    return GzipCompress(body);
                case Codec.Zstd:
                    return ZstdCompress(body);
                case Codec.Lz4:
                    throw new NotImplementedException("lz4 codec not implemented");
                default:
                    throw new ArgumentOutOfRangeException(nameof(codec), codec, "unknown codec");
            }
        }

        static byte[] Decompress(byte[] compressed, Codec codec)
        {
            switch (codec)
            {
                case Codec.None:
                    return compressed;
                case Codec.Gzip:
                    return GzipDecompress(compressed);
                case Codec.Zstd:
                    return ZstdDecompress(compressed);
                case Codec.Lz4:
                    throw new NotImplementedException("lz4 codec not implemented");
                default:
                    throw new InvalidDataException($"unknown codec {(byte)codec}");
            }
        }

        static byte[] ZstdCompress(byte[] body)
        {
            //content checksum + content size on (spec requires both); content size lets the decoder enforce
            //the size cap before decompressing, and the checksum makes a corrupt blob fail instead of
            //decoding to a wrong pose.
            using (var compressor = new Compressor(ZstdLevel))
            {
                compressor.SetParameter(ZstdSharp.Unsafe.ZSTD_cParameter.ZSTD_c_checksumFlag, 1);
                compressor.SetParameter(ZstdSharp.Unsafe.ZSTD_cParameter.ZSTD_c_contentSizeFlag, 1);
                return compressor.Wrap(body).ToArray();
            }
        }

        static byte[] ZstdDecompress(byte[] compressed)
        {
            using (var decompressor = new Decompressor())
            {
                return decompressor.Unwrap(compressed).ToArray();
            }
        }

        static byte[] GzipCompress(byte[] body)
        {
            using (var output = new MemoryStream())
            {
                using (var gzip = new GZipStream(output, CompressionLevel.Optimal, leaveOpen: true))
                {
                    gzip.Write(body, 0, body.Length);
                }
                return output.ToArray();
            }
        }

        static byte[] GzipDecompress(byte[] compressed)
        {
            using (var input = new MemoryStream(compressed))
            using (var gzip = new GZipStream(input, CompressionMode.Decompress))
            using (var output = new MemoryStream())
            {
                gzip.CopyTo(output);
                return output.ToArray();
            }
        }
    }
}
