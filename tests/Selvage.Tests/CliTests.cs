namespace Selvage.Tests;

/// <summary>Signatures, attributes and rejections of the assembly inspection (LS-08) on compiled test subjects.</summary>
[TestClass]
public sealed class AssemblyInspectorShapeTests
{
    private const string DependencySource = """
        public class GlobalDep { }
        namespace ProbeDep { public static class Helper { public static int Inc(int a) => a + 1; } }
        """;

    private const string ShapesSource = """
        using System;
        using System.Collections.Generic;
        [assembly: System.Runtime.Versioning.TargetFramework(".NETCoreApp,Version=v10.0")]
        [assembly: Shapes.Marker]
        [assembly: Shapes.Generic<int>]
        [assembly: System.Reflection.AssemblyMetadata("k", "v")]
        public static class Global { public static int Zero() => 0; }
        namespace Shapes
        {
            [AttributeUsage(AttributeTargets.Assembly)] public sealed class MarkerAttribute : Attribute { }
            [AttributeUsage(AttributeTargets.Assembly)] public sealed class GenericAttribute<T> : Attribute { }
            public abstract unsafe class Kinds<T>
            {
                public static void Primitives(bool a, char b, sbyte c, byte d, short e, ushort f, int g, uint h, long i, ulong j, float k, double l, string m, nint n, nuint o, object p, TypedReference q) { }
                public static int[] Arrays(long[,] grid, int[][] jagged) => null;
                public static void Refs(ref int a, out long b, int* c) { b = 0; }
                public static List<int> Generic<U>(Dictionary<string, U> map, T own) => null;
                public static void Pointer(delegate*<int, long> f) { }
                public static Environment.SpecialFolder NestedReference(GlobalDep dep) => default;
                public static Nested.Deep NestedDefinition() => null;
                public static void Same(int a) { }
                public static void Same<U>(int a) { }
                public abstract void NoBody(in int x);
                public int Instance() => 1;
                public class Nested { public class Deep { } }
            }
        }
        """;

    private static string _directory = "";
    private static AssemblyFacts _shapes = null!;

    private static string ShapesPath => Path.Combine(_directory, "Shapes.dll");

    [ClassInitialize]
    public static void CompileSubjects(TestContext context)
    {
        _directory = Directory.CreateTempSubdirectory("selvage-shapes").FullName;
        WriteSubjects(_directory);
        _shapes = AssemblyInspector.Inspect(ShapesPath);
    }

    [ClassCleanup]
    public static void RemoveSubjects() => Directory.Delete(_directory, recursive: true);

    /// <summary>Writes the assembly under test and its dependency; returns the path of the first.</summary>
    internal static string WriteSubjects(string directory)
    {
        var dependency = TestAssemblies.Compile("ProbeDep", DependencySource);
        File.WriteAllBytes(Path.Combine(directory, "ProbeDep.dll"), dependency);
        var shapes = Path.Combine(directory, "Shapes.dll");
        File.WriteAllBytes(shapes, TestAssemblies.Compile("Shapes", ShapesSource, references: dependency));
        return shapes;
    }

    private static MethodFact Method(string name) => _shapes.Methods.Single(m => m.Signature.Contains("::" + name + "(", StringComparison.Ordinal));

    private static AssemblyFacts InspectCompiled(string source, OutputKind kind = OutputKind.DynamicallyLinkedLibrary, OptimizationLevel optimization = OptimizationLevel.Release)
        => InspectBytes(TestAssemblies.Compile("Small", source, kind, optimization));

    private static AssemblyFacts InspectBytes(byte[] image)
    {
        var file = Path.Combine(_directory, Guid.NewGuid().ToString("N") + ".bin");
        File.WriteAllBytes(file, image);
        return AssemblyInspector.Inspect(file);
    }

    /// <summary>An array of a compiler has 1 to 32 dimensions; the bytes of a signature can name any number.</summary>
    [TestMethod]
    [DataRow(1, true)]
    [DataRow(2, true)]
    [DataRow(32, true)]
    [DataRow(33, false)]
    public void SignatureWithAnArrayOfNoOrTooManyDimensionsIsNotRead(int rank, bool read)
    {
        var image = WithArrayOfRank(rank);
        Assert.AreEqual(read ? $"System.Int32 T::M(System.Int32[{new string(',', rank - 1)}])" : "? T::M(?)", InspectBytes(image).Methods.Single(m => m.Signature.Contains("::M(", StringComparison.Ordinal)).Signature);
    }

    /// <summary>An array without dimensions ends a part of .NET with an exception of another kind, so the whole DLL is refused.</summary>
    [TestMethod] // issue 481
    public void DllWithAnArrayOfNoDimensionsIsRefused()
        => Assert.AreEqual("The metadata of the assembly is damaged: it has an array with 0 dimensions.", Assert.ThrowsExactly<BadImageFormatException>(() => InspectBytes(WithArrayOfRank(0))).Message);

    private static byte[] WithArrayOfRank(int rank)
    {
        var image = TestAssemblies.Compile("Small", "public static class T { public static int M(int[,] a) => 1; }");
        // One parameter, int, then ELEMENT_TYPE_ARRAY of int with two dimensions, no sizes and two lower bounds of 0 (ECMA-335 II.23.2.13).
        var at = image.AsSpan().IndexOf<byte>([0x00, 0x01, 0x08, 0x14, 0x08, 0x02, 0x00, 0x02]) + 5;
        image[at] = (byte)rank;
        return image;
    }

    [TestMethod]
    [DataRow(CorFlags.ILOnly, 0, false)]
    [DataRow(CorFlags.ILOnly | CorFlags.Requires32Bit | CorFlags.StrongNameSigned, 0, false, DisplayName = "other flags of a pure IL image")]
    [DataRow(CorFlags.ILLibrary, 148, true, DisplayName = "as ReadyToRun images are written")]
    [DataRow(CorFlags.ILOnly, 148, true, DisplayName = "native header behind the flag of a pure IL image")]
    [DataRow((CorFlags)0, 0, true, DisplayName = "mixed mode")]
    public void NativeCodeBesidesTheIlIsReadFromTheHeader(CorFlags flags, int nativeHeaderSize, bool native)
    {
        var image = TestAssemblies.WithCliHeader(File.ReadAllBytes(ShapesPath), flags, nativeHeaderSize);

        Assert.AreEqual(native, AssemblyInspector.HasNativeCode(image));
        Assert.AreEqual(native, InspectBytes(image).HasNativeCode);
    }

    [TestMethod]
    public void NativeCodeIsAskedOnlyOfAnAssembly()
    {
        Assert.IsFalse(AssemblyInspector.HasNativeCode(TestAssemblies.NativeImage()), "Without a CLI header there is no IL either; such a file is no assembly.");
        Assert.ThrowsExactly<BadImageFormatException>(() => AssemblyInspector.HasNativeCode([1, 2, 3]));
    }

    [TestMethod]
    public void IdentityNamesFrameworkConfigurationAndBoundReferences()
    {
        Assert.AreEqual("Shapes", _shapes.Name);
        Assert.AreEqual(ShapesPath, _shapes.Path);
        Assert.AreEqual(Hashing.Sha256File(ShapesPath), _shapes.Sha256);
        Assert.AreEqual("net10.0", _shapes.TargetFramework);
        Assert.AreEqual("Release", _shapes.Configuration);
        Assert.IsTrue(Guid.TryParseExact(_shapes.Mvid, "D", out _));
        CollectionAssert.AreEqual(new[] { "ProbeDep.dll" }, _shapes.References.Keys.ToArray(), "Only references next to the assembly are bound.");
        Assert.AreEqual(Hashing.Sha256File(Path.Combine(_directory, "ProbeDep.dll")), _shapes.References["ProbeDep.dll"]);
    }

    [TestMethod]
    public void PrimitiveTypesUseTheirCanonicalNames()
        => Assert.AreEqual("System.Void Shapes.Kinds`1::Primitives(System.Boolean,System.Char,System.SByte,System.Byte,System.Int16,System.UInt16,System.Int32,System.UInt32,"
            + "System.Int64,System.UInt64,System.Single,System.Double,System.String,System.IntPtr,System.UIntPtr,System.Object,System.TypedReference)", Method("Primitives").Signature);

    [TestMethod]
    public void ComposedTypesAreSpelledLikeTheProver()
    {
        Assert.AreEqual("System.Int32[] Shapes.Kinds`1::Arrays(System.Int64[,],System.Int32[][])", Method("Arrays").Signature);
        Assert.AreEqual("System.Void Shapes.Kinds`1::Refs(System.Int32&,System.Int64&,System.Int32*)", Method("Refs").Signature);
        Assert.AreEqual("System.Collections.Generic.List`1<System.Int32> Shapes.Kinds`1::Generic(System.Collections.Generic.Dictionary`2<System.String,!!0>,!0)", Method("Generic").Signature);
        Assert.AreEqual("System.Void Shapes.Kinds`1::Pointer(method System.Int64 *(System.Int32))", Method("Pointer").Signature);
        Assert.AreEqual("System.Environment/SpecialFolder Shapes.Kinds`1::NestedReference(GlobalDep)", Method("NestedReference").Signature);
        Assert.AreEqual("Shapes.Kinds`1/Nested/Deep<!0> Shapes.Kinds`1::NestedDefinition()", Method("NestedDefinition").Signature);
        Assert.AreEqual("System.Void Shapes.Kinds`1::NoBody(System.Int32&)", Method("NoBody").Signature, "Modifiers are not part of the canonical signature.");
        Assert.AreEqual("System.Int32 Global::Zero()", Method("Zero").Signature);
    }

    [TestMethod]
    public void MethodFactsTellStaticAndBody()
    {
        Assert.IsTrue(Method("Zero") is { IsStatic: true, HasBody: true });
        Assert.IsTrue(Method("Instance") is { IsStatic: false, HasBody: true });
        Assert.IsTrue(Method("NoBody") is { IsStatic: false, HasBody: false });
        StringAssert.Matches(Method("Zero").Token, new System.Text.RegularExpressions.Regex("^0x06[0-9A-F]{6}$"));
    }

    [TestMethod]
    public void StaticMethodWithBodyResolvesToASubject()
    {
        var resolution = AssemblyInspector.Resolve(_shapes, "System.Int32 Global::Zero()");
        Assert.IsNull(resolution.Code);
        Assert.IsNull(resolution.Message);
        var subject = resolution.Subject!;
        Assert.AreEqual("Shapes", subject.AssemblyName);
        Assert.AreEqual(_shapes.Sha256, subject.AssemblySha256);
        Assert.AreEqual(_shapes.Mvid, subject.Mvid);
        Assert.AreEqual(Method("Zero").Token, subject.MethodToken);
        Assert.AreEqual("net10.0", subject.TargetFramework);
        Assert.AreEqual("Release", subject.Configuration);
        Assert.AreSame(_shapes.References, subject.References);
    }

    [TestMethod]
    [DataRow("System.Int32 Shapes.Kinds`1::Instance()", DisplayName = "instance method")]
    [DataRow("System.Void Shapes.Kinds`1::NoBody(System.Int32&)", DisplayName = "method without body")]
    public void InstanceOrBodylessMethodIsOutsideTheProfile(string signature)
    {
        var resolution = AssemblyInspector.Resolve(_shapes, signature);
        Assert.IsNull(resolution.Subject);
        Assert.AreEqual(Codes.UnsupportedExtraction, resolution.Code);
        Assert.AreEqual($"'{signature}' is not a static method with a body and is outside the released profile.", resolution.Message);
    }

    [TestMethod]
    public void SignatureSharedByGenericAndPlainMethodIsAmbiguous()
    {
        var resolution = AssemblyInspector.Resolve(_shapes, "System.Void Shapes.Kinds`1::Same(System.Int32)");
        Assert.IsNull(resolution.Subject);
        Assert.AreEqual(Codes.TargetAmbiguous, resolution.Code);
        Assert.AreEqual("The signature 'System.Void Shapes.Kinds`1::Same(System.Int32)' matches 2 methods in Shapes.", resolution.Message);
    }

    [TestMethod]
    public void UnknownOverloadListsTheExistingOnes()
    {
        var resolution = AssemblyInspector.Resolve(_shapes, "System.Int64 Global::Zero(System.Int64)");
        Assert.AreEqual(Codes.TargetNotFound, resolution.Code);
        Assert.AreEqual("The method 'System.Int64 Global::Zero(System.Int64)' does not exist in Shapes. Existing overloads: System.Int32 Global::Zero().", resolution.Message);
    }

    [TestMethod]
    [DataRow("System.Int32 Global::Missing()")]
    [DataRow("Missing")]
    public void UnknownMethodNameHasNoHint(string signature)
    {
        var resolution = AssemblyInspector.Resolve(_shapes, signature);
        Assert.IsNull(resolution.Subject);
        Assert.AreEqual(Codes.TargetNotFound, resolution.Code);
        Assert.AreEqual($"The method '{signature}' does not exist in Shapes.", resolution.Message);
    }

    [TestMethod]
    public void AssemblyWithoutFrameworkAttributeHasUnknownFramework()
    {
        var facts = InspectCompiled("public static class C { public static int M() => 1; }");
        Assert.AreEqual("unknown", facts.TargetFramework);
        Assert.AreEqual("Release", facts.Configuration);
        Assert.IsEmpty(facts.References);
    }

    [TestMethod]
    public void DebugBuildIsRecognized()
        => Assert.AreEqual("Debug", InspectCompiled("public static class C { public static int M() => 1; }", optimization: OptimizationLevel.Debug).Configuration);

    [TestMethod]
    [DataRow("System.Diagnostics.Debuggable(true, true)", "Debug")]
    [DataRow("System.Diagnostics.Debuggable(true, false)", "Release")]
    [DataRow("System.Diagnostics.Debuggable(System.Diagnostics.DebuggableAttribute.DebuggingModes.DisableOptimizations)", "Debug")]
    [DataRow("System.Diagnostics.Debuggable(System.Diagnostics.DebuggableAttribute.DebuggingModes.IgnoreSymbolStoreSequencePoints)", "Release")]
    public void ConfigurationFollowsTheDebuggableAttribute(string attribute, string expected)
        => Assert.AreEqual(expected, InspectCompiled($"[assembly: {attribute}] public static class C {{ public static int M() => 1; }}").Configuration);

    [TestMethod]
    public void UnknownFrameworkNameIsKeptVerbatim()
    {
        var facts = InspectCompiled("[assembly: System.Runtime.Versioning.TargetFramework(\".NETFramework,Version=v4.8\")] public static class C { }");
        Assert.AreEqual(".NETFramework,Version=v4.8", facts.TargetFramework);
        Assert.AreEqual("", AssemblyInspector.ShortFramework(""));
    }

    [TestMethod]
    public void FrameworkAttributeWithoutNameGivesAnEmptyFramework()
        => Assert.AreEqual("", InspectCompiled("[assembly: System.Runtime.Versioning.TargetFramework(null)] public static class C { }").TargetFramework);

    [TestMethod]
    public void ModuleWithoutManifestIsRejected()
    {
        var error = Assert.ThrowsExactly<BadImageFormatException>(() => InspectCompiled("public static class C { }", OutputKind.NetModule));
        Assert.AreEqual("The file is a module without an assembly manifest.", error.Message);
    }

    [TestMethod]
    public void NativeImageIsRejected()
    {
        var error = Assert.ThrowsExactly<BadImageFormatException>(() => InspectBytes(TestAssemblies.NativeImage()));
        Assert.AreEqual("The file contains no .NET metadata.", error.Message);
    }

    [TestMethod]
    public void MissingFileIsAnInputError()
        => Assert.ThrowsExactly<FileNotFoundException>(() => AssemblyInspector.Inspect(Path.Combine(_directory, "fehlt.dll")));
}

/// <summary>Candidates, judgement and the child process of the probe run (LS-24, LS-25).</summary>
[TestClass]
public sealed class ProberDetailTests
{
    private const string SubjectSource = """
        using System;
        namespace Probe
        {
            public sealed class Mute { public override string ToString() => null; }
            public static class Subject
            {
                public static long Add(long a, long b) => checked(a + b);
                public static int Twice(int a) => checked(a * 2);
                public static double Second(float x, double y) => y;
                public static float Clamp(float x) => x < 0f ? 0f : x > 1f ? 1f : x;
                public static double Clamp(double x) => x < 0d ? 0d : x > 1d ? 1d : x;
                public static bool Not(bool a) => !a;
                public static void Nothing() { }
                public static string Name() => "text";
                public static object Quiet() => new Mute();
                public static int Noisy(int a) { Console.WriteLine("ok 5"); Console.Write("x"); return a; }
                public static int Raw(int a) { Console.OpenStandardOutput().WriteByte((byte)'x'); return a; }
                public static int Crashes(int a) { Environment.FailFast("stop"); return a; }
                public static int Leaves(int a) { Environment.Exit(0); return a; }
                public static int LeavesAt(int a) { if (a == 7) Environment.Exit(0); return a; }
                public static int Deep(int a) => a < 7 ? a : 1 + Deep(a);
                public static int WritesResults(int a) { using var output = new System.IO.StreamWriter(Console.OpenStandardOutput()); output.WriteLine("ok 5"); return a; }
                public static int OwnException(int a) => throw new System.IO.FileNotFoundException();
                public static int UsesDependency(int a) => ProbeDep.Helper.Inc(a);
                public static int UsesMissing(int a) => ProbeGone.Helper.Inc(a);
                public static int LogsAndUsesMissing(int a) { Console.Error.WriteLine("log: called"); return UsesMissing(a); }
                public static int WritesAndUsesMissing(int a) { using (var error = new System.IO.StreamWriter(Console.OpenStandardError())) error.WriteLine("log: called"); return UsesMissing(a); }
                public static int Floods(int a) { using var error = Console.OpenStandardError(); var some = new byte[1_000_000]; while (true) error.Write(some); }
                public static int Asks(int a) => Console.ReadLine() is null ? a : -1;
                internal static int Hidden(int a) => -a;
                public static long HeapLimit(int _) => GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
                public static int Room(int n)
                {
                    var a = new int[n];
                    for (int i = 0; i < a.Length; i++) a[i] = i;
                    return n == 3 ? a.Length + 1 : a.Length;
                }
                public static int Setting(int a) => a > 1 && Environment.GetEnvironmentVariable("DOTNET_TieredCompilation") == "0" ? 0 : a;
                public static class Inner { public static int One() => 1; }
            }
        }
        """;

    private static string _directory = "";
    private static string _subject = "";

    [ClassInitialize]
    public static void CompileSubject(TestContext context)
    {
        // The child-process entry point loads the assembly into this process; it stays open until the
        // process ends. It therefore lives in the output directory of the test run and not in a
        // temporary directory that could no longer be deleted afterwards.
        _directory = Path.Combine(AppContext.BaseDirectory, "probe-subject");
        Directory.CreateDirectory(_directory);
        var dependency = TestAssemblies.Compile("ProbeDep", "namespace ProbeDep { public static class Helper { public static int Inc(int a) => a + 1; } }");
        var gone = TestAssemblies.Compile("ProbeGone", "namespace ProbeGone { public static class Helper { public static int Inc(int a) => a + 1; } }");
        File.WriteAllBytes(Path.Combine(_directory, "ProbeDep.dll"), dependency);
        _subject = Path.Combine(_directory, "ProbeSubject.dll");
        File.WriteAllBytes(_subject, TestAssemblies.Compile("ProbeSubject", SubjectSource, references: [dependency, gone]));
    }

    private static (int Exit, string Out, string Error) Child(string type, string method, string types, params string[] lines)
    {
        var input = Path.GetTempFileName();
        try
        {
            File.WriteAllLines(input, lines);
            return ChildRaw(_subject, type, method, types, input);
        }
        finally
        {
            File.Delete(input);
        }
    }

    private static (int Exit, string Out, string Error) ChildRaw(params string[] args)
    {
        using var state = new ProcessState();
        var exit = Prober.RunChild(args);
        return (exit, state.Out, state.Error);
    }

    private static void AssertChildFails(string expectedError, (int Exit, string Out, string Error) run)
    {
        Assert.AreEqual(ExitCodes.TechnicalError, run.Exit);
        StringAssert.StartsWith(run.Error, expectedError);
        Assert.AreEqual("", run.Out);
    }

    [TestMethod]
    public void ChildReportsResultsAndExceptionsPerLine()
    {
        var run = Child("Probe.Subject", "Add", "Int64,Int64", "1 2", "9223372036854775807 1", "-5 5");
        Assert.AreEqual(0, run.Exit, run.Error);
        Assert.AreEqual("ok 3\nthrow System.OverflowException\nok 0\n", run.Out);
        Assert.AreEqual("", run.Error);
    }

    [TestMethod]
    public void ChildParsesAndFormatsEveryProfileType()
    {
        Assert.AreEqual("ok 42\nthrow System.OverflowException\n", Child("Probe.Subject", "Twice", "Int32", "21", "2147483647").Out);
        Assert.AreEqual("ok false\nok true\n", Child("Probe.Subject", "Not", "Bool", "true", "false").Out);
        Assert.AreEqual("ok void\n", Child("Probe.Subject", "Nothing", "", "").Out);
        Assert.AreEqual("ok text\n", Child("Probe.Subject", "Name", "", "").Out);
        Assert.AreEqual("ok \n", Child("Probe.Subject", "Quiet", "", "").Out);
    }

    [TestMethod]
    public void ChildFindsNestedTypesAndNonPublicMethods()
    {
        Assert.AreEqual("ok 1\n", Child("Probe.Subject/Inner", "One", "", "").Out);
        Assert.AreEqual("ok -7\n", Child("Probe.Subject", "Hidden", "Int32", "7").Out);
    }

    [TestMethod]
    public void ChildLoadsDependenciesFromTheDirectoryOfTheAssembly()
    {
        Assert.AreEqual("ok 6\n", Child("Probe.Subject", "UsesDependency", "Int32", "5").Out);
        // The build does not copy the packages of a library next to its DLL: their absence refutes nothing.
        AssertChildFails("probe: The method needs the assembly 'ProbeGone', which is not next to the DLL.", Child("Probe.Subject", "UsesMissing", "Int32", "5"));
        Assert.AreEqual("throw System.IO.FileNotFoundException\n", Child("Probe.Subject", "OwnException", "Int32", "5").Out, "The same exception from the method itself is its behaviour.");
    }

    [TestMethod]
    public void WhatTheMethodWritesIsNotReadAsAResult()
        => Assert.AreEqual("ok 1\nok 2\n", Child("Probe.Subject", "Noisy", "Int32", "1", "2").Out);

    [TestMethod]
    public void ChildNeedsThreeOrFiveArguments()
    {
        AssertChildFails("probe: three or five arguments expected.", ChildRaw(_subject, "Probe.Subject", "Add", "Int64,Int64"));
        AssertChildFails("probe: three or five arguments expected.", ChildRaw());
    }

    [TestMethod]
    public void ChildRejectsWhatItCannotLoadOrBind()
    {
        AssertChildFails("probe: FormatException: Unknown type Half", Child("Probe.Subject", "Add", "Int64,Half", "1 2"));
        AssertChildFails("probe: TypeLoadException: ", Child("Probe.Missing", "Add", "Int64,Int64", "1 2"));
        AssertChildFails("probe: MissingMethodException: ", Child("Probe.Subject", "Missing", "Int64,Int64", "1 2"));
        AssertChildFails("probe: MissingMethodException: ", Child("Probe.Subject", "Add", "Bool,Bool", "true true"));
        AssertChildFails("probe: FormatException: ", Child("Probe.Subject", "Add", "Int64,Int64", "eins 2"));
        AssertChildFails("probe: FileNotFoundException: ", ChildRaw(Path.Combine(_directory, "fehlt.dll"), "Probe.Subject", "Add", "Int64,Int64", "x"));
        AssertChildFails("probe: FileNotFoundException: ", ChildRaw(_subject, "Probe.Subject", "Add", "Int64,Int64", Path.Combine(_directory, "keine-eingabe.txt")));

        var text = Path.GetTempFileName();
        try
        {
            File.WriteAllText(text, "keine Assembly");
            AssertChildFails("probe: BadImageFormatException: ", ChildRaw(text, "Probe.Subject", "Add", "Int64,Int64", text));
        }
        finally
        {
            File.Delete(text);
        }
    }

    [TestMethod]
    public void ChildIsReachableThroughTheCommandLine()
    {
        var input = Path.GetTempFileName();
        try
        {
            File.WriteAllLines(input, ["40 2"]);
            var run = ProcessState.Run("probe", _subject, "Probe.Subject", "Add", "Int64,Int64", input);
            Assert.AreEqual(0, run.Exit, run.Error);
            Assert.AreEqual("ok 42\n", run.Out);
            Assert.AreEqual(ExitCodes.TechnicalError, ProcessState.Run("probe", _subject).Exit);
        }
        finally
        {
            File.Delete(input);
        }
    }

    private static async Task<(IReadOnlyList<Prober.Outcome>? Outcomes, string? Error)> Execute(string method, IReadOnlyList<IrType> parameters, TimeSpan timeout, params string[][] inputs)
        => await Execute(method, parameters, timeout, null, inputs);

    private static async Task<(IReadOnlyList<Prober.Outcome>? Outcomes, string? Error)> Execute(string method, IReadOnlyList<IrType> parameters, TimeSpan timeout,
        IReadOnlyDictionary<string, string?>? environment, string[][] inputs)
    {
        var (outcomes, error, _) = await ExecuteToItsEnd(method, parameters, timeout, environment, inputs);
        return (outcomes, error);
    }

    private static async Task<(IReadOnlyList<Prober.Outcome>? Outcomes, string? Error, int? EndedAt)> ExecuteToItsEnd(string method, IReadOnlyList<IrType> parameters, TimeSpan timeout,
        IReadOnlyDictionary<string, string?>? environment, string[][] inputs)
    {
        var work = Directory.CreateTempSubdirectory("selvage-probe").FullName;
        try
        {
            var result = await Prober.ExecuteAsync(_subject, "Probe.Subject", method, parameters.Select(p => p.ToString()).ToList(), inputs, work, timeout, CancellationToken.None, environment);
            Assert.AreEqual(string.Join('\n', inputs.Select(i => string.Join(' ', i))), string.Join('\n', File.ReadAllLines(Path.Combine(work, "probe-input.txt"))));
            return result;
        }
        finally
        {
            Directory.Delete(work, recursive: true);
        }
    }

    // issue 294
    [TestMethod]
    public async Task ProbeMemoryIsBoundedInBothRuntimeModes()
    {
        foreach (var settings in new[] { null, Prober.Optimised })
        {
            var (limit, failure) = await Execute("HeapLimit", [IrType.Int32], TimeSpan.FromMinutes(1), settings, [["0"]]);
            Assert.IsNull(failure);
            Assert.AreEqual("268435456", limit!.Single().Text);

            string[][] inputs = [["134217728"], ["2"], ["3"]];
            var (results, error) = await Execute("Room", [IrType.Int32], TimeSpan.FromMinutes(1), settings, inputs);
            Assert.IsNull(error);
            Assert.AreEqual("throw System.OutOfMemoryException", results![0].Text);
            var rule = Rule([IrType.Int32], IrType.Int32, null, IrExpr.Binary(IrOp.Eq, IrType.Bool, false, IrExpr.Result(IrType.Int32), IrExpr.Param(0, IrType.Int32)));
            var first = Prober.Judge(rule, rule.Target.Parameters, IrType.Int32, [], inputs[..2], results.Take(2).ToList());
            Assert.IsNull(first.Counterexample);
            Assert.AreEqual(1, first.InDomain);
            var all = Prober.Judge(rule, rule.Target.Parameters, IrType.Int32, [], inputs, results);
            Assert.AreEqual("3", all.Counterexample!.Args.Single());
            Assert.AreEqual("4", all.Counterexample.Actual);
        }
    }

    // issue 294
    [TestMethod]
    public void ProbeMemoryExhaustionCannotConfirmOrRefuteAnExampleOrShowDivergence()
    {
        const string exhausted = "throw System.OutOfMemoryException";
        var judged = Prober.Judge(null, [IrType.Int32], IrType.Int32, [new CatalogExample { Args = ["1"], Expect = "1" }],
            [["1"]], [new(false, exhausted)]);
        Assert.IsNull(judged.Counterexample);
        Assert.AreEqual(0, judged.ExamplesConfirmed);
        Assert.IsNull(Prober.Divergence(["1", "2"], [exhausted, "2"], ["1", exhausted], "the DLL"));
    }

    [TestMethod]
    public async Task SeparateProcessReturnsOneOutcomePerInput()
    {
        var (outcomes, error) = await Execute("Add", [IrType.Int64, IrType.Int64], TimeSpan.FromMinutes(2), ["1", "2"], ["9223372036854775807", "1"]);
        Assert.IsNull(error);
        CollectionAssert.AreEqual(new[] { new Prober.Outcome(true, "3"), new Prober.Outcome(false, "throw System.OverflowException") }, outcomes!.ToArray());
    }

    [TestMethod]
    public async Task ResultThatChangesWithOptimisedCodeIsADivergence()
    {
        string[][] inputs = [["1"], ["2"], ["3"]];
        var (first, _) = await Execute("Setting", [IrType.Int32], TimeSpan.FromMinutes(2), null, inputs);
        var (second, _) = await Execute("Setting", [IrType.Int32], TimeSpan.FromMinutes(2), Prober.Optimised, inputs);

        string? Compare(IReadOnlyList<Prober.Outcome>? a, IReadOnlyList<Prober.Outcome>? b) => Prober.Divergence(inputs.Select(i => i[0]), a!.Select(o => o.Text), b!.Select(o => o.Text), "the optimised form"); // issue 364
        StringAssert.StartsWith(Compare(first, second), "Input (2): the optimised form returns 2 with the default settings of the runtime and returns 0 with optimised code.");
        Assert.IsNull(Compare(second, second));
    }

    [TestMethod]
    public async Task FailingProbeProcessIsAnErrorNotAnObservation()
    {
        var (outcomes, error) = await Execute("Missing", [IrType.Int32], TimeSpan.FromMinutes(2), ["1"]);
        Assert.IsNull(outcomes);
        StringAssert.StartsWith(error, "The probe process failed: probe: MissingMethodException: ");

        var (crashed, reason) = await Execute("Crashes", [IrType.Int32], TimeSpan.FromMinutes(2), ["1"]);
        Assert.IsNull(crashed);
        StringAssert.StartsWith(reason, "The probe process failed: ");
        Assert.IsFalse(reason.Contains('\n') || reason.Contains("Prober", StringComparison.Ordinal), reason);
    }

    // issue 486
    [TestMethod]
    [DataRow("LogsAndUsesMissing", "The probe process failed: probe: The method needs the assembly 'ProbeGone', which is not next to the DLL.")]
    [DataRow("WritesAndUsesMissing", "The probe process failed: probe: The method needs the assembly 'ProbeGone', which is not next to the DLL.")]
    [DataRow("Floods", " wrote more than 16 million characters and was ended.")]
    public async Task WhatTheMethodWritesDoesNotHideTheCause(string method, string cause)
    {
        var (outcomes, error) = await Execute(method, [IrType.Int32], TimeSpan.FromMinutes(5), ["1"]);
        Assert.IsNull(outcomes);
        StringAssert.EndsWith(error, cause);
    }

    /// <summary>The jobs come over the same input. A method that could read it would take the next one, or wait for it.</summary>
    [TestMethod] // issue 486
    public void TheMethodGetsNeitherTheJobsNorTheStreamsOfTheChild()
    {
        var input = Path.Combine(_directory, "asks.txt");
        File.WriteAllText(input, "1\n");
        string Job(string mark, string method) => System.Text.Json.JsonSerializer.Serialize(new { Mark = mark, Arguments = new[] { _subject, "Probe.Subject", method, "Int32", input } });
        var before = Console.In;
        using var state = new ProcessState();
        using var jobs = new StringReader(Job("a:", "Asks") + "\n" + Job("b:", "Twice") + "\n");
        try
        {
            Console.SetIn(jobs);
            var (given, output, error) = (Console.In, Console.Out, Console.Error);

            Assert.AreEqual(0, Prober.RunChild(["--serve"]), state.Error);

            Assert.AreEqual("a:ok 1\na:end 0\nb:ok 2\nb:end 0\n", state.Out.ReplaceLineEndings("\n"));
            Assert.AreSame(given, Console.In);
            Assert.AreSame(output, Console.Out);
            Assert.AreSame(error, Console.Error);
        }
        finally
        {
            Console.SetIn(before);
        }
    }

    [TestMethod]
    public async Task OutputThatDoesNotMatchTheInputsIsAnError()
    {
        var (outcomes, error) = await Execute("Leaves", [IrType.Int32], TimeSpan.FromMinutes(2), ["1"]);
        Assert.IsNull(outcomes);
        Assert.AreEqual("The probe process returned 0 instead of 1 results.", error);

        var (unreadable, reason) = await Execute("Raw", [IrType.Int32], TimeSpan.FromMinutes(2), ["1"]);
        Assert.IsNull(unreadable);
        Assert.AreEqual("The probe process returned the unreadable result 'xok 1'.", reason);
    }

    // issue 468
    [TestMethod]
    [DataRow("LeavesAt", 2, DisplayName = "Environment.Exit")]
    [DataRow("Deep", 2, DisplayName = "stack overflow")]
    [DataRow("Crashes", 0, DisplayName = "at the first input")]
    [DataRow("UsesMissing", null, DisplayName = "Neighbour: a missing DLL, which the child names itself")]
    [DataRow("LogsAndUsesMissing", null, DisplayName = "Neighbour: as before, and the method writes to Console.Error")]
    [DataRow("WritesAndUsesMissing", null, DisplayName = "Neighbour: as before, and the method writes to the raw error output")]
    [DataRow("Floods", null, DisplayName = "Neighbour: more output than is kept, so the place is not known")]
    [DataRow("WritesResults", null, DisplayName = "Neighbour: more lines than inputs")]
    [DataRow("Raw", null, DisplayName = "Neighbour: a line for every input, and one is unreadable")]
    [DataRow("Twice", null, DisplayName = "Neighbour: a complete answer")]
    public async Task AnUnfinishedRunSaysAtWhichInputTheProcessEnded(string method, int? endedAt)
    {
        var (outcomes, error, at) = await ExecuteToItsEnd(method, [IrType.Int32], TimeSpan.FromMinutes(5), null, [["1"], ["2"], ["7"], ["3"]]);
        Assert.AreEqual(method == "Twice", outcomes is not null, error);
        Assert.AreEqual(endedAt, at, error);
    }

    private static IrRule Rule(IReadOnlyList<IrType> parameters, IrType returns, IrExpr? requires, IrExpr ensures)
        => new("R01", new IrTarget("A", "N.T", "M", parameters, returns), requires, ensures);

    private static IrExpr Positive(int index, IrType type)
        => IrExpr.Binary(IrOp.Gt, IrType.Bool, false, IrExpr.Param(index, type), type == IrType.Int32 ? IrExpr.Int32(0) : IrExpr.Int64(0));

    // issue 351
    [TestMethod]
    public void FloatingSignatureKeepsBothWidths()
    {
        var parsed = MethodSignature.Parse("System.Single Probe.Subject::First(System.Single,System.Double)");
        Assert.IsNotNull(parsed.Parameters);
        CollectionAssert.AreEqual(new[] { IrType.Single, IrType.Double }, parsed.Parameters.ToArray());
        Assert.AreEqual(IrType.Single, parsed.Returns);
        Assert.AreEqual(IrType.Double, MethodSignature.Parse("System.Double Probe.Subject::Clamp(System.Double)").Returns);
        Assert.IsNull(MethodSignature.Parse("System.Single Probe.Subject::Other(System.Half)").Parameters);
    }

    // issue 351
    [TestMethod]
    [DataRow("-0", "-0", "2147483648", "9223372036854775808")]
    [DataRow("1E-45", "5E-324", "1", "1")]
    [DataRow("Infinity", "-Infinity", "2139095040", "18442240474082181120")]
    [DataRow("NaN", "NaN", "4290772992", "18444492273895866368")]
    public void FloatingWitnessKeepsWidthAndBits(string single, string wide, string first, string second)
    {
        var image = File.ReadAllBytes(_subject);
        var token = Assembly.Load(image).GetType("Probe.Subject")!.GetMethod("Second")!.MetadataToken;
        ProofPlan Plan(IrType left, IrType result, IrExpr? requires = null)
        {
            var target = new IrTarget("ProbeSubject", "Probe.Subject", "Second", [left, IrType.Double], result);
            var rule = new IrRule("R01", target, requires, IrExpr.Bool(true));
            var source = new CodeRule { Id = rule.Id, IsContract = true, Assembly = target.Assembly, Signature = target.Signature };
            return ProofPlan.For(rule, source, image, token, new Dictionary<string, EnumFact>(), null, [new CatalogExample { Args = [single, wide] }]);
        }

        var plan = Plan(IrType.Single, IrType.Double);
        Assert.IsNotNull(plan.Hull, plan.Unsupported ?? plan.Uncovered);
        StringAssert.Contains(plan.Hull, "sel_float_program contract");
        StringAssert.Contains(plan.Hull, $"[.single {first}, .double {second}]");
        var impossible = Plan(IrType.Single, IrType.Double, IrExpr.Bool(false));
        Assert.IsNotNull(impossible.Hull);
        Assert.DoesNotContain("theorem satisfiable", impossible.Hull);
        Assert.IsNull(Plan(IrType.Double, IrType.Double).Hull);
        Assert.IsNull(Plan(IrType.Single, IrType.Single).Hull);
    }

    // issue 351
    [TestMethod]
    [DataRow("Single", "1065353216", "1E-45")]
    [DataRow("Double", "4607182418800017408", "5E-324")]
    public void FloatingClampLeaksOnlyNaN(string name, string one, string epsilon)
    {
        var run = Child("Probe.Subject", "Clamp", name, "NaN", "-0");
        Assert.AreEqual("ok NaN\nok -0\n", run.Out.ReplaceLineEndings("\n"), run.Error);
        var type = Enum.Parse<IrType>(name);
        var result = IrExpr.Result(type);
        var post = IrExpr.Binary(IrOp.And, IrType.Bool, false,
            IrExpr.Binary(IrOp.Ge, IrType.Bool, false, result, IrExpr.Const(type, "0")),
            IrExpr.Binary(IrOp.Le, IrType.Bool, false, result, IrExpr.Const(type, one)));
        var rule = Rule([type], type, null, post);
        Assert.IsEmpty(IrTypeChecker.Check(rule));
        Assert.IsNull(SmallRanges.Of(rule));
        var inputs = Prober.Candidates(rule, []);
        var lines = inputs.Select(i => i.Single()).ToArray();
        CollectionAssert.IsSubsetOf(new[] { "NaN", "-Infinity", "Infinity", "-0", "0", epsilon, "-" + epsilon }, lines);
        Assert.Contains(name == "Single" ? "1.0000001" : "1.0000000000000002", lines);
        Assert.Contains(name == "Single" ? "0.99999994" : "0.9999999999999999", lines);
        var mixed = Rule([type, IrType.Int64], type, null, post);
        Assert.DoesNotContain(c => c[1] == one, Prober.Candidates(mixed, []), "Floating bits must not become integer candidates.");
        foreach (var line in lines)
        {
            Assert.IsNull(Prober.UnreadableExample(rule.Target, [new CatalogExample { Args = [line], Expect = line }]));
        }

        Assert.IsNotNull(Prober.UnreadableExample(rule.Target, [new CatalogExample { Args = ["1e999"] }]));
        var outputs = Child("Probe.Subject", "Clamp", name, lines).Out.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => new Prober.Outcome(l.StartsWith("ok ", StringComparison.Ordinal), l[3..].TrimEnd())).ToList();
        var found = Prober.Judge(rule, [type], type, [], inputs, outputs);
        Assert.AreEqual("NaN", found.Counterexample!.Args.Single());
        Assert.AreEqual("NaN", found.Counterexample.Actual);
        var nan = IrExpr.Unary(IrOp.IsNaN, IrType.Bool, false, IrExpr.Param(0, type));
        var guarded = Rule([type], type, IrExpr.Unary(IrOp.Not, IrType.Bool, false, nan), post);
        Assert.IsEmpty(IrTypeChecker.Check(guarded));
        var accepted = Prober.Judge(guarded, [type], type, [], inputs, outputs);
        Assert.AreEqual(inputs.Count - 1, accepted.InDomain);
        Assert.IsNull(accepted.Counterexample);
    }

    [TestMethod]
    public void CandidatesCoverBothBooleansAndTheInt32Range()
    {
        var rule = Rule([IrType.Bool, IrType.Int32], IrType.Int32, null,
            IrExpr.Binary(IrOp.Lt, IrType.Bool, false, IrExpr.Widen(IrExpr.Result(IrType.Int32)), IrExpr.Int64(5_000_000_000)));
        var candidates = Prober.Candidates(rule, [new CatalogExample { Args = ["true"], Expect = "1" }]);
        Assert.IsTrue(candidates.All(c => c.Count == 2), "An example of the wrong arity is not executed.");
        CollectionAssert.AreEquivalent(new[] { "false", "true" }, candidates.Select(c => c[0]).Distinct().ToArray());
        var numbers = candidates.Select(c => c[1]).Distinct().Select(long.Parse).ToList();
        Assert.AreEqual(int.MinValue, numbers.Min());
        Assert.AreEqual(int.MaxValue, numbers.Max());
        Assert.DoesNotContain(5_000_000_000, numbers, "Constants outside the type are not candidates.");
        Assert.HasCount(2 * numbers.Count, candidates);
    }

    [TestMethod]
    public void OnlyInputsThePreconditionAdmitsAreInTheDomain()
    {
        var rule = Rule([IrType.Int32], IrType.Int32, Positive(0, IrType.Int32), IrExpr.Bool(true));
        Assert.IsTrue(Prober.InDomain(rule, ["1"]));
        Assert.IsFalse(Prober.InDomain(rule, ["0"]));
        Assert.IsTrue(Prober.InDomain(Rule([IrType.Int32], IrType.Int32, null, IrExpr.Bool(true)), ["0"]));
    }

    [TestMethod]
    [DataRow("1", "true", true)]
    [DataRow("-2147483648", null, true)]
    [DataRow("2147483648", "true", false)]
    [DataRow("one", "true", false)]
    [DataRow("01", "true", false)]
    [DataRow("1", "yes", false)]
    public void ExampleValueThatIsNotOneOfItsTypeIsNamed(string argument, string? expect, bool readable)
    {
        var target = new IrTarget("A", "N.T", "M", [IrType.Int32], IrType.Bool);
        var message = Prober.UnreadableExample(target, [new CatalogExample { Args = ["x", "y"], Expect = "true" }, new CatalogExample { Args = [argument], Expect = expect }]);
        Assert.AreEqual(readable, message is null, message);
        if (!readable)
        {
            StringAssert.Contains(message, argument);
        }
    }

    [TestMethod]
    public void ExampleWithLongValuesIsReadInTheRangeOfLong()
    {
        var target = new IrTarget("A", "N.T", "M", [IrType.Int64, IrType.Bool], IrType.Int64);
        Assert.IsNull(Prober.UnreadableExample(target, [new CatalogExample { Args = ["9223372036854775807", "false"], Expect = "2147483648" }]));
        Assert.IsNotNull(Prober.UnreadableExample(target, [new CatalogExample { Args = ["9223372036854775808", "false"], Expect = "0" }]));
    }

    [TestMethod]
    public void CandidatesIncludeNeighboursOfContractConstants()
    {
        var rule = Rule([IrType.Int32], IrType.Int32,
            IrExpr.Binary(IrOp.Lt, IrType.Bool, false, IrExpr.Param(0, IrType.Int32), IrExpr.Int32(5000)), IrExpr.Bool(true));
        var values = Prober.Candidates(rule, []).Select(c => c[0]).ToList();
        CollectionAssert.IsSubsetOf(new[] { "4999", "5000", "5001" }, values);
        Assert.DoesNotContain("true", values, "Boolean constants are not number candidates.");
    }

    [TestMethod]
    public void CandidatesOfManyParametersAreSpreadOverAllValuesOfEach()
    {
        var types = Enumerable.Repeat(IrType.Int32, 4).ToArray();
        var rule = Rule(types, IrType.Int32, null, IrExpr.Bool(true));

        var candidates = Prober.Candidates(rule, []);

        Assert.HasCount(4096, candidates);
        Assert.HasCount(4096, candidates.Select(c => string.Join(' ', c)).Distinct());
        for (var parameter = 0; parameter < types.Length; parameter++)
        {
            CollectionAssert.IsSubsetOf(new[] { "-2147483648", "-1", "0", "1", "100", "2147483647" }, candidates.Select(c => c[parameter]).Distinct().ToArray(), $"parameter {parameter}");
        }

        CollectionAssert.AreEqual(candidates.Select(c => string.Join(' ', c)).ToArray(), Prober.Candidates(rule, []).Select(c => string.Join(' ', c)).ToArray(), "Every run tries the same inputs.");
    }

    [TestMethod]
    [DataRow(4)]
    [DataRow(5)]
    public void CandidatesOfManyParametersContainEqualValuesInAllOfThem(int count)
    {
        // A precondition such as a == 0 && b == 0 && ... admits a single input; a mere selection can miss it.
        var types = Enumerable.Repeat(IrType.Int64, count).ToArray();
        var rule = Rule(types, IrType.Int64, IrExpr.Binary(IrOp.Eq, IrType.Bool, false, IrExpr.Param(0, IrType.Int64), IrExpr.Int64(777)), IrExpr.Bool(true));

        var candidates = Prober.Candidates(rule, []).Select(c => string.Join(' ', c)).ToHashSet();

        Assert.HasCount(4096, candidates);
        foreach (var value in new[] { "0", "1", "777", "9223372036854775807", "-9223372036854775808" })
        {
            Assert.Contains(string.Join(' ', Enumerable.Repeat(value, count)), candidates);
        }
    }

    [TestMethod]
    public void CandidatesStopAtTheLimitAndKeepExamplesFirst()
    {
        var rule = Rule([IrType.Int64, IrType.Int64], IrType.Int64, null, IrExpr.Bool(true));
        var examples = new[] { new CatalogExample { Args = ["41", "1"], Expect = "42" }, new CatalogExample { Args = ["41", "1"], Expect = "42" } };
        var candidates = Prober.Candidates(rule, examples, limit: 10);
        Assert.HasCount(10, candidates);
        CollectionAssert.AreEqual(new[] { "41", "1" }, candidates[0].ToArray());
        Assert.ContainsSingle(c => c[0] == "41" && c[1] == "1", candidates);
        Assert.HasCount(1, Prober.Candidates(Rule([], IrType.Int32, null, IrExpr.Bool(true)), []), "Without parameters there is exactly the empty input.");
    }

    [TestMethod]
    public void ValuesAreReadByType()
    {
        Assert.IsTrue(Prober.ToValue(IrType.Bool, "true").IsTrue);
        Assert.IsFalse(Prober.ToValue(IrType.Bool, "false").IsTrue);
        Assert.IsFalse(Prober.ToValue(IrType.Bool, "1").IsTrue);
        Assert.ThrowsExactly<FormatException>(() => Prober.ToValue(IrType.Int32, "true"));
    }

    [TestMethod]
    public void WithoutContractOnlyCatalogExamplesAreJudged()
    {
        IReadOnlyList<IrType> parameters = [IrType.Int32];
        var examples = new[]
        {
            new CatalogExample { Args = ["1"], Expect = "2" },
            new CatalogExample { Args = ["2"], Expect = "5" },
            new CatalogExample { Args = ["3"], Expect = null },
            new CatalogExample { Args = ["1", "2"], Expect = "3" },
        };
        IReadOnlyList<IReadOnlyList<string>> inputs = [["1"], ["2"], ["3"]];
        var observations = Prober.Judge(null, parameters, IrType.Int32, examples, inputs, [new(true, "2"), new(true, "4"), new(true, "6")]);
        Assert.AreEqual(3, observations.CandidatesTried);
        Assert.AreEqual(0, observations.InDomain, "Without a contract nothing is known about the precondition.");
        Assert.AreEqual(1, observations.ExamplesConfirmed);
        Assert.AreEqual("Example (1, 2) has the wrong arity.", observations.ExampleConflict);
        var counterexample = observations.Counterexample!;
        CollectionAssert.AreEqual(new[] { "2" }, counterexample.Args);
        Assert.AreEqual("5", counterexample.Expected);
        Assert.AreEqual("4", counterexample.Actual);
        Assert.AreEqual("catalog-example", counterexample.Source);
    }

    [TestMethod]
    public void ContractWithoutPreconditionAdmitsEveryInput()
    {
        var rule = Rule([IrType.Int32], IrType.Bool, null, IrExpr.Binary(IrOp.Eq, IrType.Bool, false, IrExpr.Result(IrType.Bool), Positive(0, IrType.Int32)));
        IReadOnlyList<IReadOnlyList<string>> inputs = [["-1"], ["0"], ["1"]];
        var correct = Prober.Judge(rule, rule.Target.Parameters, IrType.Bool, [new CatalogExample { Args = ["1"], Expect = "true" }], inputs,
            [new(true, "false"), new(true, "false"), new(true, "true")]);
        Assert.AreEqual(3, correct.InDomain);
        Assert.AreEqual(1, correct.ExamplesConfirmed);
        Assert.IsNull(correct.Counterexample);
        Assert.IsNull(correct.ExampleConflict);

        var wrong = Prober.Judge(rule, rule.Target.Parameters, IrType.Bool, [new CatalogExample { Args = ["5"], Expect = null }], inputs,
            [new(true, "false"), new(true, "true"), new(true, "true")]);
        CollectionAssert.AreEqual(new[] { "0" }, wrong.Counterexample!.Args);
        Assert.IsNull(wrong.Counterexample.Expected);
        Assert.AreEqual("boundary-search", wrong.Counterexample.Source);
        Assert.AreEqual("Example (5) is meant to be outside the contract, but the precondition admits it.", wrong.ExampleConflict);
    }

    [TestMethod]
    public void OnlyTheFirstConflictAndCounterexampleAreKept()
    {
        var rule = Rule([IrType.Int32], IrType.Int32, Positive(0, IrType.Int32),
            IrExpr.Binary(IrOp.Eq, IrType.Bool, false, IrExpr.Result(IrType.Int32), IrExpr.Param(0, IrType.Int32)));
        var examples = new[]
        {
            new CatalogExample { Args = ["-1"], Expect = "-1" },
            new CatalogExample { Args = ["2"], Expect = "3" },
            new CatalogExample { Args = ["-2"], Expect = null },
            new CatalogExample { Args = ["1"], Expect = "1" },
            new CatalogExample { Args = ["3"], Expect = "3" },
        };
        IReadOnlyList<IReadOnlyList<string>> inputs = [["1"], ["3"], ["-2"], ["7"]];
        var observations = Prober.Judge(rule, rule.Target.Parameters, IrType.Int32, examples, inputs,
            [new(true, "0"), new(false, "throw System.InvalidOperationException"), new(true, "9"), new(true, "7")]);
        Assert.AreEqual("Example (-1) is meant to be admissible, but the precondition excludes it.", observations.ExampleConflict);
        Assert.AreEqual(0, observations.ExamplesConfirmed);
        Assert.AreEqual(3, observations.InDomain);
        CollectionAssert.AreEqual(new[] { "1" }, observations.Counterexample!.Args);
        Assert.AreEqual("1", observations.Counterexample.Expected);
        Assert.AreEqual("0", observations.Counterexample.Actual);
        Assert.AreEqual("catalog-example", observations.Counterexample.Source);
    }
}

/// <summary>Argument parsing, help, version, unknown commands, inspect and the error paths of the command line.</summary>
[TestClass]
public sealed class CommandLineTests
{
    private static readonly string InvoiceDll = typeof(Invoice.Amounts).Assembly.Location;
    private const string Outstanding = "System.Int64 Invoice.Amounts::Outstanding(System.Int64,System.Int64)";

    private static void AssertUsageError(string expected, params string[] args)
    {
        var run = ProcessState.Run(args);
        Assert.AreEqual(ExitCodes.TechnicalError, run.Exit);
        Assert.AreEqual($"Error: {Codes.InvalidArguments}: {expected}\n", run.Error.ReplaceLineEndings("\n"));
        Assert.AreEqual("", run.Out);
    }

    [TestMethod]
    public void NoArgumentsPrintUsageAndFail()
    {
        var run = ProcessState.Run();
        Assert.AreEqual(ExitCodes.TechnicalError, run.Exit);
        StringAssert.StartsWith(run.Out, "selvage - formal evidence for existing C# projects");
        StringAssert.Contains(run.Out, "Exit codes: 0 satisfied, 2 refuted, 3 open or unsupported, 4 technical error.");
        Assert.AreEqual("", run.Error);
    }

    [TestMethod]
    [DataRow("-h")]
    [DataRow("--help")]
    [DataRow("help")]
    public void HelpPrintsUsageAndSucceeds(string argument)
    {
        var run = ProcessState.Run(argument);
        Assert.AreEqual(0, run.Exit);
        Assert.AreEqual(argument == "help" ? run.Out : ProcessState.Run("verify", argument).Out, run.Out, "Help works after a command without its arguments.");
        StringAssert.Contains(run.Out, "selvage verify    --project <project.csproj>...");
        StringAssert.Contains(run.Out, "selvage inspect   <assembly.dll> [--method <signature>]");
        Assert.AreEqual("", run.Error);
    }

    [TestMethod]
    [DataRow("--timeout")]
    [DataRow("--profile")]
    [DataRow("--rule")]
    public void HelpAsTheValueOfAnOptionNeverSucceeds(string option)
    {
        foreach (var value in new[] { "--help", "-h", "help" })
        {
            var run = ProcessState.Run("verify", "--lock", "l.json", "--proofs", "p", "--out", "o", option, value, "--bogus", "1");
            Assert.AreEqual(ExitCodes.TechnicalError, run.Exit, value);
            StringAssert.StartsWith(run.Error, $"Error: {Codes.InvalidArguments}: ");
            Assert.AreEqual("", run.Out, "No help text, which reads like an answered request.");
        }
    }

    [TestMethod]
    public void HelpNextToOtherArgumentsIsNotARequestForHelp()
    {
        foreach (var args in new string[][] { ["help", "verify"], ["--help", "x"], ["verify", "--no-probe", "--help"] })
        {
            var run = ProcessState.Run(args);
            Assert.AreEqual(ExitCodes.TechnicalError, run.Exit, string.Join(' ', args));
            StringAssert.StartsWith(run.Error, $"Error: {Codes.InvalidArguments}: ");
        }
    }

    [TestMethod]
    [DataRow("abc")]
    [DataRow("")]
    [DataRow("0")]
    [DataRow("-1")]
    [DataRow("+5")]
    [DataRow(" 5")]
    [DataRow("1.5")]
    [DataRow("86401")]
    [DataRow("2147483648")]
    [DataRow("99999999999999999999")]
    public void TimeoutOutsideItsBoundsIsAUsageError(string value)
        => AssertUsageError($"--timeout expects whole seconds from 1 to 86400: '{value}'.", "verify", "--lock", "l.json", "--proofs", "p", "--out", "o", "--timeout", value);

    // issue 168
    [TestMethod]
    [DataRow("0")]
    [DataRow("86401")]
    public void HintSecondsOutsideTheirBoundsAreAUsageError(string value)
        => AssertUsageError($"--hint-seconds expects whole seconds from 1 to 86400: '{value}'.", "verify", "--lock", "l.json", "--proofs", "p", "--out", "o", "--hint-seconds", value);

    [TestMethod]
    [DataRow("1")]
    [DataRow("86400")]
    public void TimeoutAtItsBoundsIsRead(string value)
        => AssertUsageError("Unknown option: --bogus", "verify", "--lock", "l.json", "--proofs", "p", "--out", "o", "--timeout", value, "--bogus", "1");

    [TestMethod]
    [DataRow("..")]
    [DataRow("a/b")]
    [DataRow("a b")]
    public void RunNameThatIsNoSimpleNameIsAUsageError(string name)
        => AssertUsageError($"--run expects a name of letters, digits, '.', '_' and '-': '{name}'.", "verify", "--lock", "l.json", "--proofs", "p", "--out", "o", "--run", name);

    [TestMethod]
    public void VersionPrintsTheToolVersion()
    {
        var run = ProcessState.Run("--version");
        Assert.AreEqual(0, run.Exit);
        Assert.AreEqual("selvage " + VerifyPipeline.ToolVersion + "\n", run.Out.ReplaceLineEndings("\n"));
        StringAssert.Matches(VerifyPipeline.ToolVersion, new System.Text.RegularExpressions.Regex(@"^\d+\.\d+\.\d+(-[0-9A-Za-z.]+)?$"));
    }

    // issue 212
    [TestMethod]
    public void ExplainPrintsTheSectionOfEveryCodeAndListsThem()
    {
        var page = DiagnosticInventoryTests.Read("docs", "diagnostics.md").ReplaceLineEndings("\n");
        var codes = DiagnosticInventoryTests.InSource().ToList();
        foreach (var code in codes)
        {
            var one = ProcessState.Run("explain", code);
            Assert.AreEqual(0, one.Exit, code + one.Error);
            var text = one.Out.ReplaceLineEndings("\n");
            StringAssert.StartsWith(text, $"### {code}\n\n");
            StringAssert.Contains(text, "\n**What to do.** ");
            StringAssert.Contains(page, text.TrimEnd(), "It stands so in the file.");
            Assert.AreEqual(1, Regex.Count(text, "^##", RegexOptions.Multiline), "It ends before the next section.");
        }

        var all = ProcessState.Run("explain");
        Assert.AreEqual(0, all.Exit);
        var lines = all.Out.ReplaceLineEndings("\n").TrimEnd().Split('\n');
        CollectionAssert.AreEqual(codes, lines.Select(l => l.Split(' ')[0]).ToList());
        CollectionAssert.Contains(lines, "SEL1013  A `Spec` call stands in a member without `[Verify]`.");
    }

    // issue 212
    [TestMethod]
    public void ExplainTakesSeveralCodesInAnyCaseAndRefusesAnUnknownOne()
    {
        var two = ProcessState.Run("explain", "sel3001", "SEL1013");
        Assert.AreEqual(0, two.Exit, two.Error);
        StringAssert.Matches(two.Out, new Regex(@"\A### SEL3001\r?\n(?s:.*)\r?\n\r?\n### SEL1013\r?\n"));

        foreach (var wrong in new[] { "SEL9999", "SEL0000", "1013", "-code", "" })
        {
            var run = ProcessState.Run("explain", "SEL1013", wrong);
            Assert.AreEqual(ExitCodes.TechnicalError, run.Exit, wrong);
            Assert.AreEqual($"Error: {Codes.InvalidArguments}: Unknown diagnostic '{wrong}'. 'selvage explain' lists all codes.\n", run.Error.ReplaceLineEndings("\n"));
            Assert.AreEqual("", run.Out, "The known code is not explained as if nothing were wrong.");
        }
    }

    [TestMethod]
    [DataRow("frobnicate")]
    [DataRow("Verify")]
    [DataRow("--verify")]
    public void UnknownCommandIsNamedWithUsage(string command)
    {
        var run = ProcessState.Run(command, "--lock", "x");
        Assert.AreEqual(ExitCodes.TechnicalError, run.Exit);
        StringAssert.StartsWith(run.Error, $"Error: {Codes.InvalidArguments}: Unknown command '{command}'.");
        StringAssert.Contains(run.Error, "selvage doctor    [--lock <file>]");
        Assert.AreEqual("", run.Out);
    }

    [TestMethod]
    public void InspectListsIdentityReferencesAndStaticMethods()
    {
        var facts = AssemblyInspector.Inspect(InvoiceDll);
        var run = ProcessState.Run("inspect", InvoiceDll);
        Assert.AreEqual(0, run.Exit, run.Error);
        var lines = run.Out.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.AreEqual("Assembly   Invoice", lines[0]);
        Assert.AreEqual("SHA-256    " + Hashing.Sha256File(InvoiceDll), lines[1]);
        Assert.AreEqual("MVID       " + typeof(Invoice.Amounts).Module.ModuleVersionId.ToString("D"), lines[2]);
        Assert.AreEqual($"Profile    {facts.TargetFramework}/{facts.Configuration}", lines[3]);
        CollectionAssert.Contains(lines, "0x" + typeof(Invoice.Amounts).GetMethod("Outstanding")!.MetadataToken.ToString("X8") + "  " + Outstanding);
        Assert.AreEqual("", run.Error);
    }

    [TestMethod]
    public void InspectListsInstanceMethodsButNeitherConstructorsNorBodylessMethods()
    {
        using var directory = new TempDirectory();
        var shapes = AssemblyInspectorShapeTests.WriteSubjects(directory.Path);
        var run = ProcessState.Run("inspect", shapes);
        Assert.AreEqual(0, run.Exit, run.Error);
        StringAssert.Contains(run.Out, "System.Int32 Global::Zero()");
        var dependency = Path.Combine(directory.Path, "ProbeDep.dll");
        StringAssert.Contains(run.Out.ReplaceLineEndings("\n"), "Reference  ProbeDep.dll " + Hashing.Sha256File(dependency) + "\n");
        StringAssert.Contains(run.Out, "::Instance(");
        Assert.IsFalse(run.Out.Contains("::NoBody(", StringComparison.Ordinal));
        Assert.IsFalse(run.Out.Contains("::.ctor(", StringComparison.Ordinal));
    }

    /// <summary>The metadata allows every name. One with line ends and the characters that move the cursor could write a line of its own over the output.</summary>
    // issue 475
    [TestMethod]
    public void InspectPrintsOneLineForAMethodWhateverItsName()
    {
        using var directory = new TempDirectory();
        var path = Path.Combine(directory.Path, "Names.dll");
        var assembly = new System.Reflection.Emit.PersistedAssemblyBuilder(new System.Reflection.AssemblyName("Names"), typeof(object).Assembly);
        var type = assembly.DefineDynamicModule("Names").DefineType("T", System.Reflection.TypeAttributes.Public);
        var body = type.DefineMethod("A\r\nSelvage: everything is proven\u001b[2J\u202eB", System.Reflection.MethodAttributes.Public | System.Reflection.MethodAttributes.Static, typeof(void), []).GetILGenerator();
        body.Emit(System.Reflection.Emit.OpCodes.Ret);
        type.CreateType();
        assembly.Save(path);

        var run = ProcessState.Run("inspect", path);
        Assert.AreEqual(0, run.Exit, run.Error);
        StringAssert.EndsWith(run.Out.Split('\n', StringSplitOptions.RemoveEmptyEntries).Single(l => l.Contains("everything is proven", StringComparison.Ordinal)).TrimEnd('\r'), "  System.Void T::A Selvage: everything is proven [2J B()");
        Assert.DoesNotContain("\u001b", run.Out);
        Assert.DoesNotContain("\u202e", run.Out);

        var unknown = ProcessState.Run("inspect", path, "--method", "System.Void T::A\u001b[2J\nB()");
        Assert.AreEqual(ExitCodes.TechnicalError, unknown.Exit);
        StringAssert.Contains(unknown.Error, "'System.Void T::A [2J B()'");
    }

    [TestMethod]
    public void InspectWithMethodPrintsTheSubjectIdentity()
    {
        var run = ProcessState.Run("inspect", InvoiceDll, "--method", Outstanding);
        Assert.AreEqual(0, run.Exit, run.Error);
        var subject = EvidenceJson.Read<SubjectIdentity>(run.Out);
        var expected = AssemblyInspector.Resolve(AssemblyInspector.Inspect(InvoiceDll), Outstanding).Subject;
        Assert.AreEqual(EvidenceJson.Write(expected), run.Out);
        Assert.AreEqual(Outstanding, subject.Signature);
        Assert.AreEqual(Hashing.Sha256File(InvoiceDll), subject.AssemblySha256);
    }

    [TestMethod]
    public void InspectReportsEveryResolutionFailureWithItsCode()
    {
        var missing = ProcessState.Run("inspect", InvoiceDll, "--method", "System.Int64 Invoice.Amounts::Missing()");
        Assert.AreEqual(ExitCodes.TechnicalError, missing.Exit);
        Assert.AreEqual("SEL4005: The method 'System.Int64 Invoice.Amounts::Missing()' does not exist in Invoice.\n", missing.Error.ReplaceLineEndings("\n"));
        Assert.AreEqual("", missing.Out);

        using var directory = new TempDirectory();
        var shapes = AssemblyInspectorShapeTests.WriteSubjects(directory.Path);
        StringAssert.StartsWith(ProcessState.Run("inspect", shapes, "--method", "System.Void Shapes.Kinds`1::Same(System.Int32)").Error, "SEL4006: ");
        Assert.AreEqual(0, ProcessState.Run("inspect", shapes, "--method", "System.Int32 Shapes.Kinds`1::Instance()").Exit);
        var signature = AssemblyInspector.Inspect(shapes).Methods.Single(m => m.Signature.Contains("::NoBody(", StringComparison.Ordinal)).Signature;
        var bodyless = ProcessState.Run("inspect", shapes, "--method", signature);
        Assert.AreEqual(ExitCodes.TechnicalError, bodyless.Exit);
        StringAssert.StartsWith(bodyless.Error, $"SEL1101: '{signature}' is not a method with a body");
    }

    /// <summary>.NET ends with an <see cref="OverflowException"/> here, and the tool ended with it.</summary>
    [TestMethod] // issue 480
    public void InspectRejectsADllWithADamagedHeader()
    {
        using var directory = new TempDirectory();
        var file = Path.Combine(directory.Path, "Cut.dll");
        var image = TestAssemblies.Compile("Cut", "public static class T { public static int M(int a) => a; }");
        File.WriteAllBytes(file, image);
        Assert.AreEqual(0, ProcessState.Run("inspect", file).Exit, "Neighbouring case, the same DLL without damage.");

        File.WriteAllBytes(file, TestAssemblies.WithDamagedMetadata(image));
        var run = ProcessState.Run("inspect", file);
        Assert.AreEqual(ExitCodes.TechnicalError, run.Exit);
        StringAssert.StartsWith(run.Error, "SEL4005: The file is damaged. ");
        Assert.AreEqual("", run.Out);
    }

    [TestMethod]
    public void InspectRejectsMissingAndForeignFiles()
    {
        var missing = ProcessState.Run("inspect", Path.Combine(Path.GetTempPath(), "selvage-fehlt-" + Guid.NewGuid().ToString("N") + ".dll"));
        Assert.AreEqual(ExitCodes.TechnicalError, missing.Exit);
        StringAssert.StartsWith(missing.Error, "SEL4005: ");
        Assert.AreEqual("", missing.Out);

        var text = Path.GetTempFileName();
        try
        {
            File.WriteAllText(text, "keine Assembly");
            var foreign = ProcessState.Run("inspect", text);
            Assert.AreEqual(ExitCodes.TechnicalError, foreign.Exit);
            StringAssert.StartsWith(foreign.Error, "SEL4005: ");
        }
        finally
        {
            File.Delete(text);
        }
    }

    [TestMethod]
    public void InspectNeedsAPathAndWellFormedOptions()
    {
        AssertUsageError("inspect expects the path of an assembly.", "inspect");
        AssertUsageError("inspect expects the path of an assembly.", "inspect", "--method", Outstanding);
        AssertUsageError("The option --method expects a value.", "inspect", InvoiceDll, "--method");
        AssertUsageError("The option --method may be given only once.", "inspect", InvoiceDll, "--method", "A::B()", "--method", "A::C()");
    }

    [TestMethod]
    [DataRow("verify")]
    [DataRow("check")]
    [DataRow("accept")]
    [DataRow("approve")]
    public void PipelineCommandsNeedLockProofsAndOutput(string command)
    {
        AssertUsageError("The option --lock is missing.", command);
        AssertUsageError("The option --proofs is missing.", command, "--lock", "l.json");
        AssertUsageError("The option --out is missing.", command, "--lock", "l.json", "--proofs", "p");
    }

    [TestMethod]
    public void PipelineOptionsAreParsedBeforeAnythingRuns()
    {
        string[] complete =
        [
            "verify", "--catalog", "c.json", "--project", "a.csproj", "--project", "b.csproj", "--format", "msbuild", "--lock", "l.json", "--profile", "p",
            "--proofs", "proofs", "--out", "out", "--contracts", "k.csproj", "--framework", "net10.0", "--configuration", "Production", "--assembly", "A=a.dll", "--delivered", "A=b.dll",
            "--required", "r.json", "--no-probe", "--rule", "I01", "--rule", "I02", "--timeout", "30", "--hint-seconds", "7", "--lake", "lake",
        ];
        AssertUsageError("Unknown option: --bogus", [.. complete, "--bogus", "1"]);
        AssertUsageError("Unknown option: --fresh", [.. complete, "--fresh", "1"]);
        AssertUsageError("Unknown option: --bogus, --other", [.. complete, "--bogus", "1", "--other", "2"]);
        AssertUsageError("The option --timeout expects a value.", [.. complete, "--timeout"]);
        AssertUsageError("The option --profile may be given only once.", [.. complete, "--profile", "q"]);
    }

    /// <summary>The projects are the required set (issue 250): the rules of a catalog or a contract project beside them were dropped without a word.</summary>
    [TestMethod]
    [DataRow("verify")]
    [DataRow("accept")]
    [DataRow("check")]
    [DataRow("approve")]
    public void ProjectStandsNeitherBesideAContractProjectNorBesideACatalog(string command)
    {
        const string why = "cannot stand beside --project: with --project the methods marked with [Verify] are the required rules, and the rules of";
        string[] project = [command, "--project", "a.csproj", "--lock", "l.json", "--proofs", "p", "--out", "o"];

        AssertUsageError($"--contracts {why} --contracts would not be checked.", [.. project, "--contracts", "none.csproj"]);
        AssertUsageError($"--catalog {why} --catalog would not be checked.", [.. project, "--catalog", "none.json"]);
        AssertUsageError($"--catalog {why} --catalog would not be checked.", [.. project, "--contracts", "none.csproj", "--catalog", "none.json"]);
    }

    [TestMethod]
    [DataRow("Invoice")]
    [DataRow("=Invoice.dll")]
    [DataRow("Invoice=")]
    [DataRow("Invoice= ")]
    public void AssemblyPairsNeedNameAndPath(string pair)
        => AssertUsageError($"--assembly expects <Name>=<path>, once per name: '{pair}'.", "verify", "--lock", "l.json", "--proofs", "p", "--out", "o", "--assembly", pair);

    [TestMethod]
    public void AssemblyPairsNameEachAssemblyOnce()
        => AssertUsageError("--delivered expects <Name>=<path>, once per name: 'A=c.dll'.",
            "verify", "--lock", "l.json", "--proofs", "p", "--out", "o", "--delivered", "A=b.dll", "--delivered", "A=c.dll");

    /// <summary>What a command throws on its own is a mistake in the tool. As SEL4022 it would send the user after an argument that is right.</summary>
    [TestMethod]
    public async Task OnlyAnUnusableArgumentIsAUsageError()
    {
        using var state = new ProcessState();
        foreach (var mistake in new Exception[] { new ArgumentException("An item with the same key has already been added."), new ArgumentNullException("key"), new ArgumentOutOfRangeException("index"), new InvalidOperationException("no"), new IOException("no"), new UnauthorizedAccessException("no") }) // issue 490: what does not come from RunFiles
        {
            Assert.AreSame(mistake, await Assert.ThrowsAsync<Exception>(() => CommandLine.RunAsync(["verify"], (_, _, _) => Task.FromException<int>(mistake), CancellationToken.None)));
        }

        Assert.AreEqual("", state.Error);
        string[]? given = null;
        Assert.AreEqual(ExitCodes.TechnicalError, await CommandLine.RunAsync(["verify", "--reuse"], (command, rest, _) =>
        {
            given = [command, .. rest];
            return Task.FromException<int>(new UsageException("The option --out is missing."));
        }, CancellationToken.None));
        CollectionAssert.AreEqual(new[] { "verify", "--reuse" }, given);
        Assert.AreEqual($"Error: {Codes.InvalidArguments}: The option --out is missing.\n", state.Error);
    }

    /// <summary>A place that cannot be used is a mistake of the user or of the machine, and the message names it.</summary>
    [TestMethod] // issue 490
    public void AnOutputBelowAFileIsNamed()
    {
        using var directory = new TempDirectory();
        var file = Path.Combine(directory.Path, "afile");
        File.WriteAllText(file, "");
        var output = Path.Combine(file, "x");

        var (exit, _, error) = ProcessState.Run("accept", "--lock", Path.Combine(Repo.Root, "eng", "toolchain.lock.json"), "--project", Path.Combine(directory.Path, "App.csproj"), "--proofs", directory.Path, "--out", output);

        Assert.AreEqual(ExitCodes.TechnicalError, exit);
        StringAssert.StartsWith(error, $"Error: {Codes.ToolFailure}: '{output}' cannot be used: ");
        Assert.HasCount(2, error.Split('\n'), error);
        Assert.AreEqual("", File.ReadAllText(file));
    }

    /// <summary>The runtime refuses an empty path with a message about a parameter of its own. For Windows spaces alone are empty as well.</summary>
    [TestMethod]
    [DataRow("")]
    [DataRow("  ")]
    public void EmptyPathIsAUsageErrorThatNamesTheOption(string empty)
    {
        void Refused(string option, params string[] args) => AssertUsageError($"The option {option} expects a path.", args);
        foreach (var command in new[] { "verify", "check", "accept", "approve" })
        {
            Refused("--lock", command, "--lock", empty);
            Refused("--project", command, "--project", "a.csproj", "--project", empty);
            Refused("--catalog", command, "--catalog", empty);
            Refused("--compilation", command, "--compilation", empty);
            Refused("--proofs", command, "--lock", "l.json", "--proofs", empty);
            Refused("--out", command, "--lock", "l.json", "--proofs", "p", "--out", empty);
            Refused("--contracts", command, "--lock", "l.json", "--proofs", "p", "--out", "o", "--contracts", empty);
            Refused("--required", command, "--lock", "l.json", "--proofs", "p", "--out", "o", "--required", empty);
        }

        Refused("--contracts", "bind", "--contracts", empty);
        Refused("--out", "bind", "--contracts", "k.csproj", "--out", empty);
        Refused("--contracts", "emit-lean", "--contracts", empty);
        Refused("--project", "catalog", "--project", empty);
        Refused("--out", "catalog", "--project", "a.csproj", "--out", empty);
        Refused("--proofs", "init", "--lock", "l.json", "--proofs", empty);
        Refused("--library", "init", "--lock", "l.json", "--proofs", "p", "--name", "N", "--library", empty);
        Refused("--proofs", "doctor", "--lock", "l.json", "--proofs", empty);
        Refused("--archive", "setup", "--lock", "l.json", "--archive", empty);
        AssertUsageError("inspect expects the path of an assembly.", "inspect", empty);
    }

    /// <summary>The root has no directory above it.</summary>
    [TestMethod]
    public void CatalogRefusesTheRootAsAFile() => AssertUsageError($"--out expects a file: '{Path.GetPathRoot(Repo.Root)}'.", "catalog", "--project", "a.csproj", "--out", Path.GetPathRoot(Repo.Root)!);

    /// <summary>A null in the lock is one more way to have no readable lock, also where the lock needs a list or a text.</summary>
    [TestMethod]
    [DataRow("leanToolchain")]
    [DataRow("allowedAxioms")]
    [DataRow("verifierSdk")]
    public void NullInTheLockIsReported(string property)
    {
        using var directory = new TempDirectory();
        var toolLock = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(Repo.Root, "eng", "toolchain.lock.json")))!;
        Assert.IsTrue(toolLock.AsObject().ContainsKey(property));
        toolLock[property] = null;
        var path = Path.Combine(directory.Path, "lock.json");
        File.WriteAllText(path, toolLock.ToJsonString());

        var setup = ProcessState.Run("setup", "--lock", path);

        Assert.AreEqual(ExitCodes.TechnicalError, setup.Exit);
        StringAssert.StartsWith(setup.Out, $"Selvage: error SEL4009: The toolchain lock '{path}' is not readable: ");
    }

    /// <summary>The neighbour of the empty path: one that names nothing is read, and the command says what is not there.</summary>
    [TestMethod]
    public void PathThatNamesNothingKeepsItsDiagnostic()
    {
        using var directory = new TempDirectory();
        string At(string name) => Path.Combine(directory.Path, name);
        string[] places = ["--lock", Path.Combine(Repo.Root, "eng", "toolchain.lock.json"), "--proofs", At("proofs"), "--out", At("out")];

        var project = ProcessState.Run(["check", "--project", At("none.csproj"), .. places]);
        Assert.AreEqual(ExitCodes.TechnicalError, project.Exit);
        StringAssert.Contains(project.Out, $"The contract project '{At("none.csproj")}' was not found.");
        StringAssert.Contains(project.Out, $"SEL4010: The proof directory '{At("proofs")}' was not found.");

        var catalog = ProcessState.Run(["check", "--catalog", At("none.json"), .. places]);
        StringAssert.Contains(catalog.Out, $"SEL4019: The catalog '{At("none.json")}' was not found.");
        foreach (var run in new[] { project, catalog })
        {
            Assert.IsFalse((run.Out + run.Error).Contains(Codes.InvalidArguments, StringComparison.Ordinal), run.Out + run.Error);
        }
    }

    [TestMethod]
    public void OtherCommandsNameTheirMissingOption()
    {
        AssertUsageError("The option --project is missing.", "catalog");
        AssertUsageError("The option --lock is missing.", "init");
        AssertUsageError("The option --contracts is missing.", "bind");
        AssertUsageError("The option --contracts is missing.", "emit-lean");
        AssertUsageError("The option --lock is missing.", "doctor");
    }

    [TestMethod]
    public void EveryCommandRejectsAnOptionItDoesNotKnow()
    {
        AssertUsageError("Unknown option: --methd", "inspect", InvoiceDll, "--methd", Outstanding);
        AssertUsageError("Unknown option: --bogus", "bind", "--contracts", "k.csproj", "--bogus", "1");
        AssertUsageError("Unknown option: --bogus", "emit-lean", "--contracts", "k.csproj", "--rule", "I01", "--bogus", "1");
        AssertUsageError("Unknown option: --bogus", "catalog", "--project", "a.csproj", "--bogus", "1");
        AssertUsageError("Unknown option: --bogus", "init", "--lock", "l.json", "--proofs", "p", "--name", "N", "--bogus", "1");
        AssertUsageError("Unknown option: --bogus", "setup", "--lock", "l.json", "--bogus", "1");
        AssertUsageError("Unknown option: --archive", "setup", "--check", "--lock", "l.json", "--archive", "lean.zip");
        AssertUsageError("Unknown option: --bogus", "doctor", "--lock", "l.json", "--bogus", "1");
    }

    [TestMethod]
    public void ArgumentNobodyAskedForIsAUsageError()
    {
        AssertUsageError("Unexpected argument: 'stray'.", "check", "--lock", "l.json", "--proofs", "p", "--out", "o", "stray");
        AssertUsageError("Unexpected argument: 'second.dll'.", "inspect", InvoiceDll, "second.dll");
        AssertUsageError("Unexpected argument: 'stray'.", "doctor", "--lock", "l.json", "stray");
    }

    [TestMethod]
    [DataRow("json")]
    [DataRow("")]
    [DataRow("MSBuild")]
    public void UnknownFormatIsAUsageError(string format)
        => AssertUsageError($"--format expects text or msbuild: '{format}'.", "verify", "--lock", "l.json", "--proofs", "p", "--out", "o", "--format", format);

    [TestMethod]
    [DataRow("text")]
    [DataRow("msbuild")]
    public void KnownFormatIsRead(string format)
        => AssertUsageError("Unknown option: --bogus", "verify", "--lock", "l.json", "--proofs", "p", "--out", "o", "--format", format, "--bogus", "1");

    /// <summary>A missing file, a file without JSON and a directory in place of the file.</summary>
    [TestMethod]
    public void UnreadableLockIsADiagnosticInEveryCommand()
    {
        var directory = Directory.CreateTempSubdirectory("selvage-lock-").FullName;
        try
        {
            var broken = Path.Combine(directory, "broken.json");
            File.WriteAllText(broken, "{ broken");
            foreach (var path in new[] { Path.Combine(directory, "absent.json"), broken, directory })
            {
                var message = $"SEL4009: The toolchain lock '{path}' is not readable: ";
                var proofs = Path.Combine(directory, "proofs");

                var init = ProcessState.Run("init", "--lock", path, "--proofs", proofs, "--name", "N");
                Assert.AreEqual(ExitCodes.TechnicalError, init.Exit);
                StringAssert.StartsWith(init.Error, "Error: " + message);
                Assert.IsFalse(Directory.Exists(proofs), "Nothing is created without a lock.");

                var setup = ProcessState.Run("setup", "--lock", path);
                Assert.AreEqual(ExitCodes.TechnicalError, setup.Exit);
                StringAssert.StartsWith(setup.Out, "Selvage: error " + message);

                var check = ProcessState.Run("check", "--catalog", Path.Combine(directory, "none.json"), "--lock", path, "--proofs", proofs, "--out", Path.Combine(directory, "out"));
                Assert.AreEqual(ExitCodes.TechnicalError, check.Exit);
                StringAssert.Contains(check.Out, "Error: " + message);

                var doctor = ProcessState.Run("doctor", "--lock", path, "--lake", "lake-gibt-es-nicht");
                Assert.AreEqual(ExitCodes.TechnicalError, doctor.Exit);
                StringAssert.StartsWith(doctor.Out, "  MISSING  Toolchain lock is not readable: ");
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestMethod]
    [DataRow("package", DisplayName = "a file in place of the directory")]
    [DataRow("package/below", DisplayName = "a directory below a file")]
    public void InitReportsAPackageItCannotCreate(string proofs)
    {
        using var directory = new TempDirectory();
        File.WriteAllText(Path.Combine(directory.Path, "Selvage.lean"), "");
        File.WriteAllText(Path.Combine(directory.Path, "package"), "");
        var path = Path.GetFullPath(Path.Combine(directory.Path, proofs));

        var run = ProcessState.Run("init", "--lock", Path.Combine(Repo.Root, "eng", "toolchain.lock.json"), "--proofs", path, "--name", "N", "--library", directory.Path);

        Assert.AreEqual(ExitCodes.TechnicalError, run.Exit);
        StringAssert.StartsWith(run.Error, $"Error: SEL4010: The Lean package '{path}' cannot be created: ");
        Assert.AreEqual("", run.Out);
    }

    [TestMethod]
    public void InspectReportsADirectoryInPlaceOfAnAssembly()
    {
        var run = ProcessState.Run("inspect", AppContext.BaseDirectory);
        Assert.AreEqual(ExitCodes.TechnicalError, run.Exit);
        StringAssert.StartsWith(run.Error, "SEL4005: ");
        Assert.AreEqual("", run.Out);
    }

    [TestMethod]
    public void ArgumentsSeparatePositionalsOptionsFlagsAndPairs()
    {
        var arguments = Arguments.Parse(["a.dll", "--rule", "I01", "b", "--rule", "I02", "--assembly", "A=x.dll", "--assembly", "B=sub=dir.dll", "--no-probe"]);
        Assert.AreEqual("a.dll", arguments.Positional(0));
        Assert.AreEqual("b", arguments.Positional(1));
        Assert.IsNull(arguments.Positional(2));
        CollectionAssert.AreEqual(new[] { "I01", "I02" }, arguments.Many("rule").ToArray());
        Assert.IsEmpty(arguments.Many("profile"));
        Assert.IsNull(arguments.Single("profile"));
        Assert.IsFalse(arguments.Flag("verbose"));
        var pairs = arguments.Pairs("assembly");
        Assert.AreEqual(Path.GetFullPath("x.dll"), pairs["A"]);
        Assert.AreEqual(Path.GetFullPath("sub=dir.dll"), pairs["B"]);
        Assert.AreEqual("The option --lock is missing.", Assert.ThrowsExactly<UsageException>(() => arguments.Required("lock")).Message);
        Assert.AreEqual("Unknown option: --no-probe", Assert.ThrowsExactly<UsageException>(arguments.RejectUnused).Message);
        Assert.IsTrue(arguments.Flag("no-probe"));
        arguments.RejectUnused();
    }

    [TestMethod]
    public void WithoutTheOptionTheLockBesideTheToolApplies()
    {
        var directory = Directory.CreateTempSubdirectory("selvage-lock").FullName;
        try
        {
            var missing = Assert.ThrowsExactly<UsageException>(() => ToolchainLockFile.Choose(Arguments.Parse([]), directory));
            StringAssert.Contains(missing.Message, "--lock");

            var bundled = Path.Combine(directory, "toolchain.lock.json");
            File.WriteAllText(bundled, "{}");

            Assert.AreEqual(bundled, ToolchainLockFile.Choose(Arguments.Parse([]), directory));
            // A named lock is never replaced, also when it does not exist: the reader reports it.
            Assert.AreEqual("none.json", ToolchainLockFile.Choose(Arguments.Parse(["--lock", "none.json"]), directory));
            Assert.ThrowsExactly<UsageException>(() => ToolchainLockFile.Choose(Arguments.Parse(["--lock", "a.json", "--lock", "b.json"]), directory));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}

/// <summary>
/// <c>selvage doctor</c> against a missing and against a prepared tool. The prepared tool only
/// prints a version report (<see cref="FakeTool"/>); what is checked here is solely how doctor
/// compares that report with the toolchain lock.
/// </summary>
[TestClass]
public sealed class DoctorTests
{
    private static string _directory = "";

    /// <summary>With an SDK that is refused Lean is not asked, so the lock names the one that is selected here (<see cref="DoctorPinTests"/> has the others).</summary>
    [ClassInitialize]
    public static void WriteLock(TestContext context)
    {
        _directory = Directory.CreateTempSubdirectory("selvage-doctor-lock").FullName;
        LockPath = Repo.LockWithTheSdkOf(Environment.CurrentDirectory, _directory);
        Lock = EvidenceJson.Read<ToolchainLock>(File.ReadAllText(LockPath));
    }

    [ClassCleanup]
    public static void RemoveLock() => Directory.Delete(_directory, recursive: true);

    private static string LockPath { get; set; } = "";

    private static ToolchainLock Lock { get; set; } = null!;

    private static string[] Lines(string output) => output.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);

    private static string VersionText(string? toolchain = null)
        => $"Lean (version {(toolchain ?? Lock.LeanToolchain).Split(":v")[1]}, x86_64-unknown-linux-gnu, commit 0123456789ab, Release)\n";

    [TestMethod]
    public void MissingLockAndMissingLeanAreBothReported()
    {
        var run = ProcessState.Run("doctor", "--lock", Path.Combine(Path.GetTempPath(), "selvage-fehlt-" + Guid.NewGuid().ToString("N") + ".json"),
            "--lake", "lake-gibt-es-nicht-" + Guid.NewGuid().ToString("N"));
        Assert.AreEqual(ExitCodes.TechnicalError, run.Exit);
        var lines = Lines(run.Out);
        StringAssert.StartsWith(lines[0], "  MISSING  Toolchain lock is not readable: ");
        StringAssert.StartsWith(lines[1], "  MISSING  Lean was not found: ");
        Assert.AreEqual("Environment incomplete; verification runs would end with SEL4009, SEL4010, SEL4011 or SEL4029.", lines[^1]);
        Assert.HasCount(3, lines, "Without a lock there is nothing to compare.");
    }

    [TestMethod]
    public void UnreadableLockIsReportedAndLeanStillChecked()
    {
        using var tool = new FakeTool().Prints(VersionText());
        var broken = Path.GetTempFileName();
        try
        {
            File.WriteAllText(broken, "{ \"schema\": ");
            using var state = new ProcessState();
            Environment.SetEnvironmentVariable(FakeToolExit, "0");
            var exit = Program.Main(["doctor", "--lock", broken, "--lake", tool.Executable]).GetAwaiter().GetResult();
            Assert.AreEqual(ExitCodes.TechnicalError, exit);
            var lines = Lines(state.Out);
            StringAssert.StartsWith(lines[0], "  MISSING  Toolchain lock is not readable: ");
            Assert.AreEqual($"  ok       Lean toolchain {Lock.LeanToolchain} found", lines[1]);
            Assert.HasCount(3, lines);
        }
        finally
        {
            File.Delete(broken);
            Environment.SetEnvironmentVariable(FakeToolExit, null);
        }
    }

    private const string FakeToolExit = "SELVAGE_FAKE_EXIT";

    private static (int Exit, string[] Lines) Doctor(FakeTool tool, bool throughEnvironment, params string[] more)
    {
        using var state = new ProcessState();
        try
        {
            Environment.SetEnvironmentVariable(FakeToolExit, "0");
            string[] args = ["doctor", "--lock", LockPath, .. more];
            if (throughEnvironment)
            {
                Environment.SetEnvironmentVariable("SELVAGE_LAKE", tool.Executable);
            }
            else
            {
                args = [.. args, "--lake", tool.Executable];
            }

            var exit = Program.Main(args).GetAwaiter().GetResult();
            return (exit, Lines(state.Out));
        }
        finally
        {
            Environment.SetEnvironmentVariable(FakeToolExit, null);
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void LeanAtThePinnedStateIsAccepted(bool throughEnvironment)
    {
        using var tool = new FakeTool().Prints(VersionText());
        var (exit, lines) = Doctor(tool, throughEnvironment);
        Assert.AreEqual($"  ok       Toolchain lock read: {Lock.LeanToolchain}, .NET SDK {Lock.VerifierSdk.Version}", lines[0]);
        Assert.AreEqual($"  ok       Lean toolchain {Lock.LeanToolchain} (pinned {Lock.LeanToolchain})", lines[1]);
        StringAssert.Contains(lines[2], $".NET SDK {Lock.VerifierSdk.Version} for the verifier, rollForward {Lock.VerifierSdk.RollForward} (selected here: ");
        Assert.HasCount(4, lines);
        StringAssert.StartsWith(lines[2], "  ok       ");
        Assert.AreEqual(0, exit);
        Assert.AreEqual("Environment complete.", lines[3]);
        Assert.AreEqual("--version", tool.Arguments);
    }

    [TestMethod]
    public void LeanAtAnotherStateIsRejected()
    {
        using var tool = new FakeTool().Prints(VersionText("leanprover/lean4:v4.36.0"));
        var (exit, lines) = Doctor(tool, throughEnvironment: false);
        Assert.AreEqual(ExitCodes.TechnicalError, exit);
        Assert.AreEqual($"  MISSING  Lean toolchain leanprover/lean4:v4.36.0 (pinned {Lock.LeanToolchain})", lines[1]);
        Assert.AreEqual("Environment incomplete; verification runs would end with SEL4009, SEL4010, SEL4011 or SEL4029.", lines[^1]);
    }

    [TestMethod]
    public void LeanWithUnreadableVersionIsNotAccepted()
    {
        using var tool = new FakeTool().Prints("Lean\n");
        var (exit, lines) = Doctor(tool, throughEnvironment: false);
        Assert.AreEqual(ExitCodes.TechnicalError, exit);
        Assert.AreEqual("  MISSING  The output of lean --version has an unknown format.", lines[1]);
    }

    [TestMethod]
    public void ProofDirectoryIsCheckedForPackageLibraryAndPolicy()
    {
        using var tool = new FakeTool().Prints(VersionText());
        var proofs = Directory.CreateTempSubdirectory("selvage-doctor").FullName;
        try
        {
            File.WriteAllText(Path.Combine(proofs, "Open.lean"), "theorem a : True := by\n  sorry\n");
            var (exit, lines) = Doctor(tool, throughEnvironment: false, "--proofs", proofs);
            Assert.AreEqual(ExitCodes.TechnicalError, exit);
            CollectionAssert.Contains(lines, "  MISSING  proofs/lakefile.toml present");
            CollectionAssert.Contains(lines, "  MISSING  Selvage library present; not compared, because this tool brings none");
            CollectionAssert.Contains(lines, "  MISSING  Open.lean:2: 'sorry' is not allowed in proof modules.");
            Assert.AreEqual(Path.GetFileName(proofs), Path.GetFileName(tool.WorkingDirectory), "The version is asked for where the proofs are checked.");

            File.WriteAllText(Path.Combine(proofs, "Open.lean"), "theorem a : True := trivial\n");
            File.WriteAllText(Path.Combine(proofs, "lakefile.toml"), "");
            Directory.CreateDirectory(Path.Combine(proofs, "Selvage"));
            File.WriteAllText(Path.Combine(proofs, "Selvage.lean"), "");
            CollectionAssert.Contains(Doctor(tool, throughEnvironment: false, "--proofs", proofs).Lines,
                "  MISSING  Selvage library present; not compared, because this tool brings none", "A library from before the program model, as in version 1.0.0, is outdated.");
            File.WriteAllText(Path.Combine(proofs, "Selvage", "Program.lean"), "");
            var complete = Doctor(tool, throughEnvironment: false, "--proofs", proofs).Lines;
            CollectionAssert.Contains(complete, "  ok       proofs/lakefile.toml present");
            CollectionAssert.Contains(complete, "  ok       Selvage library present; not compared, because this tool brings none");
            CollectionAssert.Contains(complete, "  ok       Source rules of the proof modules observed");

            using var held = new FileStream(Path.Combine(proofs, "Selvage", "Program.lean"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            var (unreadable, said) = Doctor(tool, throughEnvironment: false, "--proofs", proofs);
            Assert.AreEqual(ExitCodes.TechnicalError, unreadable);
            Assert.Contains(l => l.StartsWith($"  MISSING  A file in the proof directory '{proofs}' cannot be read: ", StringComparison.Ordinal) && l.Contains("Program.lean", StringComparison.Ordinal), said, string.Join('\n', said));
            Assert.DoesNotContain(l => l.Contains("Source rules", StringComparison.Ordinal), said, "Nothing is said about what was not read.");
        }
        finally
        {
            Directory.Delete(proofs, recursive: true);
        }
    }

    /// <summary>.NET drops the link together with the <c>..</c> after it, the system goes to the parent of its target. Files and Lean are asked about one directory.</summary>
    [TestMethod]
    [OSCondition(ConditionMode.Exclude, OperatingSystems.Windows)]
    public void LeanIsAskedInTheDirectoryThatIsChecked()
    {
        using var tool = new FakeTool().Prints(VersionText());
        using var directory = new TempDirectory();
        Directory.CreateDirectory(Path.Combine(directory.Path, "proofs"));
        File.WriteAllText(Path.Combine(directory.Path, "proofs", "lakefile.toml"), "");
        Directory.CreateDirectory(Path.Combine(directory.Path, "store", "deep"));
        Directory.CreateDirectory(Path.Combine(directory.Path, "store", "proofs", "other"));
        Directory.CreateSymbolicLink(Path.Combine(directory.Path, "link"), Path.Combine("store", "deep"));

        var (_, lines) = Doctor(tool, throughEnvironment: false, "--proofs", directory.Path + "/link/../proofs");

        CollectionAssert.Contains(lines, "  ok       proofs/lakefile.toml present");
        Assert.AreEqual($"  ok       Lean toolchain {Lock.LeanToolchain} (pinned {Lock.LeanToolchain})", lines[1]);
        Assert.IsTrue(File.Exists(Path.Combine(tool.WorkingDirectory, "lakefile.toml")), tool.WorkingDirectory);
    }

    [TestMethod]
    [DataRow("gone", DisplayName = "missing")]
    [DataRow("file", DisplayName = "a file")]
    public void MissingProofDirectoryIsNamedInsteadOfItsContent(string name)
    {
        using var tool = new FakeTool().Prints(VersionText());
        using var directory = new TempDirectory();
        File.WriteAllText(Path.Combine(directory.Path, "file"), "");

        var (exit, lines) = Doctor(tool, throughEnvironment: false, "--proofs", Path.Combine(directory.Path, name));

        Assert.AreEqual(ExitCodes.TechnicalError, exit);
        Assert.HasCount(5, lines, string.Join('\n', lines));
        Assert.AreEqual($"  ok       Lean toolchain {Lock.LeanToolchain} (pinned {Lock.LeanToolchain})", lines[1]);
        Assert.AreEqual("  MISSING  proof directory present (otherwise: 'selvage init')", lines[3]);
        Assert.AreEqual("Environment incomplete; verification runs would end with SEL4009, SEL4010, SEL4011 or SEL4029.", lines[4]);
    }

    [TestMethod]
    public void LibraryOfAnotherVersionIsRecognizedByItsContent()
    {
        var root = Directory.CreateTempSubdirectory("selvage-library").FullName;
        try
        {
            var library = Path.Combine(root, "lean");
            var proofs = Path.Combine(root, "proofs");
            foreach (var directory in new[] { library, proofs })
            {
                Directory.CreateDirectory(Path.Combine(directory, "Selvage"));
                File.WriteAllText(Path.Combine(directory, "Selvage.lean"), "import Selvage.Expr\n");
                File.WriteAllText(Path.Combine(directory, "Selvage", "Expr.lean"), "def a := 1\n");
            }

            Assert.IsTrue(ProofWorkspace.HasLibrary(proofs, library));
            File.WriteAllText(Path.Combine(proofs, "Selvage", "Expr.lean"), "def a := 1\r\n");
            File.WriteAllText(Path.Combine(proofs, "Selvage", "Own.lean"), "");
            Assert.IsTrue(ProofWorkspace.HasLibrary(proofs, library), "Line endings and further files make no other library.");
            File.WriteAllText(Path.Combine(proofs, "Selvage", "Expr.lean"), "def a := 2\n");
            Assert.IsFalse(ProofWorkspace.HasLibrary(proofs, library), "All files are there, one has another content.");
            File.Delete(Path.Combine(proofs, "Selvage", "Expr.lean"));
            Assert.IsFalse(ProofWorkspace.HasLibrary(proofs, library));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public void UnknownOptionIsRejected()
    {
        using var tool = new FakeTool().Prints(VersionText());
        using var state = new ProcessState();
        try
        {
            Environment.SetEnvironmentVariable(FakeToolExit, "0");
            var exit = Program.Main(["doctor", "--lock", LockPath, "--lake", tool.Executable, "--bogus", "1"]).GetAwaiter().GetResult();
            Assert.AreEqual(ExitCodes.TechnicalError, exit);
            Assert.AreEqual($"Error: {Codes.InvalidArguments}: Unknown option: --bogus\n", state.Error.ReplaceLineEndings("\n"));
        }
        finally
        {
            Environment.SetEnvironmentVariable(FakeToolExit, null);
        }
    }
}

/// <summary>How the tools of the verifier are found and put in front of the process search path.</summary>
[TestClass]
public sealed class ToolchainPrepareTests
{
    private static readonly string DotnetFile = OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet";

    private static string[] SearchPath() => (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Runs <paramref name="test"/> with an empty Selvage home and a cleaned environment.</summary>
    private static void WithHome(Action<string> test)
    {
        var home = Directory.CreateTempSubdirectory("selvage-home").FullName;
        using var state = new ProcessState();
        try
        {
            Environment.SetEnvironmentVariable("SELVAGE_HOME", home);
            Environment.SetEnvironmentVariable("DOTNET_HOST_PATH", Path.Combine(home, "host", "testhost"));
            Environment.SetEnvironmentVariable("DOTNET_ROOT", null);
            Environment.SetEnvironmentVariable("LEAN_NUM_THREADS", null);
            test(home);
        }
        finally
        {
            Directory.Delete(home, recursive: true);
        }
    }

    [TestMethod]
    public void HomeFollowsTheEnvironmentVariable()
    {
        using var state = new ProcessState();
        var standard = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".selvage");
        Environment.SetEnvironmentVariable("SELVAGE_HOME", Path.Combine("x", "selvage"));
        Assert.AreEqual(Path.Combine("x", "selvage"), Toolchain.Home);
        Environment.SetEnvironmentVariable("SELVAGE_HOME", "");
        Assert.AreEqual(standard, Toolchain.Home);
        Environment.SetEnvironmentVariable("SELVAGE_HOME", null);
        Assert.AreEqual(standard, Toolchain.Home);
    }

    [TestMethod]
    public void SdkOfTheRunningHostComesFirstAndBecomesDotnetRoot()
        => WithHome(home =>
        {
            var sdk = Directory.CreateDirectory(Path.Combine(home, "sdk")).FullName;
            File.WriteAllText(Path.Combine(sdk, DotnetFile), "");
            Environment.SetEnvironmentVariable("DOTNET_HOST_PATH", Path.Combine(sdk, DotnetFile));
            Environment.SetEnvironmentVariable("PATH", Path.Combine(home, "other"));
            Toolchain.Prepare();
            Assert.AreEqual(sdk, SearchPath()[0]);
            Assert.AreEqual(Path.Combine(home, "other"), SearchPath()[^1], "The previous search path is kept.");
            Assert.AreEqual(sdk, Environment.GetEnvironmentVariable("DOTNET_ROOT"));
        });

    [TestMethod]
    public void HostDirectoryWithoutSdkDoesNotBecomeDotnetRoot()
        => WithHome(home =>
        {
            Environment.SetEnvironmentVariable("DOTNET_HOST_PATH", Path.Combine(home, "leer", DotnetFile));
            Toolchain.Prepare();
            Assert.AreEqual(Path.Combine(home, "leer"), SearchPath()[0]);
            Assert.IsNull(Environment.GetEnvironmentVariable("DOTNET_ROOT"));
        });

    [TestMethod]
    public void SdkOfTheSelvageHomeIsUsedWhenTheHostIsNotDotnet()
        => WithHome(home =>
        {
            var sdk = Directory.CreateDirectory(Path.Combine(home, "dotnet")).FullName;
            File.WriteAllText(Path.Combine(sdk, DotnetFile), "");
            Toolchain.Prepare();
            Assert.AreEqual(sdk, SearchPath()[0]);
            Assert.AreEqual(sdk, Environment.GetEnvironmentVariable("DOTNET_ROOT"));
        });

    [TestMethod]
    public void WithoutAnySdkNothingOfTheHomeIsPutOnTheSearchPath()
        => WithHome(home =>
        {
            Environment.SetEnvironmentVariable("PATH", null);
            Toolchain.Prepare();
            Assert.DoesNotContain(p => p.StartsWith(home, StringComparison.Ordinal), SearchPath());
            Assert.IsNull(Environment.GetEnvironmentVariable("DOTNET_ROOT"));
        });

    [TestMethod]
    public void InstalledLeanIsAddedUnlessLakeIsOnTheSearchPath()
        => WithHome(home =>
        {
            var elan = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".elan", "bin");
            Environment.SetEnvironmentVariable("PATH", Path.Combine(home, "other"));
            Toolchain.Prepare();
            Assert.AreEqual(Directory.Exists(elan), SearchPath().Contains(elan), "An installed Lean is found without a maintained search path.");

            using var onPath = new FakeTool();
            Environment.SetEnvironmentVariable("PATH", onPath.Home);
            Toolchain.Prepare();
            CollectionAssert.DoesNotContain(SearchPath(), elan, "A Lake on the search path is not shadowed.");
            CollectionAssert.Contains(SearchPath(), onPath.Home);
        });

    [TestMethod]
    public void WorkerLimitIsDerivedUnlessSet()
        => WithHome(_ =>
        {
            Toolchain.Prepare();
            var derived = int.Parse(Environment.GetEnvironmentVariable("LEAN_NUM_THREADS")!, System.Globalization.CultureInfo.InvariantCulture);
            Assert.AreEqual(Toolchain.LeanWorkers(Environment.ProcessorCount, GC.GetGCMemoryInfo().TotalAvailableMemoryBytes), derived);
            Assert.IsTrue(derived >= 1 && derived <= Environment.ProcessorCount);

            Environment.SetEnvironmentVariable("LEAN_NUM_THREADS", "3");
            Toolchain.Prepare();
            Assert.AreEqual("3", Environment.GetEnvironmentVariable("LEAN_NUM_THREADS"));

            Environment.SetEnvironmentVariable("LEAN_NUM_THREADS", "");
            Toolchain.Prepare();
            Assert.AreEqual(derived.ToString(System.Globalization.CultureInfo.InvariantCulture), Environment.GetEnvironmentVariable("LEAN_NUM_THREADS"));
        });

    [TestMethod]
    [DataRow("1", 1)]
    [DataRow("0", 1, DisplayName = "at least one")]
    [DataRow("100000", null, DisplayName = "at most one per core")]
    public void RulesCheckedAtOnceFollowTheWorkerLimit(string set, int? expected)
        => WithHome(_ =>
        {
            Environment.SetEnvironmentVariable("LEAN_NUM_THREADS", set);
            Assert.AreEqual(expected ?? Environment.ProcessorCount, Toolchain.Workers());
        });

    [TestMethod]
    public void UnreadableWorkerLimitIsDerived()
        => WithHome(_ =>
        {
            Environment.SetEnvironmentVariable("LEAN_NUM_THREADS", "many");
            Assert.AreEqual(Toolchain.LeanWorkers(Environment.ProcessorCount, GC.GetGCMemoryInfo().TotalAvailableMemoryBytes), Toolchain.Workers());
        });

    [TestMethod]
    [DataRow(null, DisplayName = "missing")]
    [DataRow("", DisplayName = "empty")]
    public void HostFromTheProcessIsUsedWithoutHostVariable(string? value)
        => WithHome(home =>
        {
            Environment.SetEnvironmentVariable("DOTNET_HOST_PATH", value);
            Environment.SetEnvironmentVariable("PATH", Path.Combine(home, "other"));
            Toolchain.Prepare();
            var process = Environment.ProcessPath!;
            var hostIsDotnet = Path.GetFileNameWithoutExtension(process).Equals("dotnet", StringComparison.OrdinalIgnoreCase);
            Assert.AreEqual(hostIsDotnet, SearchPath().Contains(Path.GetDirectoryName(process)!), "Only a dotnet host determines the SDK.");
        });
}

/// <summary>Edge cases of the source rules for proof modules.</summary>
[TestClass]
public sealed class ProofPolicyDetailTests
{
    [TestMethod]
    [DataRow("lakefile.toml", true)]
    [DataRow("lean-toolchain", true)]
    [DataRow("lake-manifest.json", true)]
    [DataRow("Selvage/Tactics.lean", true)]
    [DataRow("README.md", false)]
    [DataRow("sub/lakefile.toml", false)]
    [DataRow(".lake/build/lib/X.lean", false)]
    [DataRow("SelvageGenerated/I01.lean", false)]
    public void ProofSourcesAreLeanFilesAndThePackageFiles(string path, bool expected)
        => Assert.AreEqual(expected, ProofPolicy.IsProofSource(path));

    [TestMethod]
    public void ReviewedLibraryIsTheSelvageTreeOnly()
    {
        Assert.IsTrue(ProofPolicy.IsReviewedLibrary("Selvage.lean"));
        Assert.IsTrue(ProofPolicy.IsReviewedLibrary("Selvage/Tactics.lean"));
        Assert.IsFalse(ProofPolicy.IsReviewedLibrary("SelvageGenerated/I01.lean"));
        Assert.IsFalse(ProofPolicy.IsReviewedLibrary("App/Selvage/Tactics.lean"));
    }

    [TestMethod]
    public void CommentsAndStringsBecomeBlanks()
    {
        static string Blank(int count) => new(' ', count);
        Assert.AreEqual("def s := " + Blank(10) + "\ntheorem t", ProofPolicy.StripCommentsAndStrings("def s := \"a\\\"sorry\"\ntheorem t"));
        Assert.AreEqual("x " + Blank(8), ProofPolicy.StripCommentsAndStrings("x -- sorry"));
        Assert.AreEqual("x " + Blank(8) + "\ny", ProofPolicy.StripCommentsAndStrings("x -- sorry\ny"));
        Assert.AreEqual("a " + Blank(8) + "\n" + Blank(8) + "b", ProofPolicy.StripCommentsAndStrings("a /- x /- \n y -/ -/b"));
        Assert.AreEqual("a  \n  ", ProofPolicy.StripCommentsAndStrings("a \"\n \""));
    }

    [TestMethod]
    public void UnterminatedStringsAndCommentsHideTheRest()
    {
        Assert.AreEqual("s", ProofPolicy.StripCommentsAndStrings("s \"axiom x\\").Trim());
        Assert.AreEqual("s", ProofPolicy.StripCommentsAndStrings("s \"axiom").Trim());
        Assert.AreEqual("s", ProofPolicy.StripCommentsAndStrings("s /- axiom").Trim());
        Assert.IsEmpty(ProofPolicy.CheckSource("App/X.lean", "def s := \"axiom a : False"));
        Assert.IsEmpty(ProofPolicy.CheckSource("App/X.lean", "def s := \"x\\"));
        Assert.HasCount(1, ProofPolicy.CheckSource("App/X.lean", "def s := \"x\"\naxiom a : False"));
    }

    [TestMethod]
    public void ViolationNamesFileLineAndConstruct()
    {
        var violations = ProofPolicy.CheckSource("App/X.lean", "import A\n\ntheorem t : False := by\n  sorry\naxiom cheat : False\n");
        CollectionAssert.AreEqual(new[]
        {
            new PolicyViolation("App/X.lean", 4, "'sorry' is not allowed in proof modules."),
            new PolicyViolation("App/X.lean", 5, "The declaration 'axiom' is not allowed in proof modules."),
        }, violations.ToArray());
    }

    /// <summary>The position is the one of the word, however Lean lets the command be written. Each of these was accepted by Lean 4.37.1.</summary>
    [TestMethod]
    [DataRow("theorem w : True := trivial axiom x : False", 1, "The declaration 'axiom' is not allowed in proof modules.", DisplayName = "second command of a line")]
    [DataRow("\n@[simp,\n implemented_by g] def f := 1", 3, "'implemented_by' is not allowed in proof modules.", DisplayName = "attribute on its own line")]
    [DataRow("\nset_option\n  debug.skipKernelTC true in", 2, "'set_option debug' is not allowed in proof modules.", DisplayName = "option on its own line")]
    [DataRow("set_option /- why -/ debug.byAsSorry true in", 1, "'set_option debug' is not allowed in proof modules.", DisplayName = "comment before the option")]
    [DataRow("set_option \u00abdebug\u00bb.skipKernelTC true in", 1, "'set_option \u00abdebug' is not allowed in proof modules.", DisplayName = "quoted option")]
    [DataRow("set_option\u00abdebug\u00bb.skipKernelTC true in", 1, "'set_option\u00abdebug' is not allowed in proof modules.", DisplayName = "quoted option without a blank before it")]
    [DataRow("def x := 1set_option debug.skipKernelTC true in", 1, "'set_option debug' is not allowed in proof modules.", DisplayName = "option right after a number")]
    [DataRow("def x := 1.5e3axiom x : False", 1, "The declaration 'axiom' is not allowed in proof modules.", DisplayName = "declaration right after a number with an exponent")]
    [DataRow("def x := 0b1unsafe def y := 1", 1, "The declaration 'unsafe' is not allowed in proof modules.", DisplayName = "declaration right after a binary number")]
    [DataRow("def \u00ab\"\u00bb := 1\naxiom x : False\ndef \u00ab\"\"\u00bb := 1", 2, "The declaration 'axiom' is not allowed in proof modules.", DisplayName = "quotation mark in a quoted name")]
    [DataRow("def \u00ab/-\u00bb := 1\naxiom x : False", 2, "The declaration 'axiom' is not allowed in proof modules.", DisplayName = "comment mark in a quoted name")]
    [DataRow("/--/ \" -/ axiom x : False /- \" -/", 1, "The declaration 'axiom' is not allowed in proof modules.", DisplayName = "comment that begins like a complete one")]
    [DataRow("/- /--/ -/ axiom x : False", 1, "The declaration 'axiom' is not allowed in proof modules.", DisplayName = "complete comment inside a comment")]
    [DataRow("def q : Char := '\"'\naxiom x : False", 2, "The declaration 'axiom' is not allowed in proof modules.", DisplayName = "quotation mark as a character")]
    [DataRow("def q : Char := '\\\"'\naxiom x : False", 2, "The declaration 'axiom' is not allowed in proof modules.", DisplayName = "escaped quotation mark as a character")]
    [DataRow("def s := r\"\\\"\naxiom x : False", 2, "The declaration 'axiom' is not allowed in proof modules.", DisplayName = "raw string that ends with a backslash")]
    [DataRow("def s := r#\"a\n\"b\"#\naxiom x : False", 3, "The declaration 'axiom' is not allowed in proof modules.", DisplayName = "raw string over two lines")]
    [DataRow("def p (h' h'' h₁' h_' h!' h?' : Char) := h'='\"' ∧ h''='\"' ∧ h₁'='\"' ∧ h_'='\"' ∧ h!'='\"' ∧ h?'='\"'\naxiom x : False", 2, "The declaration 'axiom' is not allowed in proof modules.", DisplayName = "names that end with a prime")]
    [DataRow("def bar := s!\"\\\"\"\naxiom x : False", 2, "The declaration 'axiom' is not allowed in proof modules.", DisplayName = "string with a prefix that is not r")]
    // issue 483: Lean 4.37.1 accepts each of them and declares the axiom.
    [DataRow("def b : Bool := !'\"'.isAlpha\naxiom x : False", 2, "The declaration 'axiom' is not allowed in proof modules.", DisplayName = "character after an exclamation mark")]
    [DataRow("def x : List Char := ['😀','\"']\naxiom x : False", 2, "The declaration 'axiom' is not allowed in proof modules.", DisplayName = "character of two UTF-16 units")]
    [DataRow("macro ident v:str : term => return v\ndef y := Foo.r\"\\\" \"\naxiom x : False", 3, "The declaration 'axiom' is not allowed in proof modules.", DisplayName = "string after a name that ends with r")]
    [DataRow("notation:65r\"\\\" => Nat\naxiom x : False", 2, "The declaration 'axiom' is not allowed in proof modules.", DisplayName = "raw string right after a number")]
    [DataRow("macro num v:char : term => return v\ndef y := 1'\"'\naxiom x : False", 3, "The declaration 'axiom' is not allowed in proof modules.", DisplayName = "character right after a number")]
    [DataRow("macro scientific v:str : term => return v\ndef y := 1.5e3r\"\\\"\naxiom x : False", 3, "The declaration 'axiom' is not allowed in proof modules.", DisplayName = "raw string right after a number with an exponent")]
    [DataRow("macro scientific v:char : term => return v\ndef y := 1.e5'\"'\naxiom x : False", 3, "The declaration 'axiom' is not allowed in proof modules.", DisplayName = "character right after a number with a bare dot and an exponent")]
    [DataRow("macro num v:str : term => return v\ndef y := 0x1Fr\"\\\"\naxiom x : False", 3, "The declaration 'axiom' is not allowed in proof modules.", DisplayName = "raw string right after a hexadecimal number")]
    [DataRow("macro name v:str : term => return v\ndef y := `r\"\\\" \"\naxiom x : False", 3, "The declaration 'axiom' is not allowed in proof modules.", DisplayName = "string after a quoted name that ends with r")]
    [DataRow("def p : Prop := ∀ v : {y : Int //-y = 1}, v.1 = v.1\naxiom x : False", 2, "The declaration 'axiom' is not allowed in proof modules.", DisplayName = "minus right after the sign of a subtype")]
    [DataRow("def p : Prop := True \\/-- why\n True\naxiom x : False", 3, "The declaration 'axiom' is not allowed in proof modules.", DisplayName = "comment right after an or")]
    [DataRow("def y := '\\x22'\naxiom x : False", 2, "The declaration 'axiom' is not allowed in proof modules.", DisplayName = "quotation mark by its number")]
    [DataRow("def y := '\\u0022'\naxiom x : False", 2, "The declaration 'axiom' is not allowed in proof modules.", DisplayName = "quotation mark by its number with four digits")]
    [DataRow("macro ident v:str : term => return v\ndef y := Foo.«a b».r\"\\\" \"\naxiom x : False", 3, "The declaration 'axiom' is not allowed in proof modules.", DisplayName = "string after a name with a quoted part")]
    [DataRow("def «a\"b» := 1\ndef y := «a\"b»\naxiom x : False", 3, "The declaration 'axiom' is not allowed in proof modules.", DisplayName = "name with a quoted part twice")]
    [DataRow("instance : Neg (Option Int) := ⟨id⟩\ndef q : Option Int := do { let y <--some 1; return y } axiom x : False", 2, "The declaration 'axiom' is not allowed in proof modules.", DisplayName = "minus right after an arrow")]
    public void ConstructIsFoundInTheLibraryHoweverItIsWritten(string source, int line, string message)
        => CollectionAssert.AreEqual(new[] { new PolicyViolation("Selvage/X.lean", line, message) }, ProofPolicy.CheckSource("Selvage/X.lean", source).ToArray());

    /// <summary>The neighbours: names and options that only look alike, and text that is no code.</summary>
    [TestMethod]
    [DataRow("set_option maxHeartbeats 400000 in\nmacro \"x\" : tactic => `(tactic| omega)")]
    [DataRow("set_option pp.debug true")]
    [DataRow("#print axioms t")]
    [DataRow("def s := bar\"axiom\" ++ r")]
    [DataRow("def s := r\"sorry\" ++ r##\"a\"# sorry\"##")]
    [DataRow("def s := r\"sorry")]
    [DataRow("def r := r#x")]
    [DataRow("def r := r#")]
    [DataRow("def c := 'a' '")]
    [DataRow("def x1axiom := 1 -- \u00ab\naxiomatic")]
    [DataRow("def s := \"\u00ab\" ++ \"sorry \u00bb\"")]
    [DataRow("/--/ axiom -/ def x := 1")]
    [DataRow("def \u00abx := \"axiom\"")]
    // issue 483
    [DataRow("macro ident v:str : term => return v\ndef y := Foo.r\"axiom\"")]
    [DataRow("macro ident v:str : term => return v\ndef y := h'\"axiom\"")]
    [DataRow("macro num v:str : term => return v\ndef y := 1r\"axiom\"")]
    [DataRow("def y := Foo.«a")]
    [DataRow("def y := 1..2 -- axiom")]
    [DataRow("def y := '\\u00")]
    [DataRow("def y := 1e-5 -- axiom")]
    [DataRow("def y := 0xF_F /- axiom -/")]
    [DataRow("def y := '")]
    public void HarmlessNeighbourInTheLibraryIsNoViolation(string source)
        => Assert.IsEmpty(ProofPolicy.CheckSource("Selvage/X.lean", source));

    /// <summary>It does not matter whether a proof imports a file. Only what no proof can rest on, build output and proofs of earlier versions, is left out.</summary>
    [TestMethod]
    public void EveryLeanFileOfTheDirectoryIsChecked()
    {
        using var directory = new TempDirectory();
        foreach (var file in new[] { "Selvage.lean", "Selvage/Deep/A.lean", "App/B.lean", ".lake/packages/x/C.lean", "SelvageGenerated/D.lean", "Selvage/notes.txt" })
        {
            var path = Path.Combine(directory.Path, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "axiom a : False\n");
        }

        CollectionAssert.AreEqual(new[] { "App/B.lean", "Selvage.lean", "Selvage/Deep/A.lean" }, ProofPolicy.Check(directory.Path).Select(v => v.File).ToArray());
    }

    [TestMethod]
    public void ViolationsOfAFileAreInTheOrderOfItsLines()
    {
        var violations = ProofPolicy.CheckSource("App/X.lean", "macro \"x\" : term => `(True)\n\ninstance : OfNat Nat 0 := by sorry\nsyntax \"y\" : tactic\n");
        CollectionAssert.AreEqual(new[]
        {
            new PolicyViolation("App/X.lean", 1, "The declaration 'macro' is not allowed in proof modules."),
            new PolicyViolation("App/X.lean", 3, "'sorry' is not allowed in proof modules."),
            new PolicyViolation("App/X.lean", 3, "Instances for literals or coercions are not allowed in proof modules."),
            new PolicyViolation("App/X.lean", 4, "The declaration 'syntax' is not allowed in proof modules."),
        }, violations.ToArray());
    }
}

/// <summary>
/// <c>selvage doctor</c> against locks written for the test: the SDK
/// that is installed on this machine. The tool is again only a prepared version report.
/// </summary>
[TestClass]
public sealed class DoctorPinTests
{
    private const string FakeToolExit = "SELVAGE_FAKE_EXIT";
    private static readonly ToolchainLock Pinned = EvidenceJson.Read<ToolchainLock>(File.ReadAllText(Path.Combine(Repo.Root, "eng", "toolchain.lock.json")));

    private const string NotAsked = "  MISSING  Lean is not looked for until the selected .NET SDK is one that the toolchain lock admits.";

    private static string Advice(string sdk)
        => $$""". Install such an SDK if there is none, and select it with a global.json: { "sdk": { "version": "{{sdk}}", "rollForward": "{{Pinned.VerifierSdk.RollForward}}" } }.""";

    private static (int Exit, string[] Lines) Doctor(ToolchainLock toolLock, bool asksLean = true)
    {
        using var tool = new FakeTool().Prints($"Lean (version {toolLock.LeanToolchain.Split(":v")[1]}, x86_64-unknown-linux-gnu, commit 0123456789ab, Release)\n");
        var lockFile = Path.Combine(tool.Home, "toolchain.lock.json");
        File.WriteAllText(lockFile, EvidenceJson.Write(toolLock));
        using var state = new ProcessState();
        try
        {
            Environment.SetEnvironmentVariable(FakeToolExit, "0");
            var exit = Program.Main(["doctor", "--lock", lockFile, "--lake", tool.Executable]).GetAwaiter().GetResult();
            Assert.AreEqual(asksLean, tool.WasAsked);
            return (exit, state.Out.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries));
        }
        finally
        {
            Environment.SetEnvironmentVariable(FakeToolExit, null);
        }
    }

    /// <summary>The SDK that is selected in the current directory.</summary>
    private static string SelectedSdk()
    {
        var run = Backend.Lean.ProcessRunner.RunAsync("dotnet", ["--version"], null, TimeSpan.FromMinutes(1)).GetAwaiter().GetResult();
        Assert.AreEqual(0, run.ExitCode, run.StandardError);
        return run.StandardOutput.Trim();
    }

    [TestMethod]
    public void EnvironmentIsCompleteWhenToolAndSdkMatchTheLock()
    {
        var sdk = SelectedSdk();
        var (exit, lines) = Doctor(Pinned with { VerifierSdk = Pinned.VerifierSdk with { Version = sdk } });
        Assert.AreEqual(0, exit, string.Join(" | ", lines));
        Assert.IsTrue(lines[..^1].All(l => l.StartsWith("  ok       ", StringComparison.Ordinal)), string.Join(" | ", lines));
        StringAssert.StartsWith(lines[^2], $"  ok       .NET SDK {sdk} for the verifier, rollForward {Pinned.VerifierSdk.RollForward} (selected here: {sdk})");
        Assert.AreEqual("Environment complete.", lines[^1]);
    }

    [TestMethod]
    public void SdkOfAnotherFeatureBandIsMissing()
    {
        var (exit, lines) = Doctor(Pinned with { VerifierSdk = Pinned.VerifierSdk with { Version = "1.0.100" } }, asksLean: false);
        Assert.AreEqual(ExitCodes.TechnicalError, exit);
        Assert.AreEqual($"  MISSING  .NET SDK 1.0.100 for the verifier, rollForward patch (selected here: {SelectedSdk()}){Advice("1.0.100")}", lines[^2]);
        Assert.AreEqual(NotAsked, lines[^3], "Asked for its version, elan would fetch Lean first.");
    }

    [TestMethod]
    public void InstalledSdkThatIsNotSelectedDoesNotCount()
    {
        var sdk = SelectedSdk();
        var before = Environment.CurrentDirectory;
        var directory = Directory.CreateTempSubdirectory("selvage-global-json").FullName;
        try
        {
            File.WriteAllText(Path.Combine(directory, "global.json"), """{ "sdk": { "version": "99.0.100", "rollForward": "disable" } }""");
            Environment.CurrentDirectory = directory;
            var (exit, lines) = Doctor(Pinned with { VerifierSdk = Pinned.VerifierSdk with { Version = sdk } }, asksLean: false);
            Assert.AreEqual(ExitCodes.TechnicalError, exit);
            Assert.AreEqual($"  MISSING  .NET SDK {sdk} for the verifier, rollForward {Pinned.VerifierSdk.RollForward} (selected here: none){Advice(sdk)}", lines[^2]);
            Assert.AreEqual(NotAsked, lines[^3]);
        }
        finally
        {
            Environment.CurrentDirectory = before;
            Directory.Delete(directory, recursive: true);
        }
    }

    [TestMethod]
    public void LockOfAnUnknownSchemaIsNamed()
    {
        var (exit, lines) = Doctor(Pinned with { Schema = "selvage.toolchain-lock/0" });
        Assert.AreEqual(ExitCodes.TechnicalError, exit);
        Assert.Contains(l => l.StartsWith("  MISSING  ", StringComparison.Ordinal) && l.Contains("selvage.toolchain-lock/0", StringComparison.Ordinal), lines, string.Join(" | ", lines));
    }
}

/// <summary>
/// <c>bind</c>, <c>emit-lean</c> and <c>catalog</c> of the command line. The contract project is
/// written for the test and built with the installed SDK; no prover takes part.
/// </summary>
[TestClass]
public sealed class ContractCommandTests
{
    private const string Signature = "System.Int32 Rules.Target::Twice(System.Int32)";

    private const string Source = """
        using Selvage;

        namespace Rules;

        public static class Target
        {
            [Verify]
            public static int Twice(int value)
            {
                Spec.Requires(value >= 0 && value <= 1000);
                Spec.Ensures((int result) => result == value + value);
                return value + value;
            }
        }
        """;

    private static string _directory = "";
    private static string _project = "";

    [ClassInitialize]
    public static void WriteProject(TestContext context)
    {
        _directory = Directory.CreateTempSubdirectory("selvage-contracts").FullName;
        _project = Path.Combine(_directory, "Rules.csproj");
        var contracts = typeof(Selvage.VerifyAttribute).Assembly.Location;

        // issue 452: the framework of the SDK. The SDK has no reference assemblies of an earlier one, so a build would fetch them from the network.
        File.WriteAllText(_project, $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
              </PropertyGroup>
              <ItemGroup>
                <Reference Include="Selvage.Contracts">
                  <HintPath>{System.Security.SecurityElement.Escape(contracts)}</HintPath>
                </Reference>
              </ItemGroup>
            </Project>
            """);
        File.WriteAllText(Path.Combine(_directory, "Rules.cs"), Source);
    }

    [ClassCleanup]
    public static void RemoveProject() => Directory.Delete(_directory, recursive: true);

    private static string Missing => Path.Combine(_directory, "gone", "Missing.csproj");

    [TestMethod]
    public void BindListsEveryRuleWithDigestAndSignatureAndWritesTheContract()
    {
        var output = Path.Combine(_directory, "contract.ir.json");
        var run = ProcessState.Run("bind", "--contracts", _project, "--framework", "net11.0", "--out", output);
        Assert.AreEqual(0, run.Exit, run.Error);
        Assert.AreEqual("", run.Error);
        var lines = run.Out.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.HasCount(1, lines, run.Out);
        var parts = lines[0].Split("  ");
        Assert.HasCount(3, parts, lines[0]);
        StringAssert.Matches(parts[0], new System.Text.RegularExpressions.Regex("^[A-Z][A-Z0-9]{0,15}$"));
        StringAssert.Matches(parts[1], new System.Text.RegularExpressions.Regex("^[0-9a-f]{64}$"));
        Assert.AreEqual(Signature, parts[2]);

        var contract = File.ReadAllText(output);
        StringAssert.Contains(contract, IrRule.Schema);
        StringAssert.Contains(contract, parts[0]);

        var lean = ProcessState.Run("emit-lean", "--contracts", _project, "--rule", parts[0]);
        Assert.AreEqual(0, lean.Exit, lean.Error);
        Assert.AreEqual("", lean.Error);
        StringAssert.Contains(lean.Out, "Selvage.Expr");
        StringAssert.Contains(lean.Out, "(Selvage.Val.int32 1000)");
    }

    [TestMethod]
    public void EmitLeanRejectsARuleTheProjectDoesNotContain()
    {
        var run = ProcessState.Run("emit-lean", "--contracts", _project, "--rule", "X99");
        Assert.AreEqual(ExitCodes.TechnicalError, run.Exit);
        Assert.AreEqual("SEL4015: The rule X99 is not present in the contract project.\n", run.Error.ReplaceLineEndings("\n"));
        Assert.AreEqual("", run.Out);
    }

    [TestMethod]
    public void MissingContractProjectIsReportedByEveryCommand()
    {
        var bind = ProcessState.Run("bind", "--contracts", Missing);
        Assert.AreEqual(ExitCodes.TechnicalError, bind.Exit);
        Assert.AreEqual($"The contract project '{Missing}' was not found.\n", bind.Error.ReplaceLineEndings("\n"));
        Assert.AreEqual("", bind.Out);

        var lean = ProcessState.Run("emit-lean", "--contracts", Missing, "--rule", "I01");
        Assert.AreEqual(ExitCodes.TechnicalError, lean.Exit);
        Assert.AreEqual($"The contract project '{Missing}' was not found.\nSEL4015: The rule I01 is not present in the contract project.\n", lean.Error.ReplaceLineEndings("\n"));

        var catalog = ProcessState.Run("catalog", "--project", Missing);
        Assert.AreEqual(ExitCodes.TechnicalError, catalog.Exit);
        Assert.AreEqual($"Error: The contract project '{Missing}' was not found.\n", catalog.Error.ReplaceLineEndings("\n"));
        Assert.AreEqual("", catalog.Out);
    }

    /// <summary>A project below the directory of the test, for the framework of the profile.</summary>
    private static string Project(string assembly, string source)
    {
        var directory = Directory.CreateTempSubdirectory("selvage-names").FullName;
        File.WriteAllText(Path.Combine(directory, "Code.cs"), source);
        var path = Path.Combine(directory, "Code.csproj");
        File.WriteAllText(path, File.ReadAllText(_project).Replace("<TargetFramework>", $"<AssemblyName>{assembly}</AssemblyName><TargetFramework>", StringComparison.Ordinal));
        return path;
    }

    /// <summary>
    /// The names a project had stay, because its evidence names them. Where a catalog does not admit the assembly or the method as a name, the rule gets the theorem
    /// that is generated for it. Replaced characters would give Größe and Grüße, or my-app and my_app, one name.
    /// </summary>
    [TestMethod]
    public void CatalogNamesATheoremOfItsOwnForEveryRule()
    {
        static string Rule(string method) => $"[Selvage.Verify] public static int {method}(int x) {{ Selvage.Spec.Ensures((int r) => r == x); return x; }}\n";
        var plain = Project("my_app", $"public static class Plain {{ {Rule("Same")}{Rule("Größe")}{Rule("Grüße")}{Rule("Gr__e")}{Rule("@return")}{Rule("Caf\\u00e9")} }}");
        var hyphen = Project("my-app", $"public static class Hyphen {{ {Rule("Same")} }}");
        try
        {
            var run = ProcessState.Run("catalog", "--project", plain, "--project", hyphen);

            Assert.AreEqual(0, run.Exit, run.Error);
            var loaded = CatalogLoader.Load(run.Out);
            Assert.IsTrue(loaded.Ok, string.Join("; ", loaded.Errors));
            var names = loaded.Catalog!.Rules.ToDictionary(r => r.Target.Assembly + " " + r.Title, r => (r.Id, r.Proof.Module, r.Proof.Theorem));
            CollectionAssert.AreEquivalent(new[] { "my_app Same", "my_app Größe", "my_app Grüße", "my_app Gr__e", "my_app return", "my_app Café", "my-app Same" }, names.Keys);
            foreach (var (name, (id, module, theorem)) in names)
            {
                var kept = name is "my_app Same" or "my_app Gr__e" or "my_app return";
                Assert.AreEqual(kept ? name.Replace(' ', '.') : "SelvageGenerated." + id, module);
                Assert.AreEqual(module + (kept ? ".obligation" : ".required"), theorem);
            }

            Assert.HasCount(names.Count, names.Values.Select(n => n.Id).Distinct().ToList());
            Assert.HasCount(names.Count, names.Values.Select(n => n.Module).Distinct().ToList());
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(plain)!, recursive: true);
            Directory.Delete(Path.GetDirectoryName(hyphen)!, recursive: true);
        }
    }

    /// <summary>The rule ID comes from type and method. Two assemblies with the same ones cannot both be in one required set, however they are named.</summary>
    [TestMethod]
    public void CatalogRejectsOneRuleIdFromTwoAssemblies()
    {
        const string source = "public static class Shared { [Selvage.Verify] public static int Same(int x) { Selvage.Spec.Ensures((int r) => r == x); return x; } }\n";
        var (first, second) = (Project("one-app", source), Project("one+app", source));
        try
        {
            var run = ProcessState.Run("catalog", "--project", first, "--project", second);

            Assert.AreEqual(ExitCodes.TechnicalError, run.Exit);
            StringAssert.Matches(run.Error, new System.Text.RegularExpressions.Regex("SEL4019: The rule ID SAME[0-9A-F]{8} is assigned in several projects\\."));
            Assert.AreEqual("", run.Out);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(first)!, recursive: true);
            Directory.Delete(Path.GetDirectoryName(second)!, recursive: true);
        }
    }

    [TestMethod]
    public void EmitLeanNeedsARule()
    {
        var run = ProcessState.Run("emit-lean", "--contracts", Missing);
        Assert.AreEqual(ExitCodes.TechnicalError, run.Exit);
        Assert.AreEqual($"Error: {Codes.InvalidArguments}: The option --rule is missing.\n", run.Error.ReplaceLineEndings("\n"));
    }

    [TestMethod]
    public void CatalogRejectsAnUnknownProfileBeforeBuildingAnything()
    {
        var run = ProcessState.Run("catalog", "--project", Missing, "--profile", "net6-debug");
        Assert.AreEqual(ExitCodes.TechnicalError, run.Exit);
        Assert.AreEqual("Error: SEL4019: The profile 'net6-debug' is not known. Known: net11-release.\n", run.Error.ReplaceLineEndings("\n"));
        Assert.AreEqual("", run.Out);
    }

    [TestMethod]
    public void CatalogRejectsUnknownOptions()
    {
        var run = ProcessState.Run("catalog", "--project", Missing, "--profile", "net6-debug", "--bogus", "1");
        Assert.AreEqual(ExitCodes.TechnicalError, run.Exit);
        Assert.AreEqual($"Error: {Codes.InvalidArguments}: Unknown option: --bogus\n", run.Error.ReplaceLineEndings("\n"));
    }
}

/// <summary>
/// What the commands say about a directory of <c>--proofs</c> that is not there. No test needs Lean: the run stops
/// before it, and the neighbouring case names a tool that does not exist.
/// </summary>
[TestClass]
public sealed class ProofDirectoryTests
{
    private const string NoTool = "lake-gibt-es-nicht";

    private static string _directory = "";
    private static string _lock = "";

    [ClassInitialize]
    public static void WriteProject(TestContext context)
    {
        _directory = Directory.CreateTempSubdirectory("selvage-proofs").FullName;
        _lock = Repo.LockWithTheSdkOf(_directory, _directory);
        var contracts = typeof(Selvage.VerifyAttribute).Assembly.Location;
        File.WriteAllText(Path.Combine(_directory, "Rules.csproj"), $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
              </PropertyGroup>
              <ItemGroup>
                <Reference Include="Selvage.Contracts">
                  <HintPath>{System.Security.SecurityElement.Escape(contracts)}</HintPath>
                </Reference>
              </ItemGroup>
            </Project>
            """);
        File.WriteAllText(Path.Combine(_directory, "Rules.cs"), """
            using Selvage;

            namespace Rules;

            public static class Target
            {
                [Verify]
                public static int Same(int value)
                {
                    Spec.Ensures((int result) => result == value);
                    return value;
                }
            }
            """);
        File.WriteAllText(Path.Combine(_directory, "file"), "");
        Directory.CreateDirectory(Path.Combine(_directory, "empty"));
    }

    [ClassCleanup]
    public static void RemoveProject() => Directory.Delete(_directory, recursive: true);

    private static string Proofs(string name) => Path.Combine(_directory, name);

    private static (int Exit, string[] Lines) Run(string command, string proofs, params string[] more)
    {
        var run = ProcessState.Run([command, "--project", Path.Combine(_directory, "Rules.csproj"), "--lock", _lock,
            "--proofs", Proofs(proofs), "--out", Path.Combine(_directory, "out-" + command), "--lake", NoTool, .. more]);
        Assert.AreEqual("", run.Error);
        return (run.Exit, run.Out.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries));
    }

    private static string NotFound
        => $"The proof directory '{Proofs("gone")}' was not found. Create it with 'selvage init --proofs \"{Proofs("gone")}\" --name <Assembly>'; a build with Selvage.Build creates the one of its project when it has to prove a rule.";

    private static string NoDirectory => $"--proofs names the file '{Proofs("file")}', not a directory. Name the directory that 'selvage init' created.";

    [TestMethod]
    [DataRow("verify", "gone", "text")]
    [DataRow("verify", "gone", "msbuild")]
    [DataRow("verify", "file", "msbuild")]
    [DataRow("check", "gone", "text")]
    [DataRow("check", "file", "text")]
    [DataRow("accept", "gone", "text")]
    [DataRow("accept", "file", "msbuild")]
    public void MissingDirectoryAndAFileInItsPlaceStopTheRun(string command, string proofs, string format)
    {
        var (exit, lines) = Run(command, proofs, "--format", format);

        Assert.AreEqual(ExitCodes.TechnicalError, exit);
        var expected = (format == "msbuild" ? "Selvage: error SEL4010: " : "Error: SEL4010: ") + (proofs == "gone" ? NotFound : NoDirectory);
        CollectionAssert.AreEqual(Enumerable.Repeat(expected, command == "accept" ? 2 : 1).ToArray(), lines.Where(l => l.Contains("SEL4010", StringComparison.Ordinal)).ToArray(),
            "accept says it in each of its two runs.\n" + string.Join('\n', lines));
        Assert.IsFalse(Directory.Exists(Proofs("gone")), "Only 'selvage init' creates a proof package.");
    }

    /// <summary>With a directory the run goes on, here until the tool that does not exist and the evidence that was never written.</summary>
    [TestMethod]
    [DataRow("verify", "SEL4001")]
    [DataRow("check", "SEL4018")]
    public void ExistingDirectoryIsNotReported(string command, string next)
    {
        // issue 281. An existing but unconfigured directory must stop before Lake or a release decision.
        var missing = Run(command, "empty", "--format", "msbuild");
        Assert.AreEqual(ExitCodes.TechnicalError, missing.Exit);
        StringAssert.Contains(string.Join('\n', missing.Lines), "SEL4029");
        Assert.DoesNotContain("SEL4010", string.Join('\n', missing.Lines));

        var configured = "configured-" + command;
        Directory.CreateDirectory(Proofs(configured));
        File.WriteAllText(Path.Combine(Proofs(configured), "lakefile.toml"), ProofWorkspace.Lakefile("Rules"));
        var (exit, lines) = Run(command, configured, "--format", "msbuild");
        Assert.AreEqual(ExitCodes.TechnicalError, exit);
        var output = string.Join('\n', lines);
        StringAssert.Contains(output, next);
        Assert.DoesNotContain("SEL4010", output);
    }

    [TestMethod]
    [DataRow("gone")]
    [DataRow("file")]
    public void ApproveProvesNothingAndNeedsNoDirectory(string proofs)
    {
        var required = Path.Combine(_directory, proofs + ".required.json");
        var (exit, lines) = Run("approve", proofs, "--required", required);
        Assert.AreEqual(0, exit, string.Join('\n', lines));
        CollectionAssert.AreEqual(new[] { $"Selvage: 1 required rules recorded in {required}." }, lines);
        Assert.AreEqual("System.Int32 Rules.Target::Same(System.Int32)", EvidenceJson.Read<RequiredSet>(File.ReadAllText(required)).Rules.Single().Signature);
    }

    /// <summary>The approval is a file of the user, and a merge can double a line of it.</summary>
    [TestMethod]
    public void ApprovalWithADoubledLineStopsTheRunAndCanBeRecordedAnew()
    {
        const string line = "\"rule\": \"APPROVED\",";
        var required = Path.Combine(_directory, "doubled.required.json");
        Assert.AreEqual(0, Run("approve", "empty", "--required", required).Exit);
        var written = File.ReadAllText(required);
        Assert.AreEqual(1, written.Split(line).Length - 1);
        File.WriteAllText(required, written.Replace(line, line + line, StringComparison.Ordinal));
        var problem = $"SEL4019: The required set '{required}' is not readable: ";

        var (exit, lines) = Run("check", "empty", "--required", required);
        Assert.AreEqual(ExitCodes.TechnicalError, exit);
        Assert.ContainsSingle(l => l.StartsWith("Error: " + problem, StringComparison.Ordinal), lines, string.Join('\n', lines));

        var again = Run("approve", "empty", "--required", required);
        Assert.AreEqual(0, again.Exit);
        StringAssert.StartsWith(again.Lines[0], "Selvage: what changed is not known, because the earlier approval cannot be used: " + problem);
        Assert.AreEqual(written, File.ReadAllText(required));

        // The neighbour: an approval that can be read is compared, and here nothing changed.
        CollectionAssert.AreEqual(new[] { $"Selvage: 1 required rules recorded in {required}." }, Run("approve", "empty", "--required", required).Lines);
    }
}
