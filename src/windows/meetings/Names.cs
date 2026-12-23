using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace VoiceDesktop
{
    internal sealed class SpeakerNames : Surface
    {
        internal readonly Dictionary<string,string> Names=new Dictionary<string,string>();
        readonly Dictionary<string,TextBox> fields=new Dictionary<string,TextBox>();
        readonly TextBlock error=Label("",13,Warn,490,true);
        internal SpeakerNames(Window owner,IEnumerable<string> labels,bool scoped=false)
        {
            Title="Speaker names";Owner=owner;Width=454;
            MaxHeight=Math.Min(SystemParameters.WorkArea.Height-40,560);
            ResizeMode=ResizeMode.NoResize;WindowStartupLocation=WindowStartupLocation.CenterOwner;
            SizeToContent=SizeToContent.Height;
            var body=Stack(Label("Speaker names",22,Ink,650),Space(6),
                Note(scoped?"Names apply to the selected section only.":"Applies to every matching turn in this transcript."),Space(15));
            foreach(string label in labels)
            {
                var field=Input(label,label);
                field.MaxLength=48;
                field.GotKeyboardFocus+=(s,e)=>field.SelectAll();
                fields[label]=field;
                body.Children.Add(MarginOf(Row((MarginOf(Label(label,13.5,Muted,530),0,0,12),128),
                    (Box(field,Paper,9,All(1),Edge),-1)),0,4,0,4));
            }
            body.Children.Add(MarginOf(error,0,8));
            var cancel=Act("Cancel",()=>DialogResult=false);
            cancel.IsCancel=true;
            var save=Act("Apply names",Apply,null,true);
            save.IsDefault=true;
            body.Children.Add(MarginOf(Pair(null,Inline(cancel,MarginOf(save,9))),0,14));
            Content=MarginOf(Scroll(body),22,20,22,22);
            Loaded+=(s,e)=>fields.Values.FirstOrDefault()?.Focus();
        }
        void Apply()
        {
            var used=new HashSet<string>(StringComparer.OrdinalIgnoreCase){"Unclear"};
            Names.Clear();
            foreach(var pair in fields)
            {
                string value=pair.Value.Text.Trim();
                if(String.IsNullOrEmpty(value)||value.Contains(":")||value.Any(Char.IsControl))
                {error.Text="Enter a name without a colon or line break.";pair.Value.Focus();return;}
                if(!used.Add(value))
                {error.Text="Use a different name for each speaker.";pair.Value.Focus();return;}
                Names[pair.Key]=value;
            }
            DialogResult=true;
        }
    }
}
