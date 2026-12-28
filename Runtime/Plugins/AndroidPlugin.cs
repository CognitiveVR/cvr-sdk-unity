using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Cognitive3D.Components;
using UnityEngine.SceneManagement;
using System.IO;
using System.Linq;

namespace Cognitive3D
{
    [DisallowMultipleComponent]
    [AddComponentMenu("Cognitive3D/Components/AndroidPlugin")]
    public class AndroidPlugin : AnalyticsComponentBase
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        internal static AndroidJavaObject plugin;
        internal static AndroidJavaObject Instance;
        string pluginName = "com.c3d.androidjavaplugin.Plugin";

        string folderPath;
        string currentFilePath;
        string previousSessionFilePath;
        string writeDataFilePath;

        ICache runtimeCache;

        internal static event Action OnInstanceCreated;
        internal static bool isInitialized;

        protected override void OnSessionBegin()
        {
            folderPath = Application.persistentDataPath + "/c3dlocal/CrashLogs";
            currentFilePath = folderPath + "/BackupCrashLog-" + (int)Util.Timestamp() + ".log";
            previousSessionFilePath = Application.persistentDataPath + "/c3dlocal/PreviousSessionData.log";
            writeDataFilePath = Application.persistentDataPath + "/c3dlocal/data_write";

            try
            {
                // Creating a folder for crash logs in local cache directory
                if (!Directory.Exists(folderPath))
                {
                    Directory.CreateDirectory(folderPath);
                }

                runtimeCache = Cognitive3D_Manager.DataCache;

                CreateAndroidPluginInstance();
                InitAndroidPlugin();

                LogFileHasContent();

                NativeTrackingSceneChanged = (sceneId, sceneVersion, eventUrl, gazeUrl) => Instance.Call("onTrackingSceneChanged", sceneId, sceneVersion, eventUrl, gazeUrl);
                Cognitive3D_Manager.OnTrackingSceneChanged += TrackingSceneChanged;
                Cognitive3D_Manager.OnPreSessionEnd += OnPreSessionEnd;
            }
            catch (System.Exception e)
            {
                isInitialized = false;
                Debug.LogException(e);
            }
        }

        private void OnPreSessionEnd()
        {
            Cognitive3D_Manager.OnTrackingSceneChanged -= TrackingSceneChanged;
            Cognitive3D_Manager.OnPreSessionEnd -= OnPreSessionEnd;
        }

        private void CreateAndroidPluginInstance()
        {
            plugin = new AndroidJavaClass(pluginName);

            if (plugin != null)
            {
                // Create an instance of the Java class
                Instance = new AndroidJavaObject(pluginName);
            }
        }

        public void InitAndroidPlugin()
        {
            if (Instance != null)
            {

                Instance.Call("initSessionData",
                    CognitiveStatics.ApplicationKey,
                    Cognitive3D_Manager.DeviceId,
                    Util.Timestamp(Time.frameCount),
                    Cognitive3D_Manager.SessionID,
                    Cognitive3D_Manager.TrackingSceneId,
                    Cognitive3D_Manager.TrackingSceneVersionNumber,
                    CognitiveStatics.PostEventData(Cognitive3D_Manager.TrackingSceneId, Cognitive3D_Manager.TrackingSceneVersionNumber),
                    CognitiveStatics.PostGazeData(Cognitive3D_Manager.TrackingSceneId, Cognitive3D_Manager.TrackingSceneVersionNumber),
                    CognitiveStatics.PostAudioData()
                );

                Instance.Call("initAndroidPlugin",
                    GetCurrentActivity(),
                    currentFilePath,
                    previousSessionFilePath,
                    writeDataFilePath
                );

                var pluginVersion = Instance.Call<string>("getAndroidPluginVersionInfo");
                Cognitive3D_Manager.SetSessionProperty("c3d.app.androidPlugin.version", pluginVersion);

                isInitialized = true;
                OnInstanceCreated?.Invoke();
            }
        }

        private AndroidJavaObject GetCurrentActivity()
        {
            AndroidJavaClass unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
            return unityPlayer.GetStatic<AndroidJavaObject>("currentActivity");
        }

        // Checks for crash logs. If there are no crash logs, file gets deleted.
        private void LogFileHasContent()
        {
            // Check if the folder exists
            if (Instance != null)
            {
                // Check crash logs
                if (Directory.Exists(folderPath))
                {
                    // Get all files in the folder
                    string[] files = Directory.GetFiles(folderPath);

                    if (files != null && files.Length > 0)
                    {
                        foreach (string file in files)
                        {
                            // Read all lines from the log file
                            string[] lines = System.IO.File.ReadAllLines(file);

                            // Check if line 6 exists for crash logs and is not null or empty
                            if (lines.Length >= 6 && !string.IsNullOrEmpty(lines[5]))
                            {
                                // Reading time of crash from logfile
                                string crashTimestamp; 
                                if (lines.Length >= 7)
                                {
                                    crashTimestamp = Util.ExtractUnixTime(lines[6]);
                                }
                                else
                                {
                                    crashTimestamp = Util.ExtractUnixTime(lines[5]);
                                }

                                Instance.Call("sendCrashEvents", 
                                    lines[0],
                                    lines[1],
                                    lines[2],
                                    crashTimestamp,
                                    CognitiveStatics.PostEventData(lines[3], int.Parse(lines[4])),
                                    string.Join("\n", lines.Skip(5).ToArray()),
                                    file
                                );

                                Instance.Call("sendCrashGaze", 
                                    lines[0],
                                    lines[1],
                                    lines[2],
                                    CognitiveStatics.PostGazeData(lines[3], int.Parse(lines[4]))
                                );

                                // If response code is 200, the file gets deleted (handled in plugin). Otherwise, send in future sessions
                            }
                            else
                            {
                                // If it's not current session crash log file and has no crash logs, delete it
                                if (currentFilePath != file)
                                {
                                    // No crash logs
                                    Instance.Call("deleteLogFile", file);
                                }
                            }
                        }
                    }
                }

                // Check previous session log file
                if (File.Exists(previousSessionFilePath))
                {
                    // Read all lines from the log file
                    string[] lines = System.IO.File.ReadAllLines(previousSessionFilePath);

                    if (lines.Length > 0)
                    {
                        Instance.Call("sendEndSessionEvents", 
                            lines[0],
                            lines[1],
                            lines[2],
                            CognitiveStatics.PostEventData(lines[3], int.Parse(lines[4]))
                        );

                        // If response code is 200, the file gets deleted (handled in plugin). Otherwise, send in future sessions
                        return;
                    }
                }

                // Write current session data into a log file (used for next session)
                Instance.Call("writeSessionDataIntoLogFile", 
                    previousSessionFilePath,
                    false
                );
            }
        }

        public void WriteIntoCache(string content)
        {
            if (runtimeCache == null) { return; }

            if (runtimeCache.CanWrite(content))
            {
                //try to append to local cache file
                runtimeCache.WriteContent(content);
            }
        }

        void OnApplicationPause(bool paused)
        {
            if (!Cognitive3D_Manager.IsInitialized) { return; }

            if (Instance != null)
            {
                Instance.Call("sendPauseEvent", paused);
            }
            else
            {
                // If the plugin isn't initialized for any reason, send the pause event from the Unity side.
                CustomEvent pauseEvent = new CustomEvent("c3d.pause").SetProperty("ispaused", paused);
                pauseEvent.Send();
            }
        }

        void OnApplicationQuit()
        {
            Instance.Call("sendEndSessionEvents");
        }
#endif

        internal static Action<string, int, string, string> NativeTrackingSceneChanged;

        internal static void TrackingSceneChanged()
        {
            // the native plugin has no "no scene" state: it keeps posting to the last scene until the next one is set
            if (Cognitive3D_Manager.TrackingScene == null) { return; }
            NativeTrackingSceneChanged?.Invoke(
                Cognitive3D_Manager.TrackingSceneId,
                Cognitive3D_Manager.TrackingSceneVersionNumber,
                CognitiveStatics.PostEventData(Cognitive3D_Manager.TrackingSceneId, Cognitive3D_Manager.TrackingSceneVersionNumber),
                CognitiveStatics.PostGazeData(Cognitive3D_Manager.TrackingSceneId, Cognitive3D_Manager.TrackingSceneVersionNumber)
            );
        }

        public override string GetDescription()
        {
#if UNITY_ANDROID
            return "Captures crash logs on Android devices. It is not functional during Unity Editor sessions.";
#else
            return "Android crash logging plugin only works when the build target is set to Android.";
#endif
        }

        public override bool GetWarning()
        {
#if UNITY_ANDROID
            return false;
#else
            return true;
#endif
        }
    }
}
