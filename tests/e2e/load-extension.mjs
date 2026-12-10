// Starts a Chromium browser (Edge, Chrome) with --remote-debugging-pipe and loads an unpacked extension through the
// DevTools protocol (Extensions.loadUnpacked). Branded Chrome and Edge builds ignore --load-extension; this is the
// documented replacement for automation. Used by tabs-e2e.ps1 when --load-extension does not work.
//
//   node load-extension.mjs <browser.exe> <extension folder> [browser args...]
//
// Prints "LOADED <extension id>" or "FAILED <reason>", then stays alive: the browser keeps its end of the pipe.
import { spawn } from "node:child_process";

const [exe, extension, ...browserArgs] = process.argv.slice(2);
if (!exe || !extension) {
  console.log("FAILED usage: node load-extension.mjs <browser.exe> <extension folder> [browser args...]");
  process.exit(2);
}

const child = spawn(exe, ["--remote-debugging-pipe", "--enable-unsafe-extension-debugging", ...browserArgs], {
  stdio: ["ignore", "inherit", "inherit", "pipe", "pipe"],
});
child.on("exit", (code) => {
  console.log(`EXITED ${code}`);
  process.exit(0);
});

// The browser reads commands from fd 3 and writes replies to fd 4, each a JSON message ending in a NUL.
const toBrowser = child.stdio[3];
const fromBrowser = child.stdio[4];
fromBrowser.setEncoding("utf8");
const pending = new Map();
let buffer = "";
let nextId = 0;
fromBrowser.on("data", (chunk) => {
  buffer += chunk;
  let end;
  while ((end = buffer.indexOf("\0")) >= 0) {
    const message = JSON.parse(buffer.slice(0, end));
    buffer = buffer.slice(end + 1);
    const resolve = pending.get(message.id);
    if (resolve) {
      pending.delete(message.id);
      resolve(message);
    }
  }
});

function send(method, params = {}) {
  const id = ++nextId;
  return new Promise((resolve) => {
    pending.set(id, resolve);
    toBrowser.write(JSON.stringify({ id, method, params }) + "\0");
  });
}

const timeout = setTimeout(() => console.log("FAILED no answer from the browser within 60 seconds"), 60_000);
const version = await send("Browser.getVersion");
console.log(`BROWSER ${JSON.stringify(version.result ?? version.error)}`);
const loaded = await send("Extensions.loadUnpacked", { path: extension });
clearTimeout(timeout);
console.log(loaded.error ? `FAILED ${JSON.stringify(loaded.error)}` : `LOADED ${loaded.result.id}`);

// Stay alive until killed, so the browser keeps its debugging pipe.
setInterval(() => {}, 60_000);
