using System;
using System.Windows.Forms;
using System.Runtime.InteropServices;
namespace VoiceButton {
class Observer:NativeWindow {
    readonly Metrics m=new Metrics();N.Hook callback;IntPtr h;NotifyIcon tray;Diagnostics gui;
    void Show(){if(gui==null||gui.IsDisposed)gui=new Diagnostics(m,()=>165,()=>true,null,()=>"被动探针，不拦截、不模拟任何输入",()=>"布局  "+(N.GetKeyboardLayout(0).ToInt64()&0xffff).ToString("X4")+"    输入结构 "+N.Size+" B    桌面 "+(N.DefaultDesktop()?"可用":"未知"),Application.Exit);gui.Show();gui.Activate();}
    IntPtr Hook(int code,IntPtr w,IntPtr l){if(code>=0){int msg=w.ToInt32();if(msg==0x207||msg==0x208||msg==0x20a){var a=(N.MouseLL)Marshal.PtrToStructure(l,typeof(N.MouseLL));if((a.flags&1)!=0)m.Other++;else if(msg==0x20a)m.Wheel++;else m.Standard(msg==0x207,N.Now);}}return N.CallNextHookEx(h,code,w,l);}
    protected override void WndProc(ref Message msg){if(msg.Msg==255){N.Raw r;if(N.ReadMouse(msg.LParam,out r)){if((r.flags&0x30)!=0)m.Raw((r.flags&16)!=0,N.Now,m.Device(r.h.device));if((r.flags&0x400)!=0)m.RawWheel++;}}base.WndProc(ref msg);}
    void Run(){CreateHandle(new CreateParams{Caption="VoiceButton passive"});callback=Hook;h=N.SetWindowsHookEx(14,callback,N.GetModuleHandle(null),0);m.HookOk=h!=IntPtr.Zero;m.RawOk=N.RegisterMouse(Handle);var menu=new ContextMenuStrip();menu.Items.Add("只观察",null,(a,b)=>Show());menu.Items.Add("退出",null,(a,b)=>Application.Exit());tray=new NotifyIcon{Text="VoiceButton · 只观察",Icon=System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath),ContextMenuStrip=menu,Visible=true};tray.DoubleClick+=(a,b)=>Show();Show();try{Application.Run();}finally{N.UnhookWindowsHookEx(h);N.RegisterMouse(IntPtr.Zero);tray.Dispose();DestroyHandle();}}
    [STAThread] static void Main(){Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);new Observer().Run();}
}}
