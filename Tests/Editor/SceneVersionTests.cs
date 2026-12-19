using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Cognitive3D.Tests
{
    // Each test stores a scene uploaded to one project at version 4, then hands the editor the
    // scene list that the developer key's project returns. VersionNumber is what a build sends as ?version=.
    // Every test runs with EditorCore.ReplaceMissingSceneVersion on and off.
    [TestFixture(true)]
    [TestFixture(false)]
    public class SceneVersionTests
    {
        readonly bool replaceMissingVersion;
        bool originalReplaceMissingVersion;

        public SceneVersionTests(bool replaceMissingVersion)
        {
            this.replaceMissingVersion = replaceMissingVersion;
        }

        const BindingFlags StaticMembers = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        static readonly FieldInfo PreferencesField = typeof(Cognitive3D_Preferences).GetField("instance", StaticMembers);

        const string SceneId = "0b6f3c1e-2d4a-4f5b-8c7d-9e0f1a2b3c4d";
        const int StoredVersionNumber = 4;
        const int StoredVersionId = 900;
        const string StoredBackendSceneId = "p100-0b6f3c1e-2d4a-4f5b-8c7d-9e0f1a2b3c4d";

        Cognitive3D_Preferences originalPreferences;
        Cognitive3D_Preferences testPreferences;
        Cognitive3D_Preferences.SceneSettings scene;

        [SetUp]
        public void SetUp()
        {
            // an in-memory preferences object, so saving assets never writes test data into the project's preferences asset
            originalPreferences = PreferencesField.GetValue(null) as Cognitive3D_Preferences;
            testPreferences = ScriptableObject.CreateInstance<Cognitive3D_Preferences>();
            // nothing here should reach a server; this keeps an accidental request off the real gateway
            testPreferences.Gateway = "127.0.0.1:9";
            PreferencesField.SetValue(null, testPreferences);
            scene = new Cognitive3D_Preferences.SceneSettings(SceneId, StoredVersionNumber, "Stale Scene", SceneManager.GetActiveScene().path)
            {
                VersionId = StoredVersionId,
                backendSceneId = StoredBackendSceneId
            };
            Cognitive3D_Preferences.Instance.sceneSettings = new List<Cognitive3D_Preferences.SceneSettings> { scene };
            originalReplaceMissingVersion = EditorCore.ReplaceMissingSceneVersion;
            EditorCore.ReplaceMissingSceneVersion = replaceMissingVersion;
        }

        [TearDown]
        public void TearDown()
        {
            EditorCore.ReplaceMissingSceneVersion = originalReplaceMissingVersion;
            PreferencesField.SetValue(null, originalPreferences);
            Object.DestroyImmediate(testPreferences);
        }

        static string SceneList(string sdkFacingId, params int[] versionNumbers)
        {
            var versions = new List<string>();
            foreach (var number in versionNumbers)
            {
                versions.Add("{\"id\":" + (5000 + number) + ",\"versionNumber\":" + number + "}");
            }
            return "[{\"id\":\"p200-" + sdkFacingId + "\",\"sdkFacingId\":\"" + sdkFacingId + "\",\"versions\":[" + string.Join(",", versions) + "]}]";
        }

        const string OtherScenesOnly = "[{\"id\":\"p200-other\",\"sdkFacingId\":\"other\",\"versions\":[{\"id\":7,\"versionNumber\":1}]}]";

        // Scene Manager window, when it opens: EditorCore.UpdateExistingSceneVersions
        static void SceneManagerOpens(string sceneList)
        {
            EditorCore.ApplyExistingSceneVersions(sceneList);
        }

        // Scene Manager after an upload and the preferences inspector: EditorCore.RefreshAllScenesVersion
        static void AllScenesRefresh(string sceneList)
        {
            typeof(EditorCore).GetMethod("GetAllScenesVersionResponse", StaticMembers)
                .Invoke(null, new object[] { 200, null, sceneList });
        }

        // Uploads, dynamic objects and project validation: EditorCore.RefreshSceneVersion
        static void CurrentSceneRefresh(string sceneList)
        {
            EditorCore.GetSceneVersionResponse(200, null, sceneList);
        }

        void ExpectNotUploaded()
        {
            Assert.AreEqual(1, scene.VersionNumber, "a build would still send ?version=" + scene.VersionNumber);
            Assert.AreEqual(0, scene.VersionId);
            Assert.IsEmpty(scene.backendSceneId);
            Assert.AreEqual(SceneId, scene.SceneId);
        }

        // Replacing resets to version 1; otherwise the stored version stays and only the upload ids are cleared.
        void ExpectSceneMissing(int storedVersionNumber)
        {
            if (replaceMissingVersion)
            {
                ExpectNotUploaded();
                return;
            }
            Assert.AreEqual(storedVersionNumber, scene.VersionNumber);
            Assert.AreEqual(0, scene.VersionId);
            Assert.IsEmpty(scene.backendSceneId);
            Assert.AreEqual(SceneId, scene.SceneId);
        }

        // Replacing resets to version 1; otherwise nothing changes, as before the switch existed.
        void ExpectNotUploadedOrUnchanged()
        {
            if (replaceMissingVersion)
            {
                ExpectNotUploaded();
                return;
            }
            Assert.AreEqual(StoredVersionNumber, scene.VersionNumber);
            Assert.AreEqual(StoredVersionId, scene.VersionId);
            Assert.AreEqual(StoredBackendSceneId, scene.backendSceneId);
        }

        void ExpectVersion(int versionNumber)
        {
            Assert.AreEqual(versionNumber, scene.VersionNumber, "a build would send ?version=" + scene.VersionNumber);
            Assert.AreEqual(5000 + versionNumber, scene.VersionId);
            Assert.AreEqual("p200-" + SceneId, scene.backendSceneId);
        }

        // Project switch, copied preferences or a hand-edited scene id: the key's project has no such scene.

        [Test]
        public void SceneMissingFromProject_SceneManagerOpens_ClearsOrKeepsVersion()
        {
            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("Stale Scene"));
            SceneManagerOpens(OtherScenesOnly);
            ExpectSceneMissing(StoredVersionNumber);
        }

        [Test]
        public void SceneMissingFromProject_AllScenesRefresh_ClearsOrKeepsVersion()
        {
            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("Stale Scene"));
            AllScenesRefresh(OtherScenesOnly);
            ExpectSceneMissing(StoredVersionNumber);
        }

        [Test]
        public void SceneMissingFromProject_CurrentSceneRefresh_ClearsOrKeepsVersion()
        {
            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("Stale Scene"));
            CurrentSceneRefresh(OtherScenesOnly);
            ExpectNotUploadedOrUnchanged();
        }

        [Test]
        public void ProjectWithNoScenes_AllScenesRefresh_ClearsOrKeepsVersion()
        {
            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("Stale Scene"));
            AllScenesRefresh("[]");
            ExpectSceneMissing(StoredVersionNumber);
        }

        // Preferences copied or edited by hand can carry a version without the ids an upload stores.
        [TestCase(4)]
        [TestCase(0)]
        public void HandEditedVersionOnly_SceneMissingFromProject_ClearsOrKeepsVersion(int versionNumber)
        {
            scene.VersionNumber = versionNumber;
            scene.VersionId = 0;
            scene.backendSceneId = string.Empty;
            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("Stale Scene"));
            SceneManagerOpens(OtherScenesOnly);
            ExpectSceneMissing(versionNumber);
        }

        // An exported scene before its first upload already holds version 1, so there is nothing to reset or warn about.
        [Test]
        public void ExportedNotYetUploaded_IsLeftAlone()
        {
            scene.VersionNumber = 1;
            scene.VersionId = 0;
            scene.backendSceneId = string.Empty;

            SceneManagerOpens(OtherScenesOnly);
            AllScenesRefresh(OtherScenesOnly);
            CurrentSceneRefresh(OtherScenesOnly);

            ExpectNotUploaded();
            LogAssert.NoUnexpectedReceived();
        }

        // The scene is in the project, but not at the stored version: a deleted version, a version from
        // another project, or the stub scene the backend makes when sessions arrive for an unknown scene.

        [Test]
        public void StoredVersionMissing_SceneManagerOpens_UsesLatestOrKeepsVersion()
        {
            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("Stale Scene"));
            SceneManagerOpens(SceneList(SceneId, 1));
            if (replaceMissingVersion)
            {
                ExpectVersion(1);
                return;
            }
            Assert.AreEqual(StoredVersionNumber, scene.VersionNumber);
            Assert.AreEqual(StoredVersionId, scene.VersionId);
            Assert.AreEqual(StoredBackendSceneId, scene.backendSceneId);
        }

        [Test]
        public void StoredVersionMissing_AllScenesRefresh_UsesLatestVersion()
        {
            AllScenesRefresh(SceneList(SceneId, 1));
            ExpectVersion(1);
        }

        [Test]
        public void StoredVersionMissing_CurrentSceneRefresh_UsesLatestVersion()
        {
            CurrentSceneRefresh(SceneList(SceneId, 1));
            ExpectVersion(1);
        }

        [Test]
        public void SceneWithNoVersions_SceneManagerOpens_ClearsOrKeepsVersion()
        {
            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("Stale Scene"));
            SceneManagerOpens(SceneList(SceneId));
            ExpectNotUploadedOrUnchanged();
        }

        [Test]
        public void SceneWithNoVersions_AllScenesRefresh_ClearsOrKeepsVersion()
        {
            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("Stale Scene"));
            AllScenesRefresh(SceneList(SceneId));
            ExpectNotUploadedOrUnchanged();
        }

        // Working projects keep what they have today.

        [Test]
        public void StoredVersionPresent_SceneManagerOpens_KeepsStoredVersion()
        {
            SceneManagerOpens(SceneList(SceneId, 1, 2, 3, 4, 5));
            ExpectVersion(StoredVersionNumber);
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void StoredVersionPresent_AllScenesRefresh_MovesToLatestVersion()
        {
            AllScenesRefresh(SceneList(SceneId, 1, 2, 3, 4, 5));
            ExpectVersion(5);
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void SwitchDefaultsToKeep()
        {
            Assert.IsFalse(originalReplaceMissingVersion);
        }

        [Test]
        public void SceneNeverUploaded_IsLeftAlone()
        {
            scene.SceneId = string.Empty;
            scene.VersionNumber = 0;
            scene.VersionId = 0;
            scene.backendSceneId = string.Empty;

            SceneManagerOpens(OtherScenesOnly);
            AllScenesRefresh(OtherScenesOnly);
            CurrentSceneRefresh(OtherScenesOnly);

            Assert.IsEmpty(scene.SceneId);
            Assert.AreEqual(0, scene.VersionNumber);
            Assert.AreEqual(0, scene.VersionId);
            LogAssert.NoUnexpectedReceived();
        }

        // Only the application key changed: the editor reads scenes with the developer key, so it sees the
        // developer key's project and has nothing to compare the application key's project with.
        [Test]
        public void ApplicationKeySwappedAlone_IsNotSeenByTheEditor()
        {
            testPreferences.ApplicationKey = "application-key-of-another-project";
            AllScenesRefresh(SceneList(SceneId, 1, 2, 3, 4));
            ExpectVersion(StoredVersionNumber);
        }
    }
}
