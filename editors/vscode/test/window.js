// The window of a VS Code that was started with --remote-debugging-port=0, for tests that act in it as a person does.
"use strict";
const fs = require("fs");
const path = require("path");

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
      // Otherwise Node.js would end without an error while somebody waits for an answer.
      socket.onclose = () => { for (const answer of waiting.values()) { answer({ error: "The window has gone." }); } };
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
      // Like a click on the cross of the window. It has no answer, because the window is gone then.
      const closeWindow = () => socket.send(JSON.stringify({ id: ++last, method: "Runtime.evaluate", params: { expression: "window.close()" } }));
      return { ask, until, close: () => socket.close(), closeWindow };
    }

    await pause();
  }
}

module.exports = { attach };
