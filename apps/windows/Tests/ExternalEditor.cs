using System;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace VoiceButton {
// A second copy of this test program, on the same private desktop. This
// editor never receives simulated input. Only the parent's hidden EDIT does.
internal static class ExternalEditor {
    internal static void Run(){
        using(var window=new Form{Size=new Size(550,190)})
        using(var stop=new Timer{Interval=12000}){
            TextBoxBase editor=Array.IndexOf(Environment.GetCommandLineArgs(),"--rich")>=0?
                (TextBoxBase)new RichTextBox():new TextBox{Multiline=true};
            editor.Dock=DockStyle.Fill;window.Controls.Add(editor);
            stop.Tick+=(s,e)=>window.Close();
            window.Shown+=(s,e)=>{window.Activate();editor.Focus();stop.Start();};
            Application.Run(window);
        }
    }
}

internal sealed partial class MouseSource {
    // Go through the actual routing and cached target checks, using a
    // synthetic device. No hook is registered by this test constructor.
    internal MouseSource(Probe sensor,Point point,int generation,bool utility){
        probe=sensor;stats=new Metrics{RawOk=true,HookOk=true};Generation=generation;
        cursor=()=>point;targetAt=ReadTarget;Enabled=Protect=true;GestureInput=utility;
    }
    internal void FixtureEdge(bool down,Point point){
        long now=N.Now;uint stamp=tickCount();
        var r=new N.Raw{flags=(ushort)(down?0x10:0x20)};r.h.device=(IntPtr)6;
        if(GestureInput)RouteRaw(r,now,stamp);
        RouteButton(down?0x207:0x208,3,point,now,stamp);
        if(!GestureInput)RouteRaw(r,now,stamp);
    }
    internal bool FixtureCopy(Point pt){
        foreach(bool down in new[]{true,false}){
            long now=N.Now;uint stamp=tickCount();
            var r=new N.Raw{flags=(ushort)(down?0x10:0x20)};
            if(!InjectedMiddle(down,now,stamp,0,pt))return false;
            RouteRaw(r,now,stamp);
        }
        return true;
    }
}

internal sealed partial class Controller {
    Process childEditor;
    MouseSource routed;
    LocalEdit receiver;
    int externalCase,externalStep,initialMatched,initialDowns,initialUps;
    bool externalKnown;
    string crossReport;
    void BeginDriverCheck(string report){
        crossReport=report;phase=19;started=N.Now;externalStep=0;
        initialMatched=m.Matched;initialReturns=diag.Editor.Returns;
        initialDowns=diag.Editor.Downs;initialUps=diag.Editor.Ups;
        routed=new MouseSource(probe,center,source.CurrentGeneration,true);
    }
    void TransferEvents(){
        Signal signal;while(routed.Queue.TryDequeue(out signal))source.Queue.Enqueue(signal);
        source.Captured=routed.Captured;Drain();
    }
    void RunDriverCheck(long elapsed){
        int[] times={500,570,670,740,1250};
        if(elapsed<times[externalStep])return;
        if(externalStep==4){
            int paired=m.Matched-initialMatched,enters=diag.Editor.Returns-initialReturns;
            int downs=diag.Editor.Downs-initialDowns,ups=diag.Editor.Ups-initialUps;
            bool ok=paired==4&&enters==1&&downs==0&&ups==0&&
                last.Contains(" ms · 已发送一次普通 Enter")&&!gesture.Pending&&verify==null;
            crossReport+=" driver[paired="+paired+" Enter="+enters+" clicks="+downs+"/"+ups+" recent="+last+"]";
            routed.Dispose();routed=null;
            if(ok)BeginExternal(crossReport);else Complete(false,crossReport);
            return;
        }
        bool down=externalStep++%2==0;
        routed.FixtureEdge(down,center);TransferEvents();
        if(!down){
            if(!routed.FixtureCopy(center)){Complete(false,"tool copy escaped");return;}
            TransferEvents();
        }
    }
    void BeginExternal(string report){
        crossReport=report;phase=18;started=N.Now;externalStep=-1;
        receiver=new LocalEdit();var sinkHandle=receiver.Handle;
        var args="--local-window --external-editor"+(externalCase==1?" --rich":"");
        childEditor=Process.Start(new ProcessStartInfo(Application.ExecutablePath,args){UseShellExecute=false,CreateNoWindow=true});
        probe.OfflineChild=childEditor.Id;
    }
    void CloseExternal(){
        if(routed!=null){routed.Dispose();routed=null;}
        if(receiver!=null){receiver.Dispose();receiver=null;}
        if(childEditor!=null){
            if(!childEditor.HasExited)childEditor.CloseMainWindow();
            childEditor.Dispose();childEditor=null;probe.OfflineChild=-1;
        }
    }
    bool ReceiveExternal(bool enter){
        if(receiver==null||receiver.IsDisposed||childEditor==null||childEditor.HasExited)return false;
        var h=receiver.Handle;
        SendMessage(h,enter?0x100:0x207,(IntPtr)(enter?13:16),(IntPtr)1);
        SendMessage(h,enter?0x101:0x208,(IntPtr)(enter?13:0),IntPtr.Zero);
        return true;
    }
    void RunExternal(long elapsed){
        string label=externalCase==0?" Edit":" RichEdit";
        if(childEditor.HasExited){Complete(false,label+" fixture exited");return;}
        if(externalStep==-1){
            if(elapsed>4000){Complete(false,label+" missing child");return;}
            if(!N.UseTestChild(childEditor))return;
            probe.Changed();externalStep=0;started=N.Now;return;
        }
        if(externalStep==0){
            var v=probe.Latest;
            if(elapsed>4000){Complete(false,label+" probe timeout "+v.Why);return;}
            if(elapsed<450||v.T.Pid!=childEditor.Id||!v.T.Valid||v.Rect.IsEmpty)return;
            center=new Point(v.Rect.Left+20,v.Rect.Top+20);
            var f=probe.Current(center,cfg.Key);
            var direct=Access.Composition(f.Focus);
            if(!f.Valid||!f.Edit||!f.OverEditor||f.Selection||f.Compose||f.Busy||f.Pid!=childEditor.Id||
               f.Pid==N.Self||f.Focus==probe.Practice||direct==true||f.UnknownComposition==direct.HasValue){
                Complete(false,label+" unexpected editor metadata "+v.Why);return;
            }
            externalKnown=direct==false;
            crossReport+=label+"[edit="+f.Edit+" selection="+f.Selection+" hit="+f.OverEditor+" unknownIme="+f.UnknownComposition+
                " directIMM="+direct.HasValue;
            initialMatched=m.Matched;
            routed=new MouseSource(probe,center,source.CurrentGeneration,externalCase!=0);
            externalStep=1;started=N.Now;return;
        }
        int[] times={0,20,90,190,260,850};
        if(elapsed<times[externalStep])return;
        if(externalStep==5){
            int paired=m.Matched-initialMatched;
            crossReport+=" paired="+paired+" Enter="+receiver.Returns+" clicks="+receiver.Ups+" recent="+last+"]";
            int clicks=externalKnown?0:2;
            bool ok=paired==4&&receiver.Returns==(externalKnown?1:0)&&receiver.Downs==clicks&&receiver.Ups==clicks&&
                last.Contains(externalKnown?" ms · 已发送一次普通 Enter":" ms · 组字状态未知");
            CloseExternal();
            if(externalCase++==0){firstExternalOk=ok;BeginExternal(crossReport);return;}
            Complete(firstExternalOk&&ok,crossReport);return;
        }
        bool down=externalStep++%2!=0;
        routed.FixtureEdge(down,center);
        TransferEvents();
    }
    bool firstExternalOk;
}
}
