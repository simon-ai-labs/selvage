# Selvage in the editor

The clients here show while you type whether a method keeps its rule. They start `selvage lsp` and show what it says; everything else is in the tool
([ADR-49](../docs/adr/ADR-49-verification-of-edits.md)). How to set it up, what the states mean and what to do when nothing appears is in the
[quickstart](../docs/quickstart.md#6-verify-while-you-type).

| Editor | Directory | Diagnostics | Verdict above the method | State | Commands | Tried |
|---|---|---|---|---|---|---|
| VS Code 1.91 or later | [vscode](vscode) | yes | yes | status bar | yes | `test/run.js` in VS Code 1.151.1 on Linux and Windows: mistake, input, repair, pause and resume with the real prover. On Linux also text that does not compile, `liveVerification` false, wrong and true again, and a saved mistake that stops the build; with `test/trust.js` trust that is given and taken by clicks; with `test/journey.js`, on Linux and Windows, the whole way from an empty project. Since 2027-01-01 the job `journey` of `editors.yml` runs all of these on Linux ([run](https://github.com/simon-ai-labs/selvage/actions/runs/53169017271)), and `journey.js` on Windows too |
| Rider 2025.2 or later | [rider](rider) | yes | as far as the platform shows code lenses of a server | widget of the language services, *Tools, Selvage, Show Status* | yes | `editors/rider/test` passed in Rider 2026.3.2.1 on Linux on 2026-12-31 in 6 of 6 runs, and later, longer forms of it in 4 of 5, with the test framework of JetBrains, the built plugin and the real prover: a mistake in unsaved text was marked at its `return` with its input, and after the repair the mark was gone and the rule proven. Since then the test also covers text that does not compile, `liveVerification` false, wrong and left out again, trust that is taken and given while the solution is open, and a saved mistake that stops the build. The test starts the highlighting itself. In the fifth run every step passed too, but the framework counts an exception that Rider threw in its own code while it opened the solution. The same steps worked in Rider 2025.2, which reports, however, that it does not know the MSBuild of .NET 11. Not tried by hand in the window of Rider, and not on Windows |
| Visual Studio 2026; the VSIX also accepts 2022 from 17.14 on, which was not tried | [visualstudio](visualstudio) | yes | no | no | no | `test/run.ps1` with Visual Studio 2026 18.13 on Windows: a mistake before it was saved, its input in the error list, text that does not compile, the repair, `liveVerification`, and a saved mistake that stops the build |

From 1.5.0 on, each release on GitHub has the three as files, which are not signed: `Selvage.VSCode.<version>.vsix`, `Selvage.Rider.<version>.zip` and `Selvage.VisualStudio.<version>.vsix`. Take the version of `Selvage.Build`. None of them is published in a marketplace yet. The workflow `publish` puts the one for VS Code into the Visual Studio Marketplace when a release is published, as "Selvage: Live Verification for C#" (`simon-ai-labs.selvage-live-verification`). The Marketplace refused it in 1.5.0, where it was named `selvage`: that name belongs to the extension "Selvage" of `selvage-protocol`, another product.
`eng/release/editors.sh` builds them. Any other editor with a client for the Language Server Protocol 3.17 can start `selvage lsp --stdio`:

- `initializationOptions.trusted` has to be `true` after the user has said that the workspace is trusted, or the command line has `--trust`. Without that nothing is verified.
- The notification `selvage/status` has `project`, `state`, `text`, `rules`, `proven` and `prepared`.
- `workspace/executeCommand` takes `selvage.recheck`, `selvage.pause`, `selvage.resume` and `selvage.status`.
- After `exit`, wait until the process of the server has ended. On Windows, `dotnet selvage lsp` otherwise takes the service with it that other editors use, if it is ended before that.

## VS Code

Install the `.vsix` of the release with *Extensions, Install from VSIX*. To build it yourself:

```bash
npm ci
```

```bash
npm run package
```

Both in `editors/vscode`, with Node.js 22 or later. The setting `selvage.command` names the tool, `["dotnet", "selvage"]` without it. It belongs to the user: a workspace cannot set it.
In a workspace in restricted mode the extension does not start.

`node test/run.js <selvage.dll> <directory>` runs the test in a real VS Code, on a machine without a screen below `xvfb-run -a`. The directory holds a project that was built once, with the method `Outstanding` of the quickstart in `Code.cs`.

`node test/journey.js <directory with the packages> <extension.vsix>` goes the whole way of a developer: an empty class library, `selvage start`, a method with its rule, a build, a mistake that is marked before it is saved, the repair and the build that confirms it. Then it opens a window, closes it, and the service has to be there still. It needs only the release files. Unlike a person it takes the extension from a file and trusts the workspace by a setting.

`node --test test/deactivate.test.js` needs neither VS Code nor the tool: it shows that the extension waits for the end of the server.

`node test/trust.js <selvage.dll> <directory> <extension.vsix>` gives and takes the trust with clicks in the window: without it nothing is started, with it a mistake is shown, and without it again nothing is.

## Rider

Install the `.zip` of the release with *Plugins, Install Plugin from Disk*. To build it yourself: `gradle buildPlugin` in `editors/rider` (Gradle 9 and JDK 21; it downloads the Rider SDK, about 2.7 GB) writes the plugin to `build/distributions`.
The command is under *Settings, Tools, Selvage*. The server runs only in a trusted solution: it ends when the trust is taken back and starts when it is given.

`gradle test` in `editors/rider/test` runs the built plugin in Rider 2026.3.2.1; it downloads that version (about 3 GB, 12 GB unpacked). `SELVAGE_TEST_COMMAND` starts the tool, for example `dotnet <selvage.dll>`, and `SELVAGE_TEST_PROJECT` is the directory of a `Delivery.sln` that was built once, with the method `Outstanding` of the quickstart in `Code.cs`.

## Visual Studio

`dotnet build -c Release` in `editors/visualstudio` on Windows writes the VSIX. It is not signed. The test installs it with `setup.exe modify --vsix` of the Visual Studio Installer, which needs `--allowUnsignedExtensions` for that and puts it in for all users of the machine; installing it by its dialogs was not tried. The API for language servers is a preview of `VisualStudio.Extensibility`. If the tool cannot be started, for example because `dotnet selvage` is not installed for the solution, Visual Studio shows nothing of Selvage until it is started again; the build is not affected.

- The variable `SELVAGE_LSP_COMMAND` of the user names another command than `dotnet selvage`.
- Visual Studio does not tell an extension whether the user trusts a solution. Set the variable `SELVAGE_LSP_TRUST` of the user to `1` if you open only solutions whose code you would also run. Without it the server is not started, nothing is verified and nothing is shown.
