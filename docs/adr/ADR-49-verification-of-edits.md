# ADR-49. A local service verifies unsaved text

Accepted for 1.1.3 ([issue 375](https://github.com/simon-ai-labs/selvage/issues/375), [issue 376](https://github.com/simon-ai-labs/selvage/issues/376), [issue 379](https://github.com/simon-ai-labs/selvage/issues/379)).

A build tells the author of a method after seconds whether it keeps its rule. The editor could tell it while the method is written, if somebody kept the compiler and the checked tools between two edits. That needs a process that outlives a command.

## Decision

1. **One service for a user and a version of Selvage.** `selvage live serve` is a further command of the tool, so `Selvage.Cli` stays the only composition root and nothing new is packaged. It starts with the first edit an editor sends, or with `selvage live start`. A lock file in `<home>/live` decides who serves when two start together. It ends after 15 minutes without a client's request, or with `selvage live stop`.
2. **Only the same user can reach it.** It listens on a named pipe on Windows and on a Unix socket elsewhere, both with `PipeOptions.CurrentUserOnly`, never on a network port. The directory of the socket is closed to other users. A message has a length of at most 64 MiB and is one JSON object. The first one names the version of the protocol and of Selvage; with another one the connection ends. Paths have to be absolute and normalized.
3. **It asks MSBuild nothing.** A build leaves the command line of the compiler and, new, `obj/<project>.selvage.live.txt` with the hashes of the files that decide about it. The service compiles that command line with the text of the editor instead of the files. It uses the compiled library of the machine ([ADR-55](ADR-55-one-library-for-the-machine.md)) or the Lean package of the project, and never compiles the library itself: if it is missing or differs, the outcome is *unavailable*. Whatever only a build can answer has the outcome *incomplete*: no build so far, a changed project file, a C# file newer than the build, the output of a source generator after a change, a contract project of its own (`SelvageProject`), a text that does not compile.
4. **The subject is an assembly.** The text becomes the optimised form ([ADR-41](ADR-41-every-build.md)) and its portable PDB in a private directory. All rules are planned anew from these bytes, with the jobs and the decision of a build. There is no graph of dependencies that could forget a caller. What is saved is only the call of Lean, for a proof file that Lean has accepted before.
5. **It writes nothing a build reads,** except entries of the proof store ([ADR-50](ADR-50-local-proof-store.md)). No text of an editor is written to its file, no receipt and no evidence is made, and `obj` and `bin` stay as they are. A verdict is therefore worded as one about this text, and only a build confirms it.
6. **Each request ends once,** as *judged*, *superseded*, *cancelled*, *incomplete*, *unavailable*, *off*, *untrusted* or *busy*. A newer text of a client stops the older one, and a verdict is told only while its request is current. Two clients with the same text share the work, and one that leaves takes only its own requests with it. Two projects are verified at once, one project once at a time, with half of the workers of a build. 64 requests can wait and four projects keep their compiler.
7. **`liveVerification` in `selvage.config` switches it off.** It is on when the key or the file is absent. Exactly `true` and `false` are allowed. The service reads the file for every request and once more before it tells a verdict, so a change needs no new start, and two projects can differ. A build does not look at the key.
8. **The code runs only in a workspace that is trusted.** A verification executes the methods in a child process, as a build does. The editor says whether the user trusts the workspace. Without that nothing of the project is compiled or run.
9. **Editors speak the Language Server Protocol.** `selvage lsp` translates between it and the service, waits 400 ms after the last change, and shows nothing for a text that is no longer the one in the editor. The clients in `editors/` start it and show its state.
10. **An unexpected exception ends the service.** It is written to `<home>/live/*.crash.txt`, and every open request ends as unavailable. The next edit starts a new service. The build never talks to it, never waits for it and never starts it.

## Consequences

- An approval in `selvage.required.json` is not compared while typing. A changed contract is refused by the build as before (`SEL4004`).
- The hints `SEL5001` and `SEL5002` are given by the build alone.
- A client of the same user is trusted. Whoever can run programs as this user can read and change the project and the tools anyway.
- The time budgets (15 minutes idle, 30 seconds for the start, two minutes for a job) are not tested, as section 7 of `AGENTS.md` demands. What follows from them is, with a pause that the test lets go.
