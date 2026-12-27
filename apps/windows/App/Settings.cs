using System;
using Microsoft.Win32;
using System.IO;
using System.Text;
using System.Windows.Forms;
using System.Runtime.InteropServices;
namespace VoiceButton {
internal sealed class Settings {
    public int Hold=180,Button=3,Key=165;public bool Double=true,Guard=true,Shell=true,Scan=true,Introduced;
    public static readonly int[] Holds={120,180,250,350},Buttons={3,4,5},Keys={165,163,161,117,118,119,120,121,122,123};
    public static string FileName {get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"VoiceButton","settings.ini");}}
    const string Start=@"Software\Microsoft\Windows\CurrentVersion\Run";
    static string Command {get{return "\""+Application.ExecutablePath+"\"";}}
    public static bool Starts(){try{using(var k=Registry.CurrentUser.OpenSubKey(Start)){return k!=null && String.Equals(k.GetValue("VoiceButton") as string,Command,StringComparison.OrdinalIgnoreCase);}}catch{return false;}}
    public static bool SetStart(bool enable){try{using(var k=Registry.CurrentUser.CreateSubKey(Start)){
        if(k==null)return false;object old=k.GetValue("VoiceButton");if(old!=null&&!String.Equals(old as string,Command,StringComparison.OrdinalIgnoreCase))return false;
        if(enable)k.SetValue("VoiceButton",Command,RegistryValueKind.String);else k.DeleteValue("VoiceButton",false);
    }return Starts()==enable;}catch{return false;}}
    public static Settings Load(string file){var s=new Settings();try{if(!File.Exists(file)||new FileInfo(file).Length>4096)return s;
        foreach(string line in File.ReadAllLines(file)){var kv=line.Split('=');int n;if(kv.Length!=2||!Int32.TryParse(kv[1],out n))continue;
            switch(kv[0]){case "welcome1":s.Introduced=n==1;break;case "hold":if(Array.IndexOf(Holds,n)>=0)s.Hold=n;break;case "button":if(Array.IndexOf(Buttons,n)>=0)s.Button=n;break;
                case "key":if(Array.IndexOf(Keys,n)>=0)s.Key=n;break;case "double":s.Double=n==1;break;case "guard":s.Guard=n!=0;break;
                case "shell":s.Shell=n!=0;break;case "scan":s.Scan=n!=0;break;}}
    }catch{return new Settings();}return s;}
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern bool MoveFileEx(string current,string next,uint flags);
    public int LastSaveError;
    public bool Save(string file){string temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        try {Directory.CreateDirectory(Path.GetDirectoryName(file));File.WriteAllLines(temp,new[]{"welcome1="+(Introduced?1:0),"hold="+Hold,"button="+Button,"key="+Key,"double="+(Double?1:0),"guard="+(Guard?1:0),"shell="+(Shell?1:0),"scan="+(Scan?1:0)},new UTF8Encoding(false));
            if(!MoveFileEx(temp,file,0x9)){LastSaveError=Marshal.GetHRForLastWin32Error();return false;}return true;
        }catch(Exception error){LastSaveError=error.HResult;return false;}finally{try{if(File.Exists(temp))File.Delete(temp);}catch{}}
    }
}
// Ownership is acquired only on a successful SendInput; there is no blanket key-up or repeated down.
internal sealed class Output {
    public int Owned {get;private set;} bool scan; int partial;bool partialMouse;public int Error;
    readonly Metrics m;public Output(Metrics metrics){m=metrics;}
    public bool Dirty{get{return Owned!=0||partial!=0;}}
    public bool Begin(int key,bool byScan){if(Dirty||N.Busy(key)||!N.DefaultDesktop())return false;
        if(N.Send(N.Key(key,true,byScan))!=1){Error=Marshal.GetLastWin32Error();return false;}Owned=key;scan=byScan;m.VoiceDown++;return true;}
    public bool Release(){
        if(Owned!=0){if(N.Send(N.Key(Owned,false,scan))!=1){Error=Marshal.GetLastWin32Error();return false;}Owned=0;m.VoiceUp++;}
        if(partial!=0){if(N.Send(partialMouse?N.Mouse(partial,false):N.Key(partial,false,false))!=1){Error=Marshal.GetLastWin32Error();return false;}partial=0;}return true;}
    public bool Pair(int code,bool mouse){if(Dirty||!N.DefaultDesktop())return false;
        uint n=mouse?N.Send(N.Mouse(code,true),N.Mouse(code,false)):N.Send(N.Key(code,true,false),N.Key(code,false,false));
        if(n==2){if(mouse)m.Replayed++;else m.Enter++;return true;}
        Error=Marshal.GetLastWin32Error();if(n==1){partialMouse=mouse;partial=code;Release();}return false;}
}
}
