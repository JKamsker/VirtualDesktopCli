// Runs the real background.js against an in-memory fake of the tabs/windows APIs.
// Usage: node --test "extension/test/*.test.mjs"
import { test } from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import vm from "node:vm";

const source = readFileSync(new URL("../background.js", import.meta.url), "utf8");

function fakeBrowser({ userAgent = "Mozilla/5.0 Chrome/140.0 Safari/537.36 Edg/140.0" } = {}) {
  let nextWindowId = 100;
  const windows = new Map(); // id -> {id, focused, tabs: [tab]}
  const groups = new Map(); // id -> {id, windowId, title, color}
  let nextGroupId = 500;
  const sent = [];
  let onMessage = null;

  const tabById = (id) => {
    for (const w of windows.values()) {
      const tab = w.tabs.find((t) => t.id === id);
      if (tab) return tab;
    }
    throw new Error(`No tab with id: ${id}.`);
  };
  const reindex = (w) => w.tabs.forEach((t, i) => { t.index = i; t.windowId = w.id; });
  const detach = (id) => {
    for (const w of windows.values()) {
      const i = w.tabs.findIndex((t) => t.id === id);
      if (i >= 0) {
        const [tab] = w.tabs.splice(i, 1);
        tab.groupId = -1; // moving to another window drops the group, like Chromium
        reindex(w);
        if (w.tabs.length === 0) windows.delete(w.id);
        return tab;
      }
    }
    throw new Error(`No tab with id: ${id}.`);
  };

  const addWindow = (tabs) => {
    const w = { id: nextWindowId++, focused: false, tabs: [] };
    windows.set(w.id, w);
    for (const t of tabs) w.tabs.push({ active: false, pinned: false, groupId: -1, ...t });
    reindex(w);
    return w;
  };

  const chrome = {
    runtime: {
      lastError: undefined,
      getManifest: () => ({ version: "9.9.9" }),
      onStartup: { addListener() {} },
      onInstalled: { addListener() {} },
      connectNative: (name) => {
        assert.equal(name, "com.jkamsker.vd");
        return {
          postMessage: (m) => sent.push(structuredClone(m)),
          onMessage: { addListener: (fn) => { onMessage = fn; } },
          onDisconnect: { addListener() {} },
        };
      },
    },
    alarms: { create() {}, onAlarm: { addListener() {} } },
    windows: {
      getAll: async () => [...windows.values()].map((w) => ({ ...w, left: 0, top: 0, width: 800, height: 600, tabs: w.tabs.map((t) => ({ ...t })) })),
      create: async ({ tabId, incognito = false }) => {
        // Like Chromium: a window without `incognito` is a normal one, and a private tab cannot join it.
        if (!!tabById(tabId).incognito !== incognito) throw new Error("Tabs can only be moved between windows in the same profile.");
        const tab = detach(tabId);
        const w = addWindow([]);
        w.incognito = incognito;
        w.tabs.push(tab);
        reindex(w);
        return { id: w.id };
      },
      update: async (id, props) => { windows.get(id).focused = !!props.focused; return { id }; },
    },
    tabs: {
      get: async (id) => ({ ...tabById(id) }),
      move: async (ids, { windowId }) => {
        for (const id of ids) {
          const tab = detach(id);
          const w = windows.get(windowId);
          w.tabs.push(tab);
          reindex(w);
        }
      },
      update: async (id, props) => { const tab = tabById(id); Object.assign(tab, props); return { ...tab }; },
      remove: async (ids) => { for (const id of ids) detach(id); },
      group: async ({ tabIds, createProperties }) => {
        const id = nextGroupId++;
        groups.set(id, { id, windowId: createProperties.windowId, title: "", color: "grey" });
        for (const t of tabIds) tabById(t).groupId = id;
        return id;
      },
    },
    tabGroups: {
      query: async () => [...groups.values()],
      update: async (id, props) => Object.assign(groups.get(id), props),
    },
  };

  const context = vm.createContext({ chrome, navigator: { userAgent }, structuredClone, console });
  vm.runInContext(source, context);

  return {
    windows,
    groups,
    sent,
    addWindow,
    addGroup(windowId, title, color, tabIds) {
      const id = nextGroupId++;
      groups.set(id, { id, windowId, title, color });
      for (const t of tabIds) tabById(t).groupId = id;
      return id;
    },
    async call(method, params) {
      const id = sent.length + 1000;
      await onMessage({ id, method, params });
      return sent.find((m) => m.type === "response" && m.id === id);
    },
  };
}

test("says hello with protocol and browser name on connect", () => {
  const b = fakeBrowser();
  assert.deepEqual(
    { type: b.sent[0].type, protocol: b.sent[0].protocol, browser: b.sent[0].browser, version: b.sent[0].extensionVersion },
    { type: "hello", protocol: 1, browser: "edge", version: "9.9.9" });
});

test("detects firefox from the user agent", () => {
  const b = fakeBrowser({ userAgent: "Mozilla/5.0 (Windows NT 10.0; rv:140.0) Gecko/20100101 Firefox/140.0" });
  assert.equal(b.sent[0].browser, "firefox");
});

test("list returns windows, tabs and groups", async () => {
  const b = fakeBrowser();
  const w = b.addWindow([{ id: 1, title: "Jira", url: "https://x.atlassian.net/1", active: true }, { id: 2, title: "Docs", url: "https://learn.microsoft.com" }]);
  b.addGroup(w.id, "BILL", "blue", [1]);

  const { result } = await b.call("list");

  assert.equal(result.windows.length, 1);
  assert.deepEqual(result.windows[0].tabs.map((t) => [t.id, t.title, t.active]), [[1, "Jira", true], [2, "Docs", false]]);
  assert.equal(result.groups[0].title, "BILL");
  assert.equal(result.windows[0].tabs[0].groupId, result.groups[0].id);
});

test("move into a new window keeps order and recreates the group", async () => {
  const b = fakeBrowser();
  const source = b.addWindow([{ id: 1 }, { id: 2 }, { id: 3 }, { id: 4 }]);
  b.addGroup(source.id, "Orion", "red", [2, 3]);

  const { result, error } = await b.call("move", { tabIds: [3, 2], windowId: null });

  assert.equal(error, undefined);
  assert.equal(result.created, true);
  const target = b.windows.get(result.windowId);
  assert.deepEqual(target.tabs.map((t) => t.id), [3, 2]);
  const regrouped = [...b.groups.values()].find((g) => g.windowId === result.windowId);
  assert.equal(regrouped.title, "Orion");
  assert.equal(regrouped.color, "red");
  assert.ok(target.tabs.every((t) => t.groupId === regrouped.id));
});

test("move of a private tab into a new window opens a private window", async () => {
  const b = fakeBrowser();
  b.addWindow([{ id: 1, incognito: true }, { id: 2, incognito: true }]);

  const { result, error } = await b.call("move", { tabIds: [2], windowId: null });

  assert.equal(error, undefined);
  assert.equal(b.windows.get(result.windowId).incognito, true);
  assert.deepEqual(b.windows.get(result.windowId).tabs.map((t) => t.id), [2]);
});

test("move into an existing window appends at the end", async () => {
  const b = fakeBrowser();
  b.addWindow([{ id: 1 }, { id: 2 }]);
  const target = b.addWindow([{ id: 10 }]);

  const { result } = await b.call("move", { tabIds: [2], windowId: target.id });

  assert.equal(result.created, false);
  assert.deepEqual(b.windows.get(target.id).tabs.map((t) => t.id), [10, 2]);
});

test("focus activates the tab and focuses its window", async () => {
  const b = fakeBrowser();
  const w = b.addWindow([{ id: 1, active: true }, { id: 2 }]);

  const { result } = await b.call("focus", { tabId: 2 });

  assert.equal(result.windowId, w.id);
  assert.equal(b.windows.get(w.id).focused, true);
  assert.equal(b.windows.get(w.id).tabs[1].active, true);
});

test("close removes tabs", async () => {
  const b = fakeBrowser();
  const w = b.addWindow([{ id: 1 }, { id: 2 }, { id: 3 }]);

  const { result } = await b.call("close", { tabIds: [1, 3] });

  assert.equal(result.closed, 2);
  assert.deepEqual(b.windows.get(w.id).tabs.map((t) => t.id), [2]);
});

test("errors are returned, not thrown", async () => {
  const b = fakeBrowser();
  b.addWindow([{ id: 1 }]);

  assert.match((await b.call("focus", { tabId: 99 })).error, /No tab/);
  assert.match((await b.call("frobnicate")).error, /Unknown method/);
  assert.match((await b.call("move", { tabIds: [] })).error, /at least one/);
});
