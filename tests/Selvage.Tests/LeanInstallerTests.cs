using System.Runtime.InteropServices;

namespace Selvage.Tests;

/// <summary>
/// Installing the pinned Lean: only the archive with the pinned digest is unpacked, and every failure
/// leaves nothing that looks installed. The archives here are tiny stand-ins; nothing is downloaded.
/// </summary>
[TestClass]
public sealed class LeanInstallerTests
{
    private static readonly Uri Address = new("https://lean.invalid/lean.zip");
    private static readonly string LakeFile = OperatingSystem.IsWindows() ? "lake.exe" : "lake";

    /// <summary>Answers without a network and counts the requests.</summary>
    private sealed class Server(Func<HttpResponseMessage> answer) : HttpMessageHandler
    {
        public int Requests { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests++;
            return Task.FromResult(answer());
        }
    }

    private sealed class BrokenContent(Exception failure) : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => throw failure;

        protected override Task<Stream> CreateContentReadStreamAsync() => throw failure;

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }

    private static Server Serves(byte[] archive) => new(() => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(archive) });

    private static byte[] Archive(params string[] files)
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create))
        {
            foreach (var file in files)
            {
                using var entry = zip.CreateEntry(file).Open();
                entry.Write(Encoding.UTF8.GetBytes(file));
            }
        }

        return buffer.ToArray();
    }

    private static byte[] Lean() => Archive($"lean-9.9.9/bin/{LakeFile}", "lean-9.9.9/lib/Init.olean");

    private static void InDirectory(Action<string> test)
    {
        var directory = Directory.CreateTempSubdirectory("selvage-lean").FullName;
        try
        {
            test(directory);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static (LeanInstallResult Result, string Out) Install(string directory, Server server, string sha256, string? local = null, CancellationToken ct = default)
    {
        using var output = new StringWriter();
        var result = new LeanInstaller(server).InstallAsync(Path.Combine(directory, "lean", "v9.9.9"), Address, sha256, local, output, ct).GetAwaiter().GetResult();
        return (result, output.ToString());
    }

    private static void AssertNothingInstalled(string directory)
    {
        Assert.IsFalse(Directory.Exists(Path.Combine(directory, "lean", "v9.9.9")));
        Assert.IsFalse(Directory.Exists(Path.Combine(directory, "lean", ".incomplete")), "Nothing of the attempt is left.");
    }

    [TestMethod]
    public void PinnedArchiveIsInstalledOnceAndThenFound()
        => InDirectory(directory =>
        {
            var archive = Lean();
            var server = Serves(archive);

            var (first, output) = Install(directory, server, Hashing.Sha256Hex(archive).ToUpperInvariant());
            var (second, silence) = Install(directory, server, Hashing.Sha256Hex(archive));

            Assert.AreEqual(LeanInstallOutcome.Installed, first.Outcome, first.Diagnostic);
            Assert.IsTrue(first.Ready);
            StringAssert.Contains(output, Address.ToString());
            Assert.IsTrue(File.Exists(Path.Combine(directory, "lean", "v9.9.9", "bin", LakeFile)));
            Assert.IsTrue(File.Exists(Path.Combine(directory, "lean", "v9.9.9", "lib", "Init.olean")));
            Assert.IsFalse(Directory.Exists(Path.Combine(directory, "lean", ".incomplete")));
            Assert.AreEqual(LeanInstallOutcome.AlreadyPresent, second.Outcome);
            Assert.IsTrue(second.Ready);
            Assert.AreEqual("", silence);
            Assert.AreEqual(1, server.Requests);
        });

    [TestMethod]
    public void AnotherArchiveIsRejectedAndNotUnpacked()
        => InDirectory(directory =>
        {
            var pinned = Hashing.Sha256Hex(Lean());
            var other = Archive($"lean-9.9.9/bin/{LakeFile}");

            var (result, output) = Install(directory, Serves(other), pinned);

            Assert.AreEqual(LeanInstallOutcome.WrongArchive, result.Outcome);
            Assert.IsFalse(result.Ready);
            StringAssert.Contains(result.Diagnostic, pinned);
            StringAssert.Contains(result.Diagnostic, Hashing.Sha256Hex(other));
            Assert.IsFalse(output.Contains("unpacking", StringComparison.Ordinal));
            AssertNothingInstalled(directory);
        });

    [TestMethod]
    public void LocalArchiveNeedsNoNetworkButTheSameDigest()
        => InDirectory(directory =>
        {
            var file = Path.Combine(directory, "fetched.zip");
            File.WriteAllBytes(file, Lean());
            var server = Serves([]);

            var (wrong, _) = Install(directory, server, new string('0', 64), file);
            Assert.AreEqual(LeanInstallOutcome.WrongArchive, wrong.Outcome);
            StringAssert.Contains(wrong.Diagnostic, file);
            AssertNothingInstalled(directory);

            var (right, _) = Install(directory, server, Hashing.Sha256File(file), file);
            Assert.AreEqual(LeanInstallOutcome.Installed, right.Outcome, right.Diagnostic);
            Assert.IsTrue(File.Exists(file), "The file of the user stays.");
            Assert.AreEqual(0, server.Requests);
        });

    [TestMethod]
    public void FailedDownloadsAreNamedAndLeaveNothing()
        => InDirectory(directory =>
        {
            (Server Server, string Expected)[] cases =
            [
                (new(() => new HttpResponseMessage(HttpStatusCode.NotFound)), "the server answered 404"),
                (new(() => throw new HttpRequestException("no such host")), "no such host"),
                (new(() => new HttpResponseMessage(HttpStatusCode.OK) { Content = new BrokenContent(new HttpIOException(HttpRequestError.ResponseEnded, "cut off")) }), "cut off"),
            ];
            foreach (var (server, expected) in cases)
            {
                var (result, _) = Install(directory, server, new string('0', 64));

                Assert.AreEqual(LeanInstallOutcome.Unavailable, result.Outcome);
                StringAssert.Contains(result.Diagnostic, expected);
                StringAssert.Contains(result.Diagnostic, Address.ToString());
                StringAssert.Contains(result.Diagnostic, "set the property SelvageLeanArchive"); // issue 365
                Assert.DoesNotContain("SELVAGE_HOME", result.Diagnostic);
                AssertNothingInstalled(directory);
            }
        });

    /// <summary>A full disk is no matter of the network, so the message says how much has to be free and how to take another directory, and not how to fetch the archive.</summary>
    // issue 365
    [TestMethod]
    public void FullDiskIsNotTakenForAMissingNetwork()
        => InDirectory(directory =>
        {
            Server server = new(() => new HttpResponseMessage(HttpStatusCode.OK) { Content = new BrokenContent(new IOException("No space left on device")) });

            var (result, _) = Install(directory, server, new string('0', 64));

            Assert.AreEqual(LeanInstallOutcome.Unavailable, result.Outcome);
            StringAssert.Contains(result.Diagnostic, "No space left on device. About 5 GB have to be free there");
            StringAssert.Contains(result.Diagnostic, "SELVAGE_HOME");
            Assert.DoesNotContain("network", result.Diagnostic);
            AssertNothingInstalled(directory);
        });

    [TestMethod]
    public void PinnedFileWithoutLeanInItIsNoInstallation()
        => InDirectory(directory =>
        {
            foreach (var archive in new[] { Archive("lean-9.9.9/readme"), Archive($"a/bin/{LakeFile}", "b/readme"), "no archive"u8.ToArray() })
            {
                var (result, _) = Install(directory, Serves(archive), Hashing.Sha256Hex(archive));

                Assert.AreEqual(LeanInstallOutcome.Unavailable, result.Outcome);
                AssertNothingInstalled(directory);
            }
        });

    /// <summary>One entry of an archive: its name, its content and, for Unix, its type and mode.</summary>
    private sealed record Entry(string Name, string Content = "", int Mode = 0x81A4);

    private static byte[] Archive(IEnumerable<Entry> entries)
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create))
        {
            foreach (var (entry, i) in entries.Select((e, i) => (e, i)))
            {
                var added = zip.CreateEntry(entry.Name);
                added.ExternalAttributes = entry.Mode << 16;
                added.LastWriteTime = new DateTimeOffset(2026, 1, 1 + i % 28, 12, 0, 0, TimeSpan.Zero);
                using var content = added.Open();
                content.Write(Encoding.UTF8.GetBytes(entry.Content));
            }
        }

        return buffer.ToArray();
    }

    private static readonly Entry Lake = new($"lean-9.9.9/bin/{LakeFile}", "the program", 0x81ED);

    /// <summary>Path, content, time and mode of everything in the directory, and the directories without a file.</summary>
    private static List<string> Content(string directory)
        => [.. Directory.GetFileSystemEntries(directory, "*", SearchOption.AllDirectories).Select(path => Path.GetRelativePath(directory, path)
            + (Directory.Exists(path) ? "" : $" {File.GetLastWriteTimeUtc(path):O} {(OperatingSystem.IsWindows() ? 0 : (int)File.GetUnixFileMode(path))} {Hashing.Sha256File(path)}")).Order(StringComparer.Ordinal)];

    // issue 455
    [TestMethod]
    public void EveryFileIsUnpackedAsThePlatformDoesIt()
        => InDirectory(directory =>
        {
            // Many more files than workers, of sizes that do not follow their order, and some that need more than one read.
            var files = Enumerable.Range(0, 300).Select(i => new Entry($"lean-9.9.9/lib/m{i % 7}/M{i}.olean", string.Concat(Enumerable.Repeat($"module {i}\n", i * 37 % 101 * (i % 50 == 0 ? 400 : 1))), i % 3 == 0 ? 0x8124 : 0x81A4));
            // A directory without a file, a file at the top, one without content, and a link, which is written as a file with its target as content.
            var archive = Archive([Lake, new("lean-9.9.9/empty/", Mode: 0x41ED), .. files, new("lean-9.9.9/LICENSE", "text"), new("lean-9.9.9/none"), new("lean-9.9.9/link", "bin/lake", 0xA1FF)]);
            using (var zip = new ZipArchive(new MemoryStream(archive)))
            {
                zip.ExtractToDirectory(Path.Combine(directory, "expected"));
            }

            var (result, _) = Install(directory, Serves(archive), Hashing.Sha256Hex(archive));

            Assert.AreEqual(LeanInstallOutcome.Installed, result.Outcome, result.Diagnostic);
            CollectionAssert.AreEqual(Content(Path.Combine(directory, "expected", "lean-9.9.9")), Content(Path.Combine(directory, "lean", "v9.9.9")));
            Assert.HasCount(304, Directory.GetFiles(Path.Combine(directory, "lean", "v9.9.9"), "*", SearchOption.AllDirectories));
        });

    // issue 455
    [TestMethod]
    [DataRow("../../../outside", "", "lies outside of it")]
    [DataRow("lean-9.9.9/../../unpacked-too/outside", "", "lies outside of it")]
    [DataRow("/outside-of-everything", "", "lies outside of it")]
    [DataRow("lean-9.9.9/LICENSE", "", "already exists")]
    [DataRow("lean-9.9.9/a\0b", "", "names a file that this system cannot have: lean-9.9.9/a?b")]
    [DataRow("lean-9.9.9/directory/", "text", "is a directory with content")]
    public void EntryThatThePlatformRefusesEndsTheInstallation(string name, string content, string expected)
        => InDirectory(directory =>
        {
            var archive = Archive([Lake, new("lean-9.9.9/LICENSE", "text"), .. Enumerable.Range(0, 20).Select(i => new Entry($"lean-9.9.9/lib/M{i}.olean", "module")), new(name, content)]);
            using (var zip = new ZipArchive(new MemoryStream(archive)))
            {
                if (!name.Contains('\0', StringComparison.Ordinal))
                {
                    Assert.Throws<IOException>(() => zip.ExtractToDirectory(Path.Combine(directory, "expected", "inner")));
                }
            }

            var (result, _) = Install(directory, Serves(archive), Hashing.Sha256Hex(archive));

            Assert.AreEqual(LeanInstallOutcome.Unavailable, result.Outcome);
            StringAssert.Contains(result.Diagnostic, expected);
            AssertNothingInstalled(directory);
            Assert.IsEmpty(Directory.GetFiles(directory, "outside*", SearchOption.AllDirectories));
        });

    /// <summary>The digest was right, so this is a pinned archive that cannot be read. The others at work stop as well.</summary>
    // issue 455
    [TestMethod]
    public void EntryThatCannotBeReadEndsTheInstallation()
        => InDirectory(directory =>
        {
            var content = string.Concat(Enumerable.Range(0, 5000).Select(i => $"{i * 7919 % 10007} "));
            var archive = Archive([Lake, .. Enumerable.Range(0, 20).Select(i => new Entry($"lean-9.9.9/lib/M{i}.olean", content))]);
            var name = Encoding.UTF8.GetBytes("lean-9.9.9/lib/M10.olean");
            // In front of the data the name stands behind its length and that of a further field, which is empty. The first block of the compressed data gets a type that does not exist.
            archive[ImageChanges.Only(archive, [(byte)name.Length, 0, 0, 0, .. name]).End] = 0xFF;

            var (result, _) = Install(directory, Serves(archive), Hashing.Sha256Hex(archive));

            Assert.AreEqual(LeanInstallOutcome.Unavailable, result.Outcome);
            AssertNothingInstalled(directory);
        });

    /// <summary>What the lock names has the right digest and is no archive: empty, too short to be one, and without its end.</summary>
    // issue 455
    [TestMethod]
    [DataRow(0, "The archive is empty.")]
    [DataRow(10, "")]
    [DataRow(200, "")]
    public void FileThatIsNoArchiveEndsTheInstallation(int length, string expected)
        => InDirectory(directory =>
        {
            var archive = Lean()[..length];

            var (result, _) = Install(directory, Serves(archive), Hashing.Sha256Hex(archive));

            Assert.AreEqual(LeanInstallOutcome.Unavailable, result.Outcome);
            StringAssert.Contains(result.Diagnostic, expected);
            AssertNothingInstalled(directory);
        });

    [TestMethod]
    public void RemainsOfAnInterruptedRunAreReplaced()
        => InDirectory(directory =>
        {
            var remains = Directory.CreateDirectory(Path.Combine(directory, "lean", ".incomplete", "unpacked", "old")).FullName;
            File.WriteAllText(Path.Combine(remains, "half"), "");
            var archive = Lean();

            var (result, _) = Install(directory, Serves(archive), Hashing.Sha256Hex(archive));

            Assert.AreEqual(LeanInstallOutcome.Installed, result.Outcome, result.Diagnostic);
        });

    [TestMethod]
    public void MissingLocalArchiveIsReported()
        => InDirectory(directory =>
        {
            var (result, _) = Install(directory, Serves([]), new string('0', 64), Path.Combine(directory, "absent.zip"));

            Assert.AreEqual(LeanInstallOutcome.Unavailable, result.Outcome);
            StringAssert.Contains(result.Diagnostic, "absent.zip");
            Assert.DoesNotContain("SELVAGE_HOME", result.Diagnostic);
        });

    [TestMethod]
    public void CancelledInstallationStopsAndLeavesNothing()
        => InDirectory(directory =>
        {
            var archive = Lean();

            Assert.Throws<OperationCanceledException>(() => Install(directory, Serves(archive), Hashing.Sha256Hex(archive), ct: new CancellationToken(true)));

            AssertNothingInstalled(directory);
        });

    /// <summary>Cancels when the text is written.</summary>
    private sealed class CancelsAt(string text, CancellationTokenSource source) : StringWriter
    {
        public override void WriteLine(string? value)
        {
            base.WriteLine(value);
            if (value!.Contains(text, StringComparison.Ordinal))
            {
                source.Cancel();
            }
        }
    }

    // issue 455
    [TestMethod]
    public void CancellationWhileUnpackingStopsAndLeavesNothing()
        => InDirectory(directory =>
        {
            var archive = Lean();
            using var source = new CancellationTokenSource();
            using var output = new CancelsAt("unpacking Lean to", source);

            Assert.Throws<OperationCanceledException>(() => new LeanInstaller(Serves(archive))
                .InstallAsync(Path.Combine(directory, "lean", "v9.9.9"), Address, Hashing.Sha256Hex(archive), null, output, source.Token).GetAwaiter().GetResult());

            StringAssert.Contains(output.ToString(), "unpacking Lean to");
            AssertNothingInstalled(directory);
        });

    [TestMethod]
    public void OnlyOneBuildInstallsAtATime()
        => InDirectory(directory =>
        {
            var archive = Lean();
            var server = Serves(archive);
            var parent = Directory.CreateDirectory(Path.Combine(directory, "lean")).FullName;
            using var output = new StringWriter();
            using (new FileStream(Path.Combine(parent, ".lock"), FileMode.Create, FileAccess.ReadWrite, FileShare.None))
            {
                // The cancelled token ends the wait at once; the test does not wait for time to pass.
                Assert.Throws<OperationCanceledException>(() => new LeanInstaller(server)
                    .InstallAsync(Path.Combine(parent, "v9.9.9"), Address, Hashing.Sha256Hex(archive), null, output, new CancellationToken(true)).GetAwaiter().GetResult());
            }

            StringAssert.Contains(output.ToString(), "another build is installing Lean");
            Assert.AreEqual(0, server.Requests);
            Assert.AreEqual(LeanInstallOutcome.Installed, Install(directory, server, Hashing.Sha256Hex(archive)).Result.Outcome, "The released lock is free again.");
        });

    private static string WriteLock(string directory, Action<JsonObject>? change = null, string toolchain = "leanprover/lean4:v9.9.9", string url = "https://lean.invalid/lean.zip", string? sha256 = null)
    {
        var root = new JsonObject
        {
            ["schema"] = ToolchainLock.SchemaId,
            ["leanToolchain"] = toolchain,
            ["leanArchives"] = new JsonObject { [Toolchain.Platform] = new JsonObject { ["url"] = url, ["sha256"] = sha256 ?? Hashing.Sha256Hex(Lean()) } },
            ["verifierSdk"] = new JsonObject { ["version"] = "11.0.100", ["rollForward"] = "patch" },
            ["platform"] = new JsonObject { ["os"] = "linux", ["architecture"] = "x64" },
            ["allowedAxioms"] = new JsonArray(),
            ["verifyReportSchema"] = LeanRunner.ReportSchema,
        };
        change?.Invoke(root);
        var path = Path.Combine(directory, "lock.json");
        File.WriteAllText(path, root.ToJsonString());
        return path;
    }

    private static void WithHome(Action<string, ProcessState> test)
        => InDirectory(directory =>
        {
            using var state = new ProcessState();
            Environment.SetEnvironmentVariable("SELVAGE_HOME", directory);
            Environment.SetEnvironmentVariable("ELAN_HOME", Path.Combine(directory, "elan"));
            Environment.SetEnvironmentVariable("SELVAGE_LAKE", null);
            test(directory, state);
        });

    private static int Setup(params string[] args) => Selvage.Cli.Program.Main(["setup", .. args]).GetAwaiter().GetResult();

    [TestMethod]
    public void SetupInstallsFromALocalArchiveAndTheToolsUseIt()
        => WithHome((home, state) =>
        {
            var file = Path.Combine(home, "fetched.zip");
            File.WriteAllBytes(file, Lean());
            var path = WriteLock(home, sha256: Hashing.Sha256File(file));
            Assert.IsNull(Toolchain.FindLean("leanprover/lean4:v9.9.9"));

            Assert.AreEqual(0, Setup("--lock", path, "--archive", file), state.Out);

            var installed = Path.Combine(home, "lean", "v9.9.9");
            Assert.AreEqual(installed, Toolchain.FindLean("leanprover/lean4:v9.9.9"));
            Toolchain.UseLean("leanprover/lean4:v9.9.9");
            Assert.AreEqual(Path.Combine(installed, "bin"), Environment.GetEnvironmentVariable("PATH")!.Split(Path.PathSeparator)[0]);
            Assert.AreEqual(0, Setup("--lock", path, "--archive", Path.Combine(home, "absent.zip")), "What is installed is not fetched again.");
        });

    [TestMethod]
    public void ToolchainOfElanIsUsedOnlyAtThePinnedVersion()
        => WithHome((home, _) =>
        {
            var bin = Directory.CreateDirectory(Path.Combine(home, "elan", "toolchains", "leanprover--lean4---v9.9.9", "bin")).FullName;
            File.WriteAllText(Path.Combine(bin, LakeFile), "");

            Assert.AreEqual(Path.GetDirectoryName(bin), Toolchain.FindLean("leanprover/lean4:v9.9.9"));
            Assert.AreEqual(0, Setup("--lock", WriteLock(home)));
            Assert.IsFalse(Directory.Exists(Path.Combine(home, "lean")), "Nothing is installed a second time.");

            var before = Environment.GetEnvironmentVariable("PATH");
            Assert.IsNull(Toolchain.FindLean("leanprover/lean4:v9.9.8"));
            Toolchain.UseLean("leanprover/lean4:v9.9.8");
            Assert.AreEqual(before, Environment.GetEnvironmentVariable("PATH"));

            Environment.SetEnvironmentVariable("ELAN_HOME", null);
            Assert.IsNull(Toolchain.FindLean("leanprover/lean4:v9.9.9"), "Without ELAN_HOME the default directory of elan counts.");
        });

    [TestMethod]
    public void SetupLeavesLeanToACallerWhoBringsIt()
        => WithHome((home, state) =>
        {
            Environment.SetEnvironmentVariable("SELVAGE_LAKE", Path.Combine(home, "own-lake"));

            Assert.AreEqual(0, Setup("--lock", WriteLock(home)));

            Assert.AreEqual("", state.Out);
            Assert.IsFalse(Directory.Exists(Path.Combine(home, "lean")));
        });

    [TestMethod]
    public void SetupInstallsLeanIfTheVariableOfTheCallerIsEmpty()
        => WithHome((home, state) =>
        {
            Environment.SetEnvironmentVariable("SELVAGE_LAKE", "");
            var file = Path.Combine(home, "fetched.zip");
            File.WriteAllBytes(file, Lean());

            Assert.AreEqual(0, Setup("--lock", WriteLock(home), "--archive", file), state.Out);

            Assert.AreEqual(Path.Combine(home, "lean", "v9.9.9"), Toolchain.FindLean("leanprover/lean4:v9.9.9"));
        });

    /// <summary>The build asks before it starts the target with the download. The answer of a lock or an SDK that is refused is an error and not "missing".</summary>
    [TestMethod]
    public void CheckAnswersWhetherLeanIsThereAndInstallsNothing()
        => WithHome((home, state) =>
        {
            var file = Path.Combine(home, "fetched.zip");
            File.WriteAllBytes(file, Lean());
            var path = WriteLock(home, sha256: Hashing.Sha256File(file));

            Assert.AreEqual(ExitCodes.Open, Setup("--check", "--lock", path, "--sdk", "11.0.100"));
            Assert.AreEqual("Selvage: Lean (leanprover/lean4:v9.9.9) is not installed yet; 'selvage setup' installs it.\n", state.Out.ReplaceLineEndings("\n"));
            Assert.IsFalse(Directory.Exists(Path.Combine(home, "lean")));

            Assert.AreEqual(ExitCodes.TechnicalError, Setup("--check", "--lock", path, "--sdk", "11.0.200"));
            StringAssert.Contains(state.Out, "Selvage: error SEL4009: This build runs with the .NET SDK 11.0.200;");

            Environment.SetEnvironmentVariable("SELVAGE_LAKE", Path.Combine(home, "own-lake"));
            Assert.AreEqual(0, Setup("--check", "--lock", path), "The caller brings Lean.");
            Environment.SetEnvironmentVariable("SELVAGE_LAKE", null);

            Assert.AreEqual(0, Setup("--lock", path, "--archive", file), state.Out);
            var before = state.Out;
            Assert.AreEqual(0, Setup("--check", "--lock", path, "--sdk", "11.0.100"));
            Assert.AreEqual(before, state.Out, "Lean is there, so there is nothing to say.");
            StringAssert.Contains(Selvage.Cli.HelpText.Usage, "selvage setup     --check");
        });

    /// <summary>The archive is at hand each time, so only the SDK decides whether Lean is unpacked.</summary>
    [TestMethod]
    [DataRow("11.0.200", false)]
    [DataRow("11.0.200", true)]
    [DataRow("10.0.405", false)]
    [DataRow("", false)]
    public void SetupRefusesTheSdkOfTheBuildBeforeItInstallsLean(string sdk, bool ownLake)
        => WithHome((home, state) =>
        {
            Environment.SetEnvironmentVariable("SELVAGE_LAKE", ownLake ? Path.Combine(home, "own-lake") : null);
            var file = Path.Combine(home, "fetched.zip");
            File.WriteAllBytes(file, Lean());

            Assert.AreEqual(ExitCodes.TechnicalError, Setup("--lock", WriteLock(home), "--archive", file, "--sdk", sdk));

            Assert.AreEqual($$"""
                Selvage: error SEL4009: This build runs with the .NET SDK {{(sdk.Length > 0 ? sdk : "(not recorded)")}}; the toolchain lock admits 11.0.100 (rollForward patch). Install such an SDK if there is none, and select it with a global.json: { "sdk": { "version": "11.0.100", "rollForward": "patch" } }.

                """.ReplaceLineEndings("\n"), state.Out);
            Assert.IsFalse(Directory.Exists(Path.Combine(home, "lean")));
        });

    [TestMethod]
    [DataRow("11.0.100")]
    [DataRow("11.0.199")]
    public void SetupInstallsLeanForAnSdkTheLockAdmits(string sdk)
        => WithHome((home, state) =>
        {
            var file = Path.Combine(home, "fetched.zip");
            File.WriteAllBytes(file, Lean());

            Assert.AreEqual(0, Setup("--lock", WriteLock(home), "--archive", file, "--sdk", sdk), state.Out);

            Assert.IsNotNull(Toolchain.FindLean("leanprover/lean4:v9.9.9"));
        });

    [TestMethod]
    public void SetupReportsEveryFailureAsABuildError()
        => WithHome((home, state) =>
        {
            var wrong = Path.Combine(home, "wrong.zip");
            File.WriteAllBytes(wrong, Archive("other"));
            (Func<string> Lock, string[] More, string Expected)[] cases =
            [
                (() => Path.Combine(home, "absent.json"), [], "Selvage: error SEL4009: The toolchain lock"),
                (() => WriteLock(home, o => o["unknown"] = 1), [], "Selvage: error SEL4009: The toolchain lock"),
                (() => WriteLock(home, o => o["schema"] = "selvage.toolchain-lock/0"), [], "Selvage: error SEL4009: Unknown schema of the toolchain lock 'selvage.toolchain-lock/0'."),
                (() => WriteLock(home, toolchain: "leanprover/lean4:../../x"), [], "Selvage: error SEL4009: The toolchain lock names no release of Lean"),
                (() => WriteLock(home, url: "http://lean.invalid/lean.zip"), [], "Selvage: error SEL4009: The toolchain lock names no https address"),
                (() => WriteLock(home, url: "lean.zip"), [], "Selvage: error SEL4009: The toolchain lock names no https address"),
                (() => WriteLock(home, o => o["leanArchives"] = new JsonObject()), [], $"names no archive for {Toolchain.Platform}"),
                (() => WriteLock(home, o => o.Remove("leanArchives")), [], "Selvage: error SEL4001: Lean (leanprover/lean4:v9.9.9) is not installed"),
                (() => WriteLock(home), ["--archive", wrong], "Selvage: error SEL4009: The Lean archive from"),
                (() => WriteLock(home), ["--archive", Path.Combine(home, "absent.zip")], "Selvage: error SEL4001: Lean could not be installed"),
            ];
            foreach (var (path, more, expected) in cases)
            {
                var before = state.Out.Length;

                Assert.AreEqual(ExitCodes.TechnicalError, Setup(["--lock", path(), .. more]), expected);

                StringAssert.Contains(state.Out[before..], expected);
                Assert.IsFalse(Directory.Exists(Path.Combine(home, "lean", "v9.9.9")));
            }
        });

    [TestMethod]
    public void TheLockOfTheRepositoryPinsAnArchiveOfItsOwnLeanVersion()
    {
        var toolLock = EvidenceJson.Read<ToolchainLock>(File.ReadAllText(Path.Combine(Repo.Root, "eng", "toolchain.lock.json")));
        var version = toolLock.LeanToolchain.Split(":v")[1];

        // issue 339: Macs with an Apple processor. Those with an Intel processor have no archive, because no run shows that it works there.
        var files = new Dictionary<string, string> { ["win-x64"] = "windows", ["linux-x64"] = "linux", ["osx-arm64"] = "darwin_aarch64" };
        CollectionAssert.AreEquivalent(files.Keys, toolLock.LeanArchives!.Keys);
        foreach (var (platform, archive) in toolLock.LeanArchives)
        {
            Assert.AreEqual($"https://github.com/leanprover/lean4/releases/download/v{version}/lean-{version}-{files[platform]}.zip", archive.Url);
            StringAssert.Matches(archive.Sha256, new Regex("^[0-9a-f]{64}$"));
        }

        Assert.HasCount(files.Count, toolLock.LeanArchives.Values.Select(a => a.Sha256).ToHashSet(), "Each archive has a digest of its own.");
    }

    // issue 339
    [TestMethod]
    [DataRow("OSX", Architecture.Arm64, "osx-arm64")]
    [DataRow("OSX", Architecture.X64, "osx-x64")]
    [DataRow("WINDOWS", Architecture.X64, "win-x64")]
    [DataRow("LINUX", Architecture.X64, "linux-x64")]
    [DataRow("LINUX", Architecture.Arm64, "linux-arm64")]
    [DataRow("FREEBSD", Architecture.X64, "other-x64")]
    public void EveryPlatformHasTheNameOfTheLock(string system, Architecture architecture, string name)
        => Assert.AreEqual(name, Toolchain.PlatformName(OSPlatform.Create(system), architecture));

    // issue 339
    [TestMethod]
    public void ThisPlatformIsNamedByItsSystemAndProcessor()
    {
        var system = new[] { OSPlatform.Windows, OSPlatform.Linux, OSPlatform.OSX }.Single(RuntimeInformation.IsOSPlatform);

        Assert.AreEqual(Toolchain.PlatformName(system, RuntimeInformation.OSArchitecture), Toolchain.Platform);
    }
}
