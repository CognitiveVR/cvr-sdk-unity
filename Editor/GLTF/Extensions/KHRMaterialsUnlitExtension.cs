using Cognitive3D.GLTF.Schema;
using Cognitive3D.Newtonsoft.Json.Linq;

namespace Cognitive3D.UnityGLTF.Extensions
{
	/// <summary>
	/// KHR_materials_unlit: viewers show the base color as-is, without their own lights.
	/// Used for materials that already have lighting baked into their texture.
	/// Viewers without support for it fall back to the material's pbrMetallicRoughness values
	/// </summary>
	public class KHRMaterialsUnlitExtension : IExtension
	{
		public const string EXTENSION_NAME = "KHR_materials_unlit";

		public JProperty Serialize()
		{
			return new JProperty(EXTENSION_NAME, new JObject());
		}

		public IExtension Clone(GLTFRoot root)
		{
			return new KHRMaterialsUnlitExtension();
		}
	}
}
