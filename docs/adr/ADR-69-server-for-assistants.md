# ADR-69. A local server for AI assistants

Accepted for 1.3.0; developed on `dev/1.4.0`. Part of [issue 369](https://github.com/simon-ai-labs/selvage/issues/369).

An assistant that brings Selvage into existing code asks where a rule can stand, what a rule needs and what the last build said. The commands
`status`, `guide`, `candidates`, `method`, `bind` and `result` answer that as text and, with `--format json`, as `selvage.answer/1`
([answers.md](../answers.md)). An assistant without a shell cannot run them.

## Decision

1. `selvage mcp` is a server of the [Model Context Protocol](https://modelcontextprotocol.io/specification/2026-07-28) over standard input and output. It passes on these seven
   commands and has no verdict of its own.
2. The protocol comes from the official C# SDK, `ModelContextProtocol.Core` 2.5.0 (Apache-2.0), the part without hosting. It is a dependency of `Selvage.Cli`, the only composition root. A tool of its
   own would need its own version, installation and package, and would start the CLI anyway. The packages carry its licence in `THIRD-PARTY-NOTICES.txt`.
3. Every call is a process of its own. Only messages may go to standard output, and the commands write to the console. `Toolchain` changes the search path of its process. Ending a call means ending a
   process and everything it started.
4. The server does not offer `approve`, `accept` and `check --delivered`, because a person or the CI decides them, nor `emit-lean` and `inspect`, which show internals of the prover. This is no lock:
   an assistant with a shell can run them. It means that no answer names them as the assistant's next step.
5. The package `Selvage` has the types `DotnetTool`, `Template` and `McpServer`, with `.mcp/server.json`.
6. The build never writes `.mcp.json`, because the entry starts a program. `selvage mcp --configure` does.

What is no answer of a command, such as a crash, text that is not JSON, another schema or an exit code that differs from the one in the answer, is an error with `isError: true` and never an empty list.
Projects outside `--root` are refused after links are resolved. That prevents mistakes and is no sandbox: a build runs the MSBuild code of the repository.
`selvage_status` only has the project evaluated, by the installed SDK and never by one a `global.json` names, and without response files. It is still not marked as read-only, because MSBuild reads what the project imports and can download SDK packages ([GHSA-6gx4-wm2w-j666](https://github.com/simon-ai-labs/selvage/security/advisories/GHSA-6gx4-wm2w-j666)). What a caller
passes on, such as the target framework, is one value for MSBuild and can bring no further property ([GHSA-cg7h-qmg9-wvh3](https://github.com/simon-ai-labs/selvage/security/advisories/GHSA-cg7h-qmg9-wvh3)).

## What was tried

All on Linux x64, 4 cores.

**Protocol.** A client that begins with `initialize` (2025-06-18) and one of 2026-07-28, which has none, both listed the tools and called each. The SDK also names 2024-11-05, 2025-03-26 and 2025-11-25;
those were not tried.

**Size** of the packages, on commit `e6ece31`, with only the dependency added:

| Package | Before | After |
|---|---:|---:|
| `Selvage` | 29,231,598 bytes | 29,881,934 bytes |
| `Selvage.Build` | 29,148,383 bytes | 29,798,255 bytes |

That is 2.2 % more. `Selvage.Build` contains the CLI and therefore the SDK as well, although a build never starts the server.

**One process for each call.** Six runs each, Release build of commit `6b8b2b5`: `selvage --version` 31 to 34 ms, `guide` 85 to 123 ms, `result` 238 to 251 ms, `status` 637 to 831 ms, most of it MSBuild
and `dotnet --version`. A call that builds the project takes seconds. The start does not matter beside that.

**Package types.** `dotnet tool install`, `dotnet new install` and `dotnet dnx Selvage --yes mcp` worked with the finished package. How nuget.org shows it is not known before it is published.

**End of the input.** The SDK lets a running call finish after the client has closed the input; a build of two seconds went on for two seconds. The server therefore watches the input itself and ends the
processes at once.

## Not done

Tools that prove (`selvage_prove`, `selvage_verify`), install Lean or compare contracts, prompts and resources. They were to be built only if a trial
shows that the server helps. [It did not show that](../research/assistant-server-trial.md), so they are not built.

An HTTP server is rejected. It would take and run foreign assemblies and need identities and operation.
