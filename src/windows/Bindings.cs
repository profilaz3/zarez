using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;

namespace VoiceDesktop
{
    internal sealed partial class Desk
    {
        private BindingInfo binding;
        private int finishOnly;
        private TextBlock buttonCount,buttonTest;
        private static readonly string[] bindingEffects={"Start and stop","Finish only","Edit or ask about selected text"};
        private static string BindingIcon(int code)
        {
            int key=code & 255;
            return code>8192?"gamepad":key>=173&&key<=179?"headphones":key<=6?"mouse-pointer-2":"keyboard";
        }
        private FrameworkElement ButtonsPage()
        {
            var choose=Act("Add button",()=>Listen(0),"plus",true);
            meters.Add(()=>choose.IsEnabled=!busy);
            bool pressing=pref.leftAlt!=0&&pref.continuous==0;
            var rows=new List<FrameworkElement>{
                Item("Left Alt",Inline(!pressing?null:MarginOf(Option("Standard mode","gesture",pref.gesture,
                        (0,gestures[0]),(1,gestures[1]),(2,gestures[2])),0,0,12),Switch("Left Alt","leftAlt",pref.leftAlt)),
                    pref.leftAlt==0?"Off":pref.continuous!=0?"Tap to start and finish":"Starts and finishes dictation"),
                Check("Right Ctrl","selectionKey",pref.selectionKey,"Edits replace the selected text. Answers open in a small window.",
                    pref.selectionKey==0?"Off":"Select text, press it and say “make this shorter” or “draft a reply”")};
            foreach(var saved in data.buttons)
            {
                int code=(int)N(saved[0]);
                var edit=Act("Test & edit",()=>Listen(code));
                meters.Add(()=>edit.IsEnabled=!busy);
                rows.Add(Item(S(saved[1]),edit,bindingEffects[(int)N(saved[2])],icon:BindingIcon(code)));
            }
            var media=Act("Use Play / Pause",()=>Listen(179));
            meters.Add(()=>media.IsEnabled=!busy);
            return Stack(MarginOf(Pair(Label("Dictation buttons",16,Ink,600),choose),0,17,0,10),
                Group(rows.ToArray()),
                Section("Audio"),
                Group(Item("Microphone",Act("Select & test",()=>Go("mic")),pref.mic==""?"Automatic":pref.micName,
                        pref.commands!=0?"In Continuous mode, say “Stop listening” on its own to finish.":null),
                    Item("Bluetooth headphones",media,"Start and finish with the headset button","Pair in Windows first. The button must send a media key."),
                    Check("Recording sounds","sounds",pref.sounds,detail:"A rising sound at the start, a falling one at the end")),
                IndicatorPreferences());
        }
        private void Listen(int id)
        {
            if(busy){Notify("Finish the current recording first.");return;}
            binding=null;
            buttonCount=buttonTest=null;
            sheetMeter=null;
            Dialog("binding","Choose a button",Note("Connecting to Windows…"),490,CloseBinding,sheet=="binding");
            Send("buttonListen",id);
        }
        private void CloseBinding()
        {
            binding=null;
            buttonCount=buttonTest=null;
            Send("buttonClose");
        }
        private void ReceiveBinding(Message m)
        {
            if(m.buttonSaved!=null)
            {
                if(sheet=="binding")Dismiss();
                Notify(m.buttonSaved);
                return;
            }
            if(sheet!="binding")return;
            if(m.buttonEnd!=null)
            {
                sheetMeter=null;
                if(m.buttonEnd=="timeout")
                    Dialog("binding","No button detected",Stack(Note("Choose another button or use a media key."),
                        Space(14),Pair(Link("Use Play / Pause",()=>Listen(179),"headphones"),
                            Act("Retry",()=>Listen(0),"refresh-cw",true))),460,CloseBinding,true);
                else {Dismiss();Notify("Keep the app in front while choosing a button.");}
                return;
            }
            if(m.buttonTest!=null && buttonTest!=null)buttonTest.Text=m.buttonTest;
            if(m.button==null)return;
            bool same=binding!=null&&binding.id==m.button.id&&binding.id!=0;
            binding=m.button;
            if(!same){finishOnly=binding.finish;ShowBinding();}
            if(buttonCount!=null)
            {
                buttonCount.Text=binding.count>0?"Detected   ·   "+binding.count+(binding.count==1?" press":" presses"):"Press again to test";
                ShowIn(buttonCount,4);
            }
        }
        private void ShowBinding()
        {
            var b=binding;
            if(b.id==0)
            {
                var glyphs=Center(Inline(new Glyph("headphones",23,Muted),MarginOf(new Glyph("keyboard",23,Muted),19,0,19),
                    new Glyph("gamepad",23,Muted),b.mouse==0?null:MarginOf(new Glyph("mouse-pointer-2",23,Muted),19)));
                var face=Stack(glyphs,Space(17),Center(Label("Press a button now",18,Ink,600)),Space(7),
                    Center(Note("20 seconds   ·   Microphone off")));
                var body=Stack(Box(face,Back,15,All(21)),
                    b.media==0?MarginOf(Note("Windows media controls are unavailable. Try a keyboard button."),0,10):null,
                    Space(18),Pair(Link("Use Play / Pause",()=>Listen(179),"headphones"),Act("Cancel",Dismiss)));
                Dialog("binding","Choose a button",body,505,CloseBinding,true);
                return;
            }
            var head=Stack(Center(new Glyph(BindingIcon(b.id),30,Muted)),Space(9),
                Center(Label(b.label,20,Ink,600,true)),Space(4),buttonCount=Center(Label("",13,Main,550)));
            var picker=new Border();
            var effect=Note("");
            void Select(int mode)
            {
                finishOnly=mode;
                picker.Child=Segment(new[]{"Start and stop","Finish only","Selected text"},mode,Select);
                effect.Text=mode==0?"Replaces this button’s usual action while active.":
                    mode==1?"Keeps its usual action between recordings.":"Edits or answers questions about the text you selected.";
            }
            Select(finishOnly);
            var testLabel=Label("Test with mic",13,Main,600);
            var test=Touch(testLabel,()=>Send("buttonMic"),"Test with microphone",Tint,"#FADDCB",10,Pad(13,9));
            var ribbon=new AudioRibbon(true){Height=52};
            buttonTest=Note("Press the button with the microphone on.");
            var countdown=Label("",12,Muted);
            var mic=Box(Stack(Pair(Label("Headset check",14,Ink,600),test),ribbon,Pair(buttonTest,countdown)),Back,12,All(13));
            var remove=b.known!=0?Link("Remove",()=>Send("buttonRemove",b.id),"trash-2"):Link("Choose another",()=>Listen(0),"rotate-ccw");
            var save=Act("Save button",()=>Send("buttonSave",b.id,finishOnly),"check",true);
            var all=Stack(head,Space(19),picker,Space(8),effect,Space(17),mic,Space(20),Pair(remove,save));
            Dialog("binding","Dictation button",all,489,CloseBinding,true);
            sheetMeter=()=>{
                bool active=live.live=="testing";
                ribbon.Feed(live.level,active);
                countdown.Text=active?"   "+live.remaining+" s":"";
                testLabel.Text=active?"Stop test":"Test with mic";
            };
            sheetMeter();
        }
    }
}
