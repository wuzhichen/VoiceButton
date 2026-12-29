using System;
using System.Collections.Generic;
using System.Drawing;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace VoiceButton {
internal sealed partial class MouseSource {
    // Pump at every millisecond, including before the second channel arrives.
    // A batch-only test would hide a shorter timeout in Matcher.Next.
    internal static List<Signal> DoubleTrace(bool utility,bool rawFirst,int lateEdge,int lag,string extra,
        int interval=170,bool pass=false,Func<Point,long,Target> sample=null,Action<int,Signal,bool> step=null){
        var edges=new List<Signal>();
        using(var source=new MouseSource(!pass,true,sample){GestureInput=utility}){
            var matcher=new Matcher();
            Action<int> pump=now=>{
                Signal s;
                while(source.Queue.TryDequeue(out s)){
                    if(s.Type==SignalType.Interfered||s.Type==SignalType.Injected||s.Type==SignalType.Unidentified)s.At=now;
                    matcher.Add(s);
                }
                while((s=matcher.Next(now,false))!=null){
                    edges.Add(s);
                    if(step!=null)step(now,s,false);
                }
                if(step!=null)step(now,null,!matcher.Pending);
            };
            int[] times={100,170,100+interval,170+interval};
            for(int now=100;now<=times[3]+160;now++){
                source.testTick=(uint)(now+1000);
                for(int i=0;i<times.Length;i++){
                    bool down=i%2==0;int at=times[i],delay=lateEdge==i?lag:1;
                    uint stamp=(uint)(1000+at);
                    int device=extra=="unknown edge "+i?0:5;
                    if(now==at){
                        if(rawFirst)source.RawEdge(down,now,device,stamp);
                        else source.HookEdge(down,now,stamp);
                        pump(now);
                    }
                    if(now==at+delay){
                        if(rawFirst)source.HookEdge(down,now,stamp);
                        else source.RawEdge(down,now,device,stamp);
                    }
                }
                if(now==210){
                    if(extra=="unknown down")source.RawEdge(true,now,0);
                    if(extra=="other raw tap")source.RawEdge(true,now,8);
                    if(extra=="raw wheel"||extra=="raw side"){
                        var other=new N.Raw{flags=(ushort)(extra=="raw wheel"?0x400:0x40)};
                        other.h.device=(IntPtr)5;source.RouteRaw(other,now);
                    }
                    if(extra=="hook wheel")source.RouteButton(0x20a,0,Point.Empty,now);
                }
                if(now==230&&extra=="unknown down")source.RawEdge(false,now,0);
                if(now==230&&extra=="other raw tap")source.RawEdge(false,now,8);
                if(now==210&&extra=="gap"||now==350&&extra=="after up"||now==210&&extra=="boundary"){
                    if(source.WatchingMotion(now))source.ObserveMove(new Point(extra=="boundary"?10:11,0),now);
                    if(source.WatchingMotion(now+1))source.ObserveMove(Point.Empty,now+1);
                }
                pump(now);
            }
        }
        return edges;
    }
    internal static bool CheckMotion(Point excursion,bool reset,bool expired,int expected){
        using(var source=new MouseSource(true,true){GestureInput=false}){
            for(int i=0;i<2;i++){
                var pt=new Point(i*8,0);
                source.RouteButton(0x207,3,pt,100+i*400);
                source.RouteButton(0x208,3,pt,150+i*400);
            }
            if(reset)source.Reset();
            long at=expired?2000:710;
            bool watching=source.WatchingMotion(at);
            for(int i=0;i<100;i++)source.ObserveMove(excursion,at+i);
            int count=0;
            foreach(var s in source.Queue)if(s.Type==SignalType.Move)count++;
            return count==expected&&watching==(!reset&&!expired);
        }
    }
}
internal partial class Tests {
    static int ReplayDouble(bool utility,bool rawFirst,int lateEdge,int lag,string extra,
        int interval=170,bool pass=false,Func<Point,long,Target> sample=null){
        var t=new Tests();t.Start(new Map());
        try{
            MouseSource.DoubleTrace(utility,rawFirst,lateEdge,lag,extra,interval,pass,sample,(now,s,tick)=>{
                t.time=now;
                if(s==null){
                    if(tick)t.g.Tick(now,t.p,t.f);
                    return;
                }
                switch(s.Type){
                    case SignalType.Down:
                        t.f=s.Target.Copy();
                        t.g.Down(s.EventAt,s.Point,s.Device,s.Target,10,s.Passthrough);
                        if(s.At>s.EventAt+1)t.g.DelayedDown(s.At);
                        break;
                    case SignalType.Up:t.g.Up(s.At,s.Point,s.Device,t.f.Copy(),s.Duration,false,s.Target);break;
                    case SignalType.DelayedDown:t.g.DelayedDown(s.At);break;
                    case SignalType.Interfered:case SignalType.Ime:t.g.Interfere();break;
                    case SignalType.Injected:t.g.Injected();break;
                    case SignalType.Unidentified:t.g.NoDouble();break;
                    case SignalType.Move:t.g.Move(s.Point);break;
                    case SignalType.Cancel:t.g.Reset();break;
                    default:throw new InvalidOperationException("unexpected routed edge "+s.Type);
                }
            });
            t.Advance(1200);
            Require(!t.g.Pending&&!t.held&&t.pressed==0&&t.released==0,"tap leaked into hold");
            Require(t.sink.Returns==t.pairs&&t.sink.Downs==t.sink.Ups,"incomplete offline pair");
            return t.pairs;
        }finally{t.sink.Dispose();}
    }
    static void CheckEditorChanges(){
        var view=new View{DirectEditor=true,T=new Target{Focus=(IntPtr)42,Valid=true,Edit=true}};
        Check("editor accepts only its own client change",view.OwnsChange((IntPtr)42,-4,0)&&
            !view.OwnsChange((IntPtr)43,-4,0)&&!view.OwnsChange((IntPtr)42,-6,0)&&
            !view.OwnsChange((IntPtr)42,-4,1)&&!view.OwnsChange(IntPtr.Zero,-4,0));
        view.DirectEditor=false;
        Check("no attribution to virtual child sharing HWND",!view.OwnsChange((IntPtr)42,-4,0));
        view.DirectEditor=true;view.T.Valid=false;
        Check("no attribution without verified editor",!view.OwnsChange((IntPtr)42,-4,0));
        foreach(int when in new[]{30,80,140,190})foreach(string who in new[]{"same","sibling","new revision","new runtime id"}){
            var t=new Tests();t.Start(new Map());
            try{
                var changed=t.f.Copy();
                if(who=="sibling")changed.Focus=(IntPtr)7;
                if(who=="new revision")changed.Revision++;
                if(who=="new runtime id")changed.Id="another";
                foreach(int at in new[]{0,30,50,80,120,140,170,190}){
                    t.Advance(at);
                    if(at==0||at==120)t.g.Down(at,t.p,1,t.f.Copy(),10);
                    if(at==50||at==170)t.g.Up(at,t.p,1,t.f.Copy());
                    if(at==when)t.g.EditorChanged(changed);
                }
                t.Advance(850);
                Check("edit "+who+" at "+when,t.pairs==(who=="same"?0:1)&&!t.g.Pending&&t.sink.Downs==t.sink.Ups);
            }finally{t.sink.Dispose();}
        }
        var single=new Tests();single.Start(new Map{{"doubleEnabled",false}});
        try{
            single.g.Down(0,single.p,1,single.f.Copy(),10);single.g.EditorChanged(single.f.Copy());
            single.g.Up(50,single.p,1,single.f.Copy());
            Check("single click unaffected with double disabled",single.sink.Downs==1&&single.sink.Ups==1&&single.pairs==0);
        }finally{single.sink.Dispose();}
    }
    static void CheckDoubleClick(){
        CheckEditorChanges();
        foreach(bool utility in new[]{false,true})foreach(bool rawFirst in new[]{false,true}){
            int paired=0,total=0;
            for(int i=0;i<4;i++)for(int lag=0;lag<=Matcher.PairMs;lag++){
                var trace=MouseSource.DoubleTrace(utility,rawFirst,i,lag,"");
                var edges=trace.FindAll(e=>e.Type==SignalType.Down||e.Type==SignalType.Up);
                total++;
                if(edges.Count==4&&edges.TrueForAll(e=>e.Device>0&&e.Device==edges[0].Device))paired++;
            }
            Check("four-edge pairing utility="+utility+" raw first="+rawFirst+" "+paired+"/"+total,paired==total);
            foreach(int lag in new[]{0,27,28,31,35}){
                int sent=0;
                for(int i=0;i<4;i++)sent+=ReplayDouble(utility,rawFirst,i,lag,"");
                Check("per-edge double lag="+lag+" utility="+utility+" raw first="+rawFirst+" sent="+sent+"/4",sent==4);
            }
            for(int i=0;i<4;i++){
                Check("unknown edge="+i+" utility="+utility+" raw first="+rawFirst,
                    ReplayDouble(utility,rawFirst,-1,0,"unknown edge "+i)==0);
            }
            if(!utility)for(int i=0;i<4;i++){
                Check("outside pairing window at edge="+i+" raw first="+rawFirst,
                    ReplayDouble(false,rawFirst,i,Matcher.PairMs+1,"")==0);
            }
            foreach(string extra in new[]{"raw wheel","raw side","hook wheel","unknown down","other raw tap","gap","after up","boundary"}){
                int sent=ReplayDouble(utility,rawFirst,-1,0,extra);
                Check("intervening "+extra+" utility="+utility+" raw first="+rawFirst+" sent="+sent,sent==(extra=="boundary"?1:0));
            }
            foreach(int up in new[]{170,340})foreach(string unsafeState in new[]{"selection","composition","unknown IME","changed hit","unavailable"}){
                Func<Point,long,Target> sample=(pt,at)=>{
                    var f=new Target{Valid=true,Voice=true,Edit=true,Id="local",Layout=1,Selection=false,OverEditor=true,
                        Window=(IntPtr)1,Focus=(IntPtr)2,Hit=(IntPtr)2,Pid=9};
                    if(at==up||at==up+1){
                        if(unsafeState=="selection")f.Selection=true;
                        if(unsafeState=="composition")f.Compose=true;
                        if(unsafeState=="unknown IME")f.UnknownComposition=true;
                        if(unsafeState=="changed hit")f.Hit=(IntPtr)7;
                        if(unsafeState=="unavailable")return null;
                    }
                    return f;
                };
                Check("transient "+unsafeState+" at up="+up+" utility="+utility+" raw first="+rawFirst,
                    ReplayDouble(utility,rawFirst,-1,0,"",170,false,sample)==0);
            }
            foreach(int interval in new[]{400,401})foreach(int delayed in new[]{0,2}){
                int sent=ReplayDouble(utility,rawFirst,delayed,25,"",interval);
                Check("physical gap="+interval+" delay="+delayed+" utility="+utility+" raw first="+rawFirst,sent==(interval==400?1:0));
            }
        }
        Check("motion after second up still remembers first",MouseSource.CheckMotion(new Point(12,0),false,false,1));
        Check("motion after second up still remembers second",MouseSource.CheckMotion(new Point(-4,0),false,false,1));
        Check("motion within both inclusive radii",MouseSource.CheckMotion(new Point(10,0),false,false,0));
        Check("out-of-bounds move emitted only once",MouseSource.CheckMotion(new Point(30,0),false,false,1));
        Check("motion generation retired after reset",MouseSource.CheckMotion(new Point(30,0),true,false,0));
        Check("motion watches expire",MouseSource.CheckMotion(new Point(30,0),false,true,0));
        foreach(bool down in new[]{true,false}){
            var match=new Matcher();
            var raw=down?SignalType.RawDown:SignalType.RawUp;
            var hook=down?SignalType.Down:SignalType.Up;
            match.Add(Sig(raw,100,1));match.Add(Sig(raw,101,2));match.Add(Sig(hook,102,0));
            var first=match.Next(102,false);
            match.Add(Sig(hook,120,0));var next=match.Next(160,false);
            Check("ambiguous raw packets cannot supply a later "+hook,first.Device==0&&next.Device==0);
        }
        foreach(string when in new[]{"between clicks","before dispatch"}){
            var t=new Tests();t.Start(new Map());
            try{
                t.g.Down(0,t.p,1,t.f.Copy(),10);
                t.Advance(50);t.g.Up(50,t.p,1,t.f.Copy());
                if(when=="between clicks")t.f.Hit=(IntPtr)7;
                t.Advance(120);t.g.Down(120,t.p,1,t.f.Copy(),10);
                t.Advance(170);t.g.Up(170,t.p,1,t.f.Copy());
                if(when=="before dispatch")t.f.Hit=(IntPtr)7;
                t.Advance(850);
                Check("distinct hit HWND "+when,t.pairs==0);
            }finally{t.sink.Dispose();}
        }
    }
}
}
