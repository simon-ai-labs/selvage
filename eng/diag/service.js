// Temporary experiment: which end of an editor ends the service of Selvage as well?
//   node service.js <repository with the tool and a built project Shop> direct|window [<vsix> <other extension.js or ->]
"use strict";
const { spawn, spawnSync } = require("child_process");
const fs = require("fs"), os = require("os"), path = require("path");
const windows = process.platform === "win32";
const [mode, repository, ...rest] = process.argv.slice(2);
const sleep = ms => new Promise(go => setTimeout(go, ms));
const dotnet = (...args) => spawnSync("dotnet", args, { cwd: repository, encoding: "utf8" });
const status = () => { const r = dotnet("selvage", "live", "status"); return /does not run/.test(r.stdout) ? "GONE" : r.status === 0 ? "runs" : "?? " + r.stdout + r.stderr; };
const stop = () => dotnet("selvage", "live", "stop");
const processes = () => windows
  ? spawnSync("powershell", ["-NoProfile", "-Command", "Get-CimInstance Win32_Process -Filter \"Name='dotnet.exe' or Name='selvage.exe'\" | ForEach-Object { \"$($_.ProcessId) parent $($_.ParentProcessId) $($_.CommandLine)\" }"], { encoding: "utf8" }).stdout.trim()
  : spawnSync("sh", ["-c", "ps -eo pid,ppid,args | grep '[s]elvage'"], { encoding: "utf8" }).stdout.trim();

// An editor of its own process, so that it can end like one. It opens the document and says when the service has answered.
async function editor(way, command, detached) {
  const server = spawn(command[0], [...command.slice(1), "lsp", "--stdio"], { cwd: repository, detached, windowsHide: true });
  server.stderr.pipe(process.stderr);
  const send = m => { const text = JSON.stringify({ jsonrpc: "2.0", ...m }); server.stdin.write(`Content-Length: ${Buffer.byteLength(text)}\r\n\r\n${text}`); };
  const file = path.join(repository, "Shop", "Amounts.cs");
  const uri = require("url").pathToFileURL(file).href;
  let buffer = Buffer.alloc(0), hear = () => { };
  const waiting = new Map();
  const answer = id => new Promise(go => waiting.set(id, go));
  const judged = new Promise(go => { hear = go; });
  server.stdout.on("data", d => {
    buffer = Buffer.concat([buffer, d]);
    for (;;) {
      const at = buffer.indexOf("\r\n\r\n"); if (at < 0) return;
      const length = Number(/Content-Length: (\d+)/i.exec(buffer.toString("utf8", 0, at))[1]);
      if (buffer.length < at + 4 + length) return;
      const m = JSON.parse(buffer.toString("utf8", at + 4, at + 4 + length)); buffer = buffer.subarray(at + 4 + length);
      if (m.method && m.id !== undefined) send({ id: m.id, result: null });
      else if (m.id !== undefined) waiting.get(m.id)?.(m);
      if (m.method === "selvage/status" && ["Judged", "Incomplete", "Unavailable"].includes(m.params.state)) hear(m.params);
    }
  });
  const ended = new Promise(go => server.once("exit", (code, signal) => go(`${code ?? signal}`)));
  const initialized = answer(1);
  send({ id: 1, method: "initialize", params: { processId: process.pid, rootUri: null, capabilities: {}, initializationOptions: { trusted: true } } });
  await initialized;
  send({ method: "initialized", params: {} });
  send({ method: "textDocument/didOpen", params: { textDocument: { uri, languageId: "csharp", version: 1, text: fs.readFileSync(file, "utf8") } } });
  const s = await judged;
  process.stdout.write(`   ${s.state}${s.text ? " (" + s.text.slice(0, 90) + ")" : ""}; `);
  const goodbye = async () => { const a = answer(2); send({ id: 2, method: "shutdown" }); await a; send({ method: "exit" }); };
  if (way === "waits") { await goodbye(); process.stdout.write(`server ended with ${await ended}; `); }
  else if (way === "goodbye") { await goodbye(); await new Promise(go => server.stdin.end(go)); }
  else if (way === "killed") { spawnSync(windows ? "taskkill" : "kill", windows ? ["/F", "/PID", `${server.pid}`] : ["-9", `${server.pid}`]); await ended; }
  process.exit(0);
}

async function direct(times) {
  const tool = JSON.parse(fs.readFileSync([path.join(repository, "dotnet-tools.json"), path.join(repository, ".config", "dotnet-tools.json")].find(f => fs.existsSync(f)), "utf8")).tools.selvage.version;
  const packages = process.env.NUGET_PACKAGES;
  const dll = [path.join(packages, "selvage", tool, "tools", "net11.0", "any", "selvage.dll")];
  const cases = [
    ["dotnet selvage lsp; goodbye, then the editor WAITS for the end of the server", "waits", ["dotnet", "selvage"], false],
    ["dotnet selvage lsp; goodbye, then the editor ends AT ONCE", "goodbye", ["dotnet", "selvage"], false],
    ["dotnet selvage lsp; the editor ends WITHOUT A GOODBYE", "crash", ["dotnet", "selvage"], false],
    ["dotnet selvage lsp DETACHED; goodbye, then the editor ends at once", "goodbye", ["dotnet", "selvage"], true],
    ["dotnet selvage lsp DETACHED; the editor ends without a goodbye", "crash", ["dotnet", "selvage"], true],
    ["dotnet selvage lsp; the command dotnet is KILLED", "killed", ["dotnet", "selvage"], false],
    ["dotnet selvage.dll lsp, WITHOUT THE COMMAND; the editor ends at once after the goodbye", "goodbye", ["dotnet", ...dll], false],
    ["dotnet selvage.dll lsp, without the command; the editor ends without a goodbye", "crash", ["dotnet", ...dll], false],
  ];
  for (const [name, way, command, detached] of cases) {
    console.log(name);
    for (let i = 0; i < times; i++) {
      stop();
      const r = spawnSync(process.execPath, [__filename, "editor", repository, way, JSON.stringify(command), String(detached)], { stdio: ["ignore", "inherit", "inherit"] });
      await sleep(1500);
      console.log(`editor ${r.status}; RESULT service ${status()}`);
    }
  }
  stop();
  console.log("dotnet selvage live start, a command that ends by itself");
  const s = spawnSync("dotnet", ["selvage", "live", "start"], { cwd: repository, stdio: "ignore" });
  await sleep(1500);
  console.log(`   start ${s.status}; RESULT service ${status()}`);
  stop();
}

async function window(times, vsix, other) {
  const { downloadAndUnzipVSCode } = require(path.join(process.env.EXTENSION, "node_modules", "@vscode", "test-electron"));
  const executable = process.env.CODE ?? await downloadAndUnzipVSCode("1.151.1");
  const home = path.dirname(executable);
  const [cli] = fs.globSync(["resources/app/out/cli.js", "*/resources/app/out/cli.js"], { cwd: home });
  const data = fs.mkdtempSync(path.join(fs.realpathSync(os.tmpdir()), "selvage-window-"));
  fs.mkdirSync(path.join(data, "User"));
  fs.writeFileSync(path.join(data, "User", "settings.json"), JSON.stringify({ "selvage.command": [process.env.PATH.split(path.delimiter).map(d => path.join(d, windows ? "dotnet.exe" : "dotnet")).find(f => fs.existsSync(f)), "selvage"], "security.workspace.trust.enabled": false, "workbench.startupEditor": "none", "update.mode": "none", "telemetry.telemetryLevel": "off" }));
  const own = ["--user-data-dir", data, "--extensions-dir", path.join(data, "extensions"), ...(process.getuid?.() === 0 ? ["--no-sandbox"] : [])];
  if (spawnSync(executable, [path.join(home, cli), "--install-extension", vsix, ...own], { stdio: "inherit", env: { ...process.env, ELECTRON_RUN_AS_NODE: "1" } }).status !== 0) throw new Error("not installed");
  const installed = fs.globSync("extensions/simon-ai-labs.selvage-*/extension.js", { cwd: data }).map(f => path.join(data, f))[0];
  const before = fs.readFileSync(installed, "utf8");
  for (const [name, text] of [["the extension as it is", before], ...(other && other !== "-" ? [["the CHANGED extension", fs.readFileSync(other, "utf8")]] : [])]) {
    fs.writeFileSync(installed, text);
    for (const end of ["the window is closed", "VS Code is killed"]) {
      console.log(`VS Code, ${name}; ${end}`);
      for (let i = 0; i < times; i++) {
        stop();
        fs.rmSync(path.join(data, "DevToolsActivePort"), { force: true });
        const code = spawn(executable, [repository, path.join(repository, "Shop", "Amounts.cs"), "--remote-debugging-port=0", "--disable-gpu", "--skip-welcome", ...own], { stdio: process.env.LOUD ? "inherit" : "ignore", env: { ...process.env, VSCODE_CLI: "1" } }); code.once("exit", (c, s) => console.log(`   [VS Code ended: ${c} ${s}]`));
        const over = new Promise(go => code.once("exit", go));
        const page = await attach(data);
        const said = await page.until(`[...document.querySelectorAll(".statusbar-item")].map(e => e.textContent.trim()).find(t => /Selvage.*(proven|incomplete|unavailable)/.test(t))`);
        const ran = status();
        if (i === 0) console.log(processes().replace(/^/gm, "      "));
        if (end === "VS Code is killed") { windows ? spawnSync("taskkill", ["/F", "/PID", `${code.pid}`]) : code.kill("SIGKILL"); }
        else if (windows) { spawnSync("taskkill", ["/PID", `${code.pid}`]); }   // the same message as a click on the cross of the window
        else { page.close(); }
        const gone = await Promise.race([over.then(() => "ended"), sleep(20000).then(() => "STILL RUNS")]);
        await sleep(8000);
        console.log(`   ${said}; service before: ${ran}; VS Code ${gone}; RESULT service ${status()}`);
        if (gone !== "ended") { spawnSync("taskkill", ["/F", "/T", "/PID", `${code.pid}`]); }
      }
    }
  }
  const logs = fs.globSync("logs/*/window*/exthost/exthost.log", { cwd: data }).map(f => path.join(data, f));
  for (const f of logs) console.log(f.slice(data.length) + "\n" + fs.readFileSync(f, "utf8").split("\n").filter(l => /terminat|exiting|selvage/i.test(l)).map(l => "      " + l).join("\n"));
  stop();
}

async function attach(data) {
  const file = path.join(data, "DevToolsActivePort");
  for (;; await sleep(200)) {
    const port = fs.existsSync(file) ? fs.readFileSync(file, "utf8").split("\n")[0] : null;
    const pages = port ? await fetch(`http://127.0.0.1:${port}/json/list`).then(r => r.json(), () => []) : [];
    const page = pages.find(p => p.type === "page" && p.url.includes("workbench"));
    if (!page) continue;
    const socket = new WebSocket(page.webSocketDebuggerUrl);
    await new Promise((go, no) => { socket.onopen = go; socket.onerror = no; });
    const waiting = new Map(); let last = 0;
    socket.onmessage = m => { const said = JSON.parse(m.data); waiting.get(said.id)?.(said); waiting.delete(said.id); };
    const ask = expression => new Promise(go => { waiting.set(++last, said => go(said.result?.result?.value)); socket.send(JSON.stringify({ id: last, method: "Runtime.evaluate", params: { expression, returnByValue: true } })); });
    return { until: async e => { for (;;) { const v = await ask(e); if (v) return v; await sleep(200); } }, close: () => socket.send(JSON.stringify({ id: ++last, method: "Runtime.evaluate", params: { expression: "window.close()" } })) };
  }
}

if (mode === "editor") { editor(rest[0], JSON.parse(rest[1]), rest[2] === "true"); }
else if (mode === "direct") { direct(Number(rest[0] ?? 3)).then(() => process.exit(0)); }
else { window(Number(rest[0]), path.resolve(rest[1]), rest[2]).then(() => process.exit(0), e => { console.error(e); process.exit(1); }); }
