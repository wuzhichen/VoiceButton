using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
namespace VoiceButton {
internal sealed class Metrics {
    public int HookDown,HookUp,Wheel,RawDown,RawUp,RawWheel,Tagged,Other,Matched,VoiceDown,VoiceUp,Enter,Replayed,LastDevice,Physical,PhysicalUp;
    public long LLAt,RawAt,LastLL,LastRaw,Delta,LLDuration,RawDuration;
    public bool HookOk,RawOk;
    readonly Dictionary<IntPtr,int> ids=new Dictionary<IntPtr,int>();int counter;
    public int Device(IntPtr dev){if(dev==IntPtr.Zero)return 0;int n;if(!ids.TryGetValue(dev,out n))ids.Add(dev,n=++counter);return n;}
    public void Remove(IntPtr dev){ids.Remove(dev);}
    public void Standard(bool down,long at){if(down){HookDown++;LLAt=at;}else{HookUp++;LLDuration=at-LLAt;}LastLL=at;}
    public void Raw(bool down,long at,int id){if(down){RawDown++;RawAt=at;}else{RawUp++;RawDuration=at-RawAt;}LastRaw=at;LastDevice=id;Delta=LastRaw-LastLL;}
}
internal class LocalEdit:TextBox {
    public int Downs,Ups,Returns; public bool Composing; public event Action<bool> Composition;
    public LocalEdit(){Multiline=true;AcceptsReturn=true;ScrollBars=ScrollBars.Vertical;MaxLength=0;Font=new Font("Microsoft YaHei UI",11f);}
    protected override void WndProc(ref Message m){if(m.Msg==0x207||m.Msg==0x209)Downs++;if(m.Msg==0x208)Ups++;if(m.Msg==0x100&&m.WParam.ToInt32()==13)Returns++;bool before=Composing;if(m.Msg==0x10D)Composing=true;if(m.Msg==0x10E||m.Msg==8)Composing=false;if(before!=Composing&&Composition!=null)Composition(Composing);base.WndProc(ref m);}
}
internal static class Look {
    static Icon appIcon;
    static bool appIconLoaded;
    public static bool Dark {get;private set;}
    public static Color Bg {get;private set;}
    public static Color Ink {get;private set;}
    public static Color Soft {get;private set;}
    public static Color Field {get;private set;}
    public static Color Line {get;private set;}
    public static Color Hover {get;private set;}
    public static Color Pressed {get;private set;}
    public static Color Accent {get;private set;}
    public static Color OnAccent {get;private set;}
    public static Color Warning {get;private set;}
    static Look(){Refresh();}
    static bool ReadDark(){
        try{
            object light=Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","AppsUseLightTheme",1);
            return light is int&&(int)light==0;
        }catch(UnauthorizedAccessException){}catch(System.Security.SecurityException){}catch(System.IO.IOException){}
        return false;
    }
    internal static Color Gray(bool dark,int day,int night){
        int level=dark?night:day;return Color.FromArgb(level,level,level);
    }
    static Color Tone(int day,int night,Color accessible){
        return SystemInformation.HighContrast?accessible:Gray(Dark,day,night);
    }
    public static bool Refresh(){return Apply(ReadDark());}
    internal static bool Apply(bool dark){
        bool prevDark=Dark;Color prevBg=Bg;
        Dark=dark;
        Bg=Tone(243,32,SystemColors.Window);Ink=Tone(27,245,SystemColors.WindowText);
        Soft=Tone(87,190,SystemColors.WindowText);Field=Tone(255,45,SystemColors.Window);
        Line=Tone(207,78,SystemColors.WindowFrame);Hover=Tone(231,58,SystemColors.Highlight);
        Pressed=Tone(218,70,SystemColors.Highlight);Accent=Tone(36,240,SystemColors.Highlight);
        OnAccent=Tone(255,26,SystemColors.HighlightText);Warning=SystemInformation.HighContrast?SystemColors.WindowText:
            (Dark?Color.FromArgb(255,188,104):Color.FromArgb(169,81,0));
        return prevDark!=Dark||prevBg!=Bg;
    }
    internal static Icon AppIcon(){
        if(!appIconLoaded){
            appIconLoaded=true;
            try{appIcon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);}catch{}
        }
        return appIcon;
    }
    public static Label Label(Control p,string text,int x,int y,int w,int h,float size,Color color,bool bold){var l=new Label{Text=text,Bounds=new Rectangle(x,y,w,h),Font=new Font("Microsoft YaHei UI",size,bold?FontStyle.Bold:FontStyle.Regular),ForeColor=color,TextAlign=ContentAlignment.MiddleLeft,UseMnemonic=false};p.Controls.Add(l);return l;}
    public static Button Button(Control p,string s,int x,int y,int width,Action action){var b=new SoftButton{Text=s,Bounds=new Rectangle(x,y,width,34),FlatStyle=FlatStyle.Flat,BackColor=Field,ForeColor=Ink,Font=new Font("Microsoft YaHei UI",9.3f)};b.FlatAppearance.BorderColor=Line;b.Click+=(o,e)=>action();p.Controls.Add(b);return b;}
    public static void Form(Form f,int w,int h,string title){f.SuspendLayout();f.HandleCreated+=(o,e)=>Surface.Corners(f);f.AutoScaleDimensions=new SizeF(96,96);f.AutoScaleMode=AutoScaleMode.Dpi;f.Text=title;f.BackColor=Bg;f.ForeColor=Ink;f.ClientSize=new Size(w,h);f.MaximizeBox=false;f.FormBorderStyle=FormBorderStyle.FixedSingle;f.StartPosition=FormStartPosition.CenterScreen;var icon=AppIcon();if(icon!=null)f.Icon=icon;}
}
internal sealed class Diagnostics:Form {
    public readonly LocalEdit Editor=new LocalEdit();
    readonly Label state,counts,result;readonly Button mode; readonly Timer ticker=new Timer{Interval=125};readonly Metrics m;int baseline;bool held;readonly Func<int[]> keys;readonly Func<bool> observing;readonly Func<string> status;readonly Func<string> details;
    public Diagnostics(Metrics stats,Func<int> target,Func<bool> observe,Action flip,Func<string> stateText,Func<string> extra,Action exit):this(stats,()=>{int k=target();return k==0?new int[0]:new[]{k};},observe,flip,stateText,extra,exit){}
    public Diagnostics(Metrics stats,Func<int[]> target,Func<bool> observe,Action flip,Func<string> stateText,Func<string> extra,Action exit){
        m=stats;keys=target;observing=observe;status=stateText;details=extra;
        Look.Form(this,624,522,"VoiceButton  |  本机诊断");
        Look.Label(this,"本机诊断",24,13,164,40,16,Look.Ink,true);
        Look.Label(this,"只显示计数，不保存文字或录音",286,18,314,30,9.5f,Look.Soft,false).TextAlign=ContentAlignment.MiddleRight;
        state=Look.Label(this,"",24,57,576,40,10,Look.Ink,true);state.BackColor=Look.Field;state.Padding=new Padding(10,0,0,0);
        counts=Look.Label(this,"",24,104,580,94,9.6f,Look.Ink,false);
        Look.Label(this,"本地练习框",24,203,130,28,11,Look.Ink,true);
        Look.Label(this,"这里没有发送按钮。双击换行仅在手势模式下生效。",153,203,450,28,9.2f,Look.Soft,false);
        Editor.Bounds=new Rectangle(24,239,576,111);Editor.TabIndex=0;Editor.AccessibleName="本地练习框";Surface.Editor(this,Editor);
        result=Look.Label(this,"",24,352,580,30,9.2f,Look.Soft,false);
        Look.Label(this,"在框内按住实物快捷键说一句，松手。确认手势已启用，长按鼠标说第二句。\n最后短按一次、快速双击一次，并滚动滚轮。测试结束后可清空练习框。",24,384,580,62,9.6f,Look.Ink,false);
        mode=Look.Button(this,"",24,466,172,flip==null?(Action)(()=>{}):()=>{flip();Editor.Focus();RefreshState();});mode.Enabled=flip!=null;mode.BackColor=Look.Accent;mode.ForeColor=Look.OnAccent;mode.FlatAppearance.BorderSize=0;
        Look.Button(this,"清空练习框",208,466,112,()=>{Editor.Clear();Editor.Focus();baseline=0;});
        Look.Button(this,"返回托盘",375,466,108,Close);Look.Button(this,"退出程序",494,466,106,exit);
        ticker.Tick+=(o,e)=>RefreshState();Shown+=(o,e)=>{Editor.Focus();RefreshState();ticker.Start();};FormClosed+=(o,e)=>{ticker.Dispose();Editor.Clear();};ResumeLayout(true);
    }
    void RefreshState(){if(IsDisposed)return;int[] ks=keys();bool now=N.HeldAll(ks);if(now&&!held){m.Physical++;baseline=Editor.TextLength;}if(!now&&held)m.PhysicalUp++;held=now;
        mode.Text=observing()?"启用鼠标手势":"切换为只观察";state.Text=(observing()?"只观察  ·  ":"手势模式  ·  ")+status();
        counts.Text=String.Format("低层鼠标  {0}    按 / 松  {1} / {2}    持续 {3} ms    滚动 {4}    合成 {5}\n原始输入  {6}    按 / 松  {7} / {8}    持续 {9} ms    滚动 {10}    设备 {11}    Δ {12} ms\n{13}  {14}    观测 {15} / {16}    程序按 / 松  {17} / {18}    Enter {19}    重放 {20}\n{21}",m.HookOk?"正常":"不可用",m.HookDown,m.HookUp,m.LLDuration,m.Wheel,m.Other,m.RawOk?"正常":"不可用",m.RawDown,m.RawUp,m.RawDuration,m.RawWheel,m.LastDevice==0?"未知":"#"+m.LastDevice,m.LastLL==0?0:m.Delta,N.ChordName(ks),now?"按下":"松开",m.Physical,m.PhysicalUp,m.VoiceDown,m.VoiceUp,m.Enter,m.Replayed,details());
        result.Text=String.Format("当前 {0} 字符  ·  变化 {1:+0;-0;0}  ·  收到中键 {2} / {3}  ·  收到 Enter {4}  ·  {5}",Editor.TextLength,Editor.TextLength-baseline,Editor.Downs,Editor.Ups,Editor.Returns,Editor.Composing?"组字中":(Editor.Focused?"光标在框内":"请点入练习框"));
    }
}
}
