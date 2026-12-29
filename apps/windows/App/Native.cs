using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using System.Threading;
namespace VoiceButton {
internal static partial class N {
    static readonly Stopwatch Watch = Stopwatch.StartNew();
    public static long Now {get {return Watch.ElapsedMilliseconds;}}
    public static readonly int Self = Process.GetCurrentProcess().Id;
    public static readonly UIntPtr Tag = new UIntPtr(0x5642544E4D534501UL);
    public static readonly int Size = Marshal.SizeOf(typeof(INPUT));
    public static readonly int HeadSize = Marshal.SizeOf(typeof(Header));
    public delegate IntPtr Hook(int code, IntPtr msg, IntPtr data);
    public delegate void EventProc(IntPtr hook,uint evt,IntPtr hwnd,int obj,int child,uint thread,uint stamp);
    [StructLayout(LayoutKind.Sequential)] public struct MouseLL { public Point pt; public uint data,flags,time; public UIntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] public struct RDevice { public ushort page,usage; public uint flags; public IntPtr target; }
    [StructLayout(LayoutKind.Sequential)] public struct Header {public uint type,size; public IntPtr device,param;}
    [StructLayout(LayoutKind.Explicit,Size=48)] public struct Raw { [FieldOffset(0)] public Header h; [FieldOffset(28)] public ushort flags; [FieldOffset(30)] public ushort data; [FieldOffset(44)] public uint extra; }
    [StructLayout(LayoutKind.Sequential)] public struct GUI { public int size,flags; public IntPtr active,focus,capture,menu,move,caret; public int left,top,right,bottom; }
    [StructLayout(LayoutKind.Sequential)] public struct KInput {public ushort vk,scan; public uint flags,time; public UIntPtr extra;}
    [StructLayout(LayoutKind.Sequential)] public struct MInput {public int x,y; public uint data,flags,time; public UIntPtr extra;}
    [StructLayout(LayoutKind.Explicit)] public struct Union {[FieldOffset(0)] public KInput k; [FieldOffset(0)] public MInput m;}
    [StructLayout(LayoutKind.Sequential)] public struct INPUT {public uint type; public Union u;}
    [DllImport("user32.dll",SetLastError=true)] public static extern IntPtr SetWindowsHookEx(int id,Hook hook,IntPtr mod,uint thread);
    [DllImport("user32.dll")] public static extern IntPtr CallNextHookEx(IntPtr h,int c,IntPtr w,IntPtr l);
    [DllImport("user32.dll")] public static extern bool UnhookWindowsHookEx(IntPtr h);
    [DllImport("user32.dll",SetLastError=true)] public static extern bool RegisterRawInputDevices(RDevice[] dev,uint n,uint size);
    [DllImport("user32.dll")] public static extern uint GetRawInputData(IntPtr l,uint cmd,out Raw data,ref uint size,uint headSize);
    [DllImport("user32.dll")] public static extern IntPtr SetWinEventHook(uint min,uint max,IntPtr mod,EventProc fn,uint pid,uint tid,uint flags);
    [DllImport("user32.dll")] public static extern bool UnhookWinEvent(IntPtr h);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] public static extern IntPtr GetModuleHandle(string s);
    [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int k);
    [DllImport("user32.dll")] public static extern uint MapVirtualKey(uint code,uint mapType);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out Point p);
#if !DESKTOP_TEST
    [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(Point p);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
#endif
    [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr window,uint what);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr window,out Rectangle rect);
    [DllImport("user32.dll")] static extern bool ScreenToClient(IntPtr window,ref Point point);
    public static bool InClient(IntPtr window,Point pt){
        // A client RECT starts at (0,0), so its right/bottom are width/height.
        Rectangle rect;return GetClientRect(window,out rect)&&ScreenToClient(window,ref pt)&&rect.Contains(pt);
    }
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h,out int pid);
    [DllImport("user32.dll")] public static extern bool GetGUIThreadInfo(uint tid,ref GUI gui);
    [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsWindowEnabled(IntPtr h);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern uint GetDoubleClickTime();
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] public static extern IntPtr GetKeyboardLayout(uint tid);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] public static extern int GetClassName(IntPtr h,StringBuilder s,int len);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] public static extern int GetWindowLong(IntPtr h,int index);
#if !OFFLINE_TEST
    [DllImport("user32.dll",SetLastError=true)] static extern uint SendInput(uint n,INPUT[] input,int size);
#endif
    [DllImport("user32.dll",SetLastError=true)] public static extern bool PostMessage(IntPtr h,int m,IntPtr w,IntPtr l);
    [DllImport("user32.dll")] public static extern IntPtr OpenInputDesktop(uint f,bool inherit,uint access);
    [DllImport("user32.dll")] public static extern bool CloseDesktop(IntPtr h);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] public static extern bool GetUserObjectInformation(IntPtr obj,int idx,StringBuilder text,int size,out int length);
    [DllImport("wtsapi32.dll")] public static extern bool WTSRegisterSessionNotification(IntPtr h,uint flags);
    [DllImport("wtsapi32.dll")] public static extern bool WTSUnRegisterSessionNotification(IntPtr h);
    [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr h);
    public static bool DefaultDesktop(){IntPtr d=OpenInputDesktop(0,false,1); if(d==IntPtr.Zero)return false;
        try {int len;var s=new StringBuilder(64);return GetUserObjectInformation(d,2,s,128,out len) && s.ToString().Equals("Default",StringComparison.OrdinalIgnoreCase);}finally{CloseDesktop(d);}}
    public static string Class(IntPtr h){var b=new StringBuilder(256);GetClassName(h,b,256);return b.ToString();}
    public static bool Held(int key){return (GetAsyncKeyState(key)&0x8000)!=0;}
    public static bool HeldAll(int[] keys){
        if(keys==null||keys.Length==0)return false;
        for(int i=0;i<keys.Length;i++)if(keys[i]==0||!Held(keys[i]))return false;
        return true;
    }
    public static bool Busy(int target,bool allowLeft=false){return Held(16)||Held(17)||Held(18)||Held(91)||Held(92)||(target!=0&&Held(target))||Held(13)||(!allowLeft&&Held(1))||Held(2);}
    public static int Button(int msg,uint data){if(msg==0x207||msg==0x208)return 3;if(msg==0x20b||msg==0x20c)return (data>>16)==1?4:5;return 0;}
    public static string ButtonName(int b){return b==3?"滚轮中键":"侧键 "+b;}
    public static string KeyName(int k){switch(k){case 0:return "未配置";case 160:return "左 Shift";case 162:return "左 Ctrl";case 164:return "左 Alt";case 32:return "空格";case 165:return "右 Alt";case 163:return "右 Ctrl";case 161:return "右 Shift";default:return ((Keys)k).ToString();}}
    public static string ChordName(int[] keys){
        if(keys==null||keys.Length==0)return KeyName(0);
        if(keys.Length==1)return KeyName(keys[0]);
        var parts=new string[keys.Length];
        for(int i=0;i<keys.Length;i++)parts[i]=KeyName(keys[i]);
        return String.Join(" + ",parts);
    }
    public static INPUT Key(int key,bool down,bool scan){INPUT a=new INPUT();a.type=1;var k=new KInput();
        ushort fixedScan=(ushort)(key==165?0x38:key==163?0x1d:key==161?0x36:key==13?0x1c:0);
        bool byScan=scan&&fixedScan!=0;
        k.scan=fixedScan!=0?fixedScan:(ushort)(key>0?(MapVirtualKey((uint)key,0)&0xFF):0);
        k.vk=(ushort)(byScan?0:key);k.flags=(uint)((key==165||key==163?1:0)|(down?0:2)|(byScan?8:0)); k.extra=Tag;a.u.k=k;return a;}
    public static INPUT Mouse(int b,bool down){INPUT a=new INPUT(); a.u.m.flags=(uint)(b==3?(down?0x20:0x40):(down?0x80:0x100));a.u.m.data=(uint)(b==3?0:b-3);a.u.m.extra=Tag;return a;}
    public static uint Send(params INPUT[] inputs){
#if OFFLINE_TEST
        throw new InvalidOperationException("Offline tests cannot inject system input.");
#else
        return SendInput((uint)inputs.Length,inputs,Size);
#endif
    }
    public static IntPtr Focus(IntPtr w,out int pid){uint tid=GetWindowThreadProcessId(w,out pid);var g=new GUI();g.size=Marshal.SizeOf(g);return tid!=0 && GetGUIThreadInfo(tid,ref g) && (g.flags&0x1e)==0?g.focus:IntPtr.Zero;}
    public static bool RegisterMouse(IntPtr target){var r=new RDevice{page=1,usage=2,flags=target==IntPtr.Zero?1U:0x2100U,target=target};return RegisterRawInputDevices(new[]{r},1,(uint)Marshal.SizeOf(r));}
    public static bool ReadMouse(IntPtr l,out Raw r){uint sz=48;return GetRawInputData(l,0x10000003,out r,ref sz,(uint)HeadSize)==48 && r.h.type==0;}
}
}
