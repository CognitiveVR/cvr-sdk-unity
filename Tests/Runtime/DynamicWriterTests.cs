using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Cognitive3D.Serialization;

namespace Cognitive3D.Tests
{
    public class DynamicWriterTests
    {
        const int Threshold = 4;

        GameObject managerObject;
        List<string> dynamicPosts;
        List<string> loggedExceptions;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            loggedExceptions = new List<string>();
            Application.logMessageReceived += RecordException;

            managerObject = new GameObject("Cognitive3D_Manager");
            managerObject.SetActive(false);
            managerObject.AddComponent<Cognitive3D_Manager>().BeginSessionAutomatically = false;
            managerObject.SetActive(true);

            dynamicPosts = new List<string>();
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            SharedCore.Reset();
            Object.Destroy(managerObject);
            yield return null;
            Application.logMessageReceived -= RecordException;
            LogAssert.ignoreFailingMessages = false;
        }

        void RecordException(string condition, string stackTrace, LogType type)
        {
            if (type == LogType.Exception) { loggedExceptions.Add(condition); }
        }

        void BeginSession(string sessionId)
        {
            LogAssert.ignoreFailingMessages = true;
            SharedCore.InitializeSettings(sessionId, 100, 100, 100, Threshold, 100, 100, 1000, "test-device",
                (type, body, cache) => { if (type == "dynamic") { dynamicPosts.Add(body); } },
                message => { }, "test-hmd");
        }

        static void WriteSnapshot(int i)
        {
            var data = new DynamicData("object" + i, "object" + i, "mesh", Vector3.zero, Quaternion.identity, 0, 0, 0, "", "", false);
            SharedCore.WriteDynamic(data, null, false, 2000 + i);
        }

        static IEnumerator WriteSnapshots(int snapshotCount, int perFrame)
        {
            for (int i = 0; i < snapshotCount; i++)
            {
                WriteSnapshot(i);
                if ((i + 1) % perFrame == 0) { yield return null; }
            }
        }

        IEnumerator WaitForWriter()
        {
            for (int frame = 0; frame < 60; frame++) { yield return null; }
            SharedCore.Flush(false);
        }

        void AssertEachSnapshotPostedOnce(int snapshotCount, int perFrame)
        {
            var postedIds = dynamicPosts
                .SelectMany(body => Regex.Matches(body, "\"id\":\"(object\\d+)\"").Cast<Match>())
                .Select(match => match.Groups[1].Value)
                .ToList();
            var parts = dynamicPosts.Select(body => Regex.Match(body, "\"part\":(\\d+)").Groups[1].Value);
            var duplicated = Enumerable.Range(0, snapshotCount).Count(i => postedIds.Count(id => id == "object" + i) > 1);
            var missing = Enumerable.Range(0, snapshotCount).Count(i => !postedIds.Contains("object" + i));
            string report = "snapshots: " + snapshotCount + ", per frame: " + perFrame + ", duplicated: " + duplicated + ", missing: " + missing + ", posts: " + dynamicPosts.Count + ", parts: [" + string.Join(",", parts) + "], ids: ["
                + string.Join(",", postedIds) + "], logged exceptions: " + loggedExceptions.Count;

            Debug.Log("[DynamicWriterTests] " + report);
            for (int i = 0; i < snapshotCount; i++)
            {
                Assert.AreEqual(1, postedIds.Count(id => id == "object" + i), "object" + i + " should be posted once. " + report);
            }
        }

        [UnityTest]
        public IEnumerator OneSession_PostsEachSnapshotOnce([Values(5, 13, 41)] int snapshotCount, [Values(1, 1000)] int perFrame)
        {
            BeginSession("session-1");
            yield return WriteSnapshots(snapshotCount, perFrame);
            yield return WaitForWriter();
            AssertEachSnapshotPostedOnce(snapshotCount, perFrame);
        }

        [UnityTest]
        public IEnumerator SecondSessionInOneRun_PostsEachSnapshotOnce([Values(5, 13, 41)] int snapshotCount, [Values(1, 1000)] int perFrame)
        {
            BeginSession("session-1");
            yield return null;
            SharedCore.Reset();
            BeginSession("session-2");
            yield return null;

            yield return WriteSnapshots(snapshotCount, perFrame);
            yield return WaitForWriter();
            AssertEachSnapshotPostedOnce(snapshotCount, perFrame);
        }
    }
}
