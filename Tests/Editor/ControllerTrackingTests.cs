using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.XR;
using Cognitive3D.Components;
using Cognitive3D.Serialization;

namespace Cognitive3D.Tests
{
    public class ControllerTrackingTests
    {
        const BindingFlags StaticMembers = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        const BindingFlags InstanceMembers = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        const string Left = "\"controller\": \"left\"";
        const string Right = "\"controller\": \"right\"";

        GameObject host;
        ControllerTracking tracking;
        ControllerInputTracker inputTracker;
        System.Func<XRNode, bool> originalIsControllerValid;
        HashSet<XRNode> validControllers;
        List<string> dynamicPosts;
        int sessionBeginCalls;

        [SetUp]
        public void SetUp()
        {
            originalIsControllerValid = ControllerTracking.IsControllerValid;
            validControllers = new HashSet<XRNode> { XRNode.LeftHand, XRNode.RightHand };
            ControllerTracking.IsControllerValid = node => validControllers.Contains(node);
            dynamicPosts = new List<string>();

            host = new GameObject("ControllerTrackingTests");
            typeof(Cognitive3D_Manager).GetField("instance", StaticMembers).SetValue(null, host.AddComponent<Cognitive3D_Manager>());
            tracking = host.AddComponent<ControllerTracking>();
        }

        [TearDown]
        public void TearDown()
        {
            if (sessionBeginCalls > 0) { EndSession(); }
            if (inputTracker != null) { typeof(ControllerInputTracker).GetMethod("OnDisable", InstanceMembers).Invoke(inputTracker, null); }
            typeof(Cognitive3D_Manager).GetField("instance", StaticMembers).SetValue(null, null);
            Object.DestroyImmediate(host);

            typeof(DynamicManager).GetField("ActiveInputsArray", StaticMembers).SetValue(null, new DynamicData[24]);
            DynamicManager.Reset(true);
            ControllerTracking.IsControllerValid = originalIsControllerValid;
        }

        static void SetSharedCoreField(string name, object value)
        {
            typeof(SharedCore).GetField(name, StaticMembers).SetValue(null, value);
        }

        void BeginSession()
        {
            System.Action<string, string, bool> webPost = (type, body, cache) =>
            {
                if (type == "dynamic") { dynamicPosts.Add(body); }
            };
            SetSharedCoreField("SessionId", "test-session");
            SetSharedCoreField("DeviceId", "test-device");
            SetSharedCoreField("LobbyId", string.Empty);
            SetSharedCoreField("DynamicThreshold", 64);
            SetSharedCoreField("WebPost", webPost);
            SetSharedCoreField("IsInitialized", true);
            typeof(Cognitive3D_Manager).GetProperty("IsInitialized", StaticMembers).SetValue(null, true);

            sessionBeginCalls++;
            if (inputTracker != null) { typeof(ControllerInputTracker).GetMethod("OnSessionBegin", InstanceMembers).Invoke(inputTracker, null); }
            typeof(ControllerTracking).GetMethod("OnSessionBegin", InstanceMembers).Invoke(tracking, null);
        }

        void EndSession()
        {
            var onPreSessionEnd = typeof(ControllerTracking).GetMethod("Cognitive3D_Manager_OnPreSessionEnd", InstanceMembers);
            for (; sessionBeginCalls > 0; sessionBeginCalls--)
            {
                onPreSessionEnd.Invoke(tracking, null);
            }

            // as Cognitive3D_Manager does after the session's last flush
            DynamicManager.InputReset();
            typeof(Cognitive3D_Manager).GetProperty("IsInitialized", StaticMembers).SetValue(null, false);
            SharedCore.Reset();
            dynamicPosts.Clear();
        }

        void Tick(float deltaTime)
        {
            typeof(ControllerTracking).GetMethod("Cognitive3D_Manager_OnUpdate", InstanceMembers).Invoke(tracking, new object[] { deltaTime });
        }

        void FlushDynamics()
        {
            var manifest = (System.Collections.ICollection)typeof(SharedCore).GetField("queuedManifest", StaticMembers).GetValue(null);
            var snapshots = (System.Collections.ICollection)typeof(SharedCore).GetField("queuedSnapshots", StaticMembers).GetValue(null);
            var serialize = typeof(SharedCore).GetMethod("SerializeDynamicImmediate", StaticMembers);
            while (manifest.Count > 0 || snapshots.Count > 0)
            {
                serialize.Invoke(null, new object[] { false });
            }
        }

        int ManifestEntries(string controller)
        {
            FlushDynamics();
            int count = 0;
            foreach (var post in dynamicPosts)
            {
                int start = post.IndexOf("\"manifest\":{");
                if (start < 0) { continue; }
                int end = post.IndexOf(",\"data\":[", start);
                string manifest = end < 0 ? post.Substring(start) : post.Substring(start, end - start);
                for (int i = manifest.IndexOf(controller); i >= 0; i = manifest.IndexOf(controller, i + 1)) { count++; }
            }
            return count;
        }

        static List<string> ActiveInputIds()
        {
            var ids = new List<string>();
            foreach (var data in (DynamicData[])typeof(DynamicManager).GetField("ActiveInputsArray", StaticMembers).GetValue(null))
            {
                if (data.active) { ids.Add(data.Id); }
            }
            return ids;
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
        public void TheFirstSessionDeclaresBothControllers()
        {
            BeginSession();

            Assert.AreEqual(1, ManifestEntries(Left));
            Assert.AreEqual(1, ManifestEntries(Right));
        }

        [Test]
        public void ASecondSessionDeclaresBothControllersAgain()
        {
            BeginSession();
            EndSession();

            BeginSession();

            Assert.AreEqual(1, ManifestEntries(Left));
            Assert.AreEqual(1, ManifestEntries(Right));
        }

        [Test]
        public void RegisteringAgainKeepsOneEntryPerController()
        {
            BeginSession();

            typeof(ControllerTracking).GetField("leftControllerRegistered", InstanceMembers).SetValue(tracking, false);
            typeof(ControllerTracking).GetField("rightControllerRegistered", InstanceMembers).SetValue(tracking, false);
            Tick(1.1f);

            Assert.AreEqual(2, ActiveInputIds().Count);
        }

        [Test]
        public void ASecondSessionHoldsOnlyTheControllersItHas()
        {
            BeginSession();
            EndSession();
            validControllers.Remove(XRNode.LeftHand);

            BeginSession();

            Assert.AreEqual(1, ActiveInputIds().Count);
            Assert.AreEqual(0, ManifestEntries(Left));
            Assert.AreEqual(1, ManifestEntries(Right));
        }

        [Test]
        public void ASecondSessionDeclaresTheControllersUnderTheSameIds()
        {
            BeginSession();
            var firstIds = ActiveInputIds();
            EndSession();

            BeginSession();

            CollectionAssert.AreEquivalent(firstIds, ActiveInputIds());
        }

        [Test]
        public void TheRegisteredEventFiresAgainWhenTrackingReturns()
        {
            BeginSession();
            int raised = 0;
            System.Action onRegistered = () => raised++;
            ControllerTracking.OnControllerRegistered += onRegistered;
            try
            {
                typeof(ControllerTracking).GetMethod("RegisterControllers", InstanceMembers).Invoke(tracking, null);
                Assert.AreEqual(1, raised);
            }
            finally
            {
                ControllerTracking.OnControllerRegistered -= onRegistered;
            }
        }

        [Test]
        public void TheRegisteredEventWaitsForBothControllers()
        {
            int raised = 0;
            System.Action onRegistered = () => raised++;
            ControllerTracking.OnControllerRegistered += onRegistered;
            try
            {
                validControllers.Remove(XRNode.LeftHand);
                BeginSession();
                Assert.AreEqual(0, raised);

                validControllers.Add(XRNode.LeftHand);
                Tick(1.1f);
                Tick(1.1f);
                Assert.AreEqual(1, raised);
            }
            finally
            {
                ControllerTracking.OnControllerRegistered -= onRegistered;
            }
        }

        [Test]
        public void AControllerMissingAtSessionBeginIsDeclaredWhenItAppears()
        {
            validControllers.Remove(XRNode.LeftHand);
            BeginSession();
            Assert.AreEqual(0, ManifestEntries(Left));
            Assert.AreEqual(1, ManifestEntries(Right));

            validControllers.Add(XRNode.LeftHand);
            Tick(1.1f);

            Assert.AreEqual(1, ManifestEntries(Left));
            Assert.AreEqual(1, ManifestEntries(Right));
        }

        [Test]
        public void InputsAreTrackedForTheOneControllerThatIsThere()
        {
            inputTracker = host.AddComponent<ControllerInputTracker>();
            validControllers.Remove(XRNode.LeftHand);

            BeginSession();

            Assert.AreEqual(true, SessionProperty("c3d.device.controllerinputs.enabled"));
            Assert.That(ButtonStates("RightLastFrameButtonStates"), Is.Not.Empty);
            Assert.That(ButtonStates("LeftLastFrameButtonStates"), Is.Empty);
        }

        [Test]
        public void AControllerThatAppearsLaterLeavesTheOtherControllersButtonStates()
        {
            inputTracker = host.AddComponent<ControllerInputTracker>();
            validControllers.Remove(XRNode.LeftHand);
            BeginSession();
            var rightStates = ButtonStates("RightLastFrameButtonStates");

            validControllers.Add(XRNode.LeftHand);
            Tick(1.1f);

            Assert.That(ButtonStates("LeftLastFrameButtonStates"), Is.Not.Empty);
            Assert.AreSame(rightStates, ButtonStates("RightLastFrameButtonStates"));
        }

        [Test]
        public void ManualSetupStartsInputTrackingWhenControllersAreRegistered()
        {
            Cognitive3D_Manager.Instance.autoInitializePlayerSetup = false;
            inputTracker = host.AddComponent<ControllerInputTracker>();
            SetSharedCoreField("IsInitialized", true);
            typeof(Cognitive3D_Manager).GetProperty("IsInitialized", StaticMembers).SetValue(null, true);
            try
            {
                typeof(ControllerInputTracker).GetMethod("OnSessionBegin", InstanceMembers).Invoke(inputTracker, null);
                Assert.IsNull(SessionProperty("c3d.device.controllerinputs.enabled"));

                var registered = (System.Action)typeof(ControllerTracking).GetField("OnControllerRegistered", StaticMembers).GetValue(null);
                registered?.Invoke();

                Assert.AreEqual(true, SessionProperty("c3d.device.controllerinputs.enabled"));
            }
            finally
            {
                typeof(Cognitive3D_Manager).GetProperty("IsInitialized", StaticMembers).SetValue(null, false);
                SharedCore.Reset();
            }
        }

        [Test]
        public void InputsAreNotReportedInASessionWithNoController()
        {
            inputTracker = host.AddComponent<ControllerInputTracker>();
            BeginSession();
            EndSession();
            validControllers.Clear();

            BeginSession();

            Assert.IsNull(SessionProperty("c3d.device.controllerinputs.enabled"));
        }

        [Test]
        public void InputsAreTrackedInASecondSession()
        {
            inputTracker = host.AddComponent<ControllerInputTracker>();
            BeginSession();
            var firstSessionStates = ButtonStates("RightLastFrameButtonStates");
            EndSession();

            BeginSession();

            Assert.AreEqual(true, SessionProperty("c3d.device.controllerinputs.enabled"));
            Assert.AreNotSame(firstSessionStates, ButtonStates("RightLastFrameButtonStates"));
            Assert.That(ButtonStates("RightLastFrameButtonStates"), Is.Not.Empty);
            Assert.That(ButtonStates("LeftLastFrameButtonStates"), Is.Not.Empty);
        }

        Dictionary<string, ButtonState> ButtonStates(string field)
        {
            return (Dictionary<string, ButtonState>)typeof(ControllerInputTracker).GetField(field, InstanceMembers).GetValue(inputTracker);
        }
    }
}
