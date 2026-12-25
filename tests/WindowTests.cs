#if WINDOW_TESTS
// Exercise the real WPF controls with a model-free, synthetic local fixture.
// No keyboard hooks, audio devices, real profile or network access.
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.IO;
using System.Runtime.Serialization.Json;
using System.Threading.Tasks;
using System.Linq;
using System.Collections.Generic;
namespace VoiceDesktop {
internal static class WindowTests {
  public static int Run(string[] args) {
  try {
   RenderOptions.ProcessRenderMode=System.Windows.Interop.RenderMode.SoftwareOnly;
   var app=new Application();
   Desk w=new Desk();
   w.TestSend=s=>Console.WriteLine("Command "+s[0]);
   w.OnTestLoaded=async()=>{try{await w.RunTests(args);}catch(Exception e){Console.WriteLine("FAIL "+e);Environment.ExitCode=2;}w.CloseAfterTests();};
   app.Run(w);
   return Environment.ExitCode;
  }catch(Exception e){Console.WriteLine(e.ToString());return 2;}
  }
}
partial class Desk {
   internal void CloseAfterTests() {discardOnClose=true;Close();}
   State read(string name) {
      using(var f=File.OpenRead("state.json")){
         State state=(State)new DataContractJsonSerializer(typeof(State)).ReadObject(f);
         if(name=="installed"){
             state.speech.selected="speech4";
             state.Find("speech4").installed=state.Find("boltq3").installed=1;
             state.writingPack=1;
         }
         return state;
      }
   }
   IEnumerable<DependencyObject> Walk(DependencyObject c){
     yield return c;
     for(int i=0;i<VisualTreeHelper.GetChildrenCount(c);++i)
       foreach(var child in Walk(VisualTreeHelper.GetChild(c,i)))yield return child;
   }
   async Task shot(string label, bool? night=null) {
     // Allow the initial composition, focus and navigation transitions to settle.
     await Task.Delay(label=="w-welcome"?1500:315);
     UpdateLayout();
     if(root.ActualWidth<1 || root.ActualHeight<1)throw new Exception("No content in "+label);
     if(sheet!=null && !shade.IsVisible)throw new Exception("Invisible dialog in "+label);
     var bitmap=new RenderTargetBitmap((int)root.ActualWidth,(int)root.ActualHeight,96,96,PixelFormats.Pbgra32);
     bitmap.Render(root);
     if(night.HasValue) {
         // Verify the rendered surface as well as the preference. A state
         // refresh can restore the light palette before the capture runs.
         int stride=bitmap.PixelWidth*4;
         var row=new byte[stride];
         bitmap.CopyPixels(new Int32Rect(0,bitmap.PixelHeight/2,bitmap.PixelWidth,1),row,stride,0);
         int dark=0;
         for(int x=0;x<stride;x+=4)
             if(row[x+3]>240 && row[x]+row[x+1]+row[x+2]<3*128)dark++;
         if(Theme.Night!=night.Value || (dark>bitmap.PixelWidth/2)!=night.Value)
             throw new Exception("Incorrect rendered theme in "+label);
     }
     if(label=="theme-graphite-dictate"||label=="theme-graphite-compact-dictate") {
         var mic=Walk(root).OfType<MicrophoneSymbol>().First(v=>v.IsVisible);
         var center=mic.TranslatePoint(new Point(mic.ActualWidth/2,mic.ActualHeight/2),root);
         foreach(int offset in new[]{-29,29}) {
             var pixel=new byte[4];
             bitmap.CopyPixels(new Int32Rect((int)center.X,(int)center.Y+offset,1,1),pixel,4,0);
             if(pixel.Min()<205)throw new Exception("Graphite microphone has a dark gradient endpoint");
         }
     }
     var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));
     using(var f=File.Create("screens/"+label+".png"))png.Save(f);
     var controls=Walk(root).OfType<Button>().Where(b=>b.IsVisible).Select(b=>AutomationProperties.GetName(b));
     Console.WriteLine(label+" "+root.ActualWidth+"x"+root.ActualHeight+" overflow "+scroll.ScrollableHeight+" controls "+String.Join(" | ",controls).Substring(0,Math.Min(175,String.Join(" | ",controls).Length)));
   }
   void click(string name) {
     UpdateLayout();
     var btn=Walk(root).OfType<Button>().FirstOrDefault(b=>b.IsVisible && b.IsEnabled && AutomationProperties.GetName(b)==name);
     if(btn==null)throw new Exception("Missing enabled control "+name+" on "+route+" / "+sheet);
     btn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
   }
   private static Machine Example(int size=12)
   {
       const long gib=MemoryPlan.GiB;
       return new Machine{Gpu=size==12?"NVIDIA GeForce RTX 4070":size==4?"NVIDIA GeForce RTX 3050 Laptop GPU":"Example GPU",
           Cpu="AMD Ryzen 7 7800X3D",Threads=16,Ram=32*gib,FreeRam=20*gib,Vram=size*gib,
           Budget=size*gib-(size==12?gib:gib/5),Dedicated=true,Vulkan=true,Probed=true};
   }
   private static void CheckHardwarePlans()
   {
       const long gib=MemoryPlan.GiB;
       var catalog=Catalog.All;
       if(catalog.Length!=ModelNotes.Count || !catalog.All(ModelNotes.HasEntry) ||
           catalog.Any(m=>String.IsNullOrWhiteSpace(ModelNotes.For(m))||ModelNotes.For(m).Length>40) ||
           catalog.Select(ModelNotes.For).Distinct().Count()!=catalog.Length)
           throw new Exception("Each catalog file needs its own short description");
       var voices=catalog.Where(m=>m.IsSpeech);
       var writers=catalog.Where(m=>!m.IsSpeech);
       void verify(Machine pc,string expectedVoice,string expectedWriter,bool simultaneous,bool forced=false,long? free=null)
       {
           var plan=new MemoryPlan(pc,forced,free,Catalog.Reserve);
           var voice=plan.Speech(voices);
           var writer=plan.Writer(writers,voice);
           if(voice.key!=expectedVoice||writer.key!=expectedWriter||plan.CanStayLoaded(writer,voice)!=simultaneous)
               throw new Exception("Unexpected recommendation for "+pc.Gpu+" "+voice.key+" "+writer.key);
           long v=plan.Usage(voice),w=plan.Usage(writer);
           if(plan.WithWriter(voice,writer)!=(plan.SeparateCpu(writer,voice)?v:v+w)||v<=voice.bytes||w<=writer.bytes)
               throw new Exception("Invalid peak estimate");
       }
       verify(Example(),"speech-nano","fast",true);
       verify(Example(4),"speech-nano","fast",true);
       verify(Example(8),"speech-nano","fast",true);
       verify(Example(2),"speech-nano","sotto",false);
       verify(Example(),"speech-nano","fast",true,true);
       verify(Example(),"speech-nano","fast",true,false,2*gib);
       var limited=Example();
       limited.Budget=5*gib/2;
       verify(limited,"speech-nano","fast",true);
       limited.Budget=0;
       verify(limited,"speech-tiny","sotto",false);
       limited.Budget=null;
       verify(limited,"speech-nano","fast",true);
       limited.Dedicated=false;
       verify(limited,"speech-nano","fast",true);
       var fallback=new Machine{Threads=4,Ram=8*gib,FreeRam=4*gib};
       verify(fallback,"speech-nano","sotto",true);
       var active=Example();
       active.Budget=gib;
       active.ModelsPresent=true;
       var resident=new MemoryPlan(active,false,gib,Catalog.Reserve,3*gib);
       var small=writers.First(m=>m.key=="boltq3");
       var big=writers.First(m=>m.key=="bolt");
       if(resident.Available!=active.Vram || !resident.CanStayLoaded(small)||resident.CanStayLoaded(big))
           throw new Exception("Resident weights counted twice or writer budget ignored");
       var full=new MemoryPlan(Example(),false,null,Catalog.Reserve);
       var general=writers.Where(m=>!m.IsCleanup);
       if(full.Writer(general,full.Speech(voices)).key!="bonsai4" ||
          full.Writer(writers,full.Speech(voices),true).key!="spokenly")
           throw new Exception("Task or language recommendation missing");
       var narrow=Example(4);
       var smallGpu=new MemoryPlan(narrow,false,null,Catalog.Reserve);
       if(smallGpu.Writer(general,smallGpu.Speech(voices)).key!="bonsai4" || !smallGpu.CanStayLoaded(writers.First(m=>m.key=="bonsai4"),smallGpu.Speech(voices)) ||
          smallGpu.CanStayLoaded(big,smallGpu.Speech(voices)) || smallGpu.CanStayLoaded(small))
           throw new Exception("A small GPU should keep both models only when they fit");
       var fast=writers.First(m=>m.key=="fast");
       var q8first=voices.First(m=>m.key=="speech8");
       var budget=voices.First(m=>m.key=="speech8").bytes+Catalog.CompactGpuExtra+fast.bytes;
       narrow.Budget=budget-1;
       var tight=new MemoryPlan(narrow,false,null,Catalog.Reserve);
       if(tight.CanStayLoaded(fast) || tight.Writer(writers,voices.First(m=>m.key=="speech8")).key!="sotto")
           throw new Exception("Compact budget boundary incorrect");
       if(!tight.Clash(fast,q8first)&&!tight.SeparateCpu(fast,q8first)||!smallGpu.Clash(big,smallGpu.Speech(voices))||
          smallGpu.Clash(writers.First(m=>m.key=="bonsai4"),smallGpu.Speech(voices))||smallGpu.Clash(null,q8first)||
          !smallGpu.Limited(smallGpu.Speech(voices),big))
           throw new Exception("Missing or needless warning about a pair");
       narrow.Budget=null;
       var unknown=new MemoryPlan(narrow,false,null,Catalog.Reserve);
       if(unknown.Clash(writers.First(m=>m.key=="bonsai4"),smallGpu.Speech(voices))||!unknown.Clash(big,smallGpu.Speech(voices)))
           throw new Exception("Unknown free memory needs only certain warnings");
       if(new MemoryPlan(narrow,false,null,Catalog.Reserve).CanStayLoaded(fast))
           throw new Exception("Unknown free memory treated as available");
       var spoken=writers.First(m=>m.key=="spokenly");
       var split=new MemoryPlan(Example(4),false,null,0,fast.bytes,spoken.bytes);
       var q8=voices.First(m=>m.key=="speech8");
       if(!split.SeparateCpu(spoken,q8)||split.SeparateCpu(fast,q8)||split.SeparateCpu(small,q8)||
          split.WithWriter(q8,spoken)!=split.Usage(q8)||split.WriterUnit(spoken,q8)!="RAM")
           throw new Exception("Speech and CPU cleanup must have separate memory figures");
       var insufficient=new MemoryPlan(Example(4),false,null,0,fast.bytes,spoken.bytes-1);
       if(insufficient.SeparateCpu(spoken,q8)||insufficient.CanStayLoaded(spoken,q8))
           throw new Exception("Used too much system RAM");
       var lowDisk=new MemoryPlan(Example(),false,900000000,Catalog.Reserve);
       if(!lowDisk.DiskConstrained(voices,writers)||!lowDisk.SpaceFor(lowDisk.Speech(voices),
           lowDisk.Writer(writers,lowDisk.Speech(voices))))throw new Exception("Unexpected disk recommendation");
       var local=new Model{key="bolt",installed=1,bytes=big.bytes};
       if(!resident.SpaceFor(local)||resident.SpaceFor(big)||resident.SpaceFor(local,big))
           throw new Exception("Existing downloads counted twice");
       fallback.ReadAdapter("Z1\t1\t1\t2\t50\t1\tUnknown");
       if(fallback.Probed)throw new Exception("Invalid budget accepted");
       fallback.ReadAdapter("Z1\t1\t1\t4294967296\t0\t1\tExample\r\n");
       if(!fallback.Probed || !fallback.Vulkan || fallback.Budget!=0 || fallback.Vram!=4*gib)
           throw new Exception("GPU probe result lost");
       Console.WriteLine("Hardware and memory plans passed");
   }
   private static void CheckGuidePlan()
   {
       var catalog=Catalog.All;
       var voices=catalog.Where(m=>m.IsSpeech).ToArray();
       var writers=catalog.Where(m=>!m.IsSpeech).ToArray();
       var plan=new MemoryPlan(Example(),false,null,Catalog.Reserve);
       if(voices.Length!=20 || voices.Count(SpeechModels.CohereFull)!=3 ||
          !voices.All(v=>v.Offered&&SpeechModels.Matches(v,"en")&&SpeechModels.Codes(v).Distinct().Count()==SpeechModels.Codes(v).Length))
           throw new Exception("Incomplete speech choices or language coverage");
       foreach(var language in voices.SelectMany(SpeechModels.Codes).Distinct())
       {
           var pick=plan.Speech(voices,null,language);
           if(!SpeechModels.Matches(pick,language)||String.IsNullOrEmpty(SpeechModels.Language(language)))
               throw new Exception("Invalid speech filter "+language);
       }
       if(plan.Speech(voices,null,"auto").key!="speech-qwen17"||plan.Speech(voices,null,"hr").key!="speech-large"||
          plan.Speech(voices,null,"ja").key!="speech-nano"||plan.Speech(voices).key!="speech-nano"||plan.Speech(voices,null,"yue").key!="speech-sense"||
          plan.Speech(voices,null,"hi").key=="speech-nano")
           throw new Exception("Language and hardware recommendation missing");
       var speech=voices.First(m=>m.key=="speech6");
       var writer=writers.First(m=>m.key=="sotto");
       var small=new MemoryPlan(Example(2),false,speech.bytes+Catalog.Reserve,Catalog.Reserve);
       if(!small.SpaceFor(speech)||small.SpaceFor(speech,writer)||!small.Limited(speech,writer)||
          small.WithWriter(speech,null)!=small.Usage(speech))
           throw new Exception("Guide double-counted a file or missed a disk or memory constraint");
       var installed=new Model{key=speech.key,bytes=speech.bytes,installed=1};
       var offline=new MemoryPlan(Example(),false,0,Catalog.Reserve);
       if(MemoryPlan.Download(installed)!=0||!offline.SpaceFor(installed)||!small.SpaceFor(installed,writer))
           throw new Exception("An installed model still needs download space");
       if(writers.Any(m=>m.Offered&&m.bytes>1600000000)||!writers.Any(m=>!m.Offered)||
          !new Model{key="bolt",bytes=6180446624,installed=1}.Offered)
           throw new Exception("Compact downloads or upgrade support broken");
       foreach(var size in new[]{2,4,8,12,24,48})
       {
           var pc=new MemoryPlan(Example(size),false,null,Catalog.Reserve);
           if(pc.Writer(writers.Where(m=>!m.IsCleanup),pc.Speech(voices)).bytes>1600000000)
               throw new Exception("Large writer recommendation on "+size+" GiB GPU");
       }
       Console.WriteLine("Catalog, language, speech-only, compact writer and disk limits passed");
   }
   private void CheckSetupHandoff()
   {
       string folder=Path.Combine(Path.GetTempPath(),"Zarez-"+Guid.NewGuid().ToString("N"));
       Directory.CreateDirectory(folder);
       try
       {
           string file=Path.Combine(folder,"CohereDictation.ini");
           var picks=new ModelChoices(folder);
           if(picks.Read(true)!=null||picks.Read(false)!=null||File.Exists(file))
               throw new Exception("Reading setup defaults created preferences");
           File.WriteAllText(file,"[Dictation]\r\nSpeechModel=speech4\r\nCleanupModel=fast\r\nWriting=3\r\n"+
               "[ModelPicker]\r\nSpeech=sotto\r\nWriter=unknown\r\n");
           if(picks.Read(true)!=null||picks.Read(false)!=null||picks.Read(true,true)!="speech4"||
              picks.Read(false,true)!="fast")throw new Exception("Invalid IDs were accepted");
           if(!picks.Save(true,"speech6")||!picks.Save(false,"sotto"))
               throw new Exception("Unable to store deferred choices");
           if(picks.SaveLanguage(data.Find("speech6"),"hr")||!picks.SaveLanguage(data.Find("speech6"),"en")||
              picks.Language(data.Find("speech6"))!="en")throw new Exception("Invalid saved speech language");
           RestoreChoices(new ModelChoices(folder));
           PickDefaults();
           if(speechKey!="speech6"||writerKey!="sotto"||picks.Read(true,true)!="speech4"||
              picks.Read(false,true)!="fast"||!File.ReadAllText(file).Contains("Writing=3"))
               throw new Exception("Deferred selection was lost or changed active settings");
           if(!picks.Save(false,ModelChoices.None))throw new Exception("Speech only was not saved");
           RestoreChoices(new ModelChoices(folder));
           started=true;Render();UpdateLayout();
           if(writerKey!=ModelChoices.None||!Walk(root).OfType<Button>().Any(b=>
               b.IsVisible&&AutomationProperties.GetName(b)=="Download · "+ModelName(data.Find(Catalog.DefaultWriter))))
               throw new Exception("No way to add a second model after choosing speech only");
           Pick(data.Find("speech4"));Pick(data.Find("fast"));
           if(picks.Read(true)!=null||picks.Read(false)!=null||!RetainedFiles.OnlyData(folder))
               throw new Exception("An old setup selection overrode a later choice");
       }
       finally
       {
           setupChoices=null;started=false;speechLanguage=null;
           speechPicked=writerPicked=false;
           PickDefaults();Render();
           Directory.Delete(folder,true);
       }
       Console.WriteLine("Setup preferences, first-launch handoff and override tests passed");
   }
   // Typed text is not lost by one Escape, a click outside or the close button.
   private void CheckUnsaved()
   {
       Go("book",false);
       RuleEditor(null,false);
       Leave();
       if(sheet!=null)throw new Exception("An untouched entry should close at once");
       RuleEditor(null,false);UpdateLayout();
       var phrase=Walk(shade).OfType<TextBox>().First();
       phrase.Text="get hub";Leave();
       if(sheet!="rule")throw new Exception("Escape dropped a typed entry");
       Leave();
       if(sheet!=null)throw new Exception("A second close should discard the entry");
       var original=drafts[1].Clone();
       if(!MayClosePrompts())throw new Exception("Closing was blocked without changes");
       drafts[1].instruction+=" Keep it short.";
       if(MayClosePrompts()||sheet!="promptClose")throw new Exception("Unsaved prompt was dropped");
       click("Review changes");
       if(route!="writing"||writeMode!=1||sheet!=null)throw new Exception("Unsaved prompt not shown");
       drafts[1]=original;
       // Another language in the list changes nothing until a model is chosen.
       string before=SpeechLanguage;
       shownLanguage=before=="de"?"fr":"de";
       if(SpeechLanguage!=before||ShownLanguage==before)throw new Exception("Browsing changed the spoken language");
       shownLanguage=null;
       // A model cannot be switched while a recording runs.
       recordStage=RecordStage.Decoding;
       SelectFile(data.speech.models.First());
       bool blocked=sheet==null&&pending.Length==0;
       BeginSetup(data.speech.models.First(),null);
       blocked&=!preparing;
       recordStage=RecordStage.Setup;
       if(!blocked)throw new Exception("Setup started during a recording");
       Go("home",false);
       Console.WriteLine("Unsaved text, language list and busy setup tests passed");
   }
   private static void CheckSetupFolder()
   {
       string folder=Path.Combine(Path.GetTempPath(),"Zarez-"+Guid.NewGuid().ToString("N"));
       string writing=Path.Combine(folder,"Writing");
       Directory.CreateDirectory(writing);
       try
       {
           if(!RetainedFiles.OnlyData(folder))throw new Exception("Empty writing folder blocked reinstall");
           File.WriteAllText(Path.Combine(folder,"CohereDictation.ini"),"fixture");
           foreach(var model in Catalog.All)
               File.WriteAllText(Path.Combine(model.IsSpeech?folder:writing,model.file),"fixture");
           if(!RetainedFiles.OnlyData(folder))throw new Exception("Retained files blocked reinstall");
           string conflict=Path.Combine(writing,"README.txt");
           File.WriteAllText(conflict,"unrelated");
           if(RetainedFiles.OnlyData(folder))throw new Exception("Unexpected writer file accepted");
           File.Delete(conflict);
           Directory.CreateDirectory(Path.Combine(folder,"unrelated"));
           if(RetainedFiles.OnlyData(folder))throw new Exception("Unexpected folder accepted");
       }
       finally{Directory.Delete(folder,true);}
       Console.WriteLine("Setup folder tests passed");
   }
   private State DashboardFixture()
   {
      var test=read("installed");
      test.recent=new object[][]{
          new object[]{"13:15:05","Could we move the demo to Thursday at 2:30, Berlin time?","Um, so move the demo to Thursday at 2:30, Berlin time?","Could we move the demo to Thursday at 2:30, Berlin time?","",1,504,0,1},
          new object[]{"13:11:47","Please send the blue folder to Sarah on Friday morning.","","","",0,0,0,2},
          new object[]{"12:44:05","I’ll be at the station in ten minutes.","","","",0,0,0,3}};
      // Example data exercises non-monotonic histories and two cold starts.
      test.stats=Enumerable.Range(1,22).Select(i=>{
          int words=13+i*17%49+i%5*6;
          int duration=words*60000/(112+i*23%42-i%4*6);
          int cold=i%9==0?712:0;
          int generation=187+words*6+i%5*26;
          return new long[]{20261219,135900-i*100,words,words*5,duration,duration-257,
              generation,generation+cold+54+i%3*16,cold,1,0,0,0,0,0};
      }).ToArray();
      test.inputs=new object[][]{new object[]{"usb","Headset microphone (Bluetooth)",1},new object[]{"built-in","Microphone Array",0}};
      test.buttons=new object[][]{new object[]{179,"Play / Pause",1}};
      test.book=new object[][]{new object[]{"get hub","GitHub",0},new object[]{"my address","Broadway, New York",1}};
      return test;
   }
   private static void CheckPalette()
   {
      double Channel(byte value)
      {
          double c=value/255d;
          return c<=.04045?c/12.92:Math.Pow((c+.055)/1.055,2.4);
      }
      double Luma(string key,int id)
      {
          var c=Paint.Raw(Theme.Color(key,id)).Color;
          return .2126*Channel(c.R)+.7152*Channel(c.G)+.0722*Channel(c.B);
      }
      for(int id=1;id<Theme.Names.Length;id++)
      {
          void Verify(string fg,string bg,double required=4.5)
          {
              double a=Luma(fg,id),b=Luma(bg,id);
              double ratio=(Math.Max(a,b)+.05)/(Math.Min(a,b)+.05);
              if(ratio<required)throw new Exception(Theme.Names[id]+" contrast "+fg+" on "+bg+" = "+ratio.ToString("0.00"));
          }
          foreach(string bg in new[]{Back,Paper,Soft,Tint,Sage,Lilac})
              foreach(string fg in new[]{Ink,Muted,Main})Verify(fg,bg);
          foreach(string fg in new[]{Warn,Purple,Gold,Good,"#777571"})Verify(fg,Paper);
          Verify("@railText","#F5F4F0");Verify("@railInk","@railItem");Verify("@railActive","@railItem");
          Verify("@segmentInk","@segment");Verify(Muted,"#EEEDE9");
          Verify("@onAction",ActionFill);Verify("@onAction","#393834");Verify(OnFill,WarningFill);
          Verify("@micInk","@mic",3);Verify("@onRecord","@record",3);
      }
      Console.WriteLine("Five theme palette checks passed");
   }
   private async Task CheckThemes()
   {
      CheckPalette();
      machine=Example();
      State ExampleState(int id)
      {
        var state=DashboardFixture();
        state.settings.theme=id;
        state.Find("fast").installed=state.Find("spokenly").installed=1;
        return state;
      }
      var originalSend=TestSend;
      object[] command=null;
      TestSend=row=>command=row;
      Receive(new Message{state=ExampleState(0)});
      Go("settings");
      await Task.Delay(340);
      UpdateLayout();
      Button Control(string name)=>Walk(content).OfType<Button>().First(b=>AutomationProperties.GetName(b)==name);
      void Check(bool condition,string reason)
      {
          if(!condition)throw new Exception(reason+" (preference "+pref.theme+", displayed "+Theme.Id+")");
      }
      void ValidateSelection(int id)
      {
          UpdateLayout();
          Check(Theme.Id==Theme.Resolve(id)&&pref.theme==id,"Wrong theme");
          Check(Walk(content).OfType<ThemeSample>().Count()==5,"Missing theme samples");
          Check(AutomationProperties.GetItemStatus(Control("Follow Windows"))==(id==0?"On":"Off"),"Wrong follow switch");
          for(int k=1;k<Theme.Names.Length;k++)
          {
              var button=Control(Theme.Names[k]+" theme");
              Check(button.IsTabStop==(k==Theme.Id),"Wrong tab stop");
              Check(AutomationProperties.GetItemStatus(button).Contains("Selected")==(k==Theme.Id),"Wrong selected status");
              Check(button.ActualWidth>=84&&button.ActualHeight>78,"Tile clipped");
          }
      }
      async Task Acknowledge(int id)
      {
          Check(command!=null&&S(command[0])=="setting"&&S(command[1])=="theme"&&N(command[2])==id,
              "Missing or incorrect theme setting command");
          command=null;
          Receive(new Message{state=ExampleState(id)});
          // A settings write also posts a tray update. Exercise consecutive
          // replies before layout, then an unrelated state refresh after it.
          Receive(new Message{state=ExampleState(id)});
          UpdateLayout();
          await Task.Delay(70);
          Receive(new Message{state=ExampleState(id)});
          UpdateLayout();
          await Task.Delay(70);
          ValidateSelection(id);
          string target=id==0?"Follow Windows":Theme.Names[id]+" theme";
          Check(Control(target).IsKeyboardFocused,"Keyboard focus lost at "+target);
      }
      ValidateSelection(0);
      await shot("theme-windows");
      int resolved=Theme.Id;
      click("Follow Windows");await Acknowledge(resolved);
      click("Follow Windows");await Acknowledge(0);
      click("Graphite theme");await Acknowledge(5);
      async Task KeyTo(Key key,int target)
      {
          var button=Control(Theme.Names[Theme.Id]+" theme");
          var e=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(button),Environment.TickCount,key)
              {RoutedEvent=Keyboard.PreviewKeyDownEvent};
          button.RaiseEvent(e);
          Check(e.Handled,"Theme key ignored");
          await Acknowledge(target);
      }
      await KeyTo(Key.Right,1);
      await KeyTo(Key.Left,5);
      await KeyTo(Key.Home,1);
      await KeyTo(Key.End,5);
      await KeyTo(Key.Left,4);
      SettingsTab("Controls");click("Preview");
      Check(command?.Length==1&&S(command[0])=="preview","Preview must not record");
      command=null;
      Receive(new Message{live="recording",ms=11000,level=200});
      Check(!Control("Preview").IsEnabled,"The indicator preview should be locked during recording");
      SettingsTab("General");
      Check(!Control("Light theme").IsEnabled&&!Control("Follow Windows").IsEnabled,
          "Appearance should be locked during recording");
      Receive(new Message{live="idle"});
      click("Follow Windows");await Acknowledge(0);
      // Exercise the deferred system update without editing the user's registry.
      var system=Theme.Id;
      Dialog("sample","Sample",Note("Window setting change"));
      Theme.Apply(Theme.Graphite);
      Receive(new Message{themeChanged=1});
      Check(sheet=="sample"&&themePending&&Theme.Id==Theme.Graphite,"System update replaced an open dialog");
      Dismiss();
      await Task.Delay(85);
      Check(!themePending&&Theme.Id==system,"Deferred change not applied");
      Check(Theme.Resolve(99)==system&&Theme.Resolve(-1)==system,"Invalid setting fallback");
      // A live system preference change must preserve a draft, selection and search.
      Go("writing");
      await Task.Delay(100);
      sourceText.Text="The draft should survive.";
      sourceText.Focus();sourceText.Select(4,5);
      Theme.Apply(Theme.Graphite);
      Receive(new Message{themeChanged=1});
      await Task.Delay(100);
      Check(editorFocused()&&sourceText.Text=="The draft should survive."&&sourceText.SelectedText=="draft","Draft focus or text lost");
      Go("history");
      await Task.Delay(100);
      search.Focus();search.Text="station";search.Select(1,3);
      Theme.Apply(Theme.Graphite);
      Receive(new Message{themeChanged=1});
      await Task.Delay(100);
      Check(search.IsKeyboardFocused&&search.Text=="station"&&search.SelectedText=="tat","Search focus or text lost");
      sample="";
      Console.WriteLine("Theme selection, shortcuts, focus, follow mode, draft, search, dialog and recording guards passed");
      foreach(int id in new[]{1,2,3,4,5})
      {
          Width=1090;Height=782;
          SettingsTab("General");
          click(Theme.Names[id]+" theme");
          await Acknowledge(id);
          string prefix="theme-"+Theme.Names[id].ToLowerInvariant()+"-";
          bool night=id==Theme.Dark||id==Theme.Graphite;
          Check(Theme.Night==night,"Light/dark chrome flag");
          Check(((SolidColorBrush)Resources["BodyInk"]).Color==Paint.Brush(Ink).Color,"Stale resources");
          Check(((SolidColorBrush)toast.Background).Color==Paint.Brush("#282725").Color,"Stale toast");
          await shot(prefix+"settings",night);
          foreach(var choice in Walk(scroll).OfType<Button>().Where(b=>AutomationProperties.GetName(b).EndsWith(" theme")))
              Check(choice.TranslatePoint(new Point(0,choice.ActualHeight),scroll).Y<=scroll.ViewportHeight,"Theme choices need scrolling");
          Go("home");
          await shot(prefix+"dictate",night);
          Check(!Walk(root).OfType<AudioRibbon>().Any(r=>r.Running),"Idle theme starts a clock");
          for(int i=0;i<48;i++)
          {
              int value=(int)(45+Math.Abs(Math.Sin(.38*i)*Math.Cos(.71*i+.24))*921);
              Receive(new Message{live="recording",level=value*12,envelope=value,ms=24000+i*50});
              await Task.Delay(50);
          }
          await shot(prefix+"recording",night);
          if(!SystemParameters.ClientAreaAnimation)
              Check(!Walk(root).OfType<AudioRibbon>().Any(r=>r.Running),"Reduced motion started an animation clock");
          Receive(new Message{live="processing",ms=26400});await shot(prefix+"processing",night);
          Receive(new Message{live="idle"});
          foreach(var page in new[]{"models","writing","mic","book","history","stats"})
          {
              Go(page);
              await shot(prefix+page,night);
              if(page=="models"){click("This PC");await shot(prefix+"hardware",night);Dismiss();}
          }
          foreach(var tabName in new[]{"Controls","Text","Meetings","Advanced"})
          {
              SettingsTab(tabName);
              await shot(prefix+tabName.ToLowerInvariant()+"-settings",night);
          }
          Width=638;Height=570;
          SettingsTab("General");await shot(prefix+"compact-settings",night);
          ValidateSelection(id);
          Go("home");await shot(prefix+"compact-dictate",night);
      }
      TestSend=originalSend;
      Console.WriteLine("Five theme desktop tests passed");
   }
   private static string LiveTranscript(TextBlock block)=>
       String.Concat(block.Inlines.OfType<System.Windows.Documents.Run>().Select(r=>r.Text));
   private async Task CheckModelBrowser()
   {
      machine=Example();
      started=true;Receive(new Message{state=read("installed")});CheckUnsaved();
      toastTimer.Stop();toast.Visibility=Visibility.Collapsed;
      var previous=TestSend;
      object[] command=null;
      TestSend=x=>command=x;
      void Sent(params string[] expected)
      {
          if(command==null||!command.Select(S).SequenceEqual(expected))
              throw new Exception("Missing model command "+String.Join(", ",expected));
          command=null;
      }
      State Fixture(long? room)
      {
          var state=read("fresh");
          var samples=DashboardFixture();
          state.recent=samples.recent;state.stats=samples.stats;
          state.speech.selected="speech-nano";
          state.lab.saved[1].model=state.lab.saved[2].model="bonsai4";
          state.settings.writing=1;
          state.settings.theme=Theme.Graphite;
          state.ready=room.HasValue?1:0;state.writerLimit=room;state.cleanupRamLimit=0;
          state.Find("speech-nano").installed=state.Find("bonsai4").installed=1;
          state.Find("speech-en").installed=state.Find("bonsai2").installed=1;
          return state;
      }
      IEnumerable<string> Actions()
      {
          UpdateLayout();
          return Walk(root).OfType<Button>().Where(b=>b.IsVisible).Select(AutomationProperties.GetName);
      }
      bool Warning()
      {
          UpdateLayout();
          return Walk(root).OfType<TextBlock>().Any(t=>t.IsVisible&&t.Text.StartsWith("Low free memory"));
      }
      long room=Fixture(null).Find("bonsai4").bytes;
      speechLanguage=null;started=true;speechPicked=writerPicked=false;
      Receive(new Message{state=Fixture(0)});Go("home",false);
      if(!Warning()||!Plan.Possible(ActiveWriter,ActiveVoice))throw new Exception("Transient shortage mistaken for a permanent limit");
      if(Actions().Any(a=>a=="Speech model"||a=="After recording"||a=="Change"||a=="Suggested pairs")||
          Actions().Count(a=>a=="Models")!=1)throw new Exception("Duplicate model controls on Dictate");
      Receive(new Message{state=Fixture(room)});
      if(Warning())throw new Exception("Stale worker warning on Dictate");
      await shot("w-dictate-recovered",true);
      click("Models");
      if(route!="models"||sheet!=null||!Actions().Contains("Use · "+ModelName(data.Find("speech-en")))||
          !Actions().Contains("Use · "+ModelName(data.Find("bonsai2"))))throw new Exception("Direct speech and writing choices missing");
      if(!data.speech.models.Concat(data.lab.models).Where(m=>m.Offered)
          .All(m=>Actions().Count(a=>a=="About "+m.name)==1))throw new Exception("A file was hidden behind another selection");
      await shot("w-models-direct",true);
      click("This PC");await shot("w-models-hardware",true);
      Receive(new Message{state=Fixture(0)});
      if(!Warning()||Walk(shade).OfType<TextBlock>().Any(t=>t.Text.Contains("12.0 GiB available")))
          throw new Exception("Incorrect available memory or stale PC details");
      Receive(new Message{state=Fixture(room)});
      if(Warning())throw new Exception("Warning outlived the shortage");
      Dismiss();
      click("About "+ActiveWriter.name);
      Receive(new Message{state=Fixture(0)});
      bool InDetails()=>Walk(shade).OfType<TextBlock>().Any(t=>t.IsVisible&&t.Text.StartsWith("Low free memory"));
      UpdateLayout();if(!InDetails())throw new Exception("Open writer details missed the low memory signal");
      Receive(new Message{state=Fixture(room)});
      UpdateLayout();if(InDetails()||sheet!="details")throw new Exception("Open writer details did not recover");
      Dismiss();
      search.Focus();search.Text="streaming";search.Select(2,3);
      Receive(new Message{state=Fixture(0)});UpdateLayout();
      if(search.Text!="streaming"||search.SelectedText!="rea")throw new Exception("Memory refresh dropped search text or selection");
      Receive(new Message{state=Fixture(room)});
      if(Actions().Count(n=>n.StartsWith("About "))!=3)throw new Exception("Search did not show three streaming models");
      click("Use · "+ModelName(data.Find("speech-en")));
      Sent("useModel","speech-en","en");
      Receive(new Message{labInstalled="speech-en",selected=1});
      search.Text="";click("Use · "+ModelName(data.Find("bonsai2")));
      Sent("useModel","bonsai2");
      Receive(new Message{labInstalled="bonsai2",selected=1});
      click("Download · "+ModelName(data.Find("speech8")));Sent("getAndUse","speech8","en");
      Receive(new Message{labDownload="speech8",queued="",bytes=9988});
      click("Queue · "+ModelName(data.Find("sotto")));Sent("queueModel","sotto");
      Receive(new Message{labDownload="speech8",queued="sotto",bytes=19988});
      click("Unqueue · "+ModelName(data.Find("sotto")));Sent("unqueueModel");
      Receive(new Message{labDownload="speech8",queued="",bytes=29988});
      click("Cancel · "+ModelName(data.Find("speech8")));Sent("cancelModel");
      Receive(new Message{labInstallError="Download cancelled.",modelKey="speech8"});
      click("Summarize");Sent("setting","writing","2");
      click("Clean up");
      if(command!=null||sheet!=null||requestedMode!=3||Actions().Contains("Use · "+ModelName(data.Find("bonsai2"))))
          throw new Exception("Missing writer changed the saved mode or opened another selector");
      click("Download · "+ModelName(data.Find("sotto")));
      Sent("getAndUse","sotto");
      Receive(new Message{labDownload="sotto",bytes=98000});
      click("Cancel · "+ModelName(data.Find("sotto")));Sent("cancelModel");
      Receive(new Message{labInstallError="Download cancelled.",modelKey="sotto"});
      if(activateModel!=""||pref.writing!=1||command!=null)throw new Exception("Cancelled installation changed the output");
      click("Download · "+ModelName(data.Find("sotto")));Sent("getAndUse","sotto");
      Receive(new Message{labDownload="sotto",bytes=98000});
      var clean=Fixture(room);
      clean.lab.saved[3].model="sotto";clean.Find("sotto").installed=1;
      Receive(new Message{state=clean});
      Receive(new Message{labInstalled="sotto",selected=1});
      Sent("setting","writing","3");
      if(requestedMode!=0||activateModel!="")throw new Exception("Pending choice not cleared");
      Receive(new Message{state=Fixture(null)});
      machine=Example();machine.Budget=128*MemoryPlan.MiB;
      Go("home",false);
      if(!Warning())throw new Exception("Missing desktop pressure warning");
      int checks=0;
      TestDetect=()=>{checks++;return Task.FromResult(Example());};
      Activate();await Task.Delay(150);
      RefreshMemory(false);
      if(Warning()||checks!=1)throw new Exception("Unloaded recorder held a stale hardware snapshot");
      RefreshMemory(false);
      if(checks!=1)throw new Exception("Unnecessary hardware poll");
      TestDetect=null;
      machine=Example(1);Render();
      if(Warning()||!Plan.Clash(ActiveWriter,ActiveVoice)||Plan.Possible(ActiveWriter,ActiveVoice))
          throw new Exception("Undersized machine incorrectly treated as a temporary shortage");
      machine=Example();toastTimer.Stop();toast.Visibility=Visibility.Collapsed;
      var oldWidth=Width;var oldHeight=Height;
      Width=640;Height=555;await Task.Delay(165);
      await shot("w-dictate-compact",true);
      Go("models",false);
      await shot("w-models-compact",true);
      Width=oldWidth;Height=oldHeight;await Task.Delay(165);
      TestSend=previous;
      Console.WriteLine("Direct catalog, recovery with and without a worker, cancel, explicit output activation and compact layout passed.");
   }
   private async Task CheckStreaming() {
      machine=Example();
      started=true;speechPicked=writerPicked=false;
      speechLanguage="en";speechSearch="";
      var previous=TestSend;
      object[] command=null;
      TestSend=x=>command=x;
      var ordinary=read("installed");
      ordinary.Find("speech-en").installed=1;
      Receive(new Message{state=ordinary}); Go("home",false);
      if(!data.speech.models.Where(v=>Catalog.Streams(v.key)).Select(v=>v.key).OrderBy(k=>k)
           .SequenceEqual(new[]{"speech-en","speech-multi","speech-realtime"}))throw new Exception("Invalid streaming catalog");
      string use="Use · "+ModelName(data.Find("speech-en"));
      string get="Download · "+ModelName(data.Find("speech-multi"));
      click("Continuous");await shot("w-stream-picker");
      var options=Walk(content).OfType<Button>().Where(b=>b.IsVisible).Select(b=>AutomationProperties.GetName(b)).ToArray();
      if(sheet!=null||route!="models"||!options.Contains(use)||!options.Contains(get)||
          options.Count(n=>n.StartsWith("Use · ")||n.StartsWith("Download · "))!=3||
          !options.Contains("Download · "+ModelName(data.Find("speech-realtime"))))
          throw new Exception("Continuous must only offer streaming models");
      click("Cancel");
      if(pref.continuous!=0 || data.speech.selected!="speech4")throw new Exception("Closing changed the active mode");
      click("Continuous");click(get);
      if(!command.Select(S).SequenceEqual(new[]{"streamModel","speech-multi","en"}) || route!="models")
          throw new Exception("Streaming download action lost");
      Receive(new Message{labDownload="speech-multi",queued="",bytes=9200000});
      await shot("w-stream-download");
      NoLiveWriters();
      Receive(new Message{labInstallError="Download cancelled.",modelKey="speech-multi"});
      if(pref.continuous!=0 || data.speech.selected!="speech4" || quickRequest!="")
          throw new Exception("Cancelled download changed active mode");
      Go("home",false);click("Continuous");click(use);
      if(!command.Select(S).SequenceEqual(new[]{"streamModel","speech-en","en"}))
          throw new Exception("Installed stream action lost");
      var stream=read("installed");
      stream.Find("speech-en").installed=1;stream.speech.selected="speech-en";stream.settings.continuous=1;
      // Simulate a saved Standard cleaner, including a stale preference
      // from an earlier desktop. Every live surface must stay speech-only.
      stream.settings.writing=3;
      stream.lab.saved[3].model="sotto";stream.Find("sotto").installed=1;
      Receive(new Message{state=stream});Receive(new Message{labInstalled="speech-en",selected=1});
      void NoLiveWriters()
      {
          UpdateLayout();
          string[] unwanted={"Pairs","After recording","Cleanup models","Compare writers","Choose writer","Add a writing model"};
          if(Walk(root).OfType<Button>().Any(b=>b.IsVisible && unwanted.Contains(AutomationProperties.GetName(b))))
              throw new Exception("Writer or pair control visible in Continuous on "+route);
      }
      NoLiveWriters();
      click("Models");NoLiveWriters();
      if(sheet!=null||route!="models"||!StreamSelection)throw new Exception("Continuous picker reopened as Standard");
      await shot("w-stream-models");NoLiveWriters();
      click("Use Standard");
      if(!command.Select(S).SequenceEqual(new[]{"setting","continuous","0"}))
          throw new Exception("Cannot leave Continuous from Models");
      SettingsTab("Text");await shot("w-stream-output");NoLiveWriters();
      Go("home",false);
      click("Standard");
      if(!command.Select(S).SequenceEqual(new[]{"setting","continuous","0"}))
          throw new Exception("Standard is unreachable");
      stream.settings.continuous=0;Receive(new Message{state=stream});UpdateLayout();
      click("Models");UpdateLayout();
      if(!Walk(content).OfType<Button>().Any(b=>b.IsVisible&&AutomationProperties.GetName(b)=="Polish"))
          throw new Exception("Standard writing control did not return");
      Go("home",false);
      click("Continuous");
      if(!command.Select(S).SequenceEqual(new[]{"setting","continuous","1"}) || sheet!=null)
          throw new Exception("Active streaming model should not require a second selection");
      stream.settings.continuous=1;Receive(new Message{state=stream});
      Receive(new Message{live="recording",ms=2230,level=43});
      Receive(new Message{live="recording",ms=4520,level=23,streamLag=3});
      if(!Walk(root).OfType<TextBlock>().Any(t=>t.Text=="Streaming · 3 s behind"))throw new Exception("No backlog status");
      Receive(new Message{live="recording",ms=5200,level=43});
      Receive(new Message{partial="The launch is in",tentative=" Sept"});
      Receive(new Message{partial="The launch is in",tentative=" September"});
      await shot("w-stream-text");
      var view=Walk(root).OfType<TextBlock>().Single(t=>AutomationProperties.GetName(t)=="Live transcript");
      if(!view.IsVisible || LiveTranscript(view)!="The launch is in September" || part!="The launch is in")
          throw new Exception("Incorrect preview ["+LiveTranscript(view)+"] or committed text ["+part+"]");
      Receive(new Message{partial="The launch is in September.",tentative=""});
      if(LiveTranscript(view)!="The launch is in September.")throw new Exception("Bad final transcript");
      Receive(new Message{live="idle"});UpdateLayout();
      if(view.IsVisible || part!="" || tentative!="")throw new Exception("Stale stream displayed");
      SettingsTab("Advanced");
      foreach(var pair in new[]{("10 minutes",10),("30 minutes",30),("1 hour",60),("2 hours",120),("Never",0),("5 minutes",5)}) {
          click("Release models after");
          if(pair.Item2==0)await shot("w-memory-choices");
          click(pair.Item1);
          if(!command.Select(S).SequenceEqual(new[]{"setting","idle",S(pair.Item2)}))
             throw new Exception("Incorrect idle duration for "+pair.Item1);
          stream.settings.idle=pair.Item2;Receive(new Message{state=stream});
      }
      TestSend=previous;
      Console.WriteLine("Streaming selection, cancellation, provisional display and all six retention choices passed.");
   }
   private async Task CheckModelFacts() {
      var previous=TestSend;
      var oldWidth=Width;var oldHeight=Height;
      Width=1090;Height=782;await Task.Delay(180);
      machine=Example();started=true;speechLanguage="en";speechSearch="";
      var state=read("installed");
      Receive(new Message{state=state});Go("home",false);
      var voice=data.Find("speech4");
      int changed=0;
      TestSend=fields=>{if(S(fields[0])!="refresh")changed++;};
      Go("models",false);
      var list=content.Child;
      var searchBox=Walk(list).OfType<TextBox>().Single();
      searchBox.Text="cohere";
      UpdateLayout();
      var item=Walk(list).OfType<Button>().First(b=>AutomationProperties.GetName(b).EndsWith(ModelName(voice))&&
          !AutomationProperties.GetName(b).StartsWith("About "));
      if(item.ToolTip!=null||!AutomationProperties.GetHelpText(item).Contains("F1"))
          throw new Exception("Long hover copy on a model choice");
      item.Focus();
      var infoKey=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(item),0,Key.F1)
          {RoutedEvent=Keyboard.PreviewKeyDownEvent};
      item.RaiseEvent(infoKey);
      if(!infoKey.Handled||sheet!="details")throw new Exception("F1 did not open details");
      click("Back");
      click("About "+voice.name);await shot("w-model-overview");
      if(sheet!="details")throw new Exception("Missing model details");
      click("Supported languages");click("Compare");await shot("w-model-compare");
      click("Change comparison model");click("Compare with "+ModelName(data.Find("speech8")));
      await shot("w-model-precision");
      click("Technical");await shot("w-model-file");
      click("Back");
      if(sheet!=null||content.Child!=list||searchBox.Text!="cohere"||changed!=0)
          throw new Exception("Reading details changed the model or reset the list");
      Go("home",false);
      click("Continuous");
      click("About "+data.Find("speech-en").name);click("Compare");click("Change comparison model");
      UpdateLayout();
      var comparisons=Walk(shade).OfType<Button>().Where(b=>b.IsVisible)
              .Select(b=>AutomationProperties.GetName(b)).Where(s=>s.StartsWith("Compare with ")).ToArray();
      if(comparisons.Length!=2||comparisons.Any(label=>!data.speech.models.Any(v=>
           Catalog.Streams(v.key)&&label=="Compare with "+ModelName(v))))
           throw new Exception("Continuous comparison offered a non-streaming model");
      click("Close");
      if(sheet!=null||route!="models"||!StreamSelection)throw new Exception("Lost the streaming list");
      Go("models",false);choosingStream=false;Render();
      click("This PC");await shot("w-model-device");Dismiss();
      machine=Example(1);Width=640;Height=555;await Task.Delay(200);
      Details(data.Find("speech8"));await shot("w-model-low-memory");
      if(!Walk(shade).OfType<TextBlock>().Any(b=>b.Text=="Over budget"))
          throw new Exception("Low available VRAM did not show an over-budget status");
      click("Compare");await shot("w-model-compare-compact");Dismiss();
      var hybrid=new ModelFit(new MemoryPlan(machine,false,null,0),data.Find("sotto"),voice);
      if(!hybrid.Separate||!hybrid.Cpu||hybrid.Unit!="RAM"||hybrid.Available!=machine.FreeRam)
          throw new Exception("Cleanup on the CPU must use available RAM for its estimate");
      machine=Example();machine.Vulkan=false;
      Details(data.Find("sotto"));await shot("w-cleanup-overview-compact");
      click("Compare");await shot("w-cleanup-compare-compact");click("Technical");Dismiss();
      Width=1090;Height=782;await Task.Delay(200);
      machine=Example();Details(data.Find("fast"));await shot("w-cleaner-preview");
      click("Compare");await shot("w-cleaner-compare");Dismiss();
      Details(data.Find("bonsai4"));click("Technical");Dismiss();
      if(changed!=0||pref.continuous!=0||data.speech.selected!="speech4")
          throw new Exception("Viewing model details modified a preference");
      Width=oldWidth;Height=oldHeight;await Task.Delay(180);
      TestSend=previous;
      Console.WriteLine("Read-only details, keyboard, comparison, compact layout, CPU cleanup, low memory and streaming limits passed.");
   }
   private async Task CheckRecordings() {
       var oldWidth=Width;var oldHeight=Height;
       Width=1090;Height=782;await Task.Delay(160);
       machine=Example();started=true;
       var previous=TestSend;
       string request=null,signal=null;
       var commands=new List<string>();
       TestSend=fields=>commands.Add(String.Join("/",fields.Select(S)));
       TestCapture=value=>request=value;TestSignal=value=>signal=value;
       var state=read("installed");
       state.speech.selected="speech-en";state.Find("speech-en").installed=1;
       state.settings.continuous=1;state.settings.writing=0;
       state.Find("bonsai4").installed=1;
       Receive(new Message{state=state});Go("home",false);
       void Done(string answer) { RecordingComplete(answer);recordingWorker?.Dispose();RecordingDone(); }
       bool Has(string name) {
           UpdateLayout();
           return Walk(root).OfType<Button>().Any(b=>b.IsVisible&&b.IsEnabled&&AutomationProperties.GetName(b)==name);
       }
       string devices="Output\tloop\t1\tSpeakers (Realtek Audio)\nOutput\tother\t0\tConference headset\n"+
           "Mic\tlocal\t1\tUSB microphone\nMic\tinternal\t0\tMicrophone Array (Built-in Audio)\n";
       LoadEndpoints(devices);
       click("Long dictation");
       if(meetingMode||route!="recordings"||!Has("Start dictation")||request!=null)
           throw new Exception("Long dictation shortcut should open setup and wait");
       Go("home",false);click("Meeting");
       if(!meetingMode||route!="recordings"||request!=null)
           throw new Exception("Meeting shortcut should open setup and wait");
       await shot("w-meeting-setup");
       if(Has("Start meeting")||meetingMic||!Has("Download model"))throw new Exception("Meeting started without a speech model");
       click("Download model");
       if(commands.Last()!="installModel/speech-multi/en")throw new Exception("Recording install changed active settings");
       Receive(new Message{labDownload="speech-multi",queued="",bytes=159000000});
       await shot("w-recording-download");
       Receive(new Message{labInstalled="speech-multi",selected=0});
       Receive(new Message{labDownload="",queued="",bytes=0});
       if(pref.continuous!=1||data.speech.selected!="speech-en")throw new Exception("Changed Continuous on meeting install");
       click("Start meeting");Receive(new Message{sessionPermit="Finish the current task first."});
       if(recordStage!=RecordStage.Setup||request!=null)throw new Exception("Denied recording opened a device");
       click("Choose computer audio");click("Conference headset");click("Include microphone");
       click("Choose recording microphone");click("USB microphone");
       click("Recording details");await shot("w-recording-info");Dismiss();
       click("Details");await shot("w-meeting-model");
       Dismiss();
       await shot("w-meeting-ready");
       click("Start meeting");
       if(commands.Last()!="beginSession/record"||request!=null)throw new Exception("No recording handshake");
       Receive(new Message{sessionPermit="ok"});
       if(request!="Capture\tmeeting\tspeech-multi\ten\t0\t0\tother\tlocal\t\t0\t")throw new Exception("Wrong meeting sources "+request);
       RecordingProgress("Live\t75322\t6120\t2820\tR");Go("home",false);
       if(route!="home"||recordStage!=RecordStage.Listening||navSession.Text!="1:15")throw new Exception("Lost active recording");
       foreach(var page in new[]{"history","writing","book","settings"})Go(page,false);
       Go("home",false);click("Open recording");
       if(sheet!=null)Dismiss();
       toast.Visibility=Visibility.Collapsed;
       await shot("w-meeting-live");
       if(MayCloseRecordings()||sheet!="recordClose")throw new Exception("Closing while live needs confirmation");
       Dismiss();
       Receive(new Message{sessionControl="lock"});
       if(signal!="pause")throw new Exception("Lock did not pause the recording");
       RecordingProgress("Live\t76100\t0\t0\tP");await shot("w-recording-paused");
       Receive(new Message{sessionControl="unlock"});
       if(signal!="resume")throw new Exception("Unlock did not resume the recording");
       RecordingProgress("Live\t76200\t0\t0\tR");
       Receive(new Message{sessionControl="lock"});Receive(new Message{sessionControl="unlock"});
       signal=null;RecordingProgress("Live\t76300\t0\t0\tP");
       if(signal!="resume")throw new Exception("A quick unlock left the recording paused");
       RecordingProgress("Live\t76400\t0\t0\tR");click("Pause");RecordingProgress("Live\t76400\t0\t0\tP");signal=null;
       Receive(new Message{sessionControl="lock"});Receive(new Message{sessionControl="unlock"});
       if(signal!=null)throw new Exception("Unlock resumed a deliberate pause");
       recordingEditor.Text="Ask about the budget.";click("Bookmark");
       if(recordingMarks.Single().at!=76400||recordingEditor.Text!="Ask about the budget.")throw new Exception("Live notes lost");
       Receive(new Message{sessionControl="resume"});
       if(signal!="resume")throw new Exception("Tray resume failed");
       RecordingProgress("Live\t80500\t32\t12\tR");click("Finish");
       if(signal!="finish")throw new Exception("Finish signal lost");
       RecordingProgress("Processing\n");RecordingProgress("Step\t0\t897200\t1572000");
       RecordingProgress("Part\t0\t897200\n2500\t2\tI’ll send the revised quote on Friday.\n"+
           "480\t1\tDid the client approve the budget?\n3210\t-1\tI can review it this afternoon.\n");
       RecordingProgress("Step\t897200\t1572000\t1572000");await shot("w-recording-processing");
       RecordingProgress("Retry\nFree some memory and try again.");click("Retry");
       if(signal!="retry")throw new Exception("Failed section not retried");
       RecordingProgress("Part\t897200\t1572000\n50\t1\tLet's send it to the client.\n");
       Done("Complete\n");await shot("w-meeting-transcript");
       if(recordingParts.Count!=2||!recordingDirty||!CurrentPart.Text.StartsWith("Speaker 1: Did")||
          !CurrentPart.Text.Contains("Microphone: I")||commands.Last()!="endSession")
           throw new Exception("Speaker timeline or recording lease incorrect");
       if(commands.Count(s=>s=="sessionDraft/1")!=1)throw new Exception("Missing unsaved draft guard");
       Receive(new Message{sessionControl="quit"});
       await shot("w-save-prompt");
       if(sheet!="recordClose"||!Has("Save and quit"))throw new Exception("Tray quit bypassed unsaved draft "+sheet);
       click("Cancel");
       if(!HasRecordingDraft||commands.Contains("quit"))throw new Exception("Cancel lost a recording");
       if(MayCloseRecordings()||!Has("Save and close"))throw new Exception("Missing draft save before window close");
       click("Cancel");
       CurrentPart.Rename(new Dictionary<string,string>{{"Speaker 1","Robin"},{"Speaker 2","Lee"},{"Microphone","Alex"}});
       if(!CurrentPart.Text.StartsWith("Robin: Did")||!recordingParts[1].Text.StartsWith("Speaker 1:"))
           throw new Exception("Speaker names must be independent per section");
       click("Recap");await shot("w-meeting-recap-empty");click("Draft recap");
       Receive(new Message{sessionPermit="ok"});
       if(!request.StartsWith("Draft\t0\nRobin:")||!request.Contains("\0Speaker 1: Let's send it"))throw new Exception("Wrong recap source");
       RecordingProgress("Draft\t2\t2");
       Done("Notes\nTasks\n- Lee: I’ll send the revised quote on Friday.\n\nOpen questions\n- Robin: Did the client approve the budget?\0Tasks\n- Speaker 1: Let's send it to the client.");
       await shot("w-meeting-recap");
       if(recordTab!=1||RecapText()!="Tasks\r\n- Lee: I’ll send the revised quote on Friday.\r\n- Speaker 1: Let's send it to the client.\r\n\r\n"+
          "Open questions\r\n- Robin: Did the client approve the budget?"||!RecordingExport().Contains("Let's send it"))
           throw new Exception("Recap does not cover both sections "+RecapText());
       click("Draft again");click("Replace");
       Receive(new Message{sessionPermit="ok"});
       Done("Error\nCould not draft notes.");
       if(RecapRows().Count!=3||!sessionNotice.StartsWith("Could not"))throw new Exception("A failed recap replaced the previous one");
       click("Show in transcript: Let's send it to the client.");
       if(recordTab!=0||sectionIndex!=1)throw new Exception("Recap quote does not open its section");
       await shot("w-meeting-jump");
       click("My notes");
       if(recordingEditor.Text!="Ask about the budget.")throw new Exception("Own notes missing after the call");
       await shot("w-meeting-own-notes");
       click("Go to 0:01:16");
       if(recordTab!=0||sectionIndex!=0)throw new Exception("Bookmark opened the wrong section");
       if(!CurrentPart.Times.SequenceEqual(new[]{480,2500,3210}))throw new Exception("Turn times lost");
       click("Edit");recordingEditor.Text+="\r\n\r\nAlex: New idea.";
       if(!CurrentPart.Times.SequenceEqual(new[]{480,2500,3210,-1}))throw new Exception("Edit shifted the times");
       if(!CurrentPart.Outdated)throw new Exception("Changed transcript lost draft warning");
       click("Choose section");click("Section 2");
       if(sectionIndex!=1||!recordingEditor.Text.StartsWith("Speaker 1"))throw new Exception("Section navigation lost");
       Go("settings",false);Go("home",false);click("Review draft");
       if(!HasRecordingDraft||!RecordingExport().Contains("New idea."))throw new Exception("Draft lost on navigation");
       click("New recording");click("Discard");click("Long dictation");
       await shot("w-long-dictation");
       // The recorder can open before the adapter probe completes. A click
       // during that window should still get the budget and comparisons.
       machine=null;scanning=true;Render();
       if(!recordingCost.Text.Contains("Checking memory"))throw new Exception("Missing pending estimate");
       click("Details");
       if(sheet!="scanRecordingDetails")throw new Exception("Early details opened without hardware");
       machine=Example();machine.Vulkan=false;scanning=false;RecordingHardwareReady();
       if(sheet!="details"||!Has("Compare")||!recordingCost.Text.Contains("GiB RAM"))
           throw new Exception("Hardware result did not complete the pending details");
       Dismiss();
       machine=null;scanning=true;Render();click("Change");
       if(sheet!="scanRecordingModels")throw new Exception("Early change opened without hardware");
       machine=Example();scanning=false;RecordingHardwareReady();
       if(sheet!="recModels"||!recordingCost.Text.Contains("GiB VRAM"))
           throw new Exception("Hardware result did not complete the pending model picker");
       await shot("w-recording-models");
       click("About "+data.Find("speech4").name);click("Compare");click("Back");
       click("Choose "+ModelName(data.Find("speech4")));click("Recording language");click("German");
       Width=640;Height=555;await Task.Delay(220);await shot("w-long-compact");
       click("Start dictation");Receive(new Message{sessionPermit="ok"});
       if(request!="Capture\tdictation\tspeech4\tde\t1\t0\t\tlocal\t\t0\t")throw new Exception("Microphone isolation lost "+request);
       RecordingProgress("Live\t3601000\t0\t3795\tR");await shot("w-long-live");
       click("Pause");RecordingProgress("Live\t3603000\t0\t0\tP");click("Finish");
       RecordingProgress("Processing\nA device disconnected.");
       RecordingProgress("Step\t0\t179000\t3603000");RecordingProgress("Part\t0\t179000\nErster Abschnitt.");
       RecordingProgress("Step\t179000\t359000\t3603000");RecordingProgress("Part\t179000\t359000\nZweiter Abschnitt.");
       RecordingProgress("Retry\nFree some memory and try again.");click("Keep completed text");click("Keep text");
       await shot("w-long-recovered");
       if(!HasRecordingDraft||recordingParts.Count!=1||Has("Recap")||Has("Name speakers")||RecordingExport()!="Erster Abschnitt.\r\n\r\nZweiter Abschnitt."||
          data.speech.selected!="speech-en"||pref.continuous!=1||commands.Last()!="endSession")
          throw new Exception("Long dictation recovery changed settings or lost text");
       Receive(new Message{sessionControl="quit"});
       click("Discard");
       if(HasRecordingDraft||commands.Last()!="quit"||commands[commands.Count-2]!="sessionDraft/0")
           throw new Exception("Discard did not clear the draft before quitting");
       click("Meeting");
       await shot("w-meeting-compact");
       if(scroll.ScrollableHeight>0)throw new Exception("Recording setup overflows the smallest window");
       LoadEndpoints("Output\tloop\t1\tSpeakers\nMic\tinternal\t1\tOther mic\n");
       if(ReadyToRecord)throw new Exception("Device switched silently");
       TestCapture=null;TestSignal=null;TestSend=previous;
       Width=oldWidth;Height=oldHeight;Go("home",false);
       Console.WriteLine("Recording sources, delayed memory estimates, reservation, lock, pause, retry, draft, speaker names, notes, recovery, protected quit and microphone-only mode passed.");
   }
   public async Task RunTests(string[] args) {
      Directory.CreateDirectory("screens");
      Console.WriteLine("Windows animation setting "+SystemParameters.ClientAreaAnimation);
      if(args.Contains("--reduced-motion")&&SystemParameters.ClientAreaAnimation)
          throw new Exception("Disable Windows animations before running this check");
      if(args.Contains("--features")){await CheckDesktopFeatures();return;}
      if(args.Contains("--themes")){await CheckThemes();return;}
      if(args.Contains("--streaming")){await CheckStreaming();return;}
      if(args.Contains("--models")||args.Contains("--pairs")){await CheckModelBrowser();return;}
      if(args.Contains("--info")){await CheckModelFacts();return;}
      if(args.Contains("--sessions")){await CheckRecordings();return;}
      if(args.Contains("--google-meet")){await CheckGoogleMeet();return;}
      if(args.Contains("--library")){await CheckLibrary();return;}
      if(args.Contains("--selection")){await CheckSelection();return;}
      CheckPalette();
      CheckHardwarePlans();
      CheckGuidePlan();
      CheckSetupFolder();
      machine=Example();
      Receive(new Message{state=read("fresh")});
      if(!first||speechKey!="speech-nano"||writerKey!="bonsai4")throw new Exception("Fresh selection failed");
      CheckSetupHandoff();
      await shot("w-welcome");
      bool Shown(string text)=>Walk(root).OfType<TextBlock>().Any(t=>t.IsVisible&&t.Text==text);
      if(speechKey!="speech-nano"||writerKey!="bonsai4"||scroll.ScrollableHeight>0||
         !Shown(ModelName(data.Find("speech-nano")))||!Shown(ModelName(data.Find("bonsai4"))))
          throw new Exception("First launch should name both suggested models without scrolling");
      var storeSend=TestSend;object[] request=null;TestSend=row=>request=row;
      void Requested(params string[] expected)
      {
          if(!preparing||!request.Select(S).SequenceEqual(expected))throw new Exception("Wrong setup request "+String.Join("/",request.Select(S)));
      }
      click("Get started");Requested("setupModels","speech-nano","bonsai4","en");
      Receive(new Message{setupResult="Download cancelled."});
      if(preparing||speechKey!="speech-nano"||writerKey!="bonsai4")throw new Exception("Cancelling lost the suggested setup");
      click("Original");click("Get started");Requested("setupModels","speech-nano","bonsai4","en","original");
      Receive(new Message{setupResult="Download cancelled."});
      click("Polish");
      TestFolder=()=>@"C:\Old copy";click("Bring in your data");TestFolder=null;
      if(!request.Select(S).SequenceEqual(new[]{"bringData",@"C:\Old copy"}))throw new Exception("Earlier data request lost");
      click("Change speech model");await shot("w-speech-models");
      if(VoiceList(VoiceSuggestion()).Count()!=data.speech.models.Count(m=>SpeechModels.Matches(m,ShownLanguage)))throw new Exception("Speech list incomplete");
      int Choices()=>Walk(shade).OfType<Button>().Count(b=>b.IsVisible&&AutomationProperties.GetName(b).StartsWith("About "));
      var voiceQuery=Walk(shade).OfType<TextBox>().Single();
      voiceQuery.Text="qwen";UpdateLayout();
      if(Choices()!=2)throw new Exception("Speech search failed");
      voiceQuery.Text="streaming";UpdateLayout();
      if(Choices()!=3)throw new Exception("Missing streaming model filter");
      click("Clear model search");
      click("Sort speech models");click("Least memory");
      if(VoiceList(VoiceSuggestion()).Select(m=>Plan.Usage(m)).SequenceEqual(
          VoiceList(VoiceSuggestion()).Select(m=>Plan.Usage(m)).OrderBy(n=>n))==false)
           throw new Exception("Memory sorting used file size instead of estimated usage");
      click("Sort speech models");click("Largest first");
      if(VoiceList(VoiceSuggestion()).First().key!="speech-vox")throw new Exception("Large model missing");
      await shot("w-speech-large");
      click("Sort speech models");click("Smallest first");
      if(VoiceList(VoiceSuggestion()).First().key!="speech-tiny")throw new Exception("Tiny model missing");
      click("Sort speech models");click("Recommended");
      if(VoiceList(VoiceSuggestion()).First().key!="speech-nano")throw new Exception("The default model should lead the list");
      UpdateLayout();
      if(Walk(shade).OfType<Button>().Count(b=>b.IsVisible&&AutomationProperties.GetName(b).StartsWith("Cohere Transcribe 2 · Q"))!=3)
          throw new Exception("Full precisions must be directly selectable");
      click(ModelName(data.Find("speech6")));
      if(speechKey!="speech6"||started||sheet!=null)throw new Exception("Precision choice lost");
      click("Spoken language");
      Walk(shade).OfType<TextBox>().Single().Text="Croat";
      click("Croatian");
      if(speechKey!="speech-large"||writerKey!=ModelChoices.None||VoiceList(VoiceSuggestion()).Any(m=>!SpeechModels.Matches(m,"hr")))
          throw new Exception("Language selection failed "+speechKey+" "+writerKey);
      await shot("w-speech-hr");
      click("Get started");Requested("setupModels","speech-large","none","hr");
      Receive(new Message{setupResult="Download cancelled."});
      click("Change writing model");
      if(TaskModels().Any())throw new Exception("English cleanup offered in Croatian");
      Dismiss();
      click("Spoken language");click("German");
      if(TaskModels().Single().key!="spokenly")throw new Exception("Multilingual cleaner missing");
      speechPicked=writerPicked=false;click("Spoken language");click("English");
      if(speechKey!="speech-nano"||writerKey!="bonsai4")throw new Exception("English did not restore the defaults");
      click("Change speech model");click(ModelName(data.Find("speech-en")));
      click("Change writing model");await shot("w-writing-models");click("No writing model");
      if(writerKey!=ModelChoices.None||!TaskModels().Select(m=>m.key).OrderBy(k=>k).SequenceEqual(data.lab.models.Where(CanGuideWriter).Select(m=>m.key).OrderBy(k=>k)))
          throw new Exception("Expected three writing models plus none");
      await shot("w-speech-only");
      click("Change writing model");click(ModelName(data.Find("sotto")));
      if(writerKey!="sotto")throw new Exception("Small cleanup choice failed");
      click("Change writing model");click(ModelName(data.Find("fast")));await shot("w-writing-selected");
      click("Get started");Requested("setupModels","speech-en","fast","en");
      Receive(new Message{labDownload="speech-en",queued="fast",bytes=382000000});
      await shot("w-guide-progress");
      click("Cancel download");
      if(S(request[0])!="cancelModel")throw new Exception("Cancel command lost");
      Receive(new Message{setupResult="Download cancelled."});
      if(preparing||started||writerKey!="fast"||speechKey!="speech-en")throw new Exception("Cancellation lost the selection");
      TestSend=storeSend;UpdateLayout();
      click("This PC");click("GPU details");click("CPU details");await shot("w-device-budget");click("Close");
      click("Set up later");await shot("w-skip");
      click("Choose a speech model");
      if(route!="models"||started)throw new Exception("Missing setup route after skipping");
      click("Set up later");Go("models");
      await shot("w-choose");
      void Trial(int mode)
      {
          OpenLab(null,mode);
          click("Try another writing model");
          if(sheet!=null||route!="models"||trialMode!=mode)throw new Exception("Draft left the shared catalog");
      }
      string FirstWriter()
      {
          UpdateLayout();
          var firstName=Walk(content).OfType<Button>().Where(b=>b.IsVisible).Select(AutomationProperties.GetName)
              .First(n=>n.StartsWith("About ")).Substring(6);
          return ModelName(data.lab.models.First(m=>m.name==firstName));
      }
      Trial(3);
      foreach(var m in data.lab.models.Where(m=>m.IsCleanup))
          if(Checks.First(m.key)<=Checks.Load(m.key)||Checks.Warm(m.key)<=0||Checks.CleanupKept(m.key)<1)
              throw new Exception("Missing cleanup model evidence for "+m.key);
      search.Text="punctuation";
      if(FirstWriter()!=ModelName(data.Find("whispy")))throw new Exception("Task search does not find Whispy");
      search.Text="German";await shot("w-cleanup-language");
      if(FirstWriter()!=ModelName(data.Find("spokenly"))||writerKey!="fast")
          throw new Exception("Language search changed the active selection");
      search.Clear();click("File size");
      if(FirstWriter()!=ModelName(data.Find("sotto")))throw new Exception("Incorrect cleaner size sort");
      click("First edit");
      if(FirstWriter()!=ModelName(data.Find("fast")))throw new Exception("Incorrect first-result sort");
      click("About "+data.Find("fast").name);await shot("w-cleanup-info");click("Back");
      Trial(1);await shot("w-all-writers");
      search.Text="qwen";await shot("w-search-writers");
      var matches=Walk(content).OfType<Button>().Count(b=>b.IsVisible&&AutomationProperties.GetName(b).StartsWith("About Qwen"));
      if(matches!=2||Walk(content).OfType<Button>().Any(b=>b.IsVisible&&AutomationProperties.GetName(b).StartsWith("About Bolt ")))
          throw new Exception("Writer search returned the wrong models");
      search.Text="invalid..";UpdateLayout();
      if(!Walk(content).OfType<TextBlock>().Any(t=>t.IsVisible&&t.Text.Contains("No matching writing")))
          throw new Exception("Empty writer search needs feedback");
      search.Clear();
      if(data.lab.models.Where(m=>!m.IsCleanup).Any(m=>Checks.PolishKept(m.key)<0||Checks.SummaryKept(m.key)<0))
          throw new Exception("Missing local writing checks");
      click("Summary");await shot("w-ranked");
      var general=data.lab.models.Where(m=>m.Offered&&!m.IsCleanup);
      if(FirstWriter()!=ModelName(general.OrderByDescending(m=>Checks.SummaryKept(m.key)).ThenBy(m=>m.bytes).First()))
          throw new Exception("Incorrect Summary sort");
      click("File size");
      if(FirstWriter()!=ModelName(general.OrderBy(m=>m.bytes).First()))throw new Exception("Incorrect file-size sort");
      search.Text="qwen";click("Polish");
      if(FirstWriter()!=ModelName(general.Where(m=>m.key.StartsWith("qwen")).OrderByDescending(m=>Checks.PolishKept(m.key))
          .ThenBy(m=>m.bytes).First())||catalogQuery!="qwen"||writerKey!="fast")
          throw new Exception("Sorting changed the current search or selection");
      search.Clear();click("Installed");
      await Task.Delay(110);
      var sortingButton=Walk(content).OfType<Button>().First(b=>AutomationProperties.GetName(b)=="Installed");
      sortingButton.Focus();
      sortingButton.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(this),0,Key.Right){
          RoutedEvent=Keyboard.PreviewKeyDownEvent});
      await Task.Delay(170);
      if(trialOrder!=1||!(Keyboard.FocusedElement is Button focusedOrder)||AutomationProperties.GetName(focusedOrder)!="File size")
          throw new Exception("Arrow-key sorting lost the selected control");
      Go("models");
      var disk=read("fresh");
      disk.speech.free=2*MemoryPlan.GiB;
      Receive(new Message{state=disk});
      await shot("w-disk");
      Receive(new Message{state=read("fresh")});
      machine=Example(4);Render();
      if(writerKey!="fast"||!Plan.CanStayLoaded(data.Find(writerKey),data.Find(speechKey)))throw new Exception("Driver budget change not reflected");
      await shot("w-low");
      var split=read("installed");
      split.speech.selected="speech8";split.Find("speech8").installed=1;
      split.Find("spokenly").installed=1;split.lab.saved[3].model="spokenly";split.settings.writing=3;
      machine.Budget=split.Find("speech8").bytes+Catalog.CompactGpuExtra+split.Find("fast").bytes;
      Receive(new Message{state=split});
      click("This PC");click("Memory estimate details");await shot("w-split");
      if(!Walk(root).OfType<TextBlock>().Any(t=>t.IsVisible&&t.Text=="Cleanup · RAM"))
          throw new Exception("Missing CPU cleanup estimate");
      Dismiss();Trial(3);await shot("w-cleanup-split");
      var mixedTiming=Walk(content).OfType<TextBlock>().Where(t=>t.IsVisible).Select(t=>t.Text).ToArray();
      if(!mixedTiming.Any(t=>t.StartsWith("CPU  ·  "+CleanerTiming("spokenly",true)))||
         !mixedTiming.Any(t=>t.StartsWith("GPU  ·  "+CleanerTiming("fast",false))))
          throw new Exception("Mixed placement uses the wrong timing reference");
      Go("models");writerPicked=false;Pick(data.Find("speech-en"));machine=Example(4);Render();
      var copied=read("fresh");
      copied.Find("bolt").installed=1;
      Receive(new Message{state=copied});
      if(writerKey!="bonsai4")throw new Exception("Oversized local writer displaced a usable suggestion");
      copied.Find("bonsai2").installed=1;
      Receive(new Message{state=copied});
      if(writerKey!="bonsai2" || Selected(copied.Find("bonsai2")) || pref.writing!=0)
          throw new Exception("A compatible local writer should be offered without enabling it");
      await shot("w-local-writer");
      if(!Walk(root).OfType<Button>().Any(b=>b.IsVisible&&AutomationProperties.GetName(b)=="Use · "+ModelName(copied.Find("bonsai2"))))
          throw new Exception("Missing action for a manually copied writer");
      copied.Find("boltq3").installed=1;
      Receive(new Message{state=copied});
      if(writerKey!="bonsai2")throw new Exception("A writer that needs swapping displaced one that fits");
      copied.speech.selected="speech-en";copied.Find("speech-en").installed=1;
      copied.lab.saved[1].model="boltq3";copied.settings.writing=1;
      Receive(new Message{state=copied});await shot("w-too-large");
      bool Warned()=>Walk(root).OfType<TextBlock>().Any(t=>t.IsVisible&&
          (t.Text.Contains("needs more memory alongside")||t.Text.StartsWith("Low free memory")));
      if(!Warned())throw new Exception("Models hides that the chosen output cannot run");
      Go("home");await shot("w-dictate-clash");
      if(!Warned())throw new Exception("Dictate hides that the chosen output cannot run");
      data.lab.saved[1].model="bonsai2";Render();UpdateLayout();
      if(Warned())throw new Exception("Dictate warns about a writer that fits");
      Go("models");click("About "+copied.Find("boltq3").name);await shot("w-too-large-list");
      if(!Warned())throw new Exception("Writer info hides a memory conflict");
      Dismiss();writerPicked=false;
      Receive(new Message{state=read("fresh")});
      machine=Example();
      Pick(data.Find("speech6"));Pick(data.Find("bonsai4"));
      Receive(new Message{state=read("fresh")});
      if(speechKey!="speech6" || writerKey!="bonsai4")throw new Exception("Refresh replaced manual setup choice");
      await shot("w-manual");
      speechPicked=writerPicked=false;
      machine=new Machine{Cpu="Intel Core i5-8250U",Threads=8,Ram=8*MemoryPlan.GiB,FreeRam=6*MemoryPlan.GiB,Probed=true};
      Render();await shot("w-cpu");
      machine=Example(4);
      machine.Dedicated=false;machine.Gpu="Intel Iris Xe Graphics";
      machine.Cpu="Intel Core i5-1135G7";machine.Threads=8;
      machine.Ram=16*MemoryPlan.GiB;machine.FreeRam=10*MemoryPlan.GiB;
      Render();await shot("w-shared");
      machine=Example();machine.Budget=MemoryPlan.GiB;Render();await shot("w-pressure");
      machine=Example(4);Render();
      Receive(new Message{labDownload="speech8",queued="bonsai4",bytes=862418144});
      await shot("w-queue");
      Receive(new Message{labDownload="",queued=""});
      Receive(new Message{state=read("installed")});
      if(first||speechKey!="speech4")throw new Exception("Manual file refresh failed");
      await shot("w-ready");
      if(Walk(root).OfType<Button>().Any(b=>b.IsVisible&&AutomationProperties.GetName(b)=="Set up later"))
          throw new Exception("Setup still offers to skip a completed speech install");
      click("Dictate");
      if(route!="home"||!started)throw new Exception("Completed setup did not open Dictate");
      speechPicked=writerPicked=false;
      machine=Example();
      started=true;
      Go("home");
      await shot("w-home");
      var ribbon=Walk(root).OfType<AudioRibbon>().Single();
      if(ribbon.Running||Walk(root).OfType<TextBlock>().Any(t=>t.Text=="Words dictated"))
          throw new Exception("First launch should be still with no empty statistics");
      var languageSend=TestSend;
      object[] langRequest=null;
      TestSend=row=>langRequest=row;
      click("Language");click("German");
      if(!langRequest.Select(S).SequenceEqual(new[]{"setting","language","de"}))
          throw new Exception("Language selection did not reach the recorder");
      TestSend=languageSend;
      click("Language");click("English");
      Receive(new Message{live="recording",ms=211000,level=11011});
      await Task.Delay(650);
      if(ribbon.Running!=SystemParameters.ClientAreaAnimation)throw new Exception("Recording motion preference ignored");
      ribbon.Visibility=Visibility.Hidden;
      if(ribbon.Running)throw new Exception("Hidden waveform is still ticking");
      ribbon.Visibility=Visibility.Visible;
      if(ribbon.Running!=SystemParameters.ClientAreaAnimation)throw new Exception("Visible waveform did not resume");
      WindowState=WindowState.Minimized;await Task.Delay(160);
      if(ribbon.Running)throw new Exception("Minimized waveform is still ticking");
      WindowState=WindowState.Normal;await Task.Delay(200);
      if(ribbon.Running!=SystemParameters.ClientAreaAnimation)throw new Exception("Restoring the window did not restore its waveform");
      await shot("w-live");
      Receive(new Message{partial=String.Join("\n",Enumerable.Range(1,13).Select(i=>"Sentence "+i))});
      await shot("w-stream");
      var transcript=Walk(root).OfType<ScrollViewer>().First(v=>v.Content is TextBlock t && LiveTranscript(t).EndsWith("Sentence 13"));
      if(transcript.ScrollableHeight<=0||transcript.VerticalOffset+1<transcript.ScrollableHeight)
          throw new Exception("Latest phrase is out of view");
      Receive(new Message{live="idle"});
      await Task.Delay(1100);
      if(ribbon.Running)throw new Exception("Waveform continued ticking after idle");
      if(BreakName("\r\n")!="New line"||BreakName("\r\n\r\n")!="New paragraph"||BreakName("Hello\n")!=null)
          throw new Exception("Incorrect voice command labels");
      var breaks=read("installed");
      breaks.recent=new object[][]{new object[]{"12:23:01","\r\n\r\n","","","",0,0,0,1}};
      Receive(new Message{state=breaks});
      await shot("w-break-history");
      if(!Walk(root).OfType<TextBlock>().Any(t=>t.Text=="New paragraph"))
          throw new Exception("Invisible history row");
      click("Open dictation 1");await shot("w-break");Dismiss();
      Go("models"); await shot("w-models",night:false);
      CompareWriters(false);await shot("w-compare");Dismiss(); Go("writing");click("Polish");await shot("w-writing");EditPrompt();await shot("w-prompts");
      var extra=Walk(shade).OfType<Expander>().First();
      if(extra.IsExpanded)throw new Exception("Advanced controls should start closed");
      extra.IsExpanded=true;
      await shot("w-examples");Dismiss();
      Go("models");search.Text="parakeet";await shot("w-speech");
      var test=DashboardFixture();
      Receive(new Message{state=test});
      Go("home");
      await shot("w-dashboard");
      click("Models");await shot("w-modes");Go("home");
      // Exercise the live level history with a varying synthetic input.
      int[] levels={80,300,3800,9800,1600,370,60,65,800,7100,2400,12750,5180,150,100,45,
          350,8500,1450,520,7100,9100,390,40,8200,2850,360,11400,9400,630,75,3600};
      for(int i=0;i<levels.Length;i++){
          Receive(new Message{live="recording",level=levels[i],envelope=(int)Math.Min(1000,Math.Sqrt(levels[i])*9),ms=25150+i*50});
          await Task.Delay(50);
      }
      await shot("w-recording");
      Receive(new Message{live="processing",ms=26700});await shot("w-transcribe");
      bool HasLabel(string text)=>Walk(content).OfType<TextBlock>().Any(t=>t.IsVisible&&t.Text==text);
      if(HasLabel("Working")||!HasLabel("Transcribing…")||!HasLabel(Clock(26700)))
          throw new Exception("Transcription should keep one status and the recording length");
      Receive(new Message{live="writing",ms=26700,writing=1});await shot("w-polish");
      if(!HasLabel("Polishing…")||!HasLabel(Clock(26700)))throw new Exception("Missing polishing status");
      Receive(new Message{live="writing",ms=26700,writing=3});
      if(!HasLabel("Cleaning up…")||!HasLabel(Clock(26700)))throw new Exception("Missing cleanup status");
      Receive(new Message{live="writing",ms=26700,writing=2,writingId=1});
      if(!HasLabel("Summarizing…")||HasLabel(Clock(26700)))throw new Exception("History edits showed stale duration");
      Receive(new Message{live="writing",ms=26700,writing=2,labTest=1});
      if(HasLabel(Clock(26700)))throw new Exception("Writing test showed stale duration");
      var writingRibbon=Walk(root).OfType<AudioRibbon>().Single();
      if(writingRibbon.Running!=SystemParameters.ClientAreaAnimation)throw new Exception("Processing motion preference ignored");
      Receive(new Message{live="recording",ms=26700,level=220});
      Go("history");await Task.Delay(150);
      if(writingRibbon.Running || !navRecording.IsVisible||navRecording.Text!=Clock(26700))
          throw new Exception("Background recording should show only its timer");
      Receive(new Message{live="idle"});
      if(navRecording.IsVisible)throw new Exception("Sidebar timer remained visible after recording");
      Go("history");await shot("w-history");click("Open dictation 1");await shot("w-result");Dismiss();
      Go("stats");await shot("w-stats");StatsDetail(test.stats[0]);await shot("w-timing");Dismiss();
      Go("book");await shot("w-library");click("Add entry");await shot("w-rule");Dismiss();
      Go("commands");await shot("w-commands");
      Go("mic");await shot("w-input");
      var meter=Walk(root).OfType<InputMeter>().Single();
      Receive(new Message{live="testing",input="Headset microphone (Bluetooth)",remaining=7,level=16384});
      await shot("w-meter");
      if(meter.Reading!=-6||meter.Peak!=54)throw new Exception("Half-scale should be -6 dBFS");
      meter.Feed(32768,true,70);meter.Feed(0,true,510);
      if(meter.Peak!=60)throw new Exception("Full-scale peak missing");
      meter.Feed(0,true,910);
      if(meter.Peak!=0)throw new Exception("Stale peak");
      Receive(new Message{live="idle"});
      var rows=new List<string>();
      foreach(var t in tabs)
      {
          SettingsTab(t);await shot("w-set-"+t);
          rows.AddRange(Walk(scroll).OfType<TextBlock>().Where(b=>b.IsVisible).Select(b=>b.Text));
      }
      foreach(var name in new[]{"Left Alt","Microphone","Recording sounds","Bluetooth headphones","Size","Preview","Google Meet",
          "After recording","Clipboard only","Recent dictations","Statistics","Command menu"})
          if(rows.Count(r=>r==name)!=1)throw new Exception(name+" appears "+rows.Count(r=>r==name)+" times in Settings");
      Go("home");UpdateLayout();
      if(!HasLabel("Time saved")||HasLabel("Median delay"))throw new Exception("Dictate should show the time saved");
      Go("stats");UpdateLayout();
      if(!HasLabel("Median delay"))throw new Exception("Statistics lost the median delay");
      if(Spare(59000)!="59 s"||Spare(17*60000)!="17 min"||Spare(125*60000)!="2 h 5 min")throw new Exception("Wrong time format");
      int limit=pref.limit;
      bool Full()=>Walk(root).OfType<Button>().Any(b=>b.IsVisible&&AutomationProperties.GetName(b)=="Keep the last 50");
      pref.limit=data.recent.Length;Go("history");await shot("w-history-full");
      if(!Full())throw new Exception("History does not say that older dictations are dropped");
      pref.limit=data.recent.Length+1;Render();UpdateLayout();
      if(Full())throw new Exception("History warns before the limit is reached");
      pref.limit=limit;
      Go("buttons");click("Add button");
      Receive(new Message{button=new BindingInfo()});await shot("w-scan");
      Receive(new Message{button=new BindingInfo{id=179,count=1,known=1,finish=1,label="Play / Pause"}});await shot("w-bound");
      Dismiss();
      OpenLab(Checks.Sample,1);
      click("Test");await shot("w-testing");
      Receive(new Message{labResult=Checks.E2BDraft,ms=1423,loadMs=0,rewriteMs=1384,device="GPU"});
      await shot("w-sample");
      bool ResultShown()=>Walk(root).OfType<TextBox>().Any(t=>t.IsVisible&&AutomationProperties.GetName(t)=="Test result");
      if(!ResultShown())throw new Exception("Matching test result missing");
      click("Summarize");UpdateLayout();
      if(ResultShown())throw new Exception("A Polish result appeared under Summarize");
      click("Polish");UpdateLayout();
      if(!ResultShown())throw new Exception("Switching back lost the Polish result");
      click("Edit prompt");click("Bullets");click("Apply to draft");await shot("w-unsaved");
      if(ResultShown())throw new Exception("A different prompt's result remained on screen");
      click("Revert to saved settings");UpdateLayout();
      if(!ResultShown())throw new Exception("Reverting the prompt did not restore the matching result");
      click("Test");Receive(new Message{labResult=Checks.E4BDraft,ms=1696,loadMs=0,rewriteMs=1611,device="GPU"});
      click("Compare tests");await shot("w-run");Dismiss();
      Go("models");CompareWriters(false);click("Test this PC");
      for(int i=0;i<4;i++)Receive(new Message{labResult=Checks.E2BDraft,ms=i==0?4040:1370+i,loadMs=i==0?2567:0,rewriteMs=1370+i,device="GPU"});
      if(scores.Count!=1||scores[0].warm!=1372||Timing)throw new Exception("Incorrect benchmark result");
      await shot("w-results");Dismiss();
      var previous=TestSend;
      object[] last=null;
      TestSend=x=>{last=x;previous(x);};
      var cleaners=read("installed");
      cleaners.Find("fast").installed=cleaners.Find("spokenly").installed=1;
      cleaners.lab.readable=0; // An unrelated custom prompt file cannot block a cleanup choice.
      var originalPolish=cleaners.lab.saved[1].Clone();
      var originalSummary=cleaners.lab.saved[2].Clone();
      cleaners.recent=new object[][]{new object[]{"11:12:13",Checks.CleanupAfter("spokenly"),Checks.CleanupBefore("spokenly"),
          "Polished version","Short summary",3,372,340,981,Checks.CleanupAfter("spokenly"),162}};
      cleaners.settings.writing=3;
      writerPicked=false;sample="";
      Receive(new Message{state=cleaners});Go("models");
      if(!WriterReady(3)||writerKey!="fast"||!Selected(data.Find("fast")))throw new Exception("Installed cleanup not selected");
      await shot("w-cleanup-models");
      Trial(3);await shot("w-cleanup-installed");
      click("Try · "+ModelName(data.Find("spokenly")));
      if(route!="writing"||writeMode!=3||sample!=Checks.CleanupSample||drafts[3].model!="spokenly"||
         data.lab.saved[3].model!="fast")throw new Exception("Test changed the active cleaner");
      sourceText.Text=Checks.CleanupBefore("spokenly");
      click("Test");
      if((string)last[0]!="labTest"||(int)last[1]!=3||(string)last[2]!="spokenly"||(int)last[3]!=0||
         (string)last[8]!=sample)throw new Exception("Cleaner test sent the wrong prompt or text");
      Receive(new Message{labResult=Checks.CleanupAfter("spokenly"),ms=162,loadMs=0,rewriteMs=162,device="GPU"});
      await shot("w-cleanup-trial");
      click("Save");
      if((string)last[0]!="labSave"||(int)last[1]!=3||(string)last[2]!="spokenly")
          throw new Exception("Save did not send the chosen cleaner");
      Receive(new Message{labSaved="3"});
      if(data.lab.saved[3].model!="spokenly"||!data.lab.saved[1].Same(originalPolish)||!data.lab.saved[2].Same(originalSummary))
          throw new Exception("Changing cleaner modified a writing prompt");
      Go("history");click("Open dictation 1");await shot("w-cleanup-history");
      if(version!=3||VersionText(data.recent[0],3)!=Checks.CleanupAfter("spokenly"))
          throw new Exception("Cleaned history variant missing");
      click("Original");if(version!=0)throw new Exception("Lost unedited text");
      click("Cleaned up");if(version!=3)throw new Exception("Failed to reopen cleaner result");
      Dismiss();Go("models");click("Use · "+ModelName(data.Find("fast")));
      if((string)last[0]!="useModel"||(string)last[1]!="fast")throw new Exception("Wrong cleaner use command");
      Receive(new Message{labInstalled="fast",selected=1});pending="";
      click("Download · "+ModelName(data.Find("sotto")));
      if((string)last[0]!="getAndUse"||(string)last[1]!="sotto")throw new Exception("Wrong cleanup download");
      Receive(new Message{labInstallError="Download cancelled.",modelKey="sotto"});
      CompareWriters(false);click("CPU");await shot("w-cleanup-cpu");
      click("GPU");
      if(TestKeys().Count()!=2||TestKeys().Any(key=>!Catalog.IsCleanup(key)))throw new Exception("Cleanup comparison loaded a general model");
      click("Include Polish");
      if(TestKeys().Count()!=3)throw new Exception("Polish comparison not enabled");
      click("Test again");
      Receive(new Message{live="writing",writing=3,labTest=1});
      int fresh=0;
      while(Timing)
      {
          if(fresh>=4)throw new Exception("Too many test launches");
          string key=bench.keys.Peek();
          int task=Catalog.IsCleanup(key)?3:1;
          for(int i=0;i<4;i++)
          {
              if((string)last[0]!=(i==0?"labBench":"labTest")||(int)last[1]!=task||(string)last[2]!=key||
                 (string)last[8]!=Checks.CleanupSample)throw new Exception("Benchmark did not isolate loading and editing");
              Receive(new Message{labResult="Text",ms=i==0?1900:130+i,loadMs=i==0?735:0,rewriteMs=130+i,device="GPU"});
          }
          fresh++;
      }
      if(fresh!=3||scores.Count!=3||scores.Any(r=>r.warm!=132||r.load!=735||r.first!=1900))
          throw new Exception("Wrong mixed task benchmark timings");
      if((string)last[0]!="endBench"||(string)last[1]!="boltq3")throw new Exception("Final comparison worker still resident");
      bool CanRetry(){
          UpdateLayout();
          return Walk(shade).OfType<Button>().Single(b=>AutomationProperties.GetName(b)=="Test again").IsEnabled;
      }
      if(CanRetry())throw new Exception("Testing became available during an edit");
      Receive(new Message{live="idle"});
      if(!CanRetry())throw new Exception("Comparison stayed disabled after the idle event, busy="+busy+", lab="+LabBusy+", download="+transfer+", sheet="+sheet);
      await shot("w-cleanup-retry");
      click("Include Polish");
      if(TestKeys().Any(key=>!Catalog.IsCleanup(key)))throw new Exception("Polish still enabled");
      Dismiss();TestOne("spokenly");
      if(!Timing||bench.keys.Count!=1)throw new Exception("Single model selection lost");
      Dismiss();
      if((string)last[0]!="cancelTest"||!bench.stop)throw new Exception("Closing did not stop the test");
      Receive(new Message{labError="Test cancelled."});
      if(Timing||sheet!=null)throw new Exception("Cancelled comparison reopened");
      TestOne("fast");
      Receive(new Message{labResult="Initial",device="GPU",ms=850,loadMs=720,rewriteMs=130});
      Receive(new Message{labResult="Unexpected reload",device="GPU",ms=850,loadMs=720,rewriteMs=130});
      if(Timing||scores.Any(s=>s.key=="fast"))throw new Exception("A repeat load was reported as a warm edit");
      Dismiss();scores.Clear();TestSend=previous;writerPicked=false;
      toastTimer.Stop();toast.Visibility=Visibility.Collapsed;
      State second=read("installed");
      second.settings.theme=2;second.buttons=test.buttons;second.recent=test.recent;second.stats=test.stats;
      Receive(new Message{state=second});
      Go("home");await shot("w-night",night:true);
      Go("stats");await shot("w-nightstats",night:true);
      Go("writing");await shot("w-nightwrite",night:true);
      Go("models");await shot("w-models-night",night:true);
      Trial(3);await shot("w-cleanup-night",night:true);
      Receive(new Message{state=test});
      Width=646;Height=574; Go("home");await shot("w-small");
      Go("writing");click("Clean up");await shot("w-cleanup-write-small");click("Polish");await shot("w-write-small");
      Go("settings");await shot("w-settings-small");
      Go("models");await shot("w-models-small");
      foreach(var model in new[]{ActiveVoice,data.Find("boltq3")})
      {
          var card=Walk(content).OfType<Button>().First(b=>AutomationProperties.GetName(b)=="About "+model.name);
          if(card.TranslatePoint(new Point(0,card.ActualHeight),scroll).Y>scroll.ViewportHeight)
              throw new Exception("Installed models no longer fit the compact window");
      }
      Trial(3);await shot("w-cleanup-small");Trial(1);click("Polish");
      await shot("w-ranked-small");
      Go("stats");await shot("w-stats-small");
      Go("history");await shot("w-history-small");
      test.settings.previews=0;
      Receive(new Message{state=test});UpdateLayout();
      if(Walk(root).OfType<TextBlock>().Any(t=>t.Text.Contains("Thursday")||t.Text.Contains("Sarah")))
          throw new Exception("Text previews appeared in private history");
      await shot("w-private");
      test.settings.previews=1;Go("models");
      started=false;speechPicked=writerPicked=false;Receive(new Message{state=read("fresh")});
      await shot("w-welcome-small");
      if(scroll.ScrollableHeight>0)throw new Exception("Compact setup has unreachable actions");
      click("Change writing model");await shot("w-writing-models-small");Dismiss();
      await CheckStreaming();
      await CheckModelBrowser();
      await CheckModelFacts();
      await CheckRecordings();
      Console.WriteLine("WPF tests passed");
   }
}
}

#endif
