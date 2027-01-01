namespace Selvage.Tests;

[TestClass]
public sealed partial class CilExtractorTests
{
    private const string Source = """
        namespace N
        {
            public static class T
            {
                public static long Sub(long a, long b) => checked(a - b);
                public static int Loop(int n) { var s = 0; for (var i = 0; i < n; i++) s += i; return s; }
                public static int Guarded(int a) { try { return checked(a + 1); } catch (System.OverflowException) { return 0; } }
                public static int Calls(int a) => System.Math.Abs(a);
            }

            public abstract class A
            {
                public abstract int M();
            }
        }
        """;

    private static readonly byte[] Image = TestAssemblies.Compile("Extract", Source);

    private static int Token(string type, string method) => Token(Image, type, method);

    private static int Token(byte[] image, string type, string method)
    {
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        var md = pe.GetMetadataReader();
        var handle = md.TypeDefinitions.Select(md.GetTypeDefinition)
            .Single(t => md.GetString(t.Name) == type)
            .GetMethods().Single(m => md.GetString(md.GetMethodDefinition(m).Name) == method);
        return MetadataTokens.GetToken(handle);
    }

    [TestMethod]
    public void ExtractsTheRawBodyAndDecodesIt()
    {
        var (extraction, reason) = CilExtractor.Extract(Image, Token("T", "Sub"));

        Assert.IsNull(reason);
        Assert.IsNotNull(extraction);
        CollectionAssert.AreEqual(new byte[] { 0x12, 0x02, 0x03, 0xDA, 0x2A }, extraction.Body);
        Assert.AreEqual(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Image)), extraction.AssemblySha256);
        Assert.AreEqual(Token("T", "Sub"), extraction.MethodToken);
        Assert.IsNull(extraction.Decoding.Reason);
        Assert.AreEqual(8, extraction.Decoding.Method!.MaxStack);
        CollectionAssert.AreEqual(
            new[] { new CilInstruction(0, CilOp.Ldarg, 0, 1), new CilInstruction(1, CilOp.Ldarg, 1, 2), new CilInstruction(2, CilOp.SubOvf, 0, 3), new CilInstruction(3, CilOp.Ret, 0, 4) },
            extraction.Decoding.Method.Code.ToArray());
    }

    [TestMethod]
    [DataRow("static T() { if (System.Environment.ProcessId < 0) throw new System.Exception(); }", "", "The type has a static constructor; it runs before the method and can throw.", DisplayName = "static constructor")]
    [DataRow("", "static class I { [System.Runtime.CompilerServices.ModuleInitializer] internal static void Run() { } }", "The assembly has a module initializer; it runs before the method and can throw.", DisplayName = "module initializer")]
    [DataRow("static readonly int Field = int.Parse(\"1\");", "", null, DisplayName = "field initialiser: beforefieldinit, runs only for a field access")]
    [DataRow("", "static class Other { static Other() { } }", null, DisplayName = "static constructor of another type")]
    public void CodeThatRunsBeforeTheMethodPreventsTheProof(string member, string type, string? reason)
    {
        var image = TestAssemblies.Compile("Before", $"public static class T {{ {member} public static int Id(int a) => a; }} {type}");

        var (extraction, unreadable) = CilExtractor.Extract(image, Token(image, "T", "Id"));

        Assert.IsNull(unreadable);
        Assert.AreEqual(reason, extraction!.Decoding.Reason);
        Assert.AreEqual(reason is null, extraction.Decoding.Method is not null);
    }

    [TestMethod]
    [DataRow(MethodImplAttributes.IL, (MethodAttributes)0, true)]
    [DataRow(MethodImplAttributes.NoInlining | MethodImplAttributes.NoOptimization, (MethodAttributes)0, true)]
    [DataRow(MethodImplAttributes.AggressiveInlining | MethodImplAttributes.AggressiveOptimization, (MethodAttributes)0, true)]
    [DataRow(MethodImplAttributes.Synchronized, (MethodAttributes)0, false, DisplayName = "a lock around the body")]
    [DataRow(MethodImplAttributes.Synchronized | MethodImplAttributes.NoInlining, (MethodAttributes)0, false)]
    [DataRow((MethodImplAttributes)0x2000, (MethodAttributes)0, false, DisplayName = "runtime async")]
    [DataRow(MethodImplAttributes.PreserveSig, (MethodAttributes)0, false)]
    [DataRow(MethodImplAttributes.InternalCall, (MethodAttributes)0, false)]
    [DataRow(MethodImplAttributes.Runtime, (MethodAttributes)0, false)]
    [DataRow(MethodImplAttributes.Native | MethodImplAttributes.Unmanaged, (MethodAttributes)0, false)]
    [DataRow((MethodImplAttributes)0x8000, (MethodAttributes)0, false, DisplayName = "flag without a meaning")]
    [DataRow(MethodImplAttributes.IL, MethodAttributes.PinvokeImpl, false, DisplayName = "native import that also has IL")]
    public void OnlyAMethodThatRunsNothingButItsIlIsInsideTheProfile(MethodImplAttributes implementation, MethodAttributes added, bool inside)
    {
        var token = Token("T", "Sub");
        var image = TestAssemblies.WithMethodFlags(Image, token, implementation, added);

        var (extraction, unreadable) = CilExtractor.Extract(image, token);
        var program = ProgramExtractor.Extract(image, token, []);

        Assert.IsNull(unreadable);
        Assert.AreEqual(inside, extraction!.Decoding.Method is not null);
        Assert.AreEqual(inside ? null : "The method is synchronized or has another special form; the runtime does more than its IL says.", extraction.Decoding.Reason);
        Assert.AreEqual(inside, program.Image is not null, "Both extractors draw the same line.");
        Assert.AreEqual(inside ? null : "N.T::Sub is generic, synchronized or has another special form; that is outside the profile.", program.Unsupported);
    }

    [TestMethod]
    public void MethodAddressOutsideTheFileIsAReasonNotACrash()
    {
        int address;
        using (var pe = new PEReader(new MemoryStream(Image, writable: false)))
        {
            address = pe.GetMetadataReader().GetMethodDefinition(MetadataTokens.MethodDefinitionHandle(Token("T", "Sub") & 0xFFFFFF)).RelativeVirtualAddress;
        }

        var broken = Image.ToArray();
        BitConverter.GetBytes(address | int.MinValue).CopyTo(broken, broken.AsSpan().IndexOf(BitConverter.GetBytes(address)));

        var (extraction, reason) = CilExtractor.Extract(broken, Token("T", "Sub"));

        Assert.IsNull(extraction);
        AssertNoBody(reason!, broken, Token("T", "Sub"));
        StringAssert.StartsWith(reason, "The file is not a readable .NET assembly: ");
    }

    [TestMethod]
    public void WritesTheExtractedSectionWithBytesMethodAndDecodingTheorem()
    {
        var (extraction, _) = CilExtractor.Extract(Image, Token("T", "Sub"));

        var text = ExtractedText.Section(extraction!, "System.Int64 N.T::Sub(System.Int64,System.Int64)");

        StringAssert.StartsWith(text, "namespace Extracted\n");
        Assert.DoesNotContain(extraction!.AssemblySha256, text, "The proof does not depend on the rest of the DLL.");
        Assert.DoesNotContain("0x06", text, "Nor on where the method stands in it.");
        StringAssert.Contains(text, "def signature : String := \"System.Int64 N.T::Sub(System.Int64,System.Int64)\"\n");
        StringAssert.Contains(text, "def body : List Nat := [0x12, 0x02, 0x03, 0xDA, 0x2A]\n");
        StringAssert.Contains(text, "  maxStack := 8\n  code := [(0, .ldarg 0, 1),\n    (1, .ldarg 1, 2),\n    (2, .binop .subOvf, 3),\n    (3, .ret, 4)]\n");
        StringAssert.Contains(text, "theorem decoded : Selvage.Cil.decode body = some method := by decide +kernel\n");
        StringAssert.Contains(text, "def bound : Nat := 4\n");
        StringAssert.EndsWith(text, "end Extracted\n");
    }

    [TestMethod]
    public void QuotesTheSignatureForLean()
    {
        var (extraction, _) = CilExtractor.Extract(Image, Token("T", "Sub"));

        StringAssert.Contains(ExtractedText.Section(extraction!, "a\"b\\c\nd"), "def signature : String := \"a\\\"b\\\\c\\nd\"\n");
    }

    [TestMethod]
    public void RefusesToWriteABodyOutsideTheProfile()
    {
        var (extraction, _) = CilExtractor.Extract(Image, Token("T", "Calls"));

        var e = Assert.ThrowsExactly<ArgumentException>(() => ExtractedText.Section(extraction!, "s"));
        StringAssert.Contains(e.Message, "outside the profile");
    }

    [TestMethod]
    public void LocalsExceptionHandlersAndCallsAreOutsideTheProfile()
    {
        StringAssert.Contains(CilExtractor.Extract(Image, Token("T", "Loop")).Extraction!.Decoding.Reason, "local variables");
        StringAssert.Contains(CilExtractor.Extract(Image, Token("T", "Guarded")).Extraction!.Decoding.Reason, "further sections");
        StringAssert.Contains(CilExtractor.Extract(Image, Token("T", "Calls")).Extraction!.Decoding.Reason, "The opcode 0x28 at IL offset 1 is outside the profile.");
    }

    [TestMethod]
    public void MethodWithoutBodyIsRejected()
        => AssertNoBody("The method has no body.", Image, Token("A", "M"));

    /// <summary>The short question and the whole extraction give the same reason.</summary>
    private static void AssertNoBody(string reason, byte[] image, int token)
    {
        using var read = new AssemblyImage(image);
        Assert.AreEqual(reason, CilExtractor.Extract(read, token).Reason);
        Assert.AreEqual(reason, CilExtractor.WhyNoBody(read, token));
    }

    /// <summary>Damage elsewhere in the DLL is no matter of the body. Who asks only for that has to look at the answer of the extraction as well.</summary>
    // issue 497
    [TestMethod]
    public void TheQuestionForTheBodyDoesNotGoThroughTheWholeDll()
    {
        using var image = new AssemblyImage(TestAssemblies.WithRow(Image, TableIndex.MemberRef, 1, 2, _ => 0xFFF0));

        Assert.IsNull(CilExtractor.WhyNoBody(image, Token("T", "Sub")));
        StringAssert.StartsWith(CilExtractor.Extract(image, Token("T", "Sub")).Reason, "The file is not a readable .NET assembly: ");
        Assert.ThrowsExactly<ArgumentNullException>(() => CilExtractor.WhyNoBody(null!, 0x06000001));
    }

    [TestMethod]
    [DataRow(0x02000001, "0x02000001 is not the token of a method definition.")]
    [DataRow(0x06000000, "0x06000000 is not the token of a method definition.")]
    [DataRow(0x06FFFFFF, "The assembly has no method definition 0x06FFFFFF.")]
    public void TokenThatNamesNoMethodIsRejected(int token, string reason)
        => AssertNoBody(reason, Image, token);

    [TestMethod]
    public void FileWithoutMetadataIsRejected()
    {
        AssertNoBody("The file contains no .NET metadata.", TestAssemblies.NativeImage(), 0x06000001);
        StringAssert.StartsWith(CilExtractor.Extract([1, 2, 3], 0x06000001).Reason, "The file is not a readable .NET assembly: ");
        Assert.ThrowsExactly<ArgumentNullException>(() => CilExtractor.Extract(null!, 0x06000001));
    }

    [TestMethod]
    public void BodyThatDoesNotFitIntoItsSectionIsRejected()
    {
        // The tiny header of Sub announces 4 bytes of code; a header announcing more than the section holds is cut off.
        var image = (byte[])Image.Clone();
        var offset = BodyOffset(image, Token("T", "Sub"));
        image[offset] = 0xFE; // tiny header with 63 bytes of code
        Assert.IsNull(CilExtractor.Extract(image, Token("T", "Sub")).Reason, "63 bytes are still inside the section.");
        image[offset] = 0x03; // fat header that claims a size of zero words
        image[offset + 1] = 0x00;
        AssertNoBody("The method body does not fit into its section.", image, Token("T", "Sub"));
        image[offset] = 0x01; // neither tiny nor fat
        AssertNoBody("The method body does not fit into its section.", image, Token("T", "Sub"));
    }

    private static int BodyOffset(byte[] image, int token)
    {
        using var pe = new PEReader(new MemoryStream(image, writable: false));
        var rva = pe.GetMetadataReader().GetMethodDefinition(MetadataTokens.MethodDefinitionHandle(token & 0xFFFFFF)).RelativeVirtualAddress;
        var section = pe.PEHeaders.SectionHeaders.Single(s => rva >= s.VirtualAddress && rva < s.VirtualAddress + s.VirtualSize);
        return rva - section.VirtualAddress + section.PointerToRawData;
    }

    [TestMethod]
    public void FatHeaderWithoutSectionsAndLocalsIsDecoded()
    {
        var decoding = CilDecoder.Decode([0x13, 0x30, 0x02, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x2A]);

        Assert.IsNull(decoding.Reason);
        Assert.AreEqual(2, decoding.Method!.MaxStack);
        CollectionAssert.AreEqual(new[] { new CilInstruction(0, CilOp.Ret, 0, 1) }, decoding.Method.Code.ToArray());
    }

    [TestMethod]
    [DataRow(new byte[0], "The method body is empty.")]
    [DataRow(new byte[] { 0x01, 0x2A }, "The method header is neither tiny nor a fat one of three words.")]
    [DataRow(new byte[] { 0x0A, 0x2A }, "The tiny header names 2 bytes of code, the body has 1.")]
    [DataRow(new byte[] { 0x13, 0x30, 0x02, 0x00 }, "The method header is neither tiny nor a fat one of three words.")]
    [DataRow(new byte[] { 0x13, 0x40, 0x02, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x2A }, "The method header is neither tiny nor a fat one of three words.")]
    [DataRow(new byte[] { 0x1B, 0x30, 0x02, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x2A }, "The table of exception handlers is cut off.")]
    [DataRow(new byte[] { 0x1B, 0x30, 0x02, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x2A, 0, 0, 0, 0x01, 0x04, 0, 0 }, "The method has further sections (exception handlers); they are outside the profile.", DisplayName = "a table without an entry")]
    [DataRow(new byte[] { 0x17, 0x30, 0x02, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x2A }, "The method header has a flag that ECMA-335 does not know.")]
    [DataRow(new byte[] { 0x13, 0x30, 0x02, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x11, 0x2A }, "The method has local variables; they are outside the profile.")]
    [DataRow(new byte[] { 0x13, 0x30, 0x02, 0x00, 0x02, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x2A }, "The fat header names 2 bytes of code, the body has 1.")]
    [DataRow(new byte[] { 0x06, 0x06 }, "The opcode 0x06 at IL offset 0 is outside the profile.")]
    [DataRow(new byte[] { 0x06, 0xFE }, "The opcode 0xFE at IL offset 0 is outside the profile.")]
    [DataRow(new byte[] { 0x0A, 0xFE, 0x03 }, "The opcode 0xFE03 at IL offset 0 is outside the profile.")]
    [DataRow(new byte[] { 0x06, 0x1F }, "The operand of 'ldc.i4.s' at IL offset 0 is cut off.")]
    [DataRow(new byte[] { 0x0A, 0x2B, 0xFC }, "The branch at IL offset 0 jumps before the start of the method.")]
    [DataRow(new byte[] { 0x16, 0x38, 0x00, 0x00, 0x00, 0x80 }, "The branch at IL offset 0 jumps before the start of the method.")]
    public void BodyOutsideTheProfileNamesTheReason(byte[] body, string reason)
    {
        var decoding = CilDecoder.Decode(body);

        Assert.IsNull(decoding.Method);
        Assert.AreEqual(reason, decoding.Reason);
    }

    [TestMethod]
    public void OperandsAreDecodedWithSignAndWidth()
    {
        // ldarg.s 4; ldc.i4.s -2; ldc.i4 -100000; ldc.i8 long.MinValue; ldc.i4.m1; br.s +0; brtrue -12 (back to 0); ret
        byte[] il = [0x0E, 0x04, 0x1F, 0xFE, 0x20, 0x60, 0x79, 0xFE, 0xFF, 0x21, 0, 0, 0, 0, 0, 0, 0, 0x80, 0x15, 0x2B, 0x00, 0x3A, 0xE6, 0xFF, 0xFF, 0xFF, 0x2A];
        var decoding = CilDecoder.Decode([(byte)((il.Length << 2) | 2), .. il]);

        Assert.IsNull(decoding.Reason);
        CollectionAssert.AreEqual(new[]
        {
            new CilInstruction(0, CilOp.Ldarg, 4, 2),
            new CilInstruction(2, CilOp.LdcI4, -2, 4),
            new CilInstruction(4, CilOp.LdcI4, -100000, 9),
            new CilInstruction(9, CilOp.LdcI8, long.MinValue, 18),
            new CilInstruction(18, CilOp.LdcI4, -1, 19),
            new CilInstruction(19, CilOp.Br, 21, 21),
            new CilInstruction(21, CilOp.Brtrue, 0, 26),
            new CilInstruction(26, CilOp.Ret, 0, 27),
        }, decoding.Method!.Code.ToArray());
    }

    [TestMethod]
    [DataRow(CilOp.Nop, 0, ".nop")]
    [DataRow(CilOp.Ldarg, 3, ".ldarg 3")]
    [DataRow(CilOp.LdcI4, 7, ".ldcI4 (7 : BitVec 32)")]
    [DataRow(CilOp.LdcI4, -1, ".ldcI4 (BitVec.ofInt 32 (-1))")]
    [DataRow(CilOp.LdcI8, 1000000, ".ldcI8 (1000000 : BitVec 64)")]
    [DataRow(CilOp.LdcI8, long.MinValue, ".ldcI8 (BitVec.ofInt 64 (-9223372036854775808))")]
    [DataRow(CilOp.Dup, 0, ".dup")]
    [DataRow(CilOp.Pop, 0, ".pop")]
    [DataRow(CilOp.ConvI8, 0, ".convI8")]
    [DataRow(CilOp.Add, 0, ".binop .add")]
    [DataRow(CilOp.Sub, 0, ".binop .sub")]
    [DataRow(CilOp.Mul, 0, ".binop .mul")]
    [DataRow(CilOp.AddOvf, 0, ".binop .addOvf")]
    [DataRow(CilOp.SubOvf, 0, ".binop .subOvf")]
    [DataRow(CilOp.MulOvf, 0, ".binop .mulOvf")]
    [DataRow(CilOp.And, 0, ".binop .and")]
    [DataRow(CilOp.Or, 0, ".binop .or")]
    [DataRow(CilOp.Xor, 0, ".binop .xor")]
    [DataRow(CilOp.Ceq, 0, ".binop .ceq")]
    [DataRow(CilOp.Cgt, 0, ".binop .cgt")]
    [DataRow(CilOp.Clt, 0, ".binop .clt")]
    [DataRow(CilOp.Br, 9, ".br 9")]
    [DataRow(CilOp.Brfalse, 9, ".brfalse 9")]
    [DataRow(CilOp.Brtrue, 9, ".brtrue 9")]
    [DataRow(CilOp.Beq, 9, ".bcmp .eq 9")]
    [DataRow(CilOp.Bne, 9, ".bcmp .ne 9")]
    [DataRow(CilOp.Bge, 9, ".bcmp .ge 9")]
    [DataRow(CilOp.Bgt, 9, ".bcmp .gt 9")]
    [DataRow(CilOp.Ble, 9, ".bcmp .le 9")]
    [DataRow(CilOp.Blt, 9, ".bcmp .lt 9")]
    [DataRow(CilOp.Ret, 0, ".ret")]
    public void InstructionIsWrittenInLeanSyntax(CilOp op, long operand, string lean)
        => Assert.AreEqual(lean, ExtractedText.Instruction(new CilInstruction(0, op, operand, 1)));

    [TestMethod]
    public void EveryOperationIsWritten()
    {
        var written = Enum.GetValues<CilOp>().Select(op => ExtractedText.Instruction(new CilInstruction(0, op, 0, 1))).ToList();

        Assert.AreEqual(written.Count, written.Distinct(StringComparer.Ordinal).Count(), "Two operations are written alike.");
        CollectionAssert.IsSubsetOf(Enum.GetValues<CilOp>(), CilDecoder.Opcodes.Select(o => o.Op).Distinct().ToArray(), "An operation has no opcode.");
    }

    /// <summary>The opcode table agrees with the one of the runtime in value, name and operand size.</summary>
    [TestMethod]
    public void OpcodeTableMatchesTheRuntime()
    {
        var runtime = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Select(f => (OpCode)f.GetValue(null)!)
            .ToDictionary(o => (int)(ushort)o.Value);

        foreach (var (code, name, _, _, operand) in CilDecoder.Opcodes)
        {
            Assert.IsTrue(runtime.TryGetValue(code, out var known), $"0x{code:X} is no opcode of the runtime.");
            Assert.AreEqual(known.Name, name, $"Name of 0x{code:X}");
            Assert.AreEqual(known.Size, code > 0xFF ? 2 : 1, $"Size of 0x{code:X}");
            var expected = known.OperandType switch
            {
                OperandType.InlineNone => CilOperand.None,
                OperandType.ShortInlineI => CilOperand.Int8,
                OperandType.ShortInlineVar => CilOperand.UInt8,
                OperandType.InlineI => CilOperand.Int32,
                OperandType.InlineI8 => CilOperand.Int64,
                OperandType.ShortInlineBrTarget => CilOperand.ShortBranch,
                OperandType.InlineBrTarget => CilOperand.LongBranch,
                _ => (CilOperand)(-1),
            };
            Assert.AreEqual(expected, operand, $"Operand of {name}");
        }
    }

    [GeneratedRegex(@"^\s*\|\s*0x([0-9A-F]{2})(?: :: 0x([0-9A-F]{2}))? :: ", RegexOptions.Multiline)]
    private static partial Regex LeanOpcode();

    /// <summary>The Lean decoder, which the proof rests on, knows exactly the opcodes of this table.</summary>
    [TestMethod]
    public void LeanDecoderKnowsExactlyTheseOpcodes()
    {
        var lean = File.ReadAllText(Path.Combine(Repo.Root, "proofs", "Selvage", "Cil", "Decode.lean"));
        var codes = LeanOpcode().Matches(lean)
            .Select(m => m.Groups[2].Success ? Convert.ToInt32(m.Groups[1].Value + m.Groups[2].Value, 16) : Convert.ToInt32(m.Groups[1].Value, 16))
            .ToList();

        Assert.AreEqual(codes.Count, codes.Distinct().Count(), "The Lean decoder lists an opcode twice.");
        CollectionAssert.AreEquivalent(CilDecoder.Opcodes.Select(o => o.Code).ToList(), codes);
    }

    /// <summary>The runtime goes by the name of the attribute; one that the assembly declares itself counts as well.</summary>
    [TestMethod]
    [DataRow("System.Runtime.InteropServices", false)]
    [DataRow("Other", true)]
    public void MethodForCallersFromNativeCodeIsRefused(string space, bool inside)
    {
        var image = TestAssemblies.Compile("Native", $"namespace {space} {{ class UnmanagedCallersOnlyAttribute(string s) : System.Attribute {{ public string S => s; }} }} public static class T {{ [{space}.UnmanagedCallersOnly(\"x\")] public static int M(int a) => a; }}");
        using var pe = new PEReader(new MemoryStream(image));
        var md = pe.GetMetadataReader();
        var token = MetadataTokens.GetToken(md.MethodDefinitions.Single(m => md.StringComparer.Equals(md.GetMethodDefinition(m).Name, "M")));
        Assert.AreEqual(inside ? null : "The method is synchronized or has another special form; the runtime does more than its IL says.", CilExtractor.Extract(image, token).Extraction!.Decoding.Reason);
    }

    /// <summary>Also a method on numbers alone runs only if the type around it loads.</summary>
    [TestMethod]
    [DataRow("static Mixed Held;", "The type of the method needs Mixed, a type that may not load.")]
    [DataRow("static Plain Held;", null)]
    public void MethodInATypeThatMayNotLoadIsRefused(string field, string? reason)
    {
        var image = TestAssemblies.Compile("Held", $"using System.Runtime.InteropServices; [StructLayout(LayoutKind.Explicit)] public struct Mixed {{ [FieldOffset(0)] public object O; [FieldOffset(0)] public int I; }} public struct Plain {{ public object O; public int I; }} public static class T {{ {field} public static int Id(int a) => a; }}");
        Assert.AreEqual(reason, CilExtractor.Extract(image, Token(image, "T", "Id")).Extraction!.Decoding.Reason);
    }

    /// <summary>What a type derived from another <c>System.ValueType</c> is, nobody knows here (A13).</summary>
    [TestMethod]
    public void MethodInATypeWithAStructOfAnotherCoreLibraryIsRefused()
    {
        var image = TestAssemblies.Compile("Held", "public struct Plain { public int I; } public static class T { static Plain Held; public static int Id(int a) => a; }");
        Assert.IsNull(CilExtractor.Extract(image, Token(image, "T", "Id")).Extraction!.Decoding.Reason);
        Assert.AreEqual("Plain derives from System.ValueType, which is not that of the core library; that is outside the profile.",
            CilExtractor.Extract(TestAssemblies.WithReference(image, "System.Private.CoreLib", version: "9.0.0.0"), Token(image, "T", "Id")).Extraction!.Decoding.Reason);
        Assert.AreEqual("The type of the method needs System.Object, but System.Private.CoreLib has the version 11.0.0.0 in .NET and not 99.0.0.0.",
            CilExtractor.Extract(TestAssemblies.WithReference(image, "System.Private.CoreLib", version: "99.0.0.0"), Token(image, "T", "Id")).Extraction!.Decoding.Reason);
    }
}
