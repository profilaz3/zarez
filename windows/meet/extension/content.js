"use strict";
(() => {
  if (window !== window.top || location.origin !== "https://meet.google.com") return;
  let path = "", gone = 0, status = "", pending = 0, timer = 0, minimized = false;
  let checkedJoin = false, suspended = false, microphone = false, interruptedPath = "";
  let port = null, stopSignals = null, box = null, speaker = null, captions = null;
  const root = document.createElement("div");
  const toolbarGraceMs = 3500;
  const shadow = root.attachShadow({mode:"closed"});
  const sheet = new CSSStyleSheet();
  sheet.replaceSync([
    ":host{all:initial!important;display:block!important;position:fixed!important;inset:18px 18px auto auto!important;z-index:2147483600!important;color-scheme:dark!important;max-width:calc(100vw - 36px)!important}",
    "*{box-sizing:border-box}section{background:#242322;color:#f8f7f4;border:1px solid #ffffff2b;box-shadow:0 4px 22px #0004;border-radius:15px;font:14px/1.42 'Segoe UI',system-ui,sans-serif;padding:15px 16px;width:306px;max-width:calc(100vw - 36px);animation:in .16s ease-out}",
    ".tight{width:auto;padding:8px 9px 8px 13px;border-radius:23px}.tight .title{font-size:13px}",
    "header,footer,.identity{display:flex;align-items:center;gap:9px}header{justify-content:space-between;gap:13px}footer{margin-top:14px;gap:8px;flex-wrap:wrap}",
    ".title{font-size:14px;font-weight:600;letter-spacing:-.15px}p{margin:9px 0 0;color:#d0ccc8;font-size:13px}.speaker{color:#fff;font-size:16px;font-weight:600;overflow-wrap:anywhere}",
    "svg{width:21px;height:21px;flex:none;fill:#ff6035}button{border:0;color:#f6f5f4;cursor:pointer;background:#ffffff12;border-radius:8px;font:550 13px/1.4 'Segoe UI',system-ui,sans-serif;padding:7px 11px;min-height:31px}",
    "button:hover{background:#ffffff26}.primary{background:#f5f2f0;color:#1e1e1e}.primary:hover{background:#fff}.subtle{background:none}.mini{font-size:17px;padding:2px;min-width:29px;min-height:28px;line-height:1;border-radius:6px}",
    "button:focus-visible{outline:2px solid #ff956f;outline-offset:2px}button:disabled{opacity:.65;cursor:default}.recording .title:before{content:'';display:inline-block;background:#ff6b46;width:7px;height:7px;border-radius:50%;margin:0 7px 2px 0}",
    ".cc{color:#ffad94;padding:0 4px;font-size:13px;min-height:28px;margin:-2px 0 -2px -4px}.cc:hover{text-decoration:underline}",
    "@keyframes in{from{opacity:0;transform:translateY(-4px)}}@media(prefers-reduced-motion:reduce){section{animation:none}}"
  ].join(""));
  shadow.adoptedStyleSheets = [sheet];

  function el(tag, text, cls = "") {
    const node = document.createElement(tag);
    node.className = cls;
    if (text) node.textContent = text;
    return node;
  }
  function icon() {
    const ns = "http://www.w3.org/2000/svg";
    const svg = document.createElementNS(ns, "svg");
    svg.setAttribute("viewBox","0 0 64 64");
    svg.setAttribute("aria-hidden","true");
    for (const d of ["M7 24a3.5 3.5 0 1 1 7 0v9a3.5 3.5 0 1 1-7 0z","M19 16a3.5 3.5 0 0 1 7 0v24a3.5 3.5 0 0 1-7 0z","M35 7C64 7 66 46 31 57c-5 2-8-4-4-7l10-9q-6-1-6-8V11q0-4 4-4Z"]) {
      const p = document.createElementNS(ns,"path");
      p.setAttribute("d",d);
      svg.append(p);
    }
    return svg;
  }
  function action(text, run, cls = "", hint = text) {
    const button = el("button", text, cls);
    button.type = "button";
    button.setAttribute("aria-label",hint);
    button.title = hint;
    button.addEventListener("click", event => {
      event.stopPropagation();
      if (event.isTrusted) run();
    });
    return button;
  }

  function stop() {
    stopSignals?.(); stopSignals = null;
    clearTimeout(pending); pending = 0;
    speaker = captions = null;
  }
  function detach() {
    stop(); const old = port; port = null;
    try { old?.disconnect(); } catch {}
  }
  function dismiss() {
    detach(); root.remove(); status = "dismissed"; minimized = false;
  }
  function requestEnd() {
    if (!port) return;
    stop(); draw("ending");
    try { port.postMessage({kind:"end"}); }
    catch { detach(); draw("error"); return; }
    pending = setTimeout(() => { detach(); draw("error"); }, 6000);
  }
  function signal(event) {
    if (!port || status !== "recording") return;
    if (speaker) {
      const name = event.name || (event.kind === "self" ? "You" :
        event.kind === "overlap" ? "Multiple speakers" : "Listening");
      if (speaker.textContent !== name) speaker.textContent = name;
    }
    try { port.postMessage(event); } catch { detach(); draw("error"); }
  }
  function showCaptions(control) {
    if (!captions || status !== "recording") return;
    const instruction = control.on ? "Meet captions on" : control.button ?
      "Turn on Meet captions" : "Press C in Meet for live captions.";
    if (captions.textContent === instruction) return;
    if (!control.button) { captions.textContent = instruction; return; }
    captions.replaceChildren(action(instruction, () => {
      if (status !== "recording" || !path || path !== location.pathname || !ZarezSignals.joined()) return;
      if (!ZarezSignals.captionRegion()) ZarezSignals.captionControl().button?.click();
    }, "cc subtle"));
  }
  function review() { connect(false); }
  function connect(joined) {
    if (port || !path || path !== location.pathname || !ZarezSignals.joined()) return;
    if (!joined) draw("connecting");
    try {
      const conn = chrome.runtime.connect({name:joined ? "google-meet-joined" : "google-meet"});
      port = conn;
      function deadline() {
        pending = setTimeout(() => { if (port === conn) { detach(); draw("error"); } }, 25000);
      }
      deadline();
      conn.onMessage.addListener(msg => {
        if (conn !== port) return;
        if (status === "ending" && ["starting","waiting","ready","setup","recording","paused"].includes(msg.kind)) return;
        stop();
        if (joined && ["starting","waiting","ready"].includes(msg.kind)) {
          if (path !== location.pathname || !ZarezSignals.inCall()) { leave(); return; }
          if (msg.kind === "waiting") { draw("waiting"); return; }
          if (status !== "starting") draw("starting");
          deadline();
          if (msg.kind === "ready") conn.postMessage({kind:"present"});
          return;
        }
        if (!["setup","recording","paused"].includes(msg.kind)) detach();
        microphone = msg.kind === "recording" && msg.microphone === true;
        draw(msg.kind);
        if (msg.kind === "recording") stopSignals = ZarezSignals.observe(signal,showCaptions);
      });
      conn.onDisconnect.addListener(() => {
        void chrome.runtime.lastError;
        if (conn === port) { detach(); draw("error"); }
      });
    } catch { detach(); draw(joined ? "offer" : "missing"); }
  }

  function draw(kind) {
    status = kind;
    const active = kind === "recording" || kind === "paused";
    if (!active) minimized = false;
    const small = minimized && active;
    const heading = ({
      offer:"Record this meeting?", connecting:"Opening Zarez", setup:"Review in Zarez",
      starting:"Starting recording", waiting:"Waiting to record", needsSetup:"Recording didn’t start",
      recording:microphone ? "Recording · Mic on" : "Recording",
      paused:"Paused", ending:"Finishing", finishing:"Recording stopped",
      busy:"Zarez is busy", wrongCopy:"Another copy is open", offline:"Open Zarez first",
      closed:"Disconnected", missing:"Connect Zarez to Chrome", error:"Check Zarez"
    })[kind] || "Zarez";
    const detail = ({
      offer:"Zarez can match Meet names to your local transcript. Ask everyone before recording.",
      connecting:"Waiting for the desktop app…", setup:"Check audio sources and start in Zarez. No audio is being recorded yet.",
      recording:microphone ? "Your microphone is recorded even when muted in Meet." : "",
      paused:"Audio and speaker matching are paused. Resume in Zarez.",
      ending:"Waiting for Zarez to stop…", finishing:"Review your transcript in Zarez after processing.",
      starting:"Automatic recording is on for Google Meet.",
      waiting:"Zarez is finishing another task. Recording starts as soon as it is free, if you’re still in this call.",
      needsSetup:"Check your audio devices and download the meeting model in Zarez.",
      busy:"Zarez is handling another task. Review this call when it’s free.",
      wrongCopy:"Connect this copy from Recordings in the Zarez window you’re using.",
      offline:"Start the connected copy of Zarez on this PC, then retry.",
      closed:"Speaker matching has ended.", error:"The connection ended. Check the recording in Zarez.",
      missing:"In Zarez for Windows, open Recordings, select Google Meet and connect Chrome. Reload this tab after updating."
    })[kind];
    box = el("section", "", (small ? "tight " : "") + kind);
    box.setAttribute("role","region"); box.setAttribute("aria-label","Zarez");
    const head = el("header"), id = el("div","","identity"), foot = el("footer");
    id.append(icon(), el("span", heading, "title"));
    head.append(id);
    if (active) {
      head.append(action(small ? "+" : "−", () => {
        const before = speaker?.textContent;
        minimized = !minimized; draw(kind);
        if (speaker && before) speaker.textContent = before;
      }, "subtle mini", small ? "Expand Zarez" : "Minimize Zarez"));
    } else if (!["ending","starting","waiting"].includes(kind)) head.append(action("×", dismiss, "subtle mini","Dismiss Zarez"));
    box.append(head);
    if (!small) {
      if (detail) box.append(el("p",detail));
      if (kind === "recording") {
        speaker = el("p","Listening","speaker"); speaker.setAttribute("dir","auto");
        captions = el("p");
        showCaptions(ZarezSignals.captionRegion() ? {on:true} : ZarezSignals.captionControl());
        box.append(speaker, captions);
      }
      if (active) foot.append(action("Finish recording",requestEnd));
      if (kind === "offer") foot.append(action("Review in Zarez",review,"primary"), action("Not now",dismiss,"subtle"));
      if (kind === "needsSetup") foot.append(action("Review in Zarez",review,"primary"));
      if (["busy","offline","wrongCopy","closed","missing","error","finishing"].includes(kind))
        foot.append(action(kind === "closed" || kind === "finishing" ? "New recording" : "Retry",review,"primary"));
      if (["setup","starting","waiting"].includes(kind)) foot.append(action("Cancel",requestEnd));
      if (foot.childElementCount) box.append(foot);
    }
    shadow.replaceChildren(box);
    if (!root.isConnected) document.documentElement.append(root);
  }

  function leave() {
    if (port) try { port.postMessage({kind:"end"}); } catch {}
    dismiss(); path = ""; gone = 0; status = ""; checkedJoin = false;
  }
  function check() {
    if (suspended) return;
    if (!chrome.runtime?.id) { leave(); clearInterval(timer); return; }
    if (path && path !== location.pathname) leave();
    const call = ZarezSignals.callState();
    if (call === "outside" || interruptedPath !== location.pathname) interruptedPath = "";
    if (call === "joined") {
      gone = 0;
      const justDetected = !path;
      if (!path) path = location.pathname;
      if (interruptedPath === path && !checkedJoin && !port) {
        checkedJoin = true;
        draw("offer");
      }
      if (!checkedJoin && !port && (status === "" || status === "offer")) {
        if (ZarezSignals.inCall()) {
          checkedJoin = true;
          root.remove();
          connect(true);
        } else if (!justDetected && status !== "offer") draw("offer");
      }
    } else if (path && call === "outside") {
      leave();
    } else if (path) {
      // Meet can briefly replace its entire bottom toolbar while switching layouts.
      if (!gone) gone = performance.now();
      if (performance.now() - gone > toolbarGraceMs) {
        // Losing the toolbar is enough to stop, but is not proof of a new join.
        interruptedPath = path;
        leave();
      }
    }
  }
  chrome.runtime.onMessage.addListener(msg => {
    if (msg.kind === "show") {
      check();
      if (path && !port) draw("offer");
      else if (path && minimized) { minimized = false; draw(status); }
    }
  });
  function suspend() { suspended = true; if (path) interruptedPath = path; leave(); }
  function resume() {
    if (!suspended) return;
    suspended = false;
    // Restoring a frozen document is not a new join.
    if (ZarezSignals.joined()) { path = location.pathname; checkedJoin = true; draw("offer"); }
  }
  window.addEventListener("pagehide",suspend);
  window.addEventListener("pageshow",resume);
  document.addEventListener("freeze",suspend);
  document.addEventListener("resume",resume);
  window.addEventListener("popstate",check);
  document.addEventListener("visibilitychange",check);
  check(); timer = setInterval(check, 1300);
})();
