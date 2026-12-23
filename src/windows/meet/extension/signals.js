// Read the visible meeting controls and name labels in Chrome's isolated world.
// No WebRTC hooks, transcript text, arbitrary DOM export or participant roster.
"use strict";
const ZarezSignals = (() => {
  const callPath = /^\/[a-z]{3}-[a-z]{4}-[a-z]{3}\/?$/i;
  const maxActionLength = 70;
  const leave = /^(leave (?:the )?(?:call|meeting)|hang up|napusti(?:te)? (?:poziv|sastanak)|prekini(?:te)? poziv|auflegen|anruf verlassen|anruf beenden|quitter (?:l['’]appel|la réunion)|salir de la (?:llamada|reunión)|abandonar (?:la )?(?:llamada|reunión)|sair da (?:chamada|reunião)|encerrar chamada|abbandona la chiamata|esci dalla chiamata|gesprek verlaten|opuść rozmowę|покинуть встречу|завершить звонок|通話から退出|通話を終了|통화 종료|退出通话|離開通話|مغادرة المكالمة)(?=$|[\s(])/i;
  const captions = /^(live captions|captions|subtitles|sous-titres|untertitel|subtítulos|legendas|sottotitoli|titlovi|podnaslovi|ondertiteling|napisy|субтитры|字幕|자막)$/i;
  const rowSelector = ".nMcdL,[data-caption-row],[data-caption-id]";
  const nameSelector = ".NWpY1d,[data-speaker-name],[data-caption-speaker]";
  const textSelector = ".ygicle,[data-caption-text]";
  const tileSelector = "[data-participant-id],[data-requested-participant-id]";
  const activity = '[data-is-speaking="true"],[data-speaking="true"],[data-active-speaker="true"],' +
    '[aria-label$=" is speaking" i],[aria-label="Speaking" i],[aria-label="Talking" i]';
  const ownLabels = /^(you|you \(presenting\)|vi|ti|tú|você|vous|du|ich|tu|jij|ty|вы|я|あなた|你|您|나)$| \(you\)$/i;
  const enable = /^(turn on captions|enable captions|uključi(?:te)? titlove|aktiviraj(?:te)? titlove|untertitel aktivieren|activer les sous-titres|activar subtítulos|ativar legendas)(?=$|\s*\()/i;
  const disable = /^(turn off captions|disable captions|isključi(?:te)? titlove|deaktiviraj(?:te)? titlove|untertitel deaktivieren|désactiver les sous-titres|desactivar subtítulos|desativar legendas)(?=$|\s*\()/i;

  function visible(el) {
    return el && el.isConnected && !el.hidden && !el.closest('[aria-hidden="true"],[hidden]') &&
      el.getClientRects().length > 0 && getComputedStyle(el).visibility !== "hidden";
  }
  function callState() {
    if (location.origin !== "https://meet.google.com" || !callPath.test(location.pathname)) return "outside";
    let foundLeave = false;
    for (const button of document.querySelectorAll('button,[role="button"]')) {
      const title = (button.getAttribute("aria-label") || button.getAttribute("data-tooltip") || "").trim();
      const action = title || (button.textContent.length < maxActionLength ? button.textContent.trim() : "");
      if (/^(join now|ask to join|cancel request|request to join|knock|rejoin|join anyway|pridruži se|ponovno se pridruži|zatraži pridruživanje)(\s|$)/i.test(action) &&
          visible(button)) return "outside";
      if (!foundLeave && (leave.test(title) || Array.from(button.querySelectorAll("i,span.google-symbols"))
        .some(i => i.textContent.trim() === "call_end")) && visible(button)) foundLeave = true;
    }
    return foundLeave ? "joined" : "unknown";
  }
  function joined() { return callState() === "joined"; }
  function captionRegion() {
    for (const el of document.querySelectorAll('[role="region"][aria-label]')) {
      if ((captions.test(el.getAttribute("aria-label").trim()) ||
        el.querySelector(".nMcdL .NWpY1d")) && visible(el)) return el;
    }
    return null;
  }
  // A waiting screen can also offer a hang-up button. Automatic capture
  // requires an independent in-call signal both now and after device setup.
  function inCall() {
    if (!joined()) return false;
    if (captionRegion()) return true;
    for (const tile of document.querySelectorAll(tileSelector)) if (visible(tile)) return true;
    for (const el of document.querySelectorAll('button,[role="button"]')) {
      const label = (el.getAttribute("aria-label") || el.getAttribute("data-tooltip") || "").trim();
      if ((enable.test(label) || disable.test(label) || /^(present now|show everyone|chat with everyone|meeting details)\b/i.test(label) ||
          Array.from(el.querySelectorAll("i,span.google-symbols")).some(i =>
            /^(closed_caption(_off)?|present_to_all|screen_share|chat|group|people)$/.test(i.textContent.trim()))) &&
          visible(el)) return true;
    }
    return false;
  }
  // Only offer a click when the control explicitly says it will enable CC.
  // Recheck on the user's click to avoid toggling captions off.
  function captionControl() {
    for (const el of document.querySelectorAll('button[aria-label],[role="button"][aria-label]')) {
      const title = el.getAttribute("aria-label").trim();
      if (disable.test(title) && visible(el)) return {on:true};
      if (enable.test(title) && !el.disabled && el.getAttribute("aria-disabled") !== "true" &&
          el.getAttribute("aria-pressed") !== "true" && visible(el)) return {button:el};
    }
    return {};
  }
  function clean(raw) {
    if (typeof raw !== "string") return "";
    const name = raw.normalize("NFC").trim().replace(/ +/g, " ");
    return name.length <= 48 && !/^(microphone$|unclear$|speaker )/i.test(name) &&
      /[\p{L}\p{Nd}]/u.test(name) && !/[\uD800-\uDFFF]/u.test(name) &&
      !/[:\u0000-\u001F\u007F-\u009F\u2028-\u202E\u2066-\u2069]/u.test(name) ? name : "";
  }
  function label(el) {
    if (!el || el.closest('button,[role="button"],[contenteditable="true"]') ||
        el.closest(textSelector) || el.querySelector(textSelector)) return "";
    return clean(el.getAttribute("data-speaker-name") || el.getAttribute("data-caption-speaker") ||
      el.getAttribute("data-self-name") || el.getAttribute("data-display-name") || el.textContent);
  }
  function captionName(el, region) {
    if (!el || !region.contains(el)) return "";
    const row = el.closest(rowSelector);
    if (row && region.contains(row)) {
      const nodes = row.querySelectorAll(nameSelector);
      if (nodes.length === 1 && visible(nodes[0]) && row.querySelector(textSelector)) return label(nodes[0]);
    }
    // If the caption layout is unfamiliar, only use a name we can also
    // read from a visible participant tile. Never export a guessed label.
    for (let p = el, depth = 0; p && p !== region && depth < 6; p = p.parentElement, depth++) {
      if (p.children.length < 2 || p.querySelectorAll("img").length !== 1 || p.querySelector("button")) continue;
      const header = p.firstElementChild;
      if (!header.querySelector("img") || header.contains(el) || !header.lastElementChild) continue;
      const field = header.lastElementChild;
      if (field.tagName !== "IMG" && field.childElementCount === 0 && visible(field)) {
        const possible = label(field);
        if (!possible) continue;
        for (const tile of document.querySelectorAll(tileSelector)) {
          if (!visible(tile)) continue;
          const name = tileName(tile);
          if (name === possible) return name;
        }
      }
    }
    return "";
  }
  function tileName(tile) {
    const field = tile.querySelector("[data-self-name],[data-display-name],.zWGUib,.XEazBc");
    return clean(tile.getAttribute("data-self-name") || tile.getAttribute("data-display-name")) ||
      (field && visible(field) ? label(field) : "");
  }
  function tileNames() {
    const entries = new Map();
    for (const hint of document.querySelectorAll(activity)) {
      const tile = hint.closest(tileSelector);
      if (!tile || !visible(tile) || !visible(hint)) continue;
      const spoken = (hint.getAttribute("aria-label") || "").match(/^(.+) is speaking$/i);
      const name = tileName(tile) || (spoken ? clean(spoken[1]) : "");
      const id = tile.getAttribute("data-participant-id") || tile.getAttribute("data-requested-participant-id") || tile;
      entries.set(id, name);
      if (entries.size > 1) break;
    }
    return Array.from(entries.values());
  }

  // On attach, ignore the previous caption history. Only subsequent edits
  // can contribute a name. Mutation observers listen only inside the tray.
  function observe(publish, showCaptions) {
    let region = null, frame = 0, last = "", sent = 0, recheck = 0;
    const recent = new Map();
    const observer = new MutationObserver(records => {
      const now = performance.now();
      if (!region || records.length > 100) return;
      for (const change of records) {
        if (change.type === "childList" && !change.addedNodes.length) continue;
        const target = change.target.nodeType === 1 ? change.target : change.target.parentElement;
        const nodes = [target];
        if (change.addedNodes.length <= 3) {
          for (const node of change.addedNodes) if (node.nodeType === 1) {
            nodes.push(node);
            const text = node.querySelectorAll(textSelector);
            if (text.length === 1) nodes.push(text[0]);
          }
        }
        for (const node of nodes) {
          const name = captionName(node, region);
          if (name) recent.set(name, now);
        }
      }
      if (recent.size && !frame) frame = setTimeout(tick, 85);
    });
    function tick() {
      clearTimeout(frame); frame = 0;
      const now = performance.now();
      if ((region && !region.isConnected) || now >= recheck) {
        const next = captionRegion();
        recheck = now + 1650;
        if (next !== region) {
          observer.disconnect(); recent.clear(); region = next;
          if (region) observer.observe(region, { subtree: true, childList: true, characterData: true });
        }
        showCaptions(region ? {on:true} : captionControl());
      }
      for (const [name, at] of recent) if (now - at > 1550) recent.delete(name);
      const tiles = tileNames();
      const active = Array.from(recent.keys());
      // A trailing caption can refer to the previous speaker. A disagreement
      // is useful context for abstaining, never a reason to assign a name.
      const conflict = tiles.length > 1 || active.length > 1 ||
        (tiles.length === 1 && (!tiles[0] || (active.length === 1 && active[0] !== tiles[0])));
      const displayed = conflict ? "" : (tiles[0] || active[0] || "");
      const kind = conflict ? "overlap" : !displayed ? "quiet" : ownLabels.test(displayed) ?
        "self" : tiles.length ? "tile" : "caption";
      const name = kind === "self" ? "" : displayed;
      if (last !== kind + "/" + name || (kind !== "quiet" && now - sent > 900)) {
        last = kind + "/" + name; sent = now;
        publish({kind, name});
      }
    }
    tick();
    const timer = setInterval(tick, 360);
    return () => {
      clearInterval(timer); clearTimeout(frame); observer.disconnect(); recent.clear(); region = null;
    };
  }
  return Object.freeze({callState, joined, inCall, observe, captionRegion, captionControl});
})();
