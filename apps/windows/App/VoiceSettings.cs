using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace VoiceButton {
internal sealed class Recorder {
    readonly List<int> codes=new List<int>();
    readonly HashSet<int> held=new HashSet<int>();
    public static int Physical(int vk,long data){
        bool extended=(data&(1L<<24))!=0;
        if(vk==16)return ((data>>16)&255)==0x36?161:160;
        if(vk==17)return extended?163:162;
        if(vk==18)return extended?165:164;
        return vk;
    }
    public bool Edge(int code,bool down,out Shortcut result){
        result=null;
        if(code==27)return true;
        if(down){
            if(!held.Add(code))return false;
            codes.Add(code);return codes.Count>5;
        }
        if(!held.Remove(code)||held.Count!=0)return false;
        result=Shortcut.Create(codes.ToArray());return true;
    }
}
internal sealed class VoiceSettings:Form,IMessageFilter {
    readonly ComboBox mode,target,key;
    readonly Label source,note,feedback;
    readonly Button trial,save,record,adopt;
    readonly LocalEdit sample=new LocalEdit();
    readonly Routing draft;
    readonly Timer clock=new Timer{Interval=80};
    readonly Func<Shortcut,LocalEdit,bool> begin;
    readonly Func<bool> end;
    readonly Func<Routing,bool> commit;
    List<InputSource> inputs;
    HashSet<int> installed;
    uint opened;
    Recorder recorder;
    bool updating,trying;
    long deadline;
    Shortcut proposal;
    Shortcut Choice {get{return key.SelectedItem as Shortcut;}}
    uint Selected {get{return draft.Mode!=Mapping.Follow?opened:target.SelectedIndex>=0&&target.SelectedIndex<inputs.Count?inputs[target.SelectedIndex].Id:0;}}
    ComboBox Box(int y,int width){
        var box=new SoftCombo{ItemHeight=26,DropDownStyle=ComboBoxStyle.DropDownList,Font=new Font("Microsoft YaHei UI",10),Bounds=new Rectangle(130,y,width,30)};
        Controls.Add(box);return box;
    }
    public VoiceSettings(Routing routes,uint initial,Action permissions,Func<Shortcut,LocalEdit,bool> start,Func<bool> stop,Func<Routing,bool> apply){
        draft=routes.Copy();begin=start;end=stop;commit=apply;
        Look.Form(this,564,562,"VoiceButton · 语音输入");
        Look.Label(this,"语音快捷键",24,15,270,34,15.75f,Look.Ink,true);
        source=Look.Label(this,"",25,52,515,22,9,Look.Soft,false);source.AutoEllipsis=true;
        Look.Button(this,"权限检查…",312,15,114,()=>{StopRecord();permissions();});
        Look.Button(this,"重新检测",430,15,110,()=>Scan(InputSource.Current(Handle)));
        foreach(int y in new[]{82,284,499})Controls.Add(new Panel{Bounds=new Rectangle(24,y,516,1),BackColor=Look.Line});
        int row=0;
        foreach(string name in new[]{"工作模式","适用对象","按住说话键"})Look.Label(this,name,26,99+41*row++,98,26,9.75f,Look.Ink,false);
        mode=Box(99,410);target=Box(140,410);key=Box(181,276);
        mode.Items.AddRange(Routing.Modes);mode.SelectedIndex=(int)draft.Mode;
        record=Look.Button(this,"录制快捷键",412,178,128,Record);
        note=Look.Label(this,"",27,214,387,65,9,Look.Soft,false);
        adopt=Look.Button(this,"采用建议",420,221,120,AdoptProposal);
        Look.Label(this,"本地试说",25,296,160,28,11.25f,Look.Ink,true);
        trial=Look.Button(this,"按住测试",413,293,127,()=>{});
        sample.SetBounds(25,335,514,96);sample.AccessibleName="本地试说";Surface.Editor(this,sample);
        feedback=Look.Label(this,"",27,443,511,48,9,Look.Soft,false);
        Look.Button(this,"恢复原版右 Alt",24,513,164,RestoreDefault);
        Look.Button(this,"取消",340,513,86,Close);
        save=Look.Button(this,"保存",432,513,108,SaveDraft);save.BackColor=Look.Accent;save.ForeColor=Look.OnAccent;
        mode.SelectedIndexChanged+=(o,e)=>{StopRecord();draft.Mode=(Mapping)mode.SelectedIndex;Configure();};
        target.SelectedIndexChanged+=(o,e)=>{if(!updating){StopRecord();SelectTarget();}};
        key.SelectedIndexChanged+=(o,e)=>{if(!updating){StopRecord();SyncDraft();EnableChoice();Warn();}};
        trial.MouseDown+=(o,e)=>{if(e.Button==MouseButtons.Left)StartTrial();};
        trial.MouseUp+=(o,e)=>StopTrial();
        trial.MouseCaptureChanged+=(o,e)=>{if(!trial.Capture)StopTrial();};
        clock.Tick+=(o,e)=>{
            if(recorder!=null&&N.Now>=deadline){StopRecord();feedback.Text="录制超时，保留原来的按键。";}
            if(trying&&(N.Now>=deadline||!sample.Focused||!N.Held(1)||!trial.Capture))StopTrial();
        };
        Deactivate+=(o,e)=>{StopRecord();StopTrial();};
        FormClosed+=(o,e)=>{StopRecord();StopTrial();clock.Dispose();sample.Clear();sample.ClearUndo();};
        Shown+=(o,e)=>sample.Focus();
        Scan(initial);ResumeLayout(true);
    }
    void Scan(uint id){
        StopRecord();opened=id;inputs=InputSource.All(id);installed=InputSource.Detect(inputs);
        source.Text="当前输入源："+new InputSource(id)+"   ·   已识别 "+installed.Count+" 个语音工具";
        Configure();
    }
    void Configure(){
        updating=true;target.Items.Clear();target.Enabled=draft.Mode!=Mapping.Direct;
        if(draft.Mode==Mapping.Direct)target.Items.Add("所有输入源 · 不切换工具");
        else if(draft.Mode==Mapping.Follow){
            foreach(var s in inputs)target.Items.Add(s.ToString()+(opened==s.Id?" · 当前":""));
            if(inputs.Count==0)target.Items.Add("未识别输入源，请先切换输入法");
        }else for(int i=0;i<Routing.Tools.Length;i++)target.Items.Add(Routing.Tools[i]+(installed.Contains(i)?" · 已识别":""));
        target.SelectedIndex=draft.Mode==Mapping.Fixed?draft.Tool:0;updating=false;SelectTarget();
    }
    void SelectTarget(){
        if(draft.Mode==Mapping.Fixed)draft.Tool=target.SelectedIndex;
        int provider=draft.Mode==Mapping.Fixed?draft.Tool:InputSource.Provider(new InputSource(Selected).Name);
        // Installed software is only a hint. Never imply its private PTT setting was detected.
        bool inferred=draft.Mode==Mapping.Direct&&provider<0&&installed.Count==1;
        if(inferred)foreach(int detected in installed)provider=detected;
        proposal=provider==0?Shortcut.Create(165):provider==1?Shortcut.Create(164):null;
        string[] info={"所有输入源共用同一个按住键。","每个键盘布局单独保存，未配置的布局不触发语音。","仅模拟该工具的全局键，不切换或启动输入法。"};
        note.Text=info[(int)draft.Mode]+"\n"+(proposal==null?"请按工具设置录制或选择按住说话键。单击切换和双击启动不适用。":Routing.Tools[provider]+" · "+proposal+" 为预设，请先核对工具的按住说话设置。");
        adopt.Enabled=proposal!=null;Display(draft.Resolve(Selected));
        feedback.Text="按住测试，等语音条出现再说话，松开后查看上方结果。测试文字关闭即清空，不会自动发送。";
    }
    void Display(Shortcut choice){
        updating=true;key.Items.Clear();key.Items.Add("请选择或录制快捷键");
        foreach(int k in new[]{165,164,163,162,161,160})key.Items.Add(Shortcut.Create(k));
        for(int k=112;k<=131;k++)key.Items.Add(Shortcut.Create(k));
        int index=0;
        if(choice!=null){index=key.FindStringExact(choice.ToString());if(index<0)index=key.Items.Add(choice);}
        key.SelectedIndex=index;updating=false;EnableChoice();
    }
    internal void AdoptProposal(){if(proposal==null)return;StopRecord();Display(proposal);SyncDraft();Warn();}
    internal void RestoreDefault(){StopRecord();mode.SelectedIndex=0;Display(Shortcut.Create(165));SyncDraft();feedback.Text="将恢复所有输入源使用右 Alt，点保存才生效。";}
    void SyncDraft(){if(Choice!=null&&(draft.Mode!=Mapping.Follow||Selected!=0))draft.Assign(Selected,Choice);}
    void EnableChoice(){save.Enabled=trial.Enabled=recorder==null&&Choice!=null&&(draft.Mode!=Mapping.Follow||Selected!=0);}
    void Warn(){feedback.Text="请确认此键仅用于按住说话。若与系统或应用快捷键冲突，可能触发其他操作。按住测试后再保存。";}
    internal void SaveDraft(){
        if(trying||recorder!=null||!save.Enabled)return;
        SyncDraft();
        if(commit(draft))Close();else feedback.Text="保存失败，请检查本地设置目录的写入权限。";
    }
    void Record(){
        if(recorder!=null){StopRecord();feedback.Text="已取消录制。";return;}
        if(trying||N.Busy(0)||!N.DefaultDesktop()){feedback.Text="请先松开其他按键。";return;}
        recorder=new Recorder();deadline=N.Now+8000;record.Text="取消录制";EnableChoice();
        feedback.Text="按下并松开一组快捷键。支持左右修饰键、F1–F20 和组合键。Esc 取消，8 秒后自动停止。";
        Application.AddMessageFilter(this);clock.Start();
    }
    void StopRecord(){
        if(recorder==null)return;
        Application.RemoveMessageFilter(this);recorder=null;clock.Stop();record.Text="录制快捷键";EnableChoice();
    }
    public bool PreFilterMessage(ref Message msg){
        if(recorder==null||N.GetForegroundWindow()!=Handle||Control.FromChildHandle(msg.HWnd)==null||Control.FromChildHandle(msg.HWnd).FindForm()!=this)return false;
        if(msg.Msg!=0x100&&msg.Msg!=0x101&&msg.Msg!=0x104&&msg.Msg!=0x105)return false;
        int k=Recorder.Physical(msg.WParam.ToInt32(),msg.LParam.ToInt64());Shortcut result;
        if(recorder.Edge(k,msg.Msg==0x100||msg.Msg==0x104,out result)){
            StopRecord();if(result==null)feedback.Text=k==27?"已取消录制。":"不支持这个快捷键，请避开普通单字、回车和系统快捷键。";
            else{Display(result);SyncDraft();Warn();}
        }
        return true;
    }
    void StartTrial(){
        if(trying||!trial.Enabled||!sample.Focus()||sample.Composing||!begin(Choice,sample)){
            feedback.Text="测试未启动。请恢复手势、确认本地焦点并松开其他按键。";return;
        }
        trying=true;deadline=N.Now+15000;clock.Start();trial.Capture=true;feedback.Text="测试中："+Choice+" 已按下。松开鼠标结束。";
    }
    void StopTrial(){
        if(!trying)return;trying=false;clock.Stop();
        feedback.Text=end()?"测试键已释放。若文字正确出现，请点击保存。":"测试已中断，请检查托盘状态。";
    }
}
internal sealed partial class Controller {
    VoiceSettings settings;
    void ShowSettings(){
        if(settings!=null&&!settings.IsDisposed){settings.WindowState=FormWindowState.Normal;settings.Activate();return;}
        if(panel!=null||output.Dirty||exiting)return;
        uint id=InputSource.Current(N.GetForegroundWindow());Reset("打开设置",false);Look.Refresh();
        settings=new VoiceSettings(cfg.Routes,id,ShowAccess,BeginTrial,EndTrial,r=>{
            Reset("保存快捷键",false);var old=cfg.Routes;cfg.Routes=r.Copy();
            if(!cfg.Save(Settings.FileName)){cfg.Routes=old;return false;}
            last="已保存语音快捷键";Apply();return true;
        });
        settings.Show();
    }
    bool BeginTrial(Shortcut c,LocalEdit edit){
        if(!Online||panel!=null||gesture.Active||output.Dirty||!edit.Focused||N.GetForegroundWindow()!=settings.Handle||Access.Marked(edit.Handle))return false;
        Reset("本地试说",false);source.Enabled=false;
        originalWindow=settings.Handle;originalLayout=heldLayout=InputSource.Current(originalWindow);
        testing=edit.Focused&&N.GetForegroundWindow()==originalWindow&&output.Begin(c,cfg.Scan,true);
        if(!testing)Apply();else RefreshTray();
        return testing;
    }
    bool EndTrial(){
        if(!testing)return false;
        testing=false;bool ok=output.Release();last=ok?"测试键已释放":"按键释放受阻";Apply();return ok;
    }
}
}
