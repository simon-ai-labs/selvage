// The way of issue 379 in the editor: a mistake that is never saved, its input at the return, the repair, and the commands. Waits for what the server says, never for a time.
"use strict";
const assert = require("assert");
const fs = require("fs");
const path = require("path");
const vscode = require("vscode");

const broken = "return checked(total - paid);";
const right = "return total > paid ? checked(total - paid) : 0L;";

function until(event, test) {
  return new Promise(resolve => {
    const done = value => { subscription.dispose(); resolve(value); };
    const subscription = event(() => { const value = test(); if (value) { done(value); } });
    const now = test();
    if (now) { done(now); }
  });
}

exports.run = async () => {
  const file = path.join(vscode.workspace.workspaceFolders[0].uri.fsPath, "Code.cs");
  const saved = fs.readFileSync(file, "utf8");
  assert.ok(saved.includes(right));
  const uri = vscode.Uri.file(file);
  const extension = vscode.extensions.getExtension("simon-ai-labs.selvage");
  const document = await vscode.workspace.openTextDocument(uri);
  const editor = await vscode.window.showTextDocument(document);
  await extension.activate();
  assert.ok(extension.exports.running(), "The language server does not run.");
  const found = () => vscode.languages.getDiagnostics(uri).filter(d => d.source === "Selvage");
  const replace = (from, to) => editor.edit(e => {
    const start = document.getText().indexOf(from);
    e.replace(new vscode.Range(document.positionAt(start), document.positionAt(start + from.length)), to);
  });
  const lens = async () => (await vscode.commands.executeCommand("vscode.executeCodeLensProvider", uri, 10)).map(l => l.command?.title);

  assert.ok(await replace(right, broken));
  const [shown] = await until(vscode.languages.onDidChangeDiagnostics, () => found().length > 0 && found());
  assert.strictEqual(shown.code, "SEL2001");
  assert.match(shown.message, /total = 0, paid = 1/);
  assert.strictEqual(shown.range.start.line, document.positionAt(document.getText().indexOf(broken)).line);
  assert.deepStrictEqual(await lens(), ["Selvage: refuted for this text"]);

  assert.ok(await replace(broken, right));
  await until(vscode.languages.onDidChangeDiagnostics, () => found().length === 0);
  const states = extension.exports.states;
  await vscode.commands.executeCommand("selvage.recheck");
  // The status is asked again and again. Each question is answered by the server, so this waits for its state and not for a time.
  while ([...states.values()][0]?.state !== "Judged") {
    await vscode.commands.executeCommand("vscode.executeCodeLensProvider", uri, 10);
  }

  assert.deepStrictEqual([...states.values()].map(s => [s.proven, s.rules]), [[1, 1]]);
  assert.deepStrictEqual(await lens(), ["Selvage: proven for this text, only a build confirms it"]);

  await vscode.commands.executeCommand("selvage.pause");
  assert.deepStrictEqual(await lens(), []);
  await vscode.commands.executeCommand("selvage.resume");
  assert.strictEqual(fs.readFileSync(file, "utf8"), saved, "The file on the disk was never written.");
  console.log("The extension showed the input, took it back after the repair and followed its commands.");
};
