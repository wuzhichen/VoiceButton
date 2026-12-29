using System;
using Microsoft.Win32;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using System.Runtime.InteropServices;
namespace VoiceButton {
internal sealed class Settings {
    public int Hold=180,Button=3;
    public Routing Routes=new Routing{Legacy=165};
    public int Key{get{return Routes.Legacy;}set{Routes.Legacy=value;}}
   public bool Double=true,Guard=true,Shell=true,Scan=true,Introduced;
    public static readonly int[] Holds={120,180,250,350},Buttons={3,4,5},Keys={165,163,161,117,118,119,120,121,122,123};
    public static string FileName {get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"VoiceButton","settings.ini");}}
    const string Start=@"Software\Microsoft\Windows\CurrentVersion\Run";
    static string Command {get{return "\""+Application.ExecutablePath+"\"";}}
    public static string StartPath(){try{using(var k=Registry.CurrentUser.OpenSubKey(Start)){return k==null?null:k.GetValue("VoiceButton") as string;}}catch{return null;}}
    public static bool HasOtherStartPath(){try{using(var k=Registry.CurrentUser.OpenSubKey(Start)){if(k==null)return false;object old=k.GetValue("VoiceButton");return old!=null&&!String.Equals(old as string,Command,StringComparison.OrdinalIgnoreCase);}}catch{return false;}}
    public static bool Starts(){return String.Equals(StartPath(),Command,StringComparison.OrdinalIgnoreCase);}
    public static bool SetStart(bool enable,bool replaceOther=false){try{using(var k=Registry.CurrentUser.CreateSubKey(Start)){
        if(k==null)return false;object old=k.GetValue("VoiceButton");if(old!=null&&!String.Equals(old as string,Command,StringComparison.OrdinalIgnoreCase)&&!replaceOther)return false;
        if(enable)k.SetValue("VoiceButton",Command,RegistryValueKind.String);else k.DeleteValue("VoiceButton",false);
    }return Starts()==enable;}catch{return false;}}
    public static Settings Load(string file){var s=new Settings();try{if(!File.Exists(file)||new FileInfo(file).Length>65536)return s;
        bool hasDirect=false;int legacyKey=0;
        foreach(string line in File.ReadAllLines(file)){var kv=line.Split('=');int n;if(kv.Length!=2)continue;
            if(kv[0]=="route.direct"&&Shortcut.Parse(kv[1])!=null)hasDirect=true;
            s.Routes.Read(kv[0],kv[1]);if(!Int32.TryParse(kv[1],out n))continue;
            switch(kv[0]){case "welcome1":s.Introduced=n==1;break;case "hold":if(Array.IndexOf(Holds,n)>=0)s.Hold=n;break;case "button":if(Array.IndexOf(Buttons,n)>=0)s.Button=n;break;
                case "key":if(Array.IndexOf(Keys,n)>=0)legacyKey=n;break;case "double":s.Double=n==1;break;case "guard":s.Guard=n!=0;break;
                case "shell":s.Shell=n!=0;break;case "scan":s.Scan=n!=0;break;}}
        if(!hasDirect&&legacyKey!=0)s.Key=legacyKey;
    }catch{return new Settings();}return s;}
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern bool MoveFileEx(string current,string next,uint flags);
    public int LastSaveError;
    public bool Save(string file){string temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        try {Directory.CreateDirectory(Path.GetDirectoryName(file));File.WriteAllLines(temp,new[]{"welcome1="+(Introduced?1:0),"hold="+Hold,"button="+Button,"key="+Key,"double="+(Double?1:0),"guard="+(Guard?1:0),"shell="+(Shell?1:0),"scan="+(Scan?1:0)}.Concat(Routes.Lines()),new UTF8Encoding(false));
            if(!MoveFileEx(temp,file,0x9)){LastSaveError=Marshal.GetHRForLastWin32Error();return false;}return true;
        }catch(Exception error){LastSaveError=error.HResult;return false;}finally{try{if(File.Exists(temp))File.Delete(temp);}catch{}}
    }
}
// Ownership is acquired only on a successful SendInput; there is no blanket key-up or repeated down.
internal sealed class Output {
    readonly System.Collections.Generic.Stack<N.INPUT> ups=new System.Collections.Generic.Stack<N.INPUT>();
    public int Owned{get;private set;}
    public Shortcut ActiveChord{get;private set;}
    int partial;bool partialMouse;public int Error;
    readonly Metrics m;readonly Func<N.INPUT[],uint> send;
    public Output(Metrics metrics):this(metrics,N.Send){}
    internal Output(Metrics metrics,Func<N.INPUT[],uint> sender){m=metrics;send=sender;}
    public bool Dirty{get{return ups.Count!=0||partial!=0;}}
    public bool Begin(Shortcut chord,bool scan,bool trial=false){
        if(Dirty||chord==null||N.Busy(chord.Primary,trial)||chord.Codes.Any(N.Held)||!N.DefaultDesktop())return false;
        return Press(chord,scan);
    }
    internal bool Press(Shortcut chord,bool scan){
        if(Dirty)return false;
        var down=chord.Codes.Select(k=>N.Key(k,true,scan)).ToArray();
        var up=chord.Codes.Select(k=>N.Key(k,false,scan)).ToArray();
        int sent=(int)send(down);
        for(int i=0;i<sent;i++)ups.Push(up[i]);
        if(sent!=down.Length){Error=Marshal.GetLastWin32Error();Release();return false;}
        Owned=chord.Primary;ActiveChord=chord;m.VoiceDown++;return true;
    }
    public bool Release(){
        while(ups.Count!=0){
            if(send(new[]{ups.Peek()})!=1){Error=Marshal.GetLastWin32Error();return false;}
            ups.Pop();
        }
        if(Owned!=0){Owned=0;ActiveChord=null;m.VoiceUp++;}
        if(partial!=0){if(N.Send(partialMouse?N.Mouse(partial,false):N.Key(partial,false,false))!=1){Error=Marshal.GetLastWin32Error();return false;}partial=0;}return true;}
    public bool Pair(int code,bool mouse){if(Dirty||!N.DefaultDesktop())return false;
        uint n=mouse?N.Send(N.Mouse(code,true),N.Mouse(code,false)):N.Send(N.Key(code,true,false),N.Key(code,false,false));
        if(n==2){if(mouse)m.Replayed++;else m.Enter++;return true;}
        Error=Marshal.GetLastWin32Error();if(n==1){partialMouse=mouse;partial=code;Release();}return false;}
}
}
