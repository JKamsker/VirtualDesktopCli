// vd tabs bridge: exposes this browser's tabs to the `vd` CLI through native messaging.
//
// The browser starts `vd.exe` as the native host when we connect. vd talks to the host over a
// per-user named pipe, the host forwards requests here, and we answer with the tabs API.
// Nothing leaves the machine: the only peer is the local vd process.
//
// Protocol (JSON, one object per native message):
//   us   -> host  {type: "hello", protocol, browser, extensionVersion, userAgent}
//   host -> us    {id, method, params}
//   us   -> host  {type: "response", id, result} | {type: "response", id, error}

"use strict";

const PROTOCOL = 1;
const HOST_NAME = "com.jkamsker.vd";
const KEEPALIVE_ALARM = "vd-reconnect";

const api = globalThis.browser ?? globalThis.chrome;
let port = null;

function browserName() {
  const ua = navigator.userAgent;
  if (ua.includes("Firefox/")) return "firefox";
  if (ua.includes("Edg/")) return "edge";
  if (ua.includes("OPR/")) return "opera";
  if (ua.includes("Vivaldi/")) return "vivaldi";
  if (navigator.brave) return "brave";
  return "chrome";
}

function connect() {
  if (port) return;
  try {
    port = api.runtime.connectNative(HOST_NAME);
  } catch (e) {
    port = null;
    return;
  }

  port.onMessage.addListener(onRequest);
  port.onDisconnect.addListener(() => {
    // Reading lastError keeps Chromium from logging "Unchecked runtime.lastError".
    void api.runtime.lastError;
    port = null;
  });
  port.postMessage({
    type: "hello",
    protocol: PROTOCOL,
    browser: browserName(),
    extensionVersion: api.runtime.getManifest().version,
    userAgent: navigator.userAgent,
  });
}

async function onRequest(message) {
  const { id, method, params } = message ?? {};
  const reply = (body) => port?.postMessage({ type: "response", id, ...body });
  const handler = handlers[method];
  if (!handler) {
    reply({ error: `Unknown method '${method}'.` });
    return;
  }
  try {
    reply({ result: await handler(params ?? {}) });
  } catch (e) {
    reply({ error: String(e?.message ?? e) });
  }
}

const NO_GROUP = -1;

function tabView(tab) {
  return {
    id: tab.id,
    index: tab.index,
    title: tab.title ?? "",
    url: tab.url ?? tab.pendingUrl ?? "",
    active: !!tab.active,
    pinned: !!tab.pinned,
    audible: !!tab.audible,
    discarded: !!tab.discarded,
    groupId: tab.groupId ?? NO_GROUP,
  };
}

async function groupsById() {
  const groups = new Map();
  if (!api.tabGroups?.query) return groups;
  for (const g of await api.tabGroups.query({})) groups.set(g.id, g);
  return groups;
}

// Puts moved tabs back into a group with the same title and color in the target window,
// because moving a tab to another window drops it from its group.
async function regroup(tabs, groups, windowId) {
  if (!api.tabs.group || !api.tabGroups?.update) return;
  const byGroup = new Map();
  for (const tab of tabs) {
    if (tab.groupId === undefined || tab.groupId === NO_GROUP) continue;
    if (!byGroup.has(tab.groupId)) byGroup.set(tab.groupId, []);
    byGroup.get(tab.groupId).push(tab.id);
  }
  for (const [groupId, tabIds] of byGroup) {
    const source = groups.get(groupId);
    try {
      const newGroup = await api.tabs.group({ tabIds, createProperties: { windowId } });
      if (source) await api.tabGroups.update(newGroup, { title: source.title, color: source.color });
    } catch {
      // Grouping is cosmetic; the move itself already succeeded.
    }
  }
}

// The new window must match the tab's profile: Chromium refuses to put a private tab into a
// normal window (the default), so `incognito` follows the tab.
async function createWindowWith(tab) {
  const incognito = !!tab.incognito;
  try {
    return await api.windows.create({ tabId: tab.id, incognito, focused: false });
  } catch {
    // Older Firefox versions reject `focused: false`.
    return await api.windows.create({ tabId: tab.id, incognito });
  }
}

const handlers = {
  async list() {
    const [windows, groups] = await Promise.all([
      api.windows.getAll({ populate: true, windowTypes: ["normal"] }),
      groupsById(),
    ]);
    return {
      windows: windows.map((w) => ({
        id: w.id,
        focused: !!w.focused,
        incognito: !!w.incognito,
        state: w.state ?? "normal",
        left: w.left ?? 0,
        top: w.top ?? 0,
        width: w.width ?? 0,
        height: w.height ?? 0,
        tabs: (w.tabs ?? []).map(tabView),
      })),
      groups: [...groups.values()].map((g) => ({
        id: g.id,
        windowId: g.windowId,
        title: g.title ?? "",
        color: g.color ?? "",
      })),
    };
  },

  // Moves tabs into an existing window (windowId) or a new one (windowId null), keeping their order.
  async move({ tabIds, windowId }) {
    if (!Array.isArray(tabIds) || tabIds.length === 0) throw new Error("move needs at least one tab id.");
    const groups = await groupsById();
    const tabs = await Promise.all(tabIds.map((id) => api.tabs.get(id)));

    let targetId = windowId ?? null;
    let created = false;
    let rest = tabIds;
    if (targetId === null) {
      const window = await createWindowWith(tabs[0]);
      targetId = window.id;
      created = true;
      rest = tabIds.slice(1);
    }
    if (rest.length > 0) await api.tabs.move(rest, { windowId: targetId, index: -1 });
    await regroup(tabs, groups, targetId);
    return { windowId: targetId, created, moved: tabIds.length };
  },

  async focus({ tabId }) {
    const tab = await api.tabs.update(tabId, { active: true });
    await api.windows.update(tab.windowId, { focused: true });
    return { windowId: tab.windowId };
  },

  async close({ tabIds }) {
    await api.tabs.remove(tabIds);
    return { closed: tabIds.length };
  },
};

// Reconnect on browser start, on install/update, and every minute in case the host was
// replaced (for example after `dotnet tool update`) or the background was suspended.
api.runtime.onStartup.addListener(connect);
api.runtime.onInstalled.addListener(connect);
api.alarms.create(KEEPALIVE_ALARM, { periodInMinutes: 1 });
api.alarms.onAlarm.addListener((alarm) => {
  if (alarm.name === KEEPALIVE_ALARM) connect();
});
connect();
