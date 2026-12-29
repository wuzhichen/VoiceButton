using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Role=System.Windows.Automation.ControlType;
using Map=System.Collections.Generic.Dictionary<string,object>;
namespace VoiceButton {
// Test-only constructor. No window handle, hook, background thread or OS input.
// Feed the production hook/Raw Input routing decisions, not pre-filtered clicks.
internal sealed partial class MouseSource {
    uint testTick;
    MouseSource(bool protect,bool valid,Func<Point,long,Target> sample=null){
        stats=new Metrics{RawOk=true,HookOk=true};
        tickCount=()=>testTick;
        cursor=()=>Point.Empty;
        targetAt=sample??((point,now)=>valid?new Target{Valid=true,Voice=true,Edit=true,Id="local",Layout=1,Selection=false,OverEditor=true,
            Window=(IntPtr)1,Focus=(IntPtr)2,Hit=(IntPtr)2,Pid=9}:null);
        GestureInput=true;Protect=protect;Enabled=true;
    }
    bool HookEdge(bool down,long time,uint stamp=0){return RouteButton(down?0x207:0x208,3,Point.Empty,time,stamp);}
    void RawEdge(bool down,long time,int device=5,uint stamp=0){
        var r=new N.Raw{flags=(ushort)(down?0x10:0x20)};
        r.h.device=(IntPtr)device;RouteRaw(r,time,stamp);
    }
    bool Feed(string order,bool down,long time){
        bool blocked=true;
        foreach(char c in order){
            if(c=='H')blocked&=HookEdge(down,time);
            else RawEdge(down,time);
            time++;
        }
        return blocked;
    }
    Signal DrainEdges(Matcher match,long at,bool speaking){
        Signal s;
        while(Queue.TryDequeue(out s))match.Add(s);
        var edge=match.Next(at,speaking);
        return match.Pending?null:edge;
    }
    bool SinglePress(string first,string skip,int duration,int lag,bool stamped=false){
        string next=first=="H"?"R":"H";
        bool protectedEdges=true;
        Action<string,bool,int> feed=(channel,down,at)=>{
            if(skip==channel+(down?"+":"-"))return;
            testTick=1000+(uint)at;
            uint stamp=stamped?(uint)(1000+(down?0:duration)):0;
            if(channel=="H")protectedEdges&=HookEdge(down,at,stamp);
            else RawEdge(down,at,5,stamp);
        };
        feed(first,true,0);
        if(lag<duration)feed(next,true,lag);
        feed(first,false,duration);
        if(lag>=duration)feed(next,true,lag);
        feed(next,false,lag+duration);
        FinishPendingRelease();
        Signal start=null,end=null;long holdFrom=-1;
        foreach(var s in Queue){
            if(s.Type==SignalType.Down){
                if(start!=null)return false;
                start=s;holdFrom=s.At;
            }
            if(s.Type==SignalType.DelayedDown)holdFrom=s.At;
            if(s.Type==SignalType.Up){
                if(end!=null||start==null)return false;
                end=s;
            }
        }
        if(!protectedEdges||Captured!=0||start==null||end==null||
           start.Passthrough||end.Passthrough||end.PressedAt<0)return false;
        if(stamped)return start.EventAt==0&&end.EventAt==duration&&end.Duration==duration;
        // Without the first down the first observed interval may be shorter.
        // A late channel must never inflate the duration of a short tap.
        long observed=end.At-end.PressedAt;
        bool missingStart=skip==first+"+";
        return observed>=(missingStart?duration-lag:duration)&&observed<=duration&&
            (observed>=Hold)==(duration>=Hold)&&(end.At-holdFrom>=Hold)==(duration>=Hold);
    }
    internal static void CheckRoutes(Action<string,bool> check){
        string[] orders={"H","R","HR","RH"};
        foreach(string down in orders)foreach(string up in orders){
            using(var source=new MouseSource(true,true)){
                var match=new Matcher();
                bool protectedDown=source.Feed(down,true,100)&&source.Captured==1;
                var start=source.DrainEdges(match,100+Matcher.PairMs+1,false);
                bool live=source.middle.BlockInjected(true,320)&&source.middle.BlockInjected(false,321);
                // The capture window can turn off new presses while we own the up.
                source.Enabled=false;
                bool protectedUp=source.Feed(up,false,400)&&source.Captured==0;
                var end=source.DrainEdges(match,405,true);
                bool tail=source.middle.BlockInjected(true,430)&&source.middle.BlockInjected(false,550);
                check("protected hook/raw "+down+" -> "+up,protectedDown&&protectedUp&&live&&tail&&
                    start!=null&&start.Type==SignalType.Down&&!start.Passthrough&&
                    end!=null&&end.Type==SignalType.Up&&!end.Passthrough&&
                    (down!="H"||start.Device==0)&&(up!="H"||end.Device==0));
            }
        }
        using(var source=new MouseSource(false,true)){
            bool delivered=!source.HookEdge(true,100);
            source.RawEdge(true,102);
            delivered&=!source.HookEdge(false,160);
            source.RawEdge(false,162);
            var edges=source.Queue.ToArray();
            check("unprotected utility delivers native click without replay",delivered&&source.Captured==0&&
                edges.Length==2&&edges[0].Passthrough&&edges[1].Passthrough);
        }
        using(var source=new MouseSource(true,false)){
            bool delivered=!source.HookEdge(true,100);
            source.RawEdge(true,104);
            delivered&=!source.HookEdge(false,180);
            check("unknown target still passes through",delivered&&source.Captured==0&&!source.middle.BlockInjected(true,190));
        }
        using(var source=new MouseSource(true,true)){
            bool first=source.HookEdge(true,100)&&source.HookEdge(false,360);
            bool late=source.HookEdge(true,459)&&source.HookEdge(false,510);
            check("tail up blocked beyond the boundary without a second gesture",first&&late&&source.Queue.Count==2);
        }
        foreach(string first in new[]{"H","R"})foreach(string skip in new[]{"","H+","H-","R+","R-"}){
            int passed=0;
            foreach(int duration in new[]{20,55,120,500})for(int lag=0;lag<=120;lag++){
                using(var source=new MouseSource(true,true)){
                    if(source.SinglePress(first,skip,duration,lag))passed++;
                }
            }
            check("one press with channel skew "+first+" first, skip "+skip+" "+passed+"/484",passed==484);
            int timed=0;
            foreach(int duration in new[]{150,160,170,179,181,190,200,220,250,300,310})for(int lag=0;lag<=120;lag++){
                using(var source=new MouseSource(true,true)){
                    if(source.SinglePress(first,skip,duration,lag,true))timed++;
                }
            }
            check("native time near hold "+first+" first, skip "+skip+" "+timed+"/1331",timed==1331);
        }
        foreach(string order in new[]{"HR","RH","R","H"}){
            using(var source=new MouseSource(true,true)){
                source.Feed(order,true,100);
                source.Reset();source.Protect=false;source.ResetCapture();
                bool injected=source.InjectedMiddle(true,370)&&source.InjectedMiddle(false,380);
                bool released=source.Feed(order,false,600);
                check("own the up after reset or mode change "+order,source.Captured==0&&injected&&released&&
                    source.InjectedMiddle(true,650)&&source.InjectedMiddle(false,710)&&!source.InjectedMiddle(true,720));
            }
        }
        using(var source=new MouseSource(true,true)){
            source.HookEdge(true,100);source.RawEdge(false,110,9);source.RawEdge(true,112);
            source.FinishPendingRelease();source.RawEdge(false,300,9);
            bool live=source.Captured==1;
            source.RawEdge(false,600);
            check("unrelated raw up cannot end hold before or after pairing",live&&source.Captured==0);
        }
        using(var source=new MouseSource(true,true)){
            source.HookEdge(true,100);source.RawEdge(false,110);
            bool waiting=source.Captured==1;
            source.FinishPendingRelease();
            var edges=source.Queue.ToArray();
            check("unpaired release keeps original timestamp without guessing a device",waiting&&source.Captured==0&&
                edges.Length==2&&edges[1].Device==0&&edges[1].At==110);
        }
        using(var source=new MouseSource(true,true)){
            source.Feed("HR",true,100);source.Feed("HR",false,110);
            source.RawEdge(true,135);
            bool held=source.Captured==1;source.RawEdge(false,600);
            check("a complete pair allows a new raw-only hold immediately",held&&source.Captured==0);
        }
        using(var source=new MouseSource(true,true)){
            source.Feed("HR",true,100);source.Feed("HR",false,155);
            bool blocked=source.InjectedMiddle(true,185);source.RawEdge(true,186);
            blocked&=source.InjectedMiddle(false,190);source.RawEdge(false,191);
            int starts=0;foreach(var e in source.Queue)if(e.Type==SignalType.Down)starts++;
            check("same-device raw echo of tool injection cannot become tap two",blocked&&starts==1&&source.Captured==0);
        }
        foreach(int lag in new[]{10,35,60,120,179}){
            using(var source=new MouseSource(true,true)){
                source.HookEdge(true,100);source.RawEdge(false,100+lag,9);
                bool provisional=source.AwaitingRelease;
                source.RawEdge(true,101+lag);
                source.FinishPendingRelease();
                bool live=source.Captured==1&&!source.AwaitingRelease;
                source.RawEdge(false,600);
                check("late identity after unrelated up at "+lag,provisional&&live&&source.Captured==0);
            }
        }
        foreach(string first in new[]{"H","R"}){
            using(var source=new MouseSource(true,true)){
                source.Feed(first,true,100);source.Feed(first,false,120);
                bool blocked=source.Feed(first=="R"?"H":"R",true,369);
                int starts=0;foreach(var e in source.Queue)if(e.Type==SignalType.Down)starts++;
                check("orphaned second channel cannot arm voice after "+first,blocked&&starts==1&&source.Captured==0);
            }
        }
        using(var source=new MouseSource(true,false)){
            bool down=!source.HookEdge(true,100);
            source.RawEdge(true,102);source.RawEdge(false,155);
            bool up=!source.HookEdge(false,160);
            check("declined down keeps its matching hook up after raw release",down&&up&&source.Captured==0);
        }
    }
}
// Isolate the production release path from mouse hooks, the desktop and personal settings.
internal sealed partial class Controller {
    internal Controller(Capture local,Output simulated){
        cfg=new Settings();panel=local;output=simulated;gesture=new Gesture(this);
    }
}
internal partial class Tests:IEffects {
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr SendMessage(IntPtr w,int m,IntPtr a,IntPtr b);
    static int pass,fail,extra;static readonly List<string> log=new List<string>();
    static void Log(string text){Console.WriteLine(text);log.Add(text);}
    // Real local, non-visible Win32 EDIT receiver. No system-wide input or external window is used.
    LocalEdit sink;int pressed,released,pairs; long time,releaseAt=-1; bool held,paused,sleep;Point p;Gesture g;Target f;
    public bool Begin(Stroke s){Require(!held,"double ownership");pressed++;held=true;return true;}
    public void End(bool normal){Require(held,"orphan keyup");released++;held=false;releaseAt=time;}
    public void Click(Stroke s){SendMessage(sink.Handle,0x207,(IntPtr)16,IntPtr.Zero);SendMessage(sink.Handle,0x208,IntPtr.Zero,IntPtr.Zero);}
    public void Return(Stroke s,long id,long at){Require(id==g.Ticket&&!held&&s.SameEditor(f),"stale Enter");SendMessage(sink.Handle,0x100,(IntPtr)13,(IntPtr)1);SendMessage(sink.Handle,0x101,(IntPtr)13,(IntPtr)unchecked((int)0xc0000001));pairs++;g.Report.Finish(DoubleReport.Sent(s,f));}
    public void Invalidate(){}
    static void Require(bool ok,string why){if(!ok)throw new Exception(why);}
    static void Check(string name,bool ok){if(!ok){fail++;Log("FAIL  "+name);}else{extra++;Log("PASS  "+name);}}
    static bool Flag(Map d,string k,bool fallback){return d.ContainsKey(k)?(bool)d[k]:fallback;}
    static int Num(object n){return Convert.ToInt32(n);}
    void Advance(long to){
        Require(to>=time,"non-monotonic");
        while(time<to){
            time=Math.Min(to,time+5);
            if(g.NeedsTarget(time))g.Tick(time,p,f);else if(!g.Speaking)g.Move(p);
        }
    }
    void Start(Map cfg){sink=new LocalEdit();var _=sink.Handle;
        bool password=Flag(cfg,"password",false);g=new Gesture(this){AllowDouble=Flag(cfg,"doubleEnabled",true)};
        f=new Target{Id="editor-A",Window=(IntPtr)1,Focus=(IntPtr)2,Hit=(IntPtr)2,Pid=9,Layout=123,
            Selection=Flag(cfg,"selection",false)||Flag(cfg,"unknownSelection",false),
            Compose=Flag(cfg,"composing",false),UnknownComposition=Flag(cfg,"unknownComposition",false),
            Valid=!password,Voice=!password,OverEditor=Flag(cfg,"overEditor",true),Edit=Flag(cfg,"editable",true),Busy=Flag(cfg,"physicalAlt",false)};}
    void Run(Map data,Map defs){var init=data.ContainsKey("initial")?(Map)data["initial"]:new Map();Start(init);
        g.Hold=Num(defs["holdMs"]);g.DoubleMs=Num(defs["doubleMs"]);
        foreach(object[] ev in (object[])data["events"]){Advance(Num(ev[0]));string type=(string)ev[1];object arg=ev.Length>2?ev[2]:null;int dev=arg as string=="?"?0:arg as string=="B"?2:1;
            switch(type){case "D":if(!paused&&!sleep)g.Down(time,p,dev,f.Copy(),10);break;
            case "U":g.Up(time,p,dev,f.Copy());break;
            case "move":p.X+=Num(arg);g.Move(p);break;
            case "selection":f.Selection=(bool)arg||Flag(init,"unknownSelection",false);break;
            case "composition":f.Compose=(bool)arg;if(f.Compose)f.ImeRevision++;break;
            case "interrupt":g.Interfere();break;
            case "focus":f.Id=(string)arg;f.Revision++;g.Reset();break;
            case "pause":paused=true;g.Reset();break;case "sleep":sleep=true;g.Reset();break;case "wake":sleep=false;g.Reset();break;
            case "detach":g.Detach(dev);break;
            case "injected":case "otherSource":break; // Router drops marked input; Raw never drives Gesture.
            default:throw new Exception("unknown event "+type);}}
        Advance(time+1000);object[] counts=(object[])data["counts"];
        Require(pressed==Num(counts[0])&&released==Num(counts[1])&&pairs==Num(counts[2])&&sink.Returns==pairs,"counts "+pressed+"/"+released+"/"+pairs+" received="+sink.Returns);
        Require(!held&&!g.Pending&&!g.Speaking,"not idle");Require(sink.Downs==sink.Ups,"partial click");
        if(data.ContainsKey("nativeClicks"))Require(sink.Ups==Num(data["nativeClicks"]),"native clicks "+sink.Ups);
        if(data.ContainsKey("notReleasedBeforeMs"))Require(releaseAt>=Num(data["notReleasedBeforeMs"]),"early release");
        if(data.ContainsKey("releasedByMs"))Require(releaseAt>=0&&releaseAt<=Num(data["releasedByMs"]),"late release");}
    static Signal Sig(SignalType t,long at,int dev){return new Signal{Type=t,At=at,Device=dev};}
    static void CheckOrderedPress(bool passthrough,SignalType interruption){
        var t=new Tests();t.Start(new Map());
        try{
            var batch=new Matcher();
            batch.Add(new Signal{Type=SignalType.Down,Device=passthrough?5:0,Passthrough=passthrough});
            batch.Add(new Signal{Type=interruption,Point=new Point(30,0),At=9});
            if(!passthrough){
                Check("motion waits behind unidentified press "+interruption,batch.Next(9,false)==null);
                batch.Add(Sig(SignalType.RawDown,18,5));
            }
            batch.Add(Sig(SignalType.Move,70,0));
            var down=batch.Next(70,false);
            t.g.Down(down.At,down.Point,down.Device,t.f.Copy(),10,down.Passthrough);
            var mid=batch.Next(70,false);
            if(mid.Type==SignalType.Move)t.g.Move(mid.Point);else t.g.Interfere();
            t.g.Move(batch.Next(70,false).Point);
            t.Advance(210);t.g.Up(210,t.p,5,t.f.Copy());
            Check("ordered batch "+interruption+" passthrough="+passthrough,
                down.Type==SignalType.Down&&down.Device==5&&mid.Type==interruption&&!batch.Pending&&
                !t.g.Pending&&t.pressed==0&&t.released==0&&t.pairs==0&&t.sink.Downs==0);
        }finally{t.sink.Dispose();}
    }
    static void CheckMiddleProtection(){
        foreach(bool utility in new[]{false,true}){
            Check("guard takes priority over passthrough utility="+utility,
                !MiddleProtection.UsePassthrough(utility,true,3)&&
                MiddleProtection.UsePassthrough(utility,false,3)==utility&&
                !MiddleProtection.UsePassthrough(utility,false,4));
            foreach(int hold in Settings.Holds){
                var guard=new MiddleProtection();
                guard.Begin(500);
                bool early=guard.BlockInjected(true,501)&&guard.BlockInjected(false,502);
                bool live=guard.BlockInjected(true,500+hold)&&guard.BlockInjected(false,502+hold);
                guard.End(1000,hold,utility);
                bool tail=guard.BlockInjected(true,1030)&&guard.BlockInjected(false,1031);
                bool straddle=guard.BlockInjected(true,1099)&&guard.BlockInjected(false,1120);
                bool later=!guard.BlockInjected(true,1121)&&!guard.BlockInjected(false,1122);
                Check("injected middle filtered until release + 100 ms utility="+utility+" hold="+hold,
                    early&&live&&tail&&straddle&&later&&guard.InTail(1099)&&!guard.InTail(1100));
                guard.Begin(2000);guard.End(2000+hold,hold,utility);
                Check("tail expiry boundary utility="+utility+" hold="+hold,
                    !guard.BlockInjected(true,2100+hold)&&!guard.BlockInjected(false,2101+hold));
            }
        }
        var middle=new MiddleProtection();
        bool outside=!middle.BlockInjected(true,1);
        middle.Begin(2);
        Check("pass an injected up whose down was already delivered",outside&&!middle.BlockInjected(false,3));
        middle.Begin(4);middle.End(120,180,false);
        Check("short standard click has no injected tail",!middle.BlockInjected(true,121)&&!middle.BlockInjected(false,122));
        middle.Begin(150);middle.End(160,180,true);
        Check("duplicate tool replay after short click blocked",!middle.InTail(175)&&middle.BlockInjected(true,175)&&middle.BlockInjected(false,176));
        middle.Begin(300);
        bool injected=middle.BlockInjected(true,310);middle.Cancel();middle.CancelledUp(320);
        Check("reset completes swallowed pair and allows next click",
            injected&&middle.BlockInjected(false,420)&&!middle.BlockInjected(true,421)&&!middle.BlockInjected(false,422));
        foreach(bool raw in new[]{false,true}){
            middle.Begin(500,raw);middle.End(520,180,true,raw);
            Check("swallow only the missing channel of a completed tap "+raw,
                !middle.LateDown(raw,521)&&middle.LateDown(!raw,725)&&!middle.LateDown(!raw,726));
        }
        middle.Begin(800,false,0xfffffff0);middle.End(840,180,true);
        Check("late native down paired across boot clock rollover",middle.LateDown(true,1700,3));
        middle.Begin(1800,true,150);middle.End(1820,180,true,true);
        Check("unrelated later native stamp is not an echo",!middle.LateDown(false,2200,550));
        Check("event time rollover, unknown, future and stale",
            MiddleProtection.EventTime(1000,0xfffffff0,20)==964&&MiddleProtection.EventTime(1000,0,140)==1000&&
            MiddleProtection.EventTime(1000,144,140)==1000&&MiddleProtection.EventTime(1000,1,600)==649);
    }
    static void Extra(string dir){
        MouseSource.CheckRoutes(Check);
        CheckDoubleClick();
        CheckMiddleProtection();
        Check("missing IME context or failed length query is unknown",Access.Composition(IntPtr.Zero)==null&&
            Access.CompositionLength(-1)==null&&Access.CompositionLength(-2)==null&&
            Access.CompositionLength(0)==false&&Access.CompositionLength(2)==true);
        var unknownIme=new Tests();unknownIme.Start(new Map());
        try{
            unknownIme.f.UnknownComposition=true;
            foreach(int ms in new[]{0,120}){
                unknownIme.Advance(ms);unknownIme.g.Down(ms,unknownIme.p,1,unknownIme.f.Copy(),10);
                unknownIme.Advance(ms+50);unknownIme.g.Up(ms+50,unknownIme.p,1,unknownIme.f.Copy());
            }
            unknownIme.Advance(600);unknownIme.g.Down(600,unknownIme.p,1,unknownIme.f.Copy(),10);
            unknownIme.Advance(900);unknownIme.g.Up(900,unknownIme.p,1,unknownIme.f.Copy());
            Check("unknown composition alone allows one Enter and preserves dictation",
                unknownIme.pairs==1&&unknownIme.sink.Downs==0&&unknownIme.sink.Ups==0&&unknownIme.pressed==1&&unknownIme.released==1);
        }finally{unknownIme.sink.Dispose();}
        var duplicate=new Tests();duplicate.Start(new Map());
        try{
            duplicate.g.Down(0,duplicate.p,3,duplicate.f.Copy(),10);
            duplicate.Advance(55);duplicate.g.Up(55,duplicate.p,3,duplicate.f.Copy());
            duplicate.Advance(80);duplicate.g.Injected();
            duplicate.Advance(190);duplicate.g.Down(190,duplicate.p,3,duplicate.f.Copy(),10);
            duplicate.Advance(210);duplicate.g.Up(210,duplicate.p,3,duplicate.f.Copy());
            duplicate.Advance(800);
            Check("injection disarms a pending double beyond raw pairing timeout",duplicate.pairs==0&&!duplicate.g.Pending);
        }finally{duplicate.sink.Dispose();}
        foreach(int lag in new[]{30,35,36,70,120}){
            var timed=new Tests();timed.Start(new Map());
            try{
                timed.g.Down(0,timed.p,3,timed.f.Copy(),10);
                timed.g.DelayedDown(lag);
                bool ambiguous=timed.g.BetweenHoldTimes(180)&&!timed.g.NeedsTarget(180);
                timed.g.ConfirmHeld();timed.g.Tick(180,timed.p,timed.f.Copy());
                timed.g.Up(200,timed.p,3,null,200);
                Check("confirmed physical hold starts on time despite delivery delay "+lag,
                    ambiguous&&timed.pressed==1&&timed.released==1&&timed.sink.Downs==0);
            }finally{timed.sink.Dispose();}
        }
        Check("x64 INPUT / RAWINPUT / header / mouse hook layout",N.Size==40&&Marshal.SizeOf(typeof(N.Raw))==48&&N.HeadSize==24&&Marshal.SizeOf(typeof(N.MouseLL))==32);
        using(var popup=new ContextMenuStrip{Font=new Font("Microsoft YaHei UI",9.5f)}){
            var row=new TrayRow("资源管理器空白区域听写并复制","\uE838","",true){Checked=true};
            var title=new TrayRow("VoiceButton"){State="已启用",Recent="等待操作",Route="纯快捷键 · 右 Alt",Enabled=false};
            popup.Items.Add(title);popup.Items.Add(row);
            foreach(bool dark in new[]{false,true}){
                using(var renderer=new TrayMenu(dark)){
                    renderer.Apply(popup);
                    var handle=popup.Handle;popup.PerformLayout();popup.Size=popup.GetPreferredSize(Size.Empty);
                    using(var bitmap=new Bitmap(popup.Width,popup.Height))popup.DrawToBitmap(bitmap,new Rectangle(Point.Empty,bitmap.Size));
                    Check("tray menu bounds and check state "+(dark?"dark":"light"),row.Checked&&row.Width<=popup.Width&&row.Height>=row.Font.Height&&title.Width<=popup.Width);
                    popup.Renderer=new ToolStripSystemRenderer();
                }
            }
        }
        Check("Pulse root file surface",Probe.PulseSurface("pulse","PulseMainWindow",true,Role.Window));
        Check("Pulse only its own class",!Probe.PulseSurface("pulse","Other",true,Role.Window)&&!Probe.PulseSurface("other","PulseMainWindow",true,Role.Window));
        Check("Pulse preserves editor and child focus",!Probe.PulseSurface("pulse","PulseMainWindow",true,Role.Edit)&&!Probe.PulseSurface("pulse","PulseMainWindow",false,Role.Pane));
        Check("WebView blank document or pane",Probe.WebPanel(Role.Document,false)&&Probe.WebPanel(Role.Pane,false));
        Check("WebView preserves input controls",!Probe.WebPanel(Role.Edit,false)&&!Probe.WebPanel(Role.ComboBox,false)&&!Probe.WebPanel(Role.Document,true));
        var web=new Target{Valid=true,Edit=true,Selection=false,OverEditor=true,Layout=1,Id="same",UnknownComposition=true};
        var otherWeb=web.Copy();
        Probe.SetWebRoute(web,Role.Edit,11);Probe.SetWebRoute(otherWeb,Role.Edit,12);
        Check("WebView no Enter or cross-process match",!web.Shell&&!web.Editor&&!web.Same(otherWeb));
        Check("WebView requires real child",!Probe.WebViewChild(IntPtr.Zero,IntPtr.Zero,11));
        Check("Explorer blank pane inside file view",Probe.FileSurface("CabinetWClass","DirectUIHWND",System.Windows.Automation.ControlType.Pane,true));
        Check("Explorer other pane excluded",!Probe.FileSurface("CabinetWClass","DirectUIHWND",System.Windows.Automation.ControlType.Pane,false));
        Check("Explorer address and rename excluded",!Probe.FileSurface("CabinetWClass","Edit",System.Windows.Automation.ControlType.Edit,true)&&!Probe.FileSurface("CabinetWClass","DirectUIHWND",System.Windows.Automation.ControlType.Edit,true));
        Check("non Explorer window excluded",!Probe.FileSurface("Other","DirectUIHWND",System.Windows.Automation.ControlType.List,true));
        var shell=new Tests();shell.Start(new Map());
        try{
            shell.f.Shell=true;shell.f.Edit=false;shell.f.Selection=true;shell.f.Id="shell-view";
            shell.g.Down(0,shell.p,1,shell.f.Copy(),10);shell.Advance(220);
            bool heldInView=shell.held;
            shell.g.Up(220,shell.p,1,shell.f.Copy());shell.Advance(1000);
            Check("Explorer hold releases once without click or Enter",heldInView&&shell.released==1&&shell.pairs==0&&shell.sink.Downs==0);
        }finally{shell.sink.Dispose();}
        if(!SystemInformation.HighContrast){
            using(var theme=new TrayMenu(Look.Dark)){
                Check("neutral title, window and menu palette",Look.Bg.R==Look.Bg.G&&Look.Bg.G==Look.Bg.B&&theme.Paper==Look.Bg&&theme.Ink==Look.Ink&&theme.Hover==Look.Hover&&theme.Accent==Look.Accent);
                Check("legible primary and editor colors",Math.Abs(Look.Accent.R-Look.OnAccent.R)>160&&Math.Abs(Look.Field.R-Look.Ink.R)>160);
            }
            bool initialDark=Look.Dark;
            try{
                Look.Apply(false);var lightBg=Look.Bg;var lightInk=Look.Ink;
                bool toggled=Look.Apply(true);var darkBg=Look.Bg;var darkInk=Look.Ink;
                Check("dynamic theme refresh updates Look palette",toggled&&Look.Dark&&lightBg.R==243&&darkBg.R==32&&lightInk.R==27&&darkInk.R==245);
            }finally{Look.Apply(initialDark);Look.Refresh();}
        }
        var cachedIcon=Look.AppIcon();
        Check("cached process icon reused",cachedIcon!=null&&cachedIcon.Width>0&&ReferenceEquals(cachedIcon,Look.AppIcon()));
        Check("chord display and empty guard",N.ChordName(new[]{163,32})=="右 Ctrl + 空格"&&N.ChordName(null)=="未配置"&&N.ChordName(new int[0])=="未配置"&&!N.HeldAll(null)&&!N.HeldAll(new int[0]));
        string shortTip=StatusArt.Tooltip("滚轮中键 · 180 ms · 右 Ctrl + 空格");
        string longTip=StatusArt.Tooltip("滚轮中键 · 180 ms · 右 Ctrl + 右 Alt + 右 Shift + 左 Ctrl + 空格");
        Check("tray tooltip full chord and 63-char clamp",shortTip=="VoiceButton · 滚轮中键 · 180 ms · 右 Ctrl + 空格"&&longTip.Length==63&&longTip.EndsWith("…"));
        int ordCalls=0,nameCalls=0;
        var cache=new ProcCache(pid=>{ordCalls++;return pid!=999;},pid=>{nameCalls++;return "app-"+pid;});
        bool ord;string pname;
        cache.Lookup(10,1000,out ord,out pname);cache.Lookup(10,5000,out ord,out pname);
        bool cacheHit=ord&&pname=="app-10"&&ordCalls==1&&nameCalls==1;
        cache.Lookup(10,32000,out ord,out pname);
        bool ttlExpired=ordCalls==2&&nameCalls==2;
        cache.Lookup(999,32000,out ord,out pname);
        bool highPrivShortCircuit=!ord&&pname==""&&nameCalls==2;
        for(int pid=100;pid<180;pid++)cache.Lookup(pid,32000,out ord,out pname);
        Check("process metadata cache hit, TTL, short-circuit and cap",cacheHit&&ttlExpired&&highPrivShortCircuit&&cache.Count<=ProcCache.MaxEntries);
        var cold=new View{Start=5000};
        Check("probe idle poll throttling and wraparound",
            Probe.PollInterval(1000,900,5000,0,cold)==Probe.ActivePollMs&&
            Probe.PollInterval(4000,1000,5000,0,cold)==Probe.IdlePollMs&&
            Probe.PollInterval(4000,1000,5000,6000,cold)==Probe.ActivePollMs&&
            Probe.PollInterval(4000,0,5000,0,cold)==Probe.ActivePollMs&&
            Probe.PollInterval(0x00000100u,0xFFFFFF00u,5000,0,cold)==Probe.ActivePollMs);
        foreach(int cost in new[]{0,20,80,120}){
            var idleView=new View{Start=5000,T=new Target{Valid=true,Voice=true}};
            int wait=Probe.PollInterval(4000,1000,5000+cost,0,idleView);
            bool fresh=wait>=20&&wait<=Probe.ReadyIdleMs;
            for(int age=0;age<800;age++){
                long lastStart=idleView.Start+age/(wait+cost)*(wait+cost);
                fresh&=Rules.Fresh(5000+cost+age,lastStart);
            }
            Check("idle first press stays fresh for 800 phases, provider ms "+cost,fresh);
        }
        bool glyphs=true;
        foreach(var color in new[]{Color.White,Color.Black})
        for(int i=-3;i<10;i++)using(var icon=StatusArt.Glyph(i,color))glyphs&=icon.Width==40&&icon.Height==40;
        Check("light and dark glyphs, 10 frames at 95 ms",glyphs&&StatusArt.Frames.GetLength(0)==10&&StatusArt.FrameMs==95);
        using(var icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath))
            Check("embedded Windows application icon",icon!=null&&icon.Width>0);
        var unknown=new Target{Id="local",Valid=true,Layout=123,Edit=true,OverEditor=true};
        Check("missing selection provider disables Enter",!unknown.Editor);
        Check("tool discovery labels",InputSource.Provider("WeType")==0&&InputSource.Provider("Wispr Flow")==5&&InputSource.Provider("unknown")==-1);
        Check("record sided modifier",Recorder.Physical(18,1L<<24)==165&&Recorder.Physical(17,0)==162&&Recorder.Physical(16,0x360000)==161);
        Shortcut recorded;var rec=new Recorder();
        Check("recorder waits for all ups and ignores repeats",!rec.Edge(163,true,out recorded)&&!rec.Edge(119,true,out recorded)&&!rec.Edge(119,true,out recorded)&&!rec.Edge(119,false,out recorded)&&rec.Edge(163,false,out recorded)&&recorded.ToString()=="右 Ctrl + F8");
        Check("escape cancels recording",new Recorder().Edge(27,true,out recorded)&&recorded==null);
        using(var form=new VoiceSettings(new Routing{Legacy=165},0,()=>{},(c,e)=>false,()=>true,r=>false))
        using(var access=new Permissions(()=>false,()=>true,()=>false,()=>{},()=>{}))
        using(var panel=new Capture(IntPtr.Zero)){
            var boxes=new List<ComboBox>();
            foreach(Control ctrl in form.Controls)if(ctrl is ComboBox)boxes.Add((ComboBox)ctrl);
            Check("offline default key and editor",boxes.Count==3&&boxes[0].SelectedIndex==0&&boxes[2].SelectedItem.ToString()=="右 Alt"&&access.Controls.Count>=10&&panel.Edit.Multiline);
            boxes[0].SelectedIndex=2;boxes[1].SelectedIndex=1;
            Check("no silent fallback for new tool",boxes[2].SelectedIndex==0);
            boxes[0].SelectedIndex=0;
            Check("direct key preserved after tool switch",boxes[2].SelectedItem.ToString()=="右 Alt");
        }
        Routing savedRoutes=null;
        var baseRoutes=new Routing{Legacy=163};
        using(var form=new VoiceSettings(baseRoutes,0x12345678u,()=>{},(c,e)=>false,()=>true,r=>{savedRoutes=r.Copy();return true;})){
            var boxes=new List<ComboBox>();
            foreach(Control ctrl in form.Controls)if(ctrl is ComboBox)boxes.Add((ComboBox)ctrl);
            boxes[0].SelectedIndex=2;
            boxes[1].SelectedIndex=0;form.AdoptProposal();
            boxes[1].SelectedIndex=1;form.AdoptProposal();
            boxes[1].SelectedIndex=2;boxes[2].SelectedIndex=boxes[2].FindStringExact("F8");
            boxes[1].SelectedIndex=0;bool tool0Kept=boxes[2].SelectedItem.ToString()=="右 Alt";
            boxes[1].SelectedIndex=1;bool tool1Kept=boxes[2].SelectedItem.ToString()=="左 Alt";
            boxes[1].SelectedIndex=2;bool tool2Kept=boxes[2].SelectedItem.ToString()=="F8";
            boxes[2].SelectedIndex=0;
            boxes[1].SelectedIndex=1;boxes[1].SelectedIndex=2;
            bool nullNotOverwrite=boxes[2].SelectedItem.ToString()=="F8";
            boxes[0].SelectedIndex=1;
            bool followKept=true;
            if(boxes[1].Items.Count>=2){
                boxes[1].SelectedIndex=0;boxes[2].SelectedIndex=boxes[2].FindStringExact("右 Ctrl");
                boxes[1].SelectedIndex=1;boxes[2].SelectedIndex=boxes[2].FindStringExact("F7");
                boxes[1].SelectedIndex=0;followKept=boxes[2].SelectedItem.ToString()=="右 Ctrl";
            }
            form.RestoreDefault();
            boxes[0].SelectedIndex=2;boxes[0].SelectedIndex=0;
            bool resetKept=boxes[2].SelectedItem.ToString()=="右 Alt";
            bool untouchedBeforeSave=baseRoutes.Resolve(0).Primary==163;
            form.SaveDraft();
            bool committedAll=savedRoutes!=null&&savedRoutes.Resolve(0).Primary==165;
            if(committedAll){
                savedRoutes.Mode=Mapping.Fixed;savedRoutes.Tool=0;committedAll&=savedRoutes.Resolve(0).Primary==165;
                savedRoutes.Tool=1;committedAll&=savedRoutes.Resolve(0).Primary==164;
                savedRoutes.Tool=2;committedAll&=savedRoutes.Resolve(0).Primary==119;
                savedRoutes.Mode=Mapping.Follow;committedAll&=savedRoutes.Resolve(0x12345678u).Primary==163;
            }
            Check("settings draft retained across tools, sources, adopt and reset",tool0Kept&&tool1Kept&&tool2Kept&&nullNotOverwrite&&followKept&&resetKept&&untouchedBeforeSave&&committedAll);
        }
        var d=N.Key(165,true,true);var u=N.Key(165,false,true);
        Check("E0 38 one down + up",d.u.k.scan==0x38&&d.u.k.vk==0&&d.u.k.flags==9&&u.u.k.flags==11&&u.u.k.extra==N.Tag);
        Check("VK_RMENU fallback",N.Key(165,true,false).u.k.vk==165&&N.Key(165,true,false).u.k.flags==1);
        Check("Enter not numpad",N.Key(13,true,false).u.k.flags==0&&N.Key(13,false,false).u.k.flags==2);
        var lalt=N.Key(164,true,true);var lctrl=N.Key(162,true,true);var lshift=N.Key(160,true,true);
        var f8=N.Key(119,true,true);var space=N.Key(32,true,true);var letterA=N.Key(65,true,true);
        Check("non-right keys carry hardware scan codes with vk intact",
            lalt.u.k.vk==164&&lalt.u.k.scan!=0&&lalt.u.k.flags==0&&
            lctrl.u.k.vk==162&&lctrl.u.k.scan!=0&&lctrl.u.k.flags==0&&
            lshift.u.k.vk==160&&lshift.u.k.scan!=0&&lshift.u.k.flags==0&&
            f8.u.k.vk==119&&f8.u.k.scan!=0&&f8.u.k.flags==0&&
            space.u.k.vk==32&&space.u.k.scan!=0&&space.u.k.flags==0&&
            letterA.u.k.vk==65&&letterA.u.k.scan!=0&&letterA.u.k.flags==0);
        Check("mouse tag + side button",N.Mouse(3,true).u.m.extra==N.Tag&&N.Mouse(3,false).u.m.flags==64&&N.Mouse(5,true).u.m.data==2);
        Check("UIA expired / negative",Rules.Fresh(299,0)&&!Rules.Fresh(301,0)&&!Rules.Fresh(1,2));
        Check("ambiguous / conflicting readonly",!Rules.Writable(true,true,false,true,null,null)&&!Rules.Writable(true,true,false,true,false,true)&&!Rules.Writable(true,true,true,true,false,false));
        Check("terminal / credential excluded",Access.Excluded("WindowsTerminal","")&&Access.Excluded("CredentialUIBroker","")&&Access.Excluded("any","ConsoleWindowClass"));
        Check("panel waits beyond previous 600 ms deadline",Capture.DecideStart(850,true,true,false,false)==Capture.Start.Wait);
        Check("panel starts only after local focus",Capture.DecideStart(910,true,true,true,false)==Capture.Start.Press);
        Check("panel rejects late press after release",Capture.DecideStart(80,false,true,true,false)==Capture.Start.Recover);
        Check("panel rejects foreign foreground",Capture.DecideStart(80,true,false,true,false)==Capture.Start.Recover);
        Check("panel waits for composition then offers retry",Capture.DecideStart(100,true,true,true,true)==Capture.Start.Wait&&Capture.DecideStart(1500,true,true,true,true)==Capture.Start.Recover);
        using(var local=new Capture(IntPtr.Zero)){
            int writes=0;var simulated=new Output(new Metrics(),a=>{writes+=a.Length;return (uint)a.Length;});
            using(var ctl=new Controller(local,simulated)){
                ctl.End(true);
                Check("early release keeps panel without output",local.CanRetry&&!local.IsDisposed&&writes==0);
                simulated.Press(Shortcut.Create(165),true);local.Listening();ctl.End(false);
                Check("focus interruption releases key and preserves panel",local.CanRetry&&!simulated.Dirty&&writes==2);
                local.Finish();local.Check();
                Check("focus loss while settling preserves panel",local.CanRetry&&!local.Waiting);
                local.Edit.Text="offline";
                Check("late text stays in manual copy mode",local.Manual&&!local.CanRetry&&local.Edit.TextLength==7&&!local.ClosingNow);
            }
        }
        Check("clipboard delay",Rules.Finish(true,false,699,849,1,1)==Settle.Wait&&Rules.Finish(true,false,649,851,1,1)==Settle.Wait);
        Check("settle uses last edit, release and absolute timeout",Rules.CheckAt(1000,500)==1850&&
            Rules.CheckAt(1000,1500)==2150&&Rules.CheckAt(1000,8500)==9000&&
            Rules.Finish(true,false,670,8200,1,1)==Settle.Manual);
        Check("late text + stable",Rules.Finish(true,false,650,850,1,1)==Settle.Copy);
        Check("empty cancel",Rules.Finish(false,false,9000,8000,1,1)==Settle.Close);
        Check("clipboard collision",Rules.Finish(true,false,1000,900,1,2)==Settle.Manual&&Rules.Finish(true,false,1000,900,0,0)==Settle.Manual);
        Check("marked composition",Rules.Finish(true,true,2000,1200,1,1)==Settle.Wait&&Rules.Finish(true,true,8000,8000,1,1)==Settle.Manual);
        foreach(bool passthrough in new[]{false,true})
            foreach(var interruption in new[]{SignalType.Move,SignalType.Interfered,SignalType.Ime})
                CheckOrderedPress(passthrough,interruption);
        var match=new Matcher();match.Add(Sig(SignalType.RawDown,1,7));match.Add(Sig(SignalType.Down,3,0));Check("raw before hook",match.Next(3,false).Device==7&&!match.Pending);
        match.Add(Sig(SignalType.Up,9,0));match.Add(Sig(SignalType.RawUp,11,7));Check("hook before raw",match.Next(12,false).Device==7);
        match.Add(Sig(SignalType.Down,20,0));Check("raw missing -> no identity",match.Next(25,false)==null&&
            match.Next(20+Matcher.PairMs,false)==null&&match.Next(21+Matcher.PairMs,false).Device==0);
        match.Add(Sig(SignalType.Up,55,0));Check("release does not wait",match.Next(55,true).Device==0);
        match.Add(Sig(SignalType.RawDown,60,7));match.Add(Sig(SignalType.RawDown,61,8));
        Check("unrelated raw packet retained on removal",!match.DeviceRemoved(8));
        match.Add(Sig(SignalType.Down,62,0));
        Check("remaining identity still pairs",match.Next(62,false).Device==7);
        match.Add(Sig(SignalType.Down,63,5));
        Check("removal respects tagged pending edges",!match.DeviceRemoved(8)&&match.DeviceRemoved(5));
        match.Clear();match.Add(Sig(SignalType.Down,64,0));
        Check("unidentified edge cancelled on removal",match.DeviceRemoved(8));match.Clear();
        match.Add(Sig(SignalType.RawDown,75,7));match.Add(Sig(SignalType.RawDown,76,8));match.Add(Sig(SignalType.Down,77,0));Check("ambiguous devices",match.Next(77,false).Device==0);
        match.Clear();
        match.Add(new Signal{Type=SignalType.Down,At=100,Device=5,Passthrough=true});
        var passDown=match.Next(100,false);
        match.Add(new Signal{Type=SignalType.Up,At=150,Device=5,Passthrough=true});
        var passUp=match.Next(150,false);
        Check("passthrough matcher dequeues device-tagged signals immediately",
            passDown!=null&&passDown.Device==5&&passDown.Passthrough&&
            passUp!=null&&passUp.Device==5&&passUp.Passthrough&&!match.Pending);
        Check("gesture app matching and snapshot layout",
            Marshal.SizeOf(typeof(GestureApps.ProcessEntry))==568&&
            GestureApps.Match("FastGestures")=="FastGestures"&&
            GestureApps.Match("fastgestures.exe")=="FastGestures"&&
            GestureApps.Match("WGestures")=="WGestures"&&
            GestureApps.Match("wgestures2.EXE")=="WGestures"&&
            GestureApps.Match("MouseInc")=="MouseInc"&&
            GestureApps.Match("StrokesPlus")=="StrokesPlus"&&
            GestureApps.Match("StrokesPlus.net.exe")=="StrokesPlus"&&
            GestureApps.Match("explorer")==null&&
            GestureApps.Match("notepad.exe")==null&&
            GestureApps.Match("chrome")==null&&
            GestureApps.Match("FastGesturesHelper")==null&&
            GestureApps.Match("")==null&&
            GestureApps.Match(null)==null);
        var detectedApp=GestureApps.Detect(true);
        Check("gesture app snapshot scan is exception-safe",detectedApp==null||detectedApp.Length>0);
        var dragBeforeHold=new Tests();dragBeforeHold.Start(new Map());
        try{
            dragBeforeHold.g.Down(0,dragBeforeHold.p,1,dragBeforeHold.f.Copy(),10,true);
            dragBeforeHold.Advance(60);
            dragBeforeHold.p=new Point(20,0);dragBeforeHold.g.Move(dragBeforeHold.p);
            dragBeforeHold.Advance(260);
            bool quietAfterDrag=!dragBeforeHold.held&&dragBeforeHold.pressed==0&&!dragBeforeHold.g.Speaking;
            dragBeforeHold.g.Up(260,dragBeforeHold.p,1,dragBeforeHold.f.Copy());
            dragBeforeHold.Advance(1000);
            Check("drag before hold suppresses dictation and click",quietAfterDrag&&dragBeforeHold.pressed==0&&dragBeforeHold.released==0&&dragBeforeHold.pairs==0&&dragBeforeHold.sink.Downs==0&&!dragBeforeHold.g.Pending);
        }finally{dragBeforeHold.sink.Dispose();}
        var loopBeforeHold=new Tests();loopBeforeHold.Start(new Map());
        try{
            loopBeforeHold.g.Down(0,loopBeforeHold.p,1,loopBeforeHold.f.Copy(),10,true);
            loopBeforeHold.Advance(50);
            loopBeforeHold.g.Move(new Point(20,0));loopBeforeHold.g.Move(loopBeforeHold.p);
            loopBeforeHold.Advance(260);
            loopBeforeHold.g.Up(260,loopBeforeHold.p,1,loopBeforeHold.f.Copy());
            loopBeforeHold.Advance(1000);
            Check("closed-loop drag before hold suppresses dictation",loopBeforeHold.pressed==0&&loopBeforeHold.released==0&&loopBeforeHold.pairs==0&&loopBeforeHold.sink.Downs==0);
        }finally{loopBeforeHold.sink.Dispose();}
        var moveWhileSpeaking=new Tests();moveWhileSpeaking.Start(new Map());
        try{
            moveWhileSpeaking.g.Down(0,moveWhileSpeaking.p,1,moveWhileSpeaking.f.Copy(),10,true);
            Check("probe only at hold threshold",!moveWhileSpeaking.g.NeedsTarget(179)&&moveWhileSpeaking.g.NeedsTarget(180));
            moveWhileSpeaking.Advance(200);
            Check("no gesture probe while speaking",moveWhileSpeaking.g.Speaking&&!moveWhileSpeaking.g.NeedsTarget(200));
            bool started=moveWhileSpeaking.held&&moveWhileSpeaking.pressed==1&&moveWhileSpeaking.g.Speaking;
            Check("known unrelated removal preserves hold",!moveWhileSpeaking.g.AffectedByRemoval(2)&&
                moveWhileSpeaking.g.AffectedByRemoval(1)&&moveWhileSpeaking.g.AffectedByRemoval(0));
            moveWhileSpeaking.g.Detach(2);
            moveWhileSpeaking.p=new Point(60,40);moveWhileSpeaking.g.Move(moveWhileSpeaking.p);
            moveWhileSpeaking.Advance(400);
            bool stillSpeaking=moveWhileSpeaking.held&&moveWhileSpeaking.g.Speaking&&moveWhileSpeaking.released==0;
            moveWhileSpeaking.g.Up(400,moveWhileSpeaking.p,1,moveWhileSpeaking.f.Copy());
            moveWhileSpeaking.Advance(1000);
            Check("movement after hold starts does not cancel dictation",started&&stillSpeaking&&moveWhileSpeaking.pressed==1&&moveWhileSpeaking.released==1&&!moveWhileSpeaking.held&&moveWhileSpeaking.sink.Downs==0);
        }finally{moveWhileSpeaking.sink.Dispose();}
        var unknownMouse=new Tests();unknownMouse.Start(new Map());
        try{
            unknownMouse.g.Down(0,unknownMouse.p,0,unknownMouse.f.Copy(),10);
            unknownMouse.Advance(200);unknownMouse.g.Detach(3);
            Check("unknown held device released on removal",!unknownMouse.held&&unknownMouse.released==1&&!unknownMouse.g.Pending);
        }finally{unknownMouse.sink.Dispose();}
        {
            int clickWrites=0;var simulated=new Output(new Metrics(),a=>{clickWrites+=a.Length;return (uint)a.Length;});
            using(var ctl=new Controller(null,simulated)){
                ctl.Click(new Stroke{Passthrough=true});
                Check("passthrough click skips synthetic mouse replay",clickWrites==0);
            }
        }
        foreach(string mode in new[]{"layout changed","unknown layout","selection","ime","shift","expired","off target","unknown device","window switched","cancel after second up","drag out and back","repeat down"}){
            var t=new Tests();t.Start(new Map());try{int device=mode=="unknown device"?0:1;
                t.g.Down(0,t.p,device,t.f.Copy(),10);t.Advance(50);t.g.Up(50,t.p,device,t.f.Copy());t.Advance(140);t.g.Down(140,t.p,device,t.f.Copy(),10);
                if(mode=="drag out and back"){t.g.Move(new Point(15,0));t.g.Move(t.p);}if(mode=="repeat down")t.g.Down(150,t.p,device,t.f.Copy(),10);
                t.Advance(200);t.g.Up(200,t.p,device,t.f.Copy());if(mode=="selection")t.f.Selection=true;if(mode=="ime")t.f.Compose=true;
                if(mode=="layout changed")t.f.Layout=456;if(mode=="unknown layout")t.f.Layout=0;
                if(mode=="shift")t.f.Busy=true;if(mode=="expired")t.f.Valid=false;if(mode=="off target")t.f.OverEditor=false;
                if(mode=="window switched")t.f.Window=(IntPtr)3;if(mode=="cancel after second up")t.g.Reset();
                t.Advance(1500);Check(mode,t.pairs==(mode=="repeat down"?1:0)&&!t.g.Pending);
            }finally{t.sink.Dispose();}}
        foreach(int ms in Settings.Holds){var t=new Tests();t.Start(new Map());t.g.Hold=ms;t.g.Down(0,t.p,3,t.f.Copy(),10);t.Advance(ms-1);bool early=t.held;t.Advance(ms);bool at=t.held;t.Advance(1500);t.g.Up(1500,t.p,3,t.f.Copy());t.g.Up(1501,t.p,3,t.f.Copy());Check("threshold "+ms,!early&&at&&!t.held&&t.pressed==1&&t.released==1&&t.sink.Downs==0);t.sink.Dispose();}
        var tail=new Tests();tail.Start(new Map());tail.g.Down(0,tail.p,1,tail.f.Copy(),10);tail.Advance(660);tail.g.Up(660,tail.p,1,tail.f.Copy());tail.g.Down(675,tail.p,1,tail.f.Copy(),10);tail.g.Up(700,tail.p,1,tail.f.Copy());tail.Advance(1800);Check("tail ghost blocked",tail.sink.Downs==0&&tail.pairs==0);tail.sink.Dispose();
        string file=Path.Combine(dir,"test-"+Guid.NewGuid().ToString("N")+".ini");try{var c=new Settings();bool ok=c.Save(file);c.Hold=350;c.Button=5;c.Key=163;c.Guard=false;c.Double=false;c.Shell=false;c.Scan=false;ok=ok&&c.Save(file);var r=Settings.Load(file);
            if(!ok)Log("Config IO error: "+c.LastSaveError.ToString("X8"));Check("settings replace + reload",ok&&r.Button==5&&r.Hold==350&&r.Key==163&&!r.Double&&!r.Guard&&!r.Shell&&!r.Scan);
            File.WriteAllText(file,"key=163\nscan=0\n");r=Settings.Load(file);
            Check("legacy direct key",r.Routes.Resolve(0).Primary==163&&!r.Scan);
            var route=r.Routes;
            route.Mode=Mapping.Follow;route.Assign(123,Shortcut.Create(163,165,119));
            Check("unassigned and unknown source",route.Resolve(0)==null&&route.Resolve(456)==null);
            var frozen=route.Resolve(123);route.Mode=Mapping.Fixed;route.Tool=3;route.Assign(0,Shortcut.Create(117));
            Check("fixed ignores input source",route.Resolve(123).Primary==117&&route.Resolve(456).Primary==117);
            var draft=route.Copy();draft.Assign(0,Shortcut.Create(120));
            Check("cancel draft",route.Resolve(0).Primary==117);
            ok=r.Save(file);r=Settings.Load(file);
            Check("fixed reload",ok&&r.Routes.Mode==Mapping.Fixed&&r.Routes.Tool==3&&r.Routes.Resolve(0).Primary==117);
            r.Routes.Mode=Mapping.Follow;
            Check("follow reload",r.Routes.Resolve(123).ToString()==frozen.ToString());
            Check("reject unsafe bindings",Shortcut.Create(13)==null&&Shortcut.Create(65)==null&&Shortcut.Create(164,115)==null&&Shortcut.Create(163,13)==null&&Shortcut.Create(165,165)==null);
            var edges=new List<N.INPUT>();var output=new Output(new Metrics(),a=>{edges.AddRange(a);return (uint)a.Length;});
            ok=output.Press(frozen,true);bool activeMatches=output.ActiveChord!=null&&output.ActiveChord.ToString()==frozen.ToString()&&output.Owned==frozen.Primary;
            route.Assign(0,Shortcut.Create(120));
            Check("release frozen chord in reverse with E0 scans",ok&&activeMatches&&!output.Press(frozen,false)&&output.Release()&&output.ActiveChord==null&&output.Release()&&edges.Count==6&&edges[3].u.k.vk==119&&edges[3].u.k.scan!=0&&edges[4].u.k.scan==0x38&&edges[4].u.k.flags==11&&edges[5].u.k.scan==0x1d&&edges[5].u.k.flags==11);
            int calls=0;edges.Clear();
            output=new Output(new Metrics(),a=>{calls++;if(calls==1)return 2U;if(calls==2)return 0U;edges.AddRange(a);return 1U;});
            Check("partial injection rollback and retry",!output.Press(frozen,false)&&output.Dirty&&output.Release()&&!output.Dirty&&edges.Count==2&&edges[0].u.k.vk==165&&edges[1].u.k.vk==163);
            File.WriteAllText(file,"route.direct=163,32\nkey=165\n");r=Settings.Load(file);
            Check("reordered legacy key does not overwrite route.direct",r.Routes.Resolve(0).ToString()=="右 Ctrl + 空格");
            File.WriteAllText(file,"route.direct=bad\nkey=163\n");r=Settings.Load(file);
            Check("invalid route.direct falls back to legacy key",r.Routes.Resolve(0).Primary==163);
            File.WriteAllText(file,"hold=1\nbutton=1\nkey=13\n");r=Settings.Load(file);Check("invalid settings",r.Hold==180&&r.Button==3&&r.Key==165);
        }finally{if(File.Exists(file))File.Delete(file);}
    }
    [STAThread] static int Main(string[] args){Application.EnableVisualStyles();var json=(Map)new JavaScriptSerializer().DeserializeObject(File.ReadAllText(args[0]));
        foreach(Map data in (object[])json["cases"]){Tests t=new Tests();try{t.Run(data,(Map)json["defaults"]);pass++;Log("PASS  "+data["id"]+" "+data["name"]+"   down/up/enter="+t.pressed+"/"+t.released+"/"+t.pairs+" clicks="+t.sink.Ups+" release="+t.releaseAt);}
            catch(Exception ex){fail++;Log("FAIL  "+data["id"]+" "+ex.Message);}finally{if(t.sink!=null)t.sink.Dispose();}}
        int total=((object[])json["cases"]).Length;
        Extra(args[1]);Log("Vectors: "+pass+"/"+total+"; extra: "+extra+" passed; failures: "+fail);File.WriteAllLines(Path.Combine(args[1],"results.txt"),log);return total>=36&&pass==total&&fail==0?0:1;}
}
}
