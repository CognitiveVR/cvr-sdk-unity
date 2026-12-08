using System.Collections.Generic;

namespace Cognitive3D.Serialization
{
    /// <summary>
    /// Builds the Cap'n Proto upload envelope for the pose stream (pose_payload.capnp), POSTed to /v0/pose.
    /// The envelope carries only metadata: who/which session/scene, each object's manifest (joint names) in
    /// the parts that (re)send it, and the list of blocks. Each block's bytes are the pose block format,
    /// untouched. Pure C# via <see cref="CapnpMessageBuilder"/> - no plugin, runs everywhere.
    ///
    /// Struct layouts (validated against `capnp decode`):
    ///   PosePayload    data 4w, ptr 7w   (sceneVersion@0.0, part@0.4, sessionStartMs@1.0, startUs@2.0, endUs@3.0;
    ///                                      ptr 0 userId,1 sessionId,2 sceneId,3 formatVersion,4 sdkVersion,5 manifests,6 blocks)
    ///   ObjectManifest data 1w, ptr 8w   (firstSeq@0.0; ptr 0 manifestId,1 name,2 mesh,3 fileType,4 riggingMappingType,5 joints,6 root,7 properties)
    ///   Joint          data 1w, ptr 2w   (j@0.0; ptr 0 meshName,1 properties)
    ///   Block          data 3w, ptr 2w   (startUs@0.0, sampleCount@1.0, resetBefore@1.4 bit0, seq@2.0; ptr 0 manifestId,1 data)
    /// Properties are not emitted yet (the pointer slots stay null = empty list).
    /// </summary>
    internal static class PosePayloadEnvelope
    {
        internal struct Joint
        {
            internal uint J;
            internal string MeshName;
            internal Joint(uint j, string meshName) { J = j; MeshName = meshName; }
        }

        internal class Manifest
        {
            internal string ManifestId;
            internal string Name;
            internal string Mesh;
            internal string FileType;
            internal string RiggingMappingType;
            internal string Root;             // "" for a normal (owner) object
            internal IList<Joint> Joints;
            internal uint FirstSeq;
        }

        internal class Block
        {
            internal string ManifestId;
            internal long StartUs;
            internal uint SampleCount;
            internal bool ResetBefore;
            internal byte[] Data;             // 4-byte prefix + compressed body, exactly as the encoder produced it
            internal uint Seq;
        }

        internal static byte[] Build(
            string userId, string sessionId, string sceneId, uint sceneVersion, string formatVersion,
            ulong sessionStartMs, string sdkVersion, uint part,
            IList<Manifest> manifests, IList<Block> blocks, long startUs, long endUs)
        {
            var b = new CapnpMessageBuilder();
            int pp = b.BeginRoot(4, 7);

            b.SetUInt32(pp, 0, sceneVersion);
            b.SetUInt32(pp, 4, part);
            b.SetUInt64(pp + 1, 0, sessionStartMs);
            b.SetInt64(pp + 2, 0, startUs);   // part time range: earliest block start (0 = not sent, e.g. a manifest-only part)
            b.SetInt64(pp + 3, 0, endUs);     // part time range: latest sample time, inclusive (0 = not sent)

            b.SetText(pp + 4, userId);
            b.SetText(pp + 5, sessionId);
            b.SetText(pp + 6, sceneId);
            b.SetText(pp + 7, formatVersion);
            b.SetText(pp + 8, sdkVersion);

            if (manifests != null && manifests.Count > 0)
            {
                int first = b.SetStructList(pp + 9, manifests.Count, 1, 8);
                for (int i = 0; i < manifests.Count; i++)
                {
                    int em = first + i * (1 + 8);
                    Manifest m = manifests[i];
                    b.SetUInt32(em, 0, m.FirstSeq);
                    b.SetText(em + 1, m.ManifestId);
                    b.SetText(em + 2, m.Name);
                    b.SetText(em + 3, m.Mesh);
                    b.SetText(em + 4, m.FileType);
                    b.SetText(em + 5, m.RiggingMappingType);
                    if (m.Joints != null && m.Joints.Count > 0)
                    {
                        int jf = b.SetStructList(em + 6, m.Joints.Count, 1, 2);
                        for (int k = 0; k < m.Joints.Count; k++)
                        {
                            int jw = jf + k * (1 + 2);
                            b.SetUInt32(jw, 0, m.Joints[k].J);
                            b.SetText(jw + 1, m.Joints[k].MeshName);
                            // jw+2 = properties: left null (empty)
                        }
                    }
                    b.SetText(em + 7, m.Root);
                    // em+8 = properties: left null (empty)
                }
            }

            if (blocks != null && blocks.Count > 0)
            {
                int first = b.SetStructList(pp + 10, blocks.Count, 3, 2); // blocks: ptr index 6; pointer section now starts at pp+4 => word pp+10
                for (int i = 0; i < blocks.Count; i++)
                {
                    int bw = first + i * (3 + 2);
                    Block blk = blocks[i];
                    b.SetInt64(bw, 0, blk.StartUs);
                    b.SetUInt32(bw + 1, 0, blk.SampleCount);
                    b.SetBit(bw + 1, 4, 0, blk.ResetBefore);
                    b.SetUInt32(bw + 2, 0, blk.Seq);
                    b.SetText(bw + 3, blk.ManifestId);
                    b.SetData(bw + 4, blk.Data);
                }
            }

            return b.ToPackedArray();
        }
    }
}
