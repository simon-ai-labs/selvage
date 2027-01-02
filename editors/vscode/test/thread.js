// Measures what the extension does on the thread that the extensions of VS Code share, for each edit. No test: it asserts no time. Started by `node test/run.js <selvage.dll> <directory> thread.js`.
"use strict";
const fs = require("fs");
const path = require("path");
const { monitorEventLoopDelay } = require("perf_hooks");
const vscode = require("vscode");

const edits = 40;
const rank = (values, part) => [...values].sort((a, b) => a - b)[Math.ceil(values.length * part) - 1];
const round = value => Math.round(value * 100) / 100;

exports.run = async () => {
  const file = path.join(vscode.workspace.workspaceFolders[0].uri.fsPath, "Code.cs");
  const saved = fs.readFileSync(file, "utf8");
  const idle = () => new Promise(resolve => setTimeout(resolve, 2000));

  // One edit moves the method by a line, and is over when `judged` says so. The longest time in which the thread answered nobody counts, whoever kept it busy, VS Code itself too.
  const series = async (document, judged) => {
    const editor = await vscode.window.showTextDocument(document);
    const blocked = [];
    const delay = monitorEventLoopDelay({ resolution: 1 });
    await idle();
    for (let i = 0; i < edits; i++) {
      delay.reset();
      delay.enable();
      const over = judged();
      await editor.edit(e => e.insert(new vscode.Position(0, 0), "\n"));
      await over;
      delay.disable();
      blocked.push(Math.max(0, delay.max / 1e6 - 1));
    }

    return { medianMs: round(rank(blocked, 0.5)), p95Ms: round(rank(blocked, 0.95)), samplesMs: blocked.map(round) };
  };

  // The same text as plain text: the extension does not even start. An edit has nothing to wait for then, so it gets about the time that a verdict takes.
  const without = await series(await vscode.workspace.openTextDocument({ content: saved, language: "plaintext" }), () => new Promise(resolve => setTimeout(resolve, 1000)));
  const extension = vscode.extensions.getExtension("simon-ai-labs.selvage-live-verification");
  await extension.activate();
  const { states } = extension.exports;
  // Over is an edit when the service has said its last word, after the verdict.
  let over = () => { };
  const set = states.set;
  states.set = (project, status) => { set.call(states, project, status); if (status.state === "Judged" && status.prepared !== null) { over(); } return states; };
  const next = () => new Promise(resolve => { over = resolve; });
  const first = next();
  const document = await vscode.workspace.openTextDocument(file);
  await vscode.window.showTextDocument(document);
  await first;
  const verified = await series(document, next);
  if ([...states.values()].some(s => s.proven !== s.rules || s.rules === 0)) {
    throw new Error("A rule was not proven.");
  }

  if (fs.readFileSync(file, "utf8") !== saved) {
    throw new Error("The file was written.");
  }

  console.log("THREAD " + JSON.stringify({ vscode: vscode.version, edits, without, verified }));
};
