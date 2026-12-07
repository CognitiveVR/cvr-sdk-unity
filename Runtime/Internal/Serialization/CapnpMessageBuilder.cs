using System;
using System.Collections.Generic;
using System.Text;

namespace Cognitive3D.Serialization
{
    /// <summary>
    /// Minimal single-segment Cap'n Proto message writer, just enough to build the pose upload envelope
    /// (see pose_payload.capnp). Pure C# byte-writing - no native plugin, no code generation - so it runs
    /// unchanged on PC, Editor and Quest (IL2CPP). Everything is little-endian, 8-byte words.
    ///
    /// Children are always allocated after their parent, so every pointer offset is non-negative. Field
    /// offsets follow Cap'n Proto's struct layout; they are validated against the official `capnp decode`.
    /// </summary>
    internal class CapnpMessageBuilder
    {
        readonly List<byte> buf = new List<byte>();

        int WordCount { get { return buf.Count / 8; } }

        /// <summary>Appends n zeroed words and returns the index of the first.</summary>
        int AllocWords(int n)
        {
            int start = WordCount;
            for (int i = 0; i < n * 8; i++) { buf.Add(0); }
            return start;
        }

        void WriteWord(int word, ulong value)
        {
            int b = word * 8;
            for (int i = 0; i < 8; i++) { buf[b + i] = (byte)(value >> (8 * i)); }
        }

        void SetU16(int word, int byteOffset, ushort v) { int b = word * 8 + byteOffset; buf[b] = (byte)v; buf[b + 1] = (byte)(v >> 8); }
        void SetU32(int word, int byteOffset, uint v) { int b = word * 8 + byteOffset; for (int i = 0; i < 4; i++) { buf[b + i] = (byte)(v >> (8 * i)); } }
        void SetU64(int word, int byteOffset, ulong v) { int b = word * 8 + byteOffset; for (int i = 0; i < 8; i++) { buf[b + i] = (byte)(v >> (8 * i)); } }

        internal void SetUInt32(int word, int byteOffset, uint v) { SetU32(word, byteOffset, v); }
        internal void SetUInt64(int word, int byteOffset, ulong v) { SetU64(word, byteOffset, v); }
        internal void SetInt64(int word, int byteOffset, long v) { SetU64(word, byteOffset, unchecked((ulong)v)); }
        internal void SetBit(int word, int byteOffset, int bit, bool value)
        {
            int b = word * 8 + byteOffset;
            if (value) { buf[b] |= (byte)(1 << bit); } else { buf[b] &= (byte)~(1 << bit); }
        }

        // --- pointers ---------------------------------------------------------

        internal void SetStructPtr(int ptrWord, int targetWord, int dataWords, int ptrWords)
        {
            long offset = targetWord - (ptrWord + 1);
            ulong w = 0; // type 0 = struct
            w |= ((ulong)(offset & 0x3FFFFFFF)) << 2;
            w |= (ulong)(ushort)dataWords << 32;
            w |= (ulong)(ushort)ptrWords << 48;
            WriteWord(ptrWord, w);
        }

        // non-composite list (used for Text and Data: element size 2 = one byte)
        void SetListPtr(int ptrWord, int targetWord, int elementSizeTag, ulong count)
        {
            long offset = targetWord - (ptrWord + 1);
            ulong w = 1; // type 1 = list
            w |= ((ulong)(offset & 0x3FFFFFFF)) << 2;
            w |= (ulong)elementSizeTag << 32;
            w |= (count & 0x1FFFFFFF) << 35;
            WriteWord(ptrWord, w);
        }

        /// <summary>Writes a UTF-8 Text pointer at ptrWord. Empty/null is left as a null pointer (reads as "").</summary>
        internal void SetText(int ptrWord, string s)
        {
            if (string.IsNullOrEmpty(s)) { return; } // null pointer => default ""
            byte[] utf8 = Encoding.UTF8.GetBytes(s);
            int count = utf8.Length + 1; // Text includes a trailing null byte in its count
            int words = (count + 7) / 8;
            int start = AllocWords(words);
            for (int i = 0; i < utf8.Length; i++) { buf[start * 8 + i] = utf8[i]; } // last byte stays 0
            SetListPtr(ptrWord, start, 2, (ulong)count);
        }

        /// <summary>Writes a Data (byte blob) pointer at ptrWord. No null terminator.</summary>
        internal void SetData(int ptrWord, byte[] data)
        {
            if (data == null || data.Length == 0) { SetListPtr(ptrWord, WordCount, 2, 0); return; }
            int words = (data.Length + 7) / 8;
            int start = AllocWords(words);
            for (int i = 0; i < data.Length; i++) { buf[start * 8 + i] = data[i]; }
            SetListPtr(ptrWord, start, 2, (ulong)data.Length);
        }

        /// <summary>
        /// Allocates a composite (struct) list of <paramref name="count"/> elements and writes the list
        /// pointer at ptrWord. Returns the word index of the first element (the tag word is just before it).
        /// Each element occupies dataWords + ptrWords words, laid out contiguously.
        /// </summary>
        internal int SetStructList(int ptrWord, int count, int dataWords, int ptrWords)
        {
            int perElement = dataWords + ptrWords;
            int tagWord = AllocWords(1 + count * perElement);

            // tag word: a struct pointer whose "offset" field carries the ELEMENT COUNT (not an offset)
            ulong tag = 0;
            tag |= ((ulong)((uint)count & 0x3FFFFFFF)) << 2;
            tag |= (ulong)(ushort)dataWords << 32;
            tag |= (ulong)(ushort)ptrWords << 48;
            WriteWord(tagWord, tag);

            // list pointer: element size 7 = composite; count field = total words of elements (excl. tag)
            long offset = tagWord - (ptrWord + 1);
            ulong lp = 1;
            lp |= ((ulong)(offset & 0x3FFFFFFF)) << 2;
            lp |= (ulong)7 << 32;
            lp |= ((ulong)(count * perElement) & 0x1FFFFFFF) << 35;
            WriteWord(ptrWord, lp);

            return tagWord + 1;
        }

        /// <summary>Reserves the root pointer (word 0) and the root struct, returns the root struct's word index.</summary>
        internal int BeginRoot(int dataWords, int ptrWords)
        {
            AllocWords(1);                                   // word 0 = root pointer
            int root = AllocWords(dataWords + ptrWords);
            SetStructPtr(0, root, dataWords, ptrWords);
            return root;
        }

        /// <summary>Returns the finished message with its single-segment stream framing (unpacked).</summary>
        internal byte[] ToArray()
        {
            int segWords = WordCount;
            var outBytes = new byte[8 + buf.Count];          // 4-byte (segCount-1)=0, 4-byte segment size in words
            // segment count - 1 = 0
            outBytes[0] = 0; outBytes[1] = 0; outBytes[2] = 0; outBytes[3] = 0;
            // segment 0 size in words
            outBytes[4] = (byte)segWords; outBytes[5] = (byte)(segWords >> 8); outBytes[6] = (byte)(segWords >> 16); outBytes[7] = (byte)(segWords >> 24);
            buf.CopyTo(outBytes, 8);
            return outBytes;
        }

        /// <summary>
        /// Returns the message in Cap'n Proto's packed serialization (what the ingest gateway expects).
        /// Packing is a simple word-wise zero compression over the unpacked bytes: per word, a tag byte
        /// marks which of its 8 bytes are non-zero, followed by just those bytes; runs of all-zero words are
        /// collapsed, and an all-non-zero word is tagged 0xFF with a trailing raw-word count (0 here).
        /// </summary>
        internal byte[] ToPackedArray()
        {
            byte[] msg = ToArray();                 // word-aligned unpacked message
            int wordCount = msg.Length / 8;
            var outBytes = new List<byte>(msg.Length);
            int i = 0;
            while (i < wordCount)
            {
                int b = i * 8;
                byte tag = 0;
                for (int k = 0; k < 8; k++) { if (msg[b + k] != 0) { tag |= (byte)(1 << k); } }

                if (tag == 0x00)
                {
                    int run = 1;
                    while (i + run < wordCount && IsZeroWord(msg, (i + run) * 8) && run < 256) { run++; }
                    outBytes.Add(0x00);
                    outBytes.Add((byte)(run - 1));   // count of consecutive zero words, minus 1
                    i += run;
                }
                else if (tag == 0xFF)
                {
                    outBytes.Add(0xFF);
                    for (int k = 0; k < 8; k++) { outBytes.Add(msg[b + k]); }
                    outBytes.Add(0x00);              // 0 uncompressed words follow (valid; simplest)
                    i += 1;
                }
                else
                {
                    outBytes.Add(tag);
                    for (int k = 0; k < 8; k++) { if (msg[b + k] != 0) { outBytes.Add(msg[b + k]); } }
                    i += 1;
                }
            }
            return outBytes.ToArray();
        }

        static bool IsZeroWord(byte[] msg, int b)
        {
            for (int k = 0; k < 8; k++) { if (msg[b + k] != 0) { return false; } }
            return true;
        }
    }
}
