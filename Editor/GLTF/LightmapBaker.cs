using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Cognitive3D.UnityGLTF
{
	/// <summary>
	/// Bakes Unity's baked lighting into textures the scene exporter can use as a base color.
	/// For every lightmap in the open scenes, each lightmapped renderer is drawn into lightmap UV space
	/// with albedo * decoded lightmap (+ emission). The result is a lit texture with the same layout as the lightmap,
	/// so exported meshes only need their lightmap UVs to show the lighting seen in the Editor.
	/// </summary>
	internal class LightmapBaker
	{
		const string BakeShaderName = "Hidden/Cognitive3D/LightmapBake";
		const int BakePass = 0;
		const int DilatePass = 1;
		//baked textures are rendered at twice the lightmap size, so albedo detail survives and the export's texture resize still leaves them at lightmap size
		const int AtlasScale = 2;
		const int MaxAtlasSize = 4096;
		const int DilationPasses = 16;
		//must match the array size in the bake shader
		const int MaxDirectionalLights = 4;

		readonly Dictionary<MeshRenderer, int> lightmappedRenderers = new Dictionary<MeshRenderer, int>();
		readonly Dictionary<int, Texture2D> atlases = new Dictionary<int, Texture2D>();
		readonly List<Object> temporaryObjects = new List<Object>();
		Shader bakeShader;

		/// <summary>
		/// renders a lit texture for each lightmap used by the candidate renderers. returns false if nothing could be baked
		/// </summary>
		public bool Bake(IEnumerable<MeshRenderer> candidates)
		{
			var lightmaps = LightmapSettings.lightmaps;
			if (lightmaps == null || lightmaps.Length == 0) { return false; }

			bakeShader = Shader.Find(BakeShaderName);
			if (bakeShader == null || !bakeShader.isSupported)
			{
				Debug.LogWarning("Cognitive3D could not find shader " + BakeShaderName + ". Scene will be exported without baked lighting");
				return false;
			}

			var renderersByLightmap = new Dictionary<int, List<MeshRenderer>>();
			foreach (var renderer in candidates)
			{
				if (!CanBake(renderer, lightmaps)) { continue; }
				int index = renderer.lightmapIndex;
				List<MeshRenderer> list;
				if (!renderersByLightmap.TryGetValue(index, out list))
				{
					list = new List<MeshRenderer>();
					renderersByLightmap.Add(index, list);
				}
				list.Add(renderer);
			}

			var bakeMaterial = new Material(bakeShader) { hideFlags = HideFlags.HideAndDontSave };
			temporaryObjects.Add(bakeMaterial);

			foreach (var pair in renderersByLightmap)
			{
				var atlas = BakeAtlas(pair.Key, lightmaps[pair.Key], pair.Value, bakeMaterial);
				atlases.Add(pair.Key, atlas);
				temporaryObjects.Add(atlas);
				foreach (var renderer in pair.Value)
				{
					lightmappedRenderers[renderer] = pair.Key;
				}
			}

			return atlases.Count > 0;
		}

		public bool TryGetLightmapIndex(MeshRenderer renderer, out int lightmapIndex)
		{
			lightmapIndex = -1;
			return renderer != null && lightmappedRenderers.TryGetValue(renderer, out lightmapIndex);
		}

		public Texture2D GetAtlas(int lightmapIndex)
		{
			Texture2D atlas;
			atlases.TryGetValue(lightmapIndex, out atlas);
			return atlas;
		}

		/// <summary>
		/// an object only used to identify a generated GLTF material. destroyed with the baker
		/// </summary>
		public Material CreatePlaceholderMaterial(string name)
		{
			var material = new Material(bakeShader) { name = name, hideFlags = HideFlags.HideAndDontSave };
			temporaryObjects.Add(material);
			return material;
		}

		/// <summary>
		/// lightmap UVs for this renderer with its lightmap scale and offset applied, matching the baked texture layout
		/// </summary>
		public static Vector2[] GetLightmapUVs(Mesh mesh, Vector4 lightmapScaleOffset)
		{
			var uvs = mesh.uv2;
			if (uvs.Length == 0) { uvs = mesh.uv; }

			var result = new Vector2[uvs.Length];
			for (int i = 0; i < uvs.Length; i++)
			{
				result[i] = new Vector2(uvs[i].x * lightmapScaleOffset.x + lightmapScaleOffset.z, uvs[i].y * lightmapScaleOffset.y + lightmapScaleOffset.w);
			}
			return result;
		}

		public void Dispose()
		{
			foreach (var o in temporaryObjects)
			{
				if (o != null) { Object.DestroyImmediate(o); }
			}
			temporaryObjects.Clear();
			atlases.Clear();
			lightmappedRenderers.Clear();
		}

		static bool CanBake(MeshRenderer renderer, LightmapData[] lightmaps)
		{
			if (renderer == null || !renderer.enabled || !renderer.gameObject.activeInHierarchy) { return false; }

			int index = renderer.lightmapIndex;
			if (index < 0 || index >= lightmaps.Length || lightmaps[index].lightmapColor == null) { return false; }

			var filter = renderer.GetComponent<MeshFilter>();
			if (filter == null || filter.sharedMesh == null) { return false; }
			var mesh = filter.sharedMesh;
			if (!mesh.HasVertexAttribute(VertexAttribute.TexCoord1) && !mesh.HasVertexAttribute(VertexAttribute.TexCoord0)) { return false; }

			//transparent and cutout surfaces keep their regular materials, since a lit texture can't carry their alpha
			var materials = renderer.sharedMaterials;
			if (materials.Length == 0) { return false; }
			foreach (var material in materials)
			{
				if (material == null || !IsOpaque(material)) { return false; }
			}
			return true;
		}

		static bool IsOpaque(Material material)
		{
			string renderType = material.GetTag("RenderType", false, "");
			if (renderType == "Transparent" || renderType == "TransparentCutout") { return false; }
			if (material.HasProperty("_Surface") && material.GetFloat("_Surface") > 0.5f) { return false; }
			if (material.HasProperty("_AlphaClip") && material.GetFloat("_AlphaClip") > 0.5f) { return false; }
			if (material.renderQueue >= (int)RenderQueue.AlphaTest) { return false; }
			return true;
		}

		Texture2D BakeAtlas(int lightmapIndex, LightmapData lightmapData, List<MeshRenderer> renderers, Material bakeMaterial)
		{
			var lightmap = lightmapData.lightmapColor;
			var direction = lightmapData.lightmapDir;

			float scale = Mathf.Min(AtlasScale, (float)MaxAtlasSize / Mathf.Max(lightmap.width, lightmap.height));
			int width = Mathf.Max(1, Mathf.RoundToInt(lightmap.width * scale));
			int height = Mathf.Max(1, Mathf.RoundToInt(lightmap.height * scale));

			var descriptor = new RenderTextureDescriptor(width, height, RenderTextureFormat.ARGB32, 0)
			{
				sRGB = true,
				msaaSamples = 1
			};
			var target = RenderTexture.GetTemporary(descriptor);
			var swap = RenderTexture.GetTemporary(descriptor);
			target.filterMode = FilterMode.Point;
			swap.filterMode = FilterMode.Point;

			//render targets on D3D/Metal/Vulkan are stored top-down; flip so the result lines up with the lightmap's UVs
			float flipY = SystemInfo.graphicsUVStartsAtTop ? -1 : 1;

			var shadowMask = lightmapData.shadowMask;
			Vector4[] lightDirections, lightColors, lightShadowMaskChannels;
			GetRealtimeDirectionalLights(shadowMask != null, out lightDirections, out lightColors, out lightShadowMaskChannels);

			var commandBuffer = new CommandBuffer { name = "Cognitive3D Lightmap Bake" };
			commandBuffer.SetRenderTarget(target);
			commandBuffer.ClearRenderTarget(false, true, Color.clear);

			foreach (var renderer in renderers)
			{
				var mesh = renderer.GetComponent<MeshFilter>().sharedMesh;
				var materials = renderer.sharedMaterials;
				bool hasUV2 = mesh.HasVertexAttribute(VertexAttribute.TexCoord1);

				for (int submesh = 0; submesh < mesh.subMeshCount; submesh++)
				{
					var material = materials[Mathf.Min(submesh, materials.Length - 1)];
					var block = new MaterialPropertyBlock();
					SetSurfaceProperties(block, material);
					block.SetTexture("_LightmapTex", lightmap);
					block.SetTexture("_LightmapDirTex", direction != null ? direction : Texture2D.grayTexture);
					block.SetFloat("_UseDirectional", direction != null ? 1 : 0);
					block.SetTexture("_ShadowMaskTex", shadowMask != null ? shadowMask : Texture2D.whiteTexture);
					block.SetVectorArray("_DirectionalLightDirections", lightDirections);
					block.SetVectorArray("_DirectionalLightColors", lightColors);
					block.SetVectorArray("_DirectionalLightShadowMaskChannels", lightShadowMaskChannels);
					block.SetVector("_LightmapScaleOffset", renderer.lightmapScaleOffset);
					block.SetFloat("_LightmapUVChannel", hasUV2 ? 1 : 0);
					block.SetFloat("_FlipY", flipY);
					commandBuffer.DrawMesh(mesh, renderer.localToWorldMatrix, bakeMaterial, submesh, BakePass, block);
				}
			}

			Graphics.ExecuteCommandBuffer(commandBuffer);
			commandBuffer.Release();

			for (int i = 0; i < DilationPasses; i++)
			{
				Graphics.Blit(target, swap, bakeMaterial, DilatePass);
				var temp = target;
				target = swap;
				swap = temp;
			}

			var atlas = new Texture2D(width, height, TextureFormat.RGB24, false, false)
			{
				name = "C3D_BakedLighting_" + lightmapIndex,
				wrapMode = TextureWrapMode.Clamp,
				filterMode = FilterMode.Bilinear,
				hideFlags = HideFlags.HideAndDontSave
			};

			var previous = RenderTexture.active;
			RenderTexture.active = target;
			atlas.ReadPixels(new Rect(0, 0, width, height), 0, 0);
			atlas.Apply();
			RenderTexture.active = previous;

			RenderTexture.ReleaseTemporary(target);
			RenderTexture.ReleaseTemporary(swap);

			return atlas;
		}

		/// <summary>
		/// directional lights whose direct light is drawn in realtime on lightmapped surfaces, so it isn't in the lightmap:
		/// realtime lights, and mixed lights in Baked Indirect or Shadowmask mode. shadows come from the shadow mask when there is one
		/// </summary>
		static void GetRealtimeDirectionalLights(bool hasShadowMask, out Vector4[] directions, out Vector4[] colors, out Vector4[] shadowMaskChannels)
		{
			directions = new Vector4[MaxDirectionalLights];
			colors = new Vector4[MaxDirectionalLights];
			shadowMaskChannels = new Vector4[MaxDirectionalLights];

			int count = 0;
			foreach (var light in Util.FindObjects<Light>())
			{
				if (count >= MaxDirectionalLights) { break; }
				if (light == null || !light.enabled || !light.gameObject.activeInHierarchy) { continue; }
				if (light.type != LightType.Directional) { continue; }

				var baking = light.bakingOutput;
				if (baking.isBaked && baking.lightmapBakeType == LightmapBakeType.Baked) { continue; }
				if (baking.isBaked && baking.lightmapBakeType == LightmapBakeType.Mixed && baking.mixedLightingMode == MixedLightingMode.Subtractive) { continue; }

				Color color = light.color;
				if (GraphicsSettings.lightsUseColorTemperature && light.useColorTemperature)
				{
					color *= Mathf.CorrelatedColorTemperatureToRGB(light.colorTemperature);
				}
				if (QualitySettings.activeColorSpace == ColorSpace.Linear)
				{
					color = GraphicsSettings.lightsUseLinearIntensity ? color.linear * light.intensity : (color * light.intensity).linear;
				}
				else
				{
					color *= light.intensity;
				}

				Vector3 towardsLight = -light.transform.forward;
				directions[count] = new Vector4(towardsLight.x, towardsLight.y, towardsLight.z, 0);
				colors[count] = new Vector4(color.r, color.g, color.b, 0);

				int channel = baking.occlusionMaskChannel;
				if (hasShadowMask && baking.isBaked && baking.lightmapBakeType == LightmapBakeType.Mixed && baking.mixedLightingMode == MixedLightingMode.Shadowmask && channel >= 0 && channel < 4)
				{
					var mask = Vector4.zero;
					mask[channel] = 1;
					shadowMaskChannels[count] = mask;
				}
				count++;
			}
		}

		static void SetSurfaceProperties(MaterialPropertyBlock block, Material material)
		{
			Texture albedoMap;
			string albedoMapName;
			Color albedoColor;
			GLTFSceneExporter.GetAlbedo(material, out albedoMap, out albedoMapName, out albedoColor);

			block.SetTexture("_MainTex", albedoMap != null ? albedoMap : Texture2D.whiteTexture);
			if (albedoMap != null && !string.IsNullOrEmpty(albedoMapName))
			{
				var tiling = material.GetTextureScale(albedoMapName);
				var offset = material.GetTextureOffset(albedoMapName);
				block.SetVector("_MainTex_ST", new Vector4(tiling.x, tiling.y, offset.x, offset.y));
			}
			else
			{
				block.SetVector("_MainTex_ST", new Vector4(1, 1, 0, 0));
			}
			//SetColor converts to linear in linear colour space projects, matching what the material's own shader receives
			block.SetColor("_Color", albedoColor);

			bool hasEmission = material.HasProperty("_EmissionColor") && material.IsKeywordEnabled("_EMISSION");
			if (hasEmission)
			{
				var emissionMap = material.HasProperty("_EmissionMap") ? material.GetTexture("_EmissionMap") : null;
				block.SetTexture("_EmissionMap", emissionMap != null ? emissionMap : Texture2D.whiteTexture);
				if (emissionMap != null)
				{
					var tiling = material.GetTextureScale("_EmissionMap");
					var offset = material.GetTextureOffset("_EmissionMap");
					block.SetVector("_EmissionMap_ST", new Vector4(tiling.x, tiling.y, offset.x, offset.y));
				}
				else
				{
					block.SetVector("_EmissionMap_ST", new Vector4(1, 1, 0, 0));
				}
				block.SetColor("_EmissionColor", material.GetColor("_EmissionColor"));
			}
			else
			{
				block.SetTexture("_EmissionMap", Texture2D.whiteTexture);
				block.SetVector("_EmissionMap_ST", new Vector4(1, 1, 0, 0));
				block.SetColor("_EmissionColor", Color.black);
			}
		}
	}
}
