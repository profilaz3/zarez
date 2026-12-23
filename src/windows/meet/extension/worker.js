"use strict";
// Only a joined document can check the local recording preference.
const host = "com.zarez.meet";
let current = null;
const cues = new Set(["tile", "caption", "overlap", "quiet", "self"]);
const automatic = new Set(["starting","waiting","ready"]);
const connected = new Set([...automatic,"setup","recording","paused"]);
const states = new Set([...connected,"offer","needsSetup","finishing","closed","busy","offline","wrongCopy","error"]);

chrome.action.onClicked.addListener(tab => {
  if (tab.id != null) chrome.tabs.sendMessage(tab.id, {kind:"show"}, {frameId:0}).catch(() => {});
});

chrome.runtime.onConnect.addListener(tab => {
  const from = tab.sender;
  const joined = tab.name === "google-meet-joined";
  if ((!joined && tab.name !== "google-meet") || from?.id !== chrome.runtime.id || from?.frameId !== 0 ||
      !Number.isInteger(from?.tab?.id) || !/^https:\/\/meet\.google\.com\/[a-z]{3}-[a-z]{4}-[a-z]{3}\/?([?#]|$)/i.test(from.url)) {
    tab.disconnect();
    return;
  }
  if (current) {
    tab.postMessage({kind:joined ? "offer" : "busy"});
    tab.disconnect();
    return;
  }
  current = tab;
  let port = null, state = "connecting", timer = 0, complete = false;
  function close(kind) {
    if (complete) return;
    complete = true;
    if (current === tab) current = null;
    clearInterval(timer);
    try { if (kind) tab.postMessage({kind}); } catch {}
    try { tab.disconnect(); } catch {}
    try { port?.disconnect(); } catch {}
  }
  function send(packet) {
    try { port.postMessage(packet); }
    catch { close("error"); }
  }
  tab.onDisconnect.addListener(() => close());
  tab.onMessage.addListener(msg => {
    if (complete || !msg) return;
    if (msg.kind === "end") {
      state = "ending";
      send({kind:"end"});
      return;
    }
    if (state === "ready" && joined && msg.kind === "present") {
      state = "confirmed";
      send({kind:"present"});
      return;
    }
    if (state !== "recording" || !cues.has(msg.kind)) return;
    const name = msg.kind === "caption" || msg.kind === "tile" ? msg.name : "";
    if (typeof name !== "string" || name.length > 48 || /[:\u0000-\u001f\u007f-\u009f]/u.test(name)) return;
    send({kind:msg.kind,name});
  });
  try { port = chrome.runtime.connectNative(host); }
  catch { close(joined ? "offer" : "missing"); return; }
  port.onDisconnect.addListener(() => {
    void chrome.runtime.lastError;
    close(state === "connecting" ? (joined ? "offer" : "missing") : "error");
  });
  port.onMessage.addListener(msg => {
    if (complete) return;
    if (!msg || !states.has(msg.kind)) { close("error"); return; }
    if (state === "ending" && connected.has(msg.kind)) return;
    if (automatic.has(msg.kind) && !joined) { close("error"); return; }
    state = msg.kind;
    if (connected.has(state)) {
      const message = {kind:state};
      if (state === "recording" && msg.microphone === true) message.microphone = true;
      try { tab.postMessage(message); } catch { close(); }
    } else close(state);
  });
  send({kind:joined ? "joined" : "open"});
  // A lost browser worker must never leave a linked recording running.
  timer = setInterval(() => { if (!complete) send({kind:"pulse"}); }, 10000);
});
