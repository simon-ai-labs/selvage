// The way of a developer from nothing to a proven rule, with the release files and nothing from this repository:
//   node test/journey.js <directory with the packages> <Selvage.VSCode.<version>.vsix>
// An empty class library, `selvage start`, and then VS Code with the extension that `selvage start` has installed; journey-suite.js types there. At last a window is opened and closed again.
// Two things differ from a person: the extension comes from a file and not from the release, and the workspace is trusted by a setting and not by a click.
"use strict";
const assert = require("assert");
const { execFileSync, spawn } = require("child_process");
const fs = require("fs");
const os = require("os");
const path = require("path");
const { downloadAndUnzipVSCode, resolveCliArgsFromVSCodeExecutablePath, runTests } = require("@vscode/test-electron");
const { attach } = require("./window.js");

const windows = process.platform === "win32";

async function main() {
  const [packages, vsix] = process.argv.slice(2).map(p => fs.realpathSync(p));
  if (!vsix) {
    throw new Error("Usage: node test/journey.js <directory with the packages> <extension.vsix>");
  }

  const version = fs.readdirSync(packages).map(f => /^Selvage\.(\d.*)\.nupkg$/.exec(f)?.[1]).find(v => v);
  const work = fs.mkdtempSync(path.join(fs.realpathSync(os.tmpdir()), "selvage-journey-"));
  const [repository, data, extensions, bin] = ["repository", "data", "extensions", "bin"].map(name => {
    const directory = work + path.sep + name;
    fs.mkdirSync(directory);
    return directory;
  });

  // The command `code` of this VS Code, with a profile of its own.
  const executable = await downloadAndUnzipVSCode();
  const [cli] = resolveCliArgsFromVSCodeExecutablePath(executable);
  const root = process.getuid?.() === 0 ? ["--no-sandbox"] : [];
  const own = ["--user-data-dir", data, "--extensions-dir", extensions, ...root];
  fs.writeFileSync(bin + path.sep + (windows ? "code.cmd" : "code"), windows ? `@call "${cli}" ${own.map(a => `"${a}"`).join(" ")} %*\r\n` : `#!/bin/sh\nexec "${cli}" ${own.map(a => `"${a}"`).join(" ")} "$@"\n`, { mode: 0o755 });

  // Nothing of this machine helps: no cached package and no Selvage. Lean is kept if the caller names a SELVAGE_HOME.
  // And nothing of .NET stays: otherwise `dotnet new` starts an MSBuild server that outlives the test. Four minutes later the server writes its telemetry into DOTNET_CLI_HOME,
  // and if the directory is being deleted at that moment, it is there again and the deletion fails.
  const env = { ...process.env, PATH: bin + path.delimiter + process.env.PATH, NUGET_PACKAGES: work + path.sep + "packages", DOTNET_CLI_HOME: work + path.sep + "cli", SELVAGE_HOME: process.env.SELVAGE_HOME ?? work + path.sep + "home", DOTNET_NOLOGO: "1", DOTNET_CLI_UI_LANGUAGE: "en", MSBUILDDISABLENODEREUSE: "1" };
  const run = (file, ...args) => execFileSync(file, args, { cwd: repository, env, stdio: "inherit" });
  fs.writeFileSync(repository + path.sep + "nuget.config", `<configuration><packageSources><clear /><add key="release-files" value="${packages}" /><add key="nuget.org" value="https://api.nuget.org/v3/index.json" /></packageSources></configuration>`);

  run("git", "init", "--quiet");
  run("dotnet", "new", "classlib", "--output", "Shop", "--framework", "net11.0");
  run("dotnet", "tool", "exec", "selvage", "--version", version, "--yes", "--", "start", "--yes", "--editor", "vscode", "--extension", vsix);

  // VS Code takes the search path of the login shell, which can find another .NET than this shell does. The setting names that one; the tool is the one of the repository.
  const dotnet = (process.env.PATH ?? "").split(path.delimiter).map(d => d + path.sep + (windows ? "dotnet.exe" : "dotnet")).find(f => fs.existsSync(f));
  fs.mkdirSync(data + path.sep + "User", { recursive: true });
  fs.writeFileSync(data + path.sep + "User" + path.sep + "settings.json", JSON.stringify({ "selvage.command": [dotnet, "selvage"], "security.workspace.trust.enabled": false }));
  try {
    await runTests({
      vscodeExecutablePath: executable,
      extensionDevelopmentPath: path.join(__dirname, "empty"),
      extensionTestsPath: path.join(__dirname, "journey-suite.js"),
      extensionTestsEnv: { ...env, SELVAGE_TEST_VERSION: version },
      launchArgs: [repository, "--disable-gpu", ...own],
    });
  } finally {
    run("dotnet", "selvage", "live", "stop");
  }

  // issue 544: the developer comes back and closes the window. The service stays for the other editors, also on Windows. A test run as above ends VS Code in another way.
  // A Linux that does not let every program build a sandbox ends VS Code at once without the first option; the library for the run above sets it as well.
  const code = spawn(executable, ["--no-sandbox", repository, repository + path.sep + "Shop" + path.sep + "Amounts.cs", "--remote-debugging-port=0", "--disable-gpu", "--skip-welcome", ...own], { env, stdio: "ignore" });
  let over = false;
  const closed = new Promise(go => code.once("exit", () => { over = true; go(); }));
  const { until, closeWindow } = await attach(data, () => over);
  await until(`[...document.querySelectorAll(".statusbar-item")].some(e => e.textContent.includes("Selvage: 1 proven for this text"))`);
  closeWindow();
  await closed;
  const stopped = execFileSync("dotnet", ["selvage", "live", "stop"], { cwd: repository, env, encoding: "utf8" });
  assert.match(stopped, /was stopped/, "The service ended together with the window.");
  console.log("The window was closed, and the service was still there.");

  fs.rmSync(work, { recursive: true, force: true, maxRetries: 10 });
}

main().catch(error => { console.error(error); process.exit(1); });
