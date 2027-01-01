// The end of the extension, without VS Code and without the tool: `node --test test/deactivate.test.js`.
// Stand-ins take the place of VS Code, of the client library and of the server. The server is a process of its own that ends when the test tells it to.
"use strict";
const assert = require("node:assert");
const { spawn } = require("node:child_process");
const Module = require("node:module");
const test = require("node:test");

/** The extension in a VS Code that starts this command, with what it has shown and the client it has made. */
async function activated(command) {
  const shown = [];
  const disposable = { dispose() { } };
  let client;
  class LanguageClient {
    constructor(id, name, server) {
      this.server = server;
      this.stopped = new Promise(resolve => { this.hasStopped = resolve; });
      client = this;
    }

    // As the library does it: a function starts the process itself, anything else names the command.
    async start() {
      this.process = typeof this.server === "function" ? await this.server() : spawn(this.server.command, this.server.args, this.server.options);
      if (!this.process.pid) {
        await new Promise((_, reject) => this.process.once("error", reject));
      }
    }

    isRunning() { return !!this.process?.pid; }
    onNotification() { return disposable; }
    // It is over when the goodbye has been sent. The server can still run then.
    async stop() { this.hasStopped(); }
  }

  const standIns = {
    vscode: {
      StatusBarAlignment: { Left: 1 },
      window: { createStatusBarItem: () => ({ ...disposable, show() { } }), showWarningMessage: text => shown.push(text) },
      workspace: { getConfiguration: () => ({ get: () => command }), isTrusted: true, workspaceFolders: [] },
    },
    "vscode-languageclient/node": { LanguageClient },
  };
  const load = Module._load;
  Module._load = (name, ...rest) => standIns[name] ?? load(name, ...rest);
  try {
    const file = require.resolve("../extension.js");
    delete require.cache[file];
    const extension = require(file);
    await extension.activate({ subscriptions: [] });
    return { extension, client, shown };
  } finally {
    Module._load = load;
  }
}

// issue 544: on Windows `dotnet selvage` takes the service with it if it is ended from outside, and VS Code ends it when deactivate is over.
test("deactivate is over only after the process of the server has ended", async () => {
  const { extension, client } = await activated([process.execPath, "-e", "process.stdin.once('data', () => process.exit())"]);
  let over = false;
  const deactivated = Promise.resolve(extension.deactivate()).then(() => { over = true; });
  await client.stopped;
  // Whatever the extension does without waiting for the process is done after this.
  await new Promise(setImmediate);
  const early = over;
  client.process.stdin.write("end\n");
  await deactivated;
  assert.strictEqual(early, false, "The extension did not wait for the end of the server.");
});

// issue 544
test("a command that cannot be started is shown, and then nothing is waited for", async () => {
  const { extension, shown } = await activated(["no-such-command-of-selvage"]);
  assert.strictEqual(shown.length, 1);
  assert.match(shown[0], /^Selvage: 'no-such-command-of-selvage' cannot be started\. Install the tool, or name it in the user setting selvage\.command\./);
  assert.match(shown[0], /ENOENT/);
  await extension.deactivate();
});
