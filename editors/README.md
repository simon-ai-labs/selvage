# Selvage in the editor

The clients here show while you type whether a method keeps its rule. They start `selvage lsp` and show what it says; everything else is in the tool
([ADR-49](../docs/adr/ADR-49-verification-of-edits.md)). How to set it up, what the states mean and what to do when nothing appears is in the
[quickstart](../docs/quickstart.md#6-verify-while-you-type).

| Editor | Directory | Diagnostics | Verdict above the method | State | Commands | Tried |
|---|---|---|---|---|---|---|
| VS Code 1.91 or later | [vscode](vscode) | yes | yes | status bar | yes | `test/run.js` in VS Code 1.151.1 on Linux: mistake, input, repair, pause and resume with the real prover |
| Rider 2025.2 or later | [rider](rider) | yes | as far as the platform shows code lenses of a server | widget of the language services, *Tools, Selvage, Show Status* | yes | built against the SDK of Rider 2025.2 on Linux with the structure of the plugin checked by Gradle; **never started in Rider** |
| Visual Studio 2022 17.14 or later | [visualstudio](visualstudio) | yes | no | no | no | compiled on Linux; **the VSIX was not built and never started**, because that needs Windows |

None of them is published in a marketplace. Any other editor with a client for the Language Server Protocol 3.17 can start `selvage lsp --stdio`:

- `initializationOptions.trusted` has to be `true` after the user has said that the workspace is trusted, or the command line has `--trust`. Without that nothing is verified.
- The notification `selvage/status` has `project`, `state`, `text`, `rules`, `proven` and `prepared`.
- `workspace/executeCommand` takes `selvage.recheck`, `selvage.pause`, `selvage.resume` and `selvage.status`.

## VS Code

```bash
npm ci
```

```bash
npm run package
```

Both in `editors/vscode`. Install the `.vsix` with *Extensions, Install from VSIX*. The setting `selvage.command` names the tool, `["dotnet", "selvage"]` without it. It belongs to the user: a workspace cannot set it.
In a workspace in restricted mode the extension does not start.

`node test/run.js <selvage.dll> <directory>` runs the test in a real VS Code, on a machine without a screen below `xvfb-run -a`. The directory holds a project that was built once, with the method `Outstanding` of the quickstart in `Code.cs`.

## Rider

`gradle buildPlugin` in `editors/rider` (Gradle 9 and JDK 21; it downloads the Rider SDK, about 2.7 GB) writes the plugin to `build/distributions`. Install it with *Plugins, Install Plugin from Disk*.
The command is under *Settings, Tools, Selvage*. The server starts only in a trusted solution.

## Visual Studio

`dotnet build -c Release` in `editors/visualstudio` on Windows writes the VSIX. The API for language servers is a preview of `VisualStudio.Extensibility`.

- The variable `SELVAGE_LSP_COMMAND` of the user names another command than `dotnet selvage`.
- Visual Studio does not tell an extension whether the user trusts a solution. Set the variable `SELVAGE_LSP_TRUST` of the user to `1` if you open only solutions whose code you would also run. Without it nothing is verified and nothing is shown.
