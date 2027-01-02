// The way of issue 379 in the editor: a mistake that is never saved, its input at the return, text that is no C#, the repair, the commands, the setting of the project, and at last a saved mistake that stops the build. Waits for what the server says, never for a time.
"use strict";
const assert = require("assert");
const { spawnSync } = require("child_process");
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
  const extension = vscode.extensions.getExtension("simon-ai-labs.selvage-live-verification");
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

  // Text that does not compile is judged by nobody, and it takes the message about the text before away.
  const states = extension.exports.states;
  const state = async name => {
    // The status is asked again and again. Each question is answered by the server, so this waits for its state and not for a time.
    while ([...states.values()][0]?.state !== name) {
      await vscode.commands.executeCommand("vscode.executeCodeLensProvider", uri, 10);
    }

    return [...states.values()][0];
  };
  assert.ok(await replace(broken, "return checked(total - ;"));
  await state("Incomplete");
  assert.deepStrictEqual([found(), await lens()], [[], []]);

  assert.ok(await replace("return checked(total - ;", right));
  await until(vscode.languages.onDidChangeDiagnostics, () => found().length === 0);
  await vscode.commands.executeCommand("selvage.recheck");
  await state("Judged");

  assert.deepStrictEqual([...states.values()].map(s => [s.proven, s.rules]), [[1, 1]]);
  assert.deepStrictEqual(await lens(), ["Selvage: proven for this text, only a build confirms it"]);

  await vscode.commands.executeCommand("selvage.pause");
  assert.deepStrictEqual(await lens(), []);
  await vscode.commands.executeCommand("selvage.resume");
  await state("Judged");

  // The project says no while a mistake is shown: the message goes, and no command brings it back. Then the mistake typed meanwhile is found.
  const config = path.join(path.dirname(file), "selvage.config");
  assert.ok(!fs.existsSync(config));
  try {
    assert.ok(await replace(right, broken));
    await until(vscode.languages.onDidChangeDiagnostics, () => found().length > 0);
    fs.writeFileSync(config, '{"liveVerification":false}');
    await state("Off");
    await vscode.commands.executeCommand("selvage.recheck");
    await state("Off");
    assert.deepStrictEqual([found(), await lens()], [[], []]);
    fs.writeFileSync(config, '{"liveVerification":"no"}');
    assert.match((await state("Unavailable")).text, /^SEL4031/);
    // The server says the state first and the message at the file after it.
    await until(vscode.languages.onDidChangeDiagnostics, () => vscode.languages.getDiagnostics(vscode.Uri.file(config)).filter(d => d.code === "SEL4031").length === 1);
    fs.writeFileSync(config, '{"liveVerification":true}');
    await until(vscode.languages.onDidChangeDiagnostics, () => found().length > 0);
  } finally {
    fs.rmSync(config, { force: true });
  }

  assert.strictEqual(fs.readFileSync(file, "utf8"), saved, "The file on the disk was never written.");

  // Only the build decides: it stops at the saved mistake with the same input, and passes after the repair.
  const build = () => {
    const run = spawnSync(vscode.workspace.getConfiguration("selvage").get("command")[0], ["build", "-tl:off", "--disable-build-servers"], { cwd: path.dirname(file), encoding: "utf8" });
    return [run.status, run.stdout + run.stderr];
  };
  try {
    assert.ok(await document.save());
    const [stopped, why] = build();
    assert.notStrictEqual(stopped, 0, why);
    assert.match(why, /Code\.cs\(\d+,\d+\): error SEL2001: .*total = 0, paid = 1/);
    assert.ok(await replace(broken, right));
    assert.ok(await document.save());
    const [passed, output] = build();
    assert.strictEqual(passed, 0, output);
  } finally {
    fs.writeFileSync(file, saved);
  }

  console.log("The extension showed the input, took it back after the repair, followed its commands and the setting of the project, and the build decided the same.");
};
