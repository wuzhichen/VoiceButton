using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace VoiceButton {
// Used only by the two offline test binaries. --local-window explicitly
// substitutes the lab form for desktop foreground/z-order. GUI thread
// focus, client hits, selection ranges and UIA properties are still real.
internal static partial class N {
    [DllImport("user32.dll",EntryPoint="GetForegroundWindow")] static extern IntPtr DesktopForeground();
    [DllImport("user32.dll",EntryPoint="WindowFromPoint")] static extern IntPtr DesktopHit(Point pt);
    [DllImport("user32.dll")] static extern IntPtr ChildWindowFromPointEx(IntPtr parent,Point pt,uint flags);
    internal static readonly bool LocalWindow=Array.IndexOf(Environment.GetCommandLineArgs(),"--local-window")>=0;
    static volatile IntPtr fixture;
    public static void UseTestWindow(Form owner){
        int pid;
        if(!LocalWindow||GetWindowThreadProcessId(owner.Handle,out pid)==0||pid!=Self)
            throw new InvalidOperationException("Expected a local test form.");
        fixture=owner.Handle;
    }
    public static bool UseTestChild(System.Diagnostics.Process child){
        int pid;child.Refresh();var h=child.MainWindowHandle;
        if(!LocalWindow||h==IntPtr.Zero||GetWindowThreadProcessId(h,out pid)==0||pid!=child.Id||
            !String.Equals(child.MainModule.FileName,Application.ExecutablePath,StringComparison.OrdinalIgnoreCase))return false;
        fixture=h;return true;
    }
    public static IntPtr GetForegroundWindow(){return LocalWindow?fixture:DesktopForeground();}
    public static IntPtr WindowFromPoint(Point pt){
        if(!LocalWindow)return DesktopHit(pt);
        var parent=fixture;
        // The diagnostics editor can be nested inside its focus frame.
        while(parent!=IntPtr.Zero){
            var client=pt;
            if(!ScreenToClient(parent,ref client))return IntPtr.Zero;
            var child=ChildWindowFromPointEx(parent,client,1|2|4);
            if(child==parent)return child;
            parent=child;
        }
        return IntPtr.Zero;
    }
    public static void WriteResult(string message){
        string suffix=LocalWindow?".local.txt":".txt";
        string scope=LocalWindow?"LOCAL WINDOW (simulated foreground) ":"";
        System.IO.File.WriteAllText(Application.ExecutablePath+suffix,scope+message);
    }
}
}
