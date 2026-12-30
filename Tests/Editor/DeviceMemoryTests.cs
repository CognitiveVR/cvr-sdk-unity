using NUnit.Framework;
using UnityEngine;

namespace Cognitive3D.Tests
{
    public class DeviceMemoryTests
    {
        [TestCase(121)]
        [TestCase(2048)]
        public void WebGLHeapSizeIsNotDeviceMemory(int heapSizeInMegabytes)
        {
            Assert.IsFalse(Cognitive3D_Manager.IsPhysicalMemorySize(RuntimePlatform.WebGLPlayer, heapSizeInMegabytes));
        }

        [TestCase(-1)]
        [TestCase(0)]
        [TestCase(512)]
        public void SizeThatRoundsToZeroGigabytesIsNotDeviceMemory(int sizeInMegabytes)
        {
            Assert.IsFalse(Cognitive3D_Manager.IsPhysicalMemorySize(RuntimePlatform.Android, sizeInMegabytes));
        }

        [TestCase(RuntimePlatform.Android, 513)]
        [TestCase(RuntimePlatform.Android, 7810)]
        [TestCase(RuntimePlatform.WindowsPlayer, 32768)]
        [TestCase(RuntimePlatform.OSXEditor, 65536)]
        public void PhysicalMemoryIsReported(RuntimePlatform platform, int sizeInMegabytes)
        {
            Assert.IsTrue(Cognitive3D_Manager.IsPhysicalMemorySize(platform, sizeInMegabytes));
        }
    }
}
