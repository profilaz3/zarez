using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Automation;

namespace VoiceDesktop
{
    // Typing is opt-in for one session and bound to one control. Recheck the
    // actual accessible element in browsers that share a single HWND among
    // several fields. An inaccessible target gets captions only.
    internal sealed class TranslationField
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct FocusInfo
        {
            internal int size,flags;
            internal IntPtr active,focus,capture,menu,move,caret;
            internal int x,y,right,bottom;
        }
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr w,out int pid);
        [DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(uint thread,ref FocusInfo info);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern int GetClassName(IntPtr w,StringBuilder name,int max);
        [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hwnd,int index);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern IntPtr SendMessageTimeout(
            IntPtr hwnd,int message,out int start,out int end,uint flags,uint ms,out IntPtr result);
        internal readonly IntPtr Window,Field;
        internal readonly int ProcessId;
        private readonly int[] element;
        private static readonly int own=Process.GetCurrentProcess().Id;
        private TranslationField(IntPtr w,IntPtr f,int pid,int[] id)
        {
            Window=w;Field=f;ProcessId=pid;element=id;
        }
        private static IntPtr Focus(IntPtr w,out int pid)
        {
            uint thread=GetWindowThreadProcessId(w,out pid);
            var info=new FocusInfo{size=Marshal.SizeOf(typeof(FocusInfo))};
            return thread!=0&&pid!=own&&GetGUIThreadInfo(thread,ref info)?info.focus:IntPtr.Zero;
        }
        internal bool Focused()=>GetForegroundWindow()==Window&&Focus(Window,out int pid)==Field&&pid==ProcessId;
        private static TranslationField Read()
        {
            try
            {
                var w=GetForegroundWindow();
                var f=Focus(w,out int pid);
                if(w==IntPtr.Zero||f==IntPtr.Zero)return null;
                var name=new StringBuilder(128);
                if(GetClassName(f,name,name.Capacity)==0)return null;
                if(String.Equals(name.ToString(),"Edit",StringComparison.OrdinalIgnoreCase))
                {
                    // ES_PASSWORD, ES_READONLY, or a selected range.
                    if((GetWindowLong(f,-16)&0x820)!=0||
                        SendMessageTimeout(f,0xB0,out int start,out int end,3,200,out _)==IntPtr.Zero||start!=end)return null;
                    return new TranslationField(w,f,pid,null);
                }
                var field=AutomationElement.FocusedElement;
                if(field==null)return null;
                var state=field.Current;
                if(state.ProcessId!=pid||!state.IsEnabled||!state.HasKeyboardFocus||
                    !Equals(field.GetCurrentPropertyValue(AutomationElement.IsPasswordProperty,true),false)||
                    (state.ControlType!=ControlType.Edit&&state.ControlType!=ControlType.Document)||
                    (state.ClassName??"").IndexOf("xterm",StringComparison.OrdinalIgnoreCase)>=0)return null;
                if(!field.TryGetCurrentPattern(TextPattern.Pattern,out var text))return null;
                var ranges=((TextPattern)text).GetSelection();
                if(ranges.Length!=1||ranges[0].CompareEndpoints(System.Windows.Automation.Text.TextPatternRangeEndpoint.Start,
                    ranges[0],System.Windows.Automation.Text.TextPatternRangeEndpoint.End)!=0)return null;
                if(field.TryGetCurrentPattern(ValuePattern.Pattern,out var value))
                {
                    if(((ValuePattern)value).Current.IsReadOnly)return null;
                }
                else if(!Equals(ranges[0].GetAttributeValue(TextPattern.IsReadOnlyAttribute),false))return null;
                int[] id=field.GetRuntimeId();
                return id!=null&&id.Length>0?new TranslationField(w,f,pid,id):null;
            }
            catch(Exception e) when(e is InvalidOperationException||e is ElementNotAvailableException||
                e is UnauthorizedAccessException||e is NotSupportedException||e is ArgumentException||
                e is COMException||e is System.ComponentModel.Win32Exception||e is TimeoutException||
                e is NotImplementedException||e is ElementNotEnabledException||e is InvalidCastException||
                e is System.Security.SecurityException||e is EntryPointNotFoundException){return null;}
        }
        internal static async Task<TranslationField> Capture()
        {
            var read=Task.Run(Read);
            if(await Task.WhenAny(read,Task.Delay(1200))!=read)return null;
            var result=await read;
            return result?.Focused()==true?result:null;
        }
        internal async Task<bool> Verify()
        {
            if(!Focused())return false;
            var now=await Capture();
            return now!=null&&now.Window==Window&&now.Field==Field&&now.ProcessId==ProcessId&&
                (element==null?now.element==null:now.element!=null&&now.element.SequenceEqual(element));
        }
    }
}
