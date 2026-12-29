using System;
using System.Drawing;
namespace VoiceButton {
// Only monotonically increasing timestamps enter this state machine. It has one owner thread.
internal sealed class Target {
    public IntPtr Window,Focus,Hit; public int Pid; public uint Layout; public long Revision,ImeRevision;
    public string Id=""; public bool Valid,Edit,Voice,Shell,Selection=true,Compose,UnknownComposition,Busy,OverEditor;
    // A missing composition signal alone is allowed for double Enter. A
    // positive signal always vetoes, including after an unknown snapshot.
    public bool Editor {get{return Valid&&Layout!=0&&Edit&&!Compose&&!Busy&&!Selection&&OverEditor&&Id.Length!=0;}}
    public bool Same(Target b){return b!=null && Window==b.Window && Focus==b.Focus && Pid==b.Pid && Layout==b.Layout && Revision==b.Revision && Id==b.Id;}
    public bool SameClick(Target b){return b!=null && Window==b.Window && Focus==b.Focus && Pid==b.Pid && Layout==b.Layout && Revision==b.Revision && Hit==b.Hit && !b.Busy;}
    public Target Copy(){return (Target)MemberwiseClone();}
}
internal sealed class Stroke { public long At; public int Device; public Point Point; public Target T; public double Limit=10; public bool Marked,Passthrough;
    // A pending Enter keeps both down positions through the asynchronous
    // editor check. The second click cannot move the first click's radius.
    public Stroke First;
    public bool Timed,UnknownComposition;
    public bool Near(Point p){return Rules.Near(Point,p,Limit);}
    public bool NearPair(Point p){return Near(p)&&(First==null||First.Near(p));}
    public bool SameEditor(Target f){return T.Editor&&T.Hit!=IntPtr.Zero&&T.Same(f)&&f.Editor&&T.Hit==f.Hit&&T.ImeRevision==f.ImeRevision;}
}
internal interface IEffects {
    bool Begin(Stroke s); void End(bool normal); void Click(Stroke s); void Return(Stroke s,long ticket,long at); void Invalidate();
}
internal sealed class Gesture {
    public readonly DoubleReport Report=new DoubleReport();
    public int Hold=180,DoubleMs=400; public bool AllowDouble=true,Guard=true;
    readonly IEffects fx; Stroke press,first,send,otherTap; bool longPress,speaking,moved,second;
    long dispatchAt,coolUntil,tailUntil,holdFrom; public long Ticket {get;private set;}
    public bool Active {get{return press!=null;}} public bool Speaking {get{return speaking;}}
    public int Device {get{return press!=null?press.Device:first!=null?first.Device:send!=null?send.Device:0;}}
    public bool Pending {get{return Active||first!=null||send!=null;}}
    public bool BetweenHoldTimes(long t){
        return press!=null&&!longPress&&t-press.At>=Hold&&t-holdFrom<Hold;
    }
    public void ConfirmHeld(){if(press!=null)holdFrom=press.At;}
    public bool NeedsTarget(long t){
        return press!=null&&!longPress&&t-holdFrom>=Hold ||
            first!=null&&!Active&&t-first.At>DoubleMs || send!=null&&t>=dispatchAt;
    }
    public Gesture(IEffects effects){fx=effects;}
    void CancelFirst(){first=otherTap=null;second=false;}
    void Disarm(){Ticket++;send=null;fx.Invalidate();Report.Finish("双击复核已取消");}
    // Sending Enter may itself change focus. Keep the original cooldown
    // deadline across resets, without extending it or carrying a candidate.
    public void Reset(){Report.Forget();Disarm();CancelFirst();press=null;longPress=moved=false;tailUntil=0;bool live=speaking;speaking=false;if(live)fx.End(false);}
    public bool AffectedByRemoval(int dev){
        return Pending&&(dev==0||Device==0||Device==dev||(first!=null&&first.Device==dev)||(otherTap!=null&&otherTap.Device==dev));
    }
    public void Detach(int dev){if(AffectedByRemoval(dev))Reset();}
    public void Down(long t,Point p,int device,Target f,double tolerance,bool passthrough=false,bool timed=false){
        if(Active){if(press.Device!=device)Reset();return;}
        Disarm();if(f==null||f.Busy){Report.Forget();CancelFirst();return;}
        press=new Stroke{At=t,Point=p,Device=device,T=f,Limit=tolerance,Marked=Guard&&t<tailUntil,Passthrough=passthrough,Timed=timed};
        moved=false;longPress=false;holdFrom=t;
        second=first!=null && !first.Marked && AllowDouble && t>=coolUntil && t>=first.At && t-first.At<=DoubleMs && device>0 && first.Device==device && first.Near(p) && first.SameEditor(f);
        if(!second && first!=null){
            var old=first;CancelFirst();
            if(old.T.SameClick(f)&&old.Near(p)){
                // A second mouse cannot finish a double. Wait until it is
                // released before restoring the first click, never during a hold.
                if(device>0&&old.Device!=device&&f.Editor&&old.T.Same(f))otherTap=old;
                else fx.Click(old);
            }
        }
    }
    public void Move(Point p){Report.Move(p);if(press!=null&&!press.Near(p))moved=true;
        if(first!=null&&!first.Near(p))CancelFirst();if(send!=null&&!send.NearPair(p))Disarm();}
    public void NoDouble(){Report.Forget();CancelFirst();Disarm();if(press!=null){press.Timed=false;press.T.OverEditor=false;}}
    public void EditorChanged(Target editor){
        // Editing disqualifies a tap, but dictation may itself cause edits.
        // Leave hold timing, key ownership and release untouched.
        if(press!=null&&press.T.Same(editor)||first!=null&&first.T.Same(editor)||send!=null&&send.T.Same(editor))
            NoDouble();
    }
    public void DelayedDown(long t){
        if(press==null||longPress)return;
        holdFrom=Math.Max(holdFrom,t);
        if(holdFrom-press.At>Matcher.PairMs)NoDouble();
    }
    public void Injected(){
        Report.Forget();
        if(press!=null)NoDouble();
        else {
            // Keep a genuine single click, but never combine it with an
            // untagged raw echo, even one outside the device pairing window.
            if(first!=null)first.Marked=true;
            Disarm();
        }
    }
    public void Interfere(){Report.Forget();CancelFirst();Disarm();if(press!=null){moved=true;if(!longPress)press.Marked=true;}}
    public void Tick(long t,Point p,Target f){
        Move(p);
        if(press!=null && !longPress && t-holdFrom>=Hold){
            longPress=true;Report.Forget();CancelFirst();
            if(!moved && !press.Marked && f!=null && !f.Busy && f.Valid && f.Voice && !f.Compose && press.T.Same(f))speaking=fx.Begin(press);
        }
        if(first!=null&&!Active&&t-first.At>DoubleMs){var s=first;CancelFirst();if(s.T.SameClick(f)&&s.Near(p))fx.Click(s);}
        if(send!=null&&t>=dispatchAt){var s=send;send=null;
            if(!Active && AllowDouble && t-dispatchAt<200 && s.SameEditor(f)&&s.NearPair(p)){
                s.UnknownComposition|=f.UnknownComposition;
                fx.Return(s,Ticket,t);
            }
            else Report.Finish(DoubleReport.Reason(f)??(f.ImeRevision!=s.T.ImeRevision?"输入法状态变化":"双击复核未通过"));}
    }
    public void Up(long t,Point p,int device,Target f,long duration=-1,bool nextCaptured=false,Target observed=null){
        if(press==null)return;
        bool paired=device>0&&press.Device>0;
        if(paired&&device!=press.Device){Reset();return;}
        var s=press;press=null;bool live=speaking;speaking=false;
        if(longPress||(duration<0?t-s.At:duration)>=Hold||t<s.At||s.Marked){Report.Forget();CancelFirst();longPress=false;if(live){if(Guard)tailUntil=t+100;fx.End(true);}return;}
        if(moved||!s.Near(p)||!s.T.SameClick(f)){Report.Forget();CancelFirst();return;}
        if(otherTap!=null){
            var old=otherTap;otherTap=null;
            if(old.T.SameClick(f)&&old.Near(p)&&s.At-old.At<=DoubleMs)fx.Click(old);
        }
        // A newer snapshot cannot undo an unsafe release while the hook
        // was waiting for a Raw Input packet to identify the mouse.
        if(!AllowDouble || !paired || !s.SameEditor(f) || observed!=null&&!s.SameEditor(observed)){
            CancelFirst();
            // An unmatched cross-channel up may be resolved by the next
            // down. Wait for that tap to finish before restoring the click.
            if(nextCaptured)otherTap=s;else fx.Click(s);
            if(AllowDouble)Report.Short(s,f,observed,paired,DoubleMs,false);else Report.Forget();
            return;
        }
        s.UnknownComposition=s.T.UnknownComposition||f.UnknownComposition||observed!=null&&observed.UnknownComposition;
        bool cooling=t<coolUntil||s.At<coolUntil;
        if(cooling)CancelFirst();
        else if(second&&first!=null&&first.Near(p)){s.First=first;CancelFirst();coolUntil=t+450;dispatchAt=t+45;send=s;}
        else first=s;
        Report.Short(s,f,observed,paired,DoubleMs,cooling);
    }
}
internal enum Settle { Wait,Copy,Manual,Close }
internal static class Rules {
    internal const int MaxDoubleMs=500,ReturnTimeoutMs=300;
    public static double MotionLimit(IntPtr window){return Math.Max(10,N.GetDpiForWindow(window)/9.6);}
    public static bool Near(Point origin,Point p,double limit){
        double x=p.X-(double)origin.X,y=p.Y-(double)origin.Y;
        return x*x+y*y<=limit*limit;
    }
    internal const int QuietMs=650,MinAfterUpMs=850,SettleTimeoutMs=8000;
    public static long CheckAt(long released,long changed){
        return Math.Min(released+SettleTimeoutMs,Math.Max(released+MinAfterUpMs,changed+QuietMs));
    }
    public static Settle Finish(bool text,bool marked,long quiet,long elapsed,uint initial,uint current){
        if(text&&!marked&&quiet>=QuietMs&&elapsed>=MinAfterUpMs&&elapsed-quiet<=SettleTimeoutMs-QuietMs)
            return initial!=0&&initial==current?Settle.Copy:Settle.Manual;
        if(elapsed>=SettleTimeoutMs)return text||marked?Settle.Manual:Settle.Close;
        return Settle.Wait;
    }
    internal const int FreshMs=300;
    public static bool Fresh(long now,long start){return now>=start&&now-start<=FreshMs;}
    public static bool Writable(bool enabled,bool focused,bool password,bool textRole,bool? readOnly,bool? textReadOnly){
        return enabled&&focused&&!password&&textRole&&readOnly!=true&&textReadOnly!=true&&(readOnly==false||textReadOnly==false);
    }
}
}
