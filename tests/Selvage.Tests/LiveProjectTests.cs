using Selvage.Cli.Live;

namespace Selvage.Tests;

/// <summary>A project as a build leaves it, without a build: the command line of the compiler and the file for the editor.</summary>
internal sealed class BuiltProject : IDisposable
{
    private readonly TempDirectory _root = new();
    private readonly List<string> _sources = [];

    public const string Rule = """
        using Selvage;
        namespace N;
        public static class T
        {
            [Verify]
            public static long Outstanding(long total, long paid)
            {
                Spec.Requires(total >= 0L && paid >= 0L);
                Spec.Ensures((long result) => result >= 0L);
                return total > paid ? checked(total - paid) : 0L;
            }
        }
        """;

    public BuiltProject(params (string Name, string Text)[] files)
    {
        Directory.CreateDirectory(Path.Combine(Home, "obj", "generated"));
        File.WriteAllText(Project, "<Project />");
        File.WriteAllText(Lock, "{}");
        foreach (var (name, text) in files.Length == 0 ? [("T.cs", Rule)] : files)
        {
            _sources.Add(Write(name, text));
        }

        Build();
    }

    public string Home => Path.Combine(_root.Path, "app");
    public string Project => Path.Combine(Home, "A.csproj");
    public string Lock => Path.Combine(_root.Path, "lock.json");
    public string Compilation => Path.Combine(Home, "obj", "A.compilation.txt");
    public string Generation => Directory.CreateDirectory(Path.Combine(_root.Path, "generation")).FullName;
    public string Source => _sources[0];
    public string LiveFile => LiveProject.FileOf(Project);

    public string Write(string name, string text)
    {
        var path = Path.GetFullPath(Path.Combine(Home, name));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // nosemgrep: csharp.lang.security.filesystem.unsafe-path-combine.unsafe-path-combine - a name written in the test, in its own directory
        File.WriteAllText(path, text);
        return path;
    }

    public void Build(IEnumerable<string>? generated = null, params string[] options)
    {
        List<string> references = [.. TestAssemblies.Runtime.Select(r => r.Display!), typeof(VerifyAttribute).Assembly.Location, typeof(System.Linq.Expressions.Expression).Assembly.Location,
            Path.Combine(Path.GetDirectoryName(typeof(object).Assembly.Location)!, "netstandard.dll")];
        File.WriteAllLines(Compilation,
        [
            "project=" + Project, "configuration=Debug", "assemblyName=A", "targetPath=A.dll", "sdk=11.0.100", "compilerPath=" + typeof(CSharpCompilation).Assembly.Location, "output=" + Path.Combine(Home, "obj", "A.dll"),
            "generatedDirectory=" + Path.Combine(Home, "obj", "generated"), "form=build", "beside=" + Path.Combine(Home, "bin"),
            "argument=/noconfig", "argument=/optimize+", "argument=/deterministic+", "argument=/nullable:enable", .. options.Select(o => "argument=" + o), .. references.Distinct().Select(r => "argument=/reference:" + r),
            "argument=/generatedfilesout:" + Path.Combine("obj", "generated"), "argument=/out:obj/A.dll", "argument=/target:library", "argument=/warnaserror+:CS8784,CS8785",
            .. _sources.Select(s => "argument=" + s), .. (generated ?? []).Select(g => "generated=" + g),
        ]);
        Leave();
    }

    public void Leave(params string[] more) => File.WriteAllLines(LiveFile,
    [
        "selvage.live/1", "project=" + Project, "compilation=" + Compilation, "lock=" + Lock, "proofs=" + _root.Path, "profile=p", "input=" + Hashing.Sha256File(Project).ToUpperInvariant() + "|" + Project, .. more,
    ]);

    public LiveProject Read()
    {
        var (project, problem) = LiveProject.Read(Project);
        Assert.IsNull(problem);
        return project!;
    }

    public void Dispose() => _root.Dispose();
}

/// <summary>What a build leaves for the editor, and what no longer fits to it (issue 376).</summary>
[TestClass]
public sealed class LiveProjectTests
{
    [TestMethod]
    public void TheFileOfTheBuildIsRead()
    {
        using var built = new BuiltProject();
        var project = built.Read();
        Assert.AreEqual((built.Project, built.Compilation, built.Lock, "p", null), (project.Path, project.Compilation, project.Lock, project.Profile, project.Known));
        Assert.IsNull(project.Outdated());
        Assert.IsNotNull(project.Proofs);
        built.Leave("known=" + Path.Combine(built.Home, "selvage.proofs.json"));
        Assert.AreEqual(Path.Combine(built.Home, "selvage.proofs.json"), built.Read().Known);
    }

    /// <summary>A project without a Lean package of its own is verified against the library of the machine (issue 210), so the build names none.</summary>
    [TestMethod]
    public void AProjectWithoutAPackageOfItsOwnNamesNone()
    {
        using var built = new BuiltProject();
        File.WriteAllLines(built.LiveFile, File.ReadAllLines(built.LiveFile).Where(l => !l.StartsWith("proofs=", StringComparison.Ordinal)));
        Assert.IsNull(built.Read().Proofs);
    }

    [TestMethod]
    [DataRow("selvage.live/2", "another version")]
    [DataRow("selvage.live/1", "another version")]
    [DataRow("", "another version")]
    public void AFileThatIsNotCompleteIsRefused(string text, string why)
    {
        using var built = new BuiltProject();
        File.WriteAllText(built.LiveFile, text);
        StringAssert.Contains(LiveProject.Read(built.Project).Problem, why);
    }

    [TestMethod]
    public void EveryLineHasToFit()
    {
        using var built = new BuiltProject();
        foreach (var wrong in new[] { "profile=q", "nonsense", "input=abc" })
        {
            built.Leave(wrong);
            StringAssert.Contains(LiveProject.Read(built.Project).Problem, "Build the project again");
        }

        built.Leave();
        File.Copy(built.LiveFile, LiveProject.FileOf(Path.Combine(built.Home, "B.csproj")));
        StringAssert.Contains(LiveProject.Read(Path.Combine(built.Home, "B.csproj")).Problem, "another project");
        StringAssert.Contains(LiveProject.Read(Path.Combine(built.Home, "C.csproj")).Problem, "Build it once");
        built.Leave("contracts=/other/Rules.csproj");
        StringAssert.Contains(LiveProject.Read(built.Project).Problem, "in the build only");
        File.Delete(built.LiveFile);
        Directory.CreateDirectory(built.LiveFile);
        Assert.IsNotNull(LiveProject.Read(built.Project).Problem);
    }

    [TestMethod]
    public void AChangedProjectFileNeedsABuild()
    {
        using var built = new BuiltProject();
        File.AppendAllText(built.Project, " ");
        StringAssert.Contains(built.Read().Outdated(), "was changed after the last build");
        StringAssert.Contains(new LiveCompiler().Compile(built.Read(), new Dictionary<string, string>(), built.Generation, CancellationToken.None).Problem, "was changed after the last build");
        File.Delete(built.Project);
        StringAssert.Contains(built.Read().Outdated(), "cannot be read");
    }
}

/// <summary>The assembly of the text in an editor (issue 376).</summary>
[TestClass]
public sealed class LiveCompilerTests
{
    private static readonly IReadOnlyDictionary<string, string> None = new Dictionary<string, string>();

    private static LiveSnapshot Snapshot(LiveCompiler compiler, BuiltProject built, IReadOnlyDictionary<string, string>? buffers = null)
    {
        var (snapshot, problem) = compiler.Compile(built.Read(), buffers ?? None, built.Generation, CancellationToken.None);
        Assert.IsNull(problem);
        return snapshot!;
    }

    private static string? Problem(LiveCompiler compiler, BuiltProject built, IReadOnlyDictionary<string, string>? buffers = null)
    {
        var (snapshot, problem) = compiler.Compile(built.Read(), buffers ?? None, built.Generation, CancellationToken.None);
        Assert.IsNull(snapshot);
        return problem;
    }

    private static Dictionary<string, string> Buffer(string path, string text) => new() { [path] = text };

    [TestMethod]
    public void TheTextOfTheEditorIsCompiledAndNothingOfTheProjectIsWritten()
    {
        using var built = new BuiltProject();
        var before = Directory.GetFiles(built.Home, "*", SearchOption.AllDirectories).ToDictionary(f => f, Hashing.Sha256File);
        var compiler = new LiveCompiler();
        var saved = Snapshot(compiler, built);
        var first = Hashing.Sha256File(saved.Bound.TargetPath!);
        Assert.IsFalse(saved.Changed);
        Assert.HasCount(1, saved.Bound.CodeRules);

        var edited = Snapshot(compiler, built, Buffer(built.Source, BuiltProject.Rule.Replace("total > paid", "total >= paid", StringComparison.Ordinal)));
        Assert.IsTrue(edited.Changed);
        Assert.AreNotEqual(first, Hashing.Sha256File(edited.Bound.TargetPath!));
        Assert.IsTrue(File.Exists(Path.ChangeExtension(edited.Bound.TargetPath!, ".pdb")));

        // Undone, the bytes are the first ones again.
        Assert.AreEqual(first, Hashing.Sha256File(Snapshot(compiler, built, Buffer(built.Source, BuiltProject.Rule)).Bound.TargetPath!));
        CollectionAssert.AreEquivalent(before.ToList(), Directory.GetFiles(built.Home, "*", SearchOption.AllDirectories).ToDictionary(f => f, Hashing.Sha256File).ToList());
    }

    /// <summary>The compiler that has seen every earlier text gives the same bytes and rules as one that sees the last text only.</summary>
    [TestMethod]
    public void ACompilationThatGrewIsTheSameAsACleanOne()
    {
        const string other = "namespace N; public static class U { public static long Twice(long n) => n; public static long Twice(int n) => n; }";
        using var built = new BuiltProject(("T.cs", BuiltProject.Rule), ("U.cs", other));
        var second = Path.Combine(built.Home, "U.cs");
        Dictionary<string, string>[] edits =
        [
            Buffer(built.Source, "// a comment moves the lines\n" + BuiltProject.Rule), Buffer(built.Source, BuiltProject.Rule.Replace("total >= 0L &&", "total >= 1L &&", StringComparison.Ordinal)),
            Buffer(built.Source, BuiltProject.Rule.Replace(": 0L", ": U.Twice(0)", StringComparison.Ordinal)),
            // Another overload is taken although the calling file stays as it is.
            new() { [built.Source] = BuiltProject.Rule.Replace(": 0L", ": U.Twice(0)", StringComparison.Ordinal), [second] = other.Replace("public static long Twice(int n) => n;", "", StringComparison.Ordinal) },
            // A type before all others moves every token.
            Buffer(built.Source, BuiltProject.Rule.Replace("public static class T", "public static class A { public static int F() => 1; }\npublic static class T", StringComparison.Ordinal)),
            Buffer(second, "namespace N; public static partial class U;"), [],
        ];
        var grown = new LiveCompiler();
        foreach (var edit in edits)
        {
            var live = Snapshot(grown, built, edit);
            var (bytes, symbols) = (Hashing.Sha256File(live.Bound.TargetPath!), Hashing.Sha256File(Path.ChangeExtension(live.Bound.TargetPath!, ".pdb")));
            var clean = Snapshot(new LiveCompiler(), built, edit);
            Assert.AreEqual((Hashing.Sha256File(clean.Bound.TargetPath!), Hashing.Sha256File(Path.ChangeExtension(clean.Bound.TargetPath!, ".pdb"))), (bytes, symbols));
            CollectionAssert.AreEqual(clean.Bound.Digests.ToList(), live.Bound.Digests.ToList());
            CollectionAssert.AreEqual(clean.Bound.CodeRules.Select(s => (s.Id, s.File, s.Line, s.Column)).ToList(), live.Bound.CodeRules.Select(s => (s.Id, s.File, s.Line, s.Column)).ToList());
        }
    }

    [TestMethod]
    public void OnlyWhatChangedIsParsedAgain()
    {
        using var built = new BuiltProject(("T.cs", BuiltProject.Rule), ("U.cs", "class U;"), ("V.cs", "class V;"));
        var compiler = new LiveCompiler();
        Snapshot(compiler, built);
        Assert.AreEqual(3, compiler.Parsed);
        Snapshot(compiler, built);
        Assert.AreEqual(3, compiler.Parsed);
        Snapshot(compiler, built, Buffer(built.Source, BuiltProject.Rule + "\n"));
        Assert.AreEqual(4, compiler.Parsed);

        // A file that another program has written, for example the change of a branch.
        built.Write("U.cs", "class U2;");
        Snapshot(compiler, built, Buffer(built.Source, BuiltProject.Rule + "\n"));
        Assert.AreEqual(5, compiler.Parsed);

        // Another command line changes how every file is read.
        built.Build(null, "/define:X");
        Snapshot(compiler, built);
        Assert.AreEqual(8, compiler.Parsed);
    }

    [TestMethod]
    public void ConditionalCodeIsReadWithTheSymbolsOfTheBuild()
    {
        using var built = new BuiltProject(("T.cs", BuiltProject.Rule.Replace("return total", "#if STRICT\n        return 1L;\n#endif\n        return total", StringComparison.Ordinal)));
        var compiler = new LiveCompiler();
        var plain = Hashing.Sha256File(Snapshot(compiler, built).Bound.TargetPath!);
        built.Build(null, "/define:STRICT");
        Assert.AreNotEqual(plain, Hashing.Sha256File(Snapshot(compiler, built).Bound.TargetPath!));
    }

    [TestMethod]
    public void WhatCannotBeJudgedIsNamed()
    {
        using var built = new BuiltProject();
        var compiler = new LiveCompiler();
        StringAssert.Contains(Problem(compiler, built, Buffer(built.Source, BuiltProject.Rule + "}")), "does not compile");
        StringAssert.Contains(Problem(compiler, built, Buffer(built.Source, BuiltProject.Rule.Replace("result >= 0L", "result.ToString() == paid.ToString()", StringComparison.Ordinal))), "A contract cannot be read");
        // After an error the next good text is judged as if nothing had been.
        Snapshot(compiler, built, Buffer(built.Source, BuiltProject.Rule));

        built.Build(null, "/optimize-");
        StringAssert.Contains(Problem(compiler, built), "without its optimised form");
        built.Build(null, "/appconfig:none.config");
        Assert.IsNotNull(Problem(compiler, built));
        File.WriteAllText(built.Compilation, "x");
        StringAssert.Contains(Problem(compiler, built), "unknown entry");
        File.Delete(built.Compilation);
        StringAssert.Contains(Problem(compiler, built), "were not found");
    }

    [TestMethod]
    public void AFileOfTheProjectThatIsGoneNeedsABuild()
    {
        using var built = new BuiltProject(("T.cs", BuiltProject.Rule), ("U.cs", "class U;"));
        var compiler = new LiveCompiler();
        Snapshot(compiler, built);
        File.Delete(Path.Combine(built.Home, "U.cs"));
        StringAssert.Contains(Problem(compiler, built), "U.cs");
    }

    // issue 510
    [TestMethod]
    [DataRow("Storage/bin/New.cs", true)]
    [DataRow("bin/New.cs", false)]
    [DataRow(".claude/x/New.cs", false)]
    public void ANewFileNeedsABuildWhereTheSdkCompilesIt(string name, bool counts)
    {
        using var built = new BuiltProject();
        var added = Path.Combine(built.Home, name);
        void Look(IReadOnlyDictionary<string, string> buffers)
        {
            var (snapshot, problem) = new LiveCompiler().Compile(built.Read(), buffers, built.Generation, CancellationToken.None);
            Assert.AreEqual(counts, problem?.Contains("is newer than the last build", StringComparison.Ordinal) ?? false, problem);
            Assert.AreEqual(counts, snapshot is null, problem);
        }

        Look(Buffer(added, "class New;"));
        built.Write(name, "class New;");
        File.SetLastWriteTimeUtc(added, File.GetLastWriteTimeUtc(built.Compilation).AddHours(1));
        Look(new Dictionary<string, string>());
    }

    /// <summary>A new file can change which method a call takes, and only MSBuild knows whether it belongs to the project.</summary>
    [TestMethod]
    public void ANewFileNeedsABuild()
    {
        using var built = new BuiltProject();
        var compiler = new LiveCompiler();
        var added = Path.Combine(built.Home, "New.cs");
        StringAssert.Contains(Problem(compiler, built, Buffer(added, "class New;")), "is newer than the last build");
        File.WriteAllText(added, "class New;");
        File.SetLastWriteTimeUtc(added, File.GetLastWriteTimeUtc(built.Compilation).AddHours(1));
        StringAssert.Contains(Problem(compiler, built), "is newer than the last build");

        // The neighbours: a file the last build knew and left out, one of the output, and one of another directory.
        File.SetLastWriteTimeUtc(added, File.GetLastWriteTimeUtc(built.Compilation).AddHours(-1));
        built.Write("obj/Made.cs", "class Made;");
        File.SetLastWriteTimeUtc(Path.Combine(built.Home, "obj", "Made.cs"), DateTime.UtcNow.AddHours(1));
        Snapshot(compiler, built, new Dictionary<string, string> { [Path.Combine(Path.GetDirectoryName(built.Home)!, "Else.cs")] = "" });
    }

    [TestMethod]
    public void ALinkedFileCountsLikeOneOfItsOwnDirectory()
    {
        using var built = new BuiltProject(("../shared/T.cs", BuiltProject.Rule));
        var changed = Snapshot(new LiveCompiler(), built, Buffer(built.Source, "\n" + BuiltProject.Rule));
        Assert.IsTrue(changed.Changed);
        Assert.AreEqual((built.Source, 7), (changed.Bound.CodeRules.Single().File, changed.Bound.CodeRules.Single().Line));
    }

    [TestMethod]
    public void TheOutputOfAGeneratorHoldsForTheSavedTextOnly()
    {
        using var built = new BuiltProject();
        var generated = built.Write("obj/generated/G.cs", "namespace N; public static class G;");
        built.Build([generated]);
        var compiler = new LiveCompiler();
        Snapshot(compiler, built, Buffer(built.Source, BuiltProject.Rule));
        StringAssert.Contains(Problem(compiler, built, Buffer(built.Source, BuiltProject.Rule + "\n")), "source generators");
    }

    [TestMethod]
    public void ACancelledCallerGetsNoSnapshot()
    {
        using var built = new BuiltProject();
        Assert.ThrowsExactly<OperationCanceledException>(() => new LiveCompiler().Compile(built.Read(), None, built.Generation, new CancellationToken(true)));
    }

    /// <summary>The proof file starts with the text whose state is kept. Another beginning would cost time and gain nothing (issue 377).</summary>
    [TestMethod]
    [DataRow("-- c\nimport A\nimport B\n\nopen A\nimport C\n", "-- c\nimport A\nimport B\n\n")]
    [DataRow("import A\r\n\r\n-- c\r\ndef x := 1", "import A\r\n\r\n-- c\r\n")]
    [DataRow("import A", "import A")]
    [DataRow("-- only a comment\n", "")]
    [DataRow("def x := 1\nimport A\n", "")]
    [DataRow("", "")]
    public void TheHeaderIsTheBeginningOfTheFileToTheLetter(string file, string header) => Assert.AreEqual(header, PreparedLean.Header(file));
}
