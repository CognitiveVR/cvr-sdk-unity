using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using Cognitive3D.Components;
using Cognitive3D.Serialization;

namespace Cognitive3D.Tests
{
    public class RoomSizeTests
    {
        const BindingFlags StaticMembers = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        const BindingFlags InstanceMembers = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        GameObject host;
        RoomSize roomSize;
        RoomSize.RoomSizeReader originalReader;
        List<string> sensorPosts;
        bool boundaryKnown;
        Vector3 boundarySize;
        int sessionBeginCalls;

        [SetUp]
        public void SetUp()
        {
            originalReader = RoomSize.ReadRoomSize;
            RoomSize.ReadRoomSize = ReadTestRoomSize;
            boundaryKnown = true;
            boundarySize = new Vector3(2f, 0f, 0.593f);
            sensorPosts = new List<string>();

            SetManagerProperty("TrackingScene", new Cognitive3D_Preferences.SceneSettings("test scene", "Assets/test.unity"));

            host = new GameObject("RoomSizeTests");
            roomSize = host.AddComponent<RoomSize>();
        }

        [TearDown]
        public void TearDown()
        {
            if (sessionBeginCalls > 0) { EndSession(); }
            Object.DestroyImmediate(host);

            SetManagerProperty("TrackingScene", null);
            RoomSize.ReadRoomSize = originalReader;
        }

        bool ReadTestRoomSize(ref Vector3 size)
        {
            if (!boundaryKnown) { return false; }
            size = boundarySize;
            return true;
        }

        static void SetManagerProperty(string name, object value)
        {
            typeof(Cognitive3D_Manager).GetProperty(name, StaticMembers).SetValue(null, value);
        }

        static void SetSharedCoreField(string name, object value)
        {
            typeof(SharedCore).GetField(name, StaticMembers).SetValue(null, value);
        }

        void BeginSession()
        {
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
            SetManagerProperty("IsInitialized", true);

            CallOnSessionBegin();
        }

        void CallOnSessionBegin()
        {
            sessionBeginCalls++;
            typeof(RoomSize).GetMethod("OnSessionBegin", InstanceMembers).Invoke(roomSize, null);
        }

        void EndSession()
        {
            var onPreSessionEnd = typeof(RoomSize).GetMethod("Cognitive3D_Manager_OnPreSessionEnd", InstanceMembers);
            for (; sessionBeginCalls > 0; sessionBeginCalls--)
            {
                onPreSessionEnd.Invoke(roomSize, null);
            }

            SetManagerProperty("IsInitialized", false);
            SharedCore.Reset();
            SensorRecorder.sensorData.Clear();
        }

        int RoomSizePosts()
        {
            int count = 0;
            foreach (var post in sensorPosts)
            {
                if (post.Contains("\"name\":\"RoomSize\"")) { count++; }
            }
            return count;
        }

        static object SessionProperty(string key)
        {
            foreach (var kvp in SharedCore.GetAllSessionProperties(false))
            {
                if (kvp.Key == key) { return kvp.Value; }
            }
            return null;
        }

        [Test]
        public void FirstSession_RecordsRoomSizeOnce()
        {
            BeginSession();

            Assert.AreEqual(1, RoomSizePosts());
            Assert.AreEqual(boundarySize.x * boundarySize.z, (float)SessionProperty("c3d.roomsizeMeters"));
        }

        [Test]
        public void SecondSessionInOneRun_SameBoundary_RecordsRoomSizeAgain()
        {
            BeginSession();
            EndSession();
            sensorPosts.Clear();

            BeginSession();

            Assert.AreEqual(1, RoomSizePosts());
            Assert.AreEqual(boundarySize.x * boundarySize.z, (float)SessionProperty("c3d.roomsizeMeters"));
            Assert.AreEqual("2.0 x 0.6", SessionProperty("c3d.roomsizeDescriptionMeters"));
        }

        [Test]
        public void SecondSessionInOneRun_BoundaryUnknown_DoesNotReportPreviousSessionsSize()
        {
            BeginSession();
            EndSession();
            sensorPosts.Clear();
            boundaryKnown = false;

            BeginSession();

            Assert.AreEqual(0, RoomSizePosts());
            Assert.AreEqual(0f, (float)SessionProperty("c3d.roomsizeMeters"));
        }

        [Test]
        public void ReenabledDuringSession_BoundaryUnknown_KeepsSessionsRoomSize()
        {
            BeginSession();
            boundaryKnown = false;

            CallOnSessionBegin();

            Assert.AreEqual(1, RoomSizePosts());
            Assert.AreEqual(boundarySize.x * boundarySize.z, (float)SessionProperty("c3d.roomsizeMeters"));
        }
    }
}
