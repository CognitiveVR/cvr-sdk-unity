using System.Collections.Generic;
using System.Linq;
using System.Xml;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using Cognitive3D.Components;

namespace Cognitive3D.Tests
{
    public class HeadsetViewRecorderTests
    {
        class FakePlugin : IHeadsetViewPlugin
        {
            public readonly List<string> Calls = new List<string>();
            public readonly List<float[]> PoseBatches = new List<float[]>();
            public bool StartResult = true;
            public bool Capturing;
            public string Refusal = string.Empty;
            public string LastError = string.Empty;
            public string ReportValue = "4,3,1,0,1,12";

            public void Configure(string baseUrl, string applicationKey, string sdkVersion) { Calls.Add("configure " + baseUrl + " " + applicationKey); }
            public void SetCameraId(string id) { Calls.Add("camera " + id); }
            public void SetEnabled(bool on) { Calls.Add("enabled " + on); if (!on) { Capturing = false; } }
            public void BeginSession(string id, string deviceId, string sceneId, int sceneVersion, long startMilliseconds) { Calls.Add("begin " + id); }
            public void EndSession(string id, long endMilliseconds) { Calls.Add("end " + id); }
            public void SetScene(string sessionId, string sceneId, int sceneVersion, long atMilliseconds) { Calls.Add("scene " + sceneId + " " + sceneVersion); }
            public bool ThrowOnPoses;
            public bool ThrowOnIsCapturing;

            public void AddPoses(long[] times, float[] poses, int count)
            {
                if (ThrowOnPoses) { ThrowOnPoses = false; throw new System.InvalidOperationException("addPoses"); }
                Calls.Add("poses " + count);
                PoseBatches.Add(poses.Take(count * HeadsetViewRecorder.PoseFloats).ToArray());
            }
            public bool StartCapture(int width, int height) { Calls.Add("start " + width + "x" + height); return StartResult; }
            public void StopCapture() { Calls.Add("stop"); Capturing = false; }
            public bool IsCapturing()
            {
                if (ThrowOnIsCapturing) { throw new System.InvalidOperationException("isCapturing"); }
                return Capturing;
            }
            public string GetRefusalReason() { return Refusal; }
            public string GetLastError() { return LastError; }
            public string Report(string sessionId) { Calls.Add("report " + sessionId); return ReportValue; }
        }

        GameObject host;
        HeadsetViewRecorder recorder;
        FakePlugin plugin;
        bool originalPreference;
        System.Func<IHeadsetViewPlugin> originalCreatePlugin;
        System.Action<string, Dictionary<string, object>> originalSendEvent;
        List<KeyValuePair<string, Dictionary<string, object>>> events;
        GameObject hmd;

        [SetUp]
        public void SetUp()
        {
            originalPreference = Cognitive3D_Preferences.Instance.RecordHeadsetView;
            originalCreatePlugin = HeadsetViewRecorder.CreatePlugin;
            originalSendEvent = HeadsetViewRecorder.SendEvent;
            Cognitive3D_Preferences.Instance.RecordHeadsetView = true;
            plugin = new FakePlugin();
            events = new List<KeyValuePair<string, Dictionary<string, object>>>();
            HeadsetViewRecorder.CreatePlugin = () => plugin;
            HeadsetViewRecorder.SendEvent = (name, properties) => events.Add(new KeyValuePair<string, Dictionary<string, object>>(name, properties));

            host = new GameObject("HeadsetViewRecorderTests");
            recorder = host.AddComponent<HeadsetViewRecorder>();
            hmd = new GameObject("hmd");
            hmd.transform.SetPositionAndRotation(new Vector3(1f, 2f, 3f), Quaternion.identity);
        }

        [TearDown]
        public void TearDown()
        {
            recorder.End();
            recorder.Release();
            SetTrackingScene(null);
            Object.DestroyImmediate(host);
            Object.DestroyImmediate(hmd);
            Cognitive3D_Preferences.Instance.RecordHeadsetView = originalPreference;
            HeadsetViewRecorder.CreatePlugin = originalCreatePlugin;
            HeadsetViewRecorder.SendEvent = originalSendEvent;
            Cognitive3D.Serialization.SharedCore.Reset();
        }

        [Test]
        public void PreferenceOffDoesNothing()
        {
            Cognitive3D_Preferences.Instance.RecordHeadsetView = false;
            recorder.Begin();

            Assert.IsEmpty(plugin.Calls);
            Assert.IsFalse(recorder.IsActive);
            Assert.AreEqual(false, recorder.EnabledPropertyValue);
        }

        [Test]
        public void BeginConfiguresThenStartsCaptureAtAnEvenSize()
        {
            recorder.captureWidth = 1281;
            recorder.captureHeight = 721;
            recorder.Begin();

            Assert.AreEqual(6, plugin.Calls.Count);
            StringAssert.StartsWith("configure ", plugin.Calls[0]);
            Assert.AreEqual("camera headset_view", plugin.Calls[1]);
            Assert.AreEqual("enabled True", plugin.Calls[2]);
            StringAssert.StartsWith("report ", plugin.Calls[3]);
            StringAssert.StartsWith("begin ", plugin.Calls[4]);
            Assert.AreEqual("start 1280x720", plugin.Calls[5]);
            Assert.IsTrue(recorder.IsActive);
        }

        [Test]
        public void ApplicationKeyIsSentAsTheWholeAuthorizationValue()
        {
            string original = CognitiveStatics.ApplicationKey;
            try
            {
                CognitiveStatics.ApplicationKey = "APIKEY:DATA abc";
                recorder.Begin();

                StringAssert.EndsWith(" APIKEY:DATA abc", plugin.Calls[0]);
            }
            finally
            {
                CognitiveStatics.ApplicationKey = original;
            }
        }

        [Test]
        public void EvenRoundsDownAndKeepsAMinimum()
        {
            Assert.AreEqual(720, HeadsetViewRecorder.Even(720));
            Assert.AreEqual(720, HeadsetViewRecorder.Even(721));
            Assert.AreEqual(2, HeadsetViewRecorder.Even(1));
            Assert.AreEqual(2, HeadsetViewRecorder.Even(-5));
        }

        [Test]
        public void RefusedCaptureSetsThePropertyFalse()
        {
            plugin.StartResult = false;
            plugin.Refusal = "manifest_missing";
            recorder.Begin();

            Assert.AreEqual(false, recorder.EnabledPropertyValue);
        }

        [Test]
        public void PropertyTurnsTrueOnceCaptureRuns()
        {
            recorder.Begin();
            Assert.AreEqual(false, recorder.EnabledPropertyValue);

            plugin.Capturing = true;
            recorder.Tick(HeadsetViewRecorder.StatePollSeconds, hmd.transform);

            Assert.AreEqual(true, recorder.EnabledPropertyValue);
        }

        [Test]
        public void PropertyStaysTrueOnceCaptureHasRun()
        {
            recorder.Begin();
            plugin.Capturing = true;
            recorder.Tick(HeadsetViewRecorder.StatePollSeconds, hmd.transform);

            recorder.Pause(true);
            recorder.Tick(HeadsetViewRecorder.StatePollSeconds, hmd.transform);
            plugin.StartResult = false;
            recorder.Pause(false);
            recorder.End();

            Assert.AreEqual(true, recorder.EnabledPropertyValue);
        }

        [Test]
        public void PropertyStartsFalseInTheNextSession()
        {
            recorder.Begin();
            plugin.Capturing = true;
            recorder.Tick(HeadsetViewRecorder.StatePollSeconds, hmd.transform);
            recorder.End();

            plugin.Capturing = false;
            recorder.Begin();

            Assert.AreEqual(false, recorder.EnabledPropertyValue);
        }

        [Test]
        public void TurningOffStopsAndTurningOnStartsAgain()
        {
            recorder.Begin();
            plugin.Capturing = true;
            recorder.Tick(HeadsetViewRecorder.StatePollSeconds, hmd.transform);
            Assert.IsTrue(recorder.IsRecording);
            plugin.Calls.Clear();

            recorder.SetRecording(false);
            Assert.IsFalse(recorder.IsRecording);
            recorder.SetRecording(true);

            CollectionAssert.AreEqual(new[] { "enabled False", "enabled True", "start 1280x720" }, plugin.Calls);
        }

        [Test]
        public void OffBeforeTheSessionHoldsAtBegin()
        {
            recorder.SetRecording(false);
            Assert.IsEmpty(plugin.Calls);

            recorder.Begin();

            Assert.IsTrue(recorder.IsActive);
            Assert.AreEqual("enabled False", plugin.Calls[2]);
            Assert.IsFalse(plugin.Calls.Any(call => call.StartsWith("start ")));
        }

        [Test]
        public void OffHoldsAcrossAPause()
        {
            recorder.Begin();
            plugin.Capturing = true;
            recorder.SetRecording(false);
            plugin.Calls.Clear();

            recorder.Pause(true);
            recorder.Pause(false);

            Assert.IsFalse(plugin.Calls.Any(call => call.StartsWith("start ")));
        }

        [Test]
        public void StatusFollowsThePlugin()
        {
            recorder.Begin();
            plugin.Refusal = "consent_denied";
            recorder.Tick(HeadsetViewRecorder.StatePollSeconds, hmd.transform);

            Assert.IsFalse(recorder.IsRecording);
            Assert.AreEqual("consent_denied", recorder.RefusalReason);
        }

        [Test]
        public void PosesAreSentInBatchesOfSevenFloats()
        {
            recorder.Begin();
            recorder.Tick(0.01f, hmd.transform);
            recorder.Tick(0.01f, hmd.transform);
            Assert.IsEmpty(plugin.PoseBatches);

            recorder.Tick(HeadsetViewRecorder.PoseFlushSeconds, hmd.transform);

            Assert.AreEqual(1, plugin.PoseBatches.Count);
            Assert.AreEqual(3 * HeadsetViewRecorder.PoseFloats, plugin.PoseBatches[0].Length);
            CollectionAssert.AreEqual(new[] { 1f, 2f, 3f, 0f, 0f, 0f, 1f }, plugin.PoseBatches[0].Take(7).ToArray());
        }

        [Test]
        public void AFullBatchIsSentBeforeTheFlushInterval()
        {
            recorder.Begin();
            for (int i = 0; i < HeadsetViewRecorder.PoseBatchSize; i++)
            {
                recorder.Tick(0f, hmd.transform);
            }

            Assert.AreEqual(1, plugin.PoseBatches.Count);
            Assert.AreEqual(HeadsetViewRecorder.PoseBatchSize * HeadsetViewRecorder.PoseFloats, plugin.PoseBatches[0].Length);
        }

        [Test]
        public void PauseForTheConsentPromptKeepsTheRequest()
        {
            recorder.Begin();
            plugin.Refusal = "consent_pending";
            plugin.Calls.Clear();

            recorder.Pause(true);
            recorder.Pause(false);

            Assert.IsEmpty(plugin.Calls);
        }

        [Test]
        public void RealPauseStopsAndResumeAsksAgain()
        {
            recorder.Begin();
            plugin.Capturing = true;
            plugin.Calls.Clear();

            recorder.Pause(true);
            recorder.Pause(false);

            CollectionAssert.AreEqual(new[] { "stop", "start 1280x720" }, plugin.Calls);
        }

        [Test]
        public void EndSendsPosesEndsThenReportsAndKeepsCapturing()
        {
            recorder.Begin();
            string session = plugin.Calls[4].Substring("begin ".Length);
            recorder.Tick(0.01f, hmd.transform);
            plugin.Calls.Clear();

            recorder.End();

            CollectionAssert.AreEqual(new[] { "poses 1", "end " + session, "report " + session }, plugin.Calls);
            Assert.AreEqual(1, events.Count);
            Assert.AreEqual("c3d.headset_view.report", events[0].Key);
            Assert.AreEqual(4, events[0].Value["chunks_made"]);
            Assert.AreEqual(12, events[0].Value["frames_outside_session"]);
            Assert.IsFalse(recorder.IsActive);
        }

        [Test]
        public void ANewSessionReusesTheRunningCapture()
        {
            recorder.Begin();
            plugin.Capturing = true;
            recorder.End();
            plugin.Calls.Clear();

            recorder.Begin();

            Assert.AreEqual("enabled True", plugin.Calls[2]);
            StringAssert.StartsWith("begin ", plugin.Calls[4]);
            Assert.IsTrue(plugin.Capturing);
            Assert.IsFalse(plugin.Calls.Contains("stop"));
        }

        [Test]
        public void PauseAndQuitBetweenSessionsStopCapture()
        {
            recorder.Begin();
            plugin.Capturing = true;
            recorder.End();
            plugin.Calls.Clear();

            recorder.Pause(true);
            plugin.Capturing = true;
            recorder.Stop();

            CollectionAssert.AreEqual(new[] { "stop", "stop" }, plugin.Calls);
        }

        [Test]
        public void ANewSessionWithThePreferenceOffStopsTheRunningCapture()
        {
            recorder.Begin();
            plugin.Capturing = true;
            recorder.End();
            plugin.Calls.Clear();

            Cognitive3D_Preferences.Instance.RecordHeadsetView = false;
            recorder.Begin();

            CollectionAssert.AreEqual(new[] { "stop" }, plugin.Calls);
            Assert.IsFalse(recorder.IsRecording);
        }

        [Test]
        public void ARefusedSessionCannotBeTurnedOn()
        {
            recorder.Begin();
            plugin.Capturing = true;
            recorder.End();
            Cognitive3D_Preferences.Instance.RecordHeadsetView = false;
            recorder.Begin();
            plugin.Calls.Clear();

            recorder.SetRecording(true);

            Assert.IsEmpty(plugin.Calls);
            Assert.AreEqual(HeadsetViewRecorder.RefusedByPreference, recorder.RefusalReason);
        }

        [Test]
        public void ARefusedSessionDoesNotResumeAfterAPause()
        {
            recorder.Begin();
            plugin.Capturing = true;
            recorder.End();
            recorder.Pause(true);
            Cognitive3D_Preferences.Instance.RecordHeadsetView = false;
            recorder.Begin();
            plugin.Calls.Clear();

            recorder.Pause(false);

            Assert.IsEmpty(plugin.Calls);
        }

        [Test]
        public void AnAcceptedSessionClearsTheRefusal()
        {
            Cognitive3D_Preferences.Instance.RecordHeadsetView = false;
            recorder.Begin();
            Assert.AreEqual(HeadsetViewRecorder.RefusedByPreference, recorder.RefusalReason);

            Cognitive3D_Preferences.Instance.RecordHeadsetView = true;
            recorder.Begin();

            Assert.AreEqual(string.Empty, recorder.RefusalReason);
            Assert.AreEqual("start 1280x720", plugin.Calls.Last());
        }

        [Test]
        public void TheGapBeforeASessionIsNotReported()
        {
            recorder.Begin();

            int report = plugin.Calls.FindIndex(call => call.StartsWith("report "));
            int begin = plugin.Calls.FindIndex(call => call.StartsWith("begin "));
            Assert.IsTrue(report >= 0 && report < begin);
        }

        [Test]
        public void TurningOffBetweenSessionsStopsCapture()
        {
            recorder.Begin();
            plugin.Capturing = true;
            recorder.End();
            plugin.Calls.Clear();

            recorder.SetRecording(false);

            CollectionAssert.AreEqual(new[] { "enabled False" }, plugin.Calls);
            Assert.IsFalse(plugin.Capturing);
        }

        [Test]
        public void SceneChangesFollowTheTrackingScene()
        {
            recorder.Begin();
            plugin.Calls.Clear();

            recorder.SceneChanged(LoadSceneMode.Single, true, "scene-b", 3);
            recorder.SceneChanged(LoadSceneMode.Single, false, "scene-b", 3);
            recorder.SceneChanged(LoadSceneMode.Additive, false, "scene-b", 3);
            recorder.SceneChanged(LoadSceneMode.Additive, true, "scene-c", 1);

            CollectionAssert.AreEqual(new[] { "scene scene-b 3", "scene  0", "scene scene-c 1" }, plugin.Calls);
        }

        [Test]
        public void SceneChangesAfterTheSessionEndAreIgnored()
        {
            recorder.Begin();
            recorder.End();
            plugin.Calls.Clear();

            recorder.SceneChanged(LoadSceneMode.Single, true, "scene-b", 3);

            Assert.IsEmpty(plugin.Calls);
        }

        [Test]
        public void EndTwiceReportsOnce()
        {
            recorder.Begin();
            recorder.End();
            recorder.End();

            Assert.AreEqual(1, events.Count);
        }

        [Test]
        public void ReportKeepsAMalformedValueAsText()
        {
            var properties = HeadsetViewRecorder.ReportProperties("4,x", "consent_denied", new string('e', 300));

            Assert.AreEqual("4,x", properties["report"]);
            Assert.AreEqual("consent_denied", properties["refusal_reason"]);
            Assert.AreEqual(256, ((string)properties["last_error"]).Length);
            Assert.IsFalse(properties.ContainsKey("chunks_made"));
        }

        [Test]
        public void ManifestEntriesAreAddedOnce()
        {
            var manifest = new XmlDocument();
            manifest.LoadXml("<manifest xmlns:android=\"http://schemas.android.com/apk/res/android\"><application /></manifest>");

            HeadsetViewManifest.AddEntries(manifest);
            HeadsetViewManifest.AddEntries(manifest);

            Assert.AreEqual(2, manifest.DocumentElement.GetElementsByTagName("uses-permission").Count);
            Assert.AreEqual(1, manifest.DocumentElement.GetElementsByTagName("activity").Count);
            var service = (XmlElement)manifest.DocumentElement.GetElementsByTagName("service")[0];
            Assert.AreEqual("mediaProjection", service.GetAttribute("foregroundServiceType", "http://schemas.android.com/apk/res/android"));
            Assert.AreEqual(1, manifest.DocumentElement.GetElementsByTagName("service").Count);
        }

        [Test]
        public void ManifestEntriesAreRemovedWhenTheFeatureIsOff()
        {
            var manifest = new XmlDocument();
            manifest.LoadXml("<manifest xmlns:android=\"http://schemas.android.com/apk/res/android\"><uses-permission android:name=\"android.permission.INTERNET\" /><application><activity android:name=\"Main\" /></application></manifest>");

            HeadsetViewManifest.AddEntries(manifest);
            HeadsetViewManifest.RemoveEntries(manifest);

            Assert.AreEqual(1, manifest.DocumentElement.GetElementsByTagName("activity").Count);
            Assert.AreEqual(0, manifest.DocumentElement.GetElementsByTagName("service").Count);
        }

        [Test]
        public void TurningTheFeatureOffKeepsTheAppsOwnForegroundServicePermission()
        {
            var manifest = new XmlDocument();
            manifest.LoadXml("<manifest xmlns:android=\"http://schemas.android.com/apk/res/android\"><uses-permission android:name=\"android.permission.FOREGROUND_SERVICE\" /><application /></manifest>");

            HeadsetViewManifest.RemoveEntries(manifest);

            Assert.AreEqual(1, manifest.DocumentElement.GetElementsByTagName("uses-permission").Count);
        }

        [Test]
        public void ASecondRecorderLeavesTheFirstRecordersCaptureAlone()
        {
            recorder.Begin();
            plugin.Capturing = true;
            plugin.Calls.Clear();
            var second = new GameObject("second").AddComponent<HeadsetViewRecorder>();
            try
            {
                second.Begin();
                second.Release();
                second.Begin();

                Assert.IsEmpty(plugin.Calls);
                Assert.IsFalse(second.IsActive);
                Assert.IsTrue(plugin.Capturing);

                recorder.Release();
                CollectionAssert.Contains(plugin.Calls, "stop");
            }
            finally
            {
                Object.DestroyImmediate(second.gameObject);
            }
        }

        [Test]
        public void ATrackingSceneChangeWithoutALoadEventReachesThePlugin()
        {
            recorder.Begin();
            plugin.Calls.Clear();
            SetTrackingScene(new Cognitive3D_Preferences.SceneSettings("scene-a", "Assets/scene-a.unity") { SceneId = "scene-a", VersionNumber = 2 });

            recorder.Tick(HeadsetViewRecorder.StatePollSeconds, null);
            recorder.Tick(HeadsetViewRecorder.StatePollSeconds, null);

            CollectionAssert.AreEqual(new[] { "scene scene-a 2" }, plugin.Calls);
        }

        [Test]
        public void ALoadEventIsNotSentAgainByThePoll()
        {
            recorder.Begin();
            plugin.Calls.Clear();
            SetTrackingScene(new Cognitive3D_Preferences.SceneSettings("scene-b", "Assets/scene-b.unity") { SceneId = "scene-b", VersionNumber = 3 });

            recorder.SceneChanged(LoadSceneMode.Single, true, "scene-b", 3);
            recorder.Tick(HeadsetViewRecorder.StatePollSeconds, null);

            CollectionAssert.AreEqual(new[] { "scene scene-b 3" }, plugin.Calls);
        }

        [Test]
        public void ARecorderDestroyedDuringASessionEndsIt()
        {
            recorder.Begin();
            plugin.Calls.Clear();

            recorder.Release();

            Assert.IsFalse(recorder.IsActive);
            Assert.AreEqual(1, events.Count);
            Assert.IsTrue(plugin.Calls.Any(call => call.StartsWith("end ")));
        }

        [Test]
        public void AFailedPoseBatchDoesNotBreakTheNextOne()
        {
            recorder.Begin();
            plugin.ThrowOnPoses = true;
            for (int i = 0; i < HeadsetViewRecorder.PoseBatchSize - 1; i++) { recorder.Tick(0f, hmd.transform); }
            Assert.Throws<System.InvalidOperationException>(() => recorder.Tick(0f, hmd.transform));

            for (int i = 0; i < HeadsetViewRecorder.PoseBatchSize; i++) { recorder.Tick(0f, hmd.transform); }

            CollectionAssert.Contains(plugin.Calls, "poses " + HeadsetViewRecorder.PoseBatchSize);
        }

        [Test]
        public void PosesLeftByASessionThatEndedBadlyAreNotSentInTheNext()
        {
            recorder.Begin();
            recorder.Tick(0f, hmd.transform);
            recorder.Tick(0f, hmd.transform);
            plugin.ThrowOnIsCapturing = true;
            UnityEngine.TestTools.LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex("could not end"));
            recorder.End();
            plugin.ThrowOnIsCapturing = false;

            recorder.Begin();
            plugin.Calls.Clear();
            recorder.Tick(0f, hmd.transform);
            recorder.End();

            CollectionAssert.Contains(plugin.Calls, "poses 1");
        }

        static void SetTrackingScene(Cognitive3D_Preferences.SceneSettings scene)
        {
            typeof(Cognitive3D_Manager).GetProperty("TrackingScene").SetValue(null, scene);
        }

        [Test]
        public void ANextSessionSendsTrueAndNeverFalseWhileCaptureKeepsRunning()
        {
            StartCoreSession();
            recorder.Begin();
            plugin.Capturing = true;
            recorder.Tick(HeadsetViewRecorder.StatePollSeconds, hmd.transform);
            recorder.End();
            StartCoreSession();

            recorder.Begin();
            var sentAtBegin = PostedProperty();
            recorder.Tick(HeadsetViewRecorder.StatePollSeconds, hmd.transform);
            var sentWhileCapturing = PostedProperty();
            recorder.End();

            Assert.AreEqual(true, sentAtBegin);
            Assert.IsNull(sentWhileCapturing);
            Assert.IsNull(PostedProperty());
        }

        [Test]
        public void CaptureThatStartsBeforeTheFirstPollStillCountsAtTheEnd()
        {
            StartCoreSession();
            recorder.Begin();
            Assert.IsNull(PostedProperty());

            plugin.Capturing = true;
            recorder.End();

            Assert.AreEqual(true, PostedProperty());
        }

        [Test]
        public void ASessionWhereCaptureNeverRunsSendsFalseAtItsEnd()
        {
            StartCoreSession();
            recorder.Begin();
            recorder.Tick(HeadsetViewRecorder.StatePollSeconds, hmd.transform);
            Assert.IsNull(PostedProperty());

            recorder.End();

            Assert.AreEqual(false, PostedProperty());
        }

        [Test]
        public void ARefusedSessionSendsFalseAtOnce()
        {
            StartCoreSession();
            Cognitive3D_Preferences.Instance.RecordHeadsetView = false;

            recorder.Begin();

            Assert.AreEqual(false, PostedProperty());
        }

        static void StartCoreSession()
        {
            Cognitive3D.Serialization.SharedCore.Reset();
            typeof(Cognitive3D.Serialization.SharedCore).GetField("IsInitialized",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)
                .SetValue(null, true);
        }

        // the value of the property in the session's next post, as SharedCore would send it
        static object PostedProperty()
        {
            object value = null;
            foreach (var kvp in Cognitive3D.Serialization.SharedCore.GetNewSessionProperties(true))
            {
                if (kvp.Key == HeadsetViewRecorder.EnabledProperty) { value = kvp.Value; }
            }
            return value;
        }
    }
}
