using System;
using System.Runtime.InteropServices;
using System.Drawing;
using System.Windows.Forms;
namespace VoiceButton {
internal static class Pipeline {
    [STAThread] static void Main(){Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);using(var c=new Controller(true)){c.RunLocal();Application.Run(c);}}
}
// Compile-only lab. Feed ordered hook/Raw messages after permission checks.
// The production controller runs but all output is redirected to this process's own local edit.
internal sealed partial class Controller {
    readonly System.Windows.Forms.Timer steps=new System.Windows.Forms.Timer{Interval=25};long started;int phase;int voice;int ended;Point center;
    public void RunLocal(){source.Enabled=false;diag.Text="VoiceButton  |  本地链路自测";started=N.Now;steps.Tick+=(o,e)=>Simulate();steps.Start();}
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr SendMessage(IntPtr w,int msg,IntPtr a,IntPtr b);
    void Simulate(){if(diag.IsDisposed||exiting){steps.Stop();return;}long elapsed=N.Now-started;
        if(phase==0){if(elapsed<350||!m.HookOk||!probe.Latest.T.Valid||!diag.Editor.Focused)return;
            paused=false;cfg.Double=true;cfg.Hold=180;cfg.Button=3;Apply();source.Enabled=false;
            center=diag.Editor.PointToScreen(new Point(16,16));if(!probe.Current(center,cfg.Key).Editor){last="测试中止：练习框未获得可编辑焦点";steps.Stop();return;}phase++;started=N.Now;return;}
        if(!diag.Editor.Focused){last="测试中止：离开练习框";steps.Stop();return;}
        int[] due={0,10,80,195,260,850,920,1610,2000,2350};if(elapsed<due[phase])return;
        if(phase==9){steps.Stop();source.Captured=0;bool ok=diag.Editor.Returns==1&&diag.Editor.Lines.Length==2&&diag.Editor.Downs==1&&diag.Editor.Ups==1&&voice==1&&ended==1&&m.Matched==8;last=(ok?"通过":"失败")+"  点击 "+diag.Editor.Downs+" / "+diag.Editor.Ups+"   换行 "+diag.Editor.Returns+"   语音模拟 "+voice+" / "+ended+"    配对 "+m.Matched;paused=true;Apply();return;}
        bool down=phase%2==1;source.Captured=down?1:0;
        var a=new Signal{Type=down?SignalType.Down:SignalType.Up,Point=center,Generation=source.CurrentGeneration,At=N.Now,Target=probe.Current(center,cfg.Key)};
        var b=new Signal{Type=down?SignalType.RawDown:SignalType.RawUp,Generation=source.CurrentGeneration,At=N.Now,Device=6};
        source.Queue.Enqueue(down?a:b);source.Queue.Enqueue(down?b:a);phase++;Drain();}
    bool LocalClick(){if(diag.IsDisposed||!diag.Editor.Focused)return false;SendMessage(diag.Editor.Handle,0x207,(IntPtr)16,IntPtr.Zero);SendMessage(diag.Editor.Handle,0x208,IntPtr.Zero,IntPtr.Zero);return true;}
    bool LocalEnter(){if(diag.IsDisposed||!diag.Editor.Focused)return false;N.PostMessage(diag.Editor.Handle,0x100,(IntPtr)13,(IntPtr)1);N.PostMessage(diag.Editor.Handle,0x101,(IntPtr)13,(IntPtr)unchecked((int)0xc0000001));return true;}
}
}
