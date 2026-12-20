using Sizzle.Cli;

namespace Sizzle.Tests;

[TestClass]
public sealed class ToolchainTests
{
    [TestMethod]
    [DataRow(28, 32L, 8, DisplayName = "viele Kerne, 32 GB: Speicher begrenzt")]
    [DataRow(4, 64L, 4, DisplayName = "wenige Kerne: Kerne begrenzen")]
    [DataRow(8, 2L, 1, DisplayName = "sehr wenig Speicher: mindestens ein Arbeiter")]
    [DataRow(1, 16L, 1, DisplayName = "ein Kern")]
    public void LeanWorkersFollowMemoryAndCores(int processors, long gigabytes, int expected)
        => Assert.AreEqual(expected, Toolchain.LeanWorkers(processors, gigabytes << 30));
}
