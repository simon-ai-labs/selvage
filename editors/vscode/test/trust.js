// Trust as a person gives and takes it, with clicks in the window of a real VS Code and the real tool:
//   node test/trust.js <selvage.dll> <project directory with a built Delivery.csproj and Code.cs> <extension.vsix>
// The extension is installed: VS Code activates one under development even without trust, and then only the server refuses.
// The project holds a mistake. Without trust nothing is started and nothing is shown, with trust the mistake is, and without it again nothing is.
"use strict";
const { spawn, spawnSync } = require("child_process");
const fs = require("fs");
const os = require("os");
const path = require("path");

const right = "return total > paid ? checked(total - paid) : 0L;";
const broken = "return checked(total - paid);";

/** Notes that the tool was started, and starts it. */
function serve([note, file, ...args]) {
  fs.appendFileSync(note, "started\n");
  spawn(file, args, { stdio: "inherit" }).on("exit", code => process.exit(code ?? 1));
}

/** Asks the window of VS Code over its own debugging protocol. */
async function attach(data, ended) {
  const file = data + path.sep + "DevToolsActivePort";
  const pause = () => new Promise(go => setTimeout(go, 200));
  for (;;) {
    if (ended()) {
      throw new Error("VS Code has ended.");
    }

    const port = fs.existsSync(file) ? fs.readFileSync(file, "utf8").split("\n")[0] : null;
    const pages = port ? await fetch(`http://127.0.0.1:${port}/json/list`).then(r => r.json(), () => []) : [];
    const page = pages.find(p => p.type === "page" && p.url.includes("workbench"));
    if (page) {
      const socket = new WebSocket(page.webSocketDebuggerUrl);
      await new Promise((go, no) => { socket.onopen = go; socket.onerror = no; });
      const waiting = new Map();
      socket.onmessage = m => { const said = JSON.parse(m.data); waiting.get(said.id)?.(said); waiting.delete(said.id); };
      let last = 0;
      const ask = expression => new Promise((go, no) => {
        waiting.set(++last, said => said.result?.exceptionDetails || said.error ? no(new Error(JSON.stringify(said))) : go(said.result.result.value));
        socket.send(JSON.stringify({ id: last, method: "Runtime.evaluate", params: { expression, returnByValue: true } }));
      });
      const until = async expression => {
        for (;;) {
          const value = await ask(expression);
          if (value) {
            return value;
          }

          if (ended()) {
            throw new Error("VS Code has ended.");
          }

          await pause();
        }
      };
      return { ask, until, close: () => socket.close() };
    }

    await pause();
  }
}

async function main() {
  const { downloadAndUnzipVSCode } = require("@vscode/test-electron");
  const [tool, project, vsix] = process.argv.slice(2, 5).map(p => fs.realpathSync(p));
  if (!vsix) {
    throw new Error("Usage: node test/trust.js <selvage.dll> <project directory> <extension.vsix>");
  }

  const windows = process.platform === "win32";
  const dotnet = (process.env.PATH ?? "").split(path.delimiter).map(d => d + path.sep + (windows ? "dotnet.exe" : "dotnet")).find(f => fs.existsSync(f));
  const data = fs.mkdtempSync(fs.realpathSync(os.tmpdir()) + path.sep + "selvage-trust-");
  const note = data + path.sep + "started.txt";
  fs.mkdirSync(data + path.sep + "User");
  fs.writeFileSync(data + path.sep + "User" + path.sep + "settings.json", JSON.stringify({
    "selvage.command": [process.execPath, __filename, "serve", note, dotnet, tool],
    // The question at the start is left out; the test answers it later, in the page on trust.
    "security.workspace.trust.startupPrompt": "never", "security.workspace.trust.banner": "always", "workbench.startupEditor": "none",
  }));
  const source = project + path.sep + "Code.cs";
  const saved = fs.readFileSync(source, "utf8");
  if (!saved.includes(right)) {
    throw new Error("Code.cs does not hold the method Outstanding of the quickstart.");
  }

  const root = process.getuid?.() === 0 ? ["--no-sandbox"] : [];
  const own = ["--user-data-dir", data, "--extensions-dir", data + path.sep + "extensions", ...root];
  const executable = await downloadAndUnzipVSCode();
  // What the command `code` starts, without the script around it, which would need a shell on Windows.
  const home = path.dirname(executable);
  const [cli] = fs.globSync(["resources/app/out/cli.js", "*/resources/app/out/cli.js"], { cwd: home });
  if (spawnSync(executable, [home + path.sep + cli, "--install-extension", vsix, ...own], { stdio: "inherit", env: { ...process.env, ELECTRON_RUN_AS_NODE: "1" } }).status !== 0) {
    throw new Error("The extension was not installed.");
  }

  fs.writeFileSync(source, saved.replace(right, broken));
  const code = spawn(executable, [project, source, "--remote-debugging-port=0", "--disable-gpu", "--skip-welcome", ...own], { stdio: "ignore" });
  let over = false;
  code.on("exit", () => { over = true; });
  try {
    const { ask, until, close } = await attach(data, () => over);
    const click = text => until(`(() => { const found = [...document.querySelectorAll("a, .monaco-button")].find(e => e.textContent.trim() === ${JSON.stringify(text)} && e.offsetParent); found?.click(); return !!found; })()`);
    const status = `[...document.querySelectorAll(".statusbar-item")].map(e => e.textContent.trim()).find(t => t.includes("Selvage"))`;
    await until(`document.body?.textContent.includes("Restricted Mode") && !!document.querySelector(".view-lines")?.textContent.includes("Outstanding")`);
    if (await ask(status) || fs.existsSync(note)) {
      throw new Error("Something was started without trust: " + await ask(status));
    }

    console.log("Without trust: nothing is started.");
    await click("Manage");
    await click("Trust");
    console.log("With trust: " + await until(`(${status})?.includes("0 of 1 proven for this text") && ${status}`));
    if (!fs.existsSync(note)) {
      throw new Error("The tool was not started by this extension.");
    }

    await click("Don't Trust");
    await until(`document.body?.textContent.includes("Restricted Mode") && !(${status})`);
    console.log("Without trust again: nothing is shown.");
    close();
  } finally {
    fs.writeFileSync(source, saved);
    code.kill();
    spawnSync(dotnet, [tool, "live", "stop"], { stdio: "inherit" });
  }
}

if (process.argv[2] === "serve") {
  serve(process.argv.slice(3));
} else {
  main().then(() => process.exit(0), error => { console.error(error); process.exit(1); });
}
