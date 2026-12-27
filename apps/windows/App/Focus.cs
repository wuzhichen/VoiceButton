using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Automation.Text;
namespace VoiceButton {
internal static class Access {
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access,bool inherit,int pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("advapi32.dll")] static extern bool OpenProcessToken(IntPtr p,uint mask,out IntPtr token);
    [DllImport("advapi32.dll",SetLastError=true)] static extern bool GetTokenInformation(IntPtr token,int type,IntPtr data,int len,out int size);
    [DllImport("advapi32.dll")] static extern IntPtr GetSidSubAuthorityCount(IntPtr sid);
    [DllImport("advapi32.dll")] static extern IntPtr GetSidSubAuthority(IntPtr sid,int n);
    [DllImport("imm32.dll")] static extern IntPtr ImmGetContext(IntPtr h);
    [DllImport("imm32.dll")] static extern bool ImmReleaseContext(IntPtr h,IntPtr c);
    [DllImport("imm32.dll",CharSet=CharSet.Unicode)] static extern int ImmGetCompositionString(IntPtr c,int idx,IntPtr data,int length);
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref Last info);
    [StructLayout(LayoutKind.Sequential)]struct Last {public uint size,time;}
    public static uint LastInput(){var info=new Last{size=8};return GetLastInputInfo(ref info)?info.time:0;}
    public static bool Marked(IntPtr h){if(h==IntPtr.Zero)return false;var c=ImmGetContext(h);if(c==IntPtr.Zero)return false;
        try{return ImmGetCompositionString(c,8,IntPtr.Zero,0)>0;}finally{ImmReleaseContext(h,c);}}
    public static bool Ordinary(int pid){int rid;return Ordinary(pid,out rid);}
    public static bool Ordinary(int pid,out int rid){
        rid=-1;
        if(pid<=0)return false;var p=OpenProcess(0x1000,false,pid);if(p==IntPtr.Zero)return false;
        try {IntPtr tok;if(!OpenProcessToken(p,8,out tok))return false;
            try{int len;GetTokenInformation(tok,25,IntPtr.Zero,0,out len);if(len<=0||len>4096)return false;
                IntPtr buf=Marshal.AllocHGlobal(len);try{if(!GetTokenInformation(tok,25,buf,len,out len))return false;
                    var sid=Marshal.ReadIntPtr(buf);int i=Marshal.ReadByte(GetSidSubAuthorityCount(sid))-1;
                    if(i<0)return false;rid=Marshal.ReadInt32(GetSidSubAuthority(sid,i));
                    int needed;bool ok=GetTokenInformation(tok,20,buf,4,out needed);
                    if(!ok){rid=-Marshal.GetLastWin32Error();return false;}
                    return rid<=0x2000&&Marshal.ReadInt32(buf)==0;
                }finally{Marshal.FreeHGlobal(buf);}
            }finally{CloseHandle(tok);}
        }finally{CloseHandle(p);}
    }
    public static bool Excluded(string process,string cls){
        string p="|"+process.ToLowerInvariant()+"|";const string deny="|cmd|conhost|openconsole|powershell|powershell_ise|pwsh|windowsterminal|windowsterminalpreview|wezterm-gui|alacritty|mintty|putty|kitty|tabby|hyper|warp|conemu|conemu64|mobaxterm|securecrt|xshell|wt|credentialuibroker|logonui|lockapp|consent|winlogon|keepass|keepassxc|1password|bitwarden|mstsc|msrdc|rustdesk|";
        return deny.Contains(p)||cls=="ConsoleWindowClass"||cls=="CASCADIA_HOSTING_WINDOW_CLASS"||cls=="Credential Dialog Xaml Host"||cls=="#32768"||cls=="Shell_TrayWnd"||cls=="Shell_SecondaryTrayWnd";
    }
}
internal sealed class View {
    public Target T=new Target();public Rectangle Rect;public long Start;public int Pass;public string Why="等待确认焦点";
}
// Never read Value, Name, document text or clipboard data. All provider calls run on one MTA worker.
internal sealed class Probe:IDisposable {
    readonly AutoResetEvent wake=new AutoResetEvent(false);readonly Thread worker;
    volatile bool quit; volatile View last=new View();int request;long revision;int ime;long lastIme;
    public IntPtr Practice;public volatile bool PracticeIme;
    public long Revision{get{return Interlocked.Read(ref revision);}}
    public View Latest{get{return last;}}
    public int Request(){int i=Interlocked.Increment(ref request);wake.Set();return i;}
    public void Changed(){Interlocked.Increment(ref revision);Request();}
    public void Ime(bool shown){Interlocked.Exchange(ref ime,shown?1:0);Interlocked.Exchange(ref lastIme,N.Now);Request();}
    public bool Composing(IntPtr h){return (h==Practice&&PracticeIme)||Interlocked.CompareExchange(ref ime,0,0)!=0 || (Interlocked.Read(ref lastIme)>0&&N.Now-Interlocked.Read(ref lastIme)<200)||Access.Marked(h);}
    public void ClearIme(){Interlocked.Exchange(ref ime,0);}
    public Probe(){worker=new Thread(Run){IsBackground=true,Name="VoiceButton.Focus"};worker.SetApartmentState(ApartmentState.MTA);worker.Start();}
    public void Dispose(){quit=true;wake.Set();}
    void Run(){while(!quit){int pass=Interlocked.CompareExchange(ref request,0,0);var v=new View{Start=N.Now,Pass=pass};
        try {Inspect(v);}catch {v.T.Valid=false;v.Why="无法确认控件，原样放行";}
        if(!quit)last=v;wake.WaitOne(160);
    }wake.Dispose();}
    static bool NativeEdit(string c){return c=="Edit"||c.StartsWith("RichEdit",StringComparison.OrdinalIgnoreCase)||c.StartsWith("WindowsForms10.EDIT.",StringComparison.OrdinalIgnoreCase);}
    static bool FileRole(ControlType role){return role==ControlType.List||role==ControlType.ListItem||role==ControlType.DataGrid||role==ControlType.DataItem||role==ControlType.Tree||role==ControlType.TreeItem||role==ControlType.Table;}
    internal static bool FileSurface(string top,string focus,ControlType role,bool inView){
        bool desktop=top=="Progman"||top=="WorkerW";
        if(!desktop&&top!="CabinetWClass"&&top!="ExploreWClass")return false;
        if(NativeEdit(focus)||role==ControlType.Edit||role==ControlType.Document)return false;
        if(FileRole(role))return true;
        if(role!=ControlType.Pane&&role!=ControlType.Custom&&role!=ControlType.Group&&role!=ControlType.Window)return false;
        return inView||focus=="SysListView32"||focus=="SHELLDLL_DefView";
    }
    static bool InFileView(IntPtr focus,IntPtr top){
        for(int i=0;i<16&&focus!=IntPtr.Zero&&focus!=top;i++,focus=N.GetAncestor(focus,1))
            if(N.Class(focus)=="SHELLDLL_DefView")return true;
        return false;
    }
    void Inspect(View v){
        var t=v.T;t.Revision=Revision;t.Window=N.GetForegroundWindow();t.Layout=InputSource.Current(t.Window);if(t.Window==IntPtr.Zero||!N.DefaultDesktop())return;
        t.Focus=N.Focus(t.Window,out t.Pid);if(t.Focus==IntPtr.Zero||!N.IsWindowEnabled(t.Focus))return;
        bool local=t.Pid==N.Self;if(local&&t.Focus!=Practice){v.Why="本程序非练习区";return;}
        if(!local&&!Access.Ordinary(t.Pid)){v.Why="权限不足，原样放行";return;}
        string proc;using(var p=Process.GetProcessById(t.Pid)){proc=p.ProcessName;}
        var top=N.Class(t.Window);string fc=N.Class(t.Focus);
        if(Access.Excluded(proc,top)||Access.Excluded(proc,fc)){v.Why="受保护窗口，原样放行";return;}
        bool explorer=proc.Equals("explorer",StringComparison.OrdinalIgnoreCase);
        bool native=NativeEdit(fc);int style=native?N.GetWindowLong(t.Focus,-16):0;
        if((style&0x20)!=0){v.Why="密码框，原样放行";return;}
        AutomationElement e=AutomationElement.FocusedElement;if(e==null)return;
        var a=e.Current;if(a.ProcessId!=t.Pid||!a.IsEnabled||a.IsPassword){v.Why="非活动或敏感控件";return;}
        var role=a.ControlType; bool textRole=role==ControlType.Edit||role==ControlType.Document;
        bool inView=explorer&&InFileView(t.Focus,t.Window);
        t.Shell=explorer&&FileSurface(top,fc,role,inView);
        if(!a.HasKeyboardFocus&&!(t.Shell&&inView)){v.Why="未确认键盘焦点";return;}
        // Explorer can move UIA focus between the list and its blank pane during a hold.
        // Keep a stable identity only for this non-editable surface. Never allow Enter here.
        if(t.Shell){
            t.Id="shell-view";t.Voice=true;t.Compose=Composing(t.Focus);
            t.Valid=Matches(t)&&Rules.Fresh(N.Now,v.Start);v.Why="文件区域";return;
        }
        var rid=e.GetRuntimeId();if(rid==null||rid.Length==0)return;t.Id=String.Join(".",rid);
        var r=a.BoundingRectangle;if(!r.IsEmpty&&!Double.IsInfinity(r.Width)&&!Double.IsNaN(r.Left))v.Rect=Rectangle.FromLTRB((int)Math.Floor(r.Left),(int)Math.Floor(r.Top),(int)Math.Ceiling(r.Right),(int)Math.Ceiling(r.Bottom));
        // Without a selection provider a collapsed caret cannot be established.
        bool? ro=null,tr=null;
        if(textRole){object pattern;
            if(e.TryGetCurrentPattern(ValuePattern.Pattern,out pattern))ro=((ValuePattern)pattern).Current.IsReadOnly;
            if(native&&(style&0x800)!=0)ro=true;else if(native&&!ro.HasValue)ro=false;
            if(e.TryGetCurrentPattern(TextPattern.Pattern,out pattern)){
                var text=(TextPattern)pattern;var ranges=text.GetSelection();
                if(ranges==null||ranges.Length!=1)t.Selection=true;
                else {var sel=ranges[0];t.Selection=sel.CompareEndpoints(TextPatternRangeEndpoint.Start,sel,TextPatternRangeEndpoint.End)!=0;
                    object att=sel.GetAttributeValue(TextPattern.IsReadOnlyAttribute);if(att is bool)tr=(bool)att;}
            }
        }
        t.Edit=Rules.Writable(a.IsEnabled,a.IsKeyboardFocusable&&a.HasKeyboardFocus,a.IsPassword,textRole,ro,tr);
        if(explorer&&!t.Edit){v.Why="资源管理器焦点不明，原样放行";return;}
        // Non-editable locations (including web documents) use only the configured native IME shortcut.
        t.Voice=t.Edit||!explorer&&!local;
        t.Compose=Composing(t.Focus);
        if(t.Revision!=Revision||!Matches(t)||!Rules.Fresh(N.Now,v.Start))return;
        t.Valid=true;v.Why=t.Compose?"IME 组字中":t.Edit?(t.Selection?"选区存在或未知，禁用回车":"可编辑焦点"):"非编辑区域";
    }
    public bool Matches(Target t){int pid;return t!=null && t.Window!=IntPtr.Zero&&t.Window==N.GetForegroundWindow() && t.Layout==InputSource.Current(t.Window) && t.Revision==Revision && N.Focus(t.Window,out pid)==t.Focus&&pid==t.Pid;}
    public Target Current(Point pt,int key){var v=last;var f=v.T.Copy();if(!f.Valid||!Rules.Fresh(N.Now,v.Start)||!Matches(f))f.Valid=false;
        f.Hit=N.WindowFromPoint(pt);f.OverEditor=v.Rect.Contains(pt)&&N.GetAncestor(f.Hit,2)==f.Window;
        f.Busy=N.Busy(key);f.Compose=f.Compose||Composing(f.Focus);return f;}
}
}
