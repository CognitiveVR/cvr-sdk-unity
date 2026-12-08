using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using Cognitive3D.Serialization;

namespace Cognitive3D.Tests
{
    public class SensorRecorderTests
    {
        const BindingFlags StaticMembers = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        float now;
        Func<float> originalClock;
        List<string> sensorPosts;
        List<KeyValuePair<string, float>> recordedEvents;

        [SetUp]
        public void SetUp()
        {
            now = 100f;
            originalClock = SensorRecorder.Clock;
            SensorRecorder.Clock = () => now;
            SensorRecorder.sensorData.Clear();

            SetManagerProperty("IsInitialized", true);
            SetManagerProperty("TrackingScene", new Cognitive3D_Preferences.SceneSettings("test scene", "Assets/test.unity"));

            sensorPosts = new List<string>();
            System.Action<string, string, bool> webPost = (type, body, cache) =>
            {
                if (type == "sensor") { sensorPosts.Add(body); }
            };
            SetSharedCoreField("SessionId", "test-session");
            SetSharedCoreField("DeviceId", "test-device");
            SetSharedCoreField("LobbyId", string.Empty);
            SetSharedCoreField("SensorThreshold", 1);
            SetSharedCoreField("WebPost", webPost);
            SetSharedCoreField("IsInitialized", true);

            recordedEvents = new List<KeyValuePair<string, float>>();
            SensorRecorder.OnNewSensorRecorded += OnNewSensorRecorded;
        }

        [TearDown]
        public void TearDown()
        {
            SensorRecorder.OnNewSensorRecorded -= OnNewSensorRecorded;
            SetSharedCoreField("IsInitialized", false);
            SetSharedCoreField("WebPost", null);
            typeof(SharedCore).GetMethod("ResetSensors", StaticMembers).Invoke(null, null);

            SetManagerProperty("TrackingScene", null);
            SetManagerProperty("IsInitialized", false);

            SensorRecorder.sensorData.Clear();
            SensorRecorder.Clock = originalClock;
        }

        void OnNewSensorRecorded(string sensorName, float sensorValue, double time)
        {
            recordedEvents.Add(new KeyValuePair<string, float>(sensorName, sensorValue));
        }

        static void SetManagerProperty(string name, object value)
        {
            typeof(Cognitive3D_Manager).GetProperty(name, StaticMembers).SetValue(null, value);
        }

        static void SetSharedCoreField(string name, object value)
        {
            typeof(SharedCore).GetField(name, StaticMembers).SetValue(null, value);
        }

        int PostsFor(string sensorName)
        {
            int count = 0;
            foreach (var post in sensorPosts)
            {
                if (post.Contains("\"name\":\"" + sensorName + "\"")) { count++; }
            }
            return count;
        }

        [Test]
        public void FirstValue_IsSent()
        {
            SensorRecorder.RecordDataPoint("first", 1f);

            Assert.AreEqual(1, PostsFor("first"));
        }

        [Test]
        public void SensorRecordedOnce_IsSentOnceAndRaisesOneEvent()
        {
            SensorRecorder.RecordDataPoint("once", 0.5f);

            Assert.AreEqual(1, sensorPosts.Count);
            Assert.AreEqual(1, PostsFor("once"));
            Assert.AreEqual(1, recordedEvents.Count);
            Assert.AreEqual(0.5f, recordedEvents[0].Value);
        }

        [Test]
        public void DoubleOverload_FirstValue_IsSent()
        {
            SensorRecorder.RecordDataPoint("double", 2.0);

            Assert.AreEqual(1, PostsFor("double"));
        }

        [Test]
        public void SteadyValue_IsResentOnlyByKeepAlive()
        {
            SensorRecorder.RecordDataPoint("steady", 0.5f);
            now += 1f;
            SensorRecorder.RecordDataPoint("steady", 0.5f);
            Assert.AreEqual(1, PostsFor("steady"));

            now += 1.1f;
            SensorRecorder.RecordDataPoint("steady", 0.5f);
            Assert.AreEqual(2, PostsFor("steady"));
        }

        [Test]
        public void PreDeclaredSensor_InitialValueIsNotSent_FirstRecordedValueIs()
        {
            SensorRecorder.InitializeSensor("declared", 1, float.MaxValue);
            Assert.AreEqual(0, PostsFor("declared"));

            SensorRecorder.RecordDataPoint("declared", 3f);

            Assert.AreEqual(1, PostsFor("declared"));
            Assert.AreEqual(2, recordedEvents.Count);
            Assert.AreEqual(float.MaxValue, recordedEvents[0].Value);
            Assert.AreEqual(3f, recordedEvents[1].Value);
        }

        [Test]
        public void PreDeclaredSensor_FirstValueEqualToInitialValue_IsSent()
        {
            SensorRecorder.InitializeSensor("declaredZero", 10, 0f);

            SensorRecorder.RecordDataPoint("declaredZero", 0f);

            Assert.AreEqual(1, PostsFor("declaredZero"));
        }

        [Test]
        public void ChangingValues_AreAllSent_WithNoRateLimit()
        {
            SensorRecorder.RecordDataPoint("fast", 1f);
            now = 100.01f;
            SensorRecorder.RecordDataPoint("fast", 2f);
            now = 100.02f;
            SensorRecorder.RecordDataPoint("fast", 3f);

            Assert.AreEqual(3, PostsFor("fast"));
        }

        [Test]
        public void TimestampOverload_ChangingValues_AreAllSent()
        {
            double unixTimestamp = 1796688039.0;
            SensorRecorder.InitializeSensor("stamped", 10, float.MaxValue);
            SensorRecorder.RecordDataPoint("stamped", 1f, unixTimestamp);
            now = 100.01f;
            SensorRecorder.RecordDataPoint("stamped", 2f, unixTimestamp + 0.01);

            Assert.AreEqual(2, PostsFor("stamped"));
        }

        [Test]
        public void DeclaredRate_DoesNotLimitSending()
        {
            SensorRecorder.InitializeSensor("declaredRate", 1);
            SensorRecorder.RecordDataPoint("declaredRate", 1f);
            now = 100.1f;
            SensorRecorder.RecordDataPoint("declaredRate", 2f);

            Assert.AreEqual(2, PostsFor("declaredRate"));
        }
    }
}
