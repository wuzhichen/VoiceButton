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
        if(expected==0||String.IsNullOrWhiteSpace(text)||text.IndexOf('\0')>=0||window!=N.GetForegroundWindow())return false;
        IntPtr mem=GlobalAlloc(0x42,(UIntPtr)checked((uint)(text.Length+1)*2));if(mem==IntPtr.Zero)return false;
        try{IntPtr p=GlobalLock(mem);if(p==IntPtr.Zero)return false;
            try{Marshal.Copy(text.ToCharArray(),0,p,text.Length);}finally{GlobalUnlock(mem);}
            if(!OpenClipboard(window))return false;
            try {if(N.GetClipboardSequenceNumber()!=expected||N.GetForegroundWindow()!=window||!EmptyClipboard())return false;
                if(SetClipboardData(13,mem)==IntPtr.Zero)return false;mem=IntPtr.Zero;return true;
            }finally{CloseClipboard();}
        }finally{if(mem!=IntPtr.Zero)GlobalFree(mem);}
    }
}
internal sealed class Capture:Form {
    public readonly LocalEdit Edit=new LocalEdit();readonly Label title;readonly Button copy;readonly uint initial;public readonly IntPtr Original;
    public long ChangedAt,ReleasedAt,ShownAt;public bool Waiting,Manual,ClosingNow;
    public Action<bool> Cancel;public Action<string> Result;
    public Capture(IntPtr parent){Original=parent;initial=N.GetClipboardSequenceNumber();Look.Form(this,450,118,"VoiceButton  |  临时听写");
        ShowInTaskbar=false;TopMost=true;MinimizeBox=false;FormBorderStyle=FormBorderStyle.FixedToolWindow;KeyPreview=true;StartPosition=FormStartPosition.Manual;
        title=Look.Label(this,"正在准备临时听写…   ·   Esc 取消",14,3,422,31,9.5f,Look.Accent,true);
        Edit.SetBounds(14,38,422,68);Edit.AccessibleName="临时听写";Surface.Editor(this,Edit);Edit.TextChanged+=(o,e)=>ChangedAt=N.Now;
        copy=Look.Button(this,"手动复制",342,2,94,()=>{if(!Manual||Edit.Composing||String.IsNullOrWhiteSpace(Edit.Text))return;
            if(Clip.TryWrite(Handle,N.GetClipboardSequenceNumber(),Edit.Text))Result("已手动复制");else SetManual("剪贴板不可用，请选中文字后手动复制");});copy.Visible=false;
        Load+=(o,e)=>{var area=Screen.FromPoint(Cursor.Position).WorkingArea;Location=new Point(area.Left+(area.Width-Width)/2,area.Bottom-Height-85);ShownAt=ChangedAt=N.Now;};
        Shown+=(o,e)=>{if(!ClosingNow)Edit.Focus();};
        FormClosing+=(o,e)=>{if(ClosingNow)return;e.Cancel=true;BeginInvoke(new Action(()=>{if(!ClosingNow)Cancel(true);}));};
        Deactivate+=(o,e)=>{if(!ClosingNow&&!Manual)BeginInvoke(new Action(()=>{if(!ClosingNow&&!Manual&&N.GetForegroundWindow()!=Handle)Cancel(false);}));};
        ResumeLayout(true);
    }
    protected override bool ProcessCmdKey(ref Message m,Keys k){if(k==Keys.Escape){Cancel(true);return true;}return base.ProcessCmdKey(ref m,k);}
    public bool Ready {get{return !ClosingNow&&!IsDisposed&&Edit.Focused&&N.GetForegroundWindow()==Handle;}}
    public void Listening(){title.Text="●  听写中   ·   松开后自动复制到剪贴板   ·   Esc 取消";}
    public void Finish(){Waiting=true;ReleasedAt=N.Now;title.Text="等待输入法提交文字…    Esc 取消";}
    void SetManual(string text){Manual=true;Waiting=false;title.Width=copy.Left-title.Left-4;title.Text=text;copy.Visible=true;copy.BringToFront();TopMost=false;}
    public void Check(){if(!Waiting||ClosingNow)return;if(!Ready){Cancel(false);return;}
        long now=N.Now;bool marked=Edit.Composing||Access.Marked(Edit.Handle);string text=Edit.Text;
        switch(Rules.Finish(!String.IsNullOrWhiteSpace(text),marked,now-ChangedAt,now-ReleasedAt,initial,N.GetClipboardSequenceNumber())){
        case Settle.Copy: if(Clip.TryWrite(Handle,initial,text))Result("已复制听写结果");else SetManual("剪贴板变化或不可用，未自动复制");break;
        case Settle.Close:Result("未收到转写，剪贴板未改动");break;
        case Settle.Manual:SetManual(marked?"未确认转写已结束，请手动复制":"剪贴板已变化，请手动复制");break;}
    }
    public void Dismiss(bool restore){if(ClosingNow)return;ClosingNow=true;bool same=restore&&N.GetForegroundWindow()==Handle&&N.IsWindow(Original);
        Edit.Clear();if(same)N.SetForegroundWindow(Original);Close();Dispose();}
}
}
