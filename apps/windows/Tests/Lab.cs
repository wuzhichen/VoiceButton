using System;
using System.Drawing;
using System.Text;
using System.Windows.Forms;
using System.Runtime.InteropServices;
namespace VoiceButton {
// A separate process for desktop integration. It only posts test messages to its own EDIT.
internal class Lab:Form {
    readonly Probe probe=new Probe();readonly Timer t=new Timer{Interval=60};LocalEdit edit,ro;TextBox pwd;Button normal;
    Label status;int index=-1;long start;int checks;int errors;StringBuilder text=new StringBuilder();Control expected;
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr SendMessage(IntPtr w,int m,IntPtr a,IntPtr b);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern bool PostMessage(IntPtr w,int m,IntPtr a,IntPtr b);
    static bool Auto {get{return Array.IndexOf(Environment.GetCommandLineArgs(),"--auto")>=0;}}
    [STAThread]static void Main(){Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);Application.Run(new Lab());}
    public Lab(){Look.Form(this,650,570,"VoiceButton  |  离线控件验收");Look.Label(this,"离线控件验收",20,8,310,41,16,Look.Ink,true);
        Look.Label(this,"不调用微信，不发送系统按键",345,10,270,37,10,Look.Soft,false);
        status=Look.Label(this,"检测中…",20,50,610,267,10,Look.Accent,false);
        edit=new LocalEdit{Bounds=new Rectangle(20,320,610,73),Text="前文｜后文",AccessibleName="本地多行框"};Controls.Add(edit);
        ro=new LocalEdit{Bounds=new Rectangle(20,402,295,54),ReadOnly=true,Text="本地只读控件",AccessibleName="只读"};Controls.Add(ro);
        pwd=new TextBox{Bounds=new Rectangle(330,402,300,40),UseSystemPasswordChar=true,AccessibleName="模拟密码框",Font=new Font("Microsoft YaHei UI",12f)};Controls.Add(pwd);
        normal=Look.Button(this,"普通按钮",20,474,139,()=>{});Look.Button(this,"再测一次",320,474,145,Begin);Look.Button(this,"关闭",481,474,149,Close);
        Look.Label(this,"仅作用于此窗口内的测试控件，不读取外部文本。",20,520,595,33,9,Look.Soft,false);
        t.Tick+=(o,e)=>Step();Shown+=(o,e)=>{Activate();Begin();};FormClosed+=(o,e)=>{t.Dispose();probe.Dispose();};ResumeLayout(true);
    }
    void Begin(){index=-1;checks=errors=0;text.Clear();edit.Text="前文｜后文";edit.Downs=edit.Ups=edit.Returns=0;Next();t.Start();}
    void Next(){index++;start=N.Now;if(index>=7){t.Stop();edit.Focus();edit.Select(3,0);int rid;bool ordinary=Access.Ordinary(N.Self,out rid);status.Text=text.ToString()+"结果："+(checks-errors)+" / "+checks+"    进程完整性检查："+(ordinary?"普通":"受限")+" / "+rid.ToString("X")+"    布局 "+(N.GetKeyboardLayout(0).ToInt64()&0xffff).ToString("X4");
            if(Auto){
                System.IO.File.WriteAllText(Application.ExecutablePath+".txt",status.Text);
                Environment.ExitCode=errors;Close();
            }
            return;}
        Control[] controls={edit,edit,ro,pwd,normal,edit,edit};expected=controls[index];probe.Practice=expected.Handle;expected.Focus();if(expected==edit)edit.Select(3,index==1?1:0);
        if(index==5){SendMessage(edit.Handle,0x207,(IntPtr)16,IntPtr.Zero);SendMessage(edit.Handle,0x208,IntPtr.Zero,IntPtr.Zero);}
        if(index==6){PostMessage(edit.Handle,0x100,(IntPtr)13,(IntPtr)1);PostMessage(edit.Handle,0x101,(IntPtr)13,(IntPtr)unchecked((int)0xc0000001));}
        probe.Changed();}
    void Step(){long dt=N.Now-start;if(dt<215)return;var v=probe.Latest;if((v.Start<start||v.T.Focus!=expected.Handle||!expected.Focused)&&dt<1800)return;
        var rect=expected.RectangleToScreen(expected.ClientRectangle);var f=probe.Current(new Point(rect.Left+8,rect.Top+8),165);string name="";bool ok=false;
        switch(index){case 0:name="多行文本框可编辑";ok=f.Editor;break;case 1:name="选区存在时禁止回车";ok=f.Edit&&f.Selection&&!f.Editor;break;
            case 2:name="只读框禁止回车";ok=f.Valid&&!f.Edit;break;case 3:name="密码框原样放行";ok=!f.Valid&&v.Why.Contains("密码");break;
            case 4:name="普通按钮禁止回车";ok=f.Valid&&!f.Editor;break;case 5:name="一次本地中键按松，光标未移动";ok=edit.Downs==1&&edit.Ups==1&&edit.SelectionStart==3;break;
            case 6:name="一次本地 Enter 产生一次换行";ok=edit.Returns==1&&edit.Lines.Length==2;break;}
        ok=ok&&expected.Focused&&v.T.Focus==expected.Handle;checks++;if(!ok)errors++;text.AppendLine((ok?"通过   ":"失败   ")+name+"    ·    "+v.Why);status.Text=text.ToString();Next();}
}
}
