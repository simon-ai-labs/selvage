# ADR-39 - DLLs built for another processor architecture

**Status:** accepted and implemented (2026-12-25). It changes which image the counterexample search runs. The proof library, the axioms and the lock are unchanged.

## Context

With `-r linux-arm64` the .NET SDK sets `PlatformTarget` to `arm64`, and the compiler writes that architecture into the header of the DLL. The code is IL as before. Extraction and proof read
the DLL as data and do not care. The search loads it into a child process, and the runtime refuses a DLL for an architecture it does not run on. A failed search is an error for the rule, so every build for the other architecture
ended in `SEL4010` ([issue 156](https://github.com/simon-ai-labs/selvage/issues/156)).

A DLL next to the verified one had the opposite effect. The runtime threw its `FileLoadException` in the middle of the method, and the search reported that as what the method does: `SEL2001`, for a rule that may be right.

## Decision

1. **The search runs the same IL.** If the DLL is built for arm64 and the child process runs on x64, or the other way round, the child writes its own architecture into the field Machine of the PE file header (ECMA-335 II.25.2.2), in memory, and loads these bytes. No other field
   and no file changes. A DLL that fits is loaded from its path as before.
2. **Only IL is adapted.** The image must have a CLI header, claim to be pure IL and name no native header, the test behind `SEL4025`, and have the form for 64 bits (PE32+). Machine code of a ReadyToRun or mixed-mode DLL is never relabelled. Such a DLL is refused with `SEL4025` before the search; next to the
   verified one it is loaded from its file or not at all.
3. **DLLs next to it get the same step**, also if only they are built for the other architecture.
4. **What cannot run here is a failed search.** A DLL for 32 bits stays `SEL4010`, because code can depend on the size of a pointer and more fields of the header would have to change. The message names the DLL, both architectures and the way out: `PlatformTarget` `AnyCPU` for IL, and for a DLL with native code, which that setting does not change, its build without native code or the one for this machine. The same holds for a
   DLL next to it that the runtime refuses for its architecture, and for a native library that is not found: neither is a counterexample.
5. **The child process decides.** It knows the architecture it runs on, and the runtime knows which files it takes, for example a ReadyToRun DLL for this very system. Only after the runtime has refused a file the header is asked for the reason.
6. **It is said.** If the verified DLL was adapted, the result has the note `The search ran the IL of Lib.dll on x64; the DLL is built for arm64.`, in `result.json`, the reports and the build output.

## Why this is sound

An observation can refute a rule and never prove one, so a changed header cannot make anything proven. Digest, extraction, proof file, receipt and comparison with the delivery use the bytes of the file. The adapted image is written nowhere.

What the observation means does change: the IL of the DLL returned this under the runtime of the build machine. For a DLL built for `AnyCPU` that has always been so. A runtime that treats an instruction differently on arm64 is not
noticed by a search on x64; that is assumption A3.

## Limits

- **An adapted DLL has no place on the disk.** `Assembly.Location` is empty in it, and native libraries next to it are not found. A method that asks for either is outside the model and never proven, but the search runs it: a missing native library is `SEL4010`, a method whose result depends on
  `Location` can be refuted by a value it would not return elsewhere.
- **A self-contained build for the other architecture** has the ReadyToRun DLLs of .NET next to it. A rule that needs one of them which the runtime of the tool does not have itself, for example over an enum of ASP.NET Core, ends in `SEL4010`. The same project with the `RuntimeIdentifier` of this machine is
  searched.
- **A library for the other architecture next to an `AnyCPU` DLL.** If a method names a type or member of it, the rule is `SEL1101` ([ADR-14](ADR-14-lists-comparers-any-order.md), decision 10): a process like that of the tool does not find the library. If the DLL is built for that architecture as well, both fit.
- **The note speaks about the verified DLL only**, not about DLLs next to it, and only in the run that searched: with a kept proof for the same bytes nothing is searched. It names the architecture of the tool. The child process has the same one unless the tool is started through
  an executable of its own while the `dotnet` in the `PATH` belongs to another architecture.
- A method that catches the exception for a DLL that is missing or cannot run here, and returns, is judged by what it returns. That was so before.
- Run on x64 with DLLs for arm64. The other direction, an arm64 machine with a DLL for x64, is covered only by unit tests of the header; the lock names Lean for x64 only ([ADR-06](ADR-06-package-and-lean-download.md)). Nothing was run on Windows.

## Rejected

- **Only a better message.** Then every project has to change its build although nothing is wrong with it.
- **The package sets `PlatformTarget` to `AnyCPU`.** Then Selvage would change the DLL that is shipped.
- **No search for such a build.** The search is what notices a mistake in the model (`SEL4014`), and nothing is left out silently.
- **An emulator.** A large dependency for a sample of inputs.
- **The decision before the child process starts**, as the issue proposed it. The tool would have to know which architecture the child will have and which files the runtime takes. A wrong guess refuses a DLL that runs.
