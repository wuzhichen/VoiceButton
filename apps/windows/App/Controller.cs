using System;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
namespace VoiceButton {
internal sealed class Sink:NativeWindow,IDisposable {
    public Action Inbox,Shutdown,Open,Theme; public Action<bool> Power,Session;public bool SessionRegistered;
    public Sink(){CreateHandle(new CreateParams{Caption="VoiceButton.Session",ExStyle=0x80});SessionRegistered=N.WTSRegisterSessionNotification(Handle,0);}
    protected override void WndProc(ref Message m){
        if(m.Msg==MouseSource.Inbox&&Inbox!=null){Inbox();return;}
        if(m.Msg==0x8003&&Open!=null){Open();return;}
        if(m.Msg==0x8005&&Theme!=null){Theme();return;}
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
    readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer(); MouseSource source;Capture panel,parked;Diagnostics diag;bool paused,locked,asleep,exiting,resetting;
    string last="等待操作",gestureApp=null; long releaseRetry,verifyBy,recentUp;uint lastInput;int pass;Stroke verify;long ticket;IntPtr speakingWindow,speakingFocus;
    Shortcut activeChord;
    uint originalLayout,heldLayout;
    IntPtr originalWindow;
    bool testing,retrying,themeHooked;
    Shortcut CurrentChord {get{return cfg.Routes.Resolve(cfg.Routes.Mode==Mapping.Follow?InputSource.Current(N.GetForegroundWindow()):0);}}
    int CurrentKey {get{var c=CurrentChord;return c==null?0:c.Primary;}}
    bool Online{get{return !paused&&!locked&&!asleep&&!exiting&&m.HookOk;}}
    public Controller(bool diagnostic){
#if LOCAL_PIPELINE
        cfg=new Settings();output=new Output(m,SimulateKeys);
#else
        cfg=Settings.Load(Settings.FileName);output=new Output(m);
#endif
        paused=diagnostic;gesture=new Gesture(this);probe=new Probe();sink=new Sink();sink.Inbox=Drain;sink.Shutdown=Quit;sink.Open=()=>{last="已在运行，沿用本实例";ShowDiag();};
        sink.Theme=()=>{Look.Refresh();LoadArt();RefreshTray();};
        sink.Power=on=>{asleep=!on;Reset(on?"已唤醒，等待下一次按下":"已挂起",false);};sink.Session=on=>{locked=!on;Reset(on?"会话已恢复":"会话已锁定",false);};
        gesture.Report.Show=text=>last=text;
        InitTray();
#if !LOCAL_PIPELINE
        gestureApp=GestureApps.Detect(true);
#endif
        Connect();SystemEvents.UserPreferenceChanged+=OnPreferenceChanged;themeHooked=true;timer.Interval=120;timer.Tick+=(o,e)=>Pump();timer.Start();if(diagnostic)ShowDiag();
    }
    void OnPreferenceChanged(object sender,UserPreferenceChangedEventArgs e){
        if(!exiting&&sink!=null&&sink.Handle!=IntPtr.Zero)N.PostMessage(sink.Handle,0x8005,IntPtr.Zero,IntPtr.Zero);
    }
    void SyncProbe(){if(probe!=null)probe.Suspended=exiting||locked||asleep||(!Online&&probe.Practice==IntPtr.Zero);}
    void Connect(){if(source!=null){Reset("重新连接",false);source.Dispose();}m.HookOk=m.RawOk=false;source=new MouseSource(sink.Handle,probe,m);Apply();}
    void SyncGestureInput(){
#if LOCAL_PIPELINE
        return;
#else
        if(source==null||source.Captured!=0||matcher.Pending||!source.Queue.IsEmpty||gesture.Active||retrying||testing)return;
        bool utility=gestureApp!=null&&cfg.Button==3;
        if(source.GestureInput==utility)return;
        source.GestureInput=utility;
        source.Reset();
        matcher.Clear();
        if(gesture.Pending||verify!=null)Reset(utility?"已检测到 "+gestureApp:"已恢复标准中键模式",false);
#endif
    }
    void RefreshGestureApp(bool force=false){
#if LOCAL_PIPELINE
        return;
#else
        string detected=GestureApps.Detect(force);
        bool changed=detected!=gestureApp;
        gestureApp=detected;
        SyncGestureInput();
        if(changed)RefreshTray();
#endif
    }
    void Apply(){gesture.Hold=cfg.Hold;gesture.AllowDouble=cfg.Double;gesture.Guard=cfg.Guard&&cfg.Button==3;gesture.DoubleMs=Math.Min(Rules.MaxDoubleMs,Math.Max(250,(int)N.GetDoubleClickTime()));
        if(source!=null){source.Button=cfg.Button;source.Key=CurrentKey;source.Protect=gesture.Guard;source.Hold=cfg.Hold;
            source.GestureInput=gestureApp!=null&&cfg.Button==3;source.Enabled=Online&&panel==null&&!output.Dirty;
#if LOCAL_PIPELINE
        source.GestureInput=false;source.Enabled=false;
#endif
}SyncProbe();RefreshTray();}
    void Reset(string why,bool restore){if(resetting)return;resetting=true;
        try{testing=retrying=false;if(source!=null){source.Enabled=false;source.Reset();}matcher.Clear();verify=null;var closing=panel;panel=null;gesture.Reset();speakingWindow=speakingFocus=IntPtr.Zero;last=why;
            if(!output.Release()){last="按键释放受阻，请手按再松开目标键";releaseRetry=N.Now+150;}
            if(parked!=null&&(exiting||locked||asleep)){parked.Dismiss(false);parked=null;}
            if(closing!=null)closing.Dismiss(restore&&!output.Dirty);
            probe.ClearIme();probe.Changed();Apply();
        }finally{resetting=false;}}
    // A failed dictation must not keep the global mouse hook disabled.
    void ParkManual(){
        if(panel==null||!panel.Manual||gesture.Active||retrying||output.Dirty)return;
        parked=panel;panel=null;parked.LeaveForeground();Apply();probe.Changed();
    }
    void CloseCapture(Capture c,bool restore,string reason){
        if(parked==c){parked=null;c.Dismiss(restore);last=reason;}
        else if(panel==c)Reset(reason,restore);
    }
    bool ResumeCapture(Capture c,Shortcut chord){
        if(parked==c&&panel==null&&Online&&!testing&&!gesture.Pending&&!matcher.Pending&&verify==null&&!output.Dirty){
            parked=null;panel=c;activeChord=chord;source.Enabled=false;
        }
        if(panel!=c)return false;
        if(RetryPanel())return true;
        ParkManual();return false;
    }
    void Drain(){if(source==null||exiting)return;Signal s;
        while(source.Queue.TryDequeue(out s)){
            if(s.Type==SignalType.Ready){Apply();continue;}
            if(s.Generation!=source.CurrentGeneration)continue;
            if(s.Type==SignalType.Removed){
                if(retrying||testing||matcher.DeviceRemoved(s.Device)||gesture.AffectedByRemoval(s.Device)||
                   (verify!=null&&(s.Device==0||verify.Device==s.Device)))Reset("设备断开，已重置",false);
                continue;
            }
            if(!Online)continue;
            if(s.Type==SignalType.Focus){
                if(panel!=null){if(output.Owned!=0&&!panel.Ready)InterruptPanel("焦点已切换");continue;}
                if(gesture.Speaking){if(!StillSpeakingHere())Reset("焦点已切换",false);}
                else if(gesture.Pending||matcher.Pending||verify!=null)Reset("焦点切换，已撤销手势",false);continue;}
            if(s.Type==SignalType.Cancel){Reset("重叠按钮已取消",false);continue;}
            // Keep Move/IME/interference in the same FIFO as Down and Up.
            if(s.Type==SignalType.Down){probe.Request();verify=null;}
            if(s.Type==SignalType.Up){recentUp=s.At;lastInput=Access.LastInput();}
            matcher.Add(s);
        }Pump();
    }
    bool RetryPanel(){
        if(panel==null||!panel.CanRetry||!panel.Ready||!panel.RetryHeld||!Online||gesture.Active||
           retrying||testing||output.Dirty||panel.Edit.Composing||Access.Marked(panel.Edit.Handle))return false;
        heldLayout=InputSource.Current(panel.Handle);
        if(heldLayout==0||!panel.Ready||!output.Begin(activeChord,cfg.Scan,true))return false;
        retrying=true;last="临时听写中";RefreshTray();return true;
    }
    void StopPanelRetry(){
        if(!retrying)return;
        retrying=false;End(true);
    }
    void InterruptPanel(string reason){
        if(panel==null||panel.Manual)return;
        // Release immediately, but keep the editor and the original clipboard sequence.
        if(retrying){retrying=false;End(false);}
        else if(gesture.Speaking){source.Reset();matcher.Clear();gesture.Reset();}
        if(panel!=null&&!output.Dirty){panel.Recover(reason);last=reason;}
    }
    bool StillSpeakingHere(){int pid;return N.GetForegroundWindow()==speakingWindow&&N.Focus(speakingWindow,out pid)==speakingFocus;}
    bool Pointer(out Point pt){
#if LOCAL_PIPELINE
        pt=center;return true;
#else
        return N.GetCursorPos(out pt);
#endif
    }
    void Pump(){if(exiting||resetting)return;long now=N.Now;
        gesture.Report.Expire(now);
        // Never scan processes or rebuild tray art ahead of a queued release.
        if(!gesture.Pending&&!matcher.Pending&&verify==null&&!testing&&!retrying&&panel==null&&
           !output.Dirty&&source.Captured==0&&source.Queue.IsEmpty){
            if(now>=nextTheme&&!locked&&!asleep){Look.Refresh();LoadArt();RefreshGestureApp();RefreshTray();}
            else SyncGestureInput();
        }
        if(output.Dirty&&!testing&&!retrying&&!gesture.Speaking&&now>=releaseRetry){releaseRetry=now+200;if(output.Release()){last="按键已释放";Apply();}}
        if(!gesture.Speaking&&!testing&&!retrying)source.Key=CurrentKey;
        if((gesture.Speaking||retrying)&&(!Online||!N.DefaultDesktop()))Reset("监听或桌面已中断",false);
        if(panel!=null&&(gesture.Speaking||retrying)&&output.Owned!=0){
            if(!panel.Ready)InterruptPanel("焦点已切换");
            else if(InputSource.Current(panel.Handle)!=heldLayout)InterruptPanel("输入源已切换");
            else if(retrying&&!panel.RetryHeld)StopPanelRetry();
        }
        if(testing&&(!Online||!N.DefaultDesktop()||N.GetForegroundWindow()!=originalWindow))Reset("本地试说已中断",false);
        if(panel==null&&(gesture.Speaking||testing)&&
           (InputSource.Current(originalWindow)!=originalLayout||
            (output.Owned!=0&&InputSource.Current(N.GetForegroundWindow())!=heldLayout)))
            Reset("输入源变化，已取消",false);
        if(Online){Signal s;
            while((s=matcher.Next(now,gesture.Speaking))!=null){
                if(s.Generation!=source.CurrentGeneration)continue;
                if(s.Type==SignalType.Move){
                    if(verify!=null&&!verify.NearPair(s.Point)){verify=null;gesture.Report.Finish("已移出双击范围");}
                    gesture.Move(s.Point);continue;
                }
                if(s.Type==SignalType.Unidentified){gesture.Report.Interrupted("设备未确认");gesture.NoDouble();continue;}
                if(s.Type==SignalType.Unavailable){
                    gesture.Interfere();
                    if(cfg.Double){
                        var view=probe.Latest;
                        gesture.Report.Unavailable(view.T.Valid&&view.T.Compose&&Rules.Fresh(now,view.Start)&&probe.Matches(view.T));
                    }
                    continue;
                }
                if(s.Type==SignalType.EditorChanged){
                    if(verify!=null&&verify.T.Same(s.Target))verify=null;
                    gesture.EditorChanged(s.Target);continue;
                }
                if(s.Type==SignalType.DelayedDown){gesture.DelayedDown(s.At);continue;}
                if(s.Type==SignalType.Injected){gesture.Injected();continue;}
                if(s.Type==SignalType.Interfered||s.Type==SignalType.Ime){
                    if(s.Type==SignalType.Ime)gesture.Report.Finish("输入法状态变化");
                    gesture.Interfere();continue;}
                if(s.Device>0)m.Matched++;
                if(s.Down){if(now-s.EventAt>350||!probe.Matches(s.Target)||N.Busy(CurrentKey)){Reset("等待过久或焦点变化",false);break;}
                    gesture.Down(s.EventAt,s.Point,s.Device,s.Target,Rules.MotionLimit(s.Target.Window),s.Passthrough,s.Timed);
                    if(s.At>s.EventAt+1)gesture.DelayedDown(s.At);}
                else{int id=gesture.Speaking?gesture.Device:s.Device;
                    // An active hold ends unconditionally. Release before any new probe.
                    gesture.Up(s.At,s.Point,id,gesture.Speaking?null:probe.Current(s.Point,CurrentKey),s.Duration,
                        s.ConfirmRawUp!=0&&source.Captured!=0,s.Target);}
            }
            Point pt;if((gesture.Pending||verify!=null)&&Pointer(out pt)){
                if(gesture.Pending&&!matcher.Pending&&!gesture.Speaking&&!source.AwaitingRelease){
                    // A suppressed hook can hide the button from GetAsyncKeyState.
                    // Use positive evidence only, between the two hold deadlines.
                    if(gesture.BetweenHoldTimes(now)&&N.Held(4))gesture.ConfirmHeld();
                    if(gesture.NeedsTarget(now)){
                        gesture.Tick(now,pt,probe.Current(pt,CurrentKey));
                        if(gesture.Speaking)RefreshTray();
                    }else gesture.Move(pt);
                }
                if(verify!=null)TryReturn(pt,now);
            }else if(gesture.Pending||verify!=null)Reset("桌面不可访问",false);
            if(gesture.Speaking&&panel==null&&(!StillSpeakingHere()||!N.DefaultDesktop()))Reset("离开原输入位置",false);
            if(panel!=null){
                if(gesture.Speaking&&output.Owned==0&&now-panel.ShownAt>=70){
                    // Resolve the chord before Show, then watch the editor's own layout.
                    // Explorer's background layout is no longer the active input source.
                    IntPtr foreground=N.GetForegroundWindow();
                    if(foreground==panel.Handle&&!panel.Edit.Focused)panel.Edit.Focus();
                    bool busy=panel.Edit.Composing||Access.Marked(panel.Edit.Handle)||N.Busy(activeChord.Primary);
                    var decision=Capture.DecideStart(now-panel.ShownAt,source.Captured!=0,
                        foreground==panel.Original||foreground==panel.Handle||foreground==IntPtr.Zero,panel.Ready,busy);
                    if(decision==Capture.Start.Wait){timer.Interval=20;return;}
                    if(decision==Capture.Start.Recover)InterruptPanel(busy?"按键占用或正在组字":"未获得听写焦点");
                    else{
                        heldLayout=InputSource.Current(panel.Handle);
                        if(heldLayout!=0&&panel.Ready&&source.Captured!=0&&output.Begin(activeChord,cfg.Scan)){
                            last="临时听写中";panel.Listening();RefreshTray();
                        }else InterruptPanel("语音快捷键未启动");
                    }
                }
                if(panel!=null&&panel.Waiting)panel.Check();
            }
        }
        ParkManual();
        int ms=matcher.Pending||gesture.Pending||verify!=null?10:panel!=null||output.Dirty?80:175;
        if(panel!=null&&panel.Waiting)ms=panel.WaitInterval(N.Now);
        if(timer.Interval!=ms)timer.Interval=ms;
    }
    public bool Begin(Stroke s){
        if(!Online||panel!=null||source.Captured==0||!probe.Matches(s.T)||N.Busy(CurrentKey)||probe.Composing(s.T.Focus)||!N.DefaultDesktop())return false;
        originalWindow=s.T.Window;
        heldLayout=originalLayout=InputSource.Current(originalWindow);
        if(originalLayout!=s.T.Layout)return false;
        activeChord=cfg.Routes.Resolve(originalLayout);
        if(activeChord==null){last="当前输入源未配置按住说话键";return false;}
        if(cfg.Shell&&s.T.Shell){
            if(parked!=null){
                if(!parked.CanRetry){parked.Activate();last="请先复制或关闭上次听写";return false;}
                parked.Dismiss(false);parked=null;
            }
            Look.Refresh();var c=new Capture(s.T.Window);var chord=activeChord;panel=c;
            c.Retry=()=>ResumeCapture(c,chord);c.StopRetry=StopPanelRetry;
            c.Cancel=restore=>CloseCapture(c,restore,"临时听写已取消");
            c.Result=reason=>CloseCapture(c,true,reason);
            source.Enabled=false;c.Show();
            if(source.Captured!=0&&panel==c)c.ActivateFrom(s.T.Pid);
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
        if(!ok){source.Enabled=false;releaseRetry=N.Now+100;last="释放被拒绝，错误 "+output.Error;if(panel!=null)panel.Recover("按键释放受阻");}
        else if(panel!=null){if(normal&&down&&panel.Ready){last="等待转写";panel.Finish();}else{last=down?"听写已中断":"尚未启动听写";panel.Recover(last);Apply();}}
        else last=normal?(gesture.Guard?"已释放，中键长按保护已开启":"已释放，长按未补点击"):"已取消";
        RefreshTray();}
    public void Click(Stroke s){
        if(s.Passthrough){if(!gesture.Report.Describes(s))last="原生点击已直通";return;}
        Point p;if(!Online||panel!=null||output.Dirty||source.Captured!=0||!Pointer(out p))return;
        if(!s.Near(p))return;
        if(!probe.Matches(s.T)||s.T.Hit==IntPtr.Zero||N.WindowFromPoint(p)!=s.T.Hit||N.Busy(CurrentKey)||N.Now-s.At>900)return;

#if LOCAL_PIPELINE
        bool restored=LocalClick();
#else
        bool restored=output.Pair(cfg.Button,true);
#endif
        if(!restored)last="点击未成功，错误 "+output.Error;
        else if(!gesture.Report.Describes(s))last="已恢复一次原生点击";}
    public void Invalidate(){verify=null;}
    public void Return(Stroke s,long id,long at){if(!source.EventsOk||!m.RawOk||source.Captured!=0||s.Device==0||panel!=null){
            gesture.Report.Finish("监听或设备未确认");return;}
        ticket=id;verify=s;verifyBy=at+175;pass=probe.Request();}
    void TryReturn(Point pt,long now){var s=verify;if(now>verifyBy||now-recentUp>Rules.ReturnTimeoutMs||!s.NearPair(pt)||source.Captured!=0||ticket!=gesture.Ticket||lastInput==0||Access.LastInput()!=lastInput){
            verify=null;gesture.Report.Finish(now>verifyBy||now-recentUp>Rules.ReturnTimeoutMs?"双击复核超时":"输入状态变化");return;}
        if(probe.Latest.Pass<pass)return;verify=null;
        // Current merges the refreshed snapshot with a final live read.
        // Any observed composition or intervening IME change vetoes Enter.
        var t=probe.Current(pt,CurrentKey);
        if(!cfg.Double||!MouseReady||!EventsReady||!s.SameEditor(t)||!s.NearPair(pt)||!probe.Matches(t)||
           N.Busy(CurrentKey)||N.Held(cfg.Button==3?4:cfg.Button+1)||matcher.Pending||!source.Queue.IsEmpty||
           Access.LastInput()!=lastInput||N.Now>verifyBy||t.ImeRevision!=probe.ImeRevision){
            bool imeChanged=t.ImeRevision!=s.T.ImeRevision||t.ImeRevision!=probe.ImeRevision;
            gesture.Report.Finish(DoubleReport.Reason(t)??(imeChanged?"输入法状态变化":"双击复核未通过"));return;}

#if LOCAL_PIPELINE
        last=LocalEnter()?
#else
        last=output.Pair(13,false)?
#endif
        DoubleReport.Sent(s,t):"回车未成功，错误 "+output.Error;
        gesture.Report.Finish(last);}
    public void Emergency(){if(!exiting){paused=true;Reset("异常已暂停，请重新检测",false);}}
    public void Quit(){if(exiting)return;exiting=true;if(themeHooked){SystemEvents.UserPreferenceChanged-=OnPreferenceChanged;themeHooked=false;}timer.Stop();Reset("退出",false);source.Dispose();probe.Dispose();if(diag!=null&&!diag.IsDisposed)diag.Close();
        if(settings!=null&&!settings.IsDisposed)settings.Close();if(access!=null&&!access.IsDisposed)access.Close();
        for(int i=0;i<3&&output.Dirty;i++)output.Release();tray.Visible=false;tray.Dispose();menu.Dispose();if(theme!=null){theme.Dispose();theme=null;}DisposeArt();sink.Dispose();timer.Dispose();ExitThread();}
}
}
