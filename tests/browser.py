#!/usr/bin/env python3
"""Exercise the shipped extension with offline HTML and a temporary Linux native host.

Run with CHROMIUM=/path/to/chromium python3 tests/browser.py [output-directory]
Requires Python Playwright. No Google account, network, real profile or microphone.
"""
import json
import os
import pathlib
import select
import shutil
import struct
import sys
import tempfile
import time

ROOT = pathlib.Path(__file__).resolve().parent
MEET = ROOT.parent / "src/windows/meet"


def mock_native():
    # Chrome starts this copy in the temporary profile. Only synthetic fields
    # from this test are retained, entirely inside the ephemeral directory.
    expected = json.loads((ROOT / "com.zarez.meet.json").read_text())["allowed_origins"][0]
    assert sys.argv[1] == expected
    last = None
    def send(kind,**fields):
        body = json.dumps({"kind":kind,**fields}).encode()
        sys.stdout.buffer.write(struct.pack("<I", len(body)) + body)
        sys.stdout.buffer.flush()
    with (ROOT / "events").open("a") as stream:
        while True:
            if select.select([sys.stdin], [], [], .05)[0]:
                block = sys.stdin.buffer.read(4)
                if not block:
                    break
                size, = struct.unpack("<I", block)
                assert 0 < size < 1024
                obj = json.loads(sys.stdin.buffer.read(size))
                stream.write(json.dumps(obj,ensure_ascii=False) + "\n")
                stream.flush()
                if obj["kind"] == "end":
                    send("finishing" if last in ("recording","paused") else "closed")
                    break
                if obj["kind"] == "open":
                    send("setup")
                    last = "setup"
                if obj["kind"] == "joined":
                    desired=(ROOT / "desired").read_text().strip()
                    if desired == "setup":
                        send("offer")
                        break
                    send("starting")
                    last = "starting"
                if obj["kind"] == "present":
                    assert last=="ready"
                    send("recording",microphone=(ROOT / "mic").exists())
                    last="recording"
            state = (ROOT / "desired").read_text().strip()
            if state=="ready" and last=="recording":
                continue
            if last and state and state != last:
                last = state
                send(state)


if len(sys.argv) > 1 and sys.argv[1].startswith("chrome-extension://"):
    mock_native()
    sys.exit(0)

from playwright.sync_api import sync_playwright

EXT = pathlib.Path(os.environ.get("EXTENSION", MEET / "extension")).resolve()
OUT = pathlib.Path(sys.argv[1]).resolve() if len(sys.argv) > 1 else None
if OUT:
    OUT.mkdir(exist_ok=True,parents=True)
PAGE = """<!doctype html><html lang="en"><title>Offline fixture</title>
<style>body{margin:50px;background:#151719;color:#ddd;font:16px system-ui}
aside{background:#333;display:inline-block;padding:44px 90px;margin:50px 10px 10px 0;border-radius:10px}
button{background:#812714;color:white;border:none;padding:12px;border-radius:8px}
[role=region]{margin:20px 0;padding:18px;background:#222;width:460px;border-radius:10px}.NWpY1d{color:#aaa}</style>
<main><b>Offline meeting fixture</b><div id="tiles"></div><div id="cc"></div>
<div id="toolbar"><button>Join now</button></div></main></html>"""
LEAVE = '<button aria-label="Leave call (Ctrl+Alt+H)">Leave</button>'
TRAY = """<div role="region" aria-label="Captions">
<div class="nMcdL"><div class="NWpY1d">Earlier</div><div class="ygicle">DO NOT EXPORT</div></div></div>"""


class View:
    def __init__(self,ctx,url):
        self.page = ctx.new_page()
        self.cdp = ctx.new_cdp_session(self.page)
        self.errors = []
        self.page.on("pageerror",lambda event:self.errors.append(str(event)))
        self.page.goto(url)
        self.cdp.send("Accessibility.enable")
        self.cdp.send("DOM.enable")

    def draw(self,element,html):
        self.page.evaluate("([id,s])=>document.querySelector(id).innerHTML=s",[element,html])

    def nodes(self):
        return self.cdp.send("Accessibility.getFullAXTree")["nodes"]

    def find(self,title,role=None):
        return next((n for n in self.nodes() if not n.get('ignored') and
            n.get('name',{}).get('value') == title and (not role or n["role"]["value"] == role)), None)

    def wait(self,title,role=None,timeout=5):
        end = time.monotonic()+timeout
        while time.monotonic()<end:
            node = self.find(title,role)
            if node:
                return node
            self.page.wait_for_timeout(70)
        self.shot("failed")
        raise AssertionError((title,[n.get("name",{}).get("value") for n in self.nodes()],self.errors))

    def click(self,title):
        node = self.wait(title,"button")
        model = self.cdp.send("DOM.getBoxModel",{"backendNodeId":node["backendDOMNodeId"]})["model"]["border"]
        self.page.mouse.click((model[0]+model[4])/2,(model[1]+model[5])/2)

    def shot(self,title):
        if OUT:
            self.page.wait_for_timeout(190)
            self.page.screenshot(path=OUT/(title+".png"))


def run(play,tmp):
    profile = tmp/"profile"
    host=json.loads((MEET/"com.zarez.meet.json").read_text())
    exe=tmp/"host.py"
    shutil.copyfile(__file__,exe)
    exe.chmod(0o700)
    host["path"]=str(exe)
    for path in (tmp,profile/"NativeMessagingHosts",tmp/".config/chromium/NativeMessagingHosts",
                 tmp/".config/google-chrome/NativeMessagingHosts",tmp/".config/google-chrome-for-testing/NativeMessagingHosts"):
        path.mkdir(exist_ok=True,parents=True)
        (path/"com.zarez.meet.json").write_text(json.dumps(host))
    def state(value):
        (tmp/"desired").write_text(value)
    def events():
        f=tmp/"events"
        return [json.loads(s) for s in f.read_text().splitlines()] if f.exists() else []
    def received(kind,name=None,count=1):
        end=time.monotonic()+4
        while time.monotonic()<end:
            if sum(e["kind"]==kind and (name is None or e.get("name")==name) for e in events())>=count:
                return
            time.sleep(.04)
        raise AssertionError((kind,name,events()))
    state("setup")
    ctx = play.chromium.launch_persistent_context(
        str(profile),executable_path=os.environ.get("CHROMIUM") or None,channel="chromium",
        headless=True, viewport={"width":1030,"height":630},
        env={**os.environ,"HOME":str(tmp),"XDG_CONFIG_HOME":str(tmp/".config")},
        args=["--disable-extensions-except="+str(EXT),"--load-extension="+str(EXT),
              "--disable-background-networking","--disable-sync","--host-resolver-rules=MAP * ~NOTFOUND"])
    try:
        ctx.route("**/*", lambda route:route.fulfill(status=200,body=PAGE,content_type="text/html"))
        sw = ctx.service_workers[0] if ctx.service_workers else ctx.wait_for_event("serviceworker",timeout=10000)
        assert sw.url == host["allowed_origins"][0]+"worker.js",sw.url
        print("Shipped extension loaded",sw.url,flush=True)
        other=View(ctx,"https://example.com/aaa-bbbb-ccc")
        other.draw("#toolbar",LEAVE)
        a=View(ctx,"https://meet.google.com/abc-defg-hij?test=1")
        a.draw("#cc",TRAY)
        a.page.wait_for_timeout(1650)
        assert not other.find("Review in Zarez") and not a.find("Review in Zarez") and not events()
        a.draw("#toolbar",LEAVE)
        a.wait("Review in Zarez")
        a.shot("offer")
        assert events()==[{"kind":"joined"}]
        a.click("Review in Zarez")
        a.wait("Review in Zarez","StaticText")
        assert events()==[{"kind":"joined"},{"kind":"open"}],events()
        a.draw(".ygicle","SETUP WORDS")
        a.page.wait_for_timeout(200)
        assert events()==[{"kind":"joined"},{"kind":"open"}]
        state("recording")
        a.wait("Listening")
        a.page.wait_for_timeout(500)
        assert not any(e.get("name") for e in events()),events()
        a.draw(".NWpY1d","Ana Čović")
        a.draw(".ygicle","LOCAL TEST WORDS")
        a.wait("Ana Čović","StaticText")
        received("caption","Ana Čović",2)
        a.shot("speaker")
        a.click("Minimize Zarez");a.click("Expand Zarez")
        # Refresh the caption at the same instant as the conflicting tile.
        a.draw(".ygicle","LOCAL TEST WORDS CONTINUE")
        a.draw("#tiles",'<aside data-participant-id="private-id" data-is-speaking="true" data-display-name="Robin">Robin</aside>')
        a.wait("Multiple speakers")
        received("tile","Robin")
        a.draw("#tiles",'<aside data-participant-id="1" data-speaking="true" data-display-name="Robin">Robin</aside>'+
               '<aside data-participant-id="2" data-speaking="true" data-display-name="Lee">Lee</aside>')
        a.wait("Multiple speakers")
        state("paused");a.wait("Paused")
        a.draw(".NWpY1d","Paused name");a.draw(".ygicle","PAUSED WORDS");a.draw("#tiles","")
        a.page.wait_for_timeout(530)
        state("recording");a.wait("Listening")
        a.draw(".NWpY1d","You");a.draw(".ygicle","SELF WORDS")
        received("self")
        a.draw("#cc","")
        a.draw("#toolbar",LEAVE+'<button id="toggle" aria-label="Turn on captions (c)">CC</button>')
        a.page.evaluate("""() => document.getElementById('toggle').onclick=function(){
            this.setAttribute('aria-label','Turn off captions (c)');
            this.dataset.clicked=Number(this.dataset.clicked || 0)+1;
        }""")
        a.wait("Turn on Meet captions","button")
        assert not a.page.locator("#toggle").get_attribute("data-clicked")
        a.click("Turn on Meet captions")
        a.wait("Meet captions on")
        assert a.page.locator("#toggle").get_attribute("data-clicked")=="1"
        assert not a.find("Turn on Meet captions")
        a.draw("#toolbar",LEAVE)
        a.wait("Press C in Meet for live captions.")
        a.draw("#cc",TRAY)
        a.wait("Meet captions on")
        for invalid in ("Speaker 1","Microphone","Unclear","Name:Words","\u202EReverse"):
            a.draw(".NWpY1d",invalid);a.draw(".ygicle","PRIVATE")
            a.page.wait_for_timeout(210)
        a.draw(".NWpY1d","Rita (You)");a.draw(".ygicle","SELF WORDS AGAIN")
        received("self",count=2)
        a.draw("#cc [role=region]",'<div><header><img alt=""><span>PRIVATE PHRASE</span></header><div id="subtitle">PRIVATE TEXT</div></div>')
        a.draw("#subtitle","PRIVATE WORDS")
        a.page.wait_for_timeout(1840)
        a.draw("#tiles",'<aside data-participant-id="1" data-display-name="Nika">Nika</aside>')
        a.draw("#cc header span","Nika")
        a.draw("#subtitle","PRIVATE WORDS AGAIN")
        received("caption","Nika")
        b=View(ctx,"https://meet.google.com/def-ghij-klm")
        b.draw("#toolbar",LEAVE);b.click("Review in Zarez");b.wait("Zarez is busy")
        assert len([e for e in events() if e["kind"]=="open"])==1
        b.page.close();a.page.bring_to_front()
        a.click("Finish recording");a.wait("Recording stopped")
        assert events()[-1]["kind"]=="end"
        assert all(set(x.keys()) <= {"name","kind"} for x in events())
        payload=json.dumps(events(),ensure_ascii=False)
        for denied in ("SETUP WORDS","PAUSED WORDS","Paused name","DO NOT EXPORT","Earlier","LOCAL TEST WORDS","SELF WORDS",
                       "abc-defg-hij","private-id","def-ghij-klm","Speaker 1","Microphone","Unclear",
                       "Name:Words","Reverse","Rita","PRIVATE"):
            assert denied not in payload,denied
        state("setup");a.click("New recording");a.wait("Review in Zarez","StaticText")
        a.draw("#toolbar","")
        a.page.wait_for_timeout(1600)
        assert a.find("Review in Zarez")
        a.draw("#toolbar",LEAVE)
        a.page.wait_for_timeout(1600)
        assert a.find("Review in Zarez")
        a.draw("#toolbar","")
        a.page.wait_for_timeout(6100)
        assert not a.find("Review in Zarez")
        a.draw("#toolbar",'<button aria-label="Napusti poziv">Napusti</button>')
        a.wait("Review in Zarez");a.click("Not now")
        a.page.wait_for_timeout(1650)
        assert not a.find("Review in Zarez")
        assert not other.errors and not a.errors and not b.errors
        a.page.close()
        state("starting")
        before=len(events())
        c=View(ctx,"https://meet.google.com/ghi-jklm-nop")
        c.draw("#toolbar",'<button aria-label="Cancel request"><i>call_end</i></button>')
        c.page.wait_for_timeout(1700)
        assert len(events())==before,events()[before:]
        assert not c.find("Review in Zarez") and not c.find("Starting recording")
        c.draw("#toolbar",LEAVE+'<button aria-label="Turn on captions (c)">CC</button>')
        c.wait("Starting recording")
        c.shot("auto-start")
        assert events()[before:]==[{"kind":"joined"}]
        c.draw("#toolbar","")
        state("ready")
        c.page.wait_for_timeout(650)
        assert not any(e["kind"]=="present" for e in events())
        c.page.close()
        d=View(ctx,"https://meet.google.com/jkl-mnop-qrs")
        d.draw("#cc",TRAY)
        d.draw("#toolbar",LEAVE)
        d.wait("Recording","StaticText")
        assert not d.find("Recording · Mic on")
        received("present")
        d.draw(".NWpY1d","Mia")
        d.draw(".ygicle","AUTOMATIC PRIVATE WORDS")
        received("caption","Mia")
        d.shot("auto-recording")
        d.click("Finish recording");d.wait("Recording stopped")
        d.page.wait_for_timeout(2100)
        assert len([v for v in events() if v["kind"]=="present"])==1
        assert "AUTOMATIC PRIVATE WORDS" not in str(events()) and "mnop" not in str(events())
        d.draw("#toolbar","")
        d.page.wait_for_timeout(5600)
        d.draw("#toolbar",LEAVE)
        d.wait("Review in Zarez")
        assert len([v for v in events() if v["kind"]=="present"])==1
        # A positive rejoin control clears the previous call's dismissal.
        (tmp / "mic").touch()
        d.draw("#toolbar","<button>Rejoin</button>")
        d.page.wait_for_timeout(1650)
        assert not d.find("Review in Zarez")
        state("waiting")
        d.draw("#toolbar",LEAVE)
        d.wait("Waiting to record")
        d.shot("auto-waiting")
        assert len([v for v in events() if v["kind"]=="present"])==1
        state("ready")
        d.wait("Recording · Mic on","StaticText")
        d.wait("Your microphone is recorded even when muted in Meet.")
        d.shot("auto-mic")
        d.click("Minimize Zarez");d.wait("Recording · Mic on")
        d.click("Expand Zarez");d.wait("Finish recording")
        d.draw("#toolbar","<button>Rejoin</button>")
        d.page.wait_for_timeout(1650)
        assert not d.find("Finish recording")
        assert len([v for v in events() if v["kind"]=="present"])==2
        d.page.close()
        state("starting")
        e=View(ctx,"https://meet.google.com/opq-rstu-vwx")
        e.draw("#toolbar",LEAVE)
        e.draw("#tiles",'<aside data-participant-id="no-export">Robin</aside>')
        e.wait("Starting recording");e.click("Cancel");e.wait("Disconnected")
        state("ready");e.page.wait_for_timeout(1650)
        assert len([v for v in events() if v["kind"]=="present"])==2
        assert not c.errors and not d.errors and not e.errors
        print("PASS automatic preference check, lobby with cancel icon, leaving before ready, no-click start, caption isolation, toolbar loss after finish, rejoin, waiting for a transcript, mic state and cancel")
        print("PASS restricted origin, lobby, join, explicit review, no pre-start data, caption control, captions, tiles, overlap, pause, self, reserved names, second tab, no words/URLs, finish, temporary toolbar loss, exit, Croatian rejoin and dismiss")
    finally:
        ctx.close()


if __name__ == "__main__":
    with tempfile.TemporaryDirectory(prefix="zarez-meet-browser-") as folder,sync_playwright() as play:
        run(play,pathlib.Path(folder))
