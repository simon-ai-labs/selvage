namespace Selvage.Tests;

/// <summary>Files the pipeline is handed: the approval of the contracts and the compiler inputs of a build.</summary>
[TestClass]
public sealed class ApprovalAndInputsTests
{
    private static string Approval(string schema, string profile, string rule)
        => $$"""{ "schema": "{{schema}}", "profile": "{{profile}}", "rules": [ { "id": "A1", "signature": "S", "title": "T"{{rule}} } ] }""";

    // issue 164
    [TestMethod]
    public void OnlyAnApprovedContractCountsAsApproval()
    {
        static RequiredRule Entry(string signature, string? contract) => new() { Id = signature, Signature = signature, ContractSha256 = contract };
        Assert.IsEmpty(ApprovedContracts.Signatures(null));
        Assert.IsEmpty(ApprovedContracts.Signatures(new RequiredSet { Schema = RequiredSet.LegacySchemaId, Profile = "p", Rules = [Entry("a", null)] }), "The old schema protects only the presence.");
        CollectionAssert.AreEquivalent(new[] { "b" }, ApprovedContracts.Signatures(new RequiredSet { Schema = RequiredSet.SchemaId, Profile = "p", Rules = [Entry("a", null), Entry("b", "c")] }).ToArray());
    }

    [TestMethod]
    public void ApprovalIsReadOnlyInItsSchemaForItsProfileAndWithEveryContract()
    {
        const string digest = ", \"contractSha256\": \"ab\", \"clauses\": [\"c\"]";
        Assert.AreEqual("ab", ApprovedContracts.Read(Approval("selvage.required/2", "p", digest), "f", "p").Set!.Rules.Single().ContractSha256);
        Assert.IsNotNull(ApprovedContracts.Read(Approval("selvage.required/3", "p", digest), "f", "p").Set);
        Assert.IsNotNull(ApprovedContracts.Read(Approval("selvage.required/1", "p", ""), "f", "p").Set, "The old schema still protects the presence of the rules.");
        foreach (var (json, reason) in new[]
        {
            (Approval("selvage.required/4", "p", digest), "unknown schema"), (Approval("selvage.required/2", "q", digest), "profile 'q'"),
            (Approval("selvage.required/2", "p", ""), "no contract for T"), (Approval("selvage.required/3", "p", ""), "no contract for T"), ("{", "not readable"),
        })
        {
            var (set, problem) = ApprovedContracts.Read(json, "f", "p");
            Assert.IsNull(set);
            StringAssert.StartsWith(problem, Codes.CatalogInvalid);
            StringAssert.Contains(problem, reason);
        }
    }

    [TestMethod]
    [DataRow("", DisplayName = "missing")]
    [DataRow(""", "rules": null""", DisplayName = "null")]
    [DataRow(""", "rules": []""", DisplayName = "empty")]
    public void ApprovalWithoutRulesIsRejected(string rules)
    {
        var (set, problem) = ApprovedContracts.Read($$"""{ "schema": "selvage.required/2", "profile": "p"{{rules}} }""", "f", "p");
        Assert.IsNull(set, "An approval that requires nothing would release everything.");
        StringAssert.StartsWith(problem, Codes.CatalogInvalid);
    }

    [TestMethod]
    [DataRow(""""{ "id": "A1", "signature": "", "title": "T", "contractSha256": "ab" }"""", DisplayName = "no signature")]
    [DataRow(""""null"""", DisplayName = "null entry")]
    [DataRow(""""{ "id": "A1", "signature": "S", "title": "T", "contractSha256": "ab" }, { "id": "A2", "signature": "S", "title": "T", "contractSha256": "cd" }"""", DisplayName = "twice")]
    public void ApprovalNeedsEverySignatureOnce(string rules)
    {
        var (set, problem) = ApprovedContracts.Read($$"""{ "schema": "selvage.required/2", "profile": "p", "rules": [ {{rules}} ] }""", "f", "p");
        Assert.IsNull(set);
        StringAssert.StartsWith(problem, Codes.CatalogInvalid);
    }

    /// <summary>A name that stands twice makes the file unreadable wherever it stands; in the contract the reader has another way to say so.</summary>
    [TestMethod]
    [DataRow(""", "contract": { "rule": "APPROVED", "rule": "APPROVED" }""", DisplayName = "in the contract")]
    [DataRow(""", "contract": { "ensures": { "a": [ { "i": 0, "i": 1 } ] } }""", DisplayName = "deep in the contract")]
    [DataRow(""", "contract": { "rule": "APPROVED", "\u0072ule": "APPROVED" }""", DisplayName = "written differently")]
    [DataRow(", \"title\": \"U\"", DisplayName = "beside the contract")]
    public void ApprovalWithADoubledNameIsNotReadable(string more)
    {
        const string rest = ", \"contractSha256\": \"ab\"";
        var (set, problem) = ApprovedContracts.Read(Approval("selvage.required/3", "p", rest + more), "f", "p");
        Assert.IsNull(set);
        StringAssert.StartsWith(problem, Codes.CatalogInvalid + ": The required set 'f' is not readable: ");

        // The neighbour: the same names in objects of their own. A contract that does not fit says nothing, and the digest decides.
        var (read, none) = ApprovedContracts.Read(Approval("selvage.required/3", "p", rest + """, "contract": { "rule": { "rule": "APPROVED" } }"""), "f", "p");
        Assert.IsNull(none);
        Assert.IsNull(ContractComparison.Recorded(read!.Rules.Single().Contract, "ab"));
    }

    [TestMethod]
    public async Task NewApprovalNamesEveryChange()
    {
        static RequiredRule Rule(string signature, string? digest, params string[] clauses) => new() { Id = signature, Signature = signature, Title = signature, ContractSha256 = digest, Clauses = [.. clauses] };
        var previous = new RequiredSet { Rules = [Rule("same", "1", "x"), Rule("changed", "1", "x", "y"), Rule("constant", "1", "x"), Rule("old", null), Rule("gone", "1")] };

        var changes = await ApprovedContracts.ChangesAsync(previous, [Rule("same", "1", "x"), Rule("changed", "2", "x", "z"), Rule("constant", "2", "x"), Rule("old", "1"), Rule("new", "1")], (before, _) => Task.FromResult("Verdict on " + before.Title + "."));

        Assert.HasCount(5, changes, string.Join("\n", changes));
        Assert.AreEqual("changed (changed). Approved and now missing: y Not approved: z Verdict on changed.", changes[0]);
        // The digests alone do not say why, and an upgrade of Selvage can be the reason (issue 131): none is claimed.
        Assert.AreEqual("constant (constant). The clauses read the same. What changed is their order, something they use, for example the value or type of a constant "
            + "or the overflow check of the project, or the way this version of Selvage reads them. Verdict on constant.", changes[1]);
        StringAssert.Contains(changes[2], "not recorded before");
        StringAssert.Contains(changes[3], "is new");
        StringAssert.Contains(changes[4], "no longer required");
    }

    [TestMethod]
    public void RulesThatNobodyApprovedYetAreNamedAndNotCountedAsApproved()
    {
        static CatalogRule Rule(string id, string signature) => new() { Id = id, Title = "Title of " + id, Target = new CatalogTarget { Signature = signature } };
        var catalog = new Catalog { Rules = [Rule("A1", "S1"), Rule("A2", "S2"), Rule("A3", "S3")] };
        var result = new ResultDocument { Results = [new RuleResult { Rule = "A1" }, new RuleResult { Rule = "A2" }] };
        // The signature decides, not the ID. A3 is a rule of the catalog, but none of this result.
        var some = new RequiredSet { Rules = [new RequiredRule { Id = "A2", Signature = "S1" }] };
        var all = new RequiredSet { Rules = [.. some.Rules, new RequiredRule { Id = "X", Signature = "S2" }] };

        CollectionAssert.AreEqual(new[] { "Title of A2" }, ApprovedContracts.NotYetApproved(some, catalog, result));
        Assert.IsEmpty(ApprovedContracts.NotYetApproved(all, catalog, result));
    }

    [TestMethod]
    [DataRow(1, null, "1 rule proven.")]
    [DataRow(25, 0, "25 rules proven, all approved in f.json.")]
    [DataRow(25, 6, "25 rules proven, 19 of them approved in f.json.")]
    [DataRow(1, 1, "1 rule proven, 0 of them approved in f.json.")]
    public void SummaryCountsTheApprovedRules(int proven, int? open, string expected)
        => Assert.AreEqual(expected, ApprovedContracts.Summary(proven, open, "f.json"));

    /// <summary>A directory with the lines a build hands over. The command line is that of the Csc task for one source and one reference.</summary>
    private sealed class Handover : IDisposable
    {
        public string Root { get; } = Directory.CreateTempSubdirectory("selvage-inputs-").FullName;
        public string Source => Path.Combine(Root, "A=B.cs");
        public string Library => Path.Combine(Root, "L.dll");
        public string Compiler { get; set; } = typeof(CSharpCompilation).Assembly.Location;

        /// <summary>The references of a source file with contracts.</summary>
        public static string[] References => [.. TestAssemblies.Runtime.Select(r => r.Display!)
            .Concat([typeof(VerifyAttribute).Assembly.Location, typeof(System.Linq.Expressions.Expression).Assembly.Location,
                Path.Combine(Path.GetDirectoryName(typeof(object).Assembly.Location)!, "netstandard.dll")]).Select(p => "argument=/reference:" + p)];

        public Handover()
        {
            File.WriteAllText(Source, "");
            File.WriteAllText(Library, "");
        }

        public string[] Lines(params string[] last) =>
        [
            "project=" + Path.Combine(Root, "A.csproj"), "configuration=Release", "assemblyName=A", "targetPath=A.dll", "sdk=11.0.100", "compilerPath=" + Compiler, "output=" + Path.Combine(Root, "obj", "A.dll"),
            "generatedDirectory=" + Path.Combine(Root, "obj", "generated"), "form=build", "beside=" + Path.Combine(Root, "bin"),
            "argument=/noconfig", "argument=/checked-", "argument=/define:STRICT;TRACE", "argument=/reference:L.dll",
            "argument=/generatedfilesout:" + Path.Combine("obj", "generated"), "argument=/out:obj/A.dll", "argument=/target:library", "argument=/warnaserror+:CS8784,CS8785", "argument=A=B.cs",
            .. last.Where(l => l.StartsWith("argument=@", StringComparison.Ordinal)).Select(l => l.Replace("argument=@", "responseFile=", StringComparison.Ordinal)), .. last,
        ];

        public (CompilationInputs? Inputs, string? Problem) Read(params string[] lines)
        {
            var file = Path.Combine(Root, "compilation.txt");
            File.WriteAllLines(file, lines);
            return CompilationInputs.Read(file);
        }

        public static string Write(string file, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, text);
            return file;
        }

        public void Dispose() => Directory.Delete(Root, recursive: true);
    }

    /// <summary>The compiler names the assembly after the file it writes (TargetName) and ignores the property AssemblyName. A module has no such name (issue 239).</summary>
    [TestMethod]
    [DataRow("/target:library", "Shop")]
    [DataRow("/target:module", "A")]
    public void AssemblyHasTheNameTheCompilerGivesIt(string target, string expected)
    {
        using var build = new Handover();
        var lines = build.Lines().Select(l => l.Replace("argument=/target:library", "argument=" + target, StringComparison.Ordinal)
            .Replace("argument=/out:obj/A.dll", "argument=/out:obj/Shop.dll", StringComparison.Ordinal).Replace(Path.Combine("obj", "A.dll"), Path.Combine("obj", "Shop.dll"), StringComparison.Ordinal));

        var (inputs, problem) = build.Read([.. lines]);

        Assert.AreEqual(expected, inputs?.AssemblyName, problem);
    }

    /// <summary>
    /// issue 364: for the compiler a source generator that fails is a warning, and its files are missing with the rules in them. The build makes it an error. Whatever the project puts behind that, in a
    /// response file or a target, and hides the failure with, is refused, and nothing else is.
    /// </summary>
    [TestMethod]
    [DataRow("/nowarn:CS8785", true)]
    [DataRow("/nowarn:1701,8784", true)]
    [DataRow("/warnaserror-", true)]
    [DataRow("/warnaserror-:CS8785", true)]
    [DataRow("/warn:0", true)]
    [DataRow("/checked+ /nowarn:CS0168 /warnaserror-:CS0618 /warn:4", false)]
    [DataRow("/warnaserror+", false)]
    public void GeneratorThatFailsCannotBeHidden(string option, bool hides)
    {
        using var build = new Handover();
        var responseFile = Handover.Write(Path.Combine(build.Root, "own.rsp"), option.Replace(' ', '\n'));
        foreach (var form in new[] { "build", "optimised:RELEASE" })
        {
            var (inputs, problem) = build.Read([.. build.Lines("argument=@" + responseFile).Select(l => l.Replace("form=build", "form=" + form, StringComparison.Ordinal))]);

            Assert.AreEqual(hides, inputs is null, form + ": " + problem);
            Assert.AreEqual(hides, problem?.Contains("hides that a source generator fails (CS8784, CS8785)", StringComparison.Ordinal) ?? false, problem);
        }

        // Without a response file: a target of the project behind that of Selvage.
        Assert.IsNull(build.Read([.. build.Lines().Where(l => !l.Contains("CS8784", StringComparison.Ordinal))]).Inputs);
    }

    [TestMethod]
    public void CompilerInputsMustBeCompleteAndExist()
    {
        using var build = new Handover();
        var generated = Handover.Write(Path.Combine(build.Root, "obj", "generated", "G.g.cs"), "");
        var lines = build.Lines("generated=" + generated);

        var read = build.Read(lines).Inputs!;
        CollectionAssert.AreEqual(new[] { "STRICT", "TRACE" }, read.Compiler.ParseOptions.PreprocessorSymbolNames.ToList());
        CollectionAssert.AreEqual(new[] { build.Source }, read.Sources.ToList());
        CollectionAssert.AreEqual(new[] { generated }, read.Generated.ToList());
        Assert.AreEqual(build.Library, read.References.Single().Path);
        Assert.IsFalse(read.Compiler.CompilationOptions.CheckOverflow);
        Assert.AreEqual("11.0.100", read.SdkVersion);
        Assert.AreEqual(build.Compiler, read.CompilerPath);
        Assert.AreEqual("Release", read.Configuration);
        Assert.AreEqual("A", read.AssemblyName);
        Assert.AreEqual(Path.Combine(build.Root, "bin"), read.Beside);
        foreach (var key in new[] { "project", "configuration", "assemblyName", "targetPath", "sdk", "compilerPath", "output", "generatedDirectory", "form", "beside" })
        {
            string[] others = [.. lines.Where(l => !l.StartsWith(key + "=", StringComparison.Ordinal))];
            StringAssert.Contains(build.Read(others).Problem, $"'{key}' 0 times", key);
            StringAssert.Contains(build.Read([.. lines, key + "=x"]).Problem, $"'{key}' 2 times", key);
            Assert.AreEqual(key == "targetPath", build.Read([.. others, key + "="]).Inputs is not null, key + ": only a project without a DLL has no path of it.");
        }

        StringAssert.Contains(build.Read([.. lines.Where(l => !l.StartsWith("argument=", StringComparison.Ordinal))]).Problem, "it did not run in this build");
        StringAssert.Contains(build.Read([.. lines, "define=STRICT"]).Problem, "unknown entry 'define'");
        StringAssert.Contains(build.Read([.. lines, "nonsense"]).Problem, "unknown entry 'nonsense'");
        StringAssert.EndsWith(build.Read([.. lines, "argument=A\0.cs"]).Problem, " have a null character in 'argument'.");
        StringAssert.Contains(build.Read([.. lines, "ambiguous=c%42.cs"]).Problem, "'c%42.cs'");
        StringAssert.Contains(build.Read([.. lines, "generated=" + generated + ".gone"]).Problem, "does not exist");
        StringAssert.Contains(CompilationInputs.Read(Path.Combine(build.Root, "none.txt")).Problem, "not found");
        File.Delete(build.Library);
        StringAssert.Contains(build.Read(lines).Problem, $"'{build.Library}', which does not exist");
    }

    /// <summary>An #if can give each configuration rules of its own, and the receipt names the one that was asked for.</summary>
    [TestMethod]
    [DataRow("Production", "SEL4019: The compiler inputs of '{0}' are those of the configuration 'Release', and this run reads 'Production'. Name it with --configuration.")]
    [DataRow("release", null)]
    public async Task CompilerInputsOfAnotherConfigurationAreRefused(string configuration, string? expected)
    {
        using var build = new Handover();
        var project = Handover.Write(Path.Combine(build.Root, "A.csproj"), "<Project />");

        var errors = (await ContractProject.BindAsync(project, configuration, null, build.Read(build.Lines()).Inputs, ProjectAccess.Build, CancellationToken.None)).Errors;

        Assert.AreEqual(expected?.Replace("{0}", project, StringComparison.Ordinal), errors.SingleOrDefault(e => e.Contains("--configuration", StringComparison.Ordinal)));
    }

    [TestMethod]
    [DataRow("argument=/unheard", "CS2007", DisplayName = "an option the parser does not know")]
    [DataRow("argument=@none.rsp", "CS2011", DisplayName = "a response file that does not exist")]
    [DataRow("argument=/langversion:99.0", "CS1617", DisplayName = "a language version from the future")]
    public void CommandLineTheParserRejectsIsNotRead(string line, string code)
    {
        using var build = new Handover();
        var place = line.StartsWith("argument=@", StringComparison.Ordinal) ? build.Lines(line) : [.. build.Lines().Prepend(line)];

        var (inputs, problem) = build.Read(place);

        Assert.IsNull(inputs);
        StringAssert.Contains(problem, code);
        StringAssert.Contains(problem, "reads up to C# 15.0");
        Assert.IsNotNull(build.Read([.. build.Lines().Prepend("argument=/langversion:15.0")]).Inputs, "Neighbouring case");
    }

    /// <summary>The parser would mix the options of two calls. What the task never writes in this order comes from a second one.</summary>
    [TestMethod]
    [DataRow("/out:obj/B.dll", false, false)]
    [DataRow("/define:SECOND", false, false)]
    [DataRow("/define:SECOND|A=B.cs", true, false)]
    [DataRow("@b.rsp", true, false)]
    [DataRow("A=B.cs|/define:SECOND", false, false)]
    [DataRow("/warnaserror+:NU1605|/warnaserror-:CS1|@b.rsp", false, true)]
    [DataRow("@b.rsp|/warnaserror+:NU1605", false, false)]
    [DataRow("@b.rsp|A=B.cs", false, false)]
    public void ArgumentsOfTwoCallsAreNotRead(string further, bool before, bool one)
    {
        using var build = new Handover();
        Handover.Write(Path.Combine(build.Root, "b.rsp"), "/define:RESPONSE");
        string[] added = [.. further.Split('|').Select(a => "argument=" + a)];

        var (inputs, problem) = build.Read(before ? [.. added, .. build.Lines()] : build.Lines(added));

        Assert.AreEqual(one, inputs is not null, problem);
        Assert.AreEqual(!one, problem?.Contains("exactly one command line", StringComparison.Ordinal) ?? false, problem);
    }

    /// <summary>A second call that passes nothing but a response file looks like one more of the project. The project did not give it, though.</summary>
    [TestMethod]
    public void ResponseFileTheProjectDidNotGiveIsNotRead()
    {
        using var build = new Handover();
        Handover.Write(Path.Combine(build.Root, "b.rsp"), "/define:RESPONSE");
        var one = build.Lines("argument=@b.rsp");

        Assert.IsNotNull(build.Read(one).Inputs);
        Assert.IsNotNull(build.Read(build.Lines("argument=@b.rsp", "argument=@b.rsp")).Inputs);
        StringAssert.Contains(build.Read([.. one, "argument=@b.rsp"]).Problem, "exactly one command line");
        StringAssert.Contains(build.Read([.. build.Lines(), "argument=@b.rsp"]).Problem, "exactly one command line");
        StringAssert.Contains(build.Read([.. build.Lines(), "responseFile=b.rsp"]).Problem, "exactly one command line");
    }

    [TestMethod]
    public void OutputHasToBeThatOfTheProject()
    {
        using var build = new Handover();
        Handover.Write(Path.Combine(build.Root, "out.rsp"), "/out:obj/B.dll");
        StringAssert.Contains(build.Read(build.Lines("argument=@out.rsp")).Problem, "the compiler writes 'B.dll'");
        Handover.Write(Path.Combine(build.Root, "out.rsp"), "/out:obj/A.dll");
        Assert.IsNotNull(build.Read(build.Lines("argument=@out.rsp")).Inputs);
    }

    /// <summary>The compiler starts from the directory of the project, whatever directory a response file is in.</summary>
    [TestMethod]
    public void ResponseFileIsReadAsTheCompilerReadsIt()
    {
        using var build = new Handover();
        var near = Handover.Write(Path.Combine(build.Root, "lib", "Near.dll"), "");
        var further = Handover.Write(Path.Combine(build.Root, "more", "Further.dll"), "");
        Handover.Write(Path.Combine(build.Root, "rsp", "Near.dll"), "");
        Handover.Write(Path.Combine(build.Root, "rsp", "a.rsp"), "# comment\n/checked+ /define:FIRST\n/reference:lib/Near.dll\n@rsp/b.rsp\n");
        Handover.Write(Path.Combine(build.Root, "rsp", "b.rsp"), "/define:\"SECOND\"\n/lib:more\n/reference:other=Further.dll\n");

        var read = build.Read(build.Lines("argument=@rsp/a.rsp")).Inputs!;

        Assert.IsTrue(read.Compiler.CompilationOptions.CheckOverflow, "The response file comes after the option of the project.");
        CollectionAssert.AreEquivalent(new[] { "STRICT", "TRACE", "FIRST", "SECOND" }, read.Compiler.ParseOptions.PreprocessorSymbolNames.ToList());
        CollectionAssert.AreEqual(new[] { build.Library, near, further }, read.References.Select(r => r.Path).ToList());
        CollectionAssert.AreEqual(new[] { "", "", "other" }, read.References.Select(r => string.Join(',', r.Properties.Aliases)).ToList());
    }

    /// <summary>A build without Optimize hands over its own command line and says that its optimised form is meant. The rules are then read with that of the form.</summary>
    [TestMethod]
    [DataRow("optimised", "STRICT TRACE")]
    [DataRow("optimised:RELEASE", "STRICT TRACE RELEASE")]
    [DataRow("build", "STRICT TRACE DEBUG")]
    public void InputsOfTheOptimisedFormAreReadAsThatFormIsCompiled(string form, string symbols)
    {
        using var build = new Handover();
        var second = Path.Combine(build.Root, "obj", "form", "A.dll");
        string[] lines = [.. build.Lines("argument=/warnaserror+").Select(l => l.Replace("STRICT;TRACE", "STRICT;TRACE;DEBUG", StringComparison.Ordinal))
            .Select(l => form == "build" ? l : l.StartsWith("output=", StringComparison.Ordinal) ? "output=" + second : l.StartsWith("generatedDirectory=", StringComparison.Ordinal) ? "generatedDirectory=" + Path.Combine(build.Root, "form") : l)
            .Select(l => l == "form=build" ? "form=" + form : l)];

        var (inputs, problem) = build.Read(lines);

        Assert.IsNotNull(inputs, problem);
        CollectionAssert.AreEqual(symbols.Split(' '), inputs.Compiler.ParseOptions.PreprocessorSymbolNames.ToList());
        Assert.AreEqual(form == "build" ? OptimizationLevel.Debug : OptimizationLevel.Release, inputs.Compiler.CompilationOptions.OptimizationLevel);
        Assert.AreEqual(form == "build" ? Path.Combine(build.Root, "obj", "A.dll") : second, inputs.Output);
        Assert.AreEqual(form == "build", inputs.Arguments.Contains("/warnaserror+"));
        CollectionAssert.AreEqual(new[] { build.Source }, inputs.Sources.ToList());
    }

    /// <summary>A response file comes last and wins. A proof about code with DEBUG or without optimisation would not be the one of a Release build.</summary>
    [TestMethod]
    [DataRow("/optimize-", "switches the optimisation off")]
    [DataRow("/define:DEBUG", "defines the symbol DEBUG")]
    [DataRow("/debug-", "asks for another PDB than a portable one")]
    [DataRow("/debug:full", "asks for another PDB than a portable one")]
    [DataRow("/define:OTHER", null)]
    public void ResponseFileMustNotUndoTheOptimisedForm(string option, string? expected)
    {
        using var build = new Handover();
        Handover.Write(Path.Combine(build.Root, "a.rsp"), option);
        string[] lines = [.. build.Lines("argument=@a.rsp").Select(l => l == "form=build" ? "form=optimised" : l)];

        var (inputs, problem) = build.Read(lines);

        // The compiler writes a portable PDB for 'full' everywhere but on Windows.
        expected = option == "/debug:full" && !OperatingSystem.IsWindows() ? null : expected;
        Assert.AreEqual(expected is null, inputs is not null, problem);
        if (expected is not null)
        {
            StringAssert.Contains(problem, $"have a response file that {expected}.");
        }

        StringAssert.Contains(build.Read([.. lines.Select(l => l == "form=optimised" ? "form=other" : l)]).Problem, "name the unknown form 'other'.");
    }

    /// <summary>The build starts this command and shows what it says. Without a response file the form is not compiled, and the build stops.</summary>
    [TestMethod]
    [DataRow("optimised", 0)]
    [DataRow("other", ExitCodes.TechnicalError)]
    public async Task BuildGetsTheResponseFileOfTheForm(string form, int expected)
    {
        using var build = new Handover();
        var (inputs, _) = build.Read([.. build.Lines().Select(l => l == "form=build" ? "form=" + form : l)]);
        var target = Path.Combine(build.Root, "form.rsp");
        using var state = new ProcessState();

        var exit = await Selvage.Cli.Commands.OptimisedFormCommand.RunAsync(Arguments.Parse(["--compilation", Path.Combine(build.Root, "compilation.txt"), "--out", target]), CancellationToken.None);

        Assert.AreEqual(expected, exit, state.Out);
        Assert.AreEqual(expected == 0, File.Exists(target));
        if (inputs is not null)
        {
            CollectionAssert.AreEqual(inputs.Arguments.Where(a => a != "/noconfig").ToList(), await File.ReadAllLinesAsync(target));
        }
        else
        {
            StringAssert.StartsWith(state.Out, $"Selvage: error {Codes.CatalogInvalid}: ");
        }
    }

    /// <summary>
    /// The build asks this before it fetches Lean. It brings one error forward and no other: a project in which anything else is wrong goes on to the verification, which says so.
    /// The compiler leaves [Verify] out of the DLL, so the sources are what is read, with those of a generator (issue 365).
    /// </summary>
    [TestMethod]
    [DataRow("public static class A { public static int Same(int a) => a; }", "", true)]
    [DataRow("public static class A { public static void Verify() { } public static void Same() => Verify(); }", "", true)]
    [DataRow("public static class A { [Selvage.Verify] public static int Same(int a) { Selvage.Spec.Ensures((int r) => r == a); return a; } }", "", false)]
    [DataRow("public static class A { }", "public static class G { [Selvage.Verify] public static int Same(int a) { Selvage.Spec.Ensures((int r) => r == a); return a; } }", false)]
    public void ProjectWithoutARuleIsNamedBeforeLeanIsNeeded(string source, string generated, bool stops)
    {
        using var build = new Handover();
        var project = Handover.Write(Path.Combine(build.Root, "A.csproj"), "<Project />");
        File.WriteAllText(build.Source, source);
        File.Copy(typeof(object).Assembly.Location, build.Library, overwrite: true);
        var file = Handover.Write(Path.Combine(build.Root, "obj", "generated", "G.g.cs"), "\uFEFF" + generated);
        var (inputs, problem) = build.Read([.. Handover.References, .. build.Lines("generated=" + file)]);
        Assert.IsNotNull(inputs, problem);

        using var state = new ProcessState();
        Environment.SetEnvironmentVariable("SELVAGE_LAKE", Path.Combine(build.Root, "own-lake"));
        var (exit, output, error) = ProcessState.Run("build-verify", "debug", "--if-prepared", "--project", project, "--lock", Path.Combine(Repo.Root, "eng", "toolchain.lock.json"), "--compilation", Path.Combine(build.Root, "compilation.txt"), "--proofs", Path.Combine(build.Root, "proofs"),
            "--out", Path.Combine(build.Root, "out"), "--format", "msbuild");

        Assert.AreEqual(stops ? ExitCodes.TechnicalError : Preparation.LibraryMissing, exit, output + error);
        Assert.AreEqual(stops ? "Selvage: error SEL4019: No method in the given projects carries a [Verify] attribute, so there is nothing to prove. Write a rule at a method, or take Selvage out of a project that has none.\n" : "Selvage: Lean is needed to prove Same.\n", output);
        Assert.IsFalse(Directory.Exists(Path.Combine(build.Root, "proofs")), "It only looks.");
    }

    // issue 265
    [TestMethod]
    [DataRow("public static class A { [Selvage.Verify] public static int Same(int a) { return a; } }", "SEL1005")]
    [DataRow("public static class A { public static int Same(int a) => a; public static object R = Selvage.Contracts.Verify.For<int, int>(Same).Rule(\"I01\").Ensures((a, r) => r == a); }", "SEL1017")]
    public void RuleThatCannotBeReadIsReportedBeforeLeanIsNeeded(string source, string code)
    {
        using var build = new Handover();
        var project = Handover.Write(Path.Combine(build.Root, "A.csproj"), "<Project />");
        File.WriteAllText(build.Source, source);
        File.Copy(typeof(object).Assembly.Location, build.Library, overwrite: true);
        var (inputs, problem) = build.Read([.. Handover.References, .. build.Lines()]);
        Assert.IsNotNull(inputs, problem);

        using var state = new ProcessState();
        Environment.SetEnvironmentVariable("SELVAGE_LAKE", Path.Combine(build.Root, "own-lake"));
        var (exit, output, _) = ProcessState.Run("build-verify", "debug", "--if-prepared", "--project", project, "--lock", Path.Combine(Repo.Root, "eng", "toolchain.lock.json"), "--compilation", Path.Combine(build.Root, "compilation.txt"), "--proofs", Path.Combine(build.Root, "proofs"),
            "--out", Path.Combine(build.Root, "out"), "--format", "msbuild");
        Assert.AreEqual(ExitCodes.TechnicalError, exit, output);
        StringAssert.Contains(output, $"error {code}: ");
        Assert.DoesNotContain("Lean is needed", output);
    }

    /// <summary>A virus scanner or another program can hold the file. That is a message and no stack trace.</summary>
    // issue 477
    [TestMethod]
    public void CompilerInputsThatCannotBeReadAreNamed()
    {
        using var build = new Handover();
        var project = Handover.Write(Path.Combine(build.Root, "A.csproj"), "<Project />");
        var compilation = Handover.Write(Path.Combine(build.Root, "compilation.txt"), "");
        using var held = new FileStream(compilation, FileMode.Open, FileAccess.Read, FileShare.None);
        var (exit, output, error) = ProcessState.Run("build-verify", "debug", "--if-prepared", "--project", project, "--lock", Path.Combine(Repo.Root, "eng", "toolchain.lock.json"), "--compilation", compilation, "--proofs", Path.Combine(build.Root, "proofs"),
            "--out", Path.Combine(build.Root, "out"), "--format", "msbuild");
        Assert.AreEqual(ExitCodes.TechnicalError, exit, output + error);
        StringAssert.Contains(output, $"error SEL4019: The compiler inputs '{compilation}' cannot be read: ");
    }

    /// <summary>The key is looked for as the compiler does it. Without it the internal members a clause can name are not known, and "no key" would be another answer.</summary>
    [TestMethod]
    public async Task KeyOfASignedProjectHasToExist()
    {
        using var build = new Handover();
        var project = Handover.Write(Path.Combine(build.Root, "A.csproj"), "<Project />");
        string[] lines = [.. build.Lines().Prepend("argument=/keyfile:keys/key.snk")];
        Assert.IsNull(build.Read(build.Lines()).Inputs!.KeyFile);

        var nextToTheOutput = Handover.Write(Path.Combine(build.Root, "obj", "keys", "key.snk"), "");
        Assert.AreEqual(nextToTheOutput, build.Read(lines).Inputs!.KeyFile);
        var key = Handover.Write(Path.Combine(build.Root, "keys", "key.snk"), "");
        var inputs = build.Read(lines).Inputs!;
        Assert.AreEqual(key, inputs.KeyFile, "The directory of the project comes first.");
        Assert.IsNull(inputs.Missing);

        File.Delete(nextToTheOutput);
        File.Delete(key);
        var bound = await ContractProject.BindAsync(project, "Release", null, inputs, ProjectAccess.Build, CancellationToken.None);

        StringAssert.Contains(build.Read(lines).Problem, $"'{key}', which does not exist. The project is signed with this key.");
        StringAssert.StartsWith(bound.Errors.Single(), $"{Codes.CatalogInvalid}: The project '{project}' needs '{key}', which does not exist. The project is signed with this key.");
        File.Delete(build.Library);
        StringAssert.EndsWith(build.Read(lines).Problem, $"'{build.Library}', which does not exist. Build the project first.");
    }

    /// <summary>The arguments as the Csc task writes them for the metadata Aliases. No alias and the alias global mean the global namespace.</summary>
    [TestMethod]
    [DataRow("/reference:L.dll", "")]
    [DataRow("/reference:old=L.dll", "old")]
    [DataRow("/reference:global=L.dll", "global")]
    [DataRow("/reference:L.dll|/reference:old=L.dll", "|old")]
    [DataRow("/reference:old=\"L.dll\"|/reference:older=L.dll", "old|older")]
    public void ReferenceKeepsItsAliases(string arguments, string aliases)
    {
        using var build = new Handover();
        var lines = build.Lines().SelectMany(l => l == "argument=/reference:L.dll" ? arguments.Split('|').Select(a => "argument=" + a) : [l]);

        var read = build.Read([.. lines]).Inputs!;

        Assert.IsTrue(read.References.All(r => r.Path == build.Library && r.Properties.Kind == MetadataImageKind.Assembly));
        Assert.AreEqual(aliases, string.Join('|', read.References.Select(r => string.Join(',', r.Properties.Aliases))));
    }

    /// <summary>The compiler reads a path once and does not look at case.</summary>
    [TestMethod]
    public void SourceNamedTwiceIsReadOnce()
    {
        using var build = new Handover();
        var other = Handover.Write(Path.Combine(build.Root, "C.cs"), "");

        var read = build.Read(build.Lines("argument=A=B.cs", "argument=a=b.CS", "argument=" + build.Source, "argument=C.cs")).Inputs!;

        CollectionAssert.AreEqual(new[] { build.Source, other }, read.Sources.ToList());
    }

    /// <summary>
    /// The compiler gets the files in the order of its command line, and the attributes of the assembly stand in the DLL in this order (issue 317). It is not written down
    /// in which order the generators added theirs, so those come last and by path. No contract and no place in the sources depends on the order.
    /// </summary>
    [TestMethod]
    public async Task SourcesAreReadInTheOrderOfTheCommandLine()
    {
        using var build = new Handover();
        var project = Handover.Write(Path.Combine(build.Root, "A.csproj"), "<Project />");
        File.Copy(typeof(object).Assembly.Location, build.Library, overwrite: true);
        static string Part(string method, int max) => $"using Selvage;\n\npublic static partial class C\n{{\n    private const int Max{method} = {max};\n\n    [Verify]\n    public static int {method}(int a)\n    {{\n"
            + $"        Spec.Requires(a <= Max{method});\n        Spec.Ensures((int r) => r <= Max{method});\n        return a;\n    }}\n}}\n";
        var first = Handover.Write(Path.Combine(build.Root, "zz", "Z.cs"), Part("Z", 5));
        var last = Handover.Write(Path.Combine(build.Root, "obj", "O.cs"), Part("O", 7));
        var generated = new[] { "A.g.cs", "B.g.cs" }.Select(n => Handover.Write(Path.Combine(build.Root, "obj", "generated", n), "\uFEFF// generated")).ToList();
        async Task<BoundContracts> Bind(params string[] sources)
        {
            string[] lines = [.. Handover.References, .. build.Lines([.. sources.Select(s => "argument=" + s), .. generated.AsEnumerable().Reverse().Select(g => "generated=" + g)])];
            var bound = await ContractProject.BindAsync(project, "Release", null, build.Read(lines).Inputs, ProjectAccess.Build, CancellationToken.None);
            Assert.IsEmpty(bound.Errors, string.Join('\n', bound.Errors));
            return bound;
        }

        var forward = await Bind(first, last);
        var backward = await Bind(last, first);

        CollectionAssert.AreEqual(new[] { build.Source, first, last, generated[0], generated[1] }, forward.Compilation!.SyntaxTrees.Select(t => t.FilePath).ToList());
        CollectionAssert.AreEqual(new[] { build.Source, last, first, generated[0], generated[1] }, backward.Compilation!.SyntaxTrees.Select(t => t.FilePath).ToList());
        static string Rules(BoundContracts bound) => string.Join('\n', bound.CodeRules.Select(r => $"{r.Signature} {bound.Digests[r.Id]} {r.File}:{r.Line}:{r.Column} {string.Join(';', r.Clauses)}"));
        Assert.HasCount(2, forward.CodeRules);
        Assert.AreEqual(Rules(forward), Rules(backward));
        Assert.AreEqual(forward.IrJson, backward.IrJson);
    }

    /// <summary>
    /// A rule that the catalog contains but does not require in the profile of the run is not proven, so it counts as missing (issue 331): one of another profile,
    /// and one marked as superseded. This holds for a method with [Verify] and for a rule written with Verify.For.
    /// </summary>
    [TestMethod]
    [DataRow("marked", "required", false)]
    [DataRow("marked", "in both profiles", false)]
    [DataRow("marked", "in another profile", true)]
    [DataRow("marked", "superseded", true)]
    [DataRow("marked", "absent", true)]
    [DataRow("chain", "required", false)]
    [DataRow("chain", "in another profile", true)]
    [DataRow("chain", "superseded", true)]
    [DataRow("chain", "absent", true)]
    public async Task RuleThatTheCatalogDoesNotRequireInTheProfileIsNamed(string form, string state, bool refused)
    {
        const string profile = "net11-release";
        using var build = new Handover();
        var project = Handover.Write(Path.Combine(build.Root, "A.csproj"), "<Project />");
        File.Copy(typeof(object).Assembly.Location, build.Library, overwrite: true);
        static string Method(string name, string head, string body) => $"{head}\n    public static int {name}(int a)\n    {{\n{body}        return a;\n    }}\n\n";
        static string Chain(string name) => $"    public static readonly Selvage.Contracts.IRule Rule{name} = Selvage.Contracts.Verify.For<int, int>({name}).Rule(\"{name.ToUpperInvariant()}\").Ensures((a, r) => r == a);\n\n";
        const string ensures = "        Spec.Ensures((int r) => r == a);\n";
        File.WriteAllText(build.Source, "using Selvage;\n\npublic static class C\n{\n" + (form == "marked"
            ? Method("Value", "    [Verify]", ensures) + Method("Other", "    [Verify]", ensures)
            : Method("Value", "", "") + Method("Other", "", "") + Chain("Value") + Chain("Other")) + "}\n");
        var inputs = build.Read([.. Handover.References, .. build.Lines()]).Inputs;
        var bound = await ContractProject.BindAsync(project, "Release", null, inputs, ProjectAccess.Build, CancellationToken.None);
        Assert.IsEmpty(bound.Errors, string.Join('\n', bound.Errors));
        Assert.HasCount(2, bound.Rules);
        Assert.HasCount(form == "marked" ? 2 : 0, bound.CodeRules);
        var value = bound.Rules.Single(r => r.Value.Target.Method == "Value").Key;
        var (other, signature) = bound.Rules.Where(r => r.Value.Target.Method == "Other").Select(r => (r.Key, r.Value.Target.Signature)).Single();
        CatalogRule Rule(string id) => new() { Id = id, Target = new CatalogTarget { Assembly = "A" }, Profiles = [profile] };
        var facts = CodeCatalog.KnownProfiles[profile];
        var catalog = new Catalog
        {
            Profiles = new Dictionary<string, CatalogProfile> { [profile] = facts, ["later"] = facts },
            Rules = state switch
            {
                "required" => [Rule(value), Rule(other)],
                "in both profiles" => [Rule(value), Rule(other) with { Profiles = ["later", profile] }],
                "in another profile" => [Rule(value), Rule(other) with { Profiles = ["later"] }],
                "superseded" => [Rule(value), Rule(other) with { SupersededBy = value }],
                _ => [Rule(value)],
            },
        };

        var access = new ProjectAccess(true, new Dictionary<string, string>(), [Path.Combine(build.Root, "compilation.txt")]);
        var read = await CodeCatalog.ForCatalogAsync(catalog, project, "Release", null, profile, access, CancellationToken.None);

        string[] expected = !refused ? []
            : form == "marked" ? [$"{Codes.CatalogInvalid}: The method '{signature}' carries [Verify], but the catalog requires no rule {other} for it in the profile '{profile}'. Write the catalog again with 'selvage catalog'."]
            : [$"{Codes.CatalogInvalid}: The contract project declares the rule {other} with Verify.For, but the catalog does not require it in the profile '{profile}'. Write it in the method, with [Verify] and Spec.Ensures."];
        CollectionAssert.AreEqual(expected, read.Errors.ToArray(), string.Join('\n', read.Errors));
    }

    [TestMethod]
    public void GeneratedFilesHaveToBeInTheDirectoryOfTheBuild()
    {
        using var build = new Handover();
        Handover.Write(Path.Combine(build.Root, "g.rsp"), "/generatedfilesout:" + Directory.CreateDirectory(Path.Combine(build.Root, "elsewhere")).FullName);
        StringAssert.Contains(build.Read(build.Lines("argument=@g.rsp")).Problem, "Remove /generatedfilesout");
        StringAssert.Contains(build.Read([.. build.Lines().Where(l => !l.Contains("/generatedfilesout", StringComparison.Ordinal))]).Problem, "Remove /generatedfilesout");
        Handover.Write(Path.Combine(build.Root, "g.rsp"), "/generatedfilesout:" + Directory.CreateDirectory(Path.Combine(build.Root, "obj", "generated")).FullName);
        var (inputs, problem) = build.Read(build.Lines("argument=@g.rsp"));
        Assert.IsNotNull(inputs, problem);
    }

    [TestMethod]
    [DataRow("<configuration />", true)]
    [DataRow("no configuration", false)]
    public async Task ApplicationConfigurationHasToBeReadable(string text, bool readable)
    {
        using var build = new Handover();
        var project = Handover.Write(Path.Combine(build.Root, "A.csproj"), "<Project />");
        var configuration = Handover.Write(Path.Combine(build.Root, "app.config"), text);
        File.Copy(typeof(object).Assembly.Location, build.Library, overwrite: true);
        var inputs = build.Read([.. build.Lines().Prepend("argument=/appconfig:app.config")]).Inputs!;
        CollectionAssert.Contains(inputs.Files.ToList(), configuration);

        var bound = await ContractProject.BindAsync(project, "Release", null, inputs, ProjectAccess.Build, CancellationToken.None);

        Assert.AreEqual(readable, bound.Errors.Count == 0, string.Join('\n', bound.Errors));
        if (!readable)
        {
            StringAssert.StartsWith(bound.Errors.Single(), $"{Codes.CatalogInvalid}: The project '{project}' hands the compiler '{configuration}'");
        }
    }

    /// <summary>
    /// The build that left the inputs ran here, so its own DLL is known to be compiled here as well. Of another DLL that is handed over with
    /// these inputs, or lies where the build wrote its own, nobody knows it.
    /// </summary>
    [TestMethod]
    public async Task FileInTheCodePageOfTheSystemNeedsTheDllOfThisBuild()
    {
        using var build = new Handover();
        var project = Handover.Write(Path.Combine(build.Root, "A.csproj"), "<Project />");
        File.Copy(typeof(object).Assembly.Location, build.Library, overwrite: true);
        File.WriteAllBytes(build.Source, [.. "class A { }\n// "u8, 0xA7]);
        var output = Handover.Write(Path.Combine(build.Root, "obj", "A.dll"), "this build");
        var target = Handover.Write(Path.Combine(build.Root, "bin", "A.dll"), "this build");
        var foreign = Handover.Write(Path.Combine(build.Root, "other", "A.dll"), "another build");
        string[] lines = [.. build.Lines().Select(l => l == "targetPath=A.dll" ? "targetPath=" + target : l)];
        async Task<string> Bind(bool mayBuild = true, string? supplied = null, params string[] first)
        {
            var access = new ProjectAccess(mayBuild, supplied is null ? new Dictionary<string, string>() : new Dictionary<string, string> { ["A"] = supplied }, []);
            return string.Join('\n', (await ContractProject.BindAsync(project, "Release", null, build.Read([.. first, .. lines]).Inputs, access, CancellationToken.None)).Errors);
        }

        var unknown = $"{Codes.CatalogInvalid}: '{build.Source}' is not UTF-8 (line 2, column 4), and the project states no CodePage.";

        Assert.AreEqual("", await Bind());
        Assert.AreEqual("", await Bind(supplied: target));
        StringAssert.StartsWith(await Bind(supplied: foreign), unknown);
        StringAssert.StartsWith(await Bind(supplied: foreign + ".gone"), unknown);
        Assert.AreEqual("", await Bind(supplied: foreign, first: "argument=/codepage:1252"));
        Assert.AreEqual("", await Bind(mayBuild: false, supplied: foreign), "A check accepts only evidence for the contract it reads.");
        File.Copy(foreign, target, overwrite: true);
        StringAssert.StartsWith(await Bind(), unknown);
        File.Delete(output);
        StringAssert.StartsWith(await Bind(), unknown);

        File.WriteAllText(build.Source, "class A { }\n// §");
        Assert.AreEqual("", await Bind(supplied: foreign), "Neighbouring case");
    }

    /// <summary>What a generator wrote without a byte order mark is not read by any command, not even by a check.</summary>
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task GeneratedFileOfUnknownEncodingIsNotRead(bool mayBuild)
    {
        using var build = new Handover();
        var project = Handover.Write(Path.Combine(build.Root, "A.csproj"), "<Project />");
        File.Copy(typeof(object).Assembly.Location, build.Library, overwrite: true);
        var generated = Handover.Write(Path.Combine(build.Root, "obj", "generated", "Signs.cs"), "class Signs { }");
        async Task<BoundContracts> Bind() => await ContractProject.BindAsync(project, "Release", null, build.Read([.. build.Lines(), "generated=" + generated]).Inputs, ProjectAccess.Build with { MayBuild = mayBuild }, CancellationToken.None);

        StringAssert.StartsWith((await Bind()).Errors.Single(), $"{Codes.CatalogInvalid}: '{generated}' was written by a source generator without a byte order mark.");
        File.WriteAllText(generated, "class Signs { }", new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        Assert.IsEmpty((await Bind()).Errors, "Neighbouring case");
    }

    /// <summary>What is proven has to be what was compared, so the result names the bytes. A DLL that was not there or could not be read was compared with nothing.</summary>
    [TestMethod]
    public async Task ReadProjectNamesTheBytesOfTheDllItWasComparedWith()
    {
        using var build = new Handover();
        var project = Handover.Write(Path.Combine(build.Root, "A.csproj"), "<Project />");
        File.Copy(typeof(object).Assembly.Location, build.Library, overwrite: true);
        build.Read(build.Lines());
        var dll = Handover.Write(Path.Combine(build.Root, "handed", "A.dll"), "some bytes");
        var access = new ProjectAccess(true, new Dictionary<string, string> { ["A"] = dll }, [Path.Combine(build.Root, "compilation.txt")]);
        Task<CodeCatalogResult> Read() => CodeCatalog.ForCatalogAsync(null, project, "Release", null, "net11-release", access, CancellationToken.None);

        var there = await Read();
        Assert.IsEmpty(there.Errors, string.Join('\n', there.Errors));
        Assert.AreEqual(Hashing.Sha256Hex("some bytes"), there.Compared["A"]);
        StringAssert.StartsWith(there.ForeignAssemblies.Single(), $"{Codes.SourceMismatch}: The DLL '{dll}' does not come from the project as it was read: ");

        using (File.Open(dll, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var locked = await Read();
            Assert.IsEmpty(locked.Compared);
            StringAssert.StartsWith(locked.ForeignAssemblies.Single(), $"{Codes.SourceMismatch}: The DLL '{dll}' cannot be compared with the project: ");
        }

        File.Delete(dll);
        var gone = await Read();
        Assert.IsEmpty(gone.Compared);
        Assert.IsEmpty(gone.ForeignAssemblies, "The decision reports that the DLL is missing.");
    }

    /// <summary>
    /// The PDB names the version of the compiler, and it has to be that of the SDK the project was read with (issue 318). If that compiler is not there, nothing can be compared. A run that
    /// proves refuses the DLL then, a check does not (assumption A12). The DLL is always the same; it is compiled with the Roslyn of this test.
    /// </summary>
    [TestMethod]
    [DataRow(true, "own", null)]
    [DataRow(true, "other", "it was compiled with the compiler version '")]
    [DataRow(true, "gone", "the version of the compiler of its .NET SDK cannot be read from '{0}', so nothing says whether the DLL was compiled with it. Build the project again.")]
    [DataRow(true, "unversioned", "the version of the compiler of its .NET SDK cannot be read from '{0}', so nothing says whether the DLL was compiled with it. Build the project again.")]
    [DataRow(false, "own", null)]
    [DataRow(false, "other", "it was compiled with the compiler version '")]
    [DataRow(false, "gone", null)]
    public async Task DllIsComparedWithTheCompilerOfTheSdkThatMSBuildNames(bool mayBuild, string compiler, string? expected)
    {
        using var build = new Handover();
        build.Compiler = compiler switch
        {
            "own" => build.Compiler,
            "other" => typeof(TestMethodAttribute).Assembly.Location,
            "gone" => build.Compiler + ".gone",
            _ => build.Source,
        };
        var project = Handover.Write(Path.Combine(build.Root, "A.csproj"), "<Project />");
        File.Copy(typeof(object).Assembly.Location, build.Library, overwrite: true);
        var inputs = build.Read(build.Lines()).Inputs;
        var bound = await ContractProject.BindAsync(project, "Release", null, inputs, ProjectAccess.Build, CancellationToken.None);
        var dll = Handover.Write(Path.Combine(build.Root, "handed", "A.dll"), "");
        using (var image = File.Create(dll))
        using (var pdb = File.Create(Path.ChangeExtension(dll, ".pdb")))
        {
            Assert.IsTrue(bound.Compilation!.Emit(image, pdb, options: new EmitOptions(debugInformationFormat: DebugInformationFormat.PortablePdb, pdbFilePath: "A.pdb")).Success);
        }

        var access = new ProjectAccess(mayBuild, new Dictionary<string, string> { ["A"] = dll }, [Path.Combine(build.Root, "compilation.txt")]);
        var read = await CodeCatalog.ForCatalogAsync(null, project, "Release", null, "net11-release", access, CancellationToken.None);

        Assert.IsEmpty(read.Errors, string.Join('\n', read.Errors));
        if (expected is null)
        {
            Assert.IsEmpty(read.ForeignAssemblies, string.Join('\n', read.ForeignAssemblies));
        }
        else
        {
            StringAssert.StartsWith(read.ForeignAssemblies.Single(), $"{Codes.SourceMismatch}: The DLL '{dll}' does not come from the project as it was read: " + expected.Replace("{0}", build.Compiler, StringComparison.Ordinal));
        }
    }
}
