# What a new compiler changes

A proof is about the IL the compiler wrote. A new version of the C# compiler can write another shape for the same code, so that a method Selvage
accepted before is `SEL1101` or stays open. The tests of [dotnet/roslyn](https://github.com/dotnet/roslyn) (MIT licence) have C# code next to
the IL expected for it (`VerifyIL`). `eng/roslyn` compiles this code and writes down, for every method, whether the extractor accepts it and why not. It says nothing
about proofs, needs no Lean, and runs in no build.

```bash
git clone --filter=blob:none https://github.com/dotnet/roslyn && git -C roslyn checkout 41e834187be12e62d01cfc2255765abbf8ab36b7
```

```bash
dotnet run --project eng/roslyn -c Release -p:Compiler=5.0.0 -- roslyn/src/Compilers/CSharp/Test before.tsv
```

```bash
dotnet run --project eng/roslyn -c Release -- roslyn/src/Compilers/CSharp/Test after.tsv
```

`Compiler` is a version of the package `Microsoft.CodeAnalysis.CSharp`; without it, it is the one in `Directory.Packages.props`. Compare the two files with `diff`. A method that was accepted and is no
longer, and an "invalid path" that is new, are to be looked at before the update.

Run on 2026-12-23 on Linux x64 with version 5.12.0 and the commit above: 5366 programs, of which 4005 compile without the helpers of the tests, with 24548 methods; 8103 accepted. No
method was refused for its access or its constructor. Of the 537 with an "invalid path", 536 use types outside the profile; one is invalid indeed: a jump to the end of
the method, written because the compiler did not find a type of .NET in the references the tool gives it.
