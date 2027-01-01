// What the developer does in VS Code after `selvage start`: write a method with its rule, build, make a mistake, see it, repair it, build again.
"use strict";
const assert = require("assert");
const { spawnSync } = require("child_process");
const fs = require("fs");
const path = require("path");
const vscode = require("vscode");

const code = `using Selvage;

namespace Shop;

public static class Amounts
{
    [Verify]
    public static long Outstanding(long total, long paid)
    {
        Spec.Requires(total >= 0L && paid >= 0L);
        Spec.Ensures((long result) => result >= 0L);
        return total > paid ? checked(total - paid) : 0L;
    }
}
`;
const right = "return total > paid ? checked(total - paid) : 0L;";
const broken = "return checked(total - paid);";

exports.run = async () => {
  const project = vscode.Uri.joinPath(vscode.workspace.workspaceFolders[0].uri, "Shop");
  const step = text => console.log("STEP " + text);

  const extension = vscode.extensions.getExtension("simon-ai-labs.selvage");
  assert.ok(extension, "`selvage start` has not installed the extension.");
  assert.strictEqual(extension.packageJSON.version, process.env.SELVAGE_TEST_VERSION.split("-")[0]);
  step("the extension is installed");

  const uri = vscode.Uri.joinPath(project, "Amounts.cs");
  await vscode.workspace.fs.writeFile(uri, new Uint8Array());
  const document = await vscode.workspace.openTextDocument(uri);
  const editor = await vscode.window.showTextDocument(document);
  await extension.activate();
  assert.ok(extension.exports.running(), "`dotnet selvage lsp` of the repository does not run.");
  assert.ok(await editor.edit(e => e.insert(new vscode.Position(0, 0), code)));
  assert.ok(await document.save());
  step("a method with its rule is written");

  const build = () => {
    const run = spawnSync(vscode.workspace.getConfiguration("selvage").get("command")[0], ["build", "Shop", "-tl:off", "--disable-build-servers"], { cwd: path.dirname(project.fsPath), encoding: "utf8" });
    return [run.status, run.stdout + run.stderr];
  };
  const [first, said] = build();
  assert.strictEqual(first, 0, said);
  assert.match(said, /Selvage: all rules of Shop are proven/);
  step("the build has proven it");

  // Each question is answered by the server, so this waits for what it says and not for a time.
  const until = async test => {
    while (!test()) {
      await vscode.commands.executeCommand("vscode.executeCodeLensProvider", uri, 10);
    }
  };
  const status = () => [...extension.exports.states.values()][0];
  const found = () => vscode.languages.getDiagnostics(uri).filter(d => d.source === "Selvage");
  const replace = (from, to) => editor.edit(e => {
    const start = document.getText().indexOf(from);
    e.replace(new vscode.Range(document.positionAt(start), document.positionAt(start + from.length)), to);
  });
  const proven = () => status()?.state === "Judged" && status().rules === 1 && status().proven === 1 && found().length === 0;
  await until(proven);
  step("the editor knows the new method after the build");

  assert.ok(await replace(right, broken));
  await until(() => found().length > 0);
  const [mark] = found();
  assert.strictEqual(mark.code, "SEL2001");
  assert.match(mark.message, /total = 0, paid = 1/);
  assert.strictEqual(document.getText(mark.range), "return");
  assert.ok(document.isDirty, "Nothing was saved.");
  step("the mistake is marked before it is saved: " + mark.message);

  assert.ok(await replace(broken, right));
  await until(proven);
  assert.match((await vscode.commands.executeCommand("vscode.executeCodeLensProvider", uri, 10))[0].command.title, /proven for this text, only a build confirms it/);
  step("the repair is proven for this text");
  fs.writeFileSync(process.env.TRACE_FLAG, "");

  assert.ok(await document.save());
  const [last, output] = build();
  assert.strictEqual(last, 0, output);
  assert.ok(fs.readFileSync(vscode.Uri.joinPath(project, "selvage.proofs.json").fsPath, "utf8").includes("Amounts::Outstanding"));
  step("the build confirms it, and its proof is ready to be committed");
};
