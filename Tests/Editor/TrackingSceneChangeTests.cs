using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Cognitive3D.Serialization;

namespace Cognitive3D.Tests
{
    public class TrackingSceneChangeTests
    {
        const BindingFlags StaticMembers = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        const BindingFlags InstanceMembers = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        const string TempFolder = "Assets/Cognitive3DTrackingSceneTests";

        Cognitive3D_Preferences.SceneSettings settingsA;
        Cognitive3D_Preferences.SceneSettings settingsB;
        Scene sceneA;
        Scene sceneB;
        Cognitive3D_Manager manager;
        List<string> nativeCalls;
        List<Action> endOfFrame;
        Action<string, int, string, string> originalNative;

        [SetUp]
        public void SetUp()
        {
            AssetDatabase.CreateFolder("Assets", "Cognitive3DTrackingSceneTests");
            sceneA = NewSavedScene("A");
            sceneB = NewSavedScene("B");
            settingsA = new Cognitive3D_Preferences.SceneSettings("scene-a", 1, "A", sceneA.path);
            settingsB = new Cognitive3D_Preferences.SceneSettings("scene-b", 2, "B", sceneB.path);
            Cognitive3D_Preferences.Instance.sceneSettings.Add(settingsA);
            Cognitive3D_Preferences.Instance.sceneSettings.Add(settingsB);

            Action<string, string, bool> webPost = (type, body, cache) => { };
            SetSharedCoreField("SessionId", "test-session");
            SetSharedCoreField("DeviceId", "test-device");
            SetSharedCoreField("LobbyId", string.Empty);
            SetSharedCoreField("WebPost", webPost);
            SetSharedCoreField("IsInitialized", true);
            SetManagerProperty("IsInitialized", true);

            manager = new GameObject("TrackingSceneChangeTests").AddComponent<Cognitive3D_Manager>();
            endOfFrame = new List<Action>();
            manager.runAtEndOfFrame = endOfFrame.Add;

            nativeCalls = new List<string>();
            originalNative = AndroidPlugin.NativeTrackingSceneChanged;
            AndroidPlugin.NativeTrackingSceneChanged = (id, version, eventUrl, gazeUrl) => nativeCalls.Add(id + " " + version);
            Cognitive3D_Manager.OnTrackingSceneChanged += AndroidPlugin.TrackingSceneChanged;
        }

        [TearDown]
        public void TearDown()
        {
            Cognitive3D_Manager.OnTrackingSceneChanged -= AndroidPlugin.TrackingSceneChanged;
            AndroidPlugin.NativeTrackingSceneChanged = originalNative;
            SetManagerProperty("TrackingScene", null);
            SetManagerProperty("IsInitialized", false);
            UnityEngine.Object.DestroyImmediate(manager.gameObject);
            SharedCore.Reset();
            Cognitive3D_Manager.ForceWriteSessionMetadata = false;

            Cognitive3D_Preferences.Instance.sceneSettings.Remove(settingsA);
            Cognitive3D_Preferences.Instance.sceneSettings.Remove(settingsB);
            if (sceneA.isLoaded) { EditorSceneManager.CloseScene(sceneA, true); }
            if (sceneB.isLoaded) { EditorSceneManager.CloseScene(sceneB, true); }
            AssetDatabase.DeleteAsset(TempFolder);
        }

        // NewScene cannot add a scene beside an unsaved untitled one, so an empty scene file is written and opened additively
        static Scene NewSavedScene(string name)
        {
            string path = TempFolder + "/" + name + ".unity";
            System.IO.File.WriteAllText(path, "%YAML 1.1\n%TAG !u! tag:unity3d.com,2011:\n");
            AssetDatabase.ImportAsset(path);
            return EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
        }

        static void SetManagerProperty(string name, object value)
        {
            typeof(Cognitive3D_Manager).GetProperty(name, StaticMembers).SetValue(null, value);
        }

        static void SetSharedCoreField(string name, object value)
        {
            typeof(SharedCore).GetField(name, StaticMembers).SetValue(null, value);
        }

        void TrackScenes(params Scene[] scenesTopFirst)
        {
            var sceneList = (List<Scene>)typeof(Cognitive3D_Manager).GetField("sceneList", InstanceMembers).GetValue(manager);
            sceneList.Clear();
            sceneList.AddRange(scenesTopFirst);
            Cognitive3D_Manager.SetTrackingSceneByPath(scenesTopFirst[0].path);
            nativeCalls.Clear();
        }

        void Unload(Scene scene)
        {
            typeof(Cognitive3D_Manager).GetMethod("SceneManager_SceneUnloaded", InstanceMembers).Invoke(manager, new object[] { scene });
        }

        void RunEndOfFrame()
        {
            var pending = new List<Action>(endOfFrame);
            endOfFrame.Clear();
            foreach (var action in pending) { action(); }
        }

        [Test]
        public void AdditiveUnloadOfTrackingScene_ReachesNativeCallOnce()
        {
            TrackScenes(sceneA, sceneB);

            Unload(sceneA);
            Assert.IsEmpty(nativeCalls, "the tracking scene changes at end of frame, not during the unload");

            RunEndOfFrame();
            CollectionAssert.AreEqual(new[] { "scene-b 2" }, nativeCalls);
            Assert.AreSame(settingsB, Cognitive3D_Manager.TrackingScene);
        }

        [Test]
        public void AdditiveUnloadOfOtherScene_DoesNotReachNativeCall()
        {
            TrackScenes(sceneA, sceneB);

            Unload(sceneB);
            RunEndOfFrame();

            Assert.IsEmpty(nativeCalls);
            Assert.AreSame(settingsA, Cognitive3D_Manager.TrackingScene);
        }

        [Test]
        public void UnloadOfLastTrackedScene_ClearsTrackingScene_WithoutNativeCall()
        {
            TrackScenes(sceneA);

            Unload(sceneA);
            RunEndOfFrame();

            Assert.IsNull(Cognitive3D_Manager.TrackingScene);
            Assert.IsEmpty(nativeCalls);
        }

        [Test]
        public void SubscriberThatThrows_DoesNotStopTheChangeOrOtherSubscribers()
        {
            TrackScenes(sceneA, sceneB);
            Action thrower = () => { throw new InvalidOperationException("subscriber failed"); };
            Cognitive3D_Manager.OnTrackingSceneChanged += thrower;
            try
            {
                LogAssert.Expect(LogType.Exception, new System.Text.RegularExpressions.Regex("subscriber failed"));
                Unload(sceneA);
                RunEndOfFrame();
            }
            finally
            {
                Cognitive3D_Manager.OnTrackingSceneChanged -= thrower;
            }

            Assert.AreSame(settingsB, Cognitive3D_Manager.TrackingScene);
            CollectionAssert.AreEqual(new[] { "scene-b 2" }, nativeCalls);
        }

        [Test]
        public void SettingTheSameTrackingSceneAgain_DoesNotReachNativeCall()
        {
            TrackScenes(sceneA, sceneB);

            Cognitive3D_Manager.SetTrackingSceneByPath(sceneA.path);

            Assert.IsEmpty(nativeCalls);
        }
    }
}
