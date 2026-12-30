using NUnit.Framework;
using UnityEngine;

namespace Cognitive3D.Tests
{
    public class DeviceMemoryTests
    {
        const string MemoryInGigabytesKey = "c3d.device.memory";
        const string MemoryInMegabytesKey = "c3d.device.memoryInMegabytes";

        [TestCase(121)]
        [TestCase(2048)]
        public void WebGLHeapSizeIsNotReported(int heapSizeInMegabytes)
        {
            Assert.IsEmpty(Cognitive3D_Manager.GetDeviceMemoryProperties(RuntimePlatform.WebGLPlayer, heapSizeInMegabytes));
        }

        [TestCase(-1)]
        [TestCase(0)]
        public void MissingSizeIsNotReported(int sizeInMegabytes)
        {
            Assert.IsEmpty(Cognitive3D_Manager.GetDeviceMemoryProperties(RuntimePlatform.WSAPlayerARM, sizeInMegabytes));
        }

        [TestCase(1)]
        [TestCase(512)]
        public void SizeThatRoundsToZeroGigabytesIsReportedInMegabytesOnly(int sizeInMegabytes)
        {
            var properties = Cognitive3D_Manager.GetDeviceMemoryProperties(RuntimePlatform.Android, sizeInMegabytes);
            Assert.AreEqual(sizeInMegabytes, properties[MemoryInMegabytesKey]);
            Assert.IsFalse(properties.ContainsKey(MemoryInGigabytesKey));
        }

        [TestCase(RuntimePlatform.Android, 513, 1)]
        [TestCase(RuntimePlatform.Android, 7810, 8)]
        [TestCase(RuntimePlatform.WindowsPlayer, 32768, 32)]
        [TestCase(RuntimePlatform.OSXEditor, 65536, 64)]
        public void DeviceMemoryIsReportedInBothUnits(RuntimePlatform platform, int sizeInMegabytes, int sizeInGigabytes)
        {
            var properties = Cognitive3D_Manager.GetDeviceMemoryProperties(platform, sizeInMegabytes);
            Assert.AreEqual(sizeInMegabytes, properties[MemoryInMegabytesKey]);
            Assert.AreEqual(sizeInGigabytes, properties[MemoryInGigabytesKey]);
        }
    }
}
