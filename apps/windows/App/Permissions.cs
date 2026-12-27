using System;
using System.Drawing;
using System.Windows.Forms;
namespace VoiceButton {
internal sealed class Permissions:Form {
    readonly Timer clock=new Timer{Interval=500};
    readonly Label summary,note;
    readonly Label[] rows=new Label[2];
    readonly Func<bool> mouse,events,paused;
    public Permissions(Func<bool> hook,Func<bool> focus,Func<bool> suspended,Action retry,Action diagnose){
        mouse=hook;events=focus;paused=suspended;
        Look.Form(this,504,356,"VoiceButton · 权限检查");
        Look.Label(this,"权限检查",24,14,230,36,15.75f,Look.Ink,true);
        summary=Look.Label(this,"",276,19,204,28,10,Look.Soft,false);summary.TextAlign=ContentAlignment.MiddleRight;
        for(int i=0;i<2;i++){
            int y=66+i*72;
            Controls.Add(new Panel{Bounds=new Rectangle(24,y,456,1),BackColor=SystemColors.ControlLight});
            rows[i]=Look.Label(this,"",24,y+6,330,29,11,Look.Ink,true);
            Look.Label(this,i==0?"低层鼠标钩子和原始输入注册":"前台窗口、焦点与输入法事件监听",24,y+35,330,26,9,Look.Soft,false);
            Look.Button(this,"查看诊断",372,y+18,108,diagnose);
        }
        note=Look.Label(this,"",24,214,456,79,9.5f,Look.Soft,false);
        Look.Button(this,"重新检测",24,303,108,()=>{retry();RefreshState();});
        Look.Button(this,"关闭",380,303,100,Close);
        clock.Tick+=(o,e)=>RefreshState();FormClosed+=(o,e)=>clock.Dispose();
        RefreshState();clock.Start();ResumeLayout(true);
    }
    void RefreshState(){
        bool[] ok={mouse(),events()};int count=0;
        for(int i=0;i<2;i++){
            if(ok[i])count++;
            rows[i].Text=(ok[i]?"✓  ":"!  ")+(i==0?"鼠标监听":"焦点与组字")+" · "+(ok[i]?"可用":"不可用");
            rows[i].ForeColor=ok[i]?Color.FromArgb(15,119,67):Color.FromArgb(169,81,0);
        }
        summary.Text=count+" / 2 项可用";
        note.Text="Windows 无需单独授予这两项权限。这里只检查监听注册，无法保证对高权限窗口发键或语音工具可用。\n"+
            (paused()?"手势已暂停，可在托盘选择“继续使用”。":count==2?"请在本地练习框核对鼠标和快捷键。":"双击发送已停用，请重新检测或查看诊断。");
    }
}
internal sealed partial class Controller {
    Permissions access;
    bool MouseReady {get{return m.HookOk&&m.RawOk;}}
    bool EventsReady {get{return source!=null&&source.EventsOk;}}
    int Available {get{return (MouseReady?1:0)+(EventsReady?1:0);}}
    void ShowAccess(){
        if(exiting||panel!=null||output.Dirty)return;
        if(access==null||access.IsDisposed)access=new Permissions(()=>MouseReady,()=>EventsReady,()=>paused,Connect,ShowDiag);
        access.Show();access.WindowState=FormWindowState.Normal;access.Activate();
    }
}
}