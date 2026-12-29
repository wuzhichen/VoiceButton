using System;
using System.Collections.Generic;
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
    // GCS_COMPSTR with a null buffer asks for the byte count only. Negative
    // results and an unavailable input context are not evidence of an empty range.
    internal static bool? CompositionLength(int bytes){return bytes<0?(bool?)null:bytes>0;}
    public static bool? Composition(IntPtr h){
        if(h==IntPtr.Zero)return null;
        var c=ImmGetContext(h);if(c==IntPtr.Zero)return null;
        try{return CompositionLength(ImmGetCompositionString(c,8,IntPtr.Zero,0));}
        finally{ImmReleaseContext(h,c);}
    }
    public static bool Marked(IntPtr h){return Composition(h)==true;}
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
internal static class GestureApps {
    [DllImport("kernel32.dll",SetLastError=true)] static extern IntPtr CreateToolhelp32Snapshot(uint flags,uint pid);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern bool Process32First(IntPtr snap,ref ProcessEntry entry);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern bool Process32Next(IntPtr snap,ref ProcessEntry entry);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    internal struct ProcessEntry {
        public uint size,usage,pid;
        public UIntPtr heap;
        public uint module,threads,parent;
        public int priority;
        public uint flags;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=260)] public string exe;
    }
    internal const int CacheMs=2000;
    static readonly object gate=new object();
    static bool hasCache;
    static long cachedAt;
    static string cached;
    public static string Match(string processName){
        if(String.IsNullOrWhiteSpace(processName))return null;
        string name=processName.Trim();
        if(name.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))name=name.Substring(0,name.Length-4);
        switch(name.ToLowerInvariant()){
            case "fastgestures":return "FastGestures";
            case "wgestures":
            case "wgestures2":return "WGestures";
            case "mouseinc":return "MouseInc";
            case "strokesplus":
            case "strokesplus.net":return "StrokesPlus";
            default:return null;
        }
    }
    public static string Detect(bool force=false){
        lock(gate){
            long now=N.Now;
            if(!force&&hasCache&&now>=cachedAt&&now-cachedAt<CacheMs)return cached;
            string found=Scan();
            cached=found;cachedAt=now;hasCache=true;
            return found;
        }
    }
    static string Scan(){
        IntPtr snap=IntPtr.Zero;
        try{
            snap=CreateToolhelp32Snapshot(2,0);
            if(snap==IntPtr.Zero||snap==new IntPtr(-1))return null;
            var entry=new ProcessEntry{size=(uint)Marshal.SizeOf(typeof(ProcessEntry))};
            if(!Process32First(snap,ref entry))return null;
            do{
                string hit=Match(entry.exe);
                if(hit!=null)return hit;
            }while(Process32Next(snap,ref entry));
        }catch{}finally{
            if(snap!=IntPtr.Zero&&snap!=new IntPtr(-1))CloseHandle(snap);
        }
        return null;
    }
}
internal sealed class ProcCache {
    struct Entry { public string Name; public bool Ordinary; public long At; }
    internal const int TtlMs=30000,MaxEntries=64;
    readonly Dictionary<int,Entry> entries=new Dictionary<int,Entry>();
    readonly Func<int,bool> ordinaryQuery;
    readonly Func<int,string> nameQuery;
    public ProcCache():this(Access.Ordinary,pid=>{using(var p=Process.GetProcessById(pid))return p.ProcessName;}){}
    internal ProcCache(Func<int,bool> ordinary,Func<int,string> name){ordinaryQuery=ordinary;nameQuery=name;}
    public int Count{get{return entries.Count;}}
    public void Lookup(int pid,long now,out bool ordinary,out string name){
        Entry cached;
        if(entries.TryGetValue(pid,out cached)&&now>=cached.At&&now-cached.At<TtlMs){
            ordinary=cached.Ordinary;name=cached.Name;return;
        }
        ordinary=ordinaryQuery(pid);
        name=ordinary?nameQuery(pid):"";
        if(entries.Count>=MaxEntries){
            var stale=new List<int>();
            foreach(var kv in entries)if(now<kv.Value.At||now-kv.Value.At>=TtlMs)stale.Add(kv.Key);
            foreach(int k in stale)entries.Remove(k);
            if(entries.Count>=MaxEntries)entries.Clear();
        }
        entries[pid]=new Entry{Name=name,Ordinary=ordinary,At=now};
    }
}
internal sealed class View {
    public Target T=new Target();public Rectangle Rect;public long Start;public int Pass;public string Why="等待确认焦点";
    public bool Native,DirectEditor;
    public bool OwnsChange(IntPtr window,int obj,int child){
        // OBJID_CLIENT, CHILDID_SELF. A virtual child sharing a host HWND
        // cannot be identified from this notification alone.
        return window!=IntPtr.Zero&&window==T.Focus&&obj==-4&&child==0&&DirectEditor&&T.Valid&&T.Edit;
    }
    public Target At(Point pt){
        var f=T.Copy();f.Hit=N.WindowFromPoint(pt);
        // A UIA rectangle may include a native scrollbar or be overlaid
        // by another child of the same top-level window.
        f.OverEditor=f.Hit!=IntPtr.Zero&&Rect.Contains(pt)&&N.GetAncestor(f.Hit,2)==f.Window&&
            (!Native||f.Hit==f.Focus&&N.InClient(f.Hit,pt));
        return f;
    }
}
// Never read Value, Name, document text or clipboard data. All provider calls run on one MTA worker.
internal sealed class Probe:IDisposable {
    internal const int ActivePollMs=160,ReadyIdleMs=220,IdlePollMs=800,IdleThresholdMs=2500;
    static readonly string SelfName=Process.GetCurrentProcess().ProcessName;
    readonly AutoResetEvent wake=new AutoResetEvent(false);readonly Thread worker;
    readonly ProcCache procs=new ProcCache();
    volatile bool quit,suspended; volatile View last=new View();int request;long revision,activeUntil,lastWake;int ime;long lastIme;
    long imeRevision;
    public long ImeRevision{get{return Interlocked.Read(ref imeRevision);}}
    public IntPtr Practice;
    volatile bool practiceIme;
    public bool PracticeIme{
        get{return practiceIme;}
        set{if(value&&!practiceIme)Interlocked.Increment(ref imeRevision);practiceIme=value;}
    }
#if OFFLINE_TEST
    internal volatile int OfflineChild=-1;
#endif
    public bool Suspended {
        get{return suspended;}
        set{if(suspended!=value){suspended=value;if(value)wake.Set();else Changed();}}
    }
    public long Revision{get{return Interlocked.Read(ref revision);}}
    public View Latest{get{return last;}}
    void MarkActive(){Interlocked.Exchange(ref activeUntil,N.Now+IdleThresholdMs);}
    public int Request(){MarkActive();int i=Interlocked.Increment(ref request);if(!suspended)wake.Set();return i;}
    public void Changed(){Interlocked.Increment(ref revision);Request();}
    public void WakeIfStale(long now){
        if(suspended)return;
        var v=last;
        if(now>=v.Start&&now-v.Start<ReadyIdleMs)return;
        long prev=Interlocked.Read(ref lastWake);
        if(now-prev<ActivePollMs)return;
        if(Interlocked.CompareExchange(ref lastWake,now,prev)==prev)Request();
    }
    public void Ime(bool shown){Interlocked.Increment(ref imeRevision);Interlocked.Exchange(ref ime,shown?1:0);Interlocked.Exchange(ref lastIme,N.Now);Request();}
    bool? Composition(IntPtr h){
        if(Interlocked.CompareExchange(ref ime,0,0)!=0 || (Interlocked.Read(ref lastIme)>0&&N.Now-Interlocked.Read(ref lastIme)<200))return true;
        // Our own editor observes WM_IME_STARTCOMPOSITION/ENDCOMPOSITION.
        bool local=h!=IntPtr.Zero&&h==Practice;
        if(local&&PracticeIme)return true;
        var marked=Access.Composition(h);
        return local?marked==true:marked;
    }
    public bool Composing(IntPtr h){return Composition(h)==true;}
    void CheckComposition(Target t){
        var state=Composition(t.Focus);
        // A later empty or unavailable read cannot erase a composition
        // observed between taps. This counter only participates in Enter.
        if(state==true&&!t.Compose)Interlocked.Increment(ref imeRevision);
        t.ImeRevision=ImeRevision;
        t.Compose|=state==true;
        t.UnknownComposition|=!state.HasValue;
    }
    public void ClearIme(){Interlocked.Exchange(ref ime,0);}
    public Probe(){MarkActive();worker=new Thread(Run){IsBackground=true,Name="VoiceButton.Focus"};worker.SetApartmentState(ApartmentState.MTA);worker.Start();}
    public void Dispose(){quit=true;wake.Set();}
    // Freshness is measured from the start of Inspect, not when it returned.
    // Leave room for the next provider call and scheduler jitter. Never extend
    // a stale result or wait for UIA on the hook thread.
    internal static int PollInterval(uint nowTick,uint lastInputTick,long nowMs,long activeUntilMs,View view){
        bool idle=nowMs>=activeUntilMs&&lastInputTick!=0&&unchecked(nowTick-lastInputTick)>IdleThresholdMs;
        if(!view.T.Valid||!view.T.Voice)return idle?IdlePollMs:ActivePollMs;
        long cost=Math.Max(0,nowMs-view.Start);
        long period=Math.Min(idle?ReadyIdleMs:ActivePollMs,Rules.FreshMs-cost-20);
        return (int)Math.Max(20,period-cost);
    }
    static CacheRequest FocusProperties(){
        var request=new CacheRequest{TreeScope=TreeScope.Element,TreeFilter=Automation.RawViewCondition};
        request.Add(AutomationElement.ProcessIdProperty);
        request.Add(AutomationElement.NativeWindowHandleProperty);
        request.Add(AutomationElement.ControlTypeProperty);
        request.Add(AutomationElement.HasKeyboardFocusProperty);
        request.Add(AutomationElement.IsEnabledProperty);
        request.Add(AutomationElement.IsPasswordProperty);
        request.Add(AutomationElement.IsKeyboardFocusableProperty);
        request.Add(AutomationElement.BoundingRectangleProperty);
        return request;
    }
    void Run(){CacheRequest properties=null;while(!quit){
        if(suspended){
            if(last.T.Valid)last=new View{Start=N.Now,Pass=Interlocked.CompareExchange(ref request,0,0),Why="手势已暂停"};
            wake.WaitOne();continue;
        }
        int pass=Interlocked.CompareExchange(ref request,0,0);var v=new View{Start=N.Now,Pass=pass};
        try {
            if(properties==null)properties=FocusProperties();
            Inspect(v,properties);
        }catch {v.T.Valid=false;v.Why="无法确认控件，原样放行";}
        if(quit)break;
        if(suspended)continue;
        last=v;
        if(Interlocked.CompareExchange(ref request,0,0)!=pass){
            // The next pass already services requests received during Inspect.
            // Consume their wakeup so they do not cause a third UIA query.
            wake.WaitOne(0);continue;
        }
        wake.WaitOne(PollInterval(unchecked((uint)Environment.TickCount),Access.LastInput(),N.Now,Interlocked.Read(ref activeUntil),v));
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
    internal static bool PulseSurface(string proc,string top,bool rootFocus,ControlType role){
        return proc.Equals("pulse",StringComparison.OrdinalIgnoreCase)&&top=="PulseMainWindow"&&rootFocus&&
            (role==ControlType.Window||role==ControlType.Pane||role==ControlType.Custom||FileRole(role));
    }
    internal static bool WebViewChild(IntPtr window,IntPtr focus,int childPid,ProcCache cache=null,long now=0){
        int pid;
        if(focus==IntPtr.Zero||N.GetAncestor(focus,2)!=window||
           N.GetWindowThreadProcessId(focus,out pid)==0||pid!=childPid)return false;
        string cls=N.Class(focus);
        if(cls!="Chrome_RenderWidgetHostHWND"&&cls!="Chrome_WidgetWin_1")return false;
        if(cache!=null){
            bool ordinary;string name;
            cache.Lookup(pid,now,out ordinary,out name);
            return ordinary&&name.Equals("msedgewebview2",StringComparison.OrdinalIgnoreCase);
        }
        using(var child=Process.GetProcessById(pid))
            return child.ProcessName.Equals("msedgewebview2",StringComparison.OrdinalIgnoreCase)&&Access.Ordinary(pid);
    }
    // A WebView2 element can be virtual. Walk only its ancestors on the UIA worker,
    // and require a real browser child HWND rooted in the foreground application.
    internal static bool EmbeddedBrowser(AutomationElement element,IntPtr window,IntPtr focus,int pid,ProcCache cache=null,long now=0){
        if(WebViewChild(window,focus,pid,cache,now))return true;
        for(int depth=0;element!=null&&depth<32;depth++){
            var info=element.Current;
            if(info.ProcessId!=pid)return false;
            if(info.NativeWindowHandle!=0&&WebViewChild(window,new IntPtr(info.NativeWindowHandle),pid,cache,now))return true;
            element=TreeWalker.RawViewWalker.GetParent(element);
        }
        return false;
    }
    internal static bool WebPanel(ControlType role,bool writable){
        return !writable&&role!=ControlType.Edit&&role!=ControlType.ComboBox&&
            (role==ControlType.Document||role==ControlType.Pane||role==ControlType.Group||
             role==ControlType.Custom||role==ControlType.Text||FileRole(role));
    }
    internal static void SetWebRoute(Target t,ControlType role,int pid){
        // A child-process editor may dictate in place, but never qualifies for Enter.
        t.Shell=WebPanel(role,t.Edit);t.Edit=false;t.Selection=true;
        t.Id="webview:"+pid+":"+t.Id;
    }
    void Inspect(View v,CacheRequest properties){
        var t=v.T;t.Revision=Revision;t.Window=N.GetForegroundWindow();t.Layout=InputSource.Current(t.Window);if(t.Window==IntPtr.Zero||!N.DefaultDesktop())return;
#if OFFLINE_TEST
        int owner;
        if(N.GetWindowThreadProcessId(t.Window,out owner)==0||owner!=N.Self&&owner!=OfflineChild){
            v.Why="离线窗口未获得前台";return;
        }
#endif
        t.Focus=N.Focus(t.Window,out t.Pid);if(t.Focus==IntPtr.Zero||!N.IsWindowEnabled(t.Focus))return;
        bool local=t.Pid==N.Self;if(local&&t.Focus!=Practice){v.Why="本程序非练习区";return;}
        string proc;
        if(local){proc=SelfName;}
        else{
            bool ordinary;procs.Lookup(t.Pid,v.Start,out ordinary,out proc);
            if(!ordinary){v.Why="权限不足，原样放行";return;}
        }
        var top=N.Class(t.Window);string fc=N.Class(t.Focus);
        if(Access.Excluded(proc,top)||Access.Excluded(proc,fc)){v.Why="受保护窗口，原样放行";return;}
        bool explorer=proc.Equals("explorer",StringComparison.OrdinalIgnoreCase);
        bool native=NativeEdit(fc);v.Native=native;int style=native?N.GetWindowLong(t.Focus,-16):0;
        if((style&0x20)!=0){v.Why="密码框，原样放行";return;}
        // One fresh batch per inspection. Query selection and read-only
        // patterns separately, without fetching Value, Name or document text.
        AutomationElement e;
        using(properties.Activate()){
#if DESKTOP_TEST
            e=N.LocalWindow?AutomationElement.FromHandle(t.Focus):AutomationElement.FocusedElement;
#else
            e=AutomationElement.FocusedElement;
#endif
        }
        if(e==null)return;
        var a=e.Cached;if(!a.IsEnabled||a.IsPassword){v.Why="非活动或敏感控件";return;}
        var role=a.ControlType; bool textRole=role==ControlType.Edit||role==ControlType.Document;
        bool embedded=a.ProcessId!=t.Pid;
        if(embedded&&(!a.HasKeyboardFocus||!EmbeddedBrowser(e,t.Window,t.Focus,a.ProcessId,procs,v.Start))){
            v.Why="无法确认嵌入窗口归属";return;
        }
        bool pulse=!embedded&&PulseSurface(proc,top,t.Focus==t.Window,role);
        bool inView=explorer&&InFileView(t.Focus,t.Window);
        t.Shell=pulse||explorer&&FileSurface(top,fc,role,inView);
        bool focused=a.HasKeyboardFocus;
#if DESKTOP_TEST
        // In the non-input desktop fixture only the pinned window's actual
        // GUI thread focus is available. Never grant this to an external app.
        if(N.LocalWindow&&(local||t.Pid==OfflineChild)&&!embedded)focused=Matches(t);
#endif
        if(!focused&&!pulse&&!(t.Shell&&inView)){v.Why="未确认键盘焦点";return;}
        // Explorer can move UIA focus between the list and its blank pane during a hold.
        // Keep a stable identity only for this non-editable surface. Never allow Enter here.
        if(t.Shell){
            t.Id=pulse?"pulse-view":"shell-view";t.Voice=true;t.Compose=Composing(t.Focus);
            t.Valid=Matches(t)&&Rules.Fresh(N.Now,v.Start);v.Why=pulse?"Pulse 文件区域":"文件区域";return;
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
        t.Edit=Rules.Writable(a.IsEnabled,a.IsKeyboardFocusable&&focused,a.IsPassword,textRole,ro,tr);
        if(embedded)SetWebRoute(t,role,a.ProcessId);
        v.DirectEditor=t.Edit&&(native||new IntPtr(a.NativeWindowHandle)==t.Focus);
        if(explorer&&!t.Edit){v.Why="资源管理器焦点不明，原样放行";return;}
        // Other non-editable locations use only the configured native IME shortcut.
        t.Voice=t.Edit||!explorer&&!local;
        CheckComposition(t);
        if(t.Revision!=Revision||!Matches(t)||!Rules.Fresh(N.Now,v.Start))return;
        t.Valid=true;v.Why=embedded?(t.Shell?"WebView2 临时听写":"WebView2 仅语音"):t.Compose?"正在组字，禁用回车":t.Edit?(t.Selection?"选区存在或未知，禁用回车":t.UnknownComposition?"组字未知，请先完成选词":"可编辑焦点"):"非编辑区域";
    }
    public bool Matches(Target t){int pid;return t!=null && t.Window!=IntPtr.Zero&&t.Window==N.GetForegroundWindow() && t.Layout==InputSource.Current(t.Window) && t.Revision==Revision && N.Focus(t.Window,out pid)==t.Focus&&pid==t.Pid;}
    public Target Current(Point pt,int key){var v=last;var f=v.At(pt);if(!f.Valid||!Rules.Fresh(N.Now,v.Start)||!Matches(f))f.Valid=false;
        f.Busy=N.Busy(key);CheckComposition(f);return f;}
}
}
