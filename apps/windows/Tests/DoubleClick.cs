using System;
using System.Collections.Generic;
using System.Drawing;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace VoiceButton {
internal sealed partial class MouseSource {
    // A tool may replay a complete injected click immediately after a
    // physical one. Keep an independently stamped zero-device Raw copy.
    void ToolCopy(string kind,int now,int released,bool rawFirst){
        if(kind=="late")released+=31;
        if(kind=="first only"&&released>200||kind=="second only"&&released<200)return;
        if(kind=="partial second"&&released>200)kind="partial";
        int offset=now-released;
        if(offset<6||offset>9)return;
        bool raw=(offset%2==0)==rawFirst,down=offset<8;
        uint stamp=(uint)(released+1000+(down?6:8));
        if(kind=="bad time"&&raw&&!down)stamp--;
        if(kind=="stale time")stamp-=70;
        if(kind=="before release")stamp-=10;
        if(kind=="backward up"&&!down)stamp-=3;
        if(kind=="reverse raw"&&raw)down=!down;
        if(kind=="no time")stamp=0;
        if(kind=="no hook"&&!raw||kind=="no raw"&&raw||kind=="partial"&&raw&&!down)return;
        if(raw){
            var r=new N.Raw{flags=(ushort)(down?0x10:0x20),extra=kind=="bad extra"?1u:0u};
            if(kind=="device copy")r.h.device=(IntPtr)5;
            RouteRaw(r,now,stamp);
            if(kind=="extra raw"&&down)RouteRaw(r,now,stamp);
        }else InjectedMiddle(down,now,stamp,0,kind=="off point"?new Point(1,1):Point.Empty);
    }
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
                    if(extra=="tool missing "+i)device=0;
                    if(extra=="tool other mouse"&&i>=2)device=8;
                    if(extra=="tool single"&&i>=2)continue;
                    if(extra=="tool raw alone"&&i>=2){
                        if(now==at)source.RawEdge(down,now,5,stamp);
                        continue;
                    }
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
                if(extra.StartsWith("tool ",StringComparison.Ordinal)){
                    string kind=extra.Substring(5);
                    source.ToolCopy(kind,now,times[1],rawFirst);
                    if(kind!="raw alone")source.ToolCopy(kind,now,times[3],rawFirst);
                }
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
                        t.g.Down(s.EventAt,s.Point,s.Device,s.Target,10,s.Passthrough,s.Timed);
                        if(s.At>s.EventAt+1)t.g.DelayedDown(s.At);
                        break;
                    case SignalType.Up:t.g.Up(s.At,s.Point,s.Device,t.f.Copy(),s.Duration,false,s.Target);break;
                    case SignalType.DelayedDown:t.g.DelayedDown(s.At);break;
                    case SignalType.Interfered:case SignalType.Unavailable:case SignalType.Ime:t.g.Interfere();break;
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
    static void CheckReports(){
        foreach(string kind in new[]{"valid","slow","editor","unknown","composing","selection","no stamp","unknown down","unknown up",
            "different device","drag","gap motion","hold","expired","focus","interference","unknown during press","unknown at recheck","active at recheck"}){
            var t=new Tests();t.Start(new Map());
            try{
                t.f.Id="private runtime id";
                t.f.Edit=kind!="editor";
                t.f.UnknownComposition=kind=="unknown"||kind=="active at recheck"||kind=="selection"||kind=="composing";
                t.f.Compose=kind=="composing";
                t.f.Selection=kind=="selection";
                int gap=kind=="slow"?401:kind=="expired"?2001:170;
                t.g.Down(0,t.p,kind=="unknown down"?0:1,t.f.Copy(),10,false,kind!="no stamp");
                if(kind=="drag")t.g.Move(new Point(11,0));
                if(kind=="unknown during press")t.g.NoDouble();
                t.Advance(55);t.g.Up(55,t.p,kind=="unknown up"?0:1,t.f.Copy());
                if(kind=="gap motion")t.g.Move(new Point(11,0));
                if(kind=="focus")t.f.Revision++;
                if(kind=="interference")t.g.Interfere();
                t.Advance(gap);int device=kind=="different device"?2:1;
                t.g.Down(gap,t.p,device,t.f.Copy(),10,false,true);
                int up=gap+(kind=="hold"?190:55);
                t.Advance(up);t.g.Up(up,t.p,device,t.f.Copy());
                if(kind=="unknown at recheck")t.f.UnknownComposition=true;
                if(kind=="active at recheck")t.f.Compose=true;
                t.Advance(up+70);
                string result=t.g.Report.Text??"";
                bool timed=kind=="valid"||kind=="slow"||kind=="editor"||kind=="unknown"||
                    kind=="composing"||kind=="selection"||kind=="unknown at recheck"||kind=="active at recheck";
                bool ok=result.Contains(" ms · ")==timed&&!result.Contains(t.f.Id);
                if(kind=="slow")ok&=result=="401 ms · 间隔超过 400 ms";
                if(kind=="editor")ok&=result=="170 ms · 无法确认可编辑状态";
                if(kind=="unknown"||kind=="unknown at recheck")ok&=result=="170 ms · 已发送 Enter · 组字未知";
                if(kind=="selection")ok&=result=="170 ms · 有选区或选区未知";
                if(kind=="composing"||kind=="active at recheck")ok&=result=="170 ms · 正在组字";
                if(kind=="valid"||kind=="no stamp"||kind=="unknown"||kind=="unknown at recheck")ok&=t.pairs==1;
                else ok&=t.pairs==0;
                Check("recent double "+kind,ok);
            }finally{t.sink.Dispose();}
        }
    }
    static void CheckCompositionEdges(){
        var report=new DoubleReport();
        report.Unavailable(true);
        Check("active IME rejection on unavailable hook target",report.Text=="正在组字，未发送");
        report.Unavailable(false);
        Check("unavailable target without IME evidence",report.Text=="未确认焦点或编辑状态");
        // Vary just one of the four physical edges or the deferred check.
        // An active or interrupted composition is sticky for that pair.
        for(int edge=0;edge<5;edge++)foreach(string mode in new[]{"unknown","active","transient","selected"}){
            var t=new Tests();t.Start(new Map());
            try{
                int[] at={0,55,196,251,296};
                for(int n=0;n<at.Length;n++){
                    t.f.UnknownComposition=mode!="unknown"||n==edge;
                    t.f.Compose=mode=="active"&&n==edge;
                    t.f.Selection=mode=="selected"&&n==edge;
                    if(mode=="transient"&&n==edge)t.f.ImeRevision++;
                    t.Advance(at[n]);
                    if(n==0||n==2)t.g.Down(at[n],t.p,1,t.f.Copy(),10,false,true);
                    if(n==1||n==3)t.g.Up(at[n],t.p,1,t.f.Copy());
                }
                t.Advance(900);
                bool eligible=mode=="unknown"||mode=="transient"&&edge==0;
                Check("composition "+mode+" at sample "+edge,t.pairs==(eligible?1:0)&&
                    (!eligible||t.sink.Downs==0&&t.sink.Ups==0&&t.g.Report.Text=="196 ms · 已发送 Enter · 组字未知"));
                if(mode=="transient"&&!eligible)
                    Check("remember transient composition before sample "+edge,t.g.Report.Text=="196 ms · 输入法状态变化");
            }finally{t.sink.Dispose();}
        }
    }
    static void CheckDoubleClick(){
        CheckEditorChanges();
        CheckReports();
        CheckCompositionEdges();
        Func<Point,long,Target> unknown=(pt,at)=>new Target{Valid=true,Voice=true,Edit=true,Id="local",
            Layout=1,Selection=false,OverEditor=true,Window=(IntPtr)1,Focus=(IntPtr)2,Hit=(IntPtr)2,Pid=9,UnknownComposition=true};
        foreach(bool rawFirst in new[]{false,true}){
            foreach(string kind in new[]{"exact","first only","second only","bad time","bad extra","no time","no hook","no raw","partial","device copy","off point",
                "before release","backward up","reverse raw",
                "late","stale time","partial second","extra raw","raw alone","single","other mouse","missing 0","missing 1","missing 2","missing 3"}){
                int sent=ReplayDouble(true,rawFirst,-1,0,"tool "+kind);
                bool valid=kind=="exact"||kind=="first only"||kind=="second only";
                Check("protected tool copy "+kind+" raw first="+rawFirst+" sent="+sent,sent==(valid?1:0));
                Check("unknown composition protected copy "+kind+" raw first="+rawFirst,
                    ReplayDouble(true,rawFirst,-1,0,"tool "+kind,196,false,unknown)==(valid?1:0));
            }
            foreach(int interval in new[]{125,170,250,400,401}){
                int sent=ReplayDouble(true,rawFirst,-1,0,"tool exact",interval);
                Check("protected tool copy interval="+interval+" raw first="+rawFirst+" sent="+sent,sent==(interval<=400?1:0));
            }
            Check("unprotected injected pair stays an interruption raw first="+rawFirst,
                ReplayDouble(false,rawFirst,-1,0,"tool exact")==0);
        }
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
            foreach(int up in new[]{170,340})foreach(string unsafeState in new[]{"selection","composition","unknown IME","active and unknown","changed hit","unavailable"}){
                Func<Point,long,Target> sample=(pt,at)=>{
                    var f=new Target{Valid=true,Voice=true,Edit=true,Id="local",Layout=1,Selection=false,OverEditor=true,
                        Window=(IntPtr)1,Focus=(IntPtr)2,Hit=(IntPtr)2,Pid=9};
                    if(at==up||at==up+1){
                        if(unsafeState=="selection")f.Selection=true;
                        if(unsafeState=="composition"||unsafeState=="active and unknown")f.Compose=true;
                        if(unsafeState=="unknown IME"||unsafeState=="active and unknown")f.UnknownComposition=true;
                        if(unsafeState=="changed hit")f.Hit=(IntPtr)7;
                        if(unsafeState=="unavailable")return null;
                    }
                    return f;
                };
                Check("transient "+unsafeState+" at up="+up+" utility="+utility+" raw first="+rawFirst,
                    ReplayDouble(utility,rawFirst,-1,0,"",170,false,sample)==(unsafeState=="unknown IME"?1:0));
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
