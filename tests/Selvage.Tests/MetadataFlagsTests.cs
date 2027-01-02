namespace Selvage.Tests;

/// <summary>
/// Which flags a type, a field and a method may have to get into the tables of a program (ADR-16). Every test changes one row of an image that is accepted as the compiler wrote it.
/// </summary>
[TestClass]
public sealed class MetadataFlagsTests
{
    /// <summary>The method reads the field of an object of its own type, so that no access is in the way.</summary>
    private static readonly byte[] Image = Compile("""
        public class T { public int A; public static int M(T c) => c.A; public static int P(T c) => c.Get(); public int Get() => 5; public static bool Q(int a) => a == 7; }
        """);

    [TestMethod]
    public void OnlyListedFlagsOfATypeAreAccepted()
    {
        Expect.Accepted(Unsupported(Image, "M"), "The neighbouring case is the image of the compiler.");
        for (var bit = 0; bit < 32; bit++)
        {
            var refused = bit switch
            {
                // T is public, which is 1; the next two bits make the visibility of a nested type of it. A sequential layout leaves the code as it is.
                0 or 3 => null,
                1 or 2 => "T::M needs T, which has the visibility of a nested type and is none in the assembly, as no compiler writes it; that is outside the profile.",
                4 => "The fields of T have an explicit or extended layout; that is outside the profile.",
                5 => "T is not an ordinary class without type parameters; interfaces, generic types and structs with an explicit or extended layout or a static constructor are outside the profile.",
                // Abstract: the method creates no object. Sealed, SpecialName, Serializable, UnicodeClass, AutoClass, BeforeFieldInit.
                7 or 8 or 10 or 13 or 16 or 17 or 20 => null,
                _ => Unknown("T", 1u << bit),
            };
            Assert.AreEqual(refused, Unsupported(TestAssemblies.WithTypeFlag(Image, "T", (TypeAttributes)(1 << bit)), "M"), $"bit {bit}");
        }

        Assert.AreEqual("The fields of T have an explicit or extended layout; that is outside the profile.", Unsupported(TestAssemblies.WithTypeFlag(Image, "T", (TypeAttributes)0x18), "M"), "both layout bits");
        Assert.AreEqual(Unknown("T", 0x30000), Unsupported(TestAssemblies.WithTypeFlag(Image, "T", TypeAttributes.CustomFormatClass), "M"), "both bits for the format of strings");
    }

    [TestMethod]
    public void OnlyListedFlagsOfAFieldAreAccepted()
    {
        var row = Row(Image, md => md.GetTypeDefinition(Type(md, "T")).GetFields().Single());
        Expect.Accepted(Unsupported(Image, "M"), "The neighbouring case is the image of the compiler.");
        for (var bit = 0; bit < 16; bit++)
        {
            // The field is public, which is 6: the lowest bit makes 7 of it, the other two make another access that suffices here.
            var refused = bit switch
            {
                0 => Unknown("T::A", 7),
                4 => "T::M uses the static field T::A as a field of an object; that is outside the profile.",
                // InitOnly, NotSerialized, SpecialName, HasFieldMarshal.
                1 or 2 or 5 or 7 or 9 or 12 => null,
                _ => Unknown("T::A", 1u << bit),
            };
            Assert.AreEqual(refused, Unsupported(TestAssemblies.WithFieldFlag(Image, row, (FieldAttributes)(1 << bit)), "M"), $"bit {bit}");
        }
    }

    [TestMethod]
    public void OnlyListedFlagsOfAMethodAreAccepted()
    {
        Expect.Accepted(Unsupported(Image, "P"), "The neighbouring case is the image of the compiler.");
        Assert.IsNull(Plain(Image, "Q"), "It has a decoding.");
        for (var bit = 0; bit < 16; bit++)
        {
            // Both methods are public, which is 6. PinvokeImpl is refused together with the implementation flags.
            var (unknown, special) = (bit switch { 0 => 7u, 3 or 14 or 15 => 1u << bit, _ => 0u }, bit == 13);
            var flag = (MethodAttributes)(1 << bit);
            // Not in the table: Static, which gives the signature of the method another meaning, and which Q has already.
            if (flag != MethodAttributes.Static)
            {
                var image = TestAssemblies.WithMethodFlags(Image, Method(Image, "T", "Get"), MethodImplAttributes.IL, flag);
                Assert.AreEqual(unknown != 0 ? Unknown("T::Get", unknown)
                    : special ? "T::Get is generic, synchronized or has another special form; that is outside the profile."
                    // The runtime loads no class with an abstract method that is not abstract itself.
                    : flag == MethodAttributes.Abstract ? "T::P needs T, a type that may not load; that is outside the profile."
                    // The class is open, so the method called is not known any more.
                    : flag == MethodAttributes.Virtual ? "The method T::P calls T::Get, which a derived class can override (IL offset 1)."
                    : flag == MethodAttributes.RTSpecialName ? "T::P needs T, whose Get has the name of a constructor or the mark of one, but not both in the assembly, as no compiler writes it; that is outside the profile."
                    : null, Unsupported(image, "P"), $"bit {bit}");
            }

            Assert.AreEqual(unknown != 0 ? $"The method has metadata flags the model does not know (0x{unknown:X})."
                : special ? "The method is synchronized or has another special form; the runtime does more than its IL says."
                : flag == MethodAttributes.Abstract ? "The method has metadata flags the model does not know (0x400)."
                // The runtime loads no class with a static method that is virtual (see AStaticMethodOfAClassIsNotVirtual).
                : flag == MethodAttributes.Virtual ? "The type of the method needs T, whose Q is virtual and also static or native in the assembly, as no compiler writes it."
                : flag == MethodAttributes.RTSpecialName ? "The type of the method needs T, whose Q has the name of a constructor or the mark of one, but not both in the assembly, as no compiler writes it."
                : null, Plain(TestAssemblies.WithMethodFlags(Image, Method(Image, "T", "Q"), MethodImplAttributes.IL, flag), "Q"), $"bit {bit}");
        }
    }

    /// <summary>Every way in which a type gets into the tables, or into what the extractor concludes from it.</summary>
    [TestMethod]
    [DataRow("public class Base { public int B; } public class T : Base { public static int M(T c) => c.B; }", "Base", 0x4000, "", DisplayName = "a base class")]
    [DataRow("public struct Point { public int X; } public class T { public static int M(Point p) => p.X; }", "Point", 0x4000, "", DisplayName = "a struct")]
    [DataRow("public struct Point { public int X; } public class T { public static int M(Point p) => p.X; }", "Point", 0x30000, "", DisplayName = "a struct with both bits for the format of strings")]
    [DataRow("public interface IHas { static int Twice(int a) => a + a; } public class T { public static int M(int a) => IHas.Twice(a); }", "IHas", 0x4000, "", DisplayName = "an interface with a static method")]
    [DataRow("public delegate int Own(int a); public class T { public static int M(int a) { Own f = x => x + 1; return f(a); } }", "Own", 0x4000, "", DisplayName = "a delegate type")]
    [DataRow("public delegate int Own(int a); public class T { public static int M(int a) { Own f = x => x + 1; return f(a); } }", "Own", 0x80, "", DisplayName = "an abstract delegate type")]
    [DataRow("public static class K { public static readonly int F = 7; } public class T { public static int M(int a) => K.F; }", "K", 0x4000, "", DisplayName = "the type of a static field")]
    [DataRow("public class T { public static int M(int a) { Func<int, int> f = x => x + 1; return f(a); } }", "<>c", 0x4000, "", DisplayName = "the class of a lambda")]
    [DataRow("public class T { public static int M(int a) { Func<int, int> f = x => x + 1; return f(a); } }", "<>c", 0x80, "T::M uses the static field T/<>c::<>9__0_0; outside the profile is every static field but a readonly one with a constant or a new object: it is not readonly.", DisplayName = "the class of a lambda, abstract")]
    [DataRow("public enum Tone { Low } public class T { public static int M(Tone t) => (int)t; }", "Tone", 0x4000, "", DisplayName = "an enum")]
    [DataRow("public struct Point { public int X; } public static class K { public static readonly int F = 7; static readonly Point P; } public class T { public static int M(int a) => K.F; }", "Point", 0x4000, "T::M uses the static field K::F; outside the profile is every static field but a readonly one with a constant or a new object: its type needs Point, a type that may not load.", DisplayName = "a struct in a field next to a constant")]
    [DataRow("public static class K { public static readonly int F = 7; static readonly Func<int, int> G = x => x; } public class T { public static int M(int a) => K.F; }", "<>c", 0x4000, "T::M uses the static field K::F; outside the profile is every static field but a readonly one with a constant or a new object: the initializers of its type use K/<>c::<>9 before it has its value (IL offset 6), so they may throw or run other code.", DisplayName = "the class of a lambda in an initializer")]
    [DataRow("public delegate int Own(int a); public static class K { public static readonly int F = 7; static readonly Own G = x => x; } public class T { public static int M(int a) => K.F; }", "Own", 0x80, "T::M uses the static field K::F; outside the profile is every static field but a readonly one with a constant or a new object: the initializers of its type use K/<>c::<>9 before it has its value (IL offset 6), so they may throw or run other code.", DisplayName = "an abstract delegate type in an initializer")]
    public void FlagOfATypeCountsWhereverTheTypeIsUsed(string source, string type, int added, string reason)
    {
        var image = Compile(source);
        Expect.Accepted(Unsupported(image, "M"), "The neighbouring case is the image of the compiler.");
        Assert.AreEqual(reason.Length == 0 ? Unknown(type == "<>c" ? "T/<>c" : type, (uint)added) : reason, Unsupported(TestAssemblies.WithTypeFlag(image, type, (TypeAttributes)added), "M"));
    }

    [TestMethod]
    [DataRow("public static class K { public static readonly int F = 7; } public class T { public static int M(int a) => K.F; }", "K", "F", 0x800, "", DisplayName = "a constant")]
    [DataRow("public static class K { public static readonly int F = 7; } public class T { public static int M(int a) => K.F; }", "K", "F", 0x40, "", DisplayName = "const and readonly")]
    [DataRow("public static class K { public static readonly int F = 7; } public class T { public static int M(int a) => K.F; }", "K", "F", 0x100, "", DisplayName = "data in the file")]
    [DataRow("public static class K { public static readonly int F = 7; static readonly int G = 8; } public class T { public static int M(int a) => K.F; }", "K", "G", 0x800, "T::M uses the static field K::F; outside the profile is every static field but a readonly one with a constant or a new object: the initializers of its type use stsfld (IL offset 7), so they may throw or run other code.", DisplayName = "a constant next to it")]
    [DataRow("public class T { public static int M(int a) { Func<int, int> f = x => x + 1; return f(a); } }", "<>c", "<>9__0_0", 0x800, "", DisplayName = "the cache of a lambda")]
    [DataRow("public class T { public static int M(int a) { Func<int, int> f = x => x + 1; return f(a); } }", "<>c", "<>9", 0x800, "T::M uses the static field T/<>c::<>9__0_0; outside the profile is every static field but a readonly one with a constant or a new object: it is not readonly.", DisplayName = "the object of a lambda")]
    [DataRow("public enum Tone { Low } public class T { public static int M(Tone t) => (int)t; }", "Tone", "value__", 0x800, "", DisplayName = "the number of an enum")]
    [DataRow("public class Node { int v; public Node(int a) { v = a; } } public static class K { public static readonly Node N = new Node(3); } public class T { public static bool M(int a) => K.N == null; }", "Node", "v", 0x800, "T::M uses the static field K::N; outside the profile is every static field but a readonly one with a constant or a new object: the initializers of its type create an object with Node::.ctor, and Node::.ctor does more than fill the new object, so they may throw or run other code.", DisplayName = "a field an initializer fills")]
    public void FlagOfAFieldCountsWhereverTheFieldIsUsed(string source, string type, string name, int turned, string reason)
    {
        var image = Compile(source);
        Expect.Accepted(Unsupported(image, "M"), "The neighbouring case is the image of the compiler.");
        Assert.AreEqual(reason.Length == 0 ? Unknown((type == "<>c" ? "T/<>c" : type) + "::" + name, (uint)turned) : reason,
            Unsupported(TestAssemblies.WithFieldFlag(image, Field(image, type, name), (FieldAttributes)turned), "M"));
    }

    [TestMethod]
    public void FieldOnlyTheContractNamesIsCheckedAsWell()
    {
        var token = Method(Image, "T", "P");
        Expect.Accepted(ProgramExtractor.Extract(Image, token, [new FieldName("T", "A")]).Unsupported);
        Assert.AreEqual(Unknown("T::A", 0x800), ProgramExtractor.Extract(TestAssemblies.WithFieldFlag(Image, Field(Image, "T", "A"), (FieldAttributes)0x800), token, [new FieldName("T", "A")]).Unsupported);
    }

    [TestMethod]
    [DataRow("public delegate int Own(int a); public class T { public static int M(int a) { Own f = x => x + 1; return f(a); } }", "Own", ".ctor", 0x4000, "", DisplayName = "the constructor of a delegate type")]
    [DataRow("public delegate int Own(int a); public class T { public static int M(int a) { Own f = x => x + 1; return f(a); } }", "Own", "Invoke", 0x4000, "", DisplayName = "Invoke")]
    [DataRow("public class T { public static int M(int a) { Func<int, int> f = x => x + 1; return f(a); } }", "<>c", ".cctor", 0x4000, "T::M uses the static field T/<>c::<>9__0_0; outside the profile is every static field but a readonly one with a constant or a new object: it is not readonly.", DisplayName = "the static constructor of the class of a lambda")]
    [DataRow("public class T { public static int M(int a) { Func<int, int> f = x => x + 1; return f(a); } }", "<>c", ".ctor", 0x4000, "T::M uses the static field T/<>c::<>9__0_0; outside the profile is every static field but a readonly one with a constant or a new object: it is not readonly.", DisplayName = "its constructor")]
    [DataRow("public class Node { int v; public Node(int a) { v = a; } } public static class K { public static readonly Node N = new Node(3); } public class T { public static bool M(int a) => K.N == null; }", "Node", ".ctor", 0x4000, "T::M uses the static field K::N; outside the profile is every static field but a readonly one with a constant or a new object: the initializers of its type create an object with Node::.ctor, and Node::.ctor does more than fill the new object, so they may throw or run other code.", DisplayName = "a constructor in an initializer")]
    [DataRow("public static class K { public static readonly int F = 7; static readonly Func<int, int> G = x => x; } public class T { public static int M(int a) => K.F; }", "<>c", "<.cctor>b__2_0", 0x4000, "T::M uses the static field K::F; outside the profile is every static field but a readonly one with a constant or a new object: the initializers of its type use K/<>c::<>9 before it has its value (IL offset 6), so they may throw or run other code.", DisplayName = "a lambda in an initializer")]
    public void FlagOfAMethodCountsWhereverTheMethodIsUsed(string source, string type, string method, int added, string reason)
    {
        var image = Compile(source);
        Expect.Accepted(Unsupported(image, "M"), "The neighbouring case is the image of the compiler.");
        Assert.AreEqual(reason.Length == 0 ? Unknown(type + "::" + method, (uint)added) : reason,
            Unsupported(TestAssemblies.WithMethodFlags(image, Method(image, type, method), type == "Own" ? MethodImplAttributes.Runtime : MethodImplAttributes.IL, (MethodAttributes)added), "M"));
    }

    /// <summary>The runtime runs a static constructor only if it is marked as one (ECMA-335 II.10.5.3). Without the mark the field with the object of the lambda stays null, and <c>newobj</c> of the delegate throws.</summary>
    [TestMethod]
    public void ClassOfALambdaWhoseStaticConstructorDoesNotRunIsRefused()
    {
        var image = Compile("public class T { public static int M(int a) { Func<int, int> f = x => x + 1; return f(a); } }");
        Expect.Accepted(Unsupported(image, "M"), "The neighbouring case is the image of the compiler.");
        Assert.AreEqual("T::M uses the static field T/<>c::<>9__0_0; outside the profile is every static field but a readonly one with a constant or a new object: it is not readonly.",
            Unsupported(TestAssemblies.WithMethodFlags(image, Method(image, "<>c", ".cctor"), MethodImplAttributes.IL, removed: MethodAttributes.RTSpecialName), "M"));
    }

    /// <summary>An abstract method has no code in the tables. Selvage once stopped with an exception where one can run all the same; no compiler writes that.</summary>
    [TestMethod]
    [DataRow("T", "M", "T::M is abstract, but has a body or cannot be overridden; that is not valid code.")]
    [DataRow("T", "One", "T::M uses the abstract method T::One without a virtual call (IL offset 10); that is not valid code.")]
    [DataRow("Sub", "Kind", "T::M needs Sub, a type that may not load; that is outside the profile.")]
    public void AbstractMethodThatCouldRunIsRefused(string type, string method, string reason)
    {
        var image = Compile("public class Cell { public virtual int Kind() => 1; } public class Sub : Cell { public override int Kind() => 2; } public class T { public static int One() => 1; public static int M(int a) => new Sub().Kind() + One(); }");
        Expect.Accepted(Unsupported(image, "M"), "The neighbouring case is the image of the compiler.");
        Assert.AreEqual(reason, Unsupported(TestAssemblies.WithMethodFlags(image, Method(image, type, method), MethodImplAttributes.IL, MethodAttributes.Abstract), "M"));
    }

    /// <summary>The runtime loads no such class. Here the override becomes a method of its own, and the abstract one stays without any.</summary>
    [TestMethod]
    public void ObjectOfAClassWithoutAnOverrideOfAnAbstractMethodIsRefused()
    {
        var image = Compile("public abstract class Shape { public abstract int Area(); } public class Square : Shape { public override int Area() => 4; } public class T { public static int M(int a) { Shape s = new Square(); return s.Area(); } }");
        Expect.Accepted(Unsupported(image, "M"), "The neighbouring case is the image of the compiler.");
        Assert.AreEqual("Square can have objects, but Shape::Area is abstract and has no override there; that is not valid code.",
            Unsupported(TestAssemblies.WithMethodFlags(image, Method(image, "Square", "Area"), MethodImplAttributes.IL, MethodAttributes.NewSlot), "M"));
        var disposed = Compile("""
            public abstract class Base : IDisposable { public abstract void Dispose(); } public sealed class Res : Base { public override void Dispose() { } }
            public class T { public static int M(int a) { using (new Res()) { return a; } } }
            """);
        Expect.Accepted(Unsupported(disposed, "M"), "The neighbouring case is the image of the compiler.");
        Assert.AreEqual("Res can have objects, but Base::Dispose is abstract and has no override there; that is not valid code.",
            Unsupported(TestAssemblies.WithMethodFlags(disposed, Method(disposed, "Res", "Dispose"), MethodImplAttributes.IL, MethodAttributes.NewSlot, MethodAttributes.Public ^ MethodAttributes.Assembly), "M"));

        // Nothing can take the place of a method that is not virtual, and none runs where the rule is about the abstract method itself.
        var area = Method(image, "Shape", "Area");
        const string refused = "Shape::Area is abstract, but has a body or cannot be overridden; that is not valid code.";
        Assert.AreEqual(refused, Unsupported(TestAssemblies.WithMethodFlags(image, area, MethodImplAttributes.IL, removed: MethodAttributes.Virtual), "M"));
        Assert.AreEqual("Shape::Area has no body.", ProgramExtractor.Extract(image, area, []).Unsupported);
    }

    /// <summary>The one way in which C# gives code with IL a flag outside of the lists: <c>HasSecurity</c>.</summary>
    [TestMethod]
    public void AttributeThatCSharpTurnsIntoAFlagIsRefused()
    {
        const string attribute = "[System.Security.SuppressUnmanagedCodeSecurity]";
        Assert.AreEqual(Unknown("T", 0x40000), Unsupported(Compile(attribute + " public class T { public int A; public static int M(T c) => c.A; }"), "M"));
        Assert.AreEqual(Unknown("T::M", 0x4000), Unsupported(Compile("public class T { public int A; " + attribute + " public static int M(T c) => c.A; }"), "M"));
    }

    [TestMethod]
    public void TypeOfAMethodOverPlainValuesIsCheckedAsWell()
    {
        Assert.AreEqual("The type has metadata flags the model does not know (0x4000).", Plain(TestAssemblies.WithTypeFlag(Image, "T", (TypeAttributes)0x4000), "Q"));
        // No object takes part, so an explicit layout does not count, if the runtime loads it. Without a place for the field it does not, and no compiler writes that.
        var placed = Compile("[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Explicit)] public class T { [System.Runtime.InteropServices.FieldOffset(3)] public int A; public static bool Q(int a) => a == 7; }");
        Assert.IsNull(Plain(placed, "Q"));
        Assert.IsTrue(Call(placed));
        var without = TestAssemblies.WithTypeFlag(Image, "T", TypeAttributes.ExplicitLayout);
        Assert.AreEqual("The type of the method needs T, which may be too large to load.", Plain(without, "Q"));
        Assert.ThrowsExactly<TypeLoadException>(() => Call(without));
    }

    [TestMethod]
    public void AStaticMethodOfAClassIsNotVirtual()
    {
        Assert.IsTrue(Call(Image));
        Assert.ThrowsExactly<TypeLoadException>(() => Call(TestAssemblies.WithMethodFlags(Image, Method(Image, "T", "Q"), MethodImplAttributes.IL, MethodAttributes.Virtual)));
    }

    /// <summary>What .NET itself does with <c>Q(7)</c>.</summary>
    private static bool Call(byte[] image)
        => (bool)new System.Runtime.Loader.AssemblyLoadContext("flags", isCollectible: false).LoadFromStream(new MemoryStream(image)).GetType("T", throwOnError: true)!.GetMethod("Q")!.Invoke(null, [7])!;

    /// <summary>
    /// The runtime loads a type with all its fields and methods. With an unknown flag at one that no instruction names it loads none of it, and the call throws. Each source has one public field Spare and one method Idle
    /// that nobody uses, in a type that the method comes to in another way. Behind a static field another check finds the implementation flag first.
    /// </summary>
    [TestMethod]
    [DataRow("public class T { public int Spare; public int Idle() => 1; public static int M(T c) => 1; }", "T", DisplayName = "the class of the method")]
    [DataRow("public class Box { public int Held, Spare; public int Idle() => 1; } public class T { public static int M(int a) => new Box().Held; }", "Box", DisplayName = "a class with an object")]
    [DataRow("public class Low { public int Spare; public int Idle() => 1; } public class Box : Low { public int Held; } public class T { public static int M(int a) => new Box().Held; }", "Low", DisplayName = "a base class")]
    [DataRow("public class Low<TItem> { public int Spare; public int Idle() => 1; } public class Box : Low<int> { public int Held; } public class T { public static int M(Box b) => b.Held; }", "Low`1", DisplayName = "a generic base class")]
    [DataRow("public interface IHas { static int Spare; int Idle() => 1; } public class Box : IHas { public int Held; } public class T { public static int M(int a) => new Box().Held; }", "IHas", DisplayName = "an interface")]
    [DataRow("public interface IHas<TItem> { static int Spare; int Idle() => 1; } public class Box : IHas<int> { public int Held; } public class T { public static int M(int a) => new Box().Held; }", "IHas`1", DisplayName = "a generic interface")]
    [DataRow("public class Item { public int Spare; public int Idle() => 1; } public interface IHas<TItem> { } public class Box : IHas<Item[]> { public int Held; } public class T { public static int M(int a) => new Box().Held; }", "Item", DisplayName = "a type argument of an interface")]
    [DataRow("public class Item { public int Spare; public int Idle() => 1; } public class Box { public int Held; public void Ask<TItem>() where TItem : Item { } } public class T { public static int M(int a) => new Box().Held; }", "Item", DisplayName = "what a generic method asks for")]
    [DataRow("public class Item { public int Spare; public int Idle() => 1; } public interface IHas<TItem> where TItem : Item { } public class T : IHas<Item> { public static int M(int a) => a; public static int N(T t) => 1; }", "Item", DisplayName = "what a generic interface asks for")]
    [DataRow("public struct Pair { public int Spare; public int Idle() => 1; } public class Box { public int Held; Pair p; } public class T { public static int M(int a) => new Box().Held; }", "Pair", DisplayName = "a struct in a field")]
    [DataRow("public struct Pair { public int Spare; public int Idle() => 1; } public class Box { public int Held; System.Collections.Generic.KeyValuePair<int, Pair> p; } public class T { public static int M(int a) => new Box().Held; }", "Pair", DisplayName = "a struct in a struct of .NET in a field")]
    [DataRow("public struct Pair { public readonly int X; public int Spare; public Pair(int x) { X = x; Spare = 0; } public int Idle() => 1; } public class T { public static int M(int a) { var p = new Pair(a); return p.X; } }", "Pair", DisplayName = "a struct")]
    [DataRow("public class Outer { public int Spare; public int Idle() => 1; public class Box { public int Held; } } public class T { public static int M(int a) => new Outer.Box().Held; }", "Outer", DisplayName = "the class around it")]
    [DataRow("public static class Side { public static int Spare; public static int Idle() => 1; public static int F(int a) => a; } public class T { public static int M(int a) => Side.F(a); }", "Side", DisplayName = "the class of a static method")]
    [DataRow("public interface IHas { static int Spare; static int Idle() => 1; static int F(int a) => a; } public class T { public static int M(int a) => IHas.F(a); }", "IHas", DisplayName = "an interface with a static method")]
    [DataRow("public static class Side { public static int Spare; public static int Idle() => 1; public static readonly int K = 4; } public class T { public static int M(int a) => Side.K; }", "Side", "T::M uses the static field Side::K; outside the profile is every static field but a readonly one with a constant or a new object: its type needs Side, a type that may not load.", DisplayName = "the class of a static readonly field")]
    [DataRow("public class Node { public int Spare; public int Idle() => 1; } public static class Side { public static readonly int K = 4; static readonly Node N = new Node(); } public class T { public static int M(int a) => Side.K; }", "Node", "T::M uses the static field Side::K; outside the profile is every static field but a readonly one with a constant or a new object: the initializers of its type create an object with Node::.ctor, which needs Node, a type that is not simple, so they may throw or run other code.", DisplayName = "the class of an object in an initializer")]
    [DataRow("public class Item { public int Spare; public int Idle() => 1; } public class T { public static int M(int a) { var x = new Item[1]; return x.Length; } }", "Item", DisplayName = "the entries of a new array")]
    [DataRow("public class Item { public int Spare; public int Idle() => 1; } public class T { public static int M(int a) { var x = Array.Empty<Item>(); return x.Length; } }", "Item", DisplayName = "the entries of Array.Empty")]
    [DataRow("public class Item { public int Spare; public int Idle() => 1; } public class T { public static int M(object o) => o is Item ? 1 : 2; }", "Item", DisplayName = "a type test")]
    [DataRow("public class Item { public int Spare; public int Idle() => 1; } public class T { public static int M(int a) { Func<Item, int> f = x => 5; return f(null); } }", "Item", DisplayName = "a type argument of a delegate")]
    [DataRow("public class Item { public int Spare; public int Idle() => 1; } public class T { static int Take(Item x) => 1; public static int M(int a) => Take(null); }", "Item", DisplayName = "the type of a parameter")]
    [DataRow("public class Mine : Exception { public int Spare; public int Idle() => 1; } public class T { static int Take(int a) => a; public static int M(int a) { try { return Take(a); } catch (Mine) { return 1; } } }", "Mine", DisplayName = "an exception that is caught")]
    public void UnknownFlagOfAMemberNobodyUsesIsRefused(string source, string type, string implementation = "")
    {
        var image = Compile(source);
        Expect.Accepted(Unsupported(image, "M"), "The neighbouring case is the image of the compiler.");
        var (spare, idle) = (Field(image, type, "Spare"), Method(image, type, "Idle"));
        // Behind the class of a static field the other check of the flags comes first.
        Assert.AreEqual(type == "Side" && implementation.Length > 0 ? implementation.Replace("a type that may not load.", "whose Spare has an access or a signature that no field has in the assembly, as no compiler writes it.", StringComparison.Ordinal) : Unknown(type + "::Spare", 7), Unsupported(TestAssemblies.WithFieldFlag(image, spare, (FieldAttributes)1), "M"), "an access without a meaning");
        Assert.AreEqual(Unknown(type + "::Idle", 0x8), Unsupported(TestAssemblies.WithMethodFlags(image, idle, MethodImplAttributes.IL, MethodAttributes.UnmanagedExport), "M"));
        Assert.AreEqual(implementation.Length == 0 ? Unknown(type + "::Idle", 0x1000) : implementation, Unsupported(TestAssemblies.WithMethodFlags(image, idle, MethodImplAttributes.InternalCall), "M"));
        // What only says something to compilers and to the JIT stays accepted there.
        Expect.Accepted(Unsupported(TestAssemblies.WithFieldFlag(image, spare, FieldAttributes.SpecialName), "M"));
        Expect.Accepted(Unsupported(TestAssemblies.WithMethodFlags(image, idle, MethodImplAttributes.NoInlining, MethodAttributes.SpecialName), "M"));
    }

    /// <summary>A type that the runtime does not load for the method does not count.</summary>
    [TestMethod]
    public void UnknownFlagOfAnotherTypeDoesNotCount()
    {
        var image = Compile("public class Item { public int Spare; } public class Box { public int Held; Item i; Item Get() => i; } public class T { public static int M(int a) => new Box().Held; }");
        Expect.Accepted(Unsupported(TestAssemblies.WithFieldFlag(image, Field(image, "Item", "Spare"), (FieldAttributes)1), "M"));
    }

    [TestMethod]
    public void UnknownFlagNextToAMethodOverPlainValuesIsRefused()
    {
        var image = Compile("public enum Tone { Low } public class T { public int A; public static int M(int a) => a; public static bool Q(int a, Tone t) => a == 7; }");
        Assert.IsNull(Plain(image, "Q"), "The neighbouring case is the image of the compiler.");
        Assert.AreEqual("T::A has metadata flags the model does not know (0x7).", Plain(TestAssemblies.WithFieldFlag(image, Field(image, "T", "A"), (FieldAttributes)1), "Q"));
        Assert.AreEqual("T::M has metadata flags the model does not know (0x1000).", Plain(TestAssemblies.WithMethodFlags(image, Method(image, "T", "M"), MethodImplAttributes.InternalCall), "Q"));
        Assert.AreEqual("Tone::Low has metadata flags the model does not know (0x20).", Plain(TestAssemblies.WithFieldFlag(image, Field(image, "Tone", "Low"), FieldAttributes.InitOnly), "Q"));
    }

    /// <summary>
    /// For an override with another result type the runtime compares the results with each other and loads their types with all members, for a method over plain values as well. The class of the first column has
    /// one public field Spare and one method Idle.
    /// </summary>
    [TestMethod]
    [DataRow("Special", "public class Result { } public class Special : Result { MEMBERS } public class Source { public virtual Result Get() => null; }", "Source", "Special", DisplayName = "the result of the override")]
    [DataRow("Result", "public abstract class Result { MEMBERS } public class Source { public virtual object Get() => null; }", "Source", "Result", DisplayName = "the only type of the assembly there")]
    [DataRow("Low", "public class Low { MEMBERS } public class Special : Low { } public class Source { public virtual object Get() => null; }", "Source", "Special", DisplayName = "the base class of the result")]
    [DataRow("Result", "public class Result { MEMBERS } public class Special : Result { } public class Source<TItem> { public virtual TItem Get() => default; }", "Source<Result>", "Special", DisplayName = "the type argument of a generic base class")]
    [DataRow("Item", "public class Item { MEMBERS } public class Many<TItem> { } public class Source { public virtual object Get() => null; }", "Source", "Many<Item>", DisplayName = "the type argument of the result")]
    [DataRow("Special", "public class Special { MEMBERS } public class First { public virtual object Get() => null; } public class Source : First { }", "Source", "Special", DisplayName = "a method two classes above")]
    public void UnknownFlagInAResultThatTheRuntimeComparesIsRefused(string type, string types, string parent, string result)
    {
        var image = Compile(types.Replace("MEMBERS", "public int Spare; public int Idle() => 1;", StringComparison.Ordinal)
            + $" public class T : {parent} {{ public override {result} Get() => null; public static int M(int a) => a; public static bool Q(bool a, bool b) => a && b; }}");
        Assert.IsNull(Plain(image, "Q"), "The neighbouring case is the image of the compiler.");
        Expect.Accepted(Unsupported(image, "M"), "The neighbouring case is the image of the compiler.");
        Assert.IsTrue(Run(image));
        foreach (var (changed, name, flags) in new[]
        {
            (TestAssemblies.WithFieldFlag(image, Field(image, type, "Spare"), (FieldAttributes)1), "Spare", 0x7u),
            (TestAssemblies.WithMethodFlags(image, Method(image, type, "Idle"), MethodImplAttributes.Async), "Idle", 0x2000u),
        })
        {
            Assert.AreEqual($"{type}::{name} has metadata flags the model does not know (0x{flags:X}).", Plain(changed, "Q"));
            Assert.AreEqual(Unknown($"{type}::{name}", flags), Unsupported(changed, "M"));
            // For a type argument of the base class the class itself is not found, for the others the call throws.
            var thrown = Assert.Throws<Exception>(() => Run(changed));
            Assert.IsInstanceOfType<TypeLoadException>(thrown.InnerException ?? thrown);
        }
    }

    /// <summary>An override with the same result has no such mark, and one in another class is not looked at for this one.</summary>
    [TestMethod]
    [DataRow("public class T : Source { public override Result Get() => null; public static bool Q(bool a, bool b) => a && b; }", DisplayName = "the same result")]
    [DataRow("public class Other : Source { public override Special Get() => null; } public class T : Source { public static bool Q(bool a, bool b) => a && b; }", DisplayName = "a class next to it")]
    public void UnknownFlagInAResultThatIsNotComparedDoesNotCount(string rest)
    {
        var image = Compile("public class Result { public int Spare; } public class Special : Result { } public class Source { public virtual Result Get() => null; } " + rest);
        var changed = TestAssemblies.WithFieldFlag(image, Field(image, "Result", "Spare"), (FieldAttributes)1);
        Assert.IsNull(Plain(changed, "Q"));
        Assert.IsTrue(Run(changed));
    }

    /// <summary>Every bit alone at a field and a method nobody uses. Of those that are refused here .NET 11.0.1 loads the type with some; that no compiler writes them is reason enough.</summary>
    [TestMethod]
    public void OnlyListedFlagsOfAMemberNobodyUsesAreAccepted()
    {
        var image = Compile("""
            public class Box { public int Held; public int Object; public static int Shared; public const int Constant = 3; public int Idle() => 1; public System.Threading.Tasks.Task Later() => null; public System.Threading.Tasks.ValueTask<T1> Other<T1>() => default; }
            public struct Pair { public int X; public int Odd() => 1; } public delegate int Own(int a); public enum Tone { Low }
            public class T { public static int M(int a) => new Box().Held; public static int N(Pair p) => p.X; public static int O(Own o) => 1; public static int E(Tone t) => (int)t; }
            """);
        // Public is 6, which the lowest bit makes 7.
        Fields("Box", "Object", "M", 0, 3, 6, 8, 10, 11, 13, 14, 15);
        Fields("Box", "Shared", "M", 0, 3, 6, 8, 10, 11, 13, 14, 15);
        Fields("Box", "Constant", "M", 0, 3, 5, 8, 10, 11, 13, 14);
        Fields("Tone", "Low", "E", 0, 3, 5, 8, 10, 11, 13, 14);
        Implementation("Box", "Idle", "M", 0, 1, 2, 10, 11, 12, 13, 14, 15);
        Implementation("Box", "Later", "M", 0, 1, 2, 10, 11, 12, 14, 15);
        Implementation("Box", "Other", "M", 0, 1, 2, 10, 11, 12, 14, 15);
        Implementation("Pair", "Odd", "N", 0, 1, 2, 5, 10, 11, 12, 13, 14, 15);
        foreach (var method in new[] { ".ctor", "Invoke", "BeginInvoke", "EndInvoke" })
        {
            Implementation("Own", method, "O", [.. Enumerable.Range(0, 16)]);
        }

        for (var bit = 0; bit < 16; bit++)
        {
            // Static changes the meaning of the signature.
            if (bit != 4)
            {
                var refused = bit switch { 0 => 7u, 3 or 13 or 15 => 1u << bit, _ => 0u };
                // An abstract method keeps a class from loading that is not abstract itself.
                Assert.AreEqual(refused != 0 ? Unknown("Box::Idle", refused) : bit == 10 ? "T::M needs Box, a type that may not load; that is outside the profile."
                    : bit == 12 ? "T::M needs Box, whose Idle has the name of a constructor or the mark of one, but not both in the assembly, as no compiler writes it; that is outside the profile." : null, Unsupported(TestAssemblies.WithMethodFlags(image, Method(image, "Box", "Idle"), MethodImplAttributes.IL, (MethodAttributes)(1 << bit)), "M"), $"bit {bit}");
            }
        }

        void Fields(string type, string name, string method, params int[] refused)
        {
            Expect.Accepted(Unsupported(image, method), "The neighbouring case is the image of the compiler.");
            for (var bit = 0; bit < 16; bit++)
            {
                var changed = TestAssemblies.WithFieldFlag(image, Field(image, type, name), (FieldAttributes)(1 << bit));
                // A field without Static is one of an object, and a constant needs all three of its flags.
                var flags = bit == 0 ? 7 : bit == 4 && name is "Constant" or "Low" ? 0x8040 : 1 << bit;
                if (bit == 4 && name == "Object")
                {
                    Expect.Accepted(Unsupported(changed, method), "A static field is one that nobody uses as well.");
                }
                else if (bit == 6 && name == "Low")
                {
                    Assert.AreEqual("T::E needs Tone, whose Low is neither a constant nor the number of an enum in the assembly, as no compiler writes it; that is outside the profile.", Unsupported(changed, method));
                }
                else if (bit is 6 or 15 && name is "Constant" or "Low")
                {
                    // The flag was there and is gone. A static field needs neither, and .NET 11.0.1 loads the type.
                    Expect.Accepted(Unsupported(changed, method), $"{type}::{name} bit {bit}");
                }
                else
                {
                    Assert.AreEqual(refused.Contains(bit) || flags == 0x8040 ? Unknown($"{type}::{name}", (uint)flags) : null, Unsupported(changed, method), $"{type}::{name} bit {bit}");
                }
            }
        }

        void Implementation(string type, string name, string method, params int[] refused)
        {
            for (var bit = 0; bit < 16; bit++)
            {
                var own = type == "Own" ? MethodImplAttributes.Runtime : MethodImplAttributes.IL;
                Assert.AreEqual(refused.Contains(bit) ? Unknown($"{type}::{name}", 1u << bit) : null,
                    Unsupported(TestAssemblies.WithMethodFlags(image, Method(image, type, name), own ^ (MethodImplAttributes)(1 << bit)), method), $"{type}::{name} bit {bit}");
            }
        }
    }

    /// <summary>What C# writes into a class next to the method: all of it has flags, and none keeps a rule from being proven.</summary>
    [TestMethod]
    public void MembersOfEveryKindNextToTheMethodAreAccepted()
    {
        var image = Compile("""
            using System.Runtime.CompilerServices; using System.Runtime.InteropServices; using System.Threading.Tasks;
            public abstract class Low { protected abstract int Must(); protected internal virtual int Can() => 1; private protected int Kept; ~Low() { } }
            public partial class T : Low, IDisposable
            {
                public int A; public readonly int B; [NonSerialized] public int C; [MarshalAs(UnmanagedType.Bool)] public bool D; public volatile int E; [ThreadStatic] static int F;
                const int G = 1; const string H = "x"; const string I = null; const decimal J = 1.5m; static readonly byte[] K = { 1, 2, 3, 4, 5, 6, 7, 8, 9 }; static ReadOnlySpan<byte> L => new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9 };
                public event Action Changed; public int P { get; private set; } public int this[int i] => i; public static T operator +(T a, T b) => a;
                [DllImport("none")] static extern int Native(int a); [System.Security.SuppressUnmanagedCodeSecurity, DllImport("none", PreserveSig = false)] static extern int Quiet(int a);
                [MethodImpl(MethodImplOptions.Synchronized)] void Locked() { } [MethodImpl(MethodImplOptions.AggressiveInlining)] void Fast() { } [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.NoOptimization)] void Slow() { }
                async Task<int> Later() { await Task.Yield(); return 1; } System.Collections.Generic.IEnumerable<int> Each() { yield return 1; } unsafe struct Raw { public fixed int Data[4]; }
                protected sealed override int Must() => 2; protected internal override int Can() => 3; void IDisposable.Dispose() { } TItem Any<TItem>(TItem x) where TItem : Low, new() => x; enum Tone : byte { One } delegate void Handler(ref int a);
                public static int M(T c) => c.A;
                public static bool Q(int a) => a == 7;
                public static int S(int a) => a switch { 1 => 2, 2 => 5, _ => throw new InvalidOperationException() };
            }
            """);
        Expect.Accepted(Unsupported(image, "M"));
        Expect.Accepted(Unsupported(image, "S"));
        Assert.IsNull(Plain(image, "Q"));
    }

    /// <summary>C# puts the data of an array into the class in which it also writes the method that throws for a <c>switch</c> without an answer.</summary>
    [TestMethod]
    public void DataInTheFileNextToTheMethodIsAccepted()
    {
        var image = Compile("public class T { static readonly int[] K = { 1, 2, 3, 4, 5, 6, 7, 8, 9 }; public static int M(int a) => a switch { 1 => 2, 2 => 3 }; }");
        using (var pe = new PEReader(new MemoryStream(image, writable: false)))
        {
            var md = pe.GetMetadataReader();
            var data = md.GetTypeDefinition(Type(md, "<PrivateImplementationDetails>"));
            Assert.IsTrue(data.GetFields().Any(f => (md.GetFieldDefinition(f).Attributes & FieldAttributes.HasFieldRVA) != 0) && data.GetMethods().Count > 0);
        }

        var reason = Unsupported(image, "M");
        Assert.IsFalse(reason?.Contains("flags", StringComparison.Ordinal) ?? false, reason);
    }

    /// <summary>The mark of COM at an interface has a meaning for the runtime, but the type loads as any other. Under a method it is not known.</summary>
    [TestMethod]
    public void InterfaceOfComNextToAConstantIsAccepted()
    {
        var image = Compile("""
            [System.Runtime.InteropServices.ComImport, System.Runtime.InteropServices.Guid("6D5140C1-7436-11CE-8034-00AA006009FA")] public interface ICom { }
            public class K : ICom { public static readonly int F = 7; } public class T { public static int M(int a) => K.F; }
            """);
        Expect.Accepted(Unsupported(image, "M"));
        Assert.AreEqual("T::M uses the static field K::F; outside the profile is every static field but a readonly one with a constant or a new object: its type needs ICom, a type that may not load.",
            Unsupported(TestAssemblies.WithTypeFlag(image, "ICom", TypeAttributes.WindowsRuntime), "M"));
        // Without a GUID, and at a class, the runtime throws.
        var plain = Compile("public interface ICom { } public class K : ICom { public static readonly int F = 7; } public class T { public static int M(int a) => K.F; }");
        Expect.Accepted(Unsupported(plain, "M"));
        Assert.AreEqual("T::M uses the static field K::F; outside the profile is every static field but a readonly one with a constant or a new object: its type needs ICom, a type that may not load.",
            Unsupported(TestAssemblies.WithTypeFlag(plain, "ICom", TypeAttributes.Import), "M"));
    }

    [TestMethod]
    public void TypeOfComThatIsOnlyLoadedNeedsAGuid()
    {
        const string rest = "public class Low<TItem> { } public class Box : Low<int>, ICom { public int Held; } public class T { public static int M(Box b) => b.Held; }";
        var image = Compile("[System.Runtime.InteropServices.ComImport, System.Runtime.InteropServices.Guid(\"6D5140C1-7436-11CE-8034-00AA006009FA\")] public interface ICom { } " + rest);
        Expect.Accepted(Unsupported(image, "M"));
        Assert.AreEqual(Unknown("Low`1", 0x1000), Unsupported(TestAssemblies.WithTypeFlag(image, "Low`1", TypeAttributes.Import), "M"));
        Assert.AreEqual(Unknown("ICom", 0x1000), Unsupported(TestAssemblies.WithTypeFlag(Compile("public interface ICom { } " + rest), "ICom", TypeAttributes.Import), "M"));
    }

    private static string Unknown(string name, uint flags) => $"{name} has metadata flags the model does not know (0x{flags:X}); that is outside the profile.";

    private static byte[] Compile(string source) => TestAssemblies.Compile("Flags", "using System;\n" + source);

    private static string? Unsupported(byte[] image, string method) => ProgramExtractor.Extract(image, Method(image, "T", method), []).Unsupported;

    private static string? Plain(byte[] image, string method) => CilExtractor.Extract(image, Method(image, "T", method)).Extraction!.Decoding.Reason;

    private static bool Run(byte[] image) => (bool)Assembly.Load(image).GetType("T", throwOnError: true)!.GetMethod("Q")!.Invoke(null, [true, true])!;

    private static TypeDefinitionHandle Type(MetadataReader md, string type) => md.TypeDefinitions.Single(t => md.GetString(md.GetTypeDefinition(t).Name) == type);

    private static int Method(byte[] image, string type, string method) => Row(image, md => md.GetTypeDefinition(Type(md, type)).GetMethods().Single(m => md.GetString(md.GetMethodDefinition(m).Name) == method));

    private static int Field(byte[] image, string type, string name) => Row(image, md => md.GetTypeDefinition(Type(md, type)).GetFields().Single(f => md.GetString(md.GetFieldDefinition(f).Name) == name));

    private static int Row(byte[] image, Func<MetadataReader, EntityHandle> handle)
    {
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        return MetadataTokens.GetToken(handle(pe.GetMetadataReader()));
    }
}
