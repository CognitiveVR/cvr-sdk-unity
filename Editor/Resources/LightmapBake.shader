Shader "Hidden/Cognitive3D/LightmapBake"
{
	// Used by the scene exporter to bake Unity's baked lighting into a texture.
	// Pass 0 draws a mesh into lightmap UV space and outputs albedo * (decoded lightmap + realtime directional light) + emission,
	// so the result has the same layout as the lightmap it was baked from.
	// Pass 1 dilates covered texels into empty ones so bilinear sampling doesn't bleed black at chart edges.
	Properties
	{
		_MainTex ("Albedo", 2D) = "white" {}
		_Color ("Color", Color) = (1,1,1,1)
		_EmissionMap ("Emission", 2D) = "white" {}
		_EmissionColor ("Emission Color", Color) = (0,0,0,0)
		_LightmapTex ("Lightmap", 2D) = "black" {}
		_LightmapDirTex ("Lightmap Direction", 2D) = "gray" {}
		_ShadowMaskTex ("Shadow Mask", 2D) = "white" {}
		_LightmapScaleOffset ("Lightmap Scale Offset", Vector) = (1,1,0,0)
		_UseDirectional ("Use Directional Lightmap", Float) = 0
		_LightmapUVChannel ("Lightmap UV Channel", Float) = 1
		_FlipY ("Flip Y", Float) = 1
	}
	SubShader
	{
		Cull Off ZWrite Off ZTest Always

		Pass
		{
			CGPROGRAM
			#pragma vertex vert
			#pragma fragment frag

			#include "UnityCG.cginc"

			struct appdata
			{
				float4 vertex : POSITION;
				float3 normal : NORMAL;
				float2 uv0 : TEXCOORD0;
				float2 uv1 : TEXCOORD1;
			};

			struct v2f
			{
				float4 pos : SV_POSITION;
				float2 uv : TEXCOORD0;
				float2 lightmapUV : TEXCOORD1;
				float3 normalWS : TEXCOORD2;
			};

			sampler2D _MainTex;
			float4 _MainTex_ST;
			float4 _Color;
			sampler2D _EmissionMap;
			float4 _EmissionMap_ST;
			float4 _EmissionColor;
			sampler2D _LightmapTex;
			sampler2D _LightmapDirTex;
			sampler2D _ShadowMaskTex;
			// directional lights whose direct light isn't in the lightmap (realtime, or mixed in baked indirect/shadowmask mode)
			// xyz = direction towards the light (world space). colour is linear * intensity, zero for unused slots. shadow mask channel is one-hot, or zero for no baked shadows
			float4 _DirectionalLightDirections[4];
			float4 _DirectionalLightColors[4];
			float4 _DirectionalLightShadowMaskChannels[4];
			float4 _LightmapScaleOffset;
			float _UseDirectional;
			float _LightmapUVChannel;
			float _FlipY;

			v2f vert (appdata v)
			{
				v2f o;
				// Unity uses uv2 for lightmaps, falling back to uv when a mesh has no uv2
				float2 lightmapUV = (_LightmapUVChannel > 0.5 ? v.uv1 : v.uv0) * _LightmapScaleOffset.xy + _LightmapScaleOffset.zw;
				o.pos = float4(lightmapUV.x * 2 - 1, (lightmapUV.y * 2 - 1) * _FlipY, 0.5, 1);
				o.uv = v.uv0;
				o.lightmapUV = lightmapUV;
				o.normalWS = UnityObjectToWorldNormal(v.normal);
				return o;
			}

			// Same decode as Unity's lightmap sampling for the active build target's lightmap encoding
			half3 DecodeBakedLightmap(half4 c)
			{
			#if defined(UNITY_LIGHTMAP_RGBM_ENCODING)
				#if defined(UNITY_COLORSPACE_GAMMA)
					return c.rgb * (c.a * 5.0);
				#else
					return c.rgb * (pow(c.a, 2.2) * 34.493242);
				#endif
			#elif defined(UNITY_LIGHTMAP_DLDR_ENCODING)
				#if defined(UNITY_COLORSPACE_GAMMA)
					return c.rgb * 2.0;
				#else
					return c.rgb * 4.59;
				#endif
			#else
				return c.rgb;
			#endif
			}

			float4 frag (v2f i) : SV_Target
			{
				float4 albedo = tex2D(_MainTex, i.uv * _MainTex_ST.xy + _MainTex_ST.zw) * _Color;
				float3 normalWS = normalize(i.normalWS);
				half3 light = DecodeBakedLightmap(tex2D(_LightmapTex, i.lightmapUV));

				if (_UseDirectional > 0.5)
				{
					half4 dir = tex2D(_LightmapDirTex, i.lightmapUV);
					half halfLambert = dot(normalWS, dir.xyz - 0.5) + 0.5;
					light = light * halfLambert / max(1e-4h, dir.w);
				}

				float4 shadowMask = tex2D(_ShadowMaskTex, i.lightmapUV);
				for (int l = 0; l < 4; l++)
				{
					float4 channel = _DirectionalLightShadowMaskChannels[l];
					float attenuation = dot(channel, channel) > 0 ? dot(shadowMask, channel) : 1;
					light += _DirectionalLightColors[l].rgb * saturate(dot(normalWS, _DirectionalLightDirections[l].xyz)) * attenuation;
				}

				float3 emission = tex2D(_EmissionMap, i.uv * _EmissionMap_ST.xy + _EmissionMap_ST.zw).rgb * _EmissionColor.rgb;
				return float4(albedo.rgb * light + emission, 1);
			}
			ENDCG
		}

		Pass
		{
			CGPROGRAM
			#pragma vertex vert_img
			#pragma fragment frag

			#include "UnityCG.cginc"

			sampler2D _MainTex;
			float4 _MainTex_TexelSize;

			float4 frag (v2f_img i) : SV_Target
			{
				float4 c = tex2D(_MainTex, i.uv);
				if (c.a > 0.5) { return c; }

				float3 sum = 0;
				float count = 0;
				for (int y = -1; y <= 1; y++)
				{
					for (int x = -1; x <= 1; x++)
					{
						float4 s = tex2D(_MainTex, i.uv + float2(x, y) * _MainTex_TexelSize.xy);
						if (s.a > 0.5)
						{
							sum += s.rgb;
							count += 1;
						}
					}
				}

				if (count > 0) { return float4(sum / count, 1); }
				return c;
			}
			ENDCG
		}
	}
}
