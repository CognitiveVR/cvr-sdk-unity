using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Cognitive3D.Components
{
    /// <summary>
    /// Records what the headset shows as camera video for the session, through the Android plugin's
    /// screen capture. Needs Record Headset View turned on in the Cognitive3D preferences, Android 10
    /// or later, and the wearer's acceptance of the platform's screen-capture prompt.
    /// On Android, sets the session property c3d.device.headset_view.enabled to true once capture has been seen running
    /// in the session, and to false when the session is refused or ends without it. The property can be missing (not
    /// recorded) when the value was never sent: the recorder did not start, the session did not end cleanly, or it
    /// ended in a scene with no scene id.
    /// </summary>
    [RequireComponent(typeof(AndroidPlugin))]
    [DisallowMultipleComponent]
    [AddComponentMenu("Cognitive3D/Components/HeadsetViewRecorder")]
    public class HeadsetViewRecorder : AnalyticsComponentBase
    {
        internal const string EnabledProperty = "c3d.device.headset_view.enabled";
        internal const string ReportEventName = "c3d.headset_view.report";
        internal const string ConsentPending = "consent_pending";
        internal const string RefusedByPrivacy = "privacy_refused";
        internal const string RefusedByPreference = "preference_off";
        internal const int PoseFloats = 7;
        internal const int PoseBatchSize = 32;
        internal const float PoseFlushSeconds = 0.1f;
        internal const float StatePollSeconds = 0.5f;
        const string KeyScheme = "APIKEY:DATA ";
        const int MaxErrorLength = 256;

        [Tooltip("The camera name the video is shown under in Session Replay")]
        public string cameraId = "headset_view";
        [Tooltip("Capture width in pixels; rounded down to an even number")]
        public int captureWidth = 1280;
        [Tooltip("Capture height in pixels; rounded down to an even number")]
        public int captureHeight = 720;

        internal static Func<IHeadsetViewPlugin> CreatePlugin = DefaultPlugin;
        internal static Action<string, Dictionary<string, object>> SendEvent = DefaultSendEvent;

        // the plugin's capture is global to the app, so only one recorder drives it
        static HeadsetViewRecorder owner;

        IHeadsetViewPlugin plugin;
        string sessionId;
        string sceneId;
        int sceneVersion;
        bool active;
        bool turnedOff;
        string refusedReason;
        bool capturing;
        string refusalReason = string.Empty;
        bool resumeAfterPause;
        bool? enabledProperty;
        float sinceFlush;
        float sincePoll;
        int poseCount;
        readonly long[] poseTimes = new long[PoseBatchSize];
        readonly float[] poses = new float[PoseBatchSize * PoseFloats];

        /// <summary>Whether capture is running, as of the last state poll (twice a second).</summary>
        public bool IsRecording { get { return plugin != null && capturing; } }
        /// <summary>Why capture is not running, such as consent_denied or disabled; empty while it runs.</summary>
        public string RefusalReason { get { return refusedReason ?? refusalReason; } }
        internal bool IsActive { get { return active; } }
        internal bool? EnabledPropertyValue { get { return enabledProperty; } }

#if UNITY_ANDROID && !UNITY_EDITOR
        protected override void OnSessionBegin()
        {
            base.OnSessionBegin();
            if (AndroidPlugin.isInitialized)
            {
                AndroidPlugin_OnInstanceCreated();
            }
            else
            {
                AndroidPlugin.OnInstanceCreated += AndroidPlugin_OnInstanceCreated;
            }
        }

        void AndroidPlugin_OnInstanceCreated()
        {
            AndroidPlugin.OnInstanceCreated -= AndroidPlugin_OnInstanceCreated;
            Begin();
        }

        void Update()
        {
            Tick(Time.unscaledDeltaTime, GameplayReferences.HMD);
        }

        void OnApplicationPause(bool paused)
        {
            Pause(paused);
        }

        void OnApplicationQuit()
        {
            Stop();
        }

        void OnDestroy()
        {
            AndroidPlugin.OnInstanceCreated -= AndroidPlugin_OnInstanceCreated;
            Release();
        }
#endif

        internal void Release()
        {
            if (owner != this) { return; }
            End();
            Stop();
            owner = null;
        }

        internal void Begin()
        {
            if (active) { return; }
            if (owner != null && owner != this) { return; }
            owner = this;
            enabledProperty = null;
#if XRPF
            if (!XRPF.PrivacyFramework.Agreement.IsAgreementComplete || !XRPF.PrivacyFramework.Agreement.IsSpatialDataAllowed)
            {
                Refuse(RefusedByPrivacy);
                return;
            }
#endif
#if XRPF_ROOM_CAPTURE
            if (!XRPF.PrivacyFramework.Agreement.IsRoomCaptureDataAllowed)
            {
                Refuse(RefusedByPrivacy);
                return;
            }
#endif
            if (!Cognitive3D_Preferences.Instance.RecordHeadsetView)
            {
                Util.logWarning("HeadsetViewRecorder: Record Headset View is off in the Cognitive3D preferences");
                Refuse(RefusedByPreference);
                return;
            }

            plugin = CreatePlugin();
            if (plugin == null) { return; }
            refusedReason = null;

            poseCount = 0;
            sinceFlush = 0;
            try
            {
                sessionId = Cognitive3D_Manager.SessionID;
                plugin.Configure(Cognitive3D_Preferences.Instance.Protocol + "://" + Cognitive3D_Preferences.Instance.Gateway,
                    RawApplicationKey(CognitiveStatics.ApplicationKey), Cognitive3D_Manager.SDK_VERSION);
                plugin.SetCameraId(cameraId);
                plugin.SetEnabled(!turnedOff);
                // reading the report clears the plugin's count of frames outside a session, so the gap before this one is not reported
                plugin.Report(sessionId);
                sceneId = Cognitive3D_Manager.TrackingSceneId;
                sceneVersion = Cognitive3D_Manager.TrackingSceneVersionNumber;
                plugin.BeginSession(sessionId, Cognitive3D_Manager.DeviceId, sceneId, sceneVersion,
                    (long)(Cognitive3D_Manager.SessionTimeStamp * 1000));
                active = true;
                Cognitive3D_Manager.OnPreSessionEnd += End;
                Cognitive3D_Manager.OnLevelLoaded += OnLevelLoaded;
                SetEnabledProperty(false);
                if (!turnedOff) { StartCapture(); }
                if (plugin.IsCapturing()) { SetEnabledProperty(true); }
            }
            catch (Exception e)
            {
                Util.logError("HeadsetViewRecorder: could not start - " + e.Message);
                if (active) { SetEnabledProperty(false); } else { SendEnabledPropertyOff(); }
            }
        }

        /// <summary>
        /// Turns recording on or off. Off stops capture and uploads and keeps recorded chunks on the device;
        /// it holds across sessions until recording is turned on again.
        /// </summary>
        public void SetRecording(bool on)
        {
            turnedOff = !on;
            if (plugin == null || (on && refusedReason != null)) { return; }
            if (on)
            {
                plugin.SetEnabled(true);
                StartCapture();
            }
            else
            {
                FlushPoses();
                resumeAfterPause = false;
                plugin.SetEnabled(false);
                capturing = false;
            }
            refusalReason = plugin.GetRefusalReason() ?? string.Empty;
        }

        void StartCapture()
        {
            if (plugin.StartCapture(Even(captureWidth), Even(captureHeight))) { return; }
            Util.logWarning("HeadsetViewRecorder: capture refused: " + plugin.GetRefusalReason() + " " + plugin.GetLastError());
            SetEnabledProperty(false);
        }

        internal void Tick(float deltaTime, Transform hmd)
        {
            if (plugin == null) { return; }

            sincePoll += deltaTime;
            if (sincePoll >= StatePollSeconds)
            {
                sincePoll = 0;
                capturing = plugin.IsCapturing();
                refusalReason = plugin.GetRefusalReason() ?? string.Empty;
                if (active)
                {
                    SetEnabledProperty(capturing);
                    // unloading the tracking scene or SetTrackingScene changes it without raising OnLevelLoaded
                    FollowTrackingScene(Cognitive3D_Manager.TrackingSceneId, Cognitive3D_Manager.TrackingSceneVersionNumber);
                }
            }
            if (!active) { return; }

            if (hmd != null)
            {
                int offset = poseCount * PoseFloats;
                Vector3 p = hmd.position;
                Quaternion q = hmd.rotation;
                poseTimes[poseCount] = (long)Util.TimestampMS();
                poses[offset] = p.x;
                poses[offset + 1] = p.y;
                poses[offset + 2] = p.z;
                poses[offset + 3] = q.x;
                poses[offset + 4] = q.y;
                poses[offset + 5] = q.z;
                poses[offset + 6] = q.w;
                poseCount++;
            }

            sinceFlush += deltaTime;
            if (poseCount == PoseBatchSize || sinceFlush >= PoseFlushSeconds)
            {
                FlushPoses();
            }
        }

        void FlushPoses()
        {
            sinceFlush = 0;
            int count = poseCount;
            poseCount = 0;
            if (count == 0) { return; }
            plugin.AddPoses(poseTimes, poses, count);
        }

        void OnLevelLoaded(Scene scene, LoadSceneMode mode, bool hasSceneId)
        {
            SceneChanged(mode, hasSceneId, Cognitive3D_Manager.TrackingSceneId, Cognitive3D_Manager.TrackingSceneVersionNumber);
        }

        internal void SceneChanged(LoadSceneMode mode, bool hasSceneId, string newSceneId, int newSceneVersion)
        {
            if (!active) { return; }
            if (hasSceneId)
            {
                SetScene(newSceneId, newSceneVersion);
            }
            else if (mode == LoadSceneMode.Single)
            {
                // other streams record nothing for a scene without a scene id, so the video pauses too
                SetScene(string.Empty, 0);
            }
        }

        internal void FollowTrackingScene(string trackingSceneId, int trackingSceneVersion)
        {
            if (!active) { return; }
            if (trackingSceneId == sceneId && trackingSceneVersion == sceneVersion) { return; }
            SetScene(trackingSceneId, trackingSceneVersion);
        }

        void SetScene(string newSceneId, int newSceneVersion)
        {
            sceneId = newSceneId;
            sceneVersion = newSceneVersion;
            plugin.SetScene(sessionId, newSceneId, newSceneVersion, (long)Util.TimestampMS());
        }

        internal void Pause(bool paused)
        {
            if (plugin == null) { return; }
            if (paused)
            {
                // the platform's consent prompt pauses the app; stopping here would discard the answer
                if (plugin.GetRefusalReason() == ConsentPending) { return; }
                FlushPoses();
                resumeAfterPause = plugin.IsCapturing();
                plugin.StopCapture();
                capturing = false;
                if (active) { SetEnabledProperty(false); }
            }
            else if (resumeAfterPause && refusedReason == null)
            {
                resumeAfterPause = false;
                StartCapture();
            }
        }

        internal void End()
        {
            if (!active) { return; }
            Cognitive3D_Manager.OnPreSessionEnd -= End;
            Cognitive3D_Manager.OnLevelLoaded -= OnLevelLoaded;
            active = false;
            try
            {
                if (plugin.IsCapturing()) { SetEnabledProperty(true); }
                // capture keeps running into the next session, so the wearer is not asked to consent again
                FlushPoses();
                plugin.EndSession(sessionId, (long)Util.TimestampMS());
                SendEvent(ReportEventName, ReportProperties(plugin.Report(sessionId), plugin.GetRefusalReason(), plugin.GetLastError()));
            }
            catch (Exception e)
            {
                Util.logError("HeadsetViewRecorder: could not end - " + e.Message);
            }
            finally
            {
                if (enabledProperty != true) { SendEnabledPropertyOff(); }
            }
        }

        void Refuse(string reason)
        {
            refusedReason = reason;
            resumeAfterPause = false;
            Stop();
            SendEnabledPropertyOff();
        }

        internal void Stop()
        {
            if (plugin == null) { return; }
            FlushPoses();
            plugin.StopCapture();
            capturing = false;
        }

        // true once capture has run in the session; a later stop does not clear it.
        // false is sent only when the session can no longer turn true: posts can reach the server out of order.
        void SetEnabledProperty(bool value)
        {
            if (enabledProperty == true || enabledProperty == value) { return; }
            enabledProperty = value;
            if (value) { Cognitive3D_Manager.SetSessionProperty(EnabledProperty, true); }
        }

        void SendEnabledPropertyOff()
        {
            enabledProperty = false;
            Cognitive3D_Manager.SetSessionProperty(EnabledProperty, false);
        }

        internal static int Even(int size)
        {
            return Mathf.Max(2, size - (size & 1));
        }

        internal static string RawApplicationKey(string header)
        {
            if (string.IsNullOrEmpty(header)) { return string.Empty; }
            return header.StartsWith(KeyScheme, StringComparison.Ordinal) ? header.Substring(KeyScheme.Length) : header;
        }

        static readonly string[] ReportFields = { "chunks_made", "chunks_sent", "chunks_failed", "chunks_evicted", "chunks_waiting", "frames_outside_session" };

        internal static Dictionary<string, object> ReportProperties(string report, string refusalReason, string lastError)
        {
            var properties = new Dictionary<string, object>();
            string[] values = string.IsNullOrEmpty(report) ? new string[0] : report.Split(',');
            if (values.Length == ReportFields.Length)
            {
                for (int i = 0; i < values.Length; i++)
                {
                    int count;
                    if (!int.TryParse(values[i], out count)) { properties.Clear(); break; }
                    properties[ReportFields[i]] = count;
                }
            }
            if (properties.Count == 0) { properties["report"] = report ?? string.Empty; }
            if (!string.IsNullOrEmpty(refusalReason)) { properties["refusal_reason"] = refusalReason; }
            if (!string.IsNullOrEmpty(lastError))
            {
                properties["last_error"] = lastError.Length > MaxErrorLength ? lastError.Substring(0, MaxErrorLength) : lastError;
            }
            return properties;
        }

        static void DefaultSendEvent(string name, Dictionary<string, object> properties)
        {
            var customEvent = new CustomEvent(name);
            foreach (var property in properties)
            {
                customEvent.SetProperty(property.Key, property.Value);
            }
            customEvent.Send();
        }

        static IHeadsetViewPlugin DefaultPlugin()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            return new AndroidHeadsetViewPlugin();
#else
            return null;
#endif
        }

        void OnValidate()
        {
            captureWidth = Even(captureWidth);
            captureHeight = Even(captureHeight);
        }

        public override string GetDescription()
        {
#if UNITY_ANDROID
            if (!Cognitive3D_Preferences.Instance.RecordHeadsetView)
            {
                return "Turn on Record Headset View in the Cognitive3D preferences. Until then this component records nothing and the Android manifest gets no screen-capture entries.";
            }
            return "Records what the headset shows as session video on Android 10 or later, after the wearer accepts the screen-capture prompt. This feature is unavailable when running in the Unity Editor.";
#else
            return "The headset view recorder is supported only when the build target is set to Android.";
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

        public override bool GetError()
        {
#if UNITY_ANDROID
            return !Cognitive3D_Preferences.Instance.RecordHeadsetView;
#else
            return false;
#endif
        }
    }

    internal interface IHeadsetViewPlugin
    {
        void Configure(string baseUrl, string applicationKey, string sdkVersion);
        void SetCameraId(string id);
        void SetEnabled(bool on);
        void BeginSession(string id, string deviceId, string sceneId, int sceneVersion, long startMilliseconds);
        void EndSession(string id, long endMilliseconds);
        void SetScene(string sessionId, string sceneId, int sceneVersion, long atMilliseconds);
        void AddPoses(long[] times, float[] poses, int count);
        bool StartCapture(int width, int height);
        void StopCapture();
        bool IsCapturing();
        string GetRefusalReason();
        string GetLastError();
        string Report(string sessionId);
    }

#if UNITY_ANDROID && !UNITY_EDITOR
    internal class AndroidHeadsetViewPlugin : IHeadsetViewPlugin
    {
        readonly AndroidJavaClass live = new AndroidJavaClass("com.c3d.androidjavaplugin.recordview.RecordViewLive");

        static AndroidJavaObject Activity()
        {
            using (var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            {
                return unityPlayer.GetStatic<AndroidJavaObject>("currentActivity");
            }
        }

        public void Configure(string baseUrl, string applicationKey, string sdkVersion)
        {
            using (var activity = Activity())
            using (var filesDir = activity.Call<AndroidJavaObject>("getFilesDir"))
            {
                live.CallStatic("configure", filesDir.Call<string>("getAbsolutePath"), baseUrl, applicationKey, sdkVersion);
            }
        }

        public void SetCameraId(string id) { live.CallStatic("setCameraId", id); }
        public void SetEnabled(bool on) { live.CallStatic("setEnabled", on); }
        public void BeginSession(string id, string deviceId, string sceneId, int sceneVersion, long startMilliseconds) { live.CallStatic("beginSession", id, deviceId, sceneId ?? string.Empty, sceneVersion, startMilliseconds); }
        public void EndSession(string id, long endMilliseconds) { live.CallStatic("endSession", id, endMilliseconds); }
        public void SetScene(string sessionId, string sceneId, int sceneVersion, long atMilliseconds) { live.CallStatic("setScene", sessionId, sceneId, sceneVersion, atMilliseconds); }
        public void AddPoses(long[] times, float[] poses, int count) { live.CallStatic("addPoses", times, poses, count); }

        public bool StartCapture(int width, int height)
        {
            using (var activity = Activity())
            {
                return live.CallStatic<bool>("startCapture", activity, width, height);
            }
        }

        public void StopCapture() { live.CallStatic("stopCapture"); }
        public bool IsCapturing() { return live.CallStatic<bool>("isCapturing"); }
        public string GetRefusalReason() { return live.CallStatic<string>("getRefusalReason"); }
        public string GetLastError() { return live.CallStatic<string>("getLastError"); }
        public string Report(string sessionId) { return live.CallStatic<string>("report", sessionId); }
    }
#endif
}
