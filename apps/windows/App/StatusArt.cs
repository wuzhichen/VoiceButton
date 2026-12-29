using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace VoiceButton {
internal static class StatusArt {
    public const int FrameMs=95;
    internal static readonly int[,] Frames={{3,9,3},{5,8,2},{7,5,3},{5,4,6},{3,6,7},{2,8,5},{3,9,3},{4,7,5},{5,5,7},{3,7,5}};
    [DllImport("user32.dll")]static extern bool SystemParametersInfo(uint action,uint param,out int value,uint flags);
    public static bool Animate {get{int on;return SystemParametersInfo(0x1042,0,out on,0)&&on!=0;}}
    public static Color Ink(){
        if(SystemInformation.HighContrast)return SystemColors.WindowText;
        try{
            object light=Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","SystemUsesLightTheme",0);
            if(light is int&&(int)light==1)return Color.Black;
        }catch(System.Security.SecurityException){}catch(UnauthorizedAccessException){}catch(System.IO.IOException){}
        return Color.White;
    }
    // IconArt.swift glyph coordinates, with top-left origin on a 20-unit square.
    public static Icon Glyph(int state,Color color){
        using(var b=new Bitmap(40,40))
        using(var g=Graphics.FromImage(b))
        using(var path=new GraphicsPath())
        using(var p=new Pen(color,1.8f))
        using(var brush=new SolidBrush(color)){
            g.ScaleTransform(2,2);g.SmoothingMode=SmoothingMode.AntiAlias;g.PixelOffsetMode=PixelOffsetMode.HighQuality;
            p.StartCap=p.EndCap=LineCap.Round;
            path.AddArc(3.6f,1.5f,12.8f,12.8f,180,180);
            path.AddArc(3.6f,5.7f,12.8f,12.8f,0,180);path.CloseFigure();g.DrawPath(p,path);
            switch(state){
                case -1:p.Width=2.4f;g.DrawLine(p,10,5.2f,10,8.8f);break;
                case -2:p.Width=2;g.DrawLine(p,8,7,8,13);g.DrawLine(p,12,7,12,13);break;
                case -3:p.Width=2;g.DrawLine(p,10,5.7f,10,10);g.FillEllipse(brush,8.9f,12.5f,2.2f,2.2f);break;
                default:
                    for(int i=0;i<3;i++){
                        float half=Frames[state,i]/2f;
                        g.DrawLine(p,7+3*i,9.5f-half,7+3*i,9.5f+half);
                    }
                    break;
            }
            IntPtr h=b.GetHicon();
            try{using(var icon=Icon.FromHandle(h))return (Icon)icon.Clone();}finally{N.DestroyIcon(h);}
        }
    }
    public static string Tooltip(string text){
        string title="VoiceButton · "+(text??"");
        return title.Length<=63?title:title.Substring(0,62)+"…";
    }
}
internal sealed partial class Controller {
    readonly Timer pulse=new Timer{Interval=StatusArt.FrameMs};
    Icon[] icons;
    int frame;
    bool animate;
    long nextTheme;
    Color ink;
    void LoadArt(){
        nextTheme=N.Now+2500;animate=StatusArt.Animate;
        Color color=StatusArt.Ink();if(icons!=null&&ink==color)return;
        var fresh=new Icon[3+StatusArt.Frames.GetLength(0)];
        for(int i=0;i<fresh.Length;i++)fresh[i]=StatusArt.Glyph(i-3,color);
        var old=icons;icons=fresh;ink=color;
        if(old!=null){RefreshTray();foreach(var icon in old)icon.Dispose();}
    }
    void DisposeArt(){pulse.Dispose();if(icons!=null)foreach(var icon in icons)icon.Dispose();}
    void RefreshTray(){
        if(tray==null||exiting)return;
        var current=CurrentChord;
        var active=output.ActiveChord;
        bool speaking=output.Owned!=0&&(gesture.Speaking||testing||panel!=null);
        bool missing=current==null;
        bool attention=output.Dirty&&!speaking||Available!=2||locked||asleep||missing;
        if(!speaking||!animate)frame=0;
        pulse.Enabled=speaking&&animate;
        int state=speaking?frame:paused?-2:attention?-3:-1;
        tray.Icon=icons[state+3];
        string text=speaking?"听写中 · "+(active!=null?active.ToString():N.KeyName(output.Owned)):paused?"已暂停":missing?"当前输入源未配置":attention?"监听或按键异常，请检查":N.ButtonName(cfg.Button)+" · "+cfg.Hold+" ms · "+current;
        string title=StatusArt.Tooltip(text);
        if(tray.Text!=title)tray.Text=title;
    }
}
}