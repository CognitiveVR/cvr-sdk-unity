using System.Collections.Generic;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.TestTools;

namespace Cognitive3D.Tests
{
    // Drives NetworkManager's cache upload response handling against a real DualFileCache in a temporary folder.
    // The urls are never requested: the tests hand the callback a response code directly.
    public class CacheUploadTests
    {
        const BindingFlags StaticMembers = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        const BindingFlags InstanceMembers = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        const string OlderUrl = "http://127.0.0.1:9/v0/events/older-scene?version=1";
        const string NewerUrl = "http://127.0.0.1:9/v0/events/stale-scene?version=4";

        string cacheDirectory;
        DualFileCache cache;
        GameObject host;
        NetworkManager network;
        System.Func<UnityWebRequest, bool> originalDashboardCheck;
        bool answeredByDashboard;

        [SetUp]
        public void SetUp()
        {
            cacheDirectory = Path.Combine(Path.GetTempPath(), "c3d-cache-upload-tests-" + System.Guid.NewGuid().ToString("N")) + Path.DirectorySeparatorChar;
            cache = new DualFileCache(cacheDirectory);
            cache.WriteContent(OlderUrl, "{\"older\":true}");
            cache.WriteContent(NewerUrl, "{\"newer\":true}");

            host = new GameObject("CacheUploadTests");
            network = host.AddComponent<NetworkManager>();
            network.runtimeCache = cache;
            typeof(NetworkManager).GetField("instance", StaticMembers).SetValue(null, network);

            answeredByDashboard = true;
            originalDashboardCheck = NetworkManager.IsDashboardResponse;
            NetworkManager.IsDashboardResponse = www => answeredByDashboard;
        }

        [TearDown]
        public void TearDown()
        {
            NetworkManager.IsDashboardResponse = originalDashboardCheck;
            network.runtimeCache = null;
            NetworkManager.isuploadingfromcache = false;
            typeof(NetworkManager).GetField("instance", StaticMembers).SetValue(null, null);
            Object.DestroyImmediate(host);
            cache.Close();
            Directory.Delete(cacheDirectory, true);
        }

        string NextCachedUrl()
        {
            string url = string.Empty;
            string body = string.Empty;
            bool sendAsBytes = false;
            return cache.PeekContent(ref url, ref body, ref sendAsBytes) ? url : null;
        }

        void CachedUploadAnswers(int responseCode)
        {
            string url = string.Empty;
            string body = string.Empty;
            bool sendAsBytes = false;
            Assert.IsTrue(cache.PeekContent(ref url, ref body, ref sendAsBytes));

            typeof(NetworkManager).GetField("CacheRequest", InstanceMembers).SetValue(network, new UnityWebRequest(url));
            NetworkManager.isuploadingfromcache = true;
            typeof(NetworkManager).GetMethod("CACHEDResponseCallback", InstanceMembers)
                .Invoke(network, new object[] { url, body, responseCode, string.Empty, string.Empty });
        }

        [Test]
        public void Accepted_RemovesTheUpload()
        {
            Assert.AreEqual(NewerUrl, NextCachedUrl());
            CachedUploadAnswers(200);
            Assert.AreEqual(OlderUrl, NextCachedUrl());
        }

        [TestCase(400)]
        [TestCase(404)]
        [TestCase(410)]
        [TestCase(413)]
        [TestCase(422)]
        public void RejectedForGood_RemovesTheUploadSoTheNextOneCanGo(int responseCode)
        {
            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex(responseCode.ToString()));
            Assert.AreEqual(NewerUrl, NextCachedUrl());
            CachedUploadAnswers(responseCode);
            Assert.AreEqual(OlderUrl, NextCachedUrl(), "the rejected upload is still first in the cache and blocks the one behind it");
            Assert.AreEqual(1, cache.NumberOfBatches());
        }

        [Test]
        public void DroppedCodesAreExactlyThese()
        {
            CollectionAssert.AreEquivalent(new[] { 400, 404, 410, 413, 422 }, NetworkManager.PermanentRejectionCodes);
        }

        [Test]
        public void DashboardHeader_IsWhatTellsTheDashboardApart()
        {
            Assert.IsTrue(NetworkManager.HasDashboardHeader(new Dictionary<string, string> { { "cvr-request-time", "1734550000" } }));
            Assert.IsFalse(NetworkManager.HasDashboardHeader(new Dictionary<string, string> { { "Content-Type", "text/html" } }));
            Assert.IsFalse(NetworkManager.HasDashboardHeader(new Dictionary<string, string>()));
            Assert.IsFalse(NetworkManager.HasDashboardHeader(null));
        }

        [Test]
        public void UnansweredRequest_IsNotFromTheDashboard()
        {
            using (var request = new UnityWebRequest(NewerUrl))
            {
                Assert.IsFalse(originalDashboardCheck(request));
            }
        }

        [TestCase(400)]
        [TestCase(404)]
        public void RejectedByAnotherServer_KeepsTheUpload(int responseCode)
        {
            answeredByDashboard = false;
            CachedUploadAnswers(responseCode);
            Assert.AreEqual(NewerUrl, NextCachedUrl());
            Assert.AreEqual(2, cache.NumberOfBatches());
        }

        [TestCase(0)]
        [TestCase(307)]
        [TestCase(401)]
        [TestCase(403)]
        [TestCase(408)]
        [TestCase(429)]
        [TestCase(500)]
        [TestCase(409)]
        [TestCase(503)]
        public void FailedForNow_KeepsTheUploadForTheNextTry(int responseCode)
        {
            CachedUploadAnswers(responseCode);
            Assert.AreEqual(NewerUrl, NextCachedUrl());
            Assert.AreEqual(2, cache.NumberOfBatches());
            Assert.IsFalse(NetworkManager.isuploadingfromcache);
        }
    }
}
