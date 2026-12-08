using System.Xml;
using UnityEditor.Android;

namespace Cognitive3D
{
    /// <summary>
    /// Adds the plugin's screen-capture service, its consent activity and the foreground service
    /// permissions to the Android manifest, only when Record Headset View is on in the preferences.
    /// </summary>
    public class HeadsetViewManifest : IPostGenerateGradleAndroidProject
    {
        internal const string AndroidNamespace = "http://schemas.android.com/apk/res/android";
        internal const string ConsentActivity = "com.c3d.androidjavaplugin.recordview.RecordViewConsentActivity";
        internal const string CaptureService = "com.c3d.androidjavaplugin.recordview.RecordViewCaptureService";
        internal static readonly string[] Permissions =
        {
            "android.permission.FOREGROUND_SERVICE",
            "android.permission.FOREGROUND_SERVICE_MEDIA_PROJECTION",
        };

        public int callbackOrder => 2;

        public void OnPostGenerateGradleAndroidProject(string path)
        {
            if (!Cognitive3D_Preferences.Instance.RecordHeadsetView) { return; }

            string manifestPath = path + "/src/main/AndroidManifest.xml";
            var manifest = new XmlDocument();
            manifest.Load(manifestPath);
            AddEntries(manifest);
            manifest.Save(manifestPath);
        }

        public static void AddEntries(XmlDocument manifest)
        {
            XmlElement root = manifest.DocumentElement;
            foreach (string permission in Permissions)
            {
                if (FindByName(root, "uses-permission", permission) != null) { continue; }
                XmlElement element = manifest.CreateElement("uses-permission");
                element.SetAttribute("name", AndroidNamespace, permission);
                root.AppendChild(element);
            }

            XmlElement application = root["application"];
            if (application == null)
            {
                application = manifest.CreateElement("application");
                root.AppendChild(application);
            }

            if (FindByName(application, "activity", ConsentActivity) == null)
            {
                XmlElement activity = manifest.CreateElement("activity");
                activity.SetAttribute("name", AndroidNamespace, ConsentActivity);
                activity.SetAttribute("exported", AndroidNamespace, "false");
                activity.SetAttribute("theme", AndroidNamespace, "@android:style/Theme.Translucent.NoTitleBar");
                application.AppendChild(activity);
            }

            if (FindByName(application, "service", CaptureService) == null)
            {
                XmlElement service = manifest.CreateElement("service");
                service.SetAttribute("name", AndroidNamespace, CaptureService);
                service.SetAttribute("exported", AndroidNamespace, "false");
                service.SetAttribute("foregroundServiceType", AndroidNamespace, "mediaProjection");
                application.AppendChild(service);
            }
        }

        static XmlElement FindByName(XmlElement parent, string tag, string name)
        {
            foreach (XmlNode node in parent.ChildNodes)
            {
                var element = node as XmlElement;
                if (element != null && element.Name == tag && element.GetAttribute("name", AndroidNamespace) == name)
                {
                    return element;
                }
            }
            return null;
        }
    }
}
