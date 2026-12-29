using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
namespace VoiceButton {
internal enum SignalType { Down,Up,RawDown,RawUp,Cancel,Interfered,Move,Removed,Ready,Focus,Ime,DelayedDown,Injected,Unidentified,EditorChanged,Unavailable }
internal sealed class Signal {
    public SignalType Type; public int Device,Generation; public Point Point;public Target Target;public long At;public IntPtr Window;public bool Passthrough;
    // At orders deliveries and dispatch checks. NativeAt measures the
    // physical interval even if WM_INPUT spent time in the message queue.
    public long PressedAt=-1,NativeAt=-1;
    public long EventAt{get{return NativeAt<0?At:NativeAt;}}
    public long Duration{get{return PressedAt<0?-1:EventAt<PressedAt?long.MaxValue:EventAt-PressedAt;}}
    public int ConfirmRawUp;
    public bool Timed;
    public BlockedCopy Copy;
    public bool Down{get{return Type==SignalType.Down||Type==SignalType.RawDown;}}
}
// A raw packet identifies a hook edge, or owns the press if the hook never saw it.
internal sealed class Matcher {
    internal const int PairMs=35,ReleaseGraceMs=125;
    readonly List<Signal> raw=new List<Signal>();readonly Queue<Signal> edges=new Queue<Signal>();
    // A raw-first down may be the second press at the double-click limit.
    // Do not restore the first click until its hook has had a chance to arrive.
    public bool Pending{get{return edges.Count!=0||raw.Exists(r=>r.Down);}}
    public void Clear(){raw.Clear();edges.Clear();}
    public bool DeviceRemoved(int device){
        // Keep an unrelated press and its Raw Input identity together. An
        // unidentified edge may belong to the removed mouse, so cancel it.
        raw.RemoveAll(r=>device==0||r.Device==device);
        foreach(var edge in edges){
            if((edge.Type==SignalType.Down||edge.Type==SignalType.Up)&&
               (device==0||edge.Device==0||edge.Device==device))return true;
        }
        return false;
    }
    public void Add(Signal s){if(s.Type==SignalType.RawDown||s.Type==SignalType.RawUp){if(raw.Count<24)raw.Add(s);}else edges.Enqueue(s);}
    static bool Matches(Signal r,Signal e){return r.Down==e.Down&&e.Generation==r.Generation&&
        Math.Abs(e.At-r.At)<=PairMs&&Math.Abs(e.EventAt-r.EventAt)<=PairMs;}
    public Signal Next(long now,bool release){
        for(int i=raw.Count-1;i>=0;i--){
            var packet=raw[i];
            if(!packet.Down){if(now-packet.At>ReleaseGraceMs)raw.RemoveAt(i);continue;}
            if(now-packet.At<=PairMs||edges.Count!=0&&edges.Peek().At-packet.At<=PairMs)continue;
            // No corresponding hook. A different press happened between
            // taps, so discard its identity and any previous candidate.
            raw.RemoveAt(i);
            return new Signal{Type=SignalType.Unidentified,Generation=packet.Generation,At=packet.At};
        }
        // A partial or late copy is an unidentified interruption. Until
        // proven complete it also blocks the delayed send, in FIFO order.
        while(edges.Count!=0&&edges.Peek().Copy!=null){
            var guard=edges.Peek();
            if(!guard.Copy.Confirmed){
                if(!release&&edges.Count==1&&now-guard.At<=PairMs)return null;
                // A hook-only injection still disarms the double, but
                // retains the original short click for native restoration.
                if(!guard.Copy.HasRaw)guard.Type=SignalType.Injected;
                return edges.Dequeue();
            }
            edges.Dequeue();
        }
        if(edges.Count==0)return null;var e=edges.Peek();
        // Motion and interruptions follow the press even while that press
        // awaits a Raw Input identity. They must never consume a raw packet.
        if(e.Device>0||(e.Type!=SignalType.Down&&e.Type!=SignalType.Up))return edges.Dequeue();
        if(e.ConfirmRawUp!=0&&!release){
            // Raw down followed by a hook-only up. A late Raw up can prove
            // the press was long. Never restore a click based on the shorter
            // cross-channel interval, or infer a double from a late identity.
            int i=raw.FindIndex(r=>!r.Down&&r.Device==e.ConfirmRawUp&&r.Generation==e.Generation&&
                r.At>=e.At&&r.At-e.At<=ReleaseGraceMs);
            if(i>=0){
                var r=raw[i];raw.RemoveAt(i);
                if(r.At-e.At<=PairMs)e.Device=r.Device;
                e.At=r.At;e.NativeAt=r.EventAt;
            }else if(edges.Count==1&&now-e.At<ReleaseGraceMs)return null;
            return edges.Dequeue();
        }
        int idx=-1;bool amb=false;
        for(int i=0;i<raw.Count;i++){
            if(!Matches(raw[i],e))continue;
            if(idx<0)idx=i;
            else if(raw[idx].Device!=raw[i].Device)amb=true;
        }
        // A pump just before a valid packet must not expire its hook early.
        // An owned voice key still releases on the first up, without a wait.
        if(idx<0&&now-e.At<=PairMs&&(!release||e.Down))return null;
        if(amb){
            // None of these alternatives can prove identity for a later tap.
            for(int i=raw.Count-1;i>=0;i--)if(Matches(raw[i],e))raw.RemoveAt(i);
        }else if(idx>=0){e.Device=raw[idx].Device;raw.RemoveAt(idx);}
        return edges.Dequeue();
    }
}
// Hook and Raw Input are delivered on the same mouse thread. Only own a
// middle click if its down was accepted. The replay tag is handled upstream.
internal sealed class MiddleProtection {
    const int Tail=100,MissingWindow=250;
    bool held,rawFirst,cancelled;
    bool? injectedDown,missingRaw;
    long began,otherAt,until,physicalUntil,missingUntil,injectedUntil,echoUntil;
    uint downStamp;
    public bool SingleChannel{get{return held&&otherAt<0;}}
    public bool BeforeHold(long now,int hold){return held&&now-began<hold;}
    // Both hook.time and WM_INPUT's message time use the system tick clock.
    // Cap at the age the controller rejects. Preserve a genuine clock
    // rollover and never move an event into the future.
    internal static long EventTime(long now,uint stamp,uint clock){
        int age=unchecked((int)(clock-stamp));
        return stamp==0||age<=0?now:Math.Max(0,now-Math.Min(age,351));
    }
    public void Begin(long now,bool raw=false,uint stamp=0){
        held=true;cancelled=false;began=now;rawFirst=raw;otherAt=-1;missingRaw=null;downStamp=stamp;
    }
    // A late second channel measures the same press. Do not use its delay
    // to turn a tap into a hold, or give a stale edge a new device identity.
    public bool ObserveOther(long now,long at){
        if(!held||otherAt>=0)return false;
        otherAt=at;
        return now-began>1;
    }
    public long End(long now,int hold,bool utility,bool raw=false,long at=-1){
        if(!held)return -1;
        held=false;
        long start=rawFirst==raw||otherAt<0?began:otherAt;
        bool longPress=(at<0?now:at)-began>=hold;
        if(longPress)physicalUntil=now+Tail;
        if(utility||longPress)until=now+Tail;
        // Only an unobserved channel can be reporting a completed tap.
        // A new down on the original channel remains immediately usable.
        if(utility&&otherAt<0)RememberMissing(!rawFirst,now,downStamp,longPress?Tail:MissingWindow);
        return start;
    }
    public void RememberMissing(bool raw,long now,uint stamp,int window=MissingWindow){
        missingRaw=raw;missingUntil=now+window;downStamp=stamp;
    }
    public bool LateDown(bool raw,long now,uint stamp=0){
        if(missingRaw!=raw)return false;
        // Queue timestamps share the boot clock. Compare modulo 2^32,
        // including across rollover. A delayed dispatch can be much older
        // than the down of a genuine new press.
        int delta=unchecked((int)(stamp-downStamp));
        bool sameStamp=stamp!=0&&downStamp!=0&&delta>=-Matcher.PairMs&&delta<=Matcher.PairMs;
        if(now>=missingUntil&&!sameStamp)return false;
        missingRaw=null;return true;
    }
    public bool InTail(long now){return now<physicalUntil;}
    public bool RawEcho(long now){return now<echoUntil;}
    public bool RecentInjection(long now){return injectedDown.HasValue||now<injectedUntil;}
    public bool CopyConfirmed;
    public void Cancel(){
        if(!held)return;
        held=false;cancelled=true;
        if(otherAt<0)RememberMissing(!rawFirst,began,downStamp);
    }
    public void CancelledUp(long now){
        if(!cancelled)return;
        cancelled=false;until=physicalUntil=now+Tail;
    }
    public void NewDown(){cancelled=false;}
    public bool BlockInjected(bool down,long now){
        // Pair even an up outside the tail with the decision on its down.
        bool block=held||cancelled||now<until;
        if(down){
            CopyConfirmed=false;injectedDown=block;injectedUntil=now+MissingWindow;
            if(block&&!held)echoUntil=Math.Min(until,now+Matcher.PairMs);
        }
        else {block=injectedDown??block;injectedDown=null;}
        return block;
    }
    public static bool UsePassthrough(bool utility,bool protect,int button){
        return utility&&button==3&&!protect;
    }
}
// The hook can suppress a utility's injected click and still receive its
// device-less Raw copy. Neither packet identifies a physical press. Match
// only a whole, swallowed pair after both channels saw the real release.
internal sealed class BlockedCopy {
    public int Generation,Device;
    public long Released;
    public Point Position;
    public bool ExpectRaw;
    public uint ReleaseStamp;
    public volatile bool Confirmed;
    int hook;
    volatile int raw;
    uint downStamp,upStamp,tag;
    public bool Started{get{return hook+raw!=0;}}
    public bool HasRaw{get{return raw!=0;}}
    public bool Accept(bool fromRaw,bool down,uint stamp,uint extra,Point point){
        if(ReleaseStamp==0||stamp==0||unchecked(stamp-ReleaseStamp)>Matcher.PairMs||
           !fromRaw&&Position!=point||(fromRaw?raw:hook)!=(down?0:1))return false;
        if(!Started){downStamp=stamp;tag=extra;}
        if(extra!=tag||unchecked(stamp-downStamp)>Matcher.PairMs)return false;
        if(!down&&upStamp==0)upStamp=stamp;
        if(stamp!=(down?downStamp:upStamp))return false;
        if(fromRaw)raw++;else hook++;
        Confirmed=raw==2&&hook==2;
        return true;
    }
}
internal sealed partial class MouseSource:NativeWindow,IDisposable {
    [DllImport("user32.dll")] static extern int GetMessageTime();
    readonly Func<uint> messageTime;
    readonly Func<uint> tickCount=()=>unchecked((uint)Environment.TickCount);
    readonly Func<Point,long,Target> targetAt;
    readonly Func<Point?> cursor;
    static Point? ReadCursor(){Point pt;return N.GetCursorPos(out pt)?pt:(Point?)null;}
    // No UI Automation, process enumeration or cross-thread waiting here.
    Target ReadTarget(Point pt,long now){
        var v=probe.Latest;
        if(!v.T.Valid||!Rules.Fresh(now,v.Start)||!probe.Matches(v.T)||N.Busy(Key)||v.T.Compose){
            if(!Rules.Fresh(now,v.Start))probe.Request();
            return null;
        }
        return v.At(pt);
    }
    public const int Inbox=0x8001;
    public readonly ConcurrentQueue<Signal> Queue=new ConcurrentQueue<Signal>();
    readonly IntPtr owner;readonly Probe probe;readonly Metrics stats;readonly Thread thread;readonly N.Hook callback;readonly N.EventProc changes;
    const uint ValueChange=0x800e; // EVENT_OBJECT_VALUECHANGE
    IntPtr hook,fg,focus,ime,value;public volatile bool Enabled,GestureInput,Protect;public volatile int Button=3,Key=165,Hold=180; int Generation;public int CurrentGeneration{get{return Volatile.Read(ref Generation);}}public volatile int Captured;
    public volatile bool EventsOk;public volatile int Error;
    volatile bool closing;bool gate;int gatedButton;int gateGeneration;bool mouseDown;bool discardOldUp;int oldButton;
    // Watch only the two released presses that could still form a pair.
    // A move out and back between UI timer ticks must invalidate it too.
    struct MotionWatch {
        public Point Origin;public double Limit;public long Until;public int Generation;
        public bool Live(long now,int gen){return Until>0&&now<=Until&&Generation==gen;}
        public bool Crossed(Point pt,long now,int gen){
            if(!Live(now,gen)||Rules.Near(Origin,pt,Limit))return false;
            Until=0;return true;
        }
    }
    MotionWatch heldMotion,recentMotion,priorMotion;
    long gateAt;
    void StartMotion(Point pt,Target f,long at){
        gateAt=at;gateGeneration=CurrentGeneration;
        heldMotion=new MotionWatch{Origin=pt,Limit=probe==null?10:Rules.MotionLimit(f.Window),Generation=gateGeneration,Until=long.MaxValue};
    }
    Target ObserveRelease(Point pt,long now,long at,bool located){
        if(!located||at<gateAt||at-gateAt>=Hold||!heldMotion.Live(now,CurrentGeneration))return new Target();
        priorMotion=recentMotion;recentMotion=heldMotion;
        recentMotion.Until=now+Rules.MaxDoubleMs+Hold+Rules.ReturnTimeoutMs;
        return targetAt(pt,now)??new Target();
    }
    bool WatchingMotion(long now){
        int gen=CurrentGeneration;
        return (gate||rawGate)&&heldMotion.Live(now,gen)||recentMotion.Live(now,gen)||priorMotion.Live(now,gen);
    }
    void ObserveMove(Point pt,long now){
        int gen=CurrentGeneration;
        bool crossed=(gate||rawGate)&&heldMotion.Crossed(pt,now,gen);
        crossed|=recentMotion.Crossed(pt,now,gen);
        crossed|=priorMotion.Crossed(pt,now,gen);
        if(crossed)Send(new Signal{Type=SignalType.Move,Point=pt,At=now,Generation=gen});
    }
    bool rawGate,rawPass,rawNeedsHook;int rawDevice,rawButton;
    readonly MiddleProtection middle=new MiddleProtection();
    long lastHookDown;
    int pairedDevice;
    System.Windows.Forms.Timer releaseTimer;
    long pendingAt=-1,pendingNativeAt;
    public bool AwaitingRelease{get{return Interlocked.Read(ref pendingAt)>=0;}}
    bool passRawSeen,passHookUp;
    uint hookStamp;
    bool Hybrid{get{return GestureInput&&Protect&&Button==3;}}
    BlockedCopy copy;
    void WatchCopy(Target target,int device,bool raw,long now,Point pt){
        if(device>0&&Hybrid&&target.Valid&&target.Hit!=IntPtr.Zero&&(!middle.RecentInjection(now)||middle.CopyConfirmed))
            copy=new BlockedCopy{Generation=gateGeneration,Released=now,Position=pt,Device=device,ExpectRaw=!raw};
    }
    void PhysicalEdge(bool raw,bool middleUp,int device,long now,uint stamp){
        if(copy==null)return;
        if(copy.ReleaseStamp==0&&middleUp&&copy.ExpectRaw==raw&&(!raw||copy.Device==device)&&
           now-copy.Released<=Matcher.PairMs&&stamp!=0)copy.ReleaseStamp=stamp;
        else copy=null;
    }
    bool CopyEdge(bool raw,bool down,long now,uint stamp,uint extra,Point point){
        var c=copy;
        if(c==null)return false;
        bool first=!c.Started;
        if(!Enabled||!Hybrid||gate||rawGate||mouseDown||c.Generation!=CurrentGeneration||
           now<c.Released||now-c.Released>Matcher.PairMs||unchecked(tickCount()-stamp)>Matcher.PairMs||
           !c.Accept(raw,down,stamp,extra,point)){copy=null;return false;}
        if(first)Send(new Signal{Type=SignalType.Unidentified,At=now,Generation=c.Generation,Copy=c});
        if(c.Confirmed){middle.CopyConfirmed=true;copy=null;}
        return true;
    }
    public bool PassMode{get{return stats.RawOk&&MiddleProtection.UsePassthrough(GestureInput,Protect,Button);}}
    public MouseSource(IntPtr owner,Probe probe,Metrics stats){this.owner=owner;this.probe=probe;this.stats=stats;callback=OnMouse;changes=OnEvent;
        targetAt=ReadTarget;cursor=ReadCursor;messageTime=()=>unchecked((uint)GetMessageTime());
        thread=new Thread(Run){Name="VoiceButton.Mouse",IsBackground=true};thread.SetApartmentState(ApartmentState.STA);thread.Start();}
    public void Reset(){Interlocked.Increment(ref Generation);if(Handle!=IntPtr.Zero)N.PostMessage(Handle,0x8004,IntPtr.Zero,IntPtr.Zero);}
    void Send(Signal s){if(closing)return;Queue.Enqueue(s);if(owner!=IntPtr.Zero)N.PostMessage(owner,Inbox,IntPtr.Zero,IntPtr.Zero);}
    void Notify(SignalType type){Send(new Signal{Type=type,Generation=Volatile.Read(ref Generation),At=N.Now});}
    void OnEvent(IntPtr h,uint evt,IntPtr w,int obj,int child,uint tid,uint stamp){
        if(closing)return;
        if(evt==ValueChange){
            // WinEvent supplies object identity only. Never query a value,
            // infer a key, or treat a sibling's update as an edit here.
            var view=probe.Latest;
            if(view.OwnsChange(w,obj,child)&&probe.Matches(view.T))
                Send(new Signal{Type=SignalType.EditorChanged,Target=view.T,Generation=CurrentGeneration,At=N.Now});
            return;
        }
        if(evt==3||evt==0x8005){if(evt==3)probe.ClearIme();probe.Changed();Send(new Signal{Type=SignalType.Focus,Window=N.GetForegroundWindow(),Generation=Volatile.Read(ref Generation),At=N.Now});}
        if(evt>=0x8027&&evt<=0x8029){if(evt!=0x8029)probe.Ime(evt==0x8027);Notify(SignalType.Ime);}
    }
    void Run(){try {
        CreateHandle(new CreateParams{Caption="VoiceButton.Mouse",Parent=(IntPtr)(-3)});
        releaseTimer=new System.Windows.Forms.Timer();
        releaseTimer.Tick+=(o,e)=>FinishPendingRelease();
        stats.RawOk=N.RegisterMouse(Handle);hook=N.SetWindowsHookEx(14,callback,N.GetModuleHandle(null),0);
        if(hook==IntPtr.Zero)Error=Marshal.GetLastWin32Error();stats.HookOk=hook!=IntPtr.Zero;
        fg=N.SetWinEventHook(3,3,IntPtr.Zero,changes,0,0,0);focus=N.SetWinEventHook(0x8005,0x8005,IntPtr.Zero,changes,0,0,0);
        ime=N.SetWinEventHook(0x8027,0x8029,IntPtr.Zero,changes,0,0,0);
        value=N.SetWinEventHook(ValueChange,ValueChange,IntPtr.Zero,changes,0,0,0);
        EventsOk=fg!=IntPtr.Zero&&focus!=IntPtr.Zero&&ime!=IntPtr.Zero&&value!=IntPtr.Zero;
        Notify(SignalType.Ready);if(!closing)Application.Run();
    }catch(Exception){Error=-1;Notify(SignalType.Cancel);}finally{
        Enabled=false;if(releaseTimer!=null)releaseTimer.Dispose();if(hook!=IntPtr.Zero)N.UnhookWindowsHookEx(hook);if(stats.RawOk)N.RegisterMouse(IntPtr.Zero);
        foreach(IntPtr e in new[]{fg,focus,ime,value})if(e!=IntPtr.Zero)N.UnhookWinEvent(e);
        if(Handle!=IntPtr.Zero)DestroyHandle();stats.HookOk=false;stats.RawOk=false;
    }}
    public void Dispose(){Enabled=false;closing=true;IntPtr h=Handle;if(h!=IntPtr.Zero)N.PostMessage(h,0x8002,IntPtr.Zero,IntPtr.Zero);if(thread!=null)thread.Join(750);}
    protected override void WndProc(ref Message m){
        if(m.Msg==0x8002){Application.ExitThread();return;}
        if(m.Msg==0x8004){ResetCapture();return;}
        if(m.Msg==0xfe&&m.WParam.ToInt32()==2){
            int dev=stats.Device(m.LParam);stats.Remove(m.LParam);
            if(rawGate&&dev==rawDevice||gate&&dev==pairedDevice){
                DropCapture();middle.CancelledUp(N.Now);
            }
            Send(new Signal{Type=SignalType.Removed,Device=dev,At=N.Now,Generation=Volatile.Read(ref Generation)});
        }
        if(m.Msg==255){
            N.Raw r;if(N.ReadMouse(m.LParam,out r)&&r.flags!=0)
                RouteRaw(r,N.Now,messageTime==null||(r.flags&0x30)==0?0u:messageTime());
        }
        base.WndProc(ref m);
    }
    void ResetCapture(){
        if(copy!=null&&copy.Generation!=CurrentGeneration)copy=null;
        if((gate||rawGate)&&gateGeneration!=CurrentGeneration)DropCapture();
    }
    void DropCapture(){
        // Reset releases the keyboard immediately. The editor must still
        // never see the up of an already intercepted mouse down.
        if(gate||rawGate&&!rawPass){discardOldUp=true;oldButton=gate?gatedButton:rawButton;}
        CancelPendingRelease();middle.Cancel();
        gate=mouseDown=rawGate=false;pairedDevice=rawButton=rawDevice=Captured=0;
    }
    void CancelPendingRelease(){
        if(pendingAt>=0&&releaseTimer!=null)releaseTimer.Stop();
        pendingAt=-1;
    }
    void FinishPendingRelease(){
        long at=pendingAt;if(at<0)return;
        CancelPendingRelease();
        if(gate&&pairedDevice==0&&gateGeneration==CurrentGeneration)HookUpFromRaw(at,pendingNativeAt);
    }
    void HookUpFromRaw(long now,long at){
        discardOldUp=true;oldButton=gatedButton;
        var pt=cursor();
        ReleaseHook(pt??heldMotion.Origin,now,pairedDevice,at,true,pt.HasValue);
    }
    void OtherDown(long now,long at){
        if(middle.ObserveOther(now,at))
            Send(new Signal{Type=SignalType.DelayedDown,At=now,Generation=gateGeneration});
    }
    long InputTime(long now,uint stamp){
        return stamp==0?now:MiddleProtection.EventTime(now,stamp,tickCount());
    }
    void RouteRaw(N.Raw r,long now,uint stamp=0){
        ResetCapture();
        if((r.flags&0xc00)!=0)stats.RawWheel++;
        if(r.extra==unchecked((uint)N.Tag.ToUInt64()))return;
        if(copy!=null){
            if(r.h.device==IntPtr.Zero&&(r.flags==0x10||r.flags==0x20)&&
               CopyEdge(true,r.flags==0x10,now,stamp,r.extra,Point.Empty)){
                stats.Raw(r.flags==0x10,now,0);return;
            }
            PhysicalEdge(true,r.flags==0x20,stats.Device(r.h.device),now,stamp);
        }
        int btn=Button,mask=1<<(4+(btn-3)*2);
        // Hook delivery of a different physical button/wheel can be
        // consumed by another utility even when Raw Input still sees it.
        if(Enabled&&(r.flags&~(mask*3)&0x0d55)!=0)Notify(SignalType.Interfered);
        if(Enabled&&(r.flags&(mask*3))!=0&&r.h.device==IntPtr.Zero)Notify(SignalType.Unidentified);
        // Some utilities consume the low-level down entirely. Raw Input
        // must still start the gesture once, without disabling filtering.
        bool pass=rawGate?rawPass:PassMode;
        if((r.flags&0x20)!=0)middle.CancelledUp(now);
        if(pass||rawGate||((r.flags&mask)!=0&&Hybrid&&!gate&&!mouseDown)){
            HandleRawPress(r,btn,mask,pass,now,stamp);
            return;
        }
        if((r.flags&(mask*3))==0)return;
        int dev=stats.Device(r.h.device);
        long at=InputTime(now,stamp);
        for(int i=0;i<=1;i++){
            if((r.flags&(mask<<i))==0)continue;
            stats.Raw(i==0,now,dev);
            if(Hybrid&&mouseDown&&!gate){
                if(i==0)passRawSeen=true;
                else {mouseDown=false;passHookUp=true;}
                continue;
            }
            if(gate&&Hybrid&&gatedButton==3){
                if(i==0){
                    CancelPendingRelease();
                    if(pairedDevice!=0&&pairedDevice!=dev){Notify(SignalType.Cancel);continue;}
                    pairedDevice=dev;OtherDown(now,at);
                    if(now-lastHookDown>Matcher.PairMs)continue;
                }
                if(i==1){
                    if(pairedDevice!=0&&dev!=pairedDevice)continue;
                    // A provisional up may be from another mouse. Keep the
                    // press ineligible for speech until it is resolved.
                    if(pairedDevice==0&&middle.BeforeHold(now,Hold)){
                        if(pendingAt<0){
                            pendingAt=now;pendingNativeAt=at;
                            if(releaseTimer!=null){
                                releaseTimer.Interval=Matcher.ReleaseGraceMs;releaseTimer.Start();
                            }
                        }
                    }else HookUpFromRaw(now,at);
                    continue;
                }
            }
            if(dev!=0&&Enabled)Send(new Signal{Type=i==0?SignalType.RawDown:SignalType.RawUp,
                Device=dev,At=now,NativeAt=at,Generation=Volatile.Read(ref Generation)});
        }
    }
    void HandleRawPress(N.Raw r,int btn,int mask,bool pass,long now,uint stamp){
        int dev=stats.Device(r.h.device);
        int activeMask=rawGate?(1<<(4+(rawButton-3)*2)):mask;
        if((r.flags&(activeMask*3))!=0){
            for(int i=0;i<=1;i++){
                if((r.flags&(activeMask<<i))==0)continue;
                stats.Raw(i==0,now,dev);
                if(dev==0)continue;
                if(i==0){
                    if(!Enabled||(!pass&&(middle.InTail(now)||middle.LateDown(true,now,stamp)||middle.RawEcho(now))))continue;
                    if(rawGate){Notify(SignalType.Cancel);continue;}
                    if(!pass)middle.NewDown();
                    var position=cursor();
                    var f=position.HasValue?targetAt(position.Value,now):null;
                    if(f==null){Notify(SignalType.Unavailable);continue;}
                    Point pt=position.Value;
                    long at=InputTime(now,stamp);
                    rawGate=true;rawPass=pass;rawDevice=dev;rawButton=btn;StartMotion(pt,f,at);Captured=1;
                    if(!pass){
                        discardOldUp=passHookUp=false;
                        // Keep the full injection quarantine for a lone
                        // Raw echo, even after a matched device-less copy.
                        rawNeedsHook=middle.RecentInjection(now);
                        if(rawNeedsHook&&!middle.CopyConfirmed)f.OverEditor=false;
                        middle.Begin(at,true,stamp);
                    }
                    Send(new Signal{Type=SignalType.Down,Device=dev,Point=pt,At=now,NativeAt=at,Target=f,Generation=gateGeneration,
                        Timed=stamp!=0&&unchecked(tickCount()-stamp)<=350,Passthrough=pass});
                }else if(rawGate&&dev==rawDevice){
                    if(!pass){discardOldUp=true;oldButton=rawButton;}
                    var position=cursor();
                    ReleaseRaw(position??heldMotion.Origin,now,dev,pass,InputTime(now,stamp),position.HasValue);
                }
            }
        }
    }
    void ReleaseRaw(Point pt,long now,int dev,bool pass,long at,bool located=true){
        int confirm=!pass&&dev==0&&middle.SingleChannel?rawDevice:0;
        int paired=pass||middle.SingleChannel?0:rawDevice;
        bool uncorroborated=!pass&&rawNeedsHook&&middle.SingleChannel;
        long start=pass?gateAt:middle.End(now,Hold,true,dev!=0,at);
        rawGate=false;rawDevice=0;rawButton=0;Captured=0;
        var f=ObserveRelease(pt,now,at,located);
        if(uncorroborated)f.OverEditor=false;
        WatchCopy(f,paired,dev!=0,now,pt);
        Send(new Signal{Type=SignalType.Up,Device=dev,Point=pt,At=now,NativeAt=at,PressedAt=start,ConfirmRawUp=confirm,Generation=gateGeneration,Passthrough=pass,Target=f});
    }
    void ReleaseHook(Point pt,long now,int dev,long at,bool raw=false,bool located=true){
        CancelPendingRelease();
        long start=gatedButton==3?middle.End(now,Hold,GestureInput,raw,at):-1;
        int paired=pairedDevice;
        gate=false;mouseDown=false;Captured=0;pairedDevice=0;
        var f=ObserveRelease(pt,now,at,located);
        WatchCopy(f,paired,raw,now,pt);
        Send(new Signal{Type=SignalType.Up,Device=dev,Point=pt,At=now,NativeAt=at,PressedAt=start<0?gateAt:start,Generation=gateGeneration,Target=f});
    }
    IntPtr Pass(int code,IntPtr w,IntPtr l){return N.CallNextHookEx(hook,code,w,l);}
    IntPtr Block(int code,IntPtr w,IntPtr l){
        // Give an earlier gesture utility its drag stream, while keeping
        // the middle click out of the foreground editor.
        if(GestureInput)Pass(code,w,l);
        return (IntPtr)1;
    }
    bool InjectedMiddle(bool down,long now,uint stamp=0,uint extra=0,Point point=default(Point)){
        bool blocked=middle.BlockInjected(down,now);
        if(blocked&&CopyEdge(false,down,now,stamp,extra,point))return true;
        copy=null;
        if(down&&Enabled&&Hybrid&&!gate)Notify(SignalType.Injected);
        return blocked;
    }
    IntPtr OnMouse(int code,IntPtr w,IntPtr l){
        if(code<0||closing)return Pass(code,w,l);int msg=w.ToInt32();
        long now=N.Now;
        if(msg==0x200&&!WatchingMotion(now)){if(Enabled)probe.WakeIfStale(now);return Pass(code,w,l);}
        try{
            var r=(N.MouseLL)Marshal.PtrToStructure(l,typeof(N.MouseLL));
            if(r.extra==N.Tag){stats.Tagged++;return Pass(code,w,l);}
            int b=N.Button(msg,r.data);if((r.flags&1)!=0){
                if(b==Button||msg==0x20a)stats.Other++;
                if(b==3){
                    ulong extra=r.extra.ToUInt64();
                    uint stamp=r.flags==1&&extra<=UInt32.MaxValue?r.time:0;
                    if(InjectedMiddle(msg==0x207,N.Now,stamp,unchecked((uint)extra),r.pt))return (IntPtr)1;
                }
                return Pass(code,w,l);
            }
            if(msg==0x200){ObserveMove(r.pt,now);return Pass(code,w,l);}
            if(msg==0x20a||msg==0x20e)stats.Wheel++;
            return RouteButton(msg,b,r.pt,N.Now,r.time)?Block(code,w,l):Pass(code,w,l);
        }catch{Notify(SignalType.Cancel);return Pass(code,w,l);}
    }
    // True means the application must not receive this physical edge.
    bool RouteButton(int msg,int b,Point pt,long now,uint stamp=0){
        ResetCapture();
        bool down=msg==0x207||msg==0x20b;
        PhysicalEdge(false,b==3&&!down,0,now,stamp);
        if(b==3&&!down)middle.CancelledUp(now);
        if(b==3&&passHookUp){passHookUp=false;if(!down){stats.Standard(false,now);return false;}}
        if(discardOldUp&&b==oldButton){discardOldUp=false;if(!down){stats.Standard(false,now);return true;}}
        if(PassMode){
            if(gate){gate=false;mouseDown=false;Captured=rawGate?1:0;Notify(SignalType.Cancel);}
            if(b==Button){stats.Standard(down,now);return false;}
        }
        if(b==0||b!=Button&&(!gate||b!=gatedButton)){
            if(Enabled&&(msg==0x201||msg==0x204||msg==0x20a||msg==0x20e||b!=0))Notify(SignalType.Interfered);
            return false;
        }
        stats.Standard(down,now);
        long at=InputTime(now,stamp);
        if(rawGate&&b==rawButton){
            // A raw-only down may be followed by a hook-only up. Release
            // speech immediately. Short taps still need a RawUp match for Enter.
            if(down)OtherDown(now,at);else ReleaseRaw(pt,now,0,false,at);
            return true;
        }
        if(!down&&gate&&b==gatedButton){ReleaseHook(pt,now,0,at);return true;}
        if(!down){
            // A utility can remove the hook down, and WM_INPUT may arrive
            // after this up. Preserve any down we actually passed through.
            bool orphan=Enabled&&Hybrid&&!mouseDown&&targetAt(pt,now)!=null;
            if(Hybrid&&mouseDown&&!passRawSeen)middle.RememberMissing(true,now,hookStamp);
            mouseDown=false;return orphan;
        }
        if(Enabled&&Protect&&b==3&&(middle.InTail(now)||middle.LateDown(false,now,stamp))){
            discardOldUp=true;oldButton=b;return true;
        }
        if(gate){if(b==gatedButton)Notify(SignalType.Cancel);return b==gatedButton;}
        if(mouseDown)return false;
        if(b==3){lastHookDown=now;hookStamp=stamp;passRawSeen=false;middle.NewDown();}
        mouseDown=true;
        if(!Enabled)return false;
        var f=targetAt(pt,now);
        if(f==null){Notify(SignalType.Unavailable);return false;}
        gate=true;gatedButton=b;StartMotion(pt,f,at);Captured=1;
        pairedDevice=0;
        if(Protect&&b==3)middle.Begin(at,false,stamp);
        Send(new Signal{Type=SignalType.Down,Point=pt,At=now,NativeAt=at,Target=f,Generation=gateGeneration,
            Timed=stamp!=0&&unchecked(tickCount()-stamp)<=350});
        return true;
    }
}
}
