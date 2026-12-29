using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
namespace VoiceButton {
internal enum SignalType { Down,Up,RawDown,RawUp,Cancel,Interfered,Move,Removed,Ready,Focus,Ime }
internal sealed class Signal {
    public SignalType Type; public int Device,Generation; public Point Point;public Target Target;public long At;public IntPtr Window;public bool Passthrough;
    public bool Down{get{return Type==SignalType.Down||Type==SignalType.RawDown;}}
}
// Raw packets give identity in standard mode, or drive physical edges directly in passthrough mode.
internal sealed class Matcher {
    readonly List<Signal> raw=new List<Signal>();readonly Queue<Signal> edges=new Queue<Signal>();
    public bool Pending{get{return edges.Count!=0;}}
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
    public Signal Next(long now,bool release){
        for(int i=raw.Count-1;i>=0;i--)if(now-raw[i].At>110)raw.RemoveAt(i);
        if(edges.Count==0)return null;var e=edges.Peek();
        // Motion and interruptions follow the press even while that press
        // awaits a Raw Input identity. They must never consume a raw packet.
        if(e.Device>0||(e.Type!=SignalType.Down&&e.Type!=SignalType.Up))return edges.Dequeue();
        int idx=-1;bool amb=false;for(int i=0;i<raw.Count;i++){var r=raw[i];if(r.Down!=e.Down||Math.Abs(e.At-r.At)>35||e.Generation!=r.Generation)continue;
            if(idx>=0&&raw[idx].Device!=r.Device)amb=true;idx=i;}
        if(idx<0&&now-e.At<28&&(!release||e.Down))return null;
        if(idx>=0){e.Device=amb?0:raw[idx].Device;raw.RemoveAt(idx);}return edges.Dequeue();
    }
}
// Hook and Raw Input are delivered on the same mouse thread. Only own a
// middle click if its down was accepted. The replay tag is handled upstream.
internal sealed class MiddleProtection {
    bool held;
    bool? injectedDown;
    long began,until,physicalUntil;
    public void Begin(long now){held=true;began=now;}
    public void End(long now,int hold,bool utility){
        if(!held)return;
        held=false;
        if(now-began>=hold)physicalUntil=now+100;
        if(utility||now-began>=hold)until=now+100;
    }
    public bool InTail(long now){return now<physicalUntil;}
    public void Clear(){held=false;until=physicalUntil=0;}
    public bool BlockInjected(bool down,long now){
        // Pair even an up outside the tail with the decision on its down.
        bool block=held||now<until;
        if(down)injectedDown=block;
        else {block=injectedDown??block;injectedDown=null;}
        return block;
    }
    public static bool UsePassthrough(bool utility,bool protect,int button){
        return utility&&button==3&&!protect;
    }
    public static bool NeedsRawPress(bool utility,bool protect,int button,bool hookDown,long now,long lastHookDown){
        return utility&&protect&&button==3&&!hookDown&&(lastHookDown<0||now-lastHookDown>35);
    }
}
internal sealed partial class MouseSource:NativeWindow,IDisposable {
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
        var f=v.T.Copy();f.Hit=N.WindowFromPoint(pt);
        f.OverEditor=v.Rect.Contains(pt)&&N.GetAncestor(f.Hit,2)==f.Window;
        return f;
    }
    public const int Inbox=0x8001;
    public readonly ConcurrentQueue<Signal> Queue=new ConcurrentQueue<Signal>();
    readonly IntPtr owner;readonly Probe probe;readonly Metrics stats;readonly Thread thread;readonly N.Hook callback;readonly N.EventProc changes;
    IntPtr hook,fg,focus,ime;public volatile bool Enabled,GestureInput,Protect;public volatile int Button=3,Key=165,Hold=180; int Generation;public int CurrentGeneration{get{return Volatile.Read(ref Generation);}}public volatile int Captured;
    public volatile bool EventsOk;public volatile int Error;
    volatile bool closing;bool gate;int gatedButton;Point origin;bool sentMove;int gateGeneration;bool mouseDown;bool discardOldUp;int oldButton;
    bool rawGate;int rawDevice,rawButton;
    readonly MiddleProtection middle=new MiddleProtection();
    long lastHookDown=-1;
    int pairedDevice;
    public bool PassMode{get{return stats.RawOk&&MiddleProtection.UsePassthrough(GestureInput,Protect,Button);}}
    public MouseSource(IntPtr owner,Probe probe,Metrics stats){this.owner=owner;this.probe=probe;this.stats=stats;callback=OnMouse;changes=OnEvent;
        targetAt=ReadTarget;cursor=ReadCursor;
        thread=new Thread(Run){Name="VoiceButton.Mouse",IsBackground=true};thread.SetApartmentState(ApartmentState.STA);thread.Start();}
    public void Reset(){Interlocked.Increment(ref Generation);if(Handle!=IntPtr.Zero)N.PostMessage(Handle,0x8004,IntPtr.Zero,IntPtr.Zero);}
    void Send(Signal s){if(closing)return;Queue.Enqueue(s);if(owner!=IntPtr.Zero)N.PostMessage(owner,Inbox,IntPtr.Zero,IntPtr.Zero);}
    void Notify(SignalType type){Send(new Signal{Type=type,Generation=Volatile.Read(ref Generation),At=N.Now});}
    void OnEvent(IntPtr h,uint evt,IntPtr w,int obj,int child,uint tid,uint stamp){
        if(closing)return;
        if(evt==3||evt==0x8005){if(evt==3)probe.ClearIme();probe.Changed();Send(new Signal{Type=SignalType.Focus,Window=N.GetForegroundWindow(),Generation=Volatile.Read(ref Generation),At=N.Now});}
        if(evt>=0x8027&&evt<=0x8029){if(evt!=0x8029)probe.Ime(evt==0x8027);Notify(SignalType.Ime);}
    }
    void Run(){try {
        CreateHandle(new CreateParams{Caption="VoiceButton.Mouse",Parent=(IntPtr)(-3)});
        stats.RawOk=N.RegisterMouse(Handle);hook=N.SetWindowsHookEx(14,callback,N.GetModuleHandle(null),0);
        if(hook==IntPtr.Zero)Error=Marshal.GetLastWin32Error();stats.HookOk=hook!=IntPtr.Zero;
        fg=N.SetWinEventHook(3,3,IntPtr.Zero,changes,0,0,0);focus=N.SetWinEventHook(0x8005,0x8005,IntPtr.Zero,changes,0,0,0);
        ime=N.SetWinEventHook(0x8027,0x8029,IntPtr.Zero,changes,0,0,0);EventsOk=fg!=IntPtr.Zero&&focus!=IntPtr.Zero&&ime!=IntPtr.Zero;
        Notify(SignalType.Ready);if(!closing)Application.Run();
    }catch(Exception){Error=-1;Notify(SignalType.Cancel);}finally{
        Enabled=false;if(hook!=IntPtr.Zero)N.UnhookWindowsHookEx(hook);if(stats.RawOk)N.RegisterMouse(IntPtr.Zero);
        foreach(IntPtr e in new[]{fg,focus,ime})if(e!=IntPtr.Zero)N.UnhookWinEvent(e);
        if(Handle!=IntPtr.Zero)DestroyHandle();stats.HookOk=false;stats.RawOk=false;
    }}
    public void Dispose(){Enabled=false;closing=true;IntPtr h=Handle;if(h!=IntPtr.Zero)N.PostMessage(h,0x8002,IntPtr.Zero,IntPtr.Zero);if(thread!=null)thread.Join(750);}
    protected override void WndProc(ref Message m){
        if(m.Msg==0x8002){Application.ExitThread();return;}
        if(m.Msg==0x8004){
            if(gate&&gateGeneration!=CurrentGeneration){discardOldUp=true;oldButton=gatedButton;gate=false;Captured=0;}
            if(rawGate&&gateGeneration!=CurrentGeneration){rawGate=false;rawDevice=0;rawButton=0;Captured=0;}
            if(!gate&&!rawGate){mouseDown=false;pairedDevice=0;middle.Clear();}
            return;
        }
        if(m.Msg==0xfe&&m.WParam.ToInt32()==2){
            int dev=stats.Device(m.LParam);stats.Remove(m.LParam);
            if(rawGate&&dev==rawDevice){rawGate=false;rawDevice=0;rawButton=0;Captured=0;middle.Clear();}
            Send(new Signal{Type=SignalType.Removed,Device=dev,At=N.Now,Generation=Volatile.Read(ref Generation)});
        }
        if(m.Msg==255){
            N.Raw r;if(N.ReadMouse(m.LParam,out r)&&r.flags!=0)RouteRaw(r,N.Now);
        }
        base.WndProc(ref m);
    }
    void RouteRaw(N.Raw r,long now){
        if((r.flags&0xc00)!=0)stats.RawWheel++;
        if(r.extra==unchecked((uint)N.Tag.ToUInt64()))return;
        int btn=Button,mask=1<<(4+(btn-3)*2);
        // Some utilities consume the low-level down entirely. Raw Input
        // must still start the gesture once, without disabling filtering.
        bool pass=PassMode;
        if(pass||rawGate||((r.flags&mask)!=0&&MiddleProtection.NeedsRawPress(
            GestureInput,Protect,btn,gate||mouseDown,now,lastHookDown))){
            HandleRawPress(r,btn,mask,pass,now);
            return;
        }
        if((r.flags&(mask*3))==0)return;
        int dev=stats.Device(r.h.device);
        for(int i=0;i<=1;i++){
            if((r.flags&(mask<<i))==0)continue;
            stats.Raw(i==0,now,dev);
            if(GestureInput&&Protect&&btn==3&&i==1&&!gate)mouseDown=false;
            if(gate&&GestureInput&&Protect&&gatedButton==3&&dev!=0){
                if(i==0){
                    if(pairedDevice!=0&&pairedDevice!=dev){Notify(SignalType.Cancel);continue;}
                    if(now-lastHookDown<=35)pairedDevice=dev;
                }
                // A utility may consume just the up. Never infer the device
                // of a missing down from the up alone.
                if(i==1&&(pairedDevice==0||dev==pairedDevice)){
                    discardOldUp=true;oldButton=gatedButton;
                    ReleaseHook(cursor()??origin,now,pairedDevice);continue;
                }
            }
            if(dev!=0&&Enabled)Send(new Signal{Type=i==0?SignalType.RawDown:SignalType.RawUp,
                Device=dev,At=now,Generation=Volatile.Read(ref Generation)});
        }
    }
    void HandleRawPress(N.Raw r,int btn,int mask,bool pass,long now){
        int dev=stats.Device(r.h.device);
        int activeMask=rawGate?(1<<(4+(rawButton-3)*2)):mask;
        if((r.flags&(activeMask*3))!=0){
            for(int i=0;i<=1;i++){
                if((r.flags&(activeMask<<i))==0)continue;
                stats.Raw(i==0,now,dev);
                if(dev==0)continue;
                if(i==0){
                    if(!Enabled||(!pass&&middle.InTail(now)))continue;
                    if(rawGate){Notify(SignalType.Cancel);continue;}
                    var position=cursor();
                    var f=position.HasValue?targetAt(position.Value,now):null;
                    if(f==null){Notify(SignalType.Interfered);continue;}
                    Point pt=position.Value;
                    rawGate=true;rawDevice=dev;rawButton=btn;origin=pt;sentMove=false;gateGeneration=Volatile.Read(ref Generation);Captured=1;
                    if(!pass)middle.Begin(now);
                    Send(new Signal{Type=SignalType.Down,Device=dev,Point=pt,At=now,Target=f,Generation=gateGeneration,Passthrough=pass});
                }else if(rawGate&&dev==rawDevice){
                    if(!pass){discardOldUp=true;oldButton=rawButton;}
                    ReleaseRaw(cursor()??origin,now,dev,pass);
                }
            }
        }
        int other=r.flags&~(activeMask*3);
        if(dev!=0&&Enabled&&(other&(0x0001|0x0004|0x0010|0x0040|0x0100|0x0c00))!=0)Notify(SignalType.Interfered);
    }
    void ReleaseRaw(Point pt,long now,int dev,bool pass){
        if(!pass)middle.End(now,Hold,true);
        rawGate=false;rawDevice=0;rawButton=0;Captured=0;
        Send(new Signal{Type=SignalType.Up,Device=dev,Point=pt,At=now,Generation=gateGeneration,Passthrough=pass});
    }
    void ReleaseHook(Point pt,long now,int dev){
        if(gatedButton==3)middle.End(now,Hold,GestureInput);
        gate=false;mouseDown=false;Captured=0;pairedDevice=0;
        Send(new Signal{Type=SignalType.Up,Device=dev,Point=pt,At=now,Generation=gateGeneration});
    }
    IntPtr Pass(int code,IntPtr w,IntPtr l){return N.CallNextHookEx(hook,code,w,l);}
    IntPtr Block(int code,IntPtr w,IntPtr l){
        // Give an earlier gesture utility its drag stream, while keeping
        // the middle click out of the foreground editor.
        if(GestureInput)Pass(code,w,l);
        return (IntPtr)1;
    }
    IntPtr OnMouse(int code,IntPtr w,IntPtr l){
        if(code<0||closing)return Pass(code,w,l);int msg=w.ToInt32();
        bool activeGate=gate||rawGate;
        if(msg==0x200&&(!activeGate||sentMove)){if(Enabled)probe.WakeIfStale(N.Now);return Pass(code,w,l);}
        try{
            var r=(N.MouseLL)Marshal.PtrToStructure(l,typeof(N.MouseLL));
            if(r.extra==N.Tag){stats.Tagged++;return Pass(code,w,l);}
            int b=N.Button(msg,r.data);if((r.flags&1)!=0){
                if(b==Button||msg==0x20a)stats.Other++;
                if(b==3&&middle.BlockInjected(msg==0x207,N.Now))return (IntPtr)1;
                return Pass(code,w,l);
            }
            if(msg==0x200){double dx=r.pt.X-(double)origin.X,dy=r.pt.Y-(double)origin.Y;double limit=Math.Max(10,N.GetDpiForWindow(probe.Latest.T.Window)/9.6);if(dx*dx+dy*dy>limit*limit){sentMove=true;Send(new Signal{Type=SignalType.Move,Point=r.pt,At=N.Now,Generation=gateGeneration});}return Pass(code,w,l);}
            if(msg==0x20a||msg==0x20e)stats.Wheel++;
            return RouteButton(msg,b,r.pt,N.Now)?Block(code,w,l):Pass(code,w,l);
        }catch{Notify(SignalType.Cancel);return Pass(code,w,l);}
    }
    // True means the application must not receive this physical edge.
    bool RouteButton(int msg,int b,Point pt,long now){
        bool down=msg==0x207||msg==0x20b;
        if(discardOldUp&&b==oldButton){discardOldUp=false;if(!down)return true;}
        if(PassMode){
            if(gate){gate=false;mouseDown=false;Captured=rawGate?1:0;Notify(SignalType.Cancel);}
            discardOldUp=false;
            if(b==Button){stats.Standard(down,now);return false;}
        }
        if(b==0||b!=Button&&(!gate||b!=gatedButton)){
            if(Enabled&&(msg==0x201||msg==0x204||msg==0x20a||msg==0x20e||b!=0))Notify(SignalType.Interfered);
            return false;
        }
        stats.Standard(down,now);
        if(down&&b==3)lastHookDown=now;
        if(rawGate&&b==rawButton){
            // A raw-only down may be followed by a hook-only up. Release
            // speech immediately. Short taps still need a RawUp match for Enter.
            if(!down)ReleaseRaw(pt,now,0,false);
            return true;
        }
        if(!down&&gate&&b==gatedButton){ReleaseHook(pt,now,0);return true;}
        if(!down){mouseDown=false;return false;}
        if(Enabled&&Protect&&b==3&&middle.InTail(now)){
            discardOldUp=true;oldButton=b;return true;
        }
        if(gate){if(b==gatedButton)Notify(SignalType.Cancel);return b==gatedButton;}
        if(mouseDown)return false;
        mouseDown=true;
        if(!Enabled)return false;
        var f=targetAt(pt,now);
        if(f==null){Notify(SignalType.Interfered);return false;}
        gate=true;gatedButton=b;origin=pt;sentMove=false;gateGeneration=Volatile.Read(ref Generation);Captured=1;
        pairedDevice=0;
        if(Protect&&b==3)middle.Begin(now);
        Send(new Signal{Type=SignalType.Down,Point=pt,At=now,Target=f,Generation=gateGeneration});
        return true;
    }
}
}
