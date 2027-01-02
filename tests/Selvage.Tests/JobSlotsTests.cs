namespace Selvage.Tests;

/// <summary>Places for Lean processes, of one run and of the machine (issues 194 and 195). Whoever may not enter is asked with a cancelled token, so nothing waits here.</summary>
[TestClass]
public sealed class JobSlotsTests
{
    private static readonly CancellationToken Cancelled = new(canceled: true);
    private readonly TempDirectory _directory = new();
    private readonly StringWriter _said = new();

    private string Slots => Path.Combine(_directory.Path, "slots");

    [TestCleanup]
    public void End() => _directory.Dispose();

    // issue 194
    [TestMethod]
    public void RunsOnOneMachineShareThePlaces()
    {
        var one = new JobSlots(Slots, 2, _said);
        var other = new JobSlots(Slots, 2, _said);
        using var first = one.TryEnter();
        var second = other.TryEnter();
        Assert.IsNotNull(first);
        Assert.IsNotNull(second);
        Assert.IsNull(one.TryEnter());
        Assert.IsNull(other.TryEnter());
        second.Dispose();
        using var third = one.TryEnter();
        Assert.IsNotNull(third);
        Assert.IsNull(other.TryEnter());
        Assert.AreEqual("", _said.ToString());
        CollectionAssert.AreEquivalent(new[] { "0", "1" }, Directory.GetFiles(Slots).Select(Path.GetFileName).ToList());
        Assert.IsTrue(Directory.GetFiles(Slots).All(f => new FileInfo(f).Length == 0));
    }

    /// <summary>Files of an earlier run that nobody can open, as on a disk that is mounted read-only. A socket is such a file without any special rights.</summary>
    // issue 488
    [TestMethod]
    public void PlacesThatCannotBeOpenedAreNotTakenForTakenOnes()
    {
        Directory.CreateDirectory(Slots);
        using var unusable = new UnusableFile(Path.Combine(Slots, "0"));
        var run = new JobSlots(Slots, 1, _said);
        using var first = run.TryEnter();
        using var second = run.TryEnter();
        Assert.IsNotNull(first);
        Assert.IsNotNull(second);
        StringAssert.StartsWith(_said.ToString(), $"Selvage: '{Slots}' cannot be used, so this run does not see how many proofs others are checking: ");
        Assert.HasCount(2, _said.ToString().Split('\n'), "It is said once.");
    }

    // issue 488
    [TestMethod]
    public async Task ALockThatCannotBeOpenedIsNotWaitedFor()
    {
        var path = Path.Combine(_directory.Path, ".lock");
        using (new UnusableFile(path))
        {
            await Assert.ThrowsAsync<IOException>(() => DirectoryLock.EnterAsync(path, "waiting", _said, Cancelled));
            Assert.AreEqual("", _said.ToString());
        }

        File.Delete(path);
        using (await DirectoryLock.EnterAsync(path, "waiting", _said, Cancelled))
        {
            await Assert.ThrowsAsync<OperationCanceledException>(() => DirectoryLock.EnterAsync(path, "waiting", _said, Cancelled));
            Assert.AreEqual("waiting", _said.ToString().Trim(), "Neighbour: somebody has it open.");
        }

        using var again = await DirectoryLock.EnterAsync(path, "waiting", _said, Cancelled);
        Assert.IsNotNull(again, "Neighbour: the file is there, and nobody has it open.");
    }

    /// <summary>A file that exists and that nobody can open.</summary>
    private sealed class UnusableFile : IDisposable
    {
        private readonly System.Net.Sockets.Socket _socket = new(System.Net.Sockets.AddressFamily.Unix, System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Unspecified);

        public UnusableFile(string path) => _socket.Bind(new System.Net.Sockets.UnixDomainSocketEndPoint(path));

        public void Dispose() => _socket.Dispose();
    }

    // issue 194
    [TestMethod]
    public void RunWithFewerPlacesUsesOnlyTheFirst()
    {
        using var held = new JobSlots(Slots, 1, _said).TryEnter();
        Assert.IsNull(new JobSlots(Slots, 1, _said).TryEnter());
        using var further = new JobSlots(Slots, 2, _said).TryEnter();
        Assert.IsNotNull(further);
    }

    // issue 194
    [TestMethod]
    public async Task RunWithoutAProcessOfItsOwnEntersThoughAllPlacesAreTaken()
    {
        using var held = new JobSlots(Slots, 1, _said).TryEnter();
        var run = new JobSlots(Slots, 1, _said);
        using (await run.EnterAsync(CancellationToken.None))
        {
            Assert.IsNull(run.TryEnter());
            using var stop = new CancellationTokenSource();
            var second = run.EnterAsync(stop.Token);
            Assert.IsFalse(second.IsCompleted, "Now it has one, so the next waits.");
            await stop.CancelAsync();
            await Assert.ThrowsAsync<OperationCanceledException>(() => second);
        }

        using var again = await run.EnterAsync(CancellationToken.None);
        Assert.IsNotNull(again);
    }

    // issue 194
    [TestMethod]
    public async Task CancelledTokenEndsTheWaitForAPlace()
        => await Assert.ThrowsAsync<OperationCanceledException>(() => new JobSlots(Slots, 1, _said).EnterAsync(Cancelled));

    // issue 194
    [TestMethod]
    public async Task UnusableDirectoryIsSaidOnceAndStopsNothing()
    {
        File.WriteAllText(Slots, "a file");
        var run = new JobSlots(Slots, 1, _said);
        using var first = await run.EnterAsync(CancellationToken.None);
        using var second = await run.EnterAsync(CancellationToken.None);
        using var third = run.TryEnter();
        Assert.IsNotNull(third);
        var said = _said.ToString();
        StringAssert.StartsWith(said, $"Selvage: '{Slots}' cannot be used, so this run does not see how many proofs others are checking: ");
        Assert.AreEqual(1, said.Split("cannot be used").Length - 1);
    }

    private static string Package(FakeTool tool)
    {
        var hull = Path.Combine(tool.Home, "Proof.lean");
        File.WriteAllText(hull, "#check (x)\n");
        return hull;
    }

    // issue 195
    [TestMethod]
    public async Task LeanWaitsForAPlaceAndItsVersionDoesNot()
    {
        using var tool = new FakeTool().Prints("Lean (version 4.35.0, x, commit 0, Release)\n");
        var hull = Package(tool);
        var gate = new LeanGate(1);
        var runner = new LeanRunner(tool.Executable, TimeSpan.FromMinutes(1), gate: gate);
        using var stop = new CancellationTokenSource();
        using (await gate.EnterAsync(CancellationToken.None))
        {
            Assert.AreEqual("leanprover/lean4:v4.35.0", (await runner.ToolchainAsync(tool.Home)).Value);
            Task[] waiting =
            [
                runner.CheckAsync(tool.Home, hull, "T", stop.Token),
                runner.ProvenAsync(tool.Home, hull, [], [], stop.Token),
                runner.AskAsync(tool.Home, hull, stop.Token),
                new SecondKernel(runner, TimeSpan.FromMinutes(1)).CheckAsync(tool.Home, tool.Home, [new KernelProof("I01", [], "")], [], ct: stop.Token),
            ];
            await stop.CancelAsync();
            foreach (var task in waiting)
            {
                await Assert.ThrowsAsync<OperationCanceledException>(() => task);
            }

            Assert.AreEqual("--version", tool.Arguments, "No other process was started.");
        }

        await runner.CheckAsync(tool.Home, hull, "T");
        StringAssert.StartsWith(tool.Arguments, "--json --memory=4096 ");
        using var free = await gate.EnterAsync(CancellationToken.None);
        Assert.IsNotNull(free, "The call gave its place back, and so did those that were cancelled.");
    }

    // issue 194
    [TestMethod]
    public async Task PlaceOfTheRunIsGivenBackIfTheMachineHasNone()
    {
        using var held = new JobSlots(Slots, 1, _said).TryEnter();
        var gate = new LeanGate(2, new JobSlots(Slots, 1, _said));
        using var first = await gate.EnterAsync(CancellationToken.None);
        for (var i = 0; i < 3; i++)
        {
            using var stop = new CancellationTokenSource();
            var next = gate.EnterAsync(stop.Token);
            await stop.CancelAsync();
            await Assert.ThrowsAsync<OperationCanceledException>(() => next);
        }

        held!.Dispose();
        using var second = await gate.EnterAsync(CancellationToken.None);
        Assert.IsNotNull(second);
    }
}
