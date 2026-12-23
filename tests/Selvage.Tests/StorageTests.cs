using Selvage.Cli.Identity;
using Selvage.Frontend.Ir;

namespace Selvage.Tests;

[TestClass]
public sealed class StorageTests
{
    private static readonly IrStorage Record = new("Entry", new Dictionary<string, string>
    {
        ["<Units>k__BackingField"] = "System.Int32",
    });

    [TestMethod]
    [DataRow("public sealed record Entry(int Units) { private int price; }", "price")]
    [DataRow("public sealed record Entry(long Units);", "<Units>k__BackingField")]
    [DataRow("public sealed class Entry { }", "<Units>k__BackingField")]
    [DataRow("public class Entry { }", "sealed")]
    [DataRow("public sealed class Other { }", "one definition")]
    [DataRow("public class Base { } public sealed class Entry : Base { }", "sealed")]
    public void MetadataMustAgreeWithCompleteLayout(string source, string reason)
    {
        var dll = TestAssemblies.Compile("Data", source);
        Assert.Contains(reason, AssemblyInspector.StorageMismatch(dll, [Record])!);
        Assert.IsNull(AssemblyInspector.StorageMismatch(dll, []), "A projection has no layout requirement.");
    }

    [TestMethod]
    public void StorageIncludesEmptyTypesAndNestedTypesButExcludesStatics()
    {
        var dll = TestAssemblies.Compile("Data", """
            public sealed record Entry(int Units) { public static string Text; }
            public sealed class Parent { public sealed class Child {} private Child c; private Entry e; }
            """);
        var parent = new IrStorage("Parent", new Dictionary<string, string> { ["c"] = "[Data]Parent/Child", ["e"] = "[Data]Entry" });
        var child = new IrStorage("Parent/Child", new Dictionary<string, string>());
        Assert.IsNull(AssemblyInspector.StorageMismatch(dll, [parent, child, Record]));
        Assert.Contains("Cannot read storage", AssemblyInspector.StorageMismatch([0], [Record])!);
    }
}
