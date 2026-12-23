using System;
using System.Collections.Generic;

namespace VoiceDesktop
{
    // Elapsed capture time is the shared clock. It excludes pauses. Never
    // associate by the ordinal speaker number across 15-minute sections.
    internal sealed class MeetTimeline
    {
        private struct Sample
        {
            public int Time;
            public string Name;
            public bool Blocked;
        }
        private readonly List<Sample> evidence=new List<Sample>();
        private const int MaxSamples=36000; // bounded even if a page churns
        internal bool Full { get; private set; }
        internal int Count=>evidence.Count;
        internal void Add(int at,string kind,string name)
        {
            if(at<0 || at>7200000 || !MeetWire.Cue(kind,name) || kind=="pulse" || kind=="end")return;
            if(evidence.Count>=MaxSamples){Full=true;return;}
            if(evidence.Count!=0 && at<evidence[evidence.Count-1].Time)return;
            evidence.Add(new Sample{Time=at,Name=name,Blocked=kind=="self"||kind=="overlap"});
        }
        internal void Pause(int at)
        {
            // On the two sides of a pause the elapsed clock is continuous
            // even if the participants and the current speaker have changed.
            Add(at,"overlap","");
        }
        internal string Match(int at,int until)
        {
            // Score only the onset of this remote turn. Captions can arrive
            // late. A nearby second speaker or a short response stays unlabeled.
            int start=Math.Max(0,at-300),end=Math.Min(at+2200,until-100);
            if(end-at<500)return null;
            int lo=0,hi=evidence.Count;
            while(lo<hi)
            {
                int mid=lo+(hi-lo)/2;
                if(evidence[mid].Time<start)lo=mid+1;else hi=mid;
            }
            string answer=null;int first=0,last=0;
            for(int i=lo;i<evidence.Count&&evidence[i].Time<=end;i++)
            {
                var cue=evidence[i];
                if(cue.Blocked)return null;
                if(String.IsNullOrEmpty(cue.Name))continue;
                if(answer==null)
                {
                    if(cue.Time>at+1200)return null;
                    first=cue.Time;answer=cue.Name;
                }
                else if(cue.Name!=answer)return null;
                last=cue.Time;
            }
            return last-first>=400 && last>=at+200 ? answer : null;
        }
    }
}
