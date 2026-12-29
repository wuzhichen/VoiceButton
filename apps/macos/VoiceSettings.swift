import AppKit
import Carbon

final class HoldButton:NSButton {
    var begin:(()->Bool)?,end:(()->Void)?
    override func mouseDown(with event:NSEvent){
        guard isEnabled,begin?()==true else{return}
        defer {end?()};super.mouseDown(with:event)
    }
}
final class VoiceSettings:NSObject,NSWindowDelegate {
    let window=NSWindow(contentRect:NSRect(x:0,y:0,width:564,height:562),styleMask:[.titled,.closable,.miniaturizable],backing:.buffered,defer:false)
    let mode=NSPopUpButton(),target=NSPopUpButton(),key=NSPopUpButton()
    let sourceLabel=NSTextField(labelWithString:""),note=NSTextField(wrappingLabelWithString:""),feedback=NSTextField(wrappingLabelWithString:"")
    let adopt=NSButton(),record=NSButton(),trial=HoldButton(),save=NSButton(),sample=NSTextView()
    var inputs=[InputIdentity](),installed=Set<String>(),opened=InputIdentity(id:"",label:"未识别")
    var draft=Routing(),choice:Shortcut?,proposal:Shortcut?,keys=[Shortcut]()
    var monitor:Any?,deadline:Timer?,state=RecorderState(),limit:Timer?
    var recording:Bool {monitor != nil}
    var trying=false
    var source:String {draft.mode == .follow && inputs.indices.contains(target.indexOfSelectedItem) ? inputs[target.indexOfSelectedItem].id : opened.id}
    var provider:String {draft.mode == .fixed ? draft.fixed : (inputs.first(where:{$0.id==source})?.label ?? opened.label)}
    override init(){
        super.init();window.title="VoiceButton · 语音输入";window.isReleasedWhenClosed=false;window.delegate=self;window.center()
        let v=window.contentView!
        func place(_ a:NSView,_ x:CGFloat,_ y:CGFloat,_ w:CGFloat,_ h:CGFloat){a.frame=NSRect(x:x,y:562-y-h,width:w,height:h);v.addSubview(a)}
        func label(_ s:String,_ x:CGFloat,_ y:CGFloat,_ w:CGFloat,_ size:CGFloat=13,_ weight:NSFont.Weight = .regular){let l=NSTextField(labelWithString:s);l.font = .systemFont(ofSize:size,weight:weight);place(l,x,y,w,26)}
        func button(_ b:NSButton,_ text:String,_ act:Selector,_ x:CGFloat,_ y:CGFloat,_ w:CGFloat){b.title=text;b.bezelStyle = .rounded;b.target=self;b.action=act;place(b,x,y,w,32)}
        func line(_ y:CGFloat){let l=NSBox();l.boxType = .separator;place(l,24,y,516,1)}
        label("语音快捷键",24,19,330,21,.semibold);sourceLabel.textColor = .secondaryLabelColor;place(sourceLabel,25,52,387,22)
        button(NSButton(),"权限检查…",#selector(permissions),312,15,118);button(NSButton(),"重新检测",#selector(rescan),430,15,114);line(82)
        for (i,l) in ["工作模式","适用对象","按住说话键"].enumerated(){label(l,26,104+CGFloat(i)*41,98)}
        mode.addItems(withTitles:Mapping.allCases.map{$0.title});mode.target=self;mode.action=#selector(modeChanged);place(mode,130,99,410,30)
        target.target=self;target.action=#selector(targetChanged);place(target,130,140,410,30)
        key.target=self;key.action=#selector(chosen);place(key,130,181,279,30)
        button(record,"录制快捷键",#selector(startRecord),412,179,132)
        note.font = .systemFont(ofSize:12);note.textColor = .secondaryLabelColor;place(note,27,222,391,60)
        button(adopt,"采用建议",#selector(useCandidate),420,221,124);line(284)
        label("本地试说",25,302,130,15,.semibold);button(trial,"按住测试",#selector(noAction),413,293,131);trial.refusesFirstResponder=true
        trial.begin={ [weak self] in self?.beginTest() ?? false };trial.end={ [weak self] in self?.endTest() }
        let scroll=NSScrollView();scroll.hasVerticalScroller=true;scroll.borderType = .bezelBorder;place(scroll,25,335,514,96)
        sample.frame=NSRect(origin:.zero,size:scroll.contentSize);sample.isRichText=false;sample.font = .systemFont(ofSize:15);sample.textContainerInset=NSSize(width:7,height:7);sample.isVerticallyResizable=true;sample.isHorizontallyResizable=false;sample.autoresizingMask=[.width];sample.textContainer?.widthTracksTextView=true;sample.allowsUndo=false;scroll.documentView=sample
        feedback.font = .systemFont(ofSize:12);feedback.textColor = .secondaryLabelColor;place(feedback,27,443,511,48)
        line(499);button(NSButton(),"恢复原版右 Option",#selector(original),20,513,168);button(NSButton(),"取消",#selector(cancel),340,513,86);button(save,"保存",#selector(commit),428,513,115)
        window.initialFirstResponder=sample
    }
    func open(){
        if window.isVisible {NSApp.activate(ignoringOtherApps:true);window.makeKeyAndOrderFront(nil);return}
        resetInput("打开设置");draft=routing;mode.selectItem(at:draft.mode.rawValue);scan()
        NSApp.activate(ignoringOtherApps:true);window.makeKeyAndOrderFront(nil)
    }
    func scan(){
        stopRecording();opened=InputIdentity.current();inputs=InputIdentity.sources(opened);installed=InputIdentity.installed(inputs)
        sourceLabel.stringValue="当前输入源："+opened.label+"   ·   已识别 \(installed.count) 个语音工具"
        sourceLabel.toolTip=installed.sorted().joined(separator:"、");configureTarget()
    }
    @objc func permissions(){stopRecording();delegate.showAccess()}
    @objc func rescan(){scan();feedback.stringValue="已刷新检测。选择正确的按住说话键，试说后保存。"}
    @objc func modeChanged(){stopRecording();draft.mode=Mapping(rawValue:mode.indexOfSelectedItem) ?? .direct;configureTarget()}
    func configureTarget(){
        target.removeAllItems();target.isEnabled=draft.mode != .direct
        switch draft.mode {
        case .direct:target.addItem(withTitle:"所有输入源 · 不切换工具")
        case .follow:
            for (i,s) in inputs.enumerated(){let title=s.label+(s.id==opened.id ? " · 当前" : "");target.menu?.addItem(NSMenuItem(title:title,action:nil,keyEquivalent:""));target.lastItem?.toolTip=s.id;if i==0{target.selectItem(at:0)}}
            if inputs.isEmpty {target.addItem(withTitle:"未识别输入源，请先切换输入法")}
        case .fixed:
            for t in InputIdentity.tools {target.addItem(withTitle:t+(installed.contains(t) ? " · 已识别" : ""))}
            target.selectItem(at:InputIdentity.tools.firstIndex(of:draft.fixed) ?? 0)
        }
        targetChanged()
    }
    @objc func targetChanged(){
        stopRecording();if draft.mode == .fixed && InputIdentity.tools.indices.contains(target.indexOfSelectedItem){draft.fixed=InputIdentity.tools[target.indexOfSelectedItem]}
        choice=draft.key(source);proposal=nil
        var hint=""
        if provider=="微信输入法" {
            if let found=WeTypeProbe.detect(){proposal=found;hint="微信配置中的按住键：\(found.label)。请核对后采用。"}
            else {proposal = .original;hint="未读到可确认的微信配置。右 Option 为原版预设，不是检测结果。"}
        } else if provider=="豆包输入法" {proposal=Shortcut([58]);hint="可试左 Option（预设）。先在豆包中确认是按住说话，而非免按。"}
        else {hint="请按该工具设置录制或选择“按住说话”键。单击切换和双击启动不适用。"}
        let info=["所有输入源共用同一个按住键。","每个输入源单独保存，未配置的输入源不触发语音。","仅模拟该工具的全局键，不切换或启动输入法。"]
        note.stringValue=info[draft.mode.rawValue]+"\n"+hint;adopt.isEnabled=proposal != nil
        displayChoice();feedback.stringValue="按住测试，等语音条出现再说话，松开后查看上方结果。测试文字关闭即清空，不会自动发送。"
    }
    func persistDraft(_ chord:Shortcut){
        guard draft.mode != .follow || !source.isEmpty else{return}
        draft.assign(chord,source)
    }
    func displayChoice(){
        keys=([61,58,63,54,55,62,59,60,56] as [VK]).compactMap{Shortcut([$0])}+Shortcut.fkeys.compactMap{Shortcut([$0])}
        if let c=choice,!keys.contains(c){keys.append(c)}
        key.removeAllItems();key.addItem(withTitle:"请选择或录制快捷键");key.addItems(withTitles:keys.map{$0.label});key.selectItem(at:choice.flatMap{keys.firstIndex(of:$0)}.map{$0+1} ?? 0)
        let validChoice=choice != nil && (draft.mode != .follow || !source.isEmpty)
        trial.isEnabled=validChoice
        save.isEnabled=validChoice || draft != routing
    }
    @objc func chosen(){stopRecording();let i=key.indexOfSelectedItem-1;choice=keys.indices.contains(i) ? keys[i] : nil;if let c=choice{persistDraft(c)};displayChoice();warn()}
    func warn(){feedback.stringValue="请确保此键仅用于按住说话。若与系统或应用快捷键冲突，可能触发其他操作。按住测试后再保存。"}
    @objc func useCandidate(){stopRecording();choice=proposal;if let c=choice{persistDraft(c)};displayChoice();warn()}
    @objc func original(){stopRecording();draft.mode = .direct;mode.selectItem(at:0);configureTarget();choice = .original;persistDraft(.original);displayChoice();feedback.stringValue="将恢复所有输入源使用右 Option，点保存才生效。其他工具已保存的方案不会丢失。"}
    @objc func startRecord(){
        if recording {stopRecording();feedback.stringValue="已取消录制。";return}
        guard owner==nil,!active,!trying,!busy(),!IsSecureEventInputEnabled() else {feedback.stringValue="请先结束语音或退出安全输入。";return}
        state=RecorderState();record.title="取消录制";trial.isEnabled=false;save.isEnabled=false
        feedback.stringValue="请按下并松开一组快捷键。支持左右修饰键、Fn、F1–F20 和组合键。Esc 取消，8 秒后自动停止。"
        monitor=NSEvent.addLocalMonitorForEvents(matching:[.flagsChanged,.keyDown,.keyUp]){[weak self] e in
            guard let self=self,self.window.isKeyWindow,self.recording else{return e}
            let code=e.keyCode;let down:Bool
            if e.type == .flagsChanged {
                let rawFlags=e.cgEvent?.flags.rawValue ?? UInt64(e.modifierFlags.rawValue)
                guard let pressed=RecorderState.modifierDown(code,rawFlags,self.state.held.contains(code)) else{return nil}
                down=pressed
            }
            else {if e.type == .keyDown && e.isARepeat {return nil};down=e.type == .keyDown}
            switch self.state.edge(code,down){
            case .waiting:break
            case .accepted(let chord):self.stopRecording();self.choice=chord;self.persistDraft(chord);self.displayChoice();self.warn()
            case .cancel:self.stopRecording();self.feedback.stringValue="已取消录制。"
            case .invalid:self.stopRecording();self.feedback.stringValue="不支持这个快捷键。请不要使用普通单字、回车、删除或退出类组合键。"
            };return nil
        }
        deadline=Timer.scheduledTimer(withTimeInterval:8,repeats:false){[weak self] _ in self?.stopRecording();self?.feedback.stringValue="录制超时，保留原来的按键。"}
    }
    func stopRecording(){guard let token=monitor else{return};NSEvent.removeMonitor(token);monitor=nil;state=RecorderState();deadline?.invalidate();deadline=nil;record.title="录制快捷键";displayChoice()}
    @objc func noAction(){}
    func beginTest()->Bool {
        guard running,owner==nil,!active,!paused,!recording,!trying,let c=choice,window.isKeyWindow else{feedback.stringValue="请先恢复手势并结束当前语音。";return false}
        window.makeFirstResponder(sample)
        guard window.firstResponder === sample,lease.begin(c) else{feedback.stringValue="测试未启动。请检查辅助功能权限，松开其他按键后重试。";return false}
        trying=true;delegate.refreshIcon();feedback.stringValue="测试中：\(c.label) 已按下。松开鼠标结束。"
        let safety=Timer(timeInterval:15,repeats:false){[weak self] _ in self?.endTest()};limit=safety;RunLoop.main.add(safety,forMode:.common);return true
    }
    func endTest(){guard trying else{return};trying=false;limit?.invalidate();limit=nil;lease.end();delegate.refreshIcon();feedback.stringValue="测试键已释放。若文字正确出现，请点击保存。否则请核对工具的按住说话设置。"}
    @objc func commit(){
        guard !recording,!trying else{return}
        if let c=choice,draft.mode != .follow || !source.isEmpty {draft.assign(c,source)}
        guard draft != routing || (choice != nil && (draft.mode != .follow || !source.isEmpty)) else{return}
        resetInput("保存快捷键");routing=draft;draft.save()
        let savedLabel=choice?.label ?? selectedVoiceKey()?.label ?? routing.mode.title
        lastStatus="已保存 · "+savedLabel;delegate.refreshIcon();window.close()
    }
    @objc func cancel(){window.close()}
    func windowDidResignKey(_ notification:Notification){
        if recording {stopRecording();feedback.stringValue="窗口已失去焦点，录制取消。"}
        if trying {endTest();feedback.stringValue="窗口已失去焦点，测试键已释放。"}
    }
    func windowWillClose(_ notification:Notification){stopRecording();endTest();sample.string="";sample.undoManager?.removeAllActions()}
}
