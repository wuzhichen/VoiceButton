using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
namespace VoiceButton {
internal static class Clip {
    [DllImport("user32.dll")]static extern bool OpenClipboard(IntPtr w);
    [DllImport("user32.dll")]static extern bool EmptyClipboard();
    [DllImport("user32.dll")]static extern bool CloseClipboard();
    [DllImport("user32.dll")]static extern IntPtr SetClipboardData(uint fmt,IntPtr mem);
    [DllImport("kernel32.dll")]static extern IntPtr GlobalAlloc(uint flags,UIntPtr bytes);
    [DllImport("kernel32.dll")]static extern IntPtr GlobalLock(IntPtr mem);
    [DllImport("kernel32.dll")]static extern bool GlobalUnlock(IntPtr mem);
    [DllImport("kernel32.dll")]static extern IntPtr GlobalFree(IntPtr mem);
    public static bool TryWrite(IntPtr window,uint expected,string text){
#if OFFLINE_TEST
        return false;
#else
        if(expected==0||String.IsNullOrWhiteSpace(text)||text.IndexOf('\0')>=0||window!=N.GetForegroundWindow())return false;
        IntPtr mem=GlobalAlloc(0x42,(UIntPtr)checked((uint)(text.Length+1)*2));if(mem==IntPtr.Zero)return false;
        try{IntPtr p=GlobalLock(mem);if(p==IntPtr.Zero)return false;
            try{Marshal.Copy(text.ToCharArray(),0,p,text.Length);}finally{GlobalUnlock(mem);}
            if(!OpenClipboard(window))return false;
            try {if(N.GetClipboardSequenceNumber()!=expected||N.GetForegroundWindow()!=window||!EmptyClipboard())return false;
                if(SetClipboardData(13,mem)==IntPtr.Zero)return false;mem=IntPtr.Zero;return true;
            }finally{CloseClipboard();}
        }finally{if(mem!=IntPtr.Zero)GlobalFree(mem);}
#endif
    }
}
internal sealed class Capture:Form {
    public readonly LocalEdit Edit=new LocalEdit();readonly Label title;readonly Button copy,retry;readonly uint initial;public readonly IntPtr Original;
    public long ChangedAt,ReleasedAt,ShownAt;public bool Waiting,Manual,ClosingNow;
    long nextCheck;
    public Func<bool> Retry;public Action StopRetry;
    public bool RetryHeld {get{return retry.Capture&&N.Held(1);}}
    public Action<bool> Cancel;public Action<string> Result;
    public Capture(IntPtr parent){Original=parent;initial=N.GetClipboardSequenceNumber();Look.Form(this,450,118,"VoiceButton  |  临时听写");
        ShowInTaskbar=false;TopMost=true;MinimizeBox=false;FormBorderStyle=FormBorderStyle.FixedToolWindow;KeyPreview=true;StartPosition=FormStartPosition.Manual;
        title=Look.Label(this,"正在准备临时听写…   ·   Esc 取消",14,3,422,31,9.5f,Look.Ink,true);
        Edit.SetBounds(14,38,422,68);Edit.AccessibleName="临时听写";Surface.Editor(this,Edit);Edit.TextChanged+=(o,e)=>{
            ChangedAt=N.Now;
            if(Waiting)ScheduleCheck();
            if(Manual&&!ClosingNow&&Edit.TextLength>0)SetManual("文字已保留，请手动复制");
        };
        Edit.Composition+=composing=>{if(Waiting)ScheduleCheck();};
        Deactivate+=(o,e)=>{if(Waiting)Recover("焦点已切换");};
        copy=Look.Button(this,"手动复制",342,2,94,()=>{if(!Manual||Edit.Composing||Access.Marked(Edit.Handle)||String.IsNullOrWhiteSpace(Edit.Text))return;
            if(Clip.TryWrite(Handle,N.GetClipboardSequenceNumber(),Edit.Text))Result("已手动复制");else SetManual("剪贴板不可用，请选中文字后手动复制");});copy.Visible=false;
        retry=Look.Button(this,"按住重试",342,2,94,()=>{});retry.Visible=false;
        retry.MouseDown+=(o,e)=>{
            if(e.Button!=MouseButtons.Left||!CanRetry||Retry==null||!Edit.Focus())return;
            retry.Capture=true;
            if(!Ready||!Retry()){title.Text="未启动，请松开其他按键后重试";return;}
            Manual=false;retry.Text="松开结束";title.Text="●  听写中   ·   Esc 取消";
        };
        retry.MouseUp+=(o,e)=>{if(e.Button==MouseButtons.Left&&StopRetry!=null)StopRetry();};
        retry.MouseCaptureChanged+=(o,e)=>{if(!retry.Capture&&StopRetry!=null)StopRetry();};
        Load+=(o,e)=>{var area=Screen.FromPoint(Cursor.Position).WorkingArea;Location=new Point(area.Left+(area.Width-Width)/2,area.Bottom-Height-85);ShownAt=ChangedAt=N.Now;};
        Shown+=(o,e)=>{if(!ClosingNow)Edit.Focus();};
        FormClosing+=(o,e)=>{if(ClosingNow)return;e.Cancel=true;BeginInvoke(new Action(()=>{if(!ClosingNow)Cancel(true);}));};
        // A foreground transfer may send Deactivate before the editor receives focus.
        // The controller owns release and recovery; this event must never discard the editor.
        ResumeLayout(true);
    }
    // Showing a popup from a background hook can otherwise just flash its caption.
    // Only request focus from the verified foreground source of this held gesture.
    protected override bool ShowWithoutActivation {get{return true;}}
    [DllImport("user32.dll")]static extern bool AttachThreadInput(uint from,uint to,bool attach);
    [DllImport("user32.dll")]static extern bool IsHungAppWindow(IntPtr window);
    [DllImport("kernel32.dll")]static extern uint GetCurrentThreadId();
    public void ActivateFrom(int expectedPid){
        if(N.GetForegroundWindow()!=Original||!N.DefaultDesktop()||IsHungAppWindow(Original))return;
        int pid;uint target=N.GetWindowThreadProcessId(Original,out pid),current=GetCurrentThreadId();
        if(target==0||pid!=expectedPid)return;
        bool linked=current!=target&&AttachThreadInput(current,target,true);
        try{
            if(N.GetForegroundWindow()==Original)N.SetForegroundWindow(Handle);
        }finally{
            if(linked)AttachThreadInput(current,target,false);
        }
        if(N.GetForegroundWindow()==Handle)Edit.Focus();
    }
    protected override bool ProcessCmdKey(ref Message m,Keys k){if(k==Keys.Escape){Cancel(true);return true;}return base.ProcessCmdKey(ref m,k);}
    internal enum Start { Wait, Press, Recover }
    internal static Start DecideStart(long elapsed,bool held,bool sameContext,bool ready,bool busy){
        if(!held||!sameContext)return Start.Recover;
        if(ready&&!busy)return Start.Press;
        return elapsed<1500?Start.Wait:Start.Recover;
    }
    public bool Ready {get{return !ClosingNow&&!IsDisposed&&Edit.Focused&&N.GetForegroundWindow()==Handle;}}
    public void Listening(){title.Text="●  听写中   ·   松开后自动复制到剪贴板   ·   Esc 取消";}
    public bool CanRetry {get{return Manual&&!ClosingNow&&Edit.TextLength==0;}}
    [DllImport("user32.dll")]static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int w,int h,uint flags);
    public void LeaveForeground(){
        // Changing Form.TopMost can reactivate this window after the user switched away.
        SetWindowPos(Handle,new IntPtr(-2),0,0,0,0,0x13); // NOTOPMOST, NOSIZE | NOMOVE | NOACTIVATE
    }
    public void Recover(string reason){
        if(ClosingNow)return;
        Waiting=false;Manual=true;
        title.Width=retry.Left-title.Left-4;
        title.Text=reason+"  ·  Esc 取消";
        if(!CanRetry){SetManual("听写已中断，文字已保留  ·  Esc 取消");return;}
        copy.Visible=false;retry.Text="按住重试";retry.Visible=true;retry.BringToFront();
    }
    public void Finish(){retry.Visible=false;title.Width=copy.Right-title.Left;Manual=false;Waiting=true;ReleasedAt=N.Now;ScheduleCheck();title.Text="等待输入法提交文字…    Esc 取消";}
    void ScheduleCheck(){nextCheck=Rules.CheckAt(ReleasedAt,ChangedAt);}
    public int WaitInterval(long now){return (int)Math.Max(10,Math.Min(175,nextCheck-now));}
    void SetManual(string text){retry.Visible=false;Manual=true;Waiting=false;title.Width=copy.Left-title.Left-4;title.Text=text;copy.Visible=true;copy.BringToFront();}
    public void Check(){if(!Waiting||ClosingNow)return;if(!Ready){Recover("焦点已切换");return;}
        long now=N.Now;
        if(now<nextCheck)return;
        bool marked=Edit.Composing||Access.Marked(Edit.Handle);string text=Edit.Text;
        switch(Rules.Finish(!String.IsNullOrWhiteSpace(text),marked,now-ChangedAt,now-ReleasedAt,initial,N.GetClipboardSequenceNumber())){
        case Settle.Wait:
            // TextChanged will bring an empty panel forward. Bounded retries
            // handle IMEs that end composition without sending a change.
            nextCheck=ReleasedAt+Rules.SettleTimeoutMs;
            if(marked)nextCheck=Math.Min(nextCheck,now+100);
            break;
        case Settle.Copy: if(Clip.TryWrite(Handle,initial,text))Result("已复制听写结果");else SetManual("剪贴板变化或不可用，未自动复制");break;
        case Settle.Close:Recover("未收到转写");break;
        case Settle.Manual:SetManual(marked?"未确认转写已结束，请手动复制":"剪贴板已变化，请手动复制");break;}
    }
    public void Dismiss(bool restore){if(ClosingNow)return;ClosingNow=true;bool same=restore&&N.GetForegroundWindow()==Handle&&N.IsWindow(Original);
        Edit.Clear();if(same)N.SetForegroundWindow(Original);Close();Dispose();}
}
}
