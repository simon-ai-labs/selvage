// The thin client of `selvage lsp`. It starts the server, shows its state and passes the commands on. It decides nothing about a rule.
"use strict";
const vscode = require("vscode");
const { LanguageClient } = require("vscode-languageclient/node");

// The names of LiveState in src/Selvage.Cli/Lsp/LspServer.cs.
const icons = {
  Pending: "$(ellipsis)", Checking: "$(sync~spin)", Judged: "$(check)", Incomplete: "$(question)", Unavailable: "$(warning)",
  Off: "$(circle-slash)", Untrusted: "$(shield)", Paused: "$(debug-pause)",
};

let client;

/** The text of the status bar. "proven" is said only if every rule is, and only about the text at hand. */
function describe(status) {
  if (status.state !== "Judged") {
    return `${icons[status.state] ?? "$(question)"} Selvage: ${status.state.toLowerCase()}`;
  }

  return status.proven === status.rules ? `$(check) Selvage: ${status.proven} proven for this text` : `$(error) Selvage: ${status.proven} of ${status.rules} proven for this text`;
}

async function activate(context) {
  const [command, ...args] = vscode.workspace.getConfiguration("selvage").get("command");
  const cwd = vscode.workspace.workspaceFolders?.find(f => f.uri.scheme === "file")?.uri.fsPath;
  const bar = vscode.window.createStatusBarItem("selvage.status", vscode.StatusBarAlignment.Left);
  bar.name = "Selvage";
  bar.command = "selvage.status";
  context.subscriptions.push(bar);

  const states = new Map();
  client = new LanguageClient("selvage", "Selvage", { command, args: [...args, "lsp", "--stdio"], options: { cwd } }, {
    documentSelector: [{ scheme: "file", language: "csharp" }],
    // VS Code does not activate this extension in a workspace that the user does not trust.
    initializationOptions: { trusted: vscode.workspace.isTrusted },
    middleware: {
      executeCommand: async (name, values, next) => {
        const result = await next(name, values);
        if (name === "selvage.status") {
          const lines = (result ?? []).map(s => `${vscode.workspace.asRelativePath(s.project)}: ${describe(s).replace(/^\$\([^)]*\) Selvage: /, "")}${s.text ? ". " + s.text : ""}`);
          vscode.window.showInformationMessage(lines.length > 0 ? lines.join("\n") : "Selvage: no document of a project with rules is open. A project has to be built once.");
        }

        return result;
      },
    },
  });
  context.subscriptions.push(client.onNotification("selvage/status", status => {
    states.set(status.project, status);
    bar.text = describe(status);
    bar.tooltip = [...states.values()].map(s => `${s.project}: ${s.state}${s.text ? " (" + s.text + ")" : ""}`).join("\n") + "\nOnly a build confirms a proof.";
    bar.show();
  }));
  try {
    await client.start();
  } catch (error) {
    vscode.window.showWarningMessage(`Selvage: '${[command, ...args].join(" ")}' cannot be started. Install the tool, or name it in the user setting selvage.command. ${error.message}`);
  }

  return { states, running: () => client.isRunning() };
}

const deactivate = () => client?.isRunning() ? client.stop() : undefined;

module.exports = { activate, deactivate, describe };
