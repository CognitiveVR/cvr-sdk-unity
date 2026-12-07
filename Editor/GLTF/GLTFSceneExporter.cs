using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Cognitive3D.GLTF.Schema;
using UnityEngine;
using UnityEngine.Rendering;
using Cognitive3D.UnityGLTF.Extensions;
#if C3D_TMPRO
using TMPro;
#endif

namespace Cognitive3D.UnityGLTF
{
	using CameraType = Cognitive3D.GLTF.Schema.CameraType;
	using WrapMode = Cognitive3D.GLTF.Schema.WrapMode;
	using Path = System.IO.Path;
	public class GLTFSceneExporter
	{
		//shaders may have custom implementations for values (such as using roughness for roughness) unlike unity standard shader
		//CONSIDER how to deal with separate metallic/roughness maps?
		//CONSIDER should this just render out required channels and hold them in memory until they get combined/saved?
		//TODO support for emission and occlusion maps/values
		//TODO support texture tiling
		public abstract class ShaderPropertyCollection
		{
			public List<string> ShaderNames = new List<string>();

			public string AlbedoMapName;
			public string AlbedoColorName;

			public string MetallicMapName;
			public string MetallicPowerName;
			//the shader to apply when exporting texture. ignored if empty
			public string MetallicProcessShader;

			public string RoughnessMapName;
			public string RoughnessPowerName;
			//the shader to apply when exporting texture. ignored if empty
			public string RoughnessProcessShader;

			public string NormalMapName;
			public string NormalMapPowerName;
			//the shader to apply when exporting texture. ignored if empty
			public string NormalProcessShader;

			//public string EmissionMapName;
			//public string EmissionColorName;

			//public string OcclusionMapName;
			//public string OcclusionPowerName;

			public virtual void FillProperties(GLTFSceneExporter exporter, GLTFMaterial material, Material materialAsset)
			{
				material.DoubleSided = materialAsset.HasProperty("_Cull") && materialAsset.GetInt("_Cull") == (float)CullMode.Off;

				if (materialAsset.HasProperty("_Cutoff"))
				{
					material.AlphaCutoff = materialAsset.GetFloat("_Cutoff");
				}

				switch (materialAsset.GetTag("RenderType", false, ""))
				{
					case "TransparentCutout":
						material.AlphaMode = AlphaMode.MASK;
						break;
					case "Transparent":
						material.AlphaMode = AlphaMode.BLEND;
						break;
					default:
						material.AlphaMode = AlphaMode.OPAQUE;
						break;
				}

				var pbr = new PbrMetallicRoughness() { MetallicFactor = 0, RoughnessFactor = 1.0f };

				Texture tempTexture;
				Color tempColor;
				float tempFactor;

				if (TryGetAlbedoMap(materialAsset, out tempTexture))
				{
					pbr.BaseColorTexture = exporter.ExportTextureInfo(tempTexture, TextureMapType.Main, false, string.Empty);
					exporter.ExportTextureTransform(pbr.BaseColorTexture, materialAsset, AlbedoMapName);
				}
				if (TryGetAlbedoColor(materialAsset, out tempColor))
				{
					pbr.BaseColorFactor = tempColor.ToNumericsColorRaw();
				}

				if (TryGetMetallicMap(materialAsset, out tempTexture))
				{
					pbr.MetallicRoughnessTexture = exporter.ExportTextureInfo(tempTexture, TextureMapType.MetallicGloss, true, MetallicProcessShader);
					exporter.ExportTextureTransform(pbr.MetallicRoughnessTexture, materialAsset, MetallicMapName);
				}
				if (TryGetMetallicPower(materialAsset, out tempFactor))
				{
					pbr.MetallicFactor = tempFactor;
				}

				if (TryGetRoughnessMap(materialAsset, out tempTexture))
				{
					pbr.MetallicRoughnessTexture = exporter.ExportTextureInfo(tempTexture, TextureMapType.MetallicGloss, true, RoughnessProcessShader);
					exporter.ExportTextureTransform(pbr.MetallicRoughnessTexture, materialAsset, RoughnessMapName);
				}
				if (TryGetRoughness(materialAsset, out tempFactor))
				{
					pbr.RoughnessFactor = tempFactor;
				}

				if (TryGetNormalMap(materialAsset, out tempTexture))
				{
					material.NormalTexture = exporter.ExportNormalTextureInfo(tempTexture, TextureMapType.Bump, materialAsset, NormalProcessShader);
					exporter.ExportTextureTransform(material.NormalTexture, materialAsset, NormalMapName);
				}

				material.PbrMetallicRoughness = pbr;
			}

			public virtual bool TryGetAlbedoColor(Material m, out Color color)
			{
				color = Color.white;
				if (m.HasProperty(AlbedoColorName))
				{
					color = m.GetColor(AlbedoColorName);
					return true;
				}
				return false;
			}

			public virtual bool TryGetAlbedoMap(Material m, out Texture texture)
			{
				texture = null;
				if (m.HasProperty(AlbedoMapName))
				{
					texture = m.GetTexture(AlbedoMapName);
					if (texture == null)
					{
						return false;
					}
					return true;
				}
				return false;
			}

			public virtual bool TryGetMetallicPower(Material m, out float power)
			{
				power = 0;
				if (m.HasProperty(MetallicPowerName))
				{
					power = m.GetFloat(MetallicPowerName);
					return true;
				}
				return false;
			}

			public virtual bool TryGetMetallicMap(Material m, out Texture texture)
			{
				texture = null;
				if (m.HasProperty(MetallicMapName))
				{
					texture = m.GetTexture(MetallicMapName);
					if (texture == null)
					{
						return false;
					}
					return true;
				}
				return false;
			}

			public virtual bool TryGetRoughness(Material m, out float power)
			{
				power = 0;
				if (m.HasProperty(RoughnessPowerName))
				{
					power = m.GetFloat(RoughnessPowerName);
					return true;
				}
				return false;
			}

			public virtual bool TryGetRoughnessMap(Material m, out Texture texture)
			{
				texture = null;
				if (m.HasProperty(RoughnessMapName))
				{
					texture = m.GetTexture(RoughnessMapName);
					if (texture == null)
					{
						return false;
					}
					return true;
				}
				return false;
			}

			public virtual bool TryGetNormalMap(Material m, out Texture texture)
			{
				texture = null;
				if (m.HasProperty(NormalMapName))
				{
					texture = m.GetTexture(NormalMapName);
					if (texture == null)
					{
						return false;
					}
					return true;
				}
				return false;
			}

			public virtual bool TryGetNormalPower(Material m, out float power)
			{
				power = 0;
				if (m.HasProperty(NormalMapPowerName))
				{
					power = m.GetFloat(NormalMapPowerName);
					return true;
				}
				return false;
			}
		}

		public class TextureImageCache
		{
			public TextureId Id;
			public GLTFRoot Root;
			public Texture texture;
			public TextureMapType textureMapType;
		}

		public enum TextureMapType
		{
			Main,
			Bump,
			SpecGloss,
			Emission,
			MetallicGloss,
			Light,
			Occlusion
		}

		internal struct ImageInfo
		{
			public Texture2D texture;
			public TextureMapType textureMapType;

			public bool Linear;
			public string ShaderOverrideName;
		}

		static Dictionary<string, ShaderPropertyCollection> MaterialExportPropertyCollection;

		//public delegate string RetrieveTexturePathDelegate(Texture texture);

		private enum IMAGETYPE
		{
			RGB,
			RGBA,
			R,
			G,
			B,
			A,
			G_INVERT
		}

		private Transform[] _rootTransforms;
		private GLTFRoot _root;
		private BufferId _bufferId;
		private GLTFBuffer _buffer;
		private BinaryWriter _bufferWriter;
		private List<ImageInfo> _imageInfos;
		private List<TextureImageCache> _textures;
		private List<Material> _materials;

		//private RetrieveTexturePathDelegate _retrieveTexturePathDelegate;

		private const uint MagicGLTF = 0x46546C67;
		private const uint Version = 2;
		private const uint MagicJson = 0x4E4F534A;
		private const uint MagicBin = 0x004E4942;
		private const int GLTFHeaderSize = 12;
		private const int SectionHeaderSize = 8;

		protected struct PrimKey
		{
			public Mesh Mesh;
			public Material[] Materials;
		}
		private readonly Dictionary<PrimKey, MeshId> _primOwner = new Dictionary<PrimKey, MeshId>();
		private readonly Dictionary<Mesh, MeshPrimitive[]> _meshToPrims = new Dictionary<Mesh, MeshPrimitive[]>();

		//skinned-mesh (rig) export. When true, SkinnedMeshRenderers are exported with a glTF skin
		//(skeleton + joints + inverseBindMatrices + JOINTS_0/WEIGHTS_0) instead of being baked to a static mesh.
		public bool ExportSkinnedMeshes = false;
		//maps every exported transform to its node id so skins can resolve their joint/skeleton node references
		private readonly Dictionary<Transform, NodeId> _exportedNodes = new Dictionary<Transform, NodeId>();
		//skins are resolved after the whole node tree exists (joint node ids must already be assigned)
		private readonly List<KeyValuePair<Node, SkinnedMeshRenderer>> _pendingSkins = new List<KeyValuePair<Node, SkinnedMeshRenderer>>();

		//rigged dynamic with one or more SkinnedMeshRenderers (e.g. a character split into body/hair/clothes meshes):
		//when SkinJointOrder is set, ALL of the dynamic's skinned meshes are written as ONE glTF mesh (a primitive per
		//material) bound to ONE skin whose joints follow SkinJointOrder - DynamicObject.GetBoneTransforms(), the same
		//order the rig stream uses - so stream joint index N == glTF joint N regardless of how the model is split.
		public Transform[] SkinJointOrder;
		private bool _combinedSkinExported;
		private Node _combinedSkinNode;
		private Matrix4x4[] _combinedSkinBindposes;

		//rigid-rig skin export. For a rig whose mesh parts are plain MeshRenderers parented under bones
		//(no SkinnedMeshRenderer), each part is bound to its bone with a single-bone skin so the exported glTF still
		//carries a real skeleton (skins/joints). RigBones is the ordered bone list (root first) from DynamicObject.GetBoneTransforms().
		public bool ExportRigidRigAsSkin = false;
		public Transform[] RigBones;
		private Dictionary<Transform, int> _rigBoneIndex;
		private readonly List<Node> _pendingRigidPartNodes = new List<Node>();
		//skinned rigid-part nodes are hoisted to the scene root (identity transform) so no bone ancestor transform
		//stacks on top of the skin. Collected during export, added to the scene after the tree is built.
		private readonly List<NodeId> _rigidPartRootNodes = new List<NodeId>();

		// Settings
		public static bool ExportNames = true; //MUST BE TRUE
		public static bool RequireExtensions = false; //PROBABLY FALSE

		readonly string[] mainTextureNameStarts = new string[] { "_diffuse", "_albedo", "_main", "_maincolor", "_color", "_base", "diffuse", "albedo", "main", "maincolor", "base", "color" };
		readonly string[] mainTextureNameEnds = new string[] { "map", "tex", "texture", "" };

		public Cognitive3D.DynamicObject Dynamic;

		/// <summary>
		/// Create a GLTFExporter that exports out a transform. if dynamic is NOT set, skip any dynamic objects in nodes. if dynamic IS set, skip any dynamics that are not equal to this object
		/// </summary>
		/// <param name="rootTransforms">Root transform of object to export</param>
		public GLTFSceneExporter(Transform[] rootTransforms, Cognitive3D.DynamicObject dynamic = null)
		{
			if (MaterialExportPropertyCollection == null)
			{
				var subclassTypes = System.Reflection.Assembly.GetAssembly(typeof(ShaderPropertyCollection)).GetTypes();
				MaterialExportPropertyCollection = new Dictionary<string, ShaderPropertyCollection>();

				foreach (var t in subclassTypes)
				{
					if (t.IsSubclassOf(typeof(ShaderPropertyCollection)))
					{
						var shaderProperties = System.Activator.CreateInstance(t);
						var collection = shaderProperties as ShaderPropertyCollection;
						foreach (var shaderName in collection.ShaderNames)
						{
							MaterialExportPropertyCollection.Add(shaderName, collection);
							//Debug.Log(shaderName + "   " + collection.GetType().ToString());
						}
					}
				}
			}

			Dynamic = dynamic;
			//_retrieveTexturePathDelegate = retrieveTexturePathDelegate;

			_rootTransforms = rootTransforms;
			_root = new GLTFRoot
			{
				Accessors = new List<Accessor>(),
				Asset = new Asset
				{
					Version = "2.0"
				},
				Buffers = new List<GLTFBuffer>(),
				BufferViews = new List<BufferView>(),
				Cameras = new List<GLTFCamera>(),
				Images = new List<GLTFImage>(),
				Materials = new List<GLTFMaterial>(),
				Meshes = new List<GLTFMesh>(),
				Nodes = new List<Node>(),
				Samplers = new List<Sampler>(),
				Scenes = new List<GLTFScene>(),
				Skins = new List<Skin>(),
				Textures = new List<GLTFTexture>()
			};

			if (_root.ExtensionsUsed == null)
				_root.ExtensionsUsed = new List<string>(new[] { "KHR_lights_punctual" });

			_imageInfos = new List<ImageInfo>();
			_materials = new List<Material>();
			_textures = new List<TextureImageCache>();

			_buffer = new GLTFBuffer();
			_bufferId = new BufferId
			{
				Id = _root.Buffers.Count,
				Root = _root
			};
			_root.Buffers.Add(_buffer);
		}

		List<Cognitive3D.BakeableMesh> OverrideBakeables = new List<Cognitive3D.BakeableMesh>();
		public void SetNonStandardOverrides(List<Cognitive3D.BakeableMesh> meshes)
		{
			OverrideBakeables = meshes;
		}

		/// <summary>
		/// Gets the root object of the exported GLTF
		/// </summary>
		/// <returns>Root parsed GLTF Json</returns>
		public GLTFRoot GetRoot()
		{
			return _root;
		}

		/// <summary>
		/// Writes a binary GLB file with filename at path.
		/// </summary>
		/// <param name="path">File path for saving the binary file</param>
		/// <param name="fileName">The name of the GLTF file</param>
		public void SaveGLB(string path, string fileName)
		{
			Stream binStream = new MemoryStream();
			Stream jsonStream = new MemoryStream();

			_bufferWriter = new BinaryWriter(binStream);

			TextWriter jsonWriter = new StreamWriter(jsonStream, Encoding.ASCII);

			_root.Scene = ExportScene(fileName, _rootTransforms);

			_buffer.ByteLength = (uint)_bufferWriter.BaseStream.Length;

			_root.Serialize(jsonWriter);

			_bufferWriter.Flush();
			jsonWriter.Flush();

			// align to 4-byte boundary to comply with spec.
			AlignToBoundary(jsonStream);
			AlignToBoundary(binStream, 0x00);

			int glbLength = (int)(GLTFHeaderSize + SectionHeaderSize +
				jsonStream.Length + SectionHeaderSize + binStream.Length);

			string fullPath = Path.Combine(path, Path.ChangeExtension(fileName, "glb"));


			using (FileStream glbFile = new FileStream(fullPath, FileMode.Create))
			{

				BinaryWriter writer = new BinaryWriter(glbFile);

				// write header
				writer.Write(MagicGLTF);
				writer.Write(Version);
				writer.Write(glbLength);

				// write JSON chunk header.
				writer.Write((int)jsonStream.Length);
				writer.Write(MagicJson);

				jsonStream.Position = 0;
				CopyStream(jsonStream, writer);

				writer.Write((int)binStream.Length);
				writer.Write(MagicBin);

				binStream.Position = 0;
				CopyStream(binStream, writer);

				writer.Flush();
			}

			ExportImages(path, new List<string>());
		}

		/// <summary>
		/// Convenience function to copy from a stream to a binary writer, for
		/// compatibility with pre-.NET 4.0.
		/// Note: Does not set position/seek in either stream. After executing,
		/// the input buffer's position should be the end of the stream.
		/// </summary>
		/// <param name="input">Stream to copy from</param>
		/// <param name="output">Stream to copy to.</param>
		private static void CopyStream(Stream input, BinaryWriter output)
		{
			byte[] buffer = new byte[8 * 1024];
			int length;
			while ((length = input.Read(buffer, 0, buffer.Length)) > 0)
			{
				output.Write(buffer, 0, length);
			}
		}

		/// <summary>
		/// Pads a stream with additional bytes.
		/// </summary>
		/// <param name="stream">The stream to be modified.</param>
		/// <param name="pad">The padding byte to append. Defaults to ASCII
		/// space (' ').</param>
		/// <param name="boundary">The boundary to align with, in bytes.
		/// </param>
		private static void AlignToBoundary(Stream stream, byte pad = (byte)' ', uint boundary = 4)
		{
			uint currentLength = (uint)stream.Length;
			uint newLength = CalculateAlignment(currentLength, boundary);
			for (int i = 0; i < newLength - currentLength; i++)
			{
				stream.WriteByte(pad);
			}
		}

		/// <summary>
		/// Calculates the number of bytes of padding required to align the
		/// size of a buffer with some multiple of byteAllignment.
		/// </summary>
		/// <param name="currentSize">The current size of the buffer.</param>
		/// <param name="byteAlignment">The number of bytes to align with.</param>
		/// <returns></returns>
		public static uint CalculateAlignment(uint currentSize, uint byteAlignment)
		{
			return (currentSize + byteAlignment - 1) / byteAlignment * byteAlignment;
		}


		/// <summary>
		/// Specifies the path and filename for the GLTF Json and binary
		/// </summary>
		/// <param name="path">File path for saving the GLTF and binary files</param>
		/// <param name="fileName">The name of the GLTF file</param>
		public void SaveGLTFandBin(string path, string fileName, List<string> preExxportedTextures)
		{
			var binFile = File.Create(Path.Combine(path, fileName + ".bin"));
			_bufferWriter = new BinaryWriter(binFile);
			var gltfFile = File.CreateText(Path.Combine(path, fileName + ".gltf"));

			try
			{
				_root.Scene = ExportScene(fileName, _rootTransforms);
				_buffer.Uri = fileName + ".bin";
				_buffer.ByteLength = (uint)_bufferWriter.BaseStream.Length;
				_root.Serialize(gltfFile);
				ExportImages(path, preExxportedTextures);
			}
			catch (System.Exception e)
			{
				Debug.LogException(e);
				UnityEditor.EditorUtility.DisplayDialog("Error", "There was an error exporting the scene. See the Console for details", "Ok");
			}
			finally
			{
				gltfFile.Dispose();
				binFile.Dispose();
				_bufferWriter.Dispose();
				foreach (var v in LODDisabledRenderers)
				{
					if (v != null)
						v.enabled = true;
				}
				LODDisabledRenderers.Clear();
			}
		}

		private void ExportImages(string outputPath, List<string> preExportedTextures)
		{
			for (int t = 0; t < _imageInfos.Count; ++t)
			{
				//var image = _imageInfos[t].texture;
				//int height = image.height;
				//int width = image.width;

				ExportTexture(_imageInfos[t].texture, outputPath, _imageInfos[t].Linear, _imageInfos[t].ShaderOverrideName, _imageInfos[t].textureMapType, preExportedTextures);
			}
		}

		private void ExportTexture(Texture2D texture, string outputPath, bool linear, string ShaderOverride, TextureMapType textureMapType, List<string> preExportedTextures)
		{
			var finalFilenamePath = ConstructImageFilenamePath(texture, textureMapType, outputPath);

			if (preExportedTextures.Contains(finalFilenamePath))
            {
				//Debug.Log("Skip export of " + finalFilenamePath);
				return;
            }

			RenderTextureReadWrite textureType = RenderTextureReadWrite.sRGB;
			if (linear)
            {
				textureType = RenderTextureReadWrite.Linear;
			}

			var destRenderTexture = RenderTexture.GetTemporary(texture.width, texture.height, 0, RenderTextureFormat.ARGB32, textureType);

			bool writtenWithCustomShader = false;
			Material blitMaterial = null;
			if (!String.IsNullOrEmpty(ShaderOverride))
			{
				var blitShader = Shader.Find(ShaderOverride);
				if (blitShader != null)
				{
					blitMaterial = new Material(blitShader);
					Graphics.Blit(texture, destRenderTexture, blitMaterial);
					writtenWithCustomShader = true;
				}
			}

			if (!writtenWithCustomShader)
			{
				Graphics.Blit(texture, destRenderTexture);
			}

			var exportTexture = new Texture2D(texture.width, texture.height);
			exportTexture.ReadPixels(new Rect(0, 0, destRenderTexture.width, destRenderTexture.height), 0, 0);
			exportTexture.Apply();

			File.WriteAllBytes(finalFilenamePath, exportTexture.EncodeToPNG());

			RenderTexture.active = null;
			destRenderTexture.Release();
			if (Application.isEditor)
			{
				GameObject.DestroyImmediate(exportTexture);
			}
			else
			{
				GameObject.Destroy(exportTexture);
			}
		}

		public static string ConstructImageFilenamePath(Texture2D texture, TextureMapType textureMapType, string outputPath)
		{
			var imagePath = UnityEditor.AssetDatabase.GetAssetPath(texture);
			string filenamePath;
			if (texture.name != Uri.EscapeUriString(texture.name).Replace('#', '_').Replace(':', '_'))
			{
				string texturenamehash = Mathf.Abs(texture.name.GetHashCode()).ToString();
				filenamePath = outputPath + "/" + Mathf.Abs(imagePath.GetHashCode()) + texturenamehash + textureMapType;
			}
			else
			{
				filenamePath = outputPath + "/" + Mathf.Abs(imagePath.GetHashCode()) + texture.name + textureMapType;
			}
			var file = new FileInfo(filenamePath);
			file.Directory.Create();
			return filenamePath + ".png";
		}

		private SceneId ExportScene(string name, Transform[] rootObjTransforms)
		{
			var scene = new GLTFScene();

			if (ExportNames)
			{
				scene.Name = name;
			}

			scene.Nodes = new List<NodeId>(rootObjTransforms.Length); //skip dynamic objects here //TODO
			Cognitive3D.DynamicObject dyn;

			foreach (var transform in rootObjTransforms)
			{
				dyn = transform.GetComponent<Cognitive3D.DynamicObject>();
				//skip dynamics
				if ((Dynamic == null && dyn != null) //export scene and skip all dynamics
					|| (Dynamic != null && dyn != Dynamic)) continue; //exporting selected dynamic and found a non-dynamic
				if (!transform.gameObject.activeInHierarchy) continue;
				if (transform.GetComponent<Cognitive3D.CustomRenderExporter>()) { continue; }
#if C3D_TMPRO
				if (Dynamic == null && transform.GetComponent<TextMeshPro>()) { continue; }
#endif
				scene.Nodes.Add(ExportNode(transform));
			}

			//all nodes now exist - safe to resolve skin joint/skeleton node references
			ResolveSkins();
			ResolveRigidSkin();

			//add hoisted rigid-part nodes at the scene root (they were exported but not nested under a bone)
			for (int i = 0; i < _rigidPartRootNodes.Count; i++)
			{
				scene.Nodes.Add(_rigidPartRootNodes[i]);
			}

			_root.Scenes.Add(scene);

			return new SceneId
			{
				Id = _root.Scenes.Count - 1,
				Root = _root
			};
		}

		List<Renderer> LODDisabledRenderers = new List<Renderer>();

		private NodeId ExportNode(Transform nodeTransform)
		{
			var node = new Node();

			if (ExportNames)
			{
				node.Name = nodeTransform.name;
			}

			LODGroup lodgroup = nodeTransform.GetComponent<LODGroup>();
			if (lodgroup != null && lodgroup.enabled)
			{
				var lods = lodgroup.GetLODs();
				var lodCount = lodgroup.lodCount;
				if (lods.Length > 0)
				{
					if (Cognitive3D.Cognitive3D_Preferences.Instance.ExportSceneLODLowest)
					{
						for (int i = 0; i < lodCount - 1; i++)
						{
							foreach (var renderer in lods[i].renderers)
							{
								if (renderer == null) { continue; }
								if (renderer.enabled)
								{
									renderer.enabled = false;
									LODDisabledRenderers.Add(renderer);
								}
							}
						}
						foreach (var renderer in lods[lodCount - 1].renderers)
						{
							if (renderer == null) { continue; }
							if (LODDisabledRenderers.Contains(renderer))
							{
								renderer.enabled = true;
								LODDisabledRenderers.Remove(renderer);
							}
						}
					}
					else
					{
						for (int i = 1; i < lodCount; i++)
						{
							foreach (var renderer in lods[i].renderers)
							{
								if (renderer == null) { continue; }
								if (renderer.enabled)
								{
									renderer.enabled = false;
									LODDisabledRenderers.Add(renderer);
								}
							}
						}
						foreach (var renderer in lods[0].renderers)
						{
							if (renderer == null) { continue; }
							if (LODDisabledRenderers.Contains(renderer))
							{
								renderer.enabled = true;
								LODDisabledRenderers.Remove(renderer);
							}
						}
					}
				}
			}

			//export camera attached to node
			Camera unityCamera = nodeTransform.GetComponent<Camera>();
			if (unityCamera != null && unityCamera.enabled)
			{
				node.Camera = ExportCamera(unityCamera);
			}

			Light unityLight = nodeTransform.GetComponent<Light>();
			if (unityLight != null && unityLight.enabled)
			{
				node.Light = ExportLight(unityLight);

				nodeTransform.rotation *= new Quaternion(0, -1, 0, 0);

				node.SetUnityTransform(nodeTransform);

				nodeTransform.rotation *= new Quaternion(0, 1, 0, 0);

				//node.SetUnityTransformForce(nodeTransform,false); //forward is flipped
			}
			else
			{
				node.SetUnityTransform(nodeTransform);
			}

			var id = new NodeId
			{
				Id = _root.Nodes.Count,
				Root = _root
			};
			_root.Nodes.Add(node);
			_exportedNodes[nodeTransform] = id; //needed for skin joint/skeleton resolution

			// children that are primitives get put in a mesh
			GameObject[] primitives, nonPrimitives;
			FilterPrimitives(nodeTransform, out primitives, out nonPrimitives);

			//rigid-rig part - this node carries mesh geometry and belongs to a bone-parented rig.
			//Bind it to its bone with a single-bone skin instead of exporting a plain (unbound) mesh.
			bool handledAsRigidPart = false;
			if (ExportRigidRigAsSkin && RigBones != null && primitives.Length > 0)
			{
				var partFilter = nodeTransform.GetComponent<MeshFilter>();
				var partRenderer = nodeTransform.GetComponent<MeshRenderer>();
				int boneIndex = (partFilter != null && partRenderer != null) ? FindNearestRigBoneIndex(nodeTransform) : -1;
				if (boneIndex >= 0 && partFilter.sharedMesh != null && partFilter.sharedMesh.vertexCount > 0)
				{
					//bake the part's vertices into the dynamic's root space (its rest pose); the single-bone skin's
					//inverse bind matrix cancels the bone's rest transform, so the part follows the bone rigidly.
					//keeping rest-pose positions in the mesh means viewers that ignore skinning still get correct bounds
					Matrix4x4 rootLocal = RigRootWorldToLocal() * nodeTransform.localToWorldMatrix;
					node.Mesh = ExportRigidPartSkinnedMesh(partFilter.sharedMesh, partRenderer.sharedMaterials, rootLocal, boneIndex);
					//the skin (via the bone) positions this mesh; neutralize the node's own transform so it isn't applied twice
					node.Translation = Vector3.zero.ToGltfVector3Convert();
					node.Rotation = Quaternion.identity.ToGltfQuaternionConvert();
					node.Scale = Vector3.one.ToGltfVector3Raw();
					_pendingRigidPartNodes.Add(node);
					handledAsRigidPart = true;
				}
			}

			if (!handledAsRigidPart && primitives.Length > 0)
			{
				node.Mesh = ExportMesh(nodeTransform.name, primitives);

				// associate unity meshes with gltf mesh id
				foreach (var prim in primitives)
				{
					var filter = prim.GetComponent<MeshFilter>();
					var renderer = prim.GetComponent<MeshRenderer>();
					_primOwner[new PrimKey { Mesh = filter.sharedMesh, Materials = renderer.sharedMaterials }] = node.Mesh;
				}
			}

			//export a SkinnedMeshRenderer on this node as a real glTF skin (deferred until all nodes exist)
			if (!handledAsRigidPart && ExportSkinnedMeshes && node.Mesh == null)
			{
				var smr = nodeTransform.GetComponent<SkinnedMeshRenderer>();
				if (smr != null && smr.enabled && smr.sharedMesh != null && smr.sharedMesh.vertexCount > 0
					&& smr.sharedMesh.boneWeights.Length > 0 && smr.bones != null && smr.bones.Length > 0)
				{
					if (SkinJointOrder != null && SkinJointOrder.Length > 0 && Dynamic != null)
					{
						//the first skinned node carries the merged geometry of every skinned mesh in the dynamic;
						//the other skinned nodes stay as plain (empty) nodes
						if (!_combinedSkinExported)
						{
							_combinedSkinExported = true;
							node.Mesh = ExportCombinedSkinnedMesh(nodeTransform.name);
							if (node.Mesh != null) { _combinedSkinNode = node; }
						}
					}
					else
					{
						node.Mesh = ExportSkinnedMesh(smr);
						_pendingSkins.Add(new KeyValuePair<Node, SkinnedMeshRenderer>(node, smr));
					}
				}
			}

			// children that are not primitives get added as child nodes
			if (nonPrimitives.Length > 0)
			{
				node.Children = new List<NodeId>(nonPrimitives.Length);
				Cognitive3D.DynamicObject dyn;
				foreach (var child in nonPrimitives)
				{
					dyn = child.GetComponent<Cognitive3D.DynamicObject>();
					//skip dynamics
					//if (child.GetComponent<Cognitive3D.DynamicObject>() != null)
					if ((Dynamic == null && dyn != null) //exporting scene and found dynamic in non-root
						|| (Dynamic != null && (dyn != null && dyn != Dynamic))) //this shouldn't ever happen. if find any dynamic as child, should skip
					{ continue; }
					if (!child.activeInHierarchy) continue;
					if (child.GetComponent<Cognitive3D.CustomRenderExporter>()) { continue; }

					//a rigid skinned part is hoisted to the scene root instead of nested under its bone,
					//so the bone's transform isn't applied on top of the skin
					bool hoist = ExportRigidRigAsSkin && IsRigidMeshPart(child.transform);
					var childId = ExportNode(child.transform);
					if (hoist) { _rigidPartRootNodes.Add(childId); }
					else { node.Children.Add(childId); }
				}
			}

			return id;
		}

		//true if this transform is a rigid rig mesh part (carries geometry and is bound to one of the rig bones)
		private bool IsRigidMeshPart(Transform t)
		{
			if (!ExportRigidRigAsSkin || RigBones == null) { return false; }
			var mf = t.GetComponent<MeshFilter>();
			var mr = t.GetComponent<MeshRenderer>();
			if (mf == null || mr == null || mf.sharedMesh == null) { return false; }
			return FindNearestRigBoneIndex(t) >= 0;
		}

		private CameraId ExportCamera(Camera unityCamera)
		{
			GLTFCamera camera = new GLTFCamera();
			//name
			camera.Name = unityCamera.name;

			//type
			bool isOrthographic = unityCamera.orthographic;
			camera.Type = isOrthographic ? CameraType.orthographic : CameraType.perspective;
			Matrix4x4 matrix = unityCamera.projectionMatrix;

			//matrix properties: compute the fields from the projection matrix
			if (isOrthographic)
			{
				CameraOrthographic ortho = new CameraOrthographic();

				ortho.XMag = 1 / matrix[0, 0];
				ortho.YMag = 1 / matrix[1, 1];

				float farClip = (matrix[2, 3] / matrix[2, 2]) - (1 / matrix[2, 2]);
				float nearClip = farClip + (2 / matrix[2, 2]);
				ortho.ZFar = farClip;
				ortho.ZNear = nearClip;

				camera.Orthographic = ortho;
			}
			else
			{
				CameraPerspective perspective = new CameraPerspective();
				float fov = 2 * Mathf.Atan(1 / matrix[1, 1]);
				float aspectRatio = matrix[1, 1] / matrix[0, 0];
				perspective.YFov = fov;
				perspective.AspectRatio = aspectRatio;

				if (matrix[2, 2] == -1)
				{
					//infinite projection matrix
					float nearClip = matrix[2, 3] * -0.5f;
					perspective.ZNear = nearClip;
				}
				else
				{
					//finite projection matrix
					float farClip = matrix[2, 3] / (matrix[2, 2] + 1);
					float nearClip = farClip * (matrix[2, 2] + 1) / (matrix[2, 2] - 1);
					perspective.ZFar = farClip;
					perspective.ZNear = nearClip;
				}
				camera.Perspective = perspective;
			}

			var id = new CameraId
			{
				Id = _root.Cameras.Count,
				Root = _root
			};

			_root.Cameras.Add(camera);

			return id;
		}

		private LightId ExportLight(Light unityLight)
		{
			GLTFLight light;

			if (unityLight.type == LightType.Spot)
			{
				light = new GLTFSpotLight() { innerConeAngle = unityLight.spotAngle / 2 * Mathf.Deg2Rad * 0.8f, outerConeAngle = unityLight.spotAngle / 2 * Mathf.Deg2Rad };
				//name
				light.Name = unityLight.name;

				light.type = unityLight.type.ToString().ToLower();
				light.color = new GLTF.Math.Color(unityLight.color.r, unityLight.color.g, unityLight.color.b, 1);
				light.range = unityLight.range;
				light.intensity = unityLight.intensity;
			}
			else if (unityLight.type == LightType.Directional)
			{
				light = new GLTFDirectionalLight();
				//name
				light.Name = unityLight.name;

				light.type = unityLight.type.ToString().ToLower();
				light.color = new GLTF.Math.Color(unityLight.color.r, unityLight.color.g, unityLight.color.b, 1);
				light.intensity = unityLight.intensity;
			}
			else if (unityLight.type == LightType.Point)
			{
				light = new GLTFPointLight();
				//name
				light.Name = unityLight.name;

				light.type = unityLight.type.ToString().ToLower();
				light.color = new GLTF.Math.Color(unityLight.color.r, unityLight.color.g, unityLight.color.b, 1);
				light.range = unityLight.range;
				light.intensity = unityLight.intensity;
			}
			else
			{
				light = new GLTFPointLight();
				light.Name = unityLight.name;
				light.intensity = 0;
				light.type = "point";
				light.color = new GLTF.Math.Color(0,0,0, 1);
			}

#if C3D_HDRP
			var lightData = unityLight.GetComponent<UnityEngine.Rendering.HighDefinition.HDAdditionalLightData>();

			// Units only used on arealights, which we don't support
			float unityUnitAmount = 0;

			if (lightData != null)
			{
				//1000 lumen ~1 unity light unit
#if UNITY_6000_0_OR_NEWER
				switch (unityLight.lightUnit)
				{
					case UnityEngine.Rendering.LightUnit.Lumen:
						unityUnitAmount = unityLight.intensity / 1000f;
						break;
					case UnityEngine.Rendering.LightUnit.Candela:
						unityUnitAmount = unityLight.intensity / 79.5f;
						break;
					case UnityEngine.Rendering.LightUnit.Lux:
						unityUnitAmount = unityLight.intensity / 79.5f;
						break;
					case UnityEngine.Rendering.LightUnit.Nits: //nits only used on arealights, which we don't support
						break;
					case UnityEngine.Rendering.LightUnit.Ev100:
						unityUnitAmount = unityLight.intensity / 9.31f;
						break;
				}
#else
				switch (lightData.lightUnit)
				{
					case UnityEngine.Rendering.HighDefinition.LightUnit.Lumen:
						unityUnitAmount = lightData.intensity / 1000f;
						break;
					case UnityEngine.Rendering.HighDefinition.LightUnit.Candela:
						unityUnitAmount = lightData.intensity / 79.5f;
						break;
					case UnityEngine.Rendering.HighDefinition.LightUnit.Lux:
						unityUnitAmount = lightData.intensity / 79.5f;
						break;
					case UnityEngine.Rendering.HighDefinition.LightUnit.Nits: //nits only used on arealights, which we don't support
						break;
					case UnityEngine.Rendering.HighDefinition.LightUnit.Ev100:
						unityUnitAmount = lightData.intensity / 9.31f;
						break;
				}
#endif
				if (unityUnitAmount > 1)
				{
					//light falloff is different. simplify to log10
					light.intensity = Mathf.Log10(unityUnitAmount)+1;
				}
				else
				{
					light.intensity = unityUnitAmount;
				}
			}

			//improvement - add support for kelvin effecting colour
#endif

			if (_root.Lights == null)
			{
				_root.Lights = new List<GLTFLight>();
			}

			var id = new LightId
			{
				Id = _root.Lights.Count,
				Root = _root
			};

			//list of lightids should be in extensions object
			_root.Lights.Add(light);

			return id;
		}

		private void FilterPrimitives(Transform transform, out GameObject[] primitives, out GameObject[] nonPrimitives)
		{
			var childCount = transform.childCount;
			var prims = new List<GameObject>(childCount + 1);
			var nonPrims = new List<GameObject>(childCount);

			var mf = transform.gameObject.GetComponent<MeshFilter>();
			var mr = transform.gameObject.GetComponent<MeshRenderer>();

			// add another primitive if the root object also has a mesh
			if (mf != null
				&& mr != null
				&& mr.enabled
				&& mf.sharedMesh != null
				&& mf.sharedMesh.vertexCount > 0
				&& (OverrideBakeables.Find(delegate (Cognitive3D.BakeableMesh bm) { return bm.meshFilter == mf; }) != null || !string.IsNullOrEmpty(UnityEditor.AssetDatabase.GetAssetPath(mf.sharedMesh)))
				&& transform.gameObject.activeInHierarchy)
			{
				prims.Add(transform.gameObject);
			}

			for (var i = 0; i < childCount; i++)
			{
				var go = transform.GetChild(i).gameObject;
				nonPrims.Add(go);
			}

			primitives = prims.ToArray();
			nonPrimitives = nonPrims.ToArray();
		}

		private bool IsPrimitive(GameObject gameObject)
		{
			var mf = gameObject.GetComponent<MeshFilter>();
			var mr = gameObject.GetComponent<MeshRenderer>();

			/*
			 * Primitives have the following properties:
			 * - have no children
			 * - have no non-default local transform properties
			 * - have MeshFilter and MeshRenderer components
			 */
			return gameObject.activeInHierarchy
				&& gameObject.transform.childCount == 0
				&& gameObject.transform.localPosition == Vector3.zero
				&& gameObject.transform.localRotation == Quaternion.identity
				&& gameObject.transform.localScale == Vector3.one
				&& mf != null
				&& mr != null
				&& (OverrideBakeables.Find(delegate (Cognitive3D.BakeableMesh bm) { return bm.meshFilter == mf; }) != null || !string.IsNullOrEmpty(UnityEditor.AssetDatabase.GetAssetPath(mf.sharedMesh)))
				&& mr.enabled;
		}

		private MeshId ExportMesh(string name, GameObject[] primitives)
		{
			// check if this set of primitives is already a mesh
			MeshId existingMeshId = null;
			var key = new PrimKey();
			foreach (var prim in primitives)
			{
				var filter = prim.GetComponent<MeshFilter>();
				var renderer = prim.GetComponent<MeshRenderer>();
				key.Mesh = filter.sharedMesh;
				key.Materials = renderer.sharedMaterials;

				MeshId tempMeshId;
				if (_primOwner.TryGetValue(key, out tempMeshId) && (existingMeshId == null || tempMeshId == existingMeshId))
				{
					existingMeshId = tempMeshId;
				}
				else
				{
					existingMeshId = null;
					break;
				}
			}

			// if so, return that mesh id
			if (existingMeshId != null)
			{
				return existingMeshId;
			}

			// if not, create new mesh and return its id
			var mesh = new GLTFMesh();

			if (ExportNames)
			{
				mesh.Name = name;
			}

			mesh.Primitives = new List<MeshPrimitive>(primitives.Length);
			foreach (var prim in primitives)
			{
				mesh.Primitives.AddRange(ExportPrimitive(prim));
			}

			var id = new MeshId
			{
				Id = _root.Meshes.Count,
				Root = _root
			};
			_root.Meshes.Add(mesh);

			return id;
		}

		// a mesh *might* decode to multiple prims if there are submeshes
		private MeshPrimitive[] ExportPrimitive(GameObject gameObject)
		{
			var filter = gameObject.GetComponent<MeshFilter>();
			var meshObj = filter.sharedMesh;

			var renderer = gameObject.GetComponent<MeshRenderer>();

			var materialsObj = renderer.sharedMaterials;

			var prims = new MeshPrimitive[meshObj.subMeshCount];

			// don't export any more accessors if this mesh is already exported
			MeshPrimitive[] primVariations;
			if (_meshToPrims.TryGetValue(meshObj, out primVariations)
				&& meshObj.subMeshCount == primVariations.Length)
			{
				for (var i = 0; i < primVariations.Length; i++)
				{
					if (materialsObj.Length > i)
					{
						prims[i] = new MeshPrimitive(primVariations[i], _root)
						{
							Material = ExportMaterial(materialsObj[i])
						};
					}
					else
					{
						prims[i] = new MeshPrimitive(primVariations[i], _root) { };
					}
				}

				return prims;
			}

			AccessorId aPosition = null, aNormal = null, aTangent = null,
				aTexcoord0 = null, aTexcoord1 = null;//, aColor0 = null;

			aPosition = ExportAccessor(SchemaExtensions.ConvertVector3CoordinateSpaceAndCopy(meshObj.vertices, SchemaExtensions.CoordinateSpaceConversionScale));

			if (meshObj.normals.Length != 0)
				aNormal = ExportAccessor(SchemaExtensions.ConvertVector3CoordinateSpaceAndCopy(meshObj.normals, SchemaExtensions.CoordinateSpaceConversionScale));

			if (meshObj.tangents.Length != 0)
				aTangent = ExportAccessor(SchemaExtensions.ConvertVector4CoordinateSpaceAndCopy(meshObj.tangents, SchemaExtensions.TangentSpaceConversionScale));

			if (meshObj.uv.Length != 0)
				aTexcoord0 = ExportAccessor(SchemaExtensions.FlipTexCoordArrayVAndCopy(meshObj.uv));

			if (meshObj.uv2.Length != 0)
				aTexcoord1 = ExportAccessor(SchemaExtensions.FlipTexCoordArrayVAndCopy(meshObj.uv2));

			//if (meshObj.colors.Length != 0)
				//aColor0 = ExportAccessor(meshObj.colors);

			MaterialId lastMaterialId = null;

			for (var submesh = 0; submesh < meshObj.subMeshCount; submesh++)
			{
				var primitive = new MeshPrimitive();

				var triangles = meshObj.GetTriangles(submesh);
				if (triangles.Length == 0) { continue; } //empty submesh
				primitive.Indices = ExportAccessor(SchemaExtensions.FlipFacesAndCopy(triangles), true);

				primitive.Attributes = new Dictionary<string, AccessorId>();
				primitive.Attributes.Add(SemanticProperties.POSITION, aPosition);

				if (aNormal != null)
					primitive.Attributes.Add(SemanticProperties.NORMAL, aNormal);
				if (aTangent != null)
					primitive.Attributes.Add(SemanticProperties.TANGENT, aTangent);
				if (aTexcoord0 != null)
					primitive.Attributes.Add(SemanticProperties.TexCoord(0), aTexcoord0);
				if (aTexcoord1 != null)
					primitive.Attributes.Add(SemanticProperties.TexCoord(1), aTexcoord1);
				//if (aColor0 != null)
					//primitive.Attributes.Add(SemanticProperties.Color(0), aColor0);

				if (submesh < materialsObj.Length)
				{
					primitive.Material = ExportMaterial(materialsObj[submesh]);
					lastMaterialId = primitive.Material;
				}
				else
				{
					primitive.Material = lastMaterialId;
				}

				prims[submesh] = primitive;
			}
			//remove any prims that have empty triangles
			List<MeshPrimitive> listPrims = new List<MeshPrimitive>(prims);
			listPrims.RemoveAll(EmptyPrimitive);
			prims = listPrims.ToArray();

			_meshToPrims[meshObj] = prims;

			return prims;
		}

		private static bool EmptyPrimitive(MeshPrimitive prim)
		{
			if (prim == null || prim.Attributes == null)
			{
				return true;
			}
			return false;
		}

		//exports a SkinnedMeshRenderer's sharedMesh (bind pose) with JOINTS_0/WEIGHTS_0 attributes.
		//The skin object itself (joints/skeleton/inverseBindMatrices) is resolved later in ResolveSkins.
		private MeshId ExportSkinnedMesh(SkinnedMeshRenderer smr)
		{
			var meshObj = smr.sharedMesh;
			var materialsObj = smr.sharedMaterials;

			var mesh = new GLTFMesh();
			if (ExportNames) { mesh.Name = smr.gameObject.name; }

			AccessorId aPosition = null, aNormal = null, aTangent = null, aTexcoord0 = null, aTexcoord1 = null;

			aPosition = ExportAccessor(SchemaExtensions.ConvertVector3CoordinateSpaceAndCopy(meshObj.vertices, SchemaExtensions.CoordinateSpaceConversionScale));

			if (meshObj.normals.Length != 0)
				aNormal = ExportAccessor(SchemaExtensions.ConvertVector3CoordinateSpaceAndCopy(meshObj.normals, SchemaExtensions.CoordinateSpaceConversionScale));

			if (meshObj.tangents.Length != 0)
				aTangent = ExportAccessor(SchemaExtensions.ConvertVector4CoordinateSpaceAndCopy(meshObj.tangents, SchemaExtensions.TangentSpaceConversionScale));

			if (meshObj.uv.Length != 0)
				aTexcoord0 = ExportAccessor(SchemaExtensions.FlipTexCoordArrayVAndCopy(meshObj.uv));

			if (meshObj.uv2.Length != 0)
				aTexcoord1 = ExportAccessor(SchemaExtensions.FlipTexCoordArrayVAndCopy(meshObj.uv2));

			//skinning attributes
			var boneWeights = meshObj.boneWeights;
			AccessorId aJoints = ExportJointsAccessor(boneWeights);
			var weightVectors = new Vector4[boneWeights.Length];
			for (int i = 0; i < boneWeights.Length; i++)
			{
				weightVectors[i] = new Vector4(boneWeights[i].weight0, boneWeights[i].weight1, boneWeights[i].weight2, boneWeights[i].weight3);
			}
			AccessorId aWeights = ExportAccessor(weightVectors);

			MaterialId lastMaterialId = null;
			var prims = new List<MeshPrimitive>(meshObj.subMeshCount);
			for (var submesh = 0; submesh < meshObj.subMeshCount; submesh++)
			{
				var triangles = meshObj.GetTriangles(submesh);
				if (triangles.Length == 0) { continue; } //empty submesh

				var primitive = new MeshPrimitive();
				primitive.Indices = ExportAccessor(SchemaExtensions.FlipFacesAndCopy(triangles), true);

				primitive.Attributes = new Dictionary<string, AccessorId>();
				primitive.Attributes.Add(SemanticProperties.POSITION, aPosition);
				if (aNormal != null) primitive.Attributes.Add(SemanticProperties.NORMAL, aNormal);
				if (aTangent != null) primitive.Attributes.Add(SemanticProperties.TANGENT, aTangent);
				if (aTexcoord0 != null) primitive.Attributes.Add(SemanticProperties.TexCoord(0), aTexcoord0);
				if (aTexcoord1 != null) primitive.Attributes.Add(SemanticProperties.TexCoord(1), aTexcoord1);
				primitive.Attributes.Add("JOINTS_0", aJoints);
				primitive.Attributes.Add("WEIGHTS_0", aWeights);

				if (submesh < materialsObj.Length)
				{
					primitive.Material = ExportMaterial(materialsObj[submesh]);
					lastMaterialId = primitive.Material;
				}
				else
				{
					primitive.Material = lastMaterialId;
				}

				prims.Add(primitive);
			}
			mesh.Primitives = prims;

			var id = new MeshId
			{
				Id = _root.Meshes.Count,
				Root = _root
			};
			_root.Meshes.Add(mesh);
			return id;
		}

		//builds a glTF skin for each exported SkinnedMeshRenderer once all node ids are known.
		//joint order matches SkinnedMeshRenderer.bones (which the boneWeights indices reference).
		private void ResolveSkins()
		{
			//change-of-basis matrix into glTF coordinate space (same convention as SchemaExtensions.ToGltfMatrix4x4Convert)
			Vector3 conv = SchemaExtensions.CoordinateSpaceConversionScale.ToUnityVector3Raw();
			Matrix4x4 convert = Matrix4x4.Scale(conv);

			ResolveCombinedSkin(convert);
			if (_pendingSkins.Count == 0) { return; }

			foreach (var pending in _pendingSkins)
			{
				var node = pending.Key;
				var smr = pending.Value;
				var bones = smr.bones;
				if (bones == null || bones.Length == 0) { continue; }

				var skin = new Skin();
				if (ExportNames) { skin.Name = smr.gameObject.name + "_skin"; }
				skin.Joints = new List<NodeId>(bones.Length);

				bool allBonesExported = true;
				for (int i = 0; i < bones.Length; i++)
				{
					NodeId boneNode;
					if (bones[i] == null || !_exportedNodes.TryGetValue(bones[i], out boneNode))
					{
						allBonesExported = false;
						break;
					}
					skin.Joints.Add(boneNode);
				}
				if (!allBonesExported)
				{
					Debug.LogWarning("GLTFSceneExporter: skinned mesh '" + smr.gameObject.name + "' references bones outside the exported hierarchy - skipping skin. Mesh exports without articulation.");
					continue;
				}

				NodeId rootBoneNode;
				if (smr.rootBone != null && _exportedNodes.TryGetValue(smr.rootBone, out rootBoneNode))
				{
					skin.Skeleton = rootBoneNode;
				}

				var bindposes = smr.sharedMesh.bindposes;
				if (bindposes != null && bindposes.Length == bones.Length)
				{
					var ibm = new Matrix4x4[bindposes.Length];
					for (int i = 0; i < bindposes.Length; i++)
					{
						ibm[i] = convert * bindposes[i] * convert;
					}
					skin.InverseBindMatrices = ExportAccessor(ibm);
				}
				else
				{
					Debug.LogWarning("GLTFSceneExporter: skinned mesh '" + smr.gameObject.name + "' bindpose count does not match bone count - exporting skin without inverse bind matrices.");
				}

				var skinId = new SkinId
				{
					Id = _root.Skins.Count,
					Root = _root
				};
				_root.Skins.Add(skin);
				node.Skin = skinId;
			}
			_pendingSkins.Clear();
		}

		//the skinned meshes that belong to this rigged dynamic (same filter as DynamicObject.GetBoneTransforms)
		private List<SkinnedMeshRenderer> GetDynamicSkinnedMeshes()
		{
			var list = new List<SkinnedMeshRenderer>();
			foreach (var s in Dynamic.GetComponentsInChildren<SkinnedMeshRenderer>())
			{
				if (s == null || !s.enabled || !s.gameObject.activeInHierarchy) { continue; }
				if (s.sharedMesh == null || s.sharedMesh.vertexCount == 0 || s.sharedMesh.boneWeights.Length == 0) { continue; }
				if (s.bones == null || s.bones.Length == 0) { continue; }
				if (s.GetComponentInParent<Cognitive3D.DynamicObject>() != Dynamic) { continue; } //a nested dynamic exports its own skin
				list.Add(s);
			}
			return list;
		}

		//merges every skinned mesh of the dynamic into one glTF mesh in the first mesh's bind space, with joint
		//indices remapped to SkinJointOrder. One inverse bind matrix per joint (taken from the first mesh that uses it).
		private MeshId ExportCombinedSkinnedMesh(string name)
		{
			var smrs = GetDynamicSkinnedMeshes();
			if (smrs.Count == 0) { return null; }

			var jointIndex = new Dictionary<Transform, int>(SkinJointOrder.Length);
			for (int i = 0; i < SkinJointOrder.Length; i++)
			{
				if (SkinJointOrder[i] != null && !jointIndex.ContainsKey(SkinJointOrder[i])) { jointIndex[SkinJointOrder[i]] = i; }
			}

			//one bind matrix per joint
			var bind = new Matrix4x4[SkinJointOrder.Length];
			var hasBind = new bool[SkinJointOrder.Length];
			foreach (var s in smrs)
			{
				var bp = s.sharedMesh.bindposes;
				for (int i = 0; i < s.bones.Length && i < bp.Length; i++)
				{
					int j;
					if (s.bones[i] != null && jointIndex.TryGetValue(s.bones[i], out j) && !hasBind[j]) { bind[j] = bp[i]; hasBind[j] = true; }
				}
			}
			for (int j = 0; j < bind.Length; j++)
			{
				//joint not used by any mesh: bind it at its current pose relative to the first mesh
				if (!hasBind[j] && SkinJointOrder[j] != null) { bind[j] = SkinJointOrder[j].worldToLocalMatrix * smrs[0].transform.localToWorldMatrix; }
			}

			bool allNormals = true, allTangents = true, anyUv = false;
			foreach (var s in smrs)
			{
				if (s.sharedMesh.normals.Length == 0) { allNormals = false; }
				if (s.sharedMesh.tangents.Length == 0) { allTangents = false; }
				if (s.sharedMesh.uv.Length != 0) { anyUv = true; }
			}

			var positions = new List<Vector3>(); var normals = new List<Vector3>(); var tangents = new List<Vector4>();
			var uvs = new List<Vector2>(); var weights = new List<BoneWeight>();
			var submeshes = new List<KeyValuePair<int[], Material>>();
			foreach (var s in smrs)
			{
				var m = s.sharedMesh; var bp = m.bindposes;
				//this mesh's bind space -> the combined (first mesh's) bind space, via any bone it shares with the skin
				Matrix4x4 toCombined = Matrix4x4.identity;
				for (int i = 0; i < s.bones.Length && i < bp.Length; i++)
				{
					int j;
					if (s.bones[i] != null && jointIndex.TryGetValue(s.bones[i], out j)) { toCombined = bind[j].inverse * bp[i]; break; }
				}

				int baseVertex = positions.Count;
				var v = m.vertices; var n = m.normals; var t = m.tangents; var uv = m.uv; var bw = m.boneWeights;
				for (int i = 0; i < v.Length; i++)
				{
					positions.Add(toCombined.MultiplyPoint3x4(v[i]));
					if (allNormals) { normals.Add(toCombined.MultiplyVector(n[i]).normalized); }
					if (allTangents)
					{
						var td = toCombined.MultiplyVector(new Vector3(t[i].x, t[i].y, t[i].z)).normalized;
						tangents.Add(new Vector4(td.x, td.y, td.z, t[i].w));
					}
					if (anyUv) { uvs.Add(i < uv.Length ? uv[i] : Vector2.zero); }
					weights.Add(RemapBoneWeight(bw[i], s.bones, jointIndex));
				}

				var mats = s.sharedMaterials;
				Material last = null;
				for (int sub = 0; sub < m.subMeshCount; sub++)
				{
					var tris = m.GetTriangles(sub);
					if (sub < mats.Length) { last = mats[sub]; }
					if (tris.Length == 0) { continue; }
					for (int k = 0; k < tris.Length; k++) { tris[k] += baseVertex; }
					submeshes.Add(new KeyValuePair<int[], Material>(tris, last));
				}
			}

			var mesh = new GLTFMesh();
			if (ExportNames) { mesh.Name = name; }
			AccessorId aPosition = ExportAccessor(SchemaExtensions.ConvertVector3CoordinateSpaceAndCopy(positions.ToArray(), SchemaExtensions.CoordinateSpaceConversionScale));
			AccessorId aNormal = allNormals ? ExportAccessor(SchemaExtensions.ConvertVector3CoordinateSpaceAndCopy(normals.ToArray(), SchemaExtensions.CoordinateSpaceConversionScale)) : null;
			AccessorId aTangent = allTangents ? ExportAccessor(SchemaExtensions.ConvertVector4CoordinateSpaceAndCopy(tangents.ToArray(), SchemaExtensions.TangentSpaceConversionScale)) : null;
			AccessorId aTexcoord0 = anyUv ? ExportAccessor(SchemaExtensions.FlipTexCoordArrayVAndCopy(uvs.ToArray())) : null;
			AccessorId aJoints = ExportJointsAccessor(weights.ToArray());
			var weightVectors = new Vector4[weights.Count];
			for (int i = 0; i < weights.Count; i++) { weightVectors[i] = new Vector4(weights[i].weight0, weights[i].weight1, weights[i].weight2, weights[i].weight3); }
			AccessorId aWeights = ExportAccessor(weightVectors);

			var prims = new List<MeshPrimitive>(submeshes.Count);
			foreach (var sm in submeshes)
			{
				var primitive = new MeshPrimitive();
				primitive.Indices = ExportAccessor(SchemaExtensions.FlipFacesAndCopy(sm.Key), true);
				primitive.Attributes = new Dictionary<string, AccessorId>();
				primitive.Attributes.Add(SemanticProperties.POSITION, aPosition);
				if (aNormal != null) primitive.Attributes.Add(SemanticProperties.NORMAL, aNormal);
				if (aTangent != null) primitive.Attributes.Add(SemanticProperties.TANGENT, aTangent);
				if (aTexcoord0 != null) primitive.Attributes.Add(SemanticProperties.TexCoord(0), aTexcoord0);
				primitive.Attributes.Add("JOINTS_0", aJoints);
				primitive.Attributes.Add("WEIGHTS_0", aWeights);
				if (sm.Value != null) { primitive.Material = ExportMaterial(sm.Value); }
				prims.Add(primitive);
			}
			mesh.Primitives = prims;
			_combinedSkinBindposes = bind;

			var id = new MeshId { Id = _root.Meshes.Count, Root = _root };
			_root.Meshes.Add(mesh);
			return id;
		}

		//bone indices of one mesh -> indices into SkinJointOrder (weights of unknown bones are dropped and renormalized)
		private static BoneWeight RemapBoneWeight(BoneWeight w, Transform[] bones, Dictionary<Transform, int> jointIndex)
		{
			int Map(int i, ref float weight)
			{
				int j;
				if (i >= 0 && i < bones.Length && bones[i] != null && jointIndex.TryGetValue(bones[i], out j)) { return j; }
				weight = 0f; return 0;
			}
			float w0 = w.weight0, w1 = w.weight1, w2 = w.weight2, w3 = w.weight3;
			var r = new BoneWeight
			{
				boneIndex0 = Map(w.boneIndex0, ref w0), boneIndex1 = Map(w.boneIndex1, ref w1),
				boneIndex2 = Map(w.boneIndex2, ref w2), boneIndex3 = Map(w.boneIndex3, ref w3)
			};
			float sum = w0 + w1 + w2 + w3;
			if (sum > 1e-6f) { w0 /= sum; w1 /= sum; w2 /= sum; w3 /= sum; }
			r.weight0 = w0; r.weight1 = w1; r.weight2 = w2; r.weight3 = w3;
			return r;
		}

		private void ResolveCombinedSkin(Matrix4x4 convert)
		{
			if (_combinedSkinNode == null || _combinedSkinBindposes == null) { return; }
			var skin = new Skin();
			if (ExportNames) { skin.Name = (Dynamic != null ? Dynamic.gameObject.name : "rig") + "_skin"; }
			skin.Joints = new List<NodeId>(SkinJointOrder.Length);
			for (int i = 0; i < SkinJointOrder.Length; i++)
			{
				NodeId boneNode;
				if (SkinJointOrder[i] == null || !_exportedNodes.TryGetValue(SkinJointOrder[i], out boneNode))
				{
					Debug.LogWarning("GLTFSceneExporter: rig joint '" + (SkinJointOrder[i] != null ? SkinJointOrder[i].name : "null") + "' is outside the exported hierarchy - exporting the merged mesh without a skin.");
					_combinedSkinNode = null;
					return;
				}
				skin.Joints.Add(boneNode);
			}
			skin.Skeleton = skin.Joints[0];
			var ibm = new Matrix4x4[_combinedSkinBindposes.Length];
			for (int i = 0; i < ibm.Length; i++) { ibm[i] = convert * _combinedSkinBindposes[i] * convert; }
			skin.InverseBindMatrices = ExportAccessor(ibm);
			var skinId = new SkinId { Id = _root.Skins.Count, Root = _root };
			_root.Skins.Add(skin);
			_combinedSkinNode.Skin = skinId;
			_combinedSkinNode = null;
		}

		//VEC4 of UNSIGNED_SHORT bone indices, one per vertex (JOINTS_0)
		private AccessorId ExportJointsAccessor(BoneWeight[] weights)
		{
			uint count = (uint)weights.Length;
			if (count == 0)
			{
				throw new Exception("Accessors can not have a count of 0.");
			}

			var accessor = new Accessor();
			accessor.ComponentType = GLTFComponentType.UnsignedShort;
			accessor.Count = count;
			accessor.Type = GLTFAccessorAttributeType.VEC4;

			uint byteOffset = (uint)_bufferWriter.BaseStream.Position;
			foreach (var w in weights)
			{
				_bufferWriter.Write((ushort)Mathf.Max(0, w.boneIndex0));
				_bufferWriter.Write((ushort)Mathf.Max(0, w.boneIndex1));
				_bufferWriter.Write((ushort)Mathf.Max(0, w.boneIndex2));
				_bufferWriter.Write((ushort)Mathf.Max(0, w.boneIndex3));
			}
			uint byteLength = (uint)_bufferWriter.BaseStream.Position - byteOffset;

			accessor.BufferView = ExportBufferView(byteOffset, byteLength);

			var id = new AccessorId
			{
				Id = _root.Accessors.Count,
				Root = _root
			};
			_root.Accessors.Add(accessor);
			return id;
		}

		//MAT4 of FLOAT, column-major (inverseBindMatrices)
		private AccessorId ExportAccessor(Matrix4x4[] arr)
		{
			uint count = (uint)arr.Length;
			if (count == 0)
			{
				throw new Exception("Accessors can not have a count of 0.");
			}

			var accessor = new Accessor();
			accessor.ComponentType = GLTFComponentType.Float;
			accessor.Count = count;
			accessor.Type = GLTFAccessorAttributeType.MAT4;

			uint byteOffset = (uint)_bufferWriter.BaseStream.Position;
			foreach (var m in arr)
			{
				for (int c = 0; c < 4; c++)
				{
					Vector4 col = m.GetColumn(c); //glTF matrices are column-major
					_bufferWriter.Write(col.x);
					_bufferWriter.Write(col.y);
					_bufferWriter.Write(col.z);
					_bufferWriter.Write(col.w);
				}
			}
			uint byteLength = (uint)_bufferWriter.BaseStream.Position - byteOffset;

			accessor.BufferView = ExportBufferView(byteOffset, byteLength);

			var id = new AccessorId
			{
				Id = _root.Accessors.Count,
				Root = _root
			};
			_root.Accessors.Add(accessor);
			return id;
		}

		//nearest ancestor transform that is one of the rig's bones; -1 if none
		private int FindNearestRigBoneIndex(Transform t)
		{
			if (_rigBoneIndex == null)
			{
				_rigBoneIndex = new Dictionary<Transform, int>();
				if (RigBones != null)
				{
					for (int i = 0; i < RigBones.Length; i++)
					{
						if (RigBones[i] != null && !_rigBoneIndex.ContainsKey(RigBones[i]))
						{
							_rigBoneIndex.Add(RigBones[i], i);
						}
					}
				}
			}

			Transform p = t.parent;
			while (p != null)
			{
				int idx;
				if (_rigBoneIndex.TryGetValue(p, out idx)) { return idx; }
				p = p.parent;
			}
			return -1;
		}

		//world-to-local of the glTF root (the dynamic), so rigid parts and bind matrices share one rest-pose space
		private Matrix4x4 RigRootWorldToLocal()
		{
			return Dynamic != null ? Dynamic.transform.worldToLocalMatrix : Matrix4x4.identity;
		}

		//exports a rigid mesh part as a single-bone skinned mesh. Vertices are baked into the dynamic's root space
		//(rest pose); the shared rigid skin's inverse-bind matrices map them into bone space for skinning.
		private MeshId ExportRigidPartSkinnedMesh(Mesh meshObj, Material[] materialsObj, Matrix4x4 rootLocal, int boneIndex)
		{
			var mesh = new GLTFMesh();
			if (ExportNames) { mesh.Name = meshObj.name; }

			var srcVerts = meshObj.vertices;
			var bakedVerts = new Vector3[srcVerts.Length];
			for (int i = 0; i < srcVerts.Length; i++) { bakedVerts[i] = rootLocal.MultiplyPoint3x4(srcVerts[i]); }
			AccessorId aPosition = ExportAccessor(SchemaExtensions.ConvertVector3CoordinateSpaceAndCopy(bakedVerts, SchemaExtensions.CoordinateSpaceConversionScale));

			AccessorId aNormal = null;
			var srcNormals = meshObj.normals;
			if (srcNormals.Length != 0)
			{
				var bakedNormals = new Vector3[srcNormals.Length];
				for (int i = 0; i < srcNormals.Length; i++) { bakedNormals[i] = rootLocal.MultiplyVector(srcNormals[i]).normalized; }
				aNormal = ExportAccessor(SchemaExtensions.ConvertVector3CoordinateSpaceAndCopy(bakedNormals, SchemaExtensions.CoordinateSpaceConversionScale));
			}

			AccessorId aTexcoord0 = null, aTexcoord1 = null;
			if (meshObj.uv.Length != 0) { aTexcoord0 = ExportAccessor(SchemaExtensions.FlipTexCoordArrayVAndCopy(meshObj.uv)); }
			if (meshObj.uv2.Length != 0) { aTexcoord1 = ExportAccessor(SchemaExtensions.FlipTexCoordArrayVAndCopy(meshObj.uv2)); }

			//single-bone skin: every vertex weighted 1.0 to boneIndex
			int vcount = bakedVerts.Length;
			AccessorId aJoints = ExportRigidJointsAccessor(vcount, boneIndex);
			var weightVectors = new Vector4[vcount];
			for (int i = 0; i < vcount; i++) { weightVectors[i] = new Vector4(1f, 0f, 0f, 0f); }
			AccessorId aWeights = ExportAccessor(weightVectors);

			MaterialId lastMaterialId = null;
			var prims = new List<MeshPrimitive>(meshObj.subMeshCount);
			for (var submesh = 0; submesh < meshObj.subMeshCount; submesh++)
			{
				var triangles = meshObj.GetTriangles(submesh);
				if (triangles.Length == 0) { continue; }

				var primitive = new MeshPrimitive();
				primitive.Indices = ExportAccessor(SchemaExtensions.FlipFacesAndCopy(triangles), true);
				primitive.Attributes = new Dictionary<string, AccessorId>();
				primitive.Attributes.Add(SemanticProperties.POSITION, aPosition);
				if (aNormal != null) primitive.Attributes.Add(SemanticProperties.NORMAL, aNormal);
				if (aTexcoord0 != null) primitive.Attributes.Add(SemanticProperties.TexCoord(0), aTexcoord0);
				if (aTexcoord1 != null) primitive.Attributes.Add(SemanticProperties.TexCoord(1), aTexcoord1);
				primitive.Attributes.Add("JOINTS_0", aJoints);
				primitive.Attributes.Add("WEIGHTS_0", aWeights);

				if (submesh < materialsObj.Length)
				{
					primitive.Material = ExportMaterial(materialsObj[submesh]);
					lastMaterialId = primitive.Material;
				}
				else
				{
					primitive.Material = lastMaterialId;
				}
				prims.Add(primitive);
			}
			mesh.Primitives = prims;

			var id = new MeshId
			{
				Id = _root.Meshes.Count,
				Root = _root
			};
			_root.Meshes.Add(mesh);
			return id;
		}

		//VEC4 UNSIGNED_SHORT, every vertex = (boneIndex, 0, 0, 0)
		private AccessorId ExportRigidJointsAccessor(int count, int boneIndex)
		{
			if (count == 0)
			{
				throw new Exception("Accessors can not have a count of 0.");
			}

			var accessor = new Accessor();
			accessor.ComponentType = GLTFComponentType.UnsignedShort;
			accessor.Count = (uint)count;
			accessor.Type = GLTFAccessorAttributeType.VEC4;

			uint byteOffset = (uint)_bufferWriter.BaseStream.Position;
			ushort b = (ushort)Mathf.Max(0, boneIndex);
			for (int i = 0; i < count; i++)
			{
				_bufferWriter.Write(b);
				_bufferWriter.Write((ushort)0);
				_bufferWriter.Write((ushort)0);
				_bufferWriter.Write((ushort)0);
			}
			uint byteLength = (uint)_bufferWriter.BaseStream.Position - byteOffset;

			accessor.BufferView = ExportBufferView(byteOffset, byteLength);

			var id = new AccessorId
			{
				Id = _root.Accessors.Count,
				Root = _root
			};
			_root.Accessors.Add(accessor);
			return id;
		}

		//builds the single shared skin for a rigid rig once all nodes exist. Joints = the rig bones,
		//inverse-bind matrices = inverse of each bone's rest transform in root space (parts are baked into root space),
		//and every rigid part references it.
		private void ResolveRigidSkin()
		{
			if (!ExportRigidRigAsSkin || _pendingRigidPartNodes.Count == 0 || RigBones == null || RigBones.Length == 0)
			{
				return;
			}

			//change-of-basis matrix into glTF coordinate space (same convention as ResolveSkins)
			Matrix4x4 convert = Matrix4x4.Scale(SchemaExtensions.CoordinateSpaceConversionScale.ToUnityVector3Raw());
			Matrix4x4 rootWorldToLocal = RigRootWorldToLocal();

			var skin = new Skin();
			if (ExportNames) { skin.Name = "RigSkin"; }
			skin.Joints = new List<NodeId>(RigBones.Length);
			var ibm = new Matrix4x4[RigBones.Length];
			for (int i = 0; i < RigBones.Length; i++)
			{
				NodeId nid;
				if (RigBones[i] == null || !_exportedNodes.TryGetValue(RigBones[i], out nid))
				{
					string boneName = RigBones[i] != null ? RigBones[i].name : "(null)";
					Debug.LogWarning("GLTFSceneExporter: rig bone '" + boneName + "' was not exported - skipping rigid skin. Parts export unbound.", RigBones[i]);
					return;
				}
				skin.Joints.Add(nid);
				ibm[i] = convert * (rootWorldToLocal * RigBones[i].localToWorldMatrix).inverse * convert;
			}

			NodeId rootId;
			if (_exportedNodes.TryGetValue(RigBones[0], out rootId)) { skin.Skeleton = rootId; }
			skin.InverseBindMatrices = ExportAccessor(ibm);

			var skinId = new SkinId
			{
				Id = _root.Skins.Count,
				Root = _root
			};
			_root.Skins.Add(skin);

			foreach (var n in _pendingRigidPartNodes) { n.Skin = skinId; }
		}

		private MaterialId ExportMaterial(Material materialObj)
		{
			//TODO if material is null, what happens?
			MaterialId id = GetMaterialId(_root, materialObj);
			if (id != null)
			{
				return id;
			}

			var material = new GLTFMaterial();

			if (materialObj == null)
			{
				if (ExportNames)
				{
					material.Name = "null";
				}
				_materials.Add(materialObj);
				material.PbrMetallicRoughness = new PbrMetallicRoughness() { MetallicFactor = 0, RoughnessFactor = 1.0f };

				id = new MaterialId
				{
					Id = _root.Materials.Count,
					Root = _root
				};
				_root.Materials.Add(material);
				return id;
			}

			if (ExportNames)
			{
				material.Name = materialObj.name;
			}

			//pass GLTFMaterial into shader property collection and fill in the properties (albedo, metalic, roughness, normal, occlusion, emission)
			ShaderPropertyCollection shaderProperties = null;
			if (MaterialExportPropertyCollection.TryGetValue(materialObj.shader.name, out shaderProperties))
			{
				shaderProperties.FillProperties(this, material, materialObj);
			}
			else //fallback
			{
				//do a search combining common texture names to try and find a match
				//this fallback ignores:
					//color
					//occlusion, metallic (no metalness), roughness (no smoothness)
					//opacity and blending (except for standard Unity property names)
					//backface culling
					//normal
					//emission

				var pbr = new PbrMetallicRoughness() { MetallicFactor = 0, RoughnessFactor = 1.0f };
				bool foundMainTexture = false;
				string fallbackMainTextureName = string.Empty;
				foreach (var tempPropertyName in materialObj.GetTexturePropertyNames())
				{
					foreach (var s in mainTextureNameStarts)
					{
						foreach (var e in mainTextureNameEnds)
						{
							string checkProperty = s + e;
							if (tempPropertyName.ToLower() == checkProperty)
							{
								var tempTexture = materialObj.GetTexture(tempPropertyName);
								if (tempTexture != null)
								{
									foundMainTexture = true;
									pbr.BaseColorTexture = ExportTextureInfo(tempTexture, TextureMapType.Main, false, string.Empty);
									ExportTextureTransform(pbr.BaseColorTexture, materialObj, tempPropertyName);
									material.PbrMetallicRoughness = pbr;
									fallbackMainTextureName = tempPropertyName;

									//check for standard alpha/masking properties
									material.DoubleSided = materialObj.HasProperty("_Cull") && materialObj.GetInt("_Cull") == (float)CullMode.Off;

									if (materialObj.HasProperty("_Cutoff"))
									{
										material.AlphaCutoff = materialObj.GetFloat("_Cutoff");
									}

									switch (materialObj.GetTag("RenderType", false, ""))
									{
										case "TransparentCutout":
											material.AlphaMode = AlphaMode.MASK;
											break;
										case "Transparent":
											material.AlphaMode = AlphaMode.BLEND;
											break;
										default:
											material.AlphaMode = AlphaMode.OPAQUE;
											break;
									}
									break;
								}
							}
							if (foundMainTexture) { break; }
						}
						if (foundMainTexture) { break; }
					}
					if (foundMainTexture) { break; }
				}

				if (foundMainTexture)
				{
					Util.logDevelopment("Exported Material " + materialObj.name + " using " + fallbackMainTextureName + " as main texture");
				}
				else
				{
					Util.logDevelopment("Exported Material " + materialObj.name + " could not find valid main texture");
				}
			}

			_materials.Add(materialObj);

			id = new MaterialId
			{
				Id = _root.Materials.Count,
				Root = _root
			};
			_root.Materials.Add(material);

			return id;
		}

		private void ExportTextureTransform(TextureInfo def, Material mat, string texName)
		{
			Vector2 offset = mat.GetTextureOffset(texName);
			Vector2 scale = mat.GetTextureScale(texName);

			if (offset == Vector2.zero && scale == Vector2.one) return;

			if (_root.ExtensionsUsed == null)
			{
				_root.ExtensionsUsed = new List<string>(
					new[] { ExtTextureTransformExtensionFactory.EXTENSION_NAME }
				);
			}
			else if (!_root.ExtensionsUsed.Contains(ExtTextureTransformExtensionFactory.EXTENSION_NAME))
			{
				_root.ExtensionsUsed.Add(ExtTextureTransformExtensionFactory.EXTENSION_NAME);
			}

			if (RequireExtensions)
			{
				if (_root.ExtensionsRequired == null)
				{
					_root.ExtensionsRequired = new List<string>(
						new[] { ExtTextureTransformExtensionFactory.EXTENSION_NAME }
					);
				}
				else if (!_root.ExtensionsRequired.Contains(ExtTextureTransformExtensionFactory.EXTENSION_NAME))
				{
					_root.ExtensionsRequired.Add(ExtTextureTransformExtensionFactory.EXTENSION_NAME);
				}
			}

			if (def.Extensions == null)
				def.Extensions = new Dictionary<string, IExtension>();

			def.Extensions[ExtTextureTransformExtensionFactory.EXTENSION_NAME] = new ExtTextureTransformExtension(
				new GLTF.Math.Vector2(offset.x, -offset.y),
				0,
				new GLTF.Math.Vector2(scale.x, scale.y),
				0 // TODO: support UV channels
			);
		}

		private NormalTextureInfo ExportNormalTextureInfo(
			Texture texture,
			TextureMapType textureMapType,
			Material material,
			string shaderOverride)
		{
			var info = new NormalTextureInfo();

			info.Index = ExportTexture(texture, textureMapType, true, shaderOverride);

			if (material.HasProperty("_BumpScale"))
			{
				info.Scale = material.GetFloat("_BumpScale");
			}

			return info;
		}

		private OcclusionTextureInfo ExportOcclusionTextureInfo(
			Texture texture,
			TextureMapType textureMapType,
			Material material)
		{
			var info = new OcclusionTextureInfo();

			info.Index = ExportTexture(texture, textureMapType, true, "");

			if (material.HasProperty("_OcclusionStrength"))
			{
				info.Strength = material.GetFloat("_OcclusionStrength");
			}

			return info;
		}

		private TextureInfo ExportTextureInfo(Texture texture, TextureMapType textureMapType, bool linear, string shaderOverrideName)
		{
			var info = new TextureInfo();

			info.Index = ExportTexture(texture, textureMapType, linear, shaderOverrideName);

			return info;
		}

		private TextureId ExportTexture(Texture textureObj, TextureMapType textureMapType, bool linear, string shaderOverrideName)
		{
			TextureId id = GetTextureId(_root, textureObj, textureMapType, shaderOverrideName);
			if (id != null)
			{
				return id;
			}

			var texture = new GLTFTexture();
			if (textureObj == null)
			{
				id = new TextureId
				{
					Id = _root.Textures.Count,
					Root = _root
				};

				var textureCache1 = new TextureImageCache
				{
					Id = id,
					texture = textureObj,
					Root = _root,
					textureMapType = textureMapType
				};

				_textures.Add(textureCache1);
				_root.Textures.Add(texture);
				return id;
			}

			var imagePath = UnityEditor.AssetDatabase.GetAssetPath(textureObj);
			if (textureObj.name != Uri.EscapeUriString(textureObj.name).Replace('#', '_'))
			{
				texture.Name = Mathf.Abs(imagePath.GetHashCode()) + Mathf.Abs(textureObj.name.GetHashCode()).ToString() + textureMapType;
			}
			else
			{
				texture.Name = Mathf.Abs(imagePath.GetHashCode()) + textureObj.name + textureMapType;
			}

			texture.Source = ExportImage(textureObj, textureMapType, linear, shaderOverrideName);
			texture.Sampler = ExportSampler(textureObj);

			id = new TextureId
			{
				Id = _root.Textures.Count,
				Root = _root
			};

			var textureCache = new TextureImageCache
			{
				Id = id,
				texture = textureObj,
				Root = _root,
				textureMapType = textureMapType
			};

			_textures.Add(textureCache);
			_root.Textures.Add(texture);

			return id;
		}

		private ImageId ExportImage(Texture texture, TextureMapType textureMapType, bool linear, string shaderOverrideName)
		{
			ImageId id = GetImageId(_root, texture, textureMapType);
			if (id != null)
			{
				return id;
			}

			var image = new GLTFImage();

			if (ExportNames)
			{
				image.Name = texture.name;
			}

			if (texture.GetType() == typeof(RenderTexture))
			{
				Texture2D tempTexture = new Texture2D(texture.width, texture.height);
				tempTexture.name = texture.name;

				RenderTexture.active = texture as RenderTexture;
				tempTexture.ReadPixels(new Rect(0, 0, texture.width, texture.height), 0, 0);
				tempTexture.Apply();
				texture = tempTexture;
			}
			if (texture.GetType() == typeof(CustomRenderTexture))
			{
				Texture2D tempTexture = new Texture2D(texture.width, texture.height);
				tempTexture.name = texture.name;

				RenderTexture.active = texture as CustomRenderTexture;
				tempTexture.ReadPixels(new Rect(0, 0, texture.width, texture.height), 0, 0);
				tempTexture.Apply();
				texture = tempTexture;
			}

			_imageInfos.Add(new ImageInfo
			{
				texture = texture as Texture2D,
				textureMapType = textureMapType,
				Linear = linear,
				ShaderOverrideName = shaderOverrideName
			}); ;

			var imagePath = UnityEditor.AssetDatabase.GetAssetPath(texture);

			string texturenamehash = "";

			if (texture.name != Uri.EscapeUriString(texture.name).Replace('#', '_'))
			{
				texturenamehash = Mathf.Abs(imagePath.GetHashCode()) + Mathf.Abs(texture.name.GetHashCode()).ToString();
				image.Name = texturenamehash + textureMapType + ".png";
			}
			else
			{
				texturenamehash = Mathf.Abs(imagePath.GetHashCode()) + texture.name;
			}



			if (string.IsNullOrEmpty(imagePath))
			{
				image.Uri = texturenamehash + textureMapType + ".png";
			}
			else
			{
				var filenamePath = texturenamehash + textureMapType + ".png";
				image.Uri = filenamePath;
			}

			id = new ImageId
			{
				Id = _root.Images.Count,
				Root = _root
			};

			_root.Images.Add(image);

			return id;
		}

		private SamplerId ExportSampler(Texture texture)
		{
			var samplerId = GetSamplerId(_root, texture);
			if (samplerId != null)
				return samplerId;

			var sampler = new Sampler();

			if (texture.wrapMode == TextureWrapMode.Clamp)
			{
				sampler.WrapS = WrapMode.ClampToEdge;
				sampler.WrapT = WrapMode.ClampToEdge;
			}
			else
			{
				sampler.WrapS = WrapMode.Repeat;
				sampler.WrapT = WrapMode.Repeat;
			}

			if (texture.filterMode == FilterMode.Point)
			{
				sampler.MinFilter = MinFilterMode.NearestMipmapNearest;
				sampler.MagFilter = MagFilterMode.Nearest;
			}
			else if (texture.filterMode == FilterMode.Bilinear)
			{
				sampler.MinFilter = MinFilterMode.NearestMipmapLinear;
				sampler.MagFilter = MagFilterMode.Linear;
			}
			else
			{
				sampler.MinFilter = MinFilterMode.LinearMipmapLinear;
				sampler.MagFilter = MagFilterMode.Linear;
			}

			samplerId = new SamplerId
			{
				Id = _root.Samplers.Count,
				Root = _root
			};

			_root.Samplers.Add(sampler);

			return samplerId;
		}

		private AccessorId ExportAccessor(int[] arr, bool isIndices = false)
		{
			uint count = (uint)arr.Length;

			if (count == 0)
			{
				throw new Exception("Accessors can not have a count of 0.");
			}

			var accessor = new Accessor();
			accessor.Count = count;
			accessor.Type = GLTFAccessorAttributeType.SCALAR;

			int min = arr[0];
			int max = arr[0];

			for (var i = 1; i < count; i++)
			{
				var cur = arr[i];

				if (cur < min)
				{
					min = cur;
				}
				if (cur > max)
				{
					max = cur;
				}
			}

			uint byteOffset = (uint)_bufferWriter.BaseStream.Position;

			if (max <= byte.MaxValue && min >= byte.MinValue)
			{
				accessor.ComponentType = GLTFComponentType.UnsignedByte;

				foreach (var v in arr)
				{
					_bufferWriter.Write((byte)v);
				}
			}
			else if (max <= sbyte.MaxValue && min >= sbyte.MinValue && !isIndices)
			{
				accessor.ComponentType = GLTFComponentType.Byte;

				foreach (var v in arr)
				{
					_bufferWriter.Write((sbyte)v);
				}
			}
			else if (max <= short.MaxValue && min >= short.MinValue && !isIndices)
			{
				accessor.ComponentType = GLTFComponentType.Short;

				foreach (var v in arr)
				{
					_bufferWriter.Write((short)v);
				}
			}
			else if (max <= ushort.MaxValue && min >= ushort.MinValue)
			{
				accessor.ComponentType = GLTFComponentType.UnsignedShort;

				foreach (var v in arr)
				{
					_bufferWriter.Write((ushort)v);
				}
			}
			else if (min >= uint.MinValue)
			{
				accessor.ComponentType = GLTFComponentType.UnsignedInt;

				foreach (var v in arr)
				{
					_bufferWriter.Write((uint)v);
				}
			}
			else
			{
				accessor.ComponentType = GLTFComponentType.Float;

				foreach (var v in arr)
				{
					_bufferWriter.Write((float)v);
				}
			}

			accessor.Min = new List<double> { min };
			accessor.Max = new List<double> { max };

			uint byteLength = (uint)_bufferWriter.BaseStream.Position - byteOffset;

			accessor.BufferView = ExportBufferView(byteOffset, byteLength);

			var id = new AccessorId
			{
				Id = _root.Accessors.Count,
				Root = _root
			};
			_root.Accessors.Add(accessor);

			return id;
		}

		private AccessorId ExportAccessor(Vector2[] arr)
		{
			uint count = (uint)arr.Length;

			if (count == 0)
			{
				throw new Exception("Accessors can not have a count of 0.");
			}

			var accessor = new Accessor();
			accessor.ComponentType = GLTFComponentType.Float;
			accessor.Count = count;
			accessor.Type = GLTFAccessorAttributeType.VEC2;

			float minX = arr[0].x;
			float minY = arr[0].y;
			float maxX = arr[0].x;
			float maxY = arr[0].y;

			for (var i = 1; i < count; i++)
			{
				var cur = arr[i];

				if (cur.x < minX)
				{
					minX = cur.x;
				}
				if (cur.y < minY)
				{
					minY = cur.y;
				}
				if (cur.x > maxX)
				{
					maxX = cur.x;
				}
				if (cur.y > maxY)
				{
					maxY = cur.y;
				}
			}

			accessor.Min = new List<double> { minX, minY };
			accessor.Max = new List<double> { maxX, maxY };

			uint byteOffset = (uint)_bufferWriter.BaseStream.Position;

			foreach (var vec in arr)
			{
				_bufferWriter.Write(vec.x);
				_bufferWriter.Write(vec.y);
			}

			uint byteLength = (uint)_bufferWriter.BaseStream.Position - byteOffset;

			accessor.BufferView = ExportBufferView(byteOffset, byteLength);

			var id = new AccessorId
			{
				Id = _root.Accessors.Count,
				Root = _root
			};
			_root.Accessors.Add(accessor);

			return id;
		}

		private AccessorId ExportAccessor(Vector3[] arr)
		{
			uint count = (uint)arr.Length;

			if (count == 0)
			{
				throw new Exception("Accessors can not have a count of 0.");
			}

			var accessor = new Accessor();
			accessor.ComponentType = GLTFComponentType.Float;
			accessor.Count = count;
			accessor.Type = GLTFAccessorAttributeType.VEC3;

			float minX = arr[0].x;
			float minY = arr[0].y;
			float minZ = arr[0].z;
			float maxX = arr[0].x;
			float maxY = arr[0].y;
			float maxZ = arr[0].z;

			for (var i = 1; i < count; i++)
			{
				var cur = arr[i];

				if (cur.x < minX)
				{
					minX = cur.x;
				}
				if (cur.y < minY)
				{
					minY = cur.y;
				}
				if (cur.z < minZ)
				{
					minZ = cur.z;
				}
				if (cur.x > maxX)
				{
					maxX = cur.x;
				}
				if (cur.y > maxY)
				{
					maxY = cur.y;
				}
				if (cur.z > maxZ)
				{
					maxZ = cur.z;
				}
			}

			accessor.Min = new List<double> { minX, minY, minZ };
			accessor.Max = new List<double> { maxX, maxY, maxZ };

			uint byteOffset = (uint)_bufferWriter.BaseStream.Position;

			foreach (var vec in arr)
			{
				_bufferWriter.Write(vec.x);
				_bufferWriter.Write(vec.y);
				_bufferWriter.Write(vec.z);
			}

			uint byteLength = (uint)_bufferWriter.BaseStream.Position - byteOffset;

			accessor.BufferView = ExportBufferView(byteOffset, byteLength);

			var id = new AccessorId
			{
				Id = _root.Accessors.Count,
				Root = _root
			};
			_root.Accessors.Add(accessor);

			return id;
		}

		private AccessorId ExportAccessor(Vector4[] arr)
		{
			uint count = (uint)arr.Length;

			if (count == 0)
			{
				throw new Exception("Accessors can not have a count of 0.");
			}

			var accessor = new Accessor();
			accessor.ComponentType = GLTFComponentType.Float;
			accessor.Count = count;
			accessor.Type = GLTFAccessorAttributeType.VEC4;

			float minX = arr[0].x;
			float minY = arr[0].y;
			float minZ = arr[0].z;
			float minW = arr[0].w;
			float maxX = arr[0].x;
			float maxY = arr[0].y;
			float maxZ = arr[0].z;
			float maxW = arr[0].w;

			for (var i = 1; i < count; i++)
			{
				var cur = arr[i];

				if (cur.x < minX)
				{
					minX = cur.x;
				}
				if (cur.y < minY)
				{
					minY = cur.y;
				}
				if (cur.z < minZ)
				{
					minZ = cur.z;
				}
				if (cur.w < minW)
				{
					minW = cur.w;
				}
				if (cur.x > maxX)
				{
					maxX = cur.x;
				}
				if (cur.y > maxY)
				{
					maxY = cur.y;
				}
				if (cur.z > maxZ)
				{
					maxZ = cur.z;
				}
				if (cur.w > maxW)
				{
					maxW = cur.w;
				}
			}

			accessor.Min = new List<double> { minX, minY, minZ, minW };
			accessor.Max = new List<double> { maxX, maxY, maxZ, maxW };

			uint byteOffset = (uint)_bufferWriter.BaseStream.Position;

			foreach (var vec in arr)
			{
				_bufferWriter.Write(vec.x);
				_bufferWriter.Write(vec.y);
				_bufferWriter.Write(vec.z);
				_bufferWriter.Write(vec.w);
			}

			uint byteLength = (uint)_bufferWriter.BaseStream.Position - byteOffset;

			accessor.BufferView = ExportBufferView(byteOffset, byteLength);

			var id = new AccessorId
			{
				Id = _root.Accessors.Count,
				Root = _root
			};
			_root.Accessors.Add(accessor);

			return id;
		}

		private AccessorId ExportAccessor(Color[] arr)
		{
			uint count = (uint)arr.Length;

			if (count == 0)
			{
				throw new Exception("Accessors can not have a count of 0.");
			}

			var accessor = new Accessor();
			accessor.ComponentType = GLTFComponentType.Float;
			accessor.Count = count;
			accessor.Type = GLTFAccessorAttributeType.VEC4;

			float minR = arr[0].r;
			float minG = arr[0].g;
			float minB = arr[0].b;
			float minA = arr[0].a;
			float maxR = arr[0].r;
			float maxG = arr[0].g;
			float maxB = arr[0].b;
			float maxA = arr[0].a;

			for (var i = 1; i < count; i++)
			{
				var cur = arr[i];

				if (cur.r < minR)
				{
					minR = cur.r;
				}
				if (cur.g < minG)
				{
					minG = cur.g;
				}
				if (cur.b < minB)
				{
					minB = cur.b;
				}
				if (cur.a < minA)
				{
					minA = cur.a;
				}
				if (cur.r > maxR)
				{
					maxR = cur.r;
				}
				if (cur.g > maxG)
				{
					maxG = cur.g;
				}
				if (cur.b > maxB)
				{
					maxB = cur.b;
				}
				if (cur.a > maxA)
				{
					maxA = cur.a;
				}
			}

			accessor.Min = new List<double> { minR, minG, minB, minA };
			accessor.Max = new List<double> { maxR, maxG, maxB, maxA };

			uint byteOffset = (uint)_bufferWriter.BaseStream.Position;

			foreach (var color in arr)
			{
				_bufferWriter.Write(color.r);
				_bufferWriter.Write(color.g);
				_bufferWriter.Write(color.b);
				_bufferWriter.Write(color.a);
			}

			uint byteLength = (uint)_bufferWriter.BaseStream.Position - byteOffset;

			accessor.BufferView = ExportBufferView(byteOffset, byteLength);

			var id = new AccessorId
			{
				Id = _root.Accessors.Count,
				Root = _root
			};
			_root.Accessors.Add(accessor);

			return id;
		}

		private BufferViewId ExportBufferView(uint byteOffset, uint byteLength)
		{
			var bufferView = new BufferView
			{
				Buffer = _bufferId,
				ByteOffset = byteOffset,
				ByteLength = byteLength
			};

			var id = new BufferViewId
			{
				Id = _root.BufferViews.Count,
				Root = _root
			};

			_root.BufferViews.Add(bufferView);

			return id;
		}

		public MaterialId GetMaterialId(GLTFRoot root, Material materialObj)
		{
			for (var i = 0; i < _materials.Count; i++)
			{
				if (_materials[i] == materialObj)
				{
					return new MaterialId
					{
						Id = i,
						Root = root
					};
				}
			}

			return null;
		}

		public TextureId GetTextureId(GLTFRoot root, Texture textureObj, TextureMapType textureMapType, string shaderOverrideName)
		{
			for (var i = 0; i < _textures.Count; i++)
			{
				if (_textures[i].texture == textureObj && _textures[i].textureMapType == textureMapType)
				{
					return new TextureId
					{
						Id = i,
						Root = root
					};
				}
			}

			return null;
		}

		public ImageId GetImageId(GLTFRoot root, Texture imageObj, TextureMapType textureMapType)
		{
			for (var i = 0; i < _imageInfos.Count; i++)
			{
				if (_imageInfos[i].texture == imageObj && _imageInfos[i].textureMapType == textureMapType)
				{
					return new ImageId
					{
						Id = i,
						Root = root
					};
				}
			}

			return null;
		}

		public SamplerId GetSamplerId(GLTFRoot root, Texture textureObj)
		{
			for (var i = 0; i < root.Samplers.Count; i++)
			{
				bool filterIsNearest = root.Samplers[i].MinFilter == MinFilterMode.Nearest
					|| root.Samplers[i].MinFilter == MinFilterMode.NearestMipmapNearest
					|| root.Samplers[i].MinFilter == MinFilterMode.LinearMipmapNearest;

				bool filterIsLinear = root.Samplers[i].MinFilter == MinFilterMode.Linear
					|| root.Samplers[i].MinFilter == MinFilterMode.NearestMipmapLinear;

				bool filterMatched = textureObj.filterMode == FilterMode.Point && filterIsNearest
					|| textureObj.filterMode == FilterMode.Bilinear && filterIsLinear
					|| textureObj.filterMode == FilterMode.Trilinear && root.Samplers[i].MinFilter == MinFilterMode.LinearMipmapLinear;

				bool wrapMatched = textureObj.wrapMode == TextureWrapMode.Clamp && root.Samplers[i].WrapS == WrapMode.ClampToEdge
					|| textureObj.wrapMode == TextureWrapMode.Repeat && root.Samplers[i].WrapS != WrapMode.ClampToEdge;

				if (filterMatched && wrapMatched)
				{
					return new SamplerId
					{
						Id = i,
						Root = root
					};
				}
			}

			return null;
		}

	}
}
