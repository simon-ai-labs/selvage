using System.Security.Cryptography;

namespace Selvage.Tests;

/// <summary>
/// The skill for AI assistants in the repository of a user (issue 222): a package with a newer text replaces the copy, and nothing else does.
/// MSBuild runs the target of the packages alone, so nothing is compiled or proven here; BuildTests has it in a whole build.
/// </summary>
[TestClass]
public sealed partial class SkillTests
{
    // The two values that belong to the text of pack/skills/selvage/SKILL.md. After a change or a merge the test below says what to enter.
    private const int Revision = 8;
    private const string Digest = "eb3c6912ebc8751ac5cf47d0aa95ca70ac71fe355fc2701fc1671598e4a42c2f";

    private const string Updated = "Selvage: updated the skill for AI assistants in ";
    private const string Wrote = "Selvage: wrote the skill for AI assistants to ";

    private static readonly string[] Assistants = [".claude", ".agents"];

    [GeneratedRegex(@"\nSkill revision: ([1-9][0-9]*)\n\z")]
    private static partial Regex LastLine();

    private static string Source => Path.GetFullPath("pack/skills/selvage/SKILL.md", DiagnosticInventoryTests.Root);

    private static string Text(string revision, string body = "text") => $"# Skill\n\n{body}\n\nSkill revision: {revision}\n";

    // issue 222
    [TestMethod]
    public void RevisionAndDigestBelongToTheTextOfTheSkill()
    {
        var text = File.ReadAllText(Source).ReplaceLineEndings("\n");
        var line = LastLine().Match(text);
        Assert.IsTrue(line.Success, "The last line of pack/skills/selvage/SKILL.md has to be 'Skill revision: <number>'. The build compares it with the copy in the repository of a user.");

        var digest = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text[..(line.Index + 1)])));
        Assert.AreEqual((Revision, Digest), (int.Parse(line.Groups[1].Value, CultureInfo.InvariantCulture), digest), $"""
            The text of pack/skills/selvage/SKILL.md is not the one this test knows.
            1. Look at the skill of the last published version: git show v<version>:pack/skills/selvage/SKILL.md
               If its last line has the same revision as the file now, raise the number in the last line of the file by one. Otherwise no user keeps the new text.
               If its number is lower, or it has none, the number stays: this revision is not published yet.
            2. Enter in tests/Selvage.Tests/SkillTests.cs that number as Revision, and as Digest (it does not depend on the last line):
               {digest}
            """);
    }

    /// <summary>The layout of the packages, and a repository with the project in it.</summary>
    private sealed class Repository : IDisposable
    {
        private readonly TempDirectory _directory = new();

        public Repository(string skill)
        {
            Write("package/skills/selvage/SKILL.md", skill);
            Directory.CreateDirectory(At("package/targets"));
            File.Copy(Path.GetFullPath("pack/Selvage.Build/build/Selvage.Package.targets", DiagnosticInventoryTests.Root), At("package/targets/Selvage.Package.targets"));
            File.Copy(Path.GetFullPath("pack/Selvage.Build/build/Selvage.Help.props", DiagnosticInventoryTests.Root), At("package/targets/Selvage.Help.props"));
            Write("repository/.git/HEAD", "ref: refs/heads/main\n");
            Write("repository/src/P.proj", $"""<Project><Import Project="{At("package/targets/Selvage.Package.targets")}" /></Project>""");
        }

        public string At(string relative) => Path.GetFullPath(relative, _directory.Path);

        public string Copy(string assistant) => At($"repository/{assistant}/skills/selvage/SKILL.md");

        public void Write(string relative, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(At(relative))!);
            File.WriteAllText(At(relative), text);
        }

        public void WriteCopies(string text)
        {
            foreach (var assistant in Assistants)
            {
                Write(Copy(assistant), text);
            }
        }

        public async Task<string> BuildAsync(params string[] options)
        {
            var build = await ProcessRunner.RunAsync("dotnet", ["msbuild", At("repository/src/P.proj"), "-nologo", "-v:m", "-t:_SelvageSkill", .. options], At("repository"),
                TimeSpan.FromMinutes(10), new Dictionary<string, string?> { ["MSBUILDDISABLENODEREUSE"] = "1" });
            Assert.AreEqual(0, build.ExitCode, build.StandardOutput + build.StandardError);
            return build.StandardOutput;
        }

        /// <summary>Every file of the repository but those the test put there.</summary>
        public string[] Files() => [.. Directory.EnumerateFiles(At("repository"), "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 })
            .Select(f => Path.GetRelativePath(At("repository"), f).Replace('\\', '/')).Where(f => !f.StartsWith(".git/", StringComparison.Ordinal) && !f.StartsWith("src/", StringComparison.Ordinal)).Order(StringComparer.Ordinal)];

        public void Dispose() => _directory.Dispose();
    }

    private static readonly string[] BothCopies = [".agents/skills/selvage/SKILL.md", ".claude/skills/selvage/SKILL.md"];

    /// <summary>What the packages up to 1.1.0 wrote ends with this line. What is cut off in the middle has no revision either.</summary>
    // issue 222
    [TestMethod]
    [DataRow("2", "# Skill\n\nAll diagnostics and limits: https://github.com/simon-ai-labs/selvage\n", DisplayName = "no revision, as in every version up to 1.1.0")]
    [DataRow("2", "# Skill\r\n\r\nAll diagnostics and limits: https://github.com/simon-ai-labs/selvage\r\n", DisplayName = "no revision, Windows line ends")]
    [DataRow("2", "", DisplayName = "empty")]
    [DataRow("2", "# Skill\n\nte", DisplayName = "cut off in the text")]
    [DataRow("2", "# Skill\n\ntext\n\nSkill revision: ", DisplayName = "cut off before the number")]
    [DataRow("2", "# Skill\n\nSkill revision: two\n", DisplayName = "no number")]
    [DataRow("2", "# Skill\n\nSkill revision: 3.1\n", DisplayName = "no whole number")]
    [DataRow("2", "# Skill\n\nSkill revision: -3\n", DisplayName = "negative")]
    [DataRow("2", "# Skill\n\nSkill revision: 99999999999999999999\n", DisplayName = "too long for a number")]
    [DataRow("2", "# Skill\n\nSee Skill revision: 3 of it\n", DisplayName = "not a line of its own")]
    [DataRow("2", "# Skill\n\nSkill revision: 1\n", DisplayName = "lower")]
    [DataRow("10", "# Skill\n\nSkill revision: 9\n", DisplayName = "lower as a number, higher as a text")]
    [DataRow("10", "# Skill\r\n\r\nSkill revision: 9\r\n", DisplayName = "lower, Windows line ends")]
    [DataRow("10", "# Skill\n\nSkill revision: 9", DisplayName = "lower, without a last line end")]
    public async Task OlderCopyIsReplacedInBothPlacesAndTheBuildSaysSo(string revision, string old)
    {
        using var repository = new Repository(Text(revision));
        repository.WriteCopies(old);

        var build = await repository.BuildAsync();

        foreach (var assistant in Assistants)
        {
            Assert.AreEqual(Text(revision), File.ReadAllText(repository.Copy(assistant)));
            StringAssert.Contains(build, $"{Updated}{repository.Copy(assistant)}. Commit it with the project.");
        }

        Assert.DoesNotContain(Wrote, build);
        CollectionAssert.AreEqual(BothCopies, repository.Files(), "Nothing else is left behind.");

        var again = await repository.BuildAsync();
        Assert.AreEqual("", again.Trim(), "The second build has nothing to do and says nothing.");
    }

    // issue 222
    [TestMethod]
    [DataRow("2", "# Skill\n\nedited\n\nSkill revision: 2\n", DisplayName = "the same, edited")]
    [DataRow("2", "# Skill\r\n\r\ntext\r\n\r\nSkill revision: 2\r\n", DisplayName = "the same, Windows line ends")]
    [DataRow("2", "# Skill\n\ntext\n\nSkill revision: 2", DisplayName = "the same, without a last line end")]
    [DataRow("2", "# Skill\n\ntext\n\nSkill revision: 2\n\nOur own instructions.\n", DisplayName = "the same, with something added at the end")]
    [DataRow("2", "# Skill\n\ntext\n\nSkill revision: 3\n", DisplayName = "higher")]
    [DataRow("9", "# Skill\n\ntext\n\nSkill revision: 10\n", DisplayName = "higher as a number, lower as a text")]
    [DataRow("9", "# Skill\r\n\r\nedited\r\n\r\nSkill revision: 10\r\n", DisplayName = "higher, Windows line ends")]
    public async Task CopyOfTheSameOrAHigherRevisionStays(string revision, string copy)
    {
        using var repository = new Repository(Text(revision));
        repository.WriteCopies(copy);

        var build = await repository.BuildAsync();

        Assert.AreEqual("", build.Trim());
        foreach (var assistant in Assistants)
        {
            Assert.AreEqual(copy, File.ReadAllText(repository.Copy(assistant)));
        }
    }

    /// <summary>MSBuild gives some characters a meaning, drops empty lines where it reads a file by lines, and turns a backslash into a slash on Linux.</summary>
    // issue 222
    [TestMethod]
    public async Task MissingCopyIsWrittenWithEveryCharacterAndTheOtherStays()
    {
        var text = Text("2", "a;b ; c, 50%25 $(HOME) @(Item) %(Meta) 'q' \"d\" `b` \\ * ? \u00fc \u2192\n\n\n  indented\ttab");
        using var repository = new Repository(text);
        repository.Write(repository.Copy(".claude"), Text("3"));

        var build = await repository.BuildAsync();

        Assert.AreEqual(Text("3"), File.ReadAllText(repository.Copy(".claude")));
        CollectionAssert.AreEqual(Encoding.UTF8.GetBytes(text), File.ReadAllBytes(repository.Copy(".agents")));
        StringAssert.Contains(build, $"{Wrote}{repository.Copy(".agents")}. Commit it with the project.");
        Assert.DoesNotContain(Updated, build);
        Assert.DoesNotContain(repository.Copy(".claude"), build);
    }

    /// <summary>The skill quotes messages such as 'error SEL2001'. In a detailed log they would look like errors of the build.</summary>
    // issue 222
    [TestMethod]
    public async Task DetailedLogDoesNotRepeatTheTextOfTheSkill()
    {
        const string Quoted = "Amounts.cs(13,9): error SEL2001: quoted in the skill";
        using var repository = new Repository(Text("2", Quoted));

        Assert.DoesNotContain(Quoted, await repository.BuildAsync("-v:d"), "written");
        Assert.DoesNotContain(Quoted, await repository.BuildAsync("-v:d"), "current");
        repository.WriteCopies(Text("1", Quoted));
        Assert.DoesNotContain(Quoted, await repository.BuildAsync("-v:d"), "replaced");
        Assert.AreEqual(Text("2", Quoted), File.ReadAllText(repository.Copy(".claude")));
    }

    // issue 222
    [TestMethod]
    [DataRow("-p:SelvageSkill=false")]
    [DataRow("-p:DesignTimeBuild=true")]
    public async Task PropertyAndDesignTimeBuildWriteAndReplaceNothing(string option)
    {
        using var repository = new Repository(Text("2"));

        Assert.AreEqual("", (await repository.BuildAsync(option)).Trim());
        Assert.IsEmpty(repository.Files());

        repository.WriteCopies(Text("1"));
        Assert.AreEqual("", (await repository.BuildAsync(option)).Trim());
        Assert.AreEqual(Text("1"), File.ReadAllText(repository.Copy(".claude")));
        Assert.AreEqual(Text("1"), File.ReadAllText(repository.Copy(".agents")));

        StringAssert.Contains(await repository.BuildAsync(), Updated, "Without the option the same build replaces it.");
    }

    // issue 222
    [TestMethod]
    [DataRow("a file where the directory should be")]
    [DataRow("a directory where the file should be")]
    [DataRow("another program has the file")]
    public async Task CopyThatCannotBeReadOrWrittenIsAWarningAndTheOtherIsReplaced(string obstacle)
    {
        using var repository = new Repository(Text("2"));
        repository.Write(repository.Copy(".agents"), Text("1"));
        FileStream? held = null;
        if (obstacle.StartsWith("a file", StringComparison.Ordinal))
        {
            repository.Write("repository/.claude", "a file");
        }
        else if (obstacle.StartsWith("a directory", StringComparison.Ordinal))
        {
            Directory.CreateDirectory(repository.Copy(".claude"));
        }
        else
        {
            repository.Write(repository.Copy(".claude"), Text("3"));
            held = new FileStream(repository.Copy(".claude"), FileMode.Open, FileAccess.Read, FileShare.None);
        }

        string build;
        using (held)
        {
            build = await repository.BuildAsync();
        }

        StringAssert.Contains(build, "warning MSB");
        Assert.DoesNotContain("   at ", build, "A warning, and not the stack of an unexpected failure.");
        Assert.DoesNotContain(repository.Copy(".claude") + ". Commit", build);
        Assert.AreEqual(Text("2"), File.ReadAllText(repository.Copy(".agents")));
        StringAssert.Contains(build, Updated + repository.Copy(".agents"));
        Assert.DoesNotContain(f => f.EndsWith(".tmp", StringComparison.Ordinal), repository.Files(), "No temporary file is left behind.");
        if (held is not null)
        {
            Assert.AreEqual(Text("3"), File.ReadAllText(repository.Copy(".claude")), "What cannot be read may be newer, so it stays.");
        }
    }

    /// <summary>
    /// The projects of a solution build in several processes and find the same old copy. In the first round the processes only start, so the old
    /// copy comes back for each of the further ones, and then all of them replace it at once.
    /// </summary>
    // issue 222
    [TestMethod]
    public async Task ProjectsThatBuildAtTheSameTimeLeaveOneWholeCopyAndNoWarning()
    {
        using var repository = new Repository(File.ReadAllText(Source));
        repository.Write("old.md", Text("1"));
        var projects = Enumerable.Range(0, 8).Select(i => repository.At($"repository/src/P{i}.proj")).ToList();
        foreach (var project in projects)
        {
            File.Copy(repository.At("repository/src/P.proj"), project);
        }

        repository.Write("repository/src/P.proj", $"""
            <Project>
              <ItemGroup>
                <Old Include="{repository.At("old.md")};{repository.At("old.md")}" />
                <Copied Include="{string.Join(';', Assistants.Select(repository.Copy))}" />
                <Round Include="{string.Join(';', Enumerable.Range(1, 20))}" />
              </ItemGroup>
              <Target Name="_SelvageSkill" DependsOnTargets="Rounds" />
              <Target Name="Rounds" Outputs="%(Round.Identity)">
                <Copy SourceFiles="@(Old)" DestinationFiles="@(Copied)" />
                <MSBuild Projects="{string.Join(';', projects)}" Targets="_SelvageSkill" Properties="Round=%(Round.Identity)" BuildInParallel="true" />
              </Target>
            </Project>
            """);

        var build = await repository.BuildAsync("-m:4");

        Assert.DoesNotContain("warning", build);
        Assert.IsGreaterThanOrEqualTo(40, Regex.Count(build, Regex.Escape(Updated)), "Two copies in each of twenty rounds.");
        foreach (var assistant in Assistants)
        {
            Assert.AreEqual(File.ReadAllText(Source), File.ReadAllText(repository.Copy(assistant)));
        }

        CollectionAssert.AreEqual(BothCopies, repository.Files(), "No temporary file is left behind.");
    }
}
