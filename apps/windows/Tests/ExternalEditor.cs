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
            window.Shown+=(s,e)=>{
                window.Activate();editor.Focus();
                if(Array.IndexOf(Environment.GetCommandLineArgs(),"--selected")>=0){
                    editor.Text="xx";editor.Select(0,1);
                }
                stop.Start();
            };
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
    internal void FixtureIme(bool shown){
        OnEvent(IntPtr.Zero,shown?0x8027u:0x8028u,probe.Latest.T.Focus,0,0,0,tickCount());
    }
}

internal sealed partial class Controller {
    Process childEditor;
    MouseSource routed;
    LocalEdit receiver;
    int externalCase,externalStep,initialMatched,initialDowns,initialUps;
    bool externalKnown;
    bool Rich{get{return externalCase%2==1;}}
    bool Selected{get{return externalCase>=2;}}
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
        var args="--local-window --external-editor"+(Rich?" --rich":"")+(Selected?" --selected":"");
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
        string label=Rich?" RichEdit":" Edit";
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
            if(!f.Valid||!f.Edit||!f.OverEditor||f.Selection!=Selected||f.Editor==Selected||f.Compose||f.Busy||f.Pid!=childEditor.Id||
               f.Pid==N.Self||f.Focus==probe.Practice||direct==true||f.UnknownComposition==direct.HasValue){
                Complete(false,label+" unexpected editor metadata "+v.Why);return;
            }
            externalKnown=direct==false;
            crossReport+=label+"[edit="+f.Edit+" selection="+f.Selection+" hit="+f.OverEditor+" unknownIme="+f.UnknownComposition+
                " directIMM="+direct.HasValue;
            initialMatched=m.Matched;
            routed=new MouseSource(probe,center,source.CurrentGeneration,Rich);
            externalStep=1;started=N.Now;return;
        }
        if(externalStep>=6){CheckExternalIme(elapsed);return;}
        int[] times={0,20,90,216,286,850};
        if(elapsed<times[externalStep])return;
        if(externalStep==5){
            int paired=m.Matched-initialMatched;
            crossReport+=" paired="+paired+" Enter="+receiver.Returns+" clicks="+receiver.Ups+" recent="+last;
            int clicks=Selected?2:0;
            string why=Selected?"有选区或选区未知":externalKnown?"已发送一次普通 Enter":"已发送 Enter · 组字未知";
            if(paired!=4||receiver.Returns!=(Selected?0:1)||receiver.Downs!=clicks||receiver.Ups!=clicks||
               !last.Contains(" ms · "+why)||gesture.Pending||verify!=null){Complete(false,crossReport+"]");return;}
            if(Selected){FinishExternal();return;}
            int canceled=CheckCanceledReturns();
            if(canceled!=5){Complete(false,crossReport+" canceled="+canceled);return;}
            // Change the live IME after an otherwise eligible pair reached
            // the async queue. Do not send an interruption to the controller:
            // the refreshed snapshot / final live read must veto on its own.
            var target=probe.Current(center,cfg.Key);
            if(!target.Editor||target.Pid!=childEditor.Id){Complete(false,"lost fixture editor");return;}
            var first=new Stroke{Point=center,T=target,Device=6};
            var second=new Stroke{Point=center,T=target,Device=6,First=first};
            recentUp=N.Now;lastInput=Access.LastInput();
            Return(second,gesture.Ticket,recentUp);
            if(verify==null||lastInput==0){Complete(false,"external verification did not arm");return;}
            probe.Ime(true);
            externalStep=6;started=N.Now;return;
        }
        bool down=externalStep++%2!=0;
        routed.FixtureEdge(down,center);
        TransferEvents();
        if(!down&&Rich){
            if(!routed.FixtureCopy(center)){Complete(false,"unblocked fixture replay");return;}
            TransferEvents();
        }
    }
    void CheckExternalIme(long elapsed){
        if(externalStep==6){
            if(verify!=null&&elapsed<500)return;
            var active=probe.Current(center,cfg.Key);
            if(verify!=null||N.Now>verifyBy||probe.Latest.Pass<pass||!active.Valid||!active.Compose||active.Editor||
               receiver.Returns!=1||receiver.Downs!=0||receiver.Ups!=0){
                Complete(false,crossReport+" live IME veto failed");return;
            }
            probe.Ime(false);externalStep=7;started=N.Now;return;
        }
        if(elapsed>2000){Complete(false,crossReport+" IME did not settle");return;}
        var f=probe.Current(center,cfg.Key);
        if(elapsed<300||!f.Editor||f.Pid!=childEditor.Id)return;
        // Exercise the production WinEvent handler with a start/end pair
        // between taps. The first tap must be gone even after IME end.
        routed.FixtureEdge(true,center);TransferEvents();
        routed.FixtureEdge(false,center);TransferEvents();
        if(!gesture.Pending||gesture.Active){Complete(false,"missing first tap before IME");return;}
        routed.FixtureIme(true);routed.FixtureIme(false);TransferEvents();
        if(gesture.Pending||verify!=null||receiver.Returns!=1||receiver.Downs!=0||receiver.Ups!=0){
            Complete(false,crossReport+" IME interruption not honored");return;
        }
        crossReport+=" canceled=5/5 activeVeto=1 betweenVeto=1";
        FinishExternal();
    }
    void FinishExternal(){
        crossReport+="]";CloseExternal();
        if(++externalCase<4)BeginExternal(crossReport);
        else Complete(true,crossReport);
    }
}
}
