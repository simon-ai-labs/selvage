namespace Selvage.Tests;

[TestClass]
public sealed class ToolchainTests
{
    [TestMethod]
    [DataRow(28, 32L, 15, DisplayName = "many cores, 32 GB: memory is the limit")]
    [DataRow(4, 7L, 2, DisplayName = "one more for every 2 GB above the first 4")]
    [DataRow(8, 6L, 2, DisplayName = "exactly 2 GB more")]
    [DataRow(4, 64L, 4, DisplayName = "few cores: cores are the limit")]
    [DataRow(8, 2L, 1, DisplayName = "very little memory: at least one worker")]
    [DataRow(1, 16L, 1, DisplayName = "one core")]
    public void LeanWorkersFollowMemoryAndCores(int processors, long gigabytes, int expected)
        => Assert.AreEqual(expected, Toolchain.LeanWorkers(processors, gigabytes << 30));

    [TestMethod]
    public void WorkersStayBetweenOneAndTheCoresAtEveryLimit()
    {
        const long four = 4L << 30;
        foreach (var processors in new[] { int.MinValue, -1, 0, 1, 2, 8, int.MaxValue })
        {
            foreach (var memory in new[] { long.MinValue, -four, -1, 0, four - 1, four, (3 * four / 2) - 1, 3 * four / 2, 2 * four, 9 * four, long.MaxValue })
            {
                var expected = (int)Math.Clamp(memory < four ? 1 : 1 + ((memory - four) / (four / 2)), 1, Math.Max(1, processors));
                Assert.AreEqual(expected, Toolchain.LeanWorkers(processors, memory), $"{processors} cores, {memory} bytes");
                Assert.AreEqual(expected, Toolchain.Workers(null, processors, memory), $"{processors} cores, {memory} bytes, nothing set");
            }

            foreach (var set in new[] { int.MinValue, -1, 0, 1, 2, 7, 8, 9, int.MaxValue })
            {
                Assert.AreEqual(Math.Clamp(set, 1, Math.Max(1, processors)), Toolchain.Workers(set, processors, 2 * four), $"{processors} cores, {set} set");
            }
        }
    }
}
