using System;
using System.Runtime.InteropServices;
using System.Drawing;
using System.Windows.Forms;
namespace VoiceButton {
internal static class Pipeline {
    [STAThread] static void Main(){Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
    if(N.LocalWindow&&Array.IndexOf(Environment.GetCommandLineArgs(),"--external-editor")>=0){ExternalEditor.Run();return;}
    if(Array.IndexOf(Environment.GetCommandLineArgs(),"--origin")>=0){
        using(var f=new Form{Text="VoiceButton · 离线焦点来源"})
        using(var clock=new Timer{Interval=5000}){
            f.Controls.Add(new LocalEdit{Dock=DockStyle.Fill});
            clock.Tick+=(o,e)=>f.Close();clock.Start();Application.Run(f);
        }
        return;
    }
    using(var c=new Controller(true)){c.RunLocal();Application.Run(c);}}
}
// Desktop-only lab. Feed ordered hook/Raw messages after permission checks.
// The production controller runs but all output is redirected to this process's own local edit.
internal sealed partial class Controller {
    readonly System.Windows.Forms.Timer steps=new System.Windows.Forms.Timer{Interval=25};long started;int phase;int voice;int ended;Point center;
    readonly bool auto=Array.IndexOf(Environment.GetCommandLineArgs(),"--auto")>=0;
    int scanDown,scanUp;
    TextBox sibling;string primaryReport;
    int valueStep,initialReturns,afterEdit,afterSibling,ownEvents,siblingEvents,clientEvents;
    N.EventProc valueCounter;IntPtr countHook;
    System.Diagnostics.Process origin;
    uint SimulateKeys(N.INPUT[] events){
        foreach(var input in events){
            if(input.u.k.scan!=0x38)return 0;
            if(input.u.k.flags==9)scanDown++;else if(input.u.k.flags==11)scanUp++;
        }
        return (uint)events.Length;
    }
    void Complete(bool ok,string message){
        CloseExternal();
        if(countHook!=IntPtr.Zero){N.UnhookWinEvent(countHook);countHook=IntPtr.Zero;}
        if(sibling!=null)sibling.Dispose();
        if(origin!=null){if(!origin.HasExited)origin.CloseMainWindow();origin.Dispose();}
        steps.Stop();last=message;paused=true;Apply();
        if(auto){
            N.WriteResult((ok?"PASS ":"FAIL ")+message+" / "+probe.Latest.Why);
            Environment.ExitCode=ok?0:1;Quit();
        }
    }
    public void RunLocal(){source.Enabled=false;diag.Text="VoiceButton  |  本地链路自测";
        if(N.LocalWindow){N.UseTestWindow(diag);probe.Changed();}
        started=N.Now;steps.Tick+=(o,e)=>Simulate();steps.Start();}
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr SendMessage(IntPtr w,int msg,IntPtr a,IntPtr b);
    // Arm the actual asynchronous verification, then deliver a cancellation
    // in the same UI turn, before the timer can observe a returned pointer.
    int CheckCanceledReturns(){
        int canceled=0;
        var target=probe.Current(center,cfg.Key);
        if(!target.Editor||(phase==18?childEditor==null||target.Pid!=childEditor.Id:!diag.Editor.Focused))return 0;
        var first=new Stroke{Point=new Point(center.X-8,center.Y),T=target,Device=6};
        var second=new Stroke{Point=center,T=target,Device=6,First=first};
        foreach(var type in new[]{SignalType.Move,SignalType.Ime,SignalType.Interfered,SignalType.Unidentified,SignalType.EditorChanged}){
            recentUp=N.Now;lastInput=Access.LastInput();
            Return(second,gesture.Ticket,recentUp);
            if(verify==null||lastInput==0)break;
            source.Queue.Enqueue(new Signal{Type=type,Target=target,Generation=source.CurrentGeneration,
                At=recentUp,Point=new Point(center.X+4,center.Y)});
            Drain();
            if(verify!=null)break;
            canceled++;
        }
        return canceled;
    }
    // A real edit notification with no focus change and no OS key injection.
    // Count metadata from the two fixture HWNDs only, independently of the router.
    void BeginValueChecks(string report){
        primaryReport=report;initialReturns=diag.Editor.Returns;
        sibling=new TextBox{Bounds=new Rectangle(2,2,35,20),TabStop=false};
        diag.Controls.Add(sibling);
        IntPtr editor=diag.Editor.Handle,other=sibling.Handle;
        valueCounter=(hook,evt,hwnd,obj,child,tid,stamp)=>{
            if(hwnd==editor){ownEvents++;if(obj==-4&&child==0)clientEvents++;}
            if(hwnd==other&&obj==-4&&child==0)siblingEvents++;
        };
        countHook=N.SetWinEventHook(0x800e,0x800e,IntPtr.Zero,valueCounter,(uint)N.Self,0,0);
        if(countHook==IntPtr.Zero){Complete(false,"offline event counter unavailable");return;}
        phase=17;started=N.Now;
    }
    void ValueChecks(long elapsed){
        int[] due={600,660,705,785,845,1420,1570,1630,1675,1755,1815,2400,2530,2610,2800,2920,3170};
        if(elapsed<due[valueStep])return;
        if(!diag.Editor.Focused||!probe.Current(center,cfg.Key).Editor){Complete(false,"editor not ready at "+valueStep);return;}
        if((valueStep==2||valueStep==8||valueStep==9)&&(!gesture.Pending||gesture.Active)){
            Complete(false,"first click missing at "+valueStep);return;
        }
        if(valueStep==3&&gesture.Pending){Complete(false,"edit left the first click armed");return;}
        if((valueStep==14||valueStep==15)&&!gesture.Speaking){Complete(false,"edit interrupted hold");return;}
        switch(valueStep++){
            case 0:case 3:case 6:case 9:case 12:LocalEdge(true);break;
            case 1:case 4:case 7:case 10:case 15:LocalEdge(false);break;
            case 2:case 13:case 14:diag.Editor.SelectedText="x";break;
            case 5:afterEdit=diag.Editor.Returns;break;
            case 8:sibling.SelectedText="x";break;
            case 11:afterSibling=diag.Editor.Returns;break;
            case 16:
                bool ok=clientEvents>=3&&siblingEvents>0&&afterEdit==initialReturns&&afterSibling==afterEdit+1&&
                    diag.Editor.Returns==afterSibling&&voice==2&&ended==2&&!gesture.Speaking&&!output.Dirty;
                string summary=primaryReport+" same="+(afterEdit-initialReturns)+" other="+(afterSibling-afterEdit)+
                    " valueEvents="+ownEvents+"/"+siblingEvents+" client="+clientEvents+" editHold="+(voice-1)+"/"+(ended-1);
                if(ok)BeginDriverCheck(summary);else Complete(false,summary);
                break;
        }
    }
    void Simulate(){if(diag.IsDisposed||exiting){steps.Stop();return;}long elapsed=N.Now-started;
        if(phase==17){ValueChecks(elapsed);return;}
        if(phase==18){RunExternal(elapsed);return;}
        if(phase==19){RunDriverCheck(elapsed);return;}
        if(phase==0){if(elapsed>3500){Complete(false,"focus timeout");return;}if(elapsed<350||!m.HookOk||!probe.Latest.T.Valid||!diag.Editor.Focused)return;
            paused=false;cfg.Double=true;cfg.Hold=180;cfg.Button=3;Apply();source.Enabled=false;
            center=diag.Editor.PointToScreen(new Point(16,16));if(!probe.Current(center,cfg.Key).Editor){last="测试中止：练习框未获得可编辑焦点";Complete(false,last);return;}phase++;started=N.Now;return;}
        if(phase<9&&!diag.Editor.Focused){last="测试中止：离开练习框";Complete(false,last);return;}
        int[] due={0,10,80,195,260,850,920,1610,2000,2350,3550,3900,4450,4510,4620,4680,5100};if(elapsed<due[phase])return;
        if(phase==9){
            // Single-window mode does not test cross-process panel activation.
            if(N.LocalWindow){phase=12;started=N.Now-due[12]+100;return;}
            if(origin==null){origin=System.Diagnostics.Process.Start(Application.ExecutablePath,"--origin");probe.OfflineChild=origin.Id;probe.Changed();return;}
            var local=probe.Latest.T;
            if(elapsed>5300){Complete(false,"offline foreground timeout");return;}
            if(!local.Valid||local.Pid!=origin.Id||!probe.Matches(local)||elapsed<3100)return;
            started=N.Now-2350;
        }
        if(phase==10&&(!gesture.Speaking||panel==null||!panel.Ready||output.Owned!=165)){
            Complete(false,"panel start: "+last+" down="+scanDown+" up="+scanUp);return;}
        if(phase==11){
            if(panel==null||!panel.Waiting||scanDown!=1||scanUp!=1||diag.Editor.Returns!=1){
                Complete(false,"panel release or first double failed");return;
            }
            probe.OfflineChild=-1;N.SetForegroundWindow(diag.Handle);diag.Activate();diag.Editor.Focus();phase++;return;
        }
        if(phase>=12&&(!diag.Editor.Focused||panel!=null||!N.LocalWindow&&parked==null)){
            Complete(false,"recovery phase="+phase+" focused="+diag.Editor.Focused+" active="+(panel!=null)+" parked="+(parked!=null)+" foreground="+(N.GetForegroundWindow()==diag.Handle)+" last="+last);return;
        }
        if(phase==16){
            int panels=N.LocalWindow?0:1;
            int canceled=CheckCanceledReturns();
            bool ok=diag.Editor.Returns==2&&diag.Editor.Lines.Length==3&&diag.Editor.Downs==1&&diag.Editor.Ups==1&&
                voice==1&&ended==1+panels&&m.Matched==12+2*panels&&scanDown==panels&&scanUp==panels&&!output.Dirty&&canceled==5;
            string report="click="+diag.Editor.Downs+"/"+diag.Editor.Ups+" Enter="+diag.Editor.Returns+
                " holds="+(voice+scanDown)+"/"+ended+" paired="+m.Matched+" E0 38="+scanDown+"/"+scanUp+" canceled="+canceled+"/5";
            if(ok&&N.LocalWindow)BeginValueChecks(report);else Complete(ok,report);
            return;
        }
        bool down=phase>=12?phase%2==0:phase%2==1;LocalEdge(down);phase++;
    }
    void LocalEdge(bool down){
        source.Captured=down?1:0;
        var a=new Signal{Type=down?SignalType.Down:SignalType.Up,Point=center,Generation=source.CurrentGeneration,At=N.Now,Target=probe.Current(center,cfg.Key)};
        if(phase==9){if(a.Target.Pid!=origin.Id){Complete(false,"origin changed");return;}a.Target.Shell=true;}
        var b=new Signal{Type=down?SignalType.RawDown:SignalType.RawUp,Generation=source.CurrentGeneration,At=N.Now,Device=6};
        source.Queue.Enqueue(down?a:b);source.Queue.Enqueue(down?b:a);Drain();}
    bool LocalClick(){if(phase==18)return ReceiveExternal(false);if(diag.IsDisposed||!diag.Editor.Focused)return false;SendMessage(diag.Editor.Handle,0x207,(IntPtr)16,IntPtr.Zero);SendMessage(diag.Editor.Handle,0x208,IntPtr.Zero,IntPtr.Zero);return true;}
    bool LocalEnter(){if(phase==18)return ReceiveExternal(true);if(diag.IsDisposed||!diag.Editor.Focused)return false;N.PostMessage(diag.Editor.Handle,0x100,(IntPtr)13,(IntPtr)1);N.PostMessage(diag.Editor.Handle,0x101,(IntPtr)13,(IntPtr)unchecked((int)0xc0000001));return true;}
}
}
