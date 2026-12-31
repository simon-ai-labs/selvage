// Runs the extension in a real VS Code with the real tool:
//   node test/run.js <selvage.dll> <project directory with a built Delivery.csproj and Code.cs>
// With thread.js as a third argument it measures the work on the thread of the extensions instead.
// On a machine without a screen: xvfb-run -a node test/run.js ...
"use strict";
const fs = require("fs");
const os = require("os");
const path = require("path");
const { runTests } = require("@vscode/test-electron");

async function main() {
  // nosemgrep: javascript.lang.security.audit.path-traversal.path-join-resolve-traversal.path-join-resolve-traversal - the caller of this test names its own files
  const [tool, project] = process.argv.slice(2, 4).map(p => path.resolve(p));
  if (!project) {
    throw new Error("Usage: node test/run.js <selvage.dll> <project directory>");
  }

  // VS Code takes the search path of the login shell, which can find another .NET than this shell does.
  // nosemgrep: javascript.lang.security.audit.path-traversal.path-join-resolve-traversal.path-join-resolve-traversal - a fixed name in the search path of the caller
  const dotnet = (process.env.PATH ?? "").split(path.delimiter).map(d => path.join(d, process.platform === "win32" ? "dotnet.exe" : "dotnet")).find(f => fs.existsSync(f));
  const data = fs.mkdtempSync(path.join(os.tmpdir(), "selvage-vscode-"));
  fs.mkdirSync(path.join(data, "User"), { recursive: true });
  // The command is a setting of the machine, so it stands in the settings of the user and not of the workspace.
  fs.writeFileSync(path.join(data, "User", "settings.json"), JSON.stringify({ "selvage.command": [dotnet, tool], "security.workspace.trust.enabled": false }));
  const root = process.getuid?.() === 0 ? ["--no-sandbox"] : [];
  await runTests({
    extensionDevelopmentPath: path.resolve(__dirname, ".."),
    extensionTestsPath: path.join(__dirname, process.argv[4] === "thread.js" ? "thread.js" : "suite.js"),
    launchArgs: [project, "--user-data-dir", data, "--disable-extensions", "--disable-gpu", ...root],
  });
}

main().catch(error => { console.error(error); process.exit(1); });
