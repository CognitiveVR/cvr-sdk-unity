using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Cognitive3D.Serialization;

namespace Cognitive3D.Tests
{
    public class SerializerThreadingTests
    {
        const int Threshold = 8;
        const int WorkerIterations = 20000;
        const int JoinTimeoutMilliseconds = 60000;

        const string Number = "-?\\d+\\.\\d+";
        const string Header = "\"userid\":\"test-device\",\"timestamp\":1000\\.0+,\"sessionid\":\"session-1\",\"part\":\\d+";
        const string GazeSample = "\\{\"time\":\\d+\\.\\d+,\"p\":\\[1\\.25\\d*,2\\.5\\d*,3\\.75\\d*\\],\"r\":\\[0\\.0+,0\\.0+,0\\.0+,1\\.0+\\]\\}";
        const string Property = "\"test\\.property\\.\\d\":\"clean-value-\\d+\"";
        const string Event = "\\{\"name\":\"(?:main|worker)-\\d+\",\"time\":\\d+\\.\\d+,\"point\":\\[1\\.25\\d*,2\\.5\\d*,3\\.75\\d*\\],\"properties\":\\{\"count\":\\d+,\"ratio\":0\\.5\\d*\\}\\}";
        const string SensorPoint = "\\[\\d+\\.\\d+,\\d+\\.\\d+\\]";

        static readonly Regex GazeBody = Body("\\{\"data\":\\[" + ListOf(GazeSample) + "\\]," + Header
            + ",\"hmdtype\":\"test-hmd\",\"interval\":0\\.\\d+,\"formatversion\":\"1\\.0\"(?:,\"properties\":\\{" + ListOf(Property) + "\\})?\\}");
        static readonly Regex EventBody = Body("\\{" + Header + ",\"formatversion\":\"1\\.0\",\"data\":\\[" + ListOf(Event) + "\\]\\}");
        static readonly Regex SensorBody = Body("\\{\"name\":\"test-device\",\"sessionid\":\"session-1\",\"timestamp\":1000,\"part\":\\d+,\"formatversion\":\"2\\.0\",\"data\":\\["
            + ListOf("\\{\"name\":\"(?:main|worker)\",\"sensorHzLimitType\":\"10\\.00\",\"sensorHzLimited\":\"true\",\"data\":\\[" + ListOf(SensorPoint) + "\\]\\}") + "\\]\\}");

        GameObject managerObject;
        List<KeyValuePair<string, string>> posts;
        List<int> postThreads;
        Exception workerException;

        static string ListOf(string item)
        {
            return "(?>(?:" + item + "(?:,(?=[\\{\\[\"])|(?=[\\]\\}])))*)";
        }

        static Regex Body(string pattern)
        {
            return new Regex("^" + pattern + "$");
        }

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            LogAssert.ignoreFailingMessages = true;
            managerObject = new GameObject("Cognitive3D_Manager");
            managerObject.SetActive(false);
            managerObject.AddComponent<Cognitive3D_Manager>().BeginSessionAutomatically = false;
            managerObject.SetActive(true);
            yield return null;
            BeginSession();
        }

        void BeginSession()
        {
            Cognitive3D_Manager.ForceWriteSessionMetadata = false;
            posts = new List<KeyValuePair<string, string>>();
            postThreads = new List<int>();
            workerException = null;
            SharedCore.InitializeSettings("session-1", Threshold, Threshold, Threshold, Threshold, Threshold, Threshold, 1000, "test-device",
                RecordPost, message => { }, "test-hmd");
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            SetManagerProperty("TrackingScene", null);
            SetManagerProperty("IsInitialized", false);
            SharedCore.Reset();
            UnityEngine.Object.Destroy(managerObject);
            yield return null;
            LogAssert.ignoreFailingMessages = false;
        }

        static void SetManagerProperty(string name, object value)
        {
            typeof(Cognitive3D_Manager).GetProperty(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).SetValue(null, value);
        }

        void RecordPost(string type, string body, bool cache)
        {
            lock (posts)
            {
                posts.Add(new KeyValuePair<string, string>(type, body));
                postThreads.Add(Thread.CurrentThread.ManagedThreadId);
            }
        }

        List<string> Bodies(string type)
        {
            lock (posts) { return posts.Where(post => post.Key == type).Select(post => post.Value).ToList(); }
        }

        static void RecordGaze(int i)
        {
            SharedCore.RecordGazeSky(new[] { 1.25f, 2.5f, 3.75f }, new[] { 0f, 0f, 0f, 1f }, i, new float[3], false, new float[4], false);
        }

        static void RecordEvent(string source, int i)
        {
            var properties = new List<KeyValuePair<string, object>>
            {
                new KeyValuePair<string, object>("count", i),
                new KeyValuePair<string, object>("ratio", 0.5f)
            };
            SharedCore.RecordCustomEvent(source + "-" + i, i, properties, new[] { 1.25f, 2.5f, 3.75f });
        }

        //runs 'worker' on a background thread while 'main' runs on this one. returns how many times 'main' ran
        int RunTogether(Action<int> worker, Action<int> main)
        {
            var thread = new Thread(() =>
            {
                try
                {
                    for (int i = 0; i < WorkerIterations; i++) { worker(i); }
                }
                catch (Exception e)
                {
                    workerException = e;
                }
            });
            thread.IsBackground = true;
            Exception mainException = null;
            int count = 0;
            thread.Start();
            var timer = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                while (thread.IsAlive && timer.ElapsedMilliseconds < JoinTimeoutMilliseconds)
                {
                    main(count);
                    count++;
                }
            }
            catch (Exception e)
            {
                mainException = e;
            }
            Assert.IsTrue(thread.Join(JoinTimeoutMilliseconds), "The background thread did not finish");
            Assert.IsNull(workerException, "The background thread threw " + workerException);
            Assert.IsNull(mainException, "The main thread threw " + mainException);
            return count;
        }

        void AssertIntact(string type, Regex expected)
        {
            var bodies = Bodies(type);
            var broken = bodies.Where(body => !expected.IsMatch(body)).ToList();
            Assert.IsNotEmpty(bodies);
            Assert.IsEmpty(broken, broken.Count + " of " + bodies.Count + " " + type + " bodies are corrupted");
        }

        void AssertPostedFromMainThread()
        {
            CollectionAssert.AreEqual(new[] { Thread.CurrentThread.ManagedThreadId }, postThreads.Distinct().ToArray(),
                "A web request can only be created on the main thread");
        }

        static void AssertEachOnce(IEnumerable<string> found, IEnumerable<string> expected)
        {
            CollectionAssert.AreEqual(expected.OrderBy(id => id, StringComparer.Ordinal).ToList(), found.OrderBy(id => id, StringComparer.Ordinal).ToList());
        }

        [Test]
        public void SetSessionProperty_FromAnotherThread_KeepsGazeIntact()
        {
            RunTogether(
                i => SharedCore.SetSessionProperty("test.property." + i % 10, "clean-value-" + i),
                RecordGaze);
            SharedCore.Flush(false);

            AssertIntact("gaze", GazeBody);
            AssertPostedFromMainThread();
            string all = string.Concat(Bodies("gaze"));
            for (int key = 0; key < 10; key++)
            {
                var values = Regex.Matches(all, "\"test\\.property\\." + key + "\":\"(clean-value-\\d+)\"");
                Assert.AreEqual("clean-value-" + (WorkerIterations - 10 + key), values[values.Count - 1].Groups[1].Value);
            }
        }

        [Test]
        public void Flush_FromAnotherThread_KeepsGazeIntact()
        {
            int samples = RunTogether(i => SharedCore.Flush(false), RecordGaze);
            SharedCore.Flush(false);

            AssertIntact("gaze", GazeBody);
            AssertPostedFromMainThread();
            AssertEachOnce(
                Regex.Matches(string.Concat(Bodies("gaze")), "\\{\"time\":(\\d+)\\.").Cast<Match>().Select(match => match.Groups[1].Value),
                Enumerable.Range(0, samples).Select(i => i.ToString()));
        }

        [Test]
        public void RecordCustomEvent_FromAnotherThread_KeepsEventsIntact()
        {
            int mainEvents = RunTogether(i => RecordEvent("worker", i), i => RecordEvent("main", i));
            SharedCore.Flush(false);

            AssertIntact("event", EventBody);
            AssertPostedFromMainThread();
            AssertEachOnce(
                Regex.Matches(string.Concat(Bodies("event")), "\"name\":\"((?:main|worker)-\\d+)\"").Cast<Match>().Select(match => match.Groups[1].Value),
                Enumerable.Range(0, mainEvents).Select(i => "main-" + i).Concat(Enumerable.Range(0, WorkerIterations).Select(i => "worker-" + i)));
        }

        [Test]
        public void RecordSensor_FromAnotherThread_KeepsSensorsIntact()
        {
            int mainPoints = RunTogether(i => SharedCore.RecordSensor("worker", 0.5f, i), i => SharedCore.RecordSensor("main", 0.5f, i));
            SharedCore.Flush(false);

            AssertIntact("sensor", SensorBody);
            AssertPostedFromMainThread();
            Assert.AreEqual(mainPoints + WorkerIterations, Regex.Matches(string.Concat(Bodies("sensor")), SensorPoint).Count);
        }

        //stands in for an app object whose ToString waits for a thread that is calling the SDK
        class CallsSdkFromAnotherThread
        {
            public bool OtherThreadFinished;

            public override string ToString()
            {
                var thread = new Thread(() => SharedCore.SetSessionProperty("test.property.0", "clean-value-0"));
                thread.IsBackground = true;
                thread.Start();
                OtherThreadFinished = thread.Join(2000);
                return "clean-value-1";
            }
        }

        [Test]
        public void PropertyToString_RunsWithoutTheLock()
        {
            var sessionValue = new CallsSdkFromAnotherThread();
            SharedCore.SetSessionProperty("test.property.1", sessionValue);
            SharedCore.Flush(false);
            Assert.IsTrue(sessionValue.OtherThreadFinished, "SetSessionProperty blocked while a session property was converted");
            AssertIntact("gaze", GazeBody);

            var eventValue = new CallsSdkFromAnotherThread();
            SharedCore.RecordCustomEvent("main", 1, new List<KeyValuePair<string, object>> { new KeyValuePair<string, object>("value", eventValue) }, new float[3]);
            Assert.IsTrue(eventValue.OtherThreadFinished, "SetSessionProperty blocked while an event property was converted");
        }

        class Converted
        {
            public Func<string> OnToString;

            public override string ToString()
            {
                return OnToString();
            }
        }

        [Test]
        public void PropertyToString_ReturningNull_KeepsGazeIntact()
        {
            SharedCore.SetSessionProperty("test.property.1", new Converted { OnToString = () => null });
            SharedCore.SetSessionProperty("test.property.2", "clean-value-2");
            SharedCore.Flush(false);
            RecordGaze(0);
            SharedCore.Flush(false);

            Assert.AreEqual(2, Bodies("gaze").Count);
            AssertIntact("gaze", GazeBody);
        }

        [Test]
        public void PropertyToString_EndingTheSession_SendsNoGaze()
        {
            SharedCore.SetSessionProperty("test.property.1", new Converted { OnToString = () => { SharedCore.Reset(); return "clean-value-1"; } });
            Assert.DoesNotThrow(() => SharedCore.Flush(false));
            Assert.IsEmpty(Bodies("gaze"));
        }

        [UnityTest]
        public IEnumerator FlushData_FromAnotherThread_IsDoneByTheMainThread()
        {
            SetManagerProperty("TrackingScene", new Cognitive3D_Preferences.SceneSettings("scene-1", 1, "Scene", "Assets/Scene.unity"));
            SetManagerProperty("IsInitialized", true);
            RecordGaze(0);
            RecordEvent("main", 0);
            var thread = new Thread(() =>
            {
                try { Cognitive3D_Manager.FlushData(); }
                catch (Exception e) { workerException = e; }
            });
            thread.Start();
            Assert.IsTrue(thread.Join(JoinTimeoutMilliseconds));
            Assert.IsNull(workerException, "The background thread threw " + workerException);
            Assert.IsEmpty(posts);

            yield return null;
            yield return null;
            Assert.AreEqual(1, Bodies("gaze").Count);
            Assert.AreEqual(1, Bodies("event").Count);
            AssertPostedFromMainThread();
        }

        [Test]
        public void PastThresholdOnAnotherThread_WaitsForTheMainThread()
        {
            var thread = new Thread(() =>
            {
                for (int i = 0; i < Threshold * 3; i++) { RecordEvent("worker", i); }
            });
            thread.Start();
            Assert.IsTrue(thread.Join(JoinTimeoutMilliseconds));
            Assert.IsEmpty(Bodies("event"));

            RecordEvent("main", 0);
            Assert.AreEqual(1, Bodies("event").Count);
            AssertIntact("event", EventBody);
        }
    }
}
