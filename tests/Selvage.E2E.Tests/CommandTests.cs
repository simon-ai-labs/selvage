namespace Selvage.E2E.Tests;

/// <summary>catalog, bind and emit-lean: what the tool derives from a project, without proving anything.</summary>
[TestClass]
public sealed class DerivationTests
{
    [TestMethod]
    public async Task CatalogPrintsTheRequiredSetDerivedFromTheSource()
    {
        var sample = await Shared.SampleAsync();

        var run = await Cli.RunAsync("catalog", "--project", sample.Fixture.ProjectPath);

        Assert.AreEqual(0, run.ExitCode, run.ToString());
        var loaded = CatalogLoader.Load(run.Out);
        Assert.IsTrue(loaded.Ok, string.Join("; ", loaded.Errors));
        var rules = CatalogLoader.RequiredSet(loaded.Catalog!, E2E.Profile).Select(r => r.Rule).ToList();
        CollectionAssert.AreEquivalent(new[] { "Outstanding", "Pick" }, rules.Select(r => r.Title).ToList());
        Assert.IsTrue(rules.All(r => r.Target.Assembly == "Sample" && r.Statement.Kind == "contract" && r.Proof.Kind == ProofKind.Automated));
        Assert.AreEqual("System.Int64 Sample.Amounts::Pick(System.Boolean,System.Int64,System.Int64)", rules.Single(r => r.Title == "Pick").Target.Signature);
        CollectionAssert.AreEqual(rules.Select(r => r.Id).Order(StringComparer.Ordinal).ToList(), rules.Select(r => r.Id).ToList(), "Rules are listed in a stable order.");
        Assert.AreEqual(E2E.ReadResult(sample.OutDir).CatalogVersion, loaded.Catalog!.CatalogVersion, "The same source yields the same catalog version as the verification run.");
    }

    [TestMethod]
    public async Task CatalogWritesToAFileInANewDirectory()
    {
        var sample = await Shared.SampleAsync();
        var file = Path.Combine(E2E.NewDirectory("catalog-out"), "review", "catalog.json");

        var run = await Cli.RunAsync("catalog", "--project", sample.Fixture.ProjectPath, "--profile", E2E.Profile, "--out", file);

        Assert.AreEqual(0, run.ExitCode, run.ToString());
        Assert.AreEqual("", run.Out);
        Assert.IsTrue(CatalogLoader.Load(File.ReadAllText(file)).Ok);
    }

    [TestMethod]
    public async Task CatalogReportsWhatKeepsAProjectFromHavingARequiredSet()
    {
        var sample = await Shared.SampleAsync();
        var unmarked = Fixture.Create("Unmarked", Sources.Unmarked);
        var faulty = Fixture.Create("Faulty", Sources.Faulty);

        var noProject = await Cli.RunAsync("catalog");
        var unknownProfile = await Cli.RunAsync("catalog", "--project", sample.Fixture.ProjectPath, "--profile", "net9-debug");
        var twice = await Cli.RunAsync("catalog", "--project", sample.Fixture.ProjectPath, "--project", sample.Fixture.ProjectPath);
        var noRules = await Cli.RunAsync("catalog", "--project", unmarked.ProjectPath);
        var unbindable = await Cli.RunAsync("catalog", "--project", faulty.ProjectPath);
        var unknownOption = await Cli.RunAsync("catalog", "--project", sample.Fixture.ProjectPath, "--bogus", "1");

        foreach (var run in new[] { noProject, unknownProfile, twice, noRules, unbindable, unknownOption })
        {
            Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
            Assert.AreEqual("", run.Out, "No catalog is printed on failure.");
        }

        StringAssert.Contains(noProject.Error, "--project");
        StringAssert.Contains(unknownProfile.Error, Codes.CatalogInvalid);
        StringAssert.Contains(unknownProfile.Error, "net9-debug");
        StringAssert.Contains(twice.Error, Codes.CatalogInvalid);
        StringAssert.Contains(twice.Error, E2E.ReadResult(sample.OutDir).Results[0].Rule);
        StringAssert.Contains(noRules.Error, Codes.CatalogInvalid);
        StringAssert.Contains(noRules.Error, "[Verify]");
        StringAssert.Contains(unbindable.Error, faulty.SourcePath + "(8,24): error SEL1009");
        StringAssert.Contains(unbindable.Error, faulty.SourcePath + "(17,39): error SEL1002");
        StringAssert.Contains(unbindable.Error, faulty.SourcePath + "(22,24): error SEL1005");
        StringAssert.Contains(unknownOption.Error, "--bogus");
    }

    [TestMethod]
    public async Task BindListsEveryRuleWithItsDigestAndWritesTheContractRepresentation()
    {
        var legacy = await Shared.LegacyAsync();
        var file = Path.Combine(E2E.NewDirectory("bind"), "contract.ir.json");

        var run = await Cli.RunAsync("bind", "--contracts", legacy.Fixture.ProjectPath, "--framework", "net11.0", "--configuration", "Release", "--out", file);

        Assert.AreEqual(0, run.ExitCode, run.ToString());
        StringAssert.Contains(run.Out, $"L01  {legacy.Digest}  System.Int64 Legacy.Calc::Twice(System.Int64)");
        var ir = E2E.ReadJson(file);
        Assert.AreEqual("selvage.contract-ir/1", ir["schema"]!.GetValue<string>());
        var rule = ir["rules"]!.AsArray().Single()!;
        Assert.AreEqual("L01", rule["rule"]!.GetValue<string>());
        Assert.AreEqual("Legacy", rule["target"]!["assembly"]!.GetValue<string>());
        Assert.IsTrue(File.Exists(legacy.Fixture.AssemblyPath), "Binding builds the project it reads.");
    }

    [TestMethod]
    public async Task BindingAProjectYieldsItsRulesDigestsAndTheBuiltAssembly()
    {
        var legacy = await Shared.LegacyAsync();

        var bound = await Cli.InToolEnvironmentAsync(() => ContractProject.BindAsync(legacy.Fixture.ProjectPath, "Release", CancellationToken.None));

        Assert.IsEmpty(bound.Errors);
        Assert.AreEqual("Legacy", bound.AssemblyName);
        Assert.AreEqual(legacy.Fixture.AssemblyPath, bound.TargetPath);
        Assert.AreEqual(legacy.Digest, bound.Digests["L01"]);
        Assert.AreEqual("System.Int64 Legacy.Calc::Twice(System.Int64)", bound.Rules["L01"].Target.Signature);
        Assert.IsEmpty(bound.CodeRules, "A contract chain declares no rule at a method.");
        StringAssert.Contains(bound.IrJson, "\"rule\": \"L01\"");
    }

    [TestMethod]
    public async Task BindReportsProjectsItCannotReadBuildOrBind()
    {
        var directory = E2E.NewDirectory("bind-errors");
        var faulty = Fixture.Create("Faulty", Sources.Faulty);
        var uncompilable = Fixture.Create("Uncompilable", Sources.Uncompilable);
        var malformed = Fixture.Create("Malformed", Sources.Unmarked);
        File.WriteAllText(malformed.ProjectPath, "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup>");

        var missing = await Cli.RunAsync("bind", "--contracts", Path.Combine(directory, "None.csproj"));
        var unbound = await Cli.RunAsync("bind", "--contracts", faulty.ProjectPath, "--out", Path.Combine(directory, "never.json"));
        var notBuilt = await Cli.RunAsync("bind", "--contracts", uncompilable.ProjectPath);
        var notRestored = await Cli.RunAsync("bind", "--contracts", malformed.ProjectPath, "--framework", "net11.0");
        var noOption = await Cli.RunAsync("bind");

        foreach (var run in new[] { missing, unbound, notBuilt, notRestored, noOption })
        {
            Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
            Assert.AreEqual("", run.Out);
        }

        StringAssert.Contains(missing.Error, "None.csproj");
        StringAssert.Contains(unbound.Error, "SEL1009");
        StringAssert.Contains(unbound.Error, "SEL1002");
        StringAssert.Contains(unbound.Error, "SEL1005");
        Assert.IsFalse(File.Exists(Path.Combine(directory, "never.json")));
        StringAssert.Contains(notBuilt.Error, "CS0103");
        Assert.IsGreaterThan(0, notRestored.Error.Trim().Length);
        StringAssert.Contains(noOption.Error, "--contracts");
    }

    /// <summary>The signature of <c>Sum</c> is outside the profile. With the clauses at its loop nothing said so, and the run was green.</summary>
    [TestMethod]
    public async Task BindNamesAMethodOutsideTheProfileThatHasClausesAtALoop() // issue 470
    {
        var fixture = Fixture.Create("LoopOutside", """
            using System;
            using Selvage;

            namespace LoopOutside;

            public static class Sums
            {
                [Verify]
                public static int Good(int a)
                {
                    Spec.Ensures((int r) => r == a);

                    return a;
                }

                [Verify]
                public static int Sum(int n, DateTime when)
                {
                    Spec.Requires(n >= 0);
                    Spec.Ensures((int r) => r == 999);

                    int i = 0;
                    while (i < n)
                    {
                        Spec.Invariant(() => i <= n);
                        Spec.Decreases(() => n - i);
                        i++;
                    }

                    return i;
                }
            }
            """);

        var run = await Cli.RunAsync("bind", "--contracts", fixture.ProjectPath);

        Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
        Assert.AreEqual("", run.Out);
        var lines = run.Error.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.HasCount(1, lines, run.ToString());
        StringAssert.Contains(lines[0], fixture.SourcePath + "(17,23): error SEL1009");
        StringAssert.Contains(lines[0], "parameter type System.DateTime is outside the profile");
    }

    [TestMethod]
    public async Task EmitLeanPrintsTheContractOfOneRule()
    {
        var legacy = await Shared.LegacyAsync();

        var run = await Cli.RunAsync("emit-lean", "--contracts", legacy.Fixture.ProjectPath, "--rule", "L01");

        Assert.AreEqual(0, run.ExitCode, run.ToString());
        StringAssert.Contains(run.Out, "def contract : Selvage.Contract where");
        StringAssert.Contains(run.Out, "params := [Selvage.Ty.int64]");
        StringAssert.Contains(run.Out, "(Selvage.Expr.const (Selvage.Val.int64 1000))");
        StringAssert.Contains(run.Out, "Selvage.Op2.add true", "The checked addition of the postcondition is kept as checked.");
    }

    [TestMethod]
    public async Task EmitLeanRejectsAnUnknownRuleAndAnUnbindableProject()
    {
        var legacy = await Shared.LegacyAsync();
        var faulty = Fixture.Create("Faulty", Sources.Faulty);

        var unknown = await Cli.RunAsync("emit-lean", "--contracts", legacy.Fixture.ProjectPath, "--rule", "L99");
        var unbound = await Cli.RunAsync("emit-lean", "--contracts", faulty.ProjectPath, "--framework", "net11.0", "--rule", "L01");
        var noRule = await Cli.RunAsync("emit-lean", "--contracts", legacy.Fixture.ProjectPath);

        foreach (var run in new[] { unknown, unbound, noRule })
        {
            Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
            Assert.AreEqual("", run.Out);
        }

        StringAssert.Contains(unknown.Error, Codes.ContractMissing);
        StringAssert.Contains(unknown.Error, "L99");
        StringAssert.Contains(unbound.Error, "SEL1009");
        StringAssert.Contains(unbound.Error, Codes.ContractMissing);
        StringAssert.Contains(noRule.Error, "--rule");
    }
}

/// <summary>doctor: the tool's own diagnosis of the environment.</summary>
[TestClass]
public sealed class DoctorTests
{
    private static int Lines(CliResult run) => run.Out.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length;

    [TestMethod]
    public async Task CompleteEnvironmentIsConfirmedLineByLine()
    {
        var pinned = E2E.ReadJson(E2E.LockPath);

        var run = await Cli.RunAsync("doctor", "--lock", E2E.LockPath, "--proofs", E2E.ProofRoot);

        Assert.AreEqual(0, run.ExitCode, run.ToString());
        Assert.AreEqual("", run.Error);
        Assert.AreEqual(7, Lines(run), run.Out);
        StringAssert.Contains(run.Out, pinned["leanToolchain"]!.GetValue<string>());
        StringAssert.Contains(run.Out, pinned["verifierSdk"]!["version"]!.GetValue<string>());

        // Without a proof package there is nothing to say about it.
        var withoutProofs = await Cli.RunAsync("doctor", "--lock", E2E.LockPath);
        Assert.AreEqual(0, withoutProofs.ExitCode, withoutProofs.ToString());
        Assert.AreEqual(4, Lines(withoutProofs), withoutProofs.Out);
    }

    [TestMethod]
    public async Task LockThatDoesNotMatchTheInstalledToolsIsIncomplete()
    {
        var other = E2E.LockWith(l =>
        {
            l["leanToolchain"] = "leanprover/lean4:v0.0.1";
            l["verifierSdk"]!["version"] = "99.0.100";
        });

        var run = await Cli.RunAsync("doctor", "--lock", other);

        Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
        StringAssert.Contains(run.Out, "leanprover/lean4:v0.0.1");
        StringAssert.Contains(run.Out, "99.0.100");
        Assert.AreEqual(4, Lines(run), run.Out);
    }

    [TestMethod]
    public async Task UnreadableLockIsReportedAndTheToolsAreStillChecked()
    {
        var directory = E2E.NewDirectory("doctor");
        var invalid = Path.Combine(directory, "invalid.json");
        File.WriteAllText(invalid, "{ \"schema\": ");

        var absent = await Cli.RunAsync("doctor", "--lock", Path.Combine(directory, "none.json"));
        var unreadable = await Cli.RunAsync("doctor", "--lock", invalid);
        var noOption = await Cli.RunAsync("doctor");
        var unknownOption = await Cli.RunAsync("doctor", "--lock", E2E.LockPath, "--bogus", "1");

        Assert.AreEqual(ExitCodes.TechnicalError, absent.ExitCode, absent.ToString());
        Assert.AreEqual(ExitCodes.TechnicalError, unreadable.ExitCode, unreadable.ToString());
        StringAssert.Contains(absent.Out, "none.json");
        Assert.AreEqual(3, Lines(absent), "The lock line, the prover line and the summary: " + absent.Out);
        Assert.AreEqual(3, Lines(unreadable), unreadable.Out);
        Assert.AreEqual(ExitCodes.TechnicalError, noOption.ExitCode, noOption.ToString());
        StringAssert.Contains(noOption.Error, "--lock");
        Assert.AreEqual(ExitCodes.TechnicalError, unknownOption.ExitCode, unknownOption.ToString());
        StringAssert.Contains(unknownOption.Error, "--bogus");
    }

    [TestMethod]
    public async Task MissingProverIsReportedFromOptionAndEnvironment()
    {
        var missing = Path.Combine(E2E.NewDirectory("no-tool"), "lake");

        var byOption = await Cli.RunAsync("doctor", "--lock", E2E.LockPath, "--lake", missing);
        var byEnvironment = await Cli.RunAsync(new Dictionary<string, string?> { ["SELVAGE_LAKE"] = missing }, "doctor", "--lock", E2E.LockPath);

        foreach (var run in new[] { byOption, byEnvironment })
        {
            Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
            Assert.AreEqual(4, Lines(run), "Lock, prover, SDK and summary: " + run.Out);
            StringAssert.Contains(run.Out, "selvage doctor");
        }
    }

    [TestMethod]
    public async Task ProofPackageThatIsUnresolvedOrBreaksThePolicyIsIncomplete()
    {
        var empty = E2E.NewDirectory("empty-proofs");
        var withViolation = E2E.NewDirectory("bad-proofs");
        File.WriteAllText(Path.Combine(withViolation, "Bad.lean"), "axiom cheat : False\n");

        var unresolved = await Cli.RunAsync("doctor", "--lock", E2E.LockPath, "--proofs", empty);
        var violating = await Cli.RunAsync("doctor", "--lock", E2E.LockPath, "--proofs", withViolation);

        Assert.AreEqual(ExitCodes.TechnicalError, unresolved.ExitCode, unresolved.ToString());
        Assert.AreEqual(7, Lines(unresolved), unresolved.Out);
        Assert.AreEqual(ExitCodes.TechnicalError, violating.ExitCode, violating.ToString());
        StringAssert.Contains(violating.Out, "Bad.lean:1");
    }
}

/// <summary>init: creating the Lean proof package of a project with the real lake.</summary>
[TestClass]
public sealed class InitTests
{
    [TestMethod]
    public async Task InitCreatesASelfContainedPackageAndNeverOverwritesTheUsersFiles()
    {
        var proofs = Path.Combine(E2E.NewDirectory("init"), "proofs");
        string[] args = ["init", "--proofs", proofs, "--name", "Ledger.Core", "--lock", E2E.LockPath, "--library", E2E.NewLibrary()];

        var first = await Cli.RunAsync(args);

        Assert.AreEqual(0, first.ExitCode, first.ToString());
        var lakefile = File.ReadAllText(Path.Combine(proofs, "lakefile.toml"));
        StringAssert.Contains(lakefile, "name = \"selvage_proofs\"");
        StringAssert.Contains(lakefile, "name = \"Ledger\"");
        Assert.IsFalse(lakefile.Contains("[[require]]", StringComparison.Ordinal), "The package needs nothing but Lean.");
        Assert.IsFalse(lakefile.Contains('\r'), "Generated files use line feeds only.");
        Assert.AreEqual(E2E.ReadJson(E2E.LockPath)["leanToolchain"]!.GetValue<string>() + "\n", File.ReadAllText(Path.Combine(proofs, "lean-toolchain")));
        StringAssert.Contains(File.ReadAllText(Path.Combine(proofs, ".gitignore")), "SelvageGenerated/");
        Assert.IsTrue(File.Exists(Path.Combine(proofs, "Selvage.lean")));
        Assert.IsTrue(File.Exists(Path.Combine(proofs, "Selvage", "Cil", "Semantics.lean")));
        StringAssert.Contains(first.Out, "lakefile.toml");
        Assert.IsEmpty(ProofPolicy.Check(proofs));

        // The package the tool created is complete in the eyes of its own diagnosis.
        var doctor = await Cli.RunAsync("doctor", "--lock", E2E.LockPath, "--proofs", proofs);
        Assert.AreEqual(0, doctor.ExitCode, doctor.ToString());

        // A second run keeps the files of the user, but restores a changed library file.
        File.WriteAllText(Path.Combine(proofs, ".gitignore"), "mine\n");
        var library = Path.Combine(proofs, "Selvage", "Cil", "Semantics.lean");
        var original = File.ReadAllText(library);
        File.AppendAllText(library, "-- changed\n");
        var second = await Cli.RunAsync(args);
        Assert.AreEqual(0, second.ExitCode, second.ToString());
        Assert.AreEqual("mine\n", File.ReadAllText(Path.Combine(proofs, ".gitignore")));
        Assert.AreEqual(lakefile, File.ReadAllText(Path.Combine(proofs, "lakefile.toml")));
        Assert.AreEqual(original, File.ReadAllText(library));
        Assert.IsFalse(second.Out.Contains("lakefile.toml", StringComparison.Ordinal), "Only what changed is listed.");
    }

    /// <summary>Lake accepts the copy: it compiles nothing in either package. A home that is a file cannot hold the library, which is said, and the package keeps its own.</summary>
    [TestMethod]
    public async Task ProjectsShareTheCompiledLibrary()
    {
        var home = E2E.NewDirectory("home");
        var library = E2E.NewLibrary();
        var environment = new Dictionary<string, string?> { ["SELVAGE_HOME"] = home };
        var outputs = new List<string>();
        var proofs = "";
        foreach (var name in new[] { "Ledger", "Orders.Core" })
        {
            proofs = Path.Combine(E2E.NewDirectory("shared"), "proofs");
            var run = await Cli.RunAsync(environment, "init", "--proofs", proofs, "--name", name, "--lock", E2E.LockPath, "--library", library);
            Assert.AreEqual(0, run.ExitCode, run.ToString());
            outputs.Add(run.Out);
            var untouched = await Cli.InToolEnvironmentAsync(() => ProcessRunner.RunAsync("lake", ["build", "--no-build", "Selvage"], proofs, TimeSpan.FromMinutes(10)));
            Assert.AreEqual(0, untouched.ExitCode, untouched.StandardOutput + untouched.StandardError);
        }

        StringAssert.Contains(outputs[0], "once for this machine");
        Assert.IsFalse(outputs[1].Contains("once for this machine", StringComparison.Ordinal), outputs[1]);
        Assert.HasCount(1, Directory.GetDirectories(Path.Combine(home, "library")));

        environment["SELVAGE_HOME"] = Path.Combine(library, "Selvage.lean");
        var alone = await Cli.RunAsync(environment, "init", "--proofs", proofs, "--name", "Orders.Core", "--lock", E2E.LockPath, "--library", library);
        Assert.AreEqual(0, alone.ExitCode, alone.ToString());
        StringAssert.Contains(alone.Out, "It is built in this package.");
    }

    [TestMethod]
    [DataRow("Selvage.Evidence")]
    [DataRow("selvage")]
    [DataRow("Lean.Tools", DisplayName = "a library of Lean that ours imports")]
    [DataRow("Init", DisplayName = "the library every file of Lean imports")]
    [DataRow("Std", DisplayName = "the standard library of Lean")]
    public async Task InitNamesTheLibraryOnceForAnAssemblyWithTheNameOfTheLibrary(string name)
    {
        var proofs = Path.Combine(E2E.NewDirectory("init-own-name"), "proofs");

        var run = await Cli.RunAsync("init", "--proofs", proofs, "--name", name, "--lock", E2E.LockPath, "--library", E2E.NewLibrary());

        Assert.AreEqual(0, run.ExitCode, run.ToString());
        var lakefile = File.ReadAllText(Path.Combine(proofs, "lakefile.toml"));
        Assert.HasCount(2, lakefile.Split("[[lean_lib]]"), lakefile);
        StringAssert.Contains(lakefile, "name = \"Selvage\"\n");
    }

    [TestMethod]
    public async Task InitTakesOnlyTheLibraryFromADirectoryUsedForDevelopment()
    {
        var library = E2E.NewLibrary();
        foreach (var foreign in new[] { ".lake/packages/other/Other.lean", "SelvageGenerated/R1.lean", "Handwritten.lean" })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(library, foreign))!);
            File.WriteAllText(Path.Combine(library, foreign), "theorem x : True := trivial\n");
        }

        var proofs = Path.Combine(E2E.NewDirectory("init-development"), "proofs");
        var run = await Cli.RunAsync("init", "--proofs", proofs, "--name", "Ledger", "--lock", E2E.LockPath, "--library", library);

        Assert.AreEqual(0, run.ExitCode, run.ToString());
        Assert.AreEqual(0, ProofDirectory.ApplicationProofFiles(proofs));
        Assert.IsFalse(Directory.Exists(Path.Combine(proofs, "SelvageGenerated")));
        Assert.IsFalse(Directory.Exists(Path.Combine(proofs, ".lake", "packages", "other")));
    }

    [TestMethod]
    public async Task InitRenewsAPackageThatStillRequiresLeanCil()
    {
        var proofs = E2E.NewDirectory("init-outdated");
        File.WriteAllText(Path.Combine(proofs, "lakefile.toml"), "name = \"ledger_proofs\"\n\n[[require]]\nname = \"leancil\"\ngit = \"https://example.invalid/leancil.git\"\nrev = \"0\"\n");
        File.WriteAllText(Path.Combine(proofs, "lake-manifest.json"), "{\"version\": \"1.1.0\", \"packages\": [{\"name\": \"leancil\"}]}");

        var run = await Cli.RunAsync("init", "--proofs", proofs, "--name", "Ledger", "--lock", E2E.LockPath, "--library", E2E.NewLibrary());

        Assert.AreEqual(0, run.ExitCode, run.ToString());
        Assert.IsFalse(File.ReadAllText(Path.Combine(proofs, "lakefile.toml")).Contains("leancil", StringComparison.Ordinal));
        Assert.IsFalse(File.ReadAllText(Path.Combine(proofs, "lake-manifest.json")).Contains("leancil", StringComparison.Ordinal));
    }

    /// <summary>The lakefiles that 1.1.0 and 1.0.1 wrote for such an assembly. Lake cannot build the library of this version with them.</summary>
    [TestMethod]
    [DataRow("Lean.Tools", "Lean", "# The name is the same for every project: only then can they share the compiled library.\nname = \"selvage_proofs\"", DisplayName = "1.1.0, a library that ours imports")]
    [DataRow("Std", "Std", "name = \"std_proofs\"", DisplayName = "1.0.1, a library that ours imports")]
    [DataRow("Selvage.Evidence", "Selvage", "name = \"selvage_proofs\"", DisplayName = "1.0.1, the name of our own library")]
    public async Task InitRenewsALakefileWithWhichTheLibraryCannotBeBuilt(string name, string root, string named)
    {
        var proofs = E2E.NewDirectory("init-cannot-build");
        var lakefile = Path.Combine(proofs, "lakefile.toml");
        var written = $"""
            # Lean package of the evidence for {name}. Created by 'selvage init'.
            {named}
            version = "0.1.0"
            defaultTargets = ["Selvage"]

            # Contract semantics, CIL model and tactics. Do not change; comes from the Selvage SDK.
            [[lean_lib]]
            name = "Selvage"

            # Proofs about the methods of {name}: {root}/<Method>.lean, theorem {root}.<Method>.obligation.
            # They are built only by the verification.
            [[lean_lib]]
            name = "{root}"
            defaultFacets = []

            """.ReplaceLineEndings("\n");
        File.WriteAllText(lakefile, written);

        var renewed = await Cli.RunAsync("init", "--proofs", proofs, "--name", name, "--lock", E2E.LockPath, "--library", E2E.NewLibrary());

        Assert.AreEqual(0, renewed.ExitCode, renewed.ToString());
        StringAssert.Contains(renewed.Out, "lakefile.toml");
        Assert.HasCount(2, File.ReadAllText(lakefile).Split("[[lean_lib]]"));
    }

    [TestMethod]
    public async Task InitFailsWhenLakeCannotBuildThePackage()
    {
        var proofs = E2E.NewDirectory("init-broken");
        File.WriteAllText(Path.Combine(proofs, "lakefile.toml"), "this is not a lakefile [[[\n");

        var run = await Cli.RunAsync("init", "--proofs", proofs, "--name", "Ledger", "--lock", E2E.LockPath, "--library", E2E.NewLibrary());

        Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
        StringAssert.Contains(run.Error, "lake build Selvage");
        Assert.AreEqual("this is not a lakefile [[[\n", File.ReadAllText(Path.Combine(proofs, "lakefile.toml")), "The existing file is kept.");
        Assert.IsTrue(File.Exists(Path.Combine(proofs, "Selvage.lean")));
    }

    /// <summary>An assembly can have a name outside the ASCII form that a catalog admits. No proof needs a library of that name, and nothing of the name gets into the lakefile.</summary>
    [TestMethod]
    [DataRow(null, DisplayName = "no name")]
    [DataRow("", DisplayName = "empty")]
    [DataRow("1Ledger", DisplayName = "starts with a digit")]
    [DataRow("Ledger-Core", DisplayName = "contains a hyphen")]
    [DataRow("Größe", DisplayName = "a letter outside ASCII")]
    [DataRow("A\"\n[[lean_lib]]\nname = \"B", DisplayName = "text that would be read as part of the lakefile")]
    public async Task InitWorksForEveryNameOfAnAssembly(string? name)
    {
        var proofs = Path.Combine(E2E.NewDirectory("init-name"), "proofs");
        string[] named = name is null ? [] : ["--name", name];

        var run = await Cli.RunAsync(["init", "--proofs", proofs, "--lock", E2E.LockPath, "--library", E2E.NewLibrary(), .. named]);

        Assert.AreEqual(0, run.ExitCode, run.ToString());
        Assert.AreEqual("""
            # Lean package of the evidence. Created by 'selvage init'.
            # The name is the same for every project: only then can they share the compiled library.
            name = "selvage_proofs"
            version = "0.1.0"
            defaultTargets = ["Selvage"]

            # Contract semantics, CIL model and tactics. Do not change; comes from the Selvage SDK.
            [[lean_lib]]
            name = "Selvage"


            """.ReplaceLineEndings("\n"), File.ReadAllText(Path.Combine(proofs, "lakefile.toml")));
    }

    [TestMethod]
    public async Task InitNeedsTheLeanLibraryAndItsOptions()
    {
        var proofs = Path.Combine(E2E.NewDirectory("init-library"), "proofs");

        var noLibrary = await Cli.RunAsync("init", "--proofs", proofs, "--name", "Ledger", "--lock", E2E.LockPath);
        var emptyLibrary = await Cli.RunAsync("init", "--proofs", proofs, "--name", "Ledger", "--lock", E2E.LockPath, "--library", E2E.NewDirectory("no-library"));
        var noProofs = await Cli.RunAsync("init", "--name", "Ledger", "--lock", E2E.LockPath);
        var unknownOption = await Cli.RunAsync("init", "--proofs", proofs, "--name", "Ledger", "--lock", E2E.LockPath, "--bogus", "1");

        foreach (var run in new[] { noLibrary, emptyLibrary, noProofs, unknownOption })
        {
            Assert.AreEqual(ExitCodes.TechnicalError, run.ExitCode, run.ToString());
        }

        StringAssert.Contains(noLibrary.Error, "--library");
        StringAssert.Contains(noLibrary.Error, ProofWorkspace.DefaultLibrary);
        StringAssert.Contains(emptyLibrary.Error, "--library");
        StringAssert.Contains(noProofs.Error, "--library", "Without --proofs the library of the machine is meant, and this tool brings none.");
        StringAssert.Contains(unknownOption.Error, "--bogus");
        Assert.IsFalse(Directory.Exists(proofs));
    }
}
