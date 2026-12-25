using System.Windows;

namespace VoiceDesktop
{
    internal sealed partial class Desk
    {
        private const string CleanerReview="One targeted check per English example, such as keeping a date or correcting a false start. A fallback counts as a miss. Small sample, not an accuracy rating.";
        private const string ClockInfo="Load is the time until the worker is ready. First runs from launch to the first finished edit, including load. Warm measures later edits with the same model loaded. Speech recognition is excluded.";
        private static string Reference(bool cpu)=>cpu?"Ryzen 5 5600H":"RTX 3050 Laptop";
        private static string ClockSource(bool cpu)=>"Reference   ·   "+Reference(cpu)+"   ·   Windows under Wine   ·   25 English words";
        private static string CleanerTiming(string key,bool cpu)=>"Load "+T(Checks.Load(key,cpu))+"   ·   First "+
            T(Checks.First(key,cpu))+"   ·   Warm "+T(Checks.Warm(key,cpu));
        private FrameworkElement CleanupFacts(Model m)
        {
            var key=m.key;
            var timings=Stack(
                Label("Reference timings   ·   25 English words",13.5,Ink,600),Space(7));
            foreach(bool cpu in new[]{false,true})
            {
                timings.Children.Add(Label(Reference(cpu),12.5,Ink,550));
                timings.Children.Add(MarginOf(Note(CleanerTiming(key,cpu)),0,3,0,7));
            }
            timings.Children.Add(Reading(ClockInfo,true));
            timings.Children.Add(Space(8));
            timings.Children.Add(Note("Windows worker under Wine. Medians from "+Checks.GpuLaunches+" GPU and "+Checks.CpuLaunches+" CPU launches, each with 3 warm edits."));
            timings.Children.Add(Space(9));
            timings.Children.Add(Label(Checks.CleanupKept(key)+" / "+Checks.CleanupCount+" English checks",13.5,Ink,600));
            timings.Children.Add(MarginOf(Note(CleanerReview),0,3));
            if(m.Local)timings.Children.Add(MarginOf(Link("Test speed on this PC",()=>TestOne(key),"play"),0,6));
            if(key=="fast")timings.Children.Add(MarginOf(Note("ScribeKey Fast by ScribeKey. See the source for additional terms."),0,8));
            return MarginOf(timings,0,15,0,7);
        }
    }
}
