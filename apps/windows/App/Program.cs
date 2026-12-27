using System;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
[assembly: AssemblyTitle("VoiceButton")]
[assembly: AssemblyDescription("鼠标按住说话 · Windows 托盘版")]
[assembly: AssemblyProduct("VoiceButton")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]
namespace VoiceButton {
internal static class Program {
    public const string Version="1.0.0";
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
    NotifyIcon tray;ContextMenuStrip menu;Icon baseIcon,pauseIcon,liveIcon;
    static Icon Badge(bool live){using(var b=new Bitmap(32,32))using(var g=Graphics.FromImage(b)){
        g.SmoothingMode=SmoothingMode.AntiAlias;g.Clear(Color.Transparent);using(var bg=new SolidBrush(live?Color.FromArgb(5,141,119):Color.FromArgb(90,105,120)))g.FillEllipse(bg,1,1,30,30);
        if(live)g.FillEllipse(Brushes.White,9,9,14,14);else{g.FillRectangle(Brushes.White,10,9,4,14);g.FillRectangle(Brushes.White,18,9,4,14);}
        var h=b.GetHicon();try{using(var i=Icon.FromHandle(h))return (Icon)i.Clone();}finally{N.DestroyIcon(h);}
    }}
    void InitTray(){baseIcon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);pauseIcon=Badge(false);liveIcon=Badge(true);
        menu=new ContextMenuStrip{ShowImageMargin=false,ShowCheckMargin=true,Font=new Font("Microsoft YaHei UI",9.5f)};
        menu.Opening+=(o,e)=>{Rebuild();e.Cancel=false;};menu.Items.Add("VoiceButton");
        tray=new NotifyIcon{Icon=baseIcon,Visible=true,Text="VoiceButton",ContextMenuStrip=menu};tray.MouseClick+=(o,e)=>{if(e.Button==MouseButtons.Left)ShowDiag();};}
    void RefreshTray(){if(tray==null||exiting)return;tray.Icon=output.Owned!=0?liveIcon:Online?baseIcon:pauseIcon;
        tray.Text="VoiceButton · "+(output.Owned!=0?"已按下 "+N.KeyName(output.Owned):Online?N.ButtonName(cfg.Button)+" · "+cfg.Hold+" ms · "+N.KeyName(cfg.Key):paused?"已暂停":"未连接");}
    void Toggle(){paused=!paused;Reset(paused?"只观察，不接管按键":"等待操作",false);}
    void EditSetting(Action change){Reset("应用设置",false);change();Apply();last=cfg.Save(Settings.FileName)?"设置已保存":"保存失败："+cfg.LastSaveError.ToString("X8");}
    ToolStripMenuItem Item(string text,Action action,bool check=false){var i=new ToolStripMenuItem(text){Checked=check,Enabled=action!=null};if(action!=null)i.Click+=(o,e)=>action();menu.Items.Add(i);return i;}
    void Sep(){menu.Items.Add(new ToolStripSeparator());}
    void Choice(string caption,int[] values,int selected,Func<int,string> label,Action<int> set){var i=Item(caption+"    "+label(selected),()=>{});foreach(int value in values){int n=value;var t=new ToolStripMenuItem(label(n)){Checked=n==selected};t.Click+=(o,e)=>EditSetting(()=>set(n));i.DropDownItems.Add(t);}}
    void Rebuild(){while(menu.Items.Count>0){var old=menu.Items[0];menu.Items.RemoveAt(0);old.Dispose();}
        Item("VoiceButton  "+Program.Version+"  ·  "+(paused?"已暂停":Available==2?"已启用":"监听异常"),null);
        Item(output.Owned!=0?"语音快捷键已按下":last,null);
        var r=cfg.Routes;uint id=InputSource.Current(N.GetForegroundWindow());var chord=r.Resolve(id);
        string label=r.Mode==Mapping.Direct?"纯快捷键":r.Mode==Mapping.Fixed?Routing.Tools[r.Tool]:new InputSource(id).ToString();
        Item(label+"   ·   "+(chord==null?"未设置":chord.ToString()),null);
        Item("语音工具与快捷键…",ShowSettings);Sep();
        Item(paused?"继续使用":"暂停所有手势",Toggle);
        Item("中键听写时防光标回跳",()=>EditSetting(()=>cfg.Guard=!cfg.Guard),cfg.Guard);
        Item("双击发送 Enter",()=>EditSetting(()=>cfg.Double=!cfg.Double),cfg.Double);
        Item("资源管理器空白区域听写并复制",()=>EditSetting(()=>cfg.Shell=!cfg.Shell),cfg.Shell);
        Choice("触发键",Settings.Buttons,cfg.Button,N.ButtonName,n=>cfg.Button=n);
        Choice("长按等待时间",Settings.Holds,cfg.Hold,n=>n+" 毫秒"+(n==180?"（默认）":""),n=>cfg.Hold=n);
        Item("右侧修饰键使用扫描码",()=>EditSetting(()=>cfg.Scan=!cfg.Scan),cfg.Scan);Sep();
        bool login=Settings.Starts();Item("登录时启动",()=>{if(!Settings.SetStart(!login))MessageBox.Show("无法更改登录项，请检查同名的其他版本。","VoiceButton");},login);
        Item("权限检查（"+Available+"/2）…",ShowAccess);
        Item("鼠标监听 · "+(MouseReady?"可用":"不可用"),ShowAccess);
        Item("焦点与组字 · "+(EventsReady?"可用":"不可用"),ShowAccess);
        Item("重新检测权限与鼠标",()=>{Connect();ShowAccess();});
        Item("本机诊断与练习…",ShowDiag);Item("重置按键状态",()=>Reset("已安全重置",false));
        Item("使用说明…",Help);Sep();Item("退出 VoiceButton",Quit);
    }
    void Help(){MessageBox.Show("在“语音工具与快捷键”中选择或录制按住说话键。自动跟随按键盘布局区分，共用布局的输入法会共用设置。默认右 Alt，长按 180 毫秒。若换键，先确认实物按住生效。\n\n短按保留原点击，长按说话，松开停止。双击仅在能确认的同一可编辑区域发普通 Enter，可能提交消息。请在本机诊断中练习。\n\n桌面或资源管理器文件区可用临时听写框；松手后等转写稳定，Esc 取消。其他非编辑区由外部语音工具处理。\n\n高权限、未知控件、密码和终端不接管。若无反应，可重新检测或暂停。强制结束后若卡键，请按下并松开该键。\n\nVoiceButton 不录音、不联网、不保存正文。左键单击图标打开诊断，右键设置或退出。","VoiceButton  "+Program.Version,MessageBoxButtons.OK,MessageBoxIcon.Information);}
    public void Welcome(){if(!cfg.Introduced){cfg.Introduced=true;cfg.Save(Settings.FileName);ShowDiag();}}
    public void RequestShow(){if(!exiting)N.PostMessage(sink.Handle,0x8003,IntPtr.Zero,IntPtr.Zero);}
    string Details(){return "配对 "+m.Matched+"    "+N.ButtonName(cfg.Button)+" / "+cfg.Hold+" ms    "+(cfg.Scan?"扫描码":"虚拟键")+"    "+(probe.Latest.T.Valid&&!Rules.Fresh(N.Now,probe.Latest.Start)?"焦点检测超时":probe.Latest.Why)+(source.EventsOk?"":"    焦点事件不可用")+(sink.SessionRegistered?"":"    会话通知不可用");}
    void ShowDiag(){if(exiting||panel!=null||output.Dirty)return;
        if(diag==null||diag.IsDisposed){diag=new Diagnostics(m,()=>CurrentKey,()=>paused,Toggle,()=>last,Details,Quit);
            diag.FormClosed+=(o,e)=>{probe.Practice=IntPtr.Zero;probe.PracticeIme=false;if(!exiting)probe.Changed();};
            diag.Editor.Composition+=value=>{probe.PracticeIme=value;if(!exiting)probe.Request();};
        }
        diag.Show();probe.Practice=diag.Editor.Handle;diag.WindowState=FormWindowState.Normal;diag.Activate();diag.Editor.Focus();probe.Changed();
    }
}
}
