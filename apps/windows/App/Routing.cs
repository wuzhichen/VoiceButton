using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace VoiceButton {
internal sealed class Shortcut {
    public readonly int[] Codes;
    public int Primary {get{return Codes[Codes.Length-1];}}
    Shortcut(int[] codes){Codes=codes;}
    public static bool Modifier(int k){return k>=160&&k<=165;}
    public static Shortcut Create(params int[] keys){
        if(keys.Length==0||keys.Length>5||keys.Distinct().Count()!=keys.Length)return null;
        var mods=keys.Where(Modifier).ToList();
        var rest=keys.Where(k=>!Modifier(k)).ToArray();
        if(rest.Length>1)return null;
        if(rest.Length==1){
            int k=rest[0];
            bool alt=mods.Any(x=>x==164||x==165),ctrl=mods.Any(x=>x==162||x==163);
            if(k>=112&&k<=131){
                if((alt&&k==115)||(ctrl&&k==115))return null;
            }else{
                // No bare typing, submit, navigation, Windows shell or common edit/exit chords.
                if(!alt&&!ctrl || !(k==32||k>=48&&k<=57||k>=65&&k<=90))return null;
                if(alt&&k==32 || k==81||k==87||k==68||k==82||k==78||k==79||k==80||
                   (ctrl&&mods.Count==1&&"ACVXZYSFTL".Contains(((char)k).ToString())))return null;
            }
            mods.Add(k);
        }
        return new Shortcut(mods.ToArray());
    }
    public override string ToString(){return String.Join(" + ",Codes.Select(N.KeyName));}
    public static Shortcut Parse(string value){
        var keys=new List<int>();
        foreach(string part in value.Split(',')){int k;if(!Int32.TryParse(part,out k))return null;keys.Add(k);}
        return Create(keys.ToArray());
    }
}
internal enum Mapping { Direct, Follow, Fixed }
internal sealed class Routing {
    public static readonly string[] Modes={"纯快捷键","自动跟随输入法","固定语音工具"};
    public static readonly string[] Tools={"微信输入法","豆包输入法","搜狗输入法","闪电说","Typeless","Wispr Flow","其他全局语音工具"};
    public Mapping Mode;
    public int Tool;
    readonly Dictionary<string,Shortcut> saved=new Dictionary<string,Shortcut>();
    public Routing Copy(){var r=new Routing{Mode=Mode,Tool=Tool};foreach(var p in saved)r.saved.Add(p.Key,p.Value);return r;}
    string Slot(uint source){return Mode==Mapping.Direct?"direct":Mode==Mapping.Fixed?"tool."+Tool:source==0?null:"source."+source;}
    public Shortcut Resolve(uint source){
        string slot=Slot(source);Shortcut chord;
        return slot!=null&&saved.TryGetValue(slot,out chord)?chord:null;
    }
    public void Assign(uint source,Shortcut chord){string slot=Slot(source);if(slot!=null&&chord!=null)saved[slot]=chord;}
    public int Legacy {
        get {Shortcut c;return saved.TryGetValue("direct",out c)&&c.Codes.Length==1?c.Primary:165;}
        set {saved["direct"]=Shortcut.Create(value);}
    }
    public void Read(string name,string value){
        int n;
        if(name=="mode"&&Int32.TryParse(value,out n)&&n>=0&&n<Modes.Length)Mode=(Mapping)n;
        if(name=="tool"&&Int32.TryParse(value,out n)&&n>=0&&n<Tools.Length)Tool=n;
        if(!name.StartsWith("route.",StringComparison.Ordinal))return;
        string slot=name.Substring(6);uint id;
        if(slot!="direct"&&!(slot.StartsWith("source.")&&UInt32.TryParse(slot.Substring(7),out id)&&id!=0)
            &&!(slot.StartsWith("tool.")&&Int32.TryParse(slot.Substring(5),out n)&&n>=0&&n<Tools.Length))return;
        var c=Shortcut.Parse(value);if(c!=null)saved[slot]=c;
    }
    public IEnumerable<string> Lines(){
        yield return "mode="+(int)Mode;yield return "tool="+Tool;
        foreach(var p in saved)yield return "route."+p.Key+"="+String.Join(",",p.Value.Codes);
    }
}
internal sealed class InputSource {
    [DllImport("user32.dll")]static extern int GetKeyboardLayoutList(int count,[Out] IntPtr[] layouts);
    [DllImport("imm32.dll",CharSet=CharSet.Unicode)]static extern uint ImmGetDescription(IntPtr hkl,StringBuilder name,uint size);
    public readonly uint Id;
    public readonly string Name;
    public static uint Current(IntPtr window){
        int pid;uint thread=window==IntPtr.Zero?0:N.GetWindowThreadProcessId(window,out pid);
        return thread==0?0:unchecked((uint)N.GetKeyboardLayout(thread).ToInt64());
    }
    public InputSource(uint id){
        Id=id;Name="未识别";if(id==0)return;
        var b=new StringBuilder(256);
        if(ImmGetDescription(new IntPtr(unchecked((int)id)),b,256)>0)Name=b.ToString();
        else try{Name=CultureInfo.GetCultureInfo((int)(id&65535)).DisplayName;}catch(CultureNotFoundException){}
    }
    public override string ToString(){return Id==0?Name:Name+" · "+Id.ToString("X8");}
    public static List<InputSource> All(uint first){
        var result=new List<InputSource>();if(first!=0)result.Add(new InputSource(first));
        var list=new IntPtr[64];int count=GetKeyboardLayoutList(list.Length,list);
        for(int i=0;i<count;i++){uint id=unchecked((uint)list[i].ToInt64());if(id!=0&&!result.Any(x=>x.Id==id))result.Add(new InputSource(id));}
        return result;
    }
    public static int Provider(string name){
        string[] aliases={"wetype","doubaoime","sogou","shandianshuo","typeless","wisprflow"};
        for(int i=0;i<aliases.Length;i++)if(name.Contains(Routing.Tools[i])||name.Replace(" ","").IndexOf(aliases[i],StringComparison.OrdinalIgnoreCase)>=0)return i;
        return -1;
    }
    public static HashSet<int> Detect(List<InputSource> sources){
        var found=new HashSet<int>();
        foreach(var s in sources)found.Add(Provider(s.Name));
        foreach(var hive in new[]{Registry.CurrentUser,Registry.LocalMachine})
        foreach(string path in new[]{@"Software\Microsoft\Windows\CurrentVersion\Uninstall",@"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"}){
            try{using(var root=hive.OpenSubKey(path)){
                if(root==null)continue;
                foreach(string sub in root.GetSubKeyNames())using(var k=root.OpenSubKey(sub)){
                    if(k!=null)found.Add(Provider(k.GetValue("DisplayName") as string??""));
                }
            }}catch(System.IO.IOException){}catch(UnauthorizedAccessException){}catch(System.Security.SecurityException){}
        }
        found.Remove(-1);return found;
    }
}
}