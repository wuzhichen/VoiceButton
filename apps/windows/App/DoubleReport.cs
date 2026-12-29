using System;
using System.Drawing;

namespace VoiceButton {
// Display only. No part of the gesture decision reads the previous tap,
// its displayed interval, or the reason retained for the tray.
internal sealed class DoubleReport {
    const int DisplayWindowMs=2000;
    Stroke previous;
    string previousReason;
    string interval="";
    bool checking;
    public string Text{get;private set;}
    public Action<string> Show;
    void Write(string text){
        Text=text;
        if(Show!=null)Show(text);
    }
    public void Forget(){previous=null;previousReason=null;}
    public void Expire(long now){if(previous!=null&&now-previous.At>DisplayWindowMs)Forget();}
    public bool Describes(Stroke s){return previous==s;}
    public void Move(Point p){if(previous!=null&&!previous.Near(p))Forget();}
    public void Interrupted(string reason){
        Forget();
        Finish(reason);
    }
    public void Finish(string reason){
        if(!checking)return;
        checking=false;
        Write(interval+reason);
    }
    public void Unavailable(bool composing){
        Forget();Write(composing?"正在组字，未发送":"未确认焦点或编辑状态");
    }
    public static string Reason(Target t){
        if(t==null||!t.Valid||t.Layout==0||t.Id.Length==0)return "未确认焦点或编辑状态";
        if(t.Compose)return "正在组字";
        if(!t.Edit)return "无法确认可编辑状态";
        if(t.Selection)return "有选区或选区未知";
        if(t.Busy)return "按键占用";
        if(!t.OverEditor||t.Hit==IntPtr.Zero)return "未命中输入框";
        return null;
    }
    public static string Sent(Stroke s,Target current){
        bool unknown=s.UnknownComposition||current.UnknownComposition||s.First!=null&&s.First.UnknownComposition;
        return unknown?"已发送 Enter · 组字未知":"已发送一次普通 Enter";
    }
    public void Short(Stroke s,Target current,Target observed,bool paired,int limit,bool cooling){
        var old=previous;string prior=previousReason;Forget();interval="";
        if(!paired){Write("未识别双击 · 设备未确认");return;}
        bool trusted=s.Timed&&s.T.Valid&&s.T.Hit!=IntPtr.Zero&&s.T.Same(current)&&current.Valid&&
            (observed==null||observed.Valid&&s.T.Same(observed)&&s.T.Hit==observed.Hit);
        long gap=old==null?0:s.At-old.At;
        if(trusted&&old!=null&&old.Device==s.Device&&old.T.Same(s.T)&&old.T.Hit==s.T.Hit&&
           old.Near(s.Point)&&gap>0&&gap<=DisplayWindowMs)interval=gap+" ms · ";
        if(s.First!=null){
            checking=true;Write(interval+"双击复核中");return;
        }
        string why=Reason(s.T)??Reason(current)??(observed==null?null:Reason(observed));
        if(why==null&&(s.T.ImeRevision!=current.ImeRevision||observed!=null&&s.T.ImeRevision!=observed.ImeRevision||
           interval!=""&&old.T.ImeRevision!=s.T.ImeRevision))why="输入法状态变化";
        if(trusted&&!cooling){previous=s;previousReason=why;}
        if(interval!=""&&gap>limit){
            Write(interval+"间隔超过 "+limit+" ms"+(why==null?"":" · "+why));return;
        }
        Write(interval+(why??(interval==""?null:prior)??(cooling?"双击冷却中":"未识别双击")));
    }
}
}
