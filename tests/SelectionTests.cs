#if WINDOW_TESTS
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace VoiceDesktop
{
    internal sealed partial class Desk
    {
        private async Task CheckSelection()
        {
            void Expect(bool ok,string reason){if(!ok)throw new Exception(reason);}
            machine=Example();started=true;
            var state=read("installed");
            state.settings.selectionKey=0;
            Receive(new Message{state=state});
            object[] sent=null;var previous=TestSend;TestSend=row=>sent=row;
            Go("buttons",false);
            click("Right Ctrl");
            Expect(sent!=null&&sent.Select(S).SequenceEqual(new[]{"setting","selectionKey","1"}),"Right Ctrl was not switched on: "+(sent==null?"":String.Join("/",sent.Select(S))));
            state=read("installed");state.settings.selectionKey=1;
            Receive(new Message{state=state});
            await shot("selection-buttons");
            Expect(Walk(root).OfType<TextBlock>().Any(t=>t.IsVisible&&t.Text.Contains("make this shorter")),"No explanation for the selection key");
            TestSend=previous;
            // The popup, with a short and a long answer, in a light and a dark theme.
            var lines=String.Join("\r\n\r\n",Enumerable.Range(1,14).Select(n=>n+". The delivery moves to Friday because the supplier needs two more days for the last check."));
            foreach(int theme in new[]{Theme.Light,Theme.Dark,Theme.Graphite})
            foreach(var answer in new[]{"Friday works for me. I will send the final version tomorrow.",lines})
            {
                Theme.Apply(theme);
                string inserted=null;
                var card=new AnswerCard(false){Left=60,Top=60,Insert=text=>inserted=text};
                card.Fill("Draft a reply that says Friday works, and keep it friendly but short enough for a chat message",answer);
                card.Show();await Task.Delay(250);card.UpdateLayout();
                Expect(!card.IsActive&&card.ActualHeight<=460&&card.ActualWidth==440,"Popup size or focus "+card.ActualWidth+"x"+card.ActualHeight);
                var buttons=Walk(card).OfType<Button>().Where(b=>b.IsVisible).ToArray();
                Expect(buttons.All(b=>b.TranslatePoint(new Point(b.ActualWidth,b.ActualHeight),card).Y<=card.ActualHeight),"A long answer hides the buttons");
                Button Named(string name)=>buttons.Single(b=>System.Windows.Automation.AutomationProperties.GetName(b)==name);
                void Press(string name)=>Named(name).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Press("Insert");
                Expect(inserted==answer,"Insert changed the answer");
                card.Answer.Select(0,6);Press("Insert");
                Expect(inserted==answer.Substring(0,6),"Insert ignored the selected part");
                Press("Copy");
                Expect(Clipboard.GetText()==answer.Substring(0,6),"Copy failed");
                card.Answer.Select(0,0);
                var image=new RenderTargetBitmap((int)card.ActualWidth,(int)card.ActualHeight,96,96,PixelFormats.Pbgra32);
                image.Render(card);
                var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(image));
                using(var file=File.Create("screens/selection-card-"+(answer==lines?"long":"short")+"-"+Theme.Names[theme].ToLowerInvariant()+".png"))png.Save(file);
                bool closed=false;card.Closed+=(s,e)=>closed=true;
                Press("Close");
                Expect(closed,"The popup did not close");
            }
            Theme.Apply(Theme.Light);
            Console.WriteLine("Selection key, popup size, focus, insert, copy and close passed.");
        }
    }
}
#endif
