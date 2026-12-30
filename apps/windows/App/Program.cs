using System;
using System.IO;
using System.Drawing;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
[assembly: AssemblyTitle("VoiceButton")]
[assembly: AssemblyDescription("鼠标按住说话 · Windows 托盘版")]
[assembly: AssemblyProduct("VoiceButton")]
[assembly: AssemblyVersion(VoiceButton.Program.Version + ".0")]
[assembly: AssemblyFileVersion(VoiceButton.Program.Version + ".0")]
[assembly: AssemblyInformationalVersion(VoiceButton.Program.Version)]
namespace VoiceButton {
internal static class Program {
    public const string Version="1.1.1";
    [STAThread] static int Main(string[] args){
        bool first;using(var single=new Mutex(true,@"Local\VoiceButton.Win.Session.v1",out first)){
            using(var show=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\VoiceButton.Win.Show.v1")){
                if(!first){show.Set();return 0;}
                Controller app=null;RegisteredWaitHandle waiter=null;
                try{Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
                    Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                    Application.ThreadException+=(o,e)=>{if(app!=null)app.Emergency();};
                    bool diagnostic=Array.IndexOf(args,"--diagnose")>=0||Path.GetFileNameWithoutExtension(Application.ExecutablePath).EndsWith(".diagnose",StringComparison.OrdinalIgnoreCase);
                    app=new Controller(diagnostic);
                    waiter=ThreadPool.RegisterWaitForSingleObject(show,(s,timeout)=>app.RequestShow(),null,Timeout.Infinite,false);
                    if(!diagnostic)app.Welcome();Application.Run(app);return 0;
                }catch(Exception e){MessageBox.Show("启动异常："+e.GetType().Name+"。请退出其他版本再重试。","VoiceButton",MessageBoxButtons.OK,MessageBoxIcon.Warning);return 1;}
                finally{if(waiter!=null)waiter.Unregister(null);if(app!=null)app.Quit();single.ReleaseMutex();}
            }
        }
    }
}
internal sealed partial class Controller {
    NotifyIcon tray;ContextMenuStrip menu;TrayMenu theme;
    void InitTray(){
        LoadArt();pulse.Tick+=(o,e)=>{frame=(frame+1)%StatusArt.Frames.GetLength(0);RefreshTray();};
        menu=new ContextMenuStrip{ShowImageMargin=false,ShowCheckMargin=true,Font=new Font("Microsoft YaHei UI",9.5f)};
        menu.Opening+=(o,e)=>{Rebuild();e.Cancel=false;};menu.Items.Add("VoiceButton");
        tray=new NotifyIcon{Icon=icons[0],Text="VoiceButton",ContextMenuStrip=menu};
#if !OFFLINE_TEST
        tray.Visible=true;
#endif
        tray.MouseClick+=(o,e)=>{if(e.Button==MouseButtons.Left)ShowDiag();};}
    void Toggle(){paused=!paused;Reset(paused?"只观察，不接管按键":"等待操作",false);}
    void EditSetting(Action change){Reset("应用设置",false);change();Apply();last=cfg.Save(Settings.FileName)?"设置已保存":"保存失败："+cfg.LastSaveError.ToString("X8");}
    TrayRow Item(string text,Action action,bool? check=null,string glyph="",string detail=""){
        var i=new TrayRow(text,glyph,detail,check.HasValue){Checked=check==true,Enabled=action!=null};
        if(action!=null)i.Click+=(o,e)=>action();menu.Items.Add(i);return i;
    }
    void Sep(){menu.Items.Add(new ToolStripSeparator());}
    void Choice(string caption,int[] values,int selected,Func<int,string> label,Action<int> set){
        string value=label(selected).Replace("（默认）","");
        var i=Item(caption,()=>{},null,caption=="触发键"?"\uE962":"\uE916",value);
        if(SystemInformation.HighContrast)i.Text+="    "+value;
        i.DropDown.Font=menu.Font;theme.Apply((ToolStripDropDownMenu)i.DropDown);
        foreach(int n in values){
            var t=new TrayRow(label(n),nested:true){Checked=n==selected};
            t.Click+=(o,e)=>EditSetting(()=>set(n));i.DropDownItems.Add(t);
        }
    }
    void Rebuild(){Look.Refresh();RefreshGestureApp(true);while(menu.Items.Count>0){var old=menu.Items[0];menu.Items.RemoveAt(0);old.Dispose();}
        var next=new TrayMenu(Look.Dark);var oldTheme=theme;theme=next;theme.Apply(menu);if(oldTheme!=null)oldTheme.Dispose();
        string status=paused?"已暂停":Available==2?"已启用":"监听异常";
        string recent=output.Owned!=0?"语音快捷键已按下":last;
        var r=cfg.Routes;uint id=InputSource.Current(N.GetForegroundWindow());var chord=r.Resolve(id);
        string label=r.Mode==Mapping.Direct?"纯快捷键":r.Mode==Mapping.Fixed?Routing.Tools[r.Tool]:new InputSource(id).ToString();
        string route=label+"   ·   "+(chord==null?"未设置":chord.ToString());
        string title="VoiceButton  "+Program.Version+"  ·  "+status;
        var head=Item(title,null);
        if(SystemInformation.HighContrast){Item(recent,null);Item(route,null);}
        else{
            head.State=status;head.Healthy=!paused&&Available==2;head.Recent=recent;head.Route=route;
            head.AccessibleName=title+" "+recent+" "+route;head.ToolTipText=recent+"\n"+route;
        }
        Item("语音工具与快捷键…",ShowSettings,glyph:"\uE720");Sep();
        Item(paused?"继续使用":"暂停所有手势",Toggle,glyph:paused?"\uE768":"\uE769");
        Item("中键听写时防光标回跳",()=>EditSetting(()=>cfg.Guard=!cfg.Guard),cfg.Guard,"\uE72E");
        if(gestureApp!=null&&cfg.Button==3){
            string hint="检测到 "+gestureApp+(cfg.Guard?"，中键长按保护已开启":
                source!=null&&source.PassMode?"，中键已直通":"，原始输入不可用");
            var note=Item(hint,null,glyph:"\uE946");note.ToolTipText=hint;
        }
        Item("双击发送 Enter",()=>EditSetting(()=>cfg.Double=!cfg.Double),cfg.Double,"\uE751");
        Item("资源管理器空白区域听写并复制",()=>EditSetting(()=>cfg.Shell=!cfg.Shell),cfg.Shell,"\uE838");
        Choice("触发键",Settings.Buttons,cfg.Button,N.ButtonName,n=>cfg.Button=n);
        Choice("长按等待时间",Settings.Holds,cfg.Hold,n=>n+" 毫秒"+(n==180?"（默认）":""),n=>cfg.Hold=n);
        Item("右侧修饰键使用扫描码",()=>EditSetting(()=>cfg.Scan=!cfg.Scan),cfg.Scan,"\uE765");Sep();
        bool login=Settings.Starts();Item("登录时启动",()=>{
            bool target=!login,replace=false;
            if(target&&Settings.HasOtherStartPath()){
                string existing=Settings.StartPath();
                string prompt=String.IsNullOrEmpty(existing)
                    ?"检测到其他版本的同名登录启动项，是否更新为当前程序路径？"
                    :"检测到其他版本的登录启动项：\n"+existing+"\n\n是否更新为当前程序路径？";
                if(MessageBox.Show(prompt,"VoiceButton",MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return;
                replace=true;
            }
            if(!Settings.SetStart(target,replace))MessageBox.Show("无法更改登录项，请检查权限或同名的其他版本。","VoiceButton");
        },login,"\uE7B5");
        var accessRow=Item("权限检查（"+Available+"/2）…",ShowAccess,glyph:"\uEA18");
        accessRow.ToolTipText="鼠标监听 · "+(MouseReady?"可用":"不可用")+"\n焦点与组字 · "+(EventsReady?"可用":"不可用");
        accessRow.AccessibleDescription=accessRow.ToolTipText;
        Item("重新检测权限与鼠标",()=>{Connect();ShowAccess();},glyph:"\uE72C");
        Item("本机诊断与练习…",ShowDiag,glyph:"\uE9D9");Item("重置按键状态",()=>Reset("已安全重置",false),glyph:"\uE777");
        Item("使用说明…",Help,glyph:"\uE897");Sep();Item("退出 VoiceButton",Quit,glyph:"\uE7E8");
    }
    void Help(){MessageBox.Show("在“语音工具与快捷键”中选择或录制按住说话键。自动跟随按键盘布局区分，共用布局的输入法会共用设置。默认右 Alt，长按 180 毫秒。若换键，先确认实物按住生效。\n\n短按保留原点击，长按说话，松开停止。双击仅在同一可写输入框、选区为空且指针命中时发一次普通 Enter。检测到正在组字时拦截。若应用未报告组字状态，仍可能发送消息，请先完成选词再双击。请在本机诊断中练习。\n\n桌面或资源管理器文件区可用临时听写框；松手后等转写稳定，Esc 取消。其他非编辑区由外部语音工具处理。\n\n高权限、未知控件、密码和终端不接管。若无反应，可重新检测或暂停。强制结束后若卡键，请按下并松开该键。\n\nVoiceButton 不录音、不联网、不保存正文。左键单击图标打开诊断，右键设置或退出。","VoiceButton  "+Program.Version,MessageBoxButtons.OK,MessageBoxIcon.Information);}
    public void Welcome(){if(!cfg.Introduced){cfg.Introduced=true;cfg.Save(Settings.FileName);ShowDiag();}}
    public void RequestShow(){if(!exiting)N.PostMessage(sink.Handle,0x8003,IntPtr.Zero,IntPtr.Zero);}
    string Details(){
        string mode=source.PassMode?"直通":cfg.Guard?"中键保护":"标准";
        string utility=gestureApp!=null&&cfg.Button==3?"    "+mode+"("+gestureApp+(m.RawOk?"":"，原始输入不可用")+")":"";
        return "配对 "+m.Matched+"    "+N.ButtonName(cfg.Button)+" / "+cfg.Hold+" ms    "+(cfg.Scan?"扫描码":"虚拟键")+utility+"    "+(probe.Latest.T.Valid&&!Rules.Fresh(N.Now,probe.Latest.Start)?"焦点检测超时":probe.Latest.Why)+(source.EventsOk?"":"    焦点事件不可用")+(sink.SessionRegistered?"":"    会话通知不可用");
    }
    void ShowDiag(){if(exiting||output.Dirty)return;
        var active=panel??parked;if(active!=null){active.Activate();active.Edit.Focus();return;}
        if(diag==null||diag.IsDisposed){Look.Refresh();diag=new Diagnostics(m,()=>{var c=CurrentChord;return c==null?null:c.Codes;},()=>paused,Toggle,()=>last,Details,Quit);
            diag.FormClosed+=(o,e)=>{probe.Practice=IntPtr.Zero;probe.PracticeIme=false;if(!exiting){SyncProbe();if(!probe.Suspended)probe.Changed();}};
            diag.Editor.Composition+=value=>{probe.PracticeIme=value;if(!exiting)probe.Request();};
        }
        diag.Show();probe.Practice=diag.Editor.Handle;SyncProbe();diag.WindowState=FormWindowState.Normal;diag.Activate();diag.Editor.Focus();probe.Changed();
    }
}
}
