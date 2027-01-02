namespace Selvage.E2E.Tests;

/// <summary>Rules that say when a method throws (<c>Spec.Throws</c>), with the real prover.</summary>
[TestClass]
public sealed class ExceptionRuleTests
{
    private static async Task<(CliResult Run, IReadOnlyDictionary<string, RuleResult> Results, Fixture Fixture, string Out)> VerifyAsync(string methods)
    {
        var fixture = Fixture.Create("Guards", $$"""
            using System;
            using Selvage;

            namespace Guards;

            public sealed class Account
            {
                private long _balance;

                public Account(long balance) => _balance = balance;

                [Verify] public void Withdraw(long amount)
                {
                    Spec.Throws<ArgumentOutOfRangeException>(amount <= 0L);
                    Spec.Throws<InvalidOperationException>(amount > 0L && amount > _balance);
                    Spec.Ensures(() => _balance == Spec.Old(_balance) - amount);
                    if (amount <= 0L) throw new ArgumentOutOfRangeException(nameof(amount), "not positive");
                    if (amount > _balance) throw new InvalidOperationException("too little");
                    _balance -= amount;
                }

                public long Balance => _balance;
            }

            public static class Rules
            {
            {{methods}}
            }
            """);
        var outDir = fixture.NewOut();
        var run = await fixture.RunAsync("verify", outDir, "--format", "msbuild");
        return (run, E2E.ReadResult(outDir).Results.ToDictionary(r => r.Title!, StringComparer.Ordinal), fixture, outDir);
    }

    [TestMethod]
    public async Task GuardsOverflowDivisionAndNullAreProven()
    {
        var (run, results, _, _) = await VerifyAsync("""
                [Verify] public static int Guard(int a)
                {
                    Spec.Throws<ArgumentOutOfRangeException>(a < 0);
                    Spec.Ensures((int r) => r == a);
                    if (a < 0) throw new ArgumentOutOfRangeException(nameof(a));
                    return a;
                }

                [Verify] public static int Next(int a) { Spec.Throws<OverflowException>(a == int.MaxValue); Spec.Ensures((int r) => r > a); return checked(a + 1); }

                [Verify] public static int Share(int total, int parts)
                {
                    Spec.Throws<DivideByZeroException>(parts == 0);
                    Spec.Throws<OverflowException>(total == int.MinValue && parts == -1);
                    return total / parts;
                }

                [Verify] public static long Read(Account account)
                {
                    Spec.Throws<NullReferenceException>(account == null);
                    Spec.Ensures((long r) => r == account.Balance);
                    return account.Balance;
                }

                [Verify] public static byte Small(byte a) { Spec.Throws<ArgumentException>(a > 9); Spec.Ensures((byte r) => r == a); if (a > 9) throw new ArgumentException("no digit"); return a; }

                private static void Positive(int a) { if (a <= 0) throw new ArgumentOutOfRangeException(nameof(a)); }

                [Verify] public static int Called(int a) { Spec.Throws<ArgumentOutOfRangeException>(a <= 0); Spec.Ensures((int r) => r == a); Positive(a); return a; }

                [Verify] public static int Never(int a) { Spec.Requires(a > 5); Spec.Throws<NotSupportedException>(true); throw new NotSupportedException(); }
            """);

        Assert.AreEqual(0, run.ExitCode, run.ToString());
        Assert.HasCount(8, results);
        Assert.IsTrue(results.Values.All(r => r.Status == ResultStatus.Proven), run.ToString());
        StringAssert.Contains(results["Guard"].Statement, ".contract.Throwing");
        Assert.DoesNotContain("SEL5002", run.Out, "Next and Share do overflow.");
    }

    [TestMethod]
    public async Task EveryDeviationFromTheNamedExceptionIsRefutedAtItsClause()
    {
        var (run, results, _, _) = await VerifyAsync("""
                [Verify] public static int Missing(int a) { Spec.Throws<ArgumentOutOfRangeException>(a < 0); Spec.Ensures((int r) => r == a); return a; }
                [Verify] public static int Always(int a) { Spec.Throws<ArgumentException>(a < 0); Spec.Ensures((int r) => r == a); throw new ArgumentException("x"); }
                [Verify] public static int Derived(int a) { Spec.Throws<ArgumentException>(a < 0); Spec.Ensures((int r) => r == a); if (a < 0) throw new ArgumentOutOfRangeException(); return a; }
                [Verify] public static int Edge(int a) { Spec.Throws<ArgumentException>(a <= 0); Spec.Ensures((int r) => r == a); if (a < 0) throw new ArgumentException("x"); return a; }
                [Verify] public static int Both(int a) { Spec.Throws<ArgumentException>(a < 0); Spec.Throws<FormatException>(a < 5); if (a < 0) throw new ArgumentException("x"); return a < 5 ? throw new FormatException() : a; }
                [Verify] public static int Clause(int a) { Spec.Throws<OverflowException>(checked(a + 1) < a); return a; }
                [Verify] public static long Unguarded(Account account) { Spec.Throws<ArgumentNullException>(account == null); return account.Balance; }
            """);

        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        foreach (var name in new[] { "Missing", "Always", "Derived", "Edge", "Both", "Clause", "Unguarded" })
        {
            Assert.AreEqual(Codes.Refuted, results[name].Code, name + run);
        }

        StringAssert.Contains(run.Out, "the DLL returns -2147483648, expected the exception System.ArgumentOutOfRangeException. Violated: a < 0 in ");
        StringAssert.Contains(run.Out, "Input (a = 0): the DLL throws System.ArgumentException.");
        StringAssert.Contains(run.Out, "the DLL throws System.ArgumentOutOfRangeException, expected the exception System.ArgumentException.");
        StringAssert.Contains(run.Out, "Input (a = 0): the DLL returns 0, expected the exception System.ArgumentException.");
        StringAssert.Contains(run.Out, "expected the exception System.ArgumentException and System.FormatException. Violated: a < 5 in ");
        StringAssert.Contains(run.Out, "The clause checked(a + 1) < a in ");
        StringAssert.Contains(run.Out, "Input (account = null): the DLL throws System.NullReferenceException, expected the exception System.ArgumentNullException.");
        Assert.AreEqual(ResultStatus.Proven, results["Withdraw"].Status, run.ToString());
    }

    /// <summary>What the arguments of an exception are does not matter, but the method has to come to have them (issue 109).</summary>
    [TestMethod]
    public async Task AnExceptionWithATextOfTheInputOrAJoinedOneIsProvenAndOneWithAnotherTextIsOpenAndSaysWhy()
    {
        const string Asks = "Spec.Requires(slot != null); Spec.Throws<InvalidOperationException>(slot.Number == null); Spec.Ensures((int r) => r == slot.Number);";
        var (run, results, _, _) = await VerifyAsync($$"""
                public sealed class Slot(string name, int? number) { public string Name { get; } = name; public int? Number { get; } = number; }

                [Verify] public static int Constant(Slot slot) { {{Asks}} return slot.Number ?? throw new InvalidOperationException("no number"); }
                [Verify] public static int Named(Slot slot) { {{Asks}} return slot.Number ?? throw new InvalidOperationException(slot.Name); }
                [Verify] public static int Wrong(Slot slot) { {{Asks}} return slot.Number is { } n && n != 0 ? n : throw new InvalidOperationException(slot.Name); }
                [Verify] public static int Joined(Slot slot) { {{Asks}} return slot.Number ?? throw new InvalidOperationException(slot.Name + " has no number."); }
                [Verify] public static int Pure(Slot slot, string other) { {{Asks}} return slot.Number ?? throw new InvalidOperationException(slot.Name + other); }
                [Verify] public static int Five(Slot slot, string other) { {{Asks}} return slot.Number ?? throw new InvalidOperationException(slot.Name + ": " + other + ", " + slot.Name); }
                [Verify] public static int WrongPure(Slot slot, string other) { {{Asks}} return slot.Number is { } n && n != 0 ? n : throw new InvalidOperationException(slot.Name + other); }
                [Verify] public static int Trimmed(Slot slot) { Spec.Requires(slot != null); Spec.Requires(slot.Name != null); {{Asks}} return slot.Number ?? throw new InvalidOperationException(slot.Name.Trim()); }

                [Verify] public static int Before(Slot slot, int a)
                {
                    Spec.Throws<NullReferenceException>(a < 0 && slot == null);
                    Spec.Throws<ArgumentException>(a < 0 && slot != null);
                    if (a < 0) throw new ArgumentException(slot.Name, nameof(a));
                    return a;
                }

                [Verify] public static int Behind(Slot slot, int a)
                {
                    Spec.Requires(slot != null);
                    Spec.Throws<ArgumentException>(a < 0);
                    if (a < 0) throw new ArgumentException("negative", slot.Name);
                    return a;
                }
            """);

        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        foreach (var name in new[] { "Constant", "Named", "Joined", "Pure", "Five", "Before", "Behind" })
        {
            Assert.AreEqual(ResultStatus.Proven, results[name].Status, name + run);
        }

        Assert.AreEqual(Codes.Refuted, results["WrongPure"].Code, run.ToString());
        StringAssert.Contains(results["WrongPure"].Reason, "slot.Number = 0");
        Assert.AreEqual(Codes.Refuted, results["Wrong"].Code, run.ToString());
        StringAssert.Contains(results["Wrong"].Reason, "slot.Number = 0");
        StringAssert.Contains(results["Wrong"].Reason, "the DLL throws System.InvalidOperationException");
        Assert.AreEqual(Codes.ProofOpen, results["Trimmed"].Code, run.ToString());
        StringAssert.Contains(results["Trimmed"].Reason, "The model does not describe System.String::Trim: an input for which the code comes to it leaves the rule open.");
    }

    /// <summary>The model has no meaning for an exception the method has made or caught, unless it is thrown at once.</summary>
    [TestMethod]
    public async Task AnInnerExceptionIsProvenIfAFieldHoldsItAndOpenWithItsReasonIfTheMethodMakesOrCatchesIt()
    {
        const string Throws = "Spec.Throws<InvalidOperationException>(a < 0); Spec.Ensures((int r) => r == a);";
        var (run, results, _, _) = await VerifyAsync($$"""
                public sealed class Cause(Exception why) { public Exception Why { get; } = why; }
                private static int Checked(int a) { if (a < 0) throw new FormatException(); return a; }

                [Verify] public static int Read(int a, Cause cause) { Spec.Requires(cause != null); {{Throws}} return a >= 0 ? a : throw new InvalidOperationException("w", cause.Why); }
                [Verify] public static int Dropped(int a) { {{Throws}} try { return Checked(a); } catch (FormatException) { throw new InvalidOperationException("w"); } }
                [Verify] public static int Excluded(int a) { Spec.Requires(a >= 0); {{Throws}} if (a < 0) throw new TimeoutException(); return a; }
                [Verify] public static int Made(int a) { {{Throws}} if (a < 0) throw new InvalidOperationException("w", new FormatException("f")); return a; }
                [Verify] public static int Caught(int a) { {{Throws}} try { return Checked(a); } catch (FormatException e) { throw new InvalidOperationException("w", e); } }

                [Verify] public static int Both(int a, int b)
                {
                    Spec.Requires(a >= 0);
                    Spec.Throws<InvalidOperationException>(b < 0);
                    if (a < 0) throw new TimeoutException();
                    if (b < 0) throw new InvalidOperationException("w", new FormatException("f"));
                    return b;
                }
            """);

        Assert.AreEqual(ExitCodes.Open, run.ExitCode, run.ToString());
        foreach (var name in new[] { "Read", "Dropped", "Excluded" })
        {
            Assert.AreEqual(ResultStatus.Proven, results[name].Status, name + run);
        }

        foreach (var (name, reason) in new[]
        {
            ("Made", "a new System.FormatException that is not thrown at once: an input for which the code comes to it"),
            ("Caught", "a caught exception that the code uses: an input for which the code comes to it"),
            // The first is only on a path that Spec.Requires excludes. The message does not say that the open path comes to it.
            ("Both", "System.TimeoutException::.ctor and a new System.FormatException that is not thrown at once: an input for which the code comes to one of them"),
        })
        {
            Assert.AreEqual(Codes.ProofOpen, results[name].Code, run.ToString());
            StringAssert.Contains(results[name].Reason, "The model does not describe " + reason + " leaves the rule open.");
        }
    }

    /// <summary>An exception class of the assembly can be made and thrown (issue 234). The model does not know which one it is: a rule cannot name it, and only a <c>catch</c> of every exception catches it.</summary>
    [TestMethod]
    public async Task AnExceptionClassOfTheAssemblyIsThrownAndOnlyItsNameStaysOpen()
    {
        const string Rule = "Spec.Requires(a <= 9 || b); Spec.Ensures((int r) => r == a);";
        const string Asks = "Spec.Ensures((int r) => r == (a > 3 ? 1 : 2));";
        var (run, results, fixture, _) = await VerifyAsync($$"""
                public sealed class SoldOut(string message) : Exception(message);
                public sealed class Bare : Exception { public int Code; public Bare(int code) { Code = code; } }
                public class Wrong(string message, Exception? inner) : InvalidOperationException(message, inner) { public override string Message => "wrong"; }
                public sealed class Deeper() : Wrong("deep", null);

                [Verify] public static int Excluded(int a, bool b) { {{Rule}} if (a > 9 && !b) throw new SoldOut("none"); return a; }
                [Verify] public static int WithField(int a, bool b) { {{Rule}} if (a > 9 && !b) throw new Bare(a); return a; }
                [Verify] public static int Derived(int a, bool b) { {{Rule}} if (a > 9 && !b) throw new Wrong("w", null); return a; }
                [Verify] public static int Twice(int a, bool b) { {{Rule}} if (a > 9 && !b) throw new Deeper(); return a; }
                [Verify] public static bool Character(string s, int a) { Spec.Requires(s != null && s.Length > 0 && a < 9); Spec.Ensures((bool r) => !r || s.Length > 0); if (a > 9) throw new SoldOut("none"); return s[0] == 'P'; }
                [Verify] public static int Caught(int a) { {{Asks}} try { if (a > 3) throw new SoldOut("x"); return 2; } catch (Exception) { return 1; } }
                [Verify] public static int CaughtDeeper(int a) { {{Asks}} try { if (a > 3) throw new Deeper(); return 2; } catch (Exception) { return 1; } }
                [Verify] public static int Together(int a) { Spec.Requires(a < 100); {{Asks}} try { if (a > 100) throw new Exception("x"); if (a > 7) throw new InvalidOperationException("x", null); if (a > 5) throw new SoldOut("y"); if (a > 3) throw new Wrong("y", null); return 2; } catch (Exception) { return 1; } }
                [Verify] public static int Around(int a) { Spec.Requires(a < 3); Spec.Ensures((int r) => r == a); try { return checked(a + 5) - 5; } catch (OverflowException e) { throw new Wrong("w", e); } }

                [Verify] public static int Reached(int a) { Spec.Ensures((int r) => r == a); if (a > 3) throw new SoldOut("x"); return a; }
                [Verify] public static int Named(int a) { Spec.Throws<InvalidOperationException>(a > 3); Spec.Ensures((int r) => r == a); if (a > 3) throw new Deeper(); return a; }

                [Verify] public static int CatchOwn(int a) { {{Asks}} try { if (a > 3) throw new SoldOut("x"); return 2; } catch (SoldOut) { return 1; } }
                [Verify] public static int CatchBase(int a) { {{Asks}} try { if (a > 3) throw new Wrong("x", null); return 2; } catch (InvalidOperationException) { return 1; } }
                [Verify] public static int CatchOther(int a) { {{Asks}} try { if (a > 3) throw new SoldOut("x"); return 2; } catch (FormatException) { return 3; } catch (Exception) { return 1; } }
                [Verify] public static int PassesOn(int a) { Spec.Requires(a > -9); Spec.Ensures((int r) => r == (a > int.MaxValue - 5 ? 1 : a)); try { try { return checked(a + 5) - 5; } catch (OverflowException e) { throw new Wrong("w", e); } } catch (Exception) { return 1; } }
            """);

        Assert.AreEqual(ExitCodes.Refuted, run.ExitCode, run.ToString());
        foreach (var name in new[] { "Excluded", "WithField", "Derived", "Twice", "Character", "Caught", "CaughtDeeper", "Together", "Around" })
        {
            Assert.AreEqual(ResultStatus.Proven, results[name].Status, name + run);
        }

        foreach (var (name, thrown) in new[] { ("Reached", "SoldOut"), ("Named", "Deeper") })
        {
            Assert.AreEqual(Codes.Refuted, results[name].Code, name + run);
            var line = Array.FindIndex(File.ReadAllLines(fixture.SourcePath), l => l.Contains($"public static int {name}(", StringComparison.Ordinal)) + 1;
            var said = run.Out.Split('\n').Single(l => l.Contains($"Code.cs({line},", StringComparison.Ordinal));
            StringAssert.Contains(said, $"Method {name} is refuted. Input (a = ");
            StringAssert.Contains(said, "the DLL throws Guards.Rules+" + thrown);
        }

        foreach (var name in new[] { "CatchOwn", "CatchBase", "CatchOther", "PassesOn" })
        {
            Assert.AreEqual(Codes.ProofOpen, results[name].Code, name + run);
        }
    }

    /// <summary>
    /// C# calls the constructor of an exception only for the object it makes. Here the operand of a call is replaced, so that it is called for an object of another class, over whose fields .NET writes
    /// those of an exception. Only the argument 123456789 comes there, which the search does not try. Without the cast in the body the model has for such a constructor, both rules were proven (issue 234).
    /// </summary>
    [TestMethod]
    public async Task AConstructorOfAnExceptionCalledForAnotherObjectProvesNothing()
    {
        var fixture = Fixture.Create("Spoiled", """
            using System;
            using Selvage;

            public class Fault(string message) : Exception(message);
            public class Wrong(string message) : InvalidOperationException(message);
            public sealed class Kept : Exception { public int Value = 7; public static void Set(Kept kept, string text) { } }
            public sealed class Big { public int Value = 7; public static void Set(Big big, string text) { } }

            public static class Shop
            {
                public static int Uses(int a) { if (a == 1) throw new Fault("x"); if (a == 2) throw new Wrong("x"); return 0; }

                [Verify]
                public static int Other(int a)
                {
                    Spec.Ensures((int r) => r == 7);
                    var big = new Big();
                    if (a * 7 == 864197523) Big.Set(big, "x");
                    return big.Value;
                }

                [Verify]
                public static int Sibling(int a)
                {
                    Spec.Ensures((int r) => r == 7);
                    var kept = new Kept();
                    if (a * 7 == 864197523) Kept.Set(kept, "x");
                    return kept.Value;
                }
            }
            """);
        string[] Statuses(string outDir) => E2E.ReadResult(outDir).Results.Select(r => $"{r.Title} {r.Status}").ToArray();
        var (compiledOut, changedOut) = (fixture.NewOut("compiled"), fixture.NewOut("changed"));
        var compiled = await fixture.RunAsync("verify", compiledOut);
        CollectionAssert.AreEquivalent(new[] { "Other Proven", "Sibling Proven" }, Statuses(compiledOut), "Neighbouring case, the DLL of the compiler: " + compiled);

        var image = File.ReadAllBytes(fixture.AssemblyPath);
        var module = System.Reflection.Assembly.Load(image).ManifestModule;
        int Called(string type, string method, bool constructor)
        {
            var from = module.GetType(type)!;
            System.Reflection.MethodBase body = constructor ? from.GetConstructors().Single() : from.GetMethod(method)!;
            var il = body.GetMethodBody()!.GetILAsByteArray()!;
            // The last call of the method.
            return BitConverter.ToInt32(il, Enumerable.Range(0, il.Length - 4).Last(i => il[i] == 0x28 && il[i + 4] is 0x06 or 0x0A) + 1);
        }

        foreach (var (method, thrown) in new[] { ("Other", "Fault"), ("Sibling", "Wrong") })
        {
            var (from, to) = (Called("Shop", method, false), Called(thrown, "", true));
            byte[] call = [0x28, .. BitConverter.GetBytes(from)];
            var at = image.AsSpan().IndexOf(call);
            Assert.IsGreaterThan(0, at);
            Assert.AreEqual(-1, image.AsSpan(at + 1).IndexOf(call), "There is one such call.");
            BitConverter.GetBytes(to).CopyTo(image, at + 1);
        }

        var changed = fixture.WithImage(image);
        var run = await fixture.RunAsync("verify", changedOut, "--assembly", "Spoiled=" + changed);

        Assert.HasCount(2, Statuses(changedOut));
        Assert.DoesNotContain(s => s.EndsWith(" Proven", StringComparison.Ordinal), Statuses(changedOut), string.Join(", ", Statuses(changedOut)) + run);
        Console.WriteLine(run);
    }

    [TestMethod]
    public async Task AnExceptionBehindANumberTheSearchDoesNotTryStaysOpen()
    {
        var (run, results, _, _) = await VerifyAsync("""
                [Verify] public static int Hidden(int a, int b)
                {
                    Spec.Throws<ArgumentException>(a < 0);
                    if (a < 0) throw new ArgumentException("x");
                    if (a / 7 == 12345 && b / 11 == 54321) throw new ArgumentException("y");
                    return a;
                }
            """);

        Assert.AreEqual(ExitCodes.Open, run.ExitCode, run.ToString());
        Assert.AreEqual(Codes.ProofOpen, results["Hidden"].Code);
        StringAssert.Contains(run.Out, "not shown is that the method throws exactly the exceptions that Spec.Throws names and returns for every other admitted input");
    }

    [TestMethod]
    public async Task TheReportOfAWeakerStatementIsRejected()
    {
        var (run, results, fixture, outDir) = await VerifyAsync("""
                [Verify] public static int Guard(int a) { Spec.Throws<ArgumentException>(a < 0); if (a < 0) throw new ArgumentException("x"); return a; }
            """);
        Assert.AreEqual(0, run.ExitCode, run.ToString());

        // The same evidence, but Lean is said to have checked the statement without exceptions.
        var id = results["Guard"].Rule;
        var job = Directory.GetFiles(outDir, "lean.raw.json", SearchOption.AllDirectories).Single(f => File.ReadAllText(f).Contains(id, StringComparison.Ordinal));
        var raw = File.ReadAllText(job);
        var weaker = raw.Replace("Throwing", "Obligation", StringComparison.Ordinal).Replace($" SelvageGenerated.{id}.asked", "", StringComparison.Ordinal);
        Assert.AreNotEqual(raw, weaker);
        File.WriteAllText(job, weaker);
        var evidence = Path.Combine(Path.GetDirectoryName(job)!, "evidence.json");
        File.WriteAllText(evidence, File.ReadAllText(evidence).Replace(Hashing.Sha256Hex(raw), Hashing.Sha256Hex(weaker), StringComparison.Ordinal));

        var check = await fixture.RunAsync("check", outDir);
        Assert.AreNotEqual(0, check.ExitCode, check.ToString());
        StringAssert.Contains(check.Out + check.Error, Codes.StatementMismatch);
    }

    // issue 353
    [TestMethod]
    public async Task RuntimeCallsAndTheirBrokenVariants()
    {
        var (run, results, _, _) = await VerifyAsync("""
            [Verify] public static int Minimum(int a, int b) { Spec.Ensures((int r) => r <= a && r <= b); return Math.Min(a, b); }
            [Verify] public static int Maximum(int a, int b) { Spec.Ensures((int r) => r >= a && r >= b); return Math.Max(a, b); }
            [Verify] public static int Limit(int a, int b, int c)
            {
                Spec.Throws<ArgumentException>(b > c);
                Spec.Ensures((int r) => r >= b && r <= c);
                return Math.Clamp(a, b, c);
            }
            [Verify] public static int Guard(Account a) { Spec.Throws<ArgumentNullException>(a == null); Spec.Ensures((int r) => r == 1); ArgumentNullException.ThrowIfNull(a); return 1; }
            [Verify] public static int BadMin(int a, int b) { Spec.Ensures((int r) => r >= a); return Math.Min(a, b); }
            [Verify] public static int BadMax(int a, int b) { Spec.Ensures((int r) => r <= a); return Math.Max(a, b); }
            [Verify] public static int BadLimit(int a) { Spec.Ensures((int r) => r == a); return Math.Clamp(a, 0, 1); }
            [Verify] public static int OtherMax(int a) { Spec.Ensures((int r) => r >= a); return System.Linq.Enumerable.Max(new[] { a, 1 }); }
            [Verify] public static int BadGuard(Account a) { Spec.Ensures((int r) => r == 1); ArgumentNullException.ThrowIfNull(a); return 1; }
            """);
        Assert.AreEqual("SEL1101", results["OtherMax"].Code, run.All);
        Assert.Contains("Enumerable::Max", results["OtherMax"].Reason);
        foreach (var name in new[] { "Minimum", "Maximum", "Limit", "Guard" })
        {
            Assert.AreEqual(ResultStatus.Proven, results[name].Status, run.All);
        }

        foreach (var name in new[] { "BadMin", "BadMax", "BadLimit", "BadGuard" })
        {
            Assert.AreEqual(ResultStatus.Refuted, results[name].Status, run.All);
        }
    }

    // issue 353
    [TestMethod]
    public async Task MathInClausesIncludesTheThrowingBranch()
    {
        var (run, results, _, _) = await VerifyAsync("""
            [Verify] public static int Smaller(int a, int b) { Spec.Ensures((int r) => r == Math.Min(a,b)); return a <= b ? a : b; }
            [Verify] public static long Larger(long a, long b) { Spec.Ensures((long r) => r == Math.Max(a,b)); return a >= b ? a : b; }
            [Verify] public static int Range(int a) { Spec.Ensures((int r) => r == Math.Clamp(max: 1, min: 0, value: a)); return a < 0 ? 0 : a > 1 ? 1 : a; }
            [Verify] public static int Invalid(int a) { Spec.Ensures((int r) => r == Math.Clamp(a,1,0)); return 1; }
            """);
        foreach (var name in new[] { "Smaller", "Larger", "Range" })
        {
            Assert.AreEqual(ResultStatus.Proven, results[name].Status, run.All);
        }

        Assert.AreEqual(ResultStatus.Refuted, results["Invalid"].Status, run.All);
    }
}
