namespace Selvage.Tests;

/// <summary>What <see cref="TestImage"/> finds in a DLL, and that no test has a copy of it.</summary>
// issue 530
[TestClass]
public sealed class TestImageTests
{
    private const string Two = "public static class T { public static int F; public static int M() => 1; public static int N() => 2; public static int N(int a) => a; } public static class U { public static int F; public static int M() => 3; }";

    private static readonly byte[] Image = TestAssemblies.Compile("Two", Two);

    /// <summary>The names are put together here so that this file does not find itself by them.</summary>
    [TestMethod]
    public void ContextsAreMadeInOnePlace()
    {
        const string marker = "isCollect" + "ible";
        var root = Path.Combine(Repo.Root, "tests");
        var found = Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(f => File.ReadAllText(f).Contains(marker, StringComparison.Ordinal))
            .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/')).ToList();
        Assert.AreSequenceEqual(["fixtures/Images/TestImage.cs"], found);
    }

    [TestMethod]
    public void AMemberIsThatOfTheNamedType()
    {
        Assert.AreEqual(3, Called(TestImage.Method(Image, type: "U")));
        Assert.AreEqual(1, Called(TestImage.Method(Image)));
        Assert.AreNotEqual(TestImage.Field(Image, "F"), TestImage.Field(Image, "F", "U"));

        int Called(int token) => (int)TestImage.Load(Image).ManifestModule.ResolveMethod(token)!.Invoke(null, [])!;
    }

    [TestMethod]
    [DataRow("N", "T", DisplayName = "two methods")]
    [DataRow("O", "T", DisplayName = "no method")]
    [DataRow("M", "V", DisplayName = "no type")]
    public void AMethodThatIsNotClearIsNoAnswer(string name, string type)
        => Assert.ThrowsExactly<InvalidOperationException>(() => TestImage.Method(Image, name, type));

    [TestMethod]
    public void AFieldThatIsNotThereIsNoAnswer()
        => Assert.ThrowsExactly<InvalidOperationException>(() => TestImage.Field(Image, "G"));

    [TestMethod]
    public void TheGivenFunctionFindsTheLibrary()
    {
        var library = TestAssemblies.Compile("Lib", "public static class L { public static int N() => 7; }");
        var image = TestAssemblies.Compile("App", "public static class T { public static int M() => L.N(); }", references: library);
        var asked = new List<string?>();

        var loaded = TestImage.Load(image, (c, name) =>
        {
            asked.Add(name.Name);
            return c.LoadFromStream(new MemoryStream(library));
        });

        Assert.AreEqual(7, loaded.GetType("T")!.GetMethod("M")!.Invoke(null, []));
        Assert.AreSequenceEqual(["Lib"], asked);
    }

    [TestMethod]
    public void ARunGivesTheResultOrTheException()
    {
        var library = TestAssemblies.Compile("Lib", "public static class L { public static int N(int a) => a; }");
        var without = TestAssemblies.Compile("Lib", "public static class L { }");
        var image = TestAssemblies.Compile("App", "public static class T { public static int M(int a) => L.N(a); }", references: library);

        Assert.AreEqual("7", TestAssemblies.Run(image, [library], 7));
        Assert.AreEqual("MissingMethodException", TestAssemblies.Run(image, [without], 7));
        Assert.AreEqual("FileNotFoundException", TestAssemblies.Run(image, [], 7));
    }

    [TestMethod]
    public void ARefusalIsThatOfTheExtractorWithTheLibrariesBesideTheDll()
    {
        var library = TestAssemblies.Compile("Lib", "public static class L { public static string N() => null; }");
        var without = TestAssemblies.Compile("Lib", "public static class L { }");
        var image = TestAssemblies.Compile("App", "public static class T { public static int M(int a) { if (a < 0) throw new System.Exception(L.N()); return a; } }", references: library);

        Expect.Accepted(TestAssemblies.Refusal(image, [library]));
        Expect.Refused("T::M uses L::N, which Lib.dll does not have", TestAssemblies.Refusal(image, [without]));
        Expect.Refused("T::M uses L::N, but Lib.dll is neither next to the DLL nor part of .NET", TestAssemblies.Refusal(image, []));
    }

    [TestMethod]
    public void AReplacementThatFindsNothingIsNone()
    {
        Assert.AreEqual("a c", TestAssemblies.Replaced("a b", "b", "c"));
        Assert.Contains("B", Assert.ThrowsExactly<ArgumentException>(() => TestAssemblies.Replaced("a b", "B", "c")).Message);
    }
}
