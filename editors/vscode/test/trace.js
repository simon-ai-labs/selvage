// Only for the search of the cause: who still uses the directory of the journey after VS Code has ended. Not for main.
"use strict";
const { execFileSync, spawn } = require("child_process");
const fs = require("fs");
const path = require("path");
const readline = require("readline");

const dir = process.env.TRACE_DIR;
const say = text => console.log(`TRACE ${new Date().toISOString().slice(11, 23)} ${text}`);
let list;

exports.say = say;
exports.start = () => {
  spawn(path.join(dir, "Procmon64.exe"), ["/AcceptEula", "/Quiet", "/Minimized", "/BackingFile", path.join(dir, "trace.pml")], { detached: true, stdio: "ignore" }).unref();
  const script = `while ($true) { $t = (Get-Date).ToUniversalTime().ToString('HH:mm:ss.fff'); Get-CimInstance Win32_Process | ForEach-Object { "$t|$($_.ProcessId)|$($_.ParentProcessId)|$($_.CreationDate.ToUniversalTime().ToString('HH:mm:ss'))|$($_.Name)|$($_.CommandLine)" } | Add-Content '${path.join(dir, "processes.txt")}'; Start-Sleep -Milliseconds 300 }`;
  list = spawn("powershell", ["-NoProfile", "-Command", script], { stdio: "ignore" });
  say("the record is started");
};

exports.stop = async since => {
  list.kill();
  execFileSync(path.join(dir, "Procmon64.exe"), ["/AcceptEula", "/Terminate"], { stdio: "ignore" });
  const csv = path.join(dir, "trace.csv");
  execFileSync(path.join(dir, "Procmon64.exe"), ["/AcceptEula", "/Quiet", "/OpenLog", path.join(dir, "trace.pml"), "/SaveAs", csv], { stdio: "ignore" });
  say(`the record has ${(fs.statSync(path.join(dir, "trace.pml")).size / 1e6).toFixed(0)} MB`);

  const seen = new Map();
  for (const line of fs.readFileSync(path.join(dir, "processes.txt"), "utf8").split(/\r?\n/)) {
    const [time, pid, parent, created, name, ...command] = line.split("|");
    if (!pid) continue;
    const key = pid + created;
    const known = seen.get(key) ?? { pid, parent, created, name, command: command.join("|"), first: time };
    known.last = time;
    seen.set(key, known);
  }
  say("processes that were there after VS Code had ended:");
  for (const p of seen.values()) {
    if (p.last >= since && /selvage|vscode|dotnet|lean|lake|MSBuild|VBCS|code/i.test(p.name + p.command) && !/trace|Get-CimInstance/.test(p.command)) {
      console.log(`  ${p.pid} parent ${p.parent} created ${p.created} last seen ${p.last} ${p.name} ${p.command.slice(0, 260)}`);
    }
  }

  const uses = new Map();
  for await (const line of readline.createInterface({ input: fs.createReadStream(csv, "utf8") })) {
    if (!/selvage-journey-/i.test(line)) continue;
    const [time, name, pid, operation, file, result, detail] = line.replace(/^\uFEFF?"|"$/g, "").split('","');
    const at = file?.search(/selvage-journey-/i);
    if (!detail && !operation || at < 0) continue;
    const place = file.slice(at).split("\\").slice(1, 4).join("\\") || ".";
    const disposition = /Disposition: (\w+)/.exec(detail ?? "")?.[1] ?? "";
    const made = /OpenResult: (\w+)/.exec(detail ?? "")?.[1] ?? "";
    const key = [name, pid, operation, disposition, made, result, place].join(" | ");
    const use = uses.get(key) ?? { first: time, count: 0 };
    use.last = time;
    use.count++;
    uses.set(key, use);
  }
  say("uses of the directory, without those of the deletion itself:");
  const own = String(process.pid);
  for (const [key, use] of [...uses].filter(([k]) => k.split(" | ")[1] !== own && /CreateFile|WriteFile|CloseFile|Rename|Disposition/.test(k)).sort((a, b) => a[1].last < b[1].last ? 1 : -1).slice(0, 400)) {
    console.log(`  ${use.first} - ${use.last} ${use.count}x ${key}`);
  }
};
