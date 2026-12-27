using System;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;
namespace VoiceButton {
internal sealed class Sink:NativeWindow,IDisposable {
    public Action Inbox,Shutdown,Open; public Action<bool> Power,Session;public bool SessionRegistered;
    public Sink(){CreateHandle(new CreateParams{Caption="VoiceButton.Session",ExStyle=0x80});SessionRegistered=N.WTSRegisterSessionNotification(Handle,0);}
    protected override void WndProc(ref Message m){
        if(m.Msg==MouseSource.Inbox&&Inbox!=null){Inbox();return;}
        if(m.Msg==0x8003&&Open!=null){Open();return;}
        if(m.Msg==0x218&&Power!=null){int code=m.WParam.ToInt32();if(code==4)Power(false);if(code==7||code==18||code==6)Power(true);}
        if(m.Msg==0x2b1&&Session!=null){int s=m.WParam.ToInt32();if(s==7||s==6||s==2||s==4)Session(false);if(s==8||s==5||s==1||s==3)Session(true);}
        if(m.Msg==0x11&&Session!=null)Session(false);
        if(m.Msg==0x16){if(m.WParam!=IntPtr.Zero&&Shutdown!=null)Shutdown();else if(Session!=null)Session(true);}
        base.WndProc(ref m);
    }
    public void Dispose(){if(SessionRegistered)N.WTSUnRegisterSessionNotification(Handle);DestroyHandle();}
}
internal sealed partial class Controller:ApplicationContext,IEffects {
    readonly Settings cfg;readonly Metrics m=new Metrics();readonly Probe probe;readonly Sink sink;readonly Gesture gesture;readonly Matcher matcher=new Matcher();readonly Output output;
    readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer(); MouseSource source;Capture panel;Diagnostics diag;bool paused,locked,asleep,exiting,resetting;
    string last="等待操作"; long lastCheck,releaseRetry,verifyBy,recentUp;uint lastInput;int pass;Stroke verify;long ticket;IntPtr speakingWindow,speakingFocus;
    Shortcut activeChord;
    uint originalLayout,heldLayout;
    IntPtr originalWindow;
    bool testing;
    int CurrentKey {get{var c=cfg.Routes.Resolve(InputSource.Current(N.GetForegroundWindow()));return c==null?0:c.Primary;}}
    bool Online{get{return !paused&&!locked&&!asleep&&!exiting&&m.HookOk;}}
    public Controller(bool diagnostic){
        cfg=Settings.Load(Settings.FileName);paused=diagnostic;output=new Output(m);gesture=new Gesture(this);probe=new Probe();sink=new Sink();sink.Inbox=Drain;sink.Shutdown=Quit;sink.Open=()=>{last="已在运行，沿用本实例";ShowDiag();};
        sink.Power=on=>{asleep=!on;Reset(on?"已唤醒，等待下一次按下":"已挂起",false);};sink.Session=on=>{locked=!on;Reset(on?"会话已恢复":"会话已锁定",false);};
        InitTray();Connect();timer.Interval=120;timer.Tick+=(o,e)=>Pump();timer.Start();if(diagnostic)ShowDiag();
    }
    void Connect(){if(source!=null){Reset("重新连接",false);source.Dispose();}m.HookOk=m.RawOk=false;source=new MouseSource(sink.Handle,probe,m);Apply();}
    void Apply(){gesture.Hold=cfg.Hold;gesture.AllowDouble=cfg.Double;gesture.Guard=cfg.Guard&&cfg.Button==3;gesture.DoubleMs=Math.Min(500,Math.Max(250,(int)N.GetDoubleClickTime()));
        if(source!=null){source.Button=cfg.Button;source.Key=CurrentKey;source.Enabled=Online&&panel==null&&!output.Dirty;}RefreshTray();}
    void Reset(string why,bool restore){if(resetting)return;resetting=true;
        try{testing=false;if(source!=null){source.Enabled=false;source.Reset();}matcher.Clear();verify=null;Dismiss(restore);gesture.Reset();speakingWindow=speakingFocus=IntPtr.Zero;last=why;
            if(!output.Release()){last="按键释放受阻，请手按再松开目标键";releaseRetry=N.Now+150;}
            probe.ClearIme();probe.Changed();Apply();
        }finally{resetting=false;}}
    void Dismiss(bool restore){var old=panel;panel=null;if(old!=null)old.Dismiss(restore);}
    void FinishPanel(string reason){Dismiss(true);last=reason;Apply();probe.Changed();}
    void Drain(){if(source==null||exiting)return;Signal s;
        while(source.Queue.TryDequeue(out s)){
            if(s.Type==SignalType.Ready){Apply();continue;}
            if(s.Generation!=source.CurrentGeneration)continue;
            if(s.Type==SignalType.Removed){if(testing||gesture.Active||matcher.Pending||gesture.Device==s.Device||verify!=null)Reset("设备断开，已重置",false);else matcher.Clear();continue;}
            if(!Online)continue;
            if(s.Type==SignalType.Focus){
                if(panel!=null){if(!panel.Manual&&output.Owned!=0&&!panel.Ready)Reset("已切换窗口",false);continue;}
                if(gesture.Speaking){if(!StillSpeakingHere())Reset("焦点已切换",false);}
                else if(gesture.Pending||matcher.Pending||verify!=null)Reset("焦点切换，已撤销手势",false);continue;}
            if(s.Type==SignalType.Cancel){Reset("重叠按钮已取消",false);continue;}
            if(s.Type==SignalType.Interfered||s.Type==SignalType.Ime){gesture.Interfere();continue;}
            if(s.Type==SignalType.Move){gesture.Move(s.Point);continue;}
            if(s.Type==SignalType.Down){probe.Request();verify=null;}
            if(s.Type==SignalType.Up){recentUp=s.At;lastInput=Access.LastInput();}
            matcher.Add(s);
        }Pump();
    }
    bool StillSpeakingHere(){int pid;return N.GetForegroundWindow()==speakingWindow&&N.Focus(speakingWindow,out pid)==speakingFocus;}
    void Pump(){if(exiting||resetting)return;long now=N.Now;
        if(now>=nextTheme){LoadArt();RefreshTray();}
        if(output.Dirty&&!testing&&!gesture.Speaking&&now>=releaseRetry){releaseRetry=now+200;if(output.Release()){last="按键已释放";Apply();}}
        if(!gesture.Speaking&&!testing)source.Key=CurrentKey;
        if(gesture.Speaking&&(!Online||!N.DefaultDesktop()||panel!=null&&output.Owned!=0&&!panel.Ready))Reset("监听或听写焦点已中断",false);
        if(testing&&(!Online||!N.DefaultDesktop()||N.GetForegroundWindow()!=originalWindow))Reset("本地试说已中断",false);
        if((gesture.Speaking||testing)&&
           (InputSource.Current(originalWindow)!=originalLayout||
            (output.Owned!=0&&InputSource.Current(N.GetForegroundWindow())!=heldLayout)))
            Reset("输入源变化，已取消",false);
        if(Online){Signal s;
            while((s=matcher.Next(now,gesture.Speaking))!=null){
                if(s.Generation!=source.CurrentGeneration)continue;
                if(s.Device>0)m.Matched++;
                if(s.Down){if(now-s.At>350||!probe.Matches(s.Target)||N.Busy(CurrentKey)){Reset("等待过久或焦点变化",false);break;}
                    double dpi=N.GetDpiForWindow(s.Target.Window);gesture.Down(s.At,s.Point,s.Device,s.Target,Math.Max(10,dpi/9.6));}
                else{int id=gesture.Speaking?gesture.Device:s.Device;
                    if(!gesture.Speaking&&id==0&&gesture.Device!=0){gesture.NoDouble();id=gesture.Device;}
                    gesture.Up(s.At,s.Point,id,probe.Current(s.Point,CurrentKey));}
            }
            Point pt;if(N.GetCursorPos(out pt)){
#if LOCAL_PIPELINE
                pt=center;
#endif
                if(gesture.Pending&&!matcher.Pending){var f=probe.Current(pt,CurrentKey);bool before=gesture.Speaking;gesture.Tick(now,pt,f);if(before!=gesture.Speaking)RefreshTray();}
                if(verify!=null)TryReturn(pt,now);
            }else if(gesture.Pending||verify!=null)Reset("桌面不可访问",false);
            if(gesture.Speaking&&panel==null&&(!StillSpeakingHere()||!N.DefaultDesktop()))Reset("离开原输入位置",false);
            if(panel!=null){
                if(gesture.Speaking&&output.Owned==0&&now-panel.ShownAt>=70){
                    // Explorer can take several UI turns to transfer foreground ownership.
                    if(!panel.Ready&&now-panel.ShownAt<600&&source.Captured!=0&&
                       (N.GetForegroundWindow()==panel.Original||N.GetForegroundWindow()==panel.Handle)){
                        timer.Interval=20;return;
                    }
                    heldLayout=InputSource.Current(panel.Handle);
                    if(panel.Ready&&!panel.Edit.Composing&&!Access.Marked(panel.Edit.Handle)&&source.Captured!=0&&output.Begin(activeChord,cfg.Scan)){last="临时听写中";panel.Listening();RefreshTray();}
                    else Reset("听写框未获得焦点或按键被拒绝",true);
                }
                if(panel!=null&&panel.Waiting&&now-lastCheck>=85){lastCheck=now;panel.Check();}
            }
        }
        int ms=matcher.Pending||gesture.Pending||verify!=null?10:panel!=null||output.Dirty?80:175;if(timer.Interval!=ms)timer.Interval=ms;
    }
    public bool Begin(Stroke s){
        if(!Online||panel!=null||source.Captured==0||!probe.Matches(s.T)||N.Busy(CurrentKey)||probe.Composing(s.T.Focus)||!N.DefaultDesktop())return false;
        originalWindow=s.T.Window;
        heldLayout=originalLayout=InputSource.Current(originalWindow);
        if(originalLayout!=s.T.Layout)return false;
        activeChord=cfg.Routes.Resolve(originalLayout);
        if(activeChord==null){last="当前输入源未配置按住说话键";return false;}
        if(cfg.Shell&&s.T.Shell){var c=new Capture(s.T.Window);panel=c;c.Cancel=restore=>Reset("临时听写已取消",restore);c.Result=FinishPanel;
            source.Enabled=false;c.Show();
            if(N.GetForegroundWindow()==c.Original)N.SetForegroundWindow(c.Handle);
            if(N.GetForegroundWindow()==c.Handle)c.Edit.Focus();
            last="准备临时听写";return true;}
        speakingWindow=s.T.Window;speakingFocus=s.T.Focus;
        #if LOCAL_PIPELINE
        voice++;return true;
#else
        if(!output.Begin(activeChord,cfg.Scan)){if(output.Dirty)source.Enabled=false;last="无法按下目标键，错误 "+output.Error;return false;}
        last=activeChord.ToString()+" 已按下";return true;
#endif
    }
    public void End(bool normal){
#if LOCAL_PIPELINE
        ended++;
#endif
        bool down=output.Owned!=0;bool ok=output.Release();speakingWindow=speakingFocus=IntPtr.Zero;
        if(!ok){source.Enabled=false;releaseRetry=N.Now+100;last="释放被拒绝，错误 "+output.Error;Dismiss(false);}
        else if(panel!=null){if(normal&&down&&panel.Ready){last="等待转写";panel.Finish();}else{Dismiss(normal);Apply();}}
        else last=normal?(gesture.Guard?"已释放，已隔离长按与尾随点击":"已释放，长按未补点击"):"已取消";
        RefreshTray();}
    public void Click(Stroke s){Point p;if(!Online||panel!=null||output.Dirty||source.Captured!=0||!N.GetCursorPos(out p))return;
#if LOCAL_PIPELINE
        p=center;
#endif
        if(!s.Near(p))return;
        if(!probe.Matches(s.T)||s.T.Hit==IntPtr.Zero||N.WindowFromPoint(p)!=s.T.Hit||N.Busy(CurrentKey)||N.Now-s.At>900)return;

#if LOCAL_PIPELINE
        last=LocalClick()?
#else
        last=output.Pair(cfg.Button,true)?
#endif
        "已恢复一次原生点击":"点击未成功，错误 "+output.Error;}
    public void Invalidate(){verify=null;}
    public void Return(Stroke s,long id,long at){if(!source.EventsOk||!m.RawOk||source.Captured!=0||s.Device==0||panel!=null)return;
        ticket=id;verify=s;verifyBy=at+175;pass=probe.Request();}
    void TryReturn(Point pt,long now){var s=verify;if(now>verifyBy||now-recentUp>300||source.Captured!=0||ticket!=gesture.Ticket||lastInput==0||Access.LastInput()!=lastInput){verify=null;return;}
        if(probe.Latest.Pass<pass)return;verify=null;var t=probe.Current(pt,CurrentKey);
        if(!cfg.Double||!MouseReady||!EventsReady||!t.Editor||!s.T.Same(t)||!s.Near(pt)||!probe.Matches(t)||N.Busy(CurrentKey)||probe.Composing(t.Focus)||N.Held(cfg.Button==3?4:cfg.Button+1))return;

#if LOCAL_PIPELINE
        last=LocalEnter()?
#else
        last=output.Pair(13,false)?
#endif
        "已发送一次普通 Enter":"回车未成功，错误 "+output.Error;}
    public void Emergency(){if(!exiting){paused=true;Reset("异常已暂停，请重新检测",false);}}
    public void Quit(){if(exiting)return;exiting=true;timer.Stop();Reset("退出",false);source.Dispose();probe.Dispose();if(diag!=null&&!diag.IsDisposed)diag.Close();
        if(settings!=null&&!settings.IsDisposed)settings.Close();if(access!=null&&!access.IsDisposed)access.Close();
        for(int i=0;i<3&&output.Dirty;i++)output.Release();tray.Visible=false;tray.Dispose();menu.Dispose();DisposeArt();sink.Dispose();timer.Dispose();ExitThread();}
}
}
