using UnityEngine;
using System.Collections;
using System.Collections.Generic;
using System;

namespace Cognitive3D
{
    public class Cognitive3D_Preferences : ScriptableObject
    {
        static Cognitive3D_Preferences instance;
        public static Cognitive3D_Preferences Instance
        {
            get
            {
                if (instance != null)
                    return instance;

                instance = Resources.Load<Cognitive3D_Preferences>("Cognitive3D_Preferences");
                    
                if (instance == null)
                {
#if UNITY_EDITOR
                    if (UnityEditor.EditorApplication.isPlayingOrWillChangePlaymode)
                    {
                        Debug.LogError("Cognitive3D_Preferences asset is missing!");
                    }
#else
                    Debug.LogError("Cognitive3D_Preferences asset is missing!");
#endif
                    instance = CreateInstance<Cognitive3D_Preferences>();
                }
                S_DynamicObjectSearchInParent = instance.DynamicObjectSearchInParent;
                return instance;
            }
        }

        internal static bool GetPreferencesFile()
        {
            return Resources.Load<Cognitive3D_Preferences>("Cognitive3D_Preferences") ? true : false;
        }

        //static for faster access
        public const float SnapshotInterval = 0.1f;
        public static bool S_DynamicObjectSearchInParent;

        public string Protocol = "https";
        public string Gateway = "data.cognitive3d.com";
        public string Dashboard = "app.cognitive3d.com";
        public string Viewer = "viewer.cognitive3d.com/scene/";
        public string Documentation = "docs.cognitive3d.com";

        //used to show Scene Setup Window each time SDK is installed into a project - instead of using editor preferences
        public bool EditorHasDisplayedPopup = false;

        public GazeType GazeType = GazeType.Physics;

        public bool IsApplicationKeyValid
        {
            get
            {
                return !string.IsNullOrEmpty(ApplicationKey);
            }
        }

        public string ApplicationKey = string.Empty;
        public string AttributionKey;

        public bool AutoPlayerSetup = true;
        public bool EnableLogging = true;
        public bool EnableDevLogging = false;

        [Header("Player Tracking")]
        //player tracking

        public bool EnableGaze = true;
        public bool RecordGazeOnRoomAnchors;
        public bool DynamicObjectSearchInParent = true;
        public bool TrackGPSLocation;
        public float GPSAccuracy = 2;
        public bool RecordFloorPosition = true;

        public int GazeLayerMask = -1;
        public int DynamicLayerMask = -1;
        public QueryTriggerInteraction TriggerInteraction = QueryTriggerInteraction.Ignore;

        [Header("Send Data")]
        //min batch size
        //if number of data points reaches this value, send immediately

        public int GazeSnapshotCount = 256;
        public int SensorSnapshotCount = 512;
        public int DynamicSnapshotCount = 512;
        public int EventDataThreshold = 256;
        public int FixationSnapshotCount = 256;
        public int BoundarySnapshotCount = 64;

        public int AutomaticSendTimer = 10;

        //Skeleton/pose stream: each tracked object's pose sample buffer is sized from a target frame rate
        //(target fps x block interval x 1.5 headroom). Auto uses the device display refresh rate; otherwise fixed.
        public bool PoseBufferAutoFps = true;
        public int PoseBufferTargetFps = 120;

        /// <summary>
        /// Frame rate used to size the pose sample buffer: the device display refresh rate when auto is on,
        /// otherwise the fixed <see cref="PoseBufferTargetFps"/>. Falls back to 120 when no refresh rate is
        /// available (e.g. in the Editor without an active XR device).
        /// </summary>
        public static int ResolvePoseBufferFps()
        {
            var p = Instance;
            if (p != null && !p.PoseBufferAutoFps) { return Mathf.Max(1, p.PoseBufferTargetFps); }
#pragma warning disable 0618 // XRDevice.refreshRate is deprecated but is the simplest cross-version source
            float refreshRate = UnityEngine.XR.XRDevice.refreshRate;
#pragma warning restore 0618
            return refreshRate > 1f ? Mathf.RoundToInt(refreshRate) : 120;
        }

        //defualt 100MB cache size
        public long LocalDataCacheSize = 1024 * 1024 * 100;
        public bool LocalStorage = true;
        public bool UploadCacheOnEndPlay = true;

        public bool IncludeDisabledDynamicObjects = true;
        public int TextureResize = 2;
        public bool ExportSceneLODLowest = true;

        public List<SceneSettings> sceneSettings = new List<SceneSettings>();
        //use scene path instead of sceneName, if possible
        
        /// <summary>
        /// adds scene data if it doesn't already exist in scene settings
        /// </summary>
        /// <param name="scene"></param>
        public static void AddSceneSettings(UnityEngine.SceneManagement.Scene scene)
        {
            if (scene == null || string.IsNullOrEmpty(scene.name)) { return; }
            var foundSettings = Instance.sceneSettings.Find(x => x.ScenePath == scene.path);
            if (foundSettings != null)
            {
                foundSettings.SceneName = scene.name;
                foundSettings.ScenePath = scene.path;
            }
            else
            {
                instance.sceneSettings.Add(new SceneSettings(scene.name, scene.path));
            }
        }

        public static void AddSceneSettings(UnityEngine.SceneManagement.Scene scene, string sceneId, int versionNumber)
        {
            if (scene == null || string.IsNullOrEmpty(scene.name)) { return; }
            var foundSettings = Instance.sceneSettings.Find(x => x.ScenePath == scene.path);
            if (foundSettings != null)
            {
                foundSettings.SceneId = sceneId;
                foundSettings.VersionNumber = versionNumber;
                foundSettings.SceneName = scene.name;
                foundSettings.ScenePath = scene.path;
            }
            else
            {
                instance.sceneSettings.Add(new SceneSettings(sceneId, versionNumber, scene.name, scene.path));
            }
        }

        public static void AddSceneSettings(Cognitive3D_Preferences newInstance, string name, string path)
        {
            //skip. this should onyl be called automatically at the construction of preferences
            newInstance.sceneSettings.Add(new SceneSettings(name, path));
        }

        [Obsolete]
        public static SceneSettings FindScene(string sceneName)
        {
            return Instance.sceneSettings.Find(x => x.SceneName == sceneName);
        }

        public static SceneSettings FindSceneByPath(string scenePath)
        {
            return Instance.sceneSettings.Find(x => x.ScenePath == scenePath);
        }

        public static SceneSettings FindSceneById(string sceneid)
        {
            return Instance.sceneSettings.Find(x => x.SceneId == sceneid);
        }
        /// <summary>
        /// return the scene settings for whichever scene is currently open and active
        /// </summary>
        /// <returns></returns>
        public static SceneSettings FindCurrentScene()
        {
            SceneSettings returnSettings = FindSceneByPath(UnityEngine.SceneManagement.SceneManager.GetActiveScene().path);
            return returnSettings;
        }

        //this is created for a scene as part of the scene export step - VersionNumber may equal 0 before the scene has been uploaded
        [Serializable]
        public class SceneSettings
        {
            public string SceneName = ""; //only used for editor display. not unique, do not use for logic
            [UnityEngine.Serialization.FormerlySerializedAs("SceneKey")]
            public string SceneId = "";
            public string ScenePath = "";
            public string LastRevision; //utc timestamp on upload
            public int VersionNumber; //post session data
            public int VersionId; //attribution. exitpoll?
            [HideInInspector]
            public string backendSceneId; //used as part of the URL to open the scene in the dashboard

            public SceneSettings(string name, string path)
            {
                SceneName = name;
                ScenePath = path;
            }

            public SceneSettings(string sceneId, int versionNumber, string name, string path)
            {
                SceneId = sceneId;
                VersionNumber = versionNumber;
                SceneName = name;
                ScenePath = path;
            }
        }
    }
}
