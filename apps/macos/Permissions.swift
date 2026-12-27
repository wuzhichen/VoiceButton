import Cocoa
import IOKit.hid

struct AccessState: Equatable {
    let ax:Bool, hid:Bool, posting:Bool
    static func read() -> Self {
        let ax=AXIsProcessTrusted()
        let hid=IOHIDCheckAccess(kIOHIDRequestTypeListenEvent)==kIOHIDAccessTypeGranted
        return Self(ax:ax,hid:hid,posting:CGPreflightPostEventAccess())
    }
    var count:Int {(ax ? 1 : 0)+(hid ? 1 : 0)}
    var ready:Bool {ax && hid && posting}
    var title:String {
        switch (ax,hid){
        case (false,false):return "两项权限待授权"
        case (false,true):return "辅助功能待授权"
        case (true,false):return "输入监控待授权"
        case (true,true):return "两项权限均已授权"
        }
    }
    static func label(_ ok:Bool)->String {ok ? "已授权" : "待授权"}
    static func symbol(_ ok:Bool)->String {ok ? "checkmark.circle.fill" : "exclamationmark.circle.fill"}
    static func color(_ ok:Bool)->NSColor {ok ? .systemGreen : .systemOrange}
    // A full-color, non-template menu image so AppKit does not tint both states gray.
    static func menuIcon(_ ok:Bool)->NSImage {
        let icon=NSImage(size:NSSize(width:16,height:16),flipped:false){ _ in
            color(ok).setFill();NSBezierPath(ovalIn:NSRect(x:1,y:1,width:14,height:14)).fill()
            let path=NSBezierPath();path.lineWidth=1.8;path.lineCapStyle = .round;path.lineJoinStyle = .round
            NSColor.white.setStroke();NSColor.white.setFill()
            if ok {path.move(to:NSPoint(x:4.6,y:8));path.line(to:NSPoint(x:7,y:5.7));path.line(to:NSPoint(x:11.5,y:10.6))}
            else {path.move(to:NSPoint(x:8,y:11.6));path.line(to:NSPoint(x:8,y:7.5));NSBezierPath(ovalIn:NSRect(x:7,y:3.6,width:2,height:2)).fill()}
            path.stroke();return true
        };icon.isTemplate=false;return icon
    }
    static func check(){
        for (a,h,n,t) in [(false,false,0,"两项权限待授权"),(true,false,1,"输入监控待授权"),(false,true,1,"辅助功能待授权"),(true,true,2,"两项权限均已授权")] {
            let v=Self(ax:a,hid:h,posting:true);precondition(v.count==n && v.title==t && v.ready==(a && h))
            for b in [a,h] {precondition((symbol(b)=="checkmark.circle.fill")==b && (label(b)=="已授权")==b)}
        }
        let stale=Self(ax:true,hid:true,posting:false);precondition(stale.count==2 && !stale.ready)
        print("PASS: permissions 00/01/10/11, per-row symbols and text, authorization vs. posting readiness")
    }
}

private final class AccessRow:NSView {
    let badge=NSImageView(), status=NSTextField(labelWithString:""),button=NSButton()
    init(_ name:String,_ description:String,_ action:Selector,_ y:CGFloat){
        super.init(frame:NSRect(x:24,y:y,width:456,height:72))
        badge.frame=NSRect(x:0,y:24,width:24,height:24);badge.imageScaling = .scaleProportionallyUpOrDown;addSubview(badge)
        let title=NSTextField(labelWithString:name);title.font = .systemFont(ofSize:15,weight:.semibold);title.frame=NSRect(x:35,y:37,width:78,height:21);addSubview(title)
        status.frame=NSRect(x:116,y:37,width:94,height:20);status.font = .systemFont(ofSize:13,weight:.medium);addSubview(status)
        let hint=NSTextField(labelWithString:description);hint.font = .systemFont(ofSize:12);hint.textColor = .secondaryLabelColor;hint.frame=NSRect(x:35,y:14,width:302,height:19);addSubview(hint)
        button.bezelStyle = .rounded;button.frame=NSRect(x:342,y:20,width:116,height:32);button.target=delegate;button.action=action;button.setAccessibilityLabel("打开"+name+"设置");addSubview(button)
    }
    required init?(coder:NSCoder){fatalError()}
    func render(_ ok:Bool){
        let color=AccessState.color(ok)
        badge.image=NSImage(systemSymbolName:AccessState.symbol(ok),accessibilityDescription:nil)?.withSymbolConfiguration(.init(pointSize:20,weight:.medium))
        badge.contentTintColor=color;status.stringValue=AccessState.label(ok)
        status.textColor = .labelColor;button.title=ok ? "查看设置" : "去授权"
    }
}

final class AccessPanel:NSObject,NSWindowDelegate {
    let window=NSWindow(contentRect:NSRect(x:0,y:0,width:504,height:356),styleMask:[.titled,.closable],backing:.buffered,defer:false)
    private let ax=AccessRow("辅助功能","模拟按住语音键和双击回车。",#selector(MenuController.axSettings),215)
    private let hid=AccessRow("输入监控","识别鼠标中键或侧键的按下与松开。",#selector(MenuController.hidSettings),142)
    private let heading=NSTextField(labelWithString:""),progress=NSTextField(labelWithString:""),note=NSTextField(wrappingLabelWithString:"")
    private var timer:Timer?,last:AccessState?,lastState=""
    override init(){
        super.init();window.title="VoiceButton · 权限检查";window.isReleasedWhenClosed=false;window.delegate=self;window.center()
        let v=window.contentView!
        heading.frame=NSRect(x:23,y:301,width:380,height:30);heading.font = .systemFont(ofSize:21,weight:.semibold);v.addSubview(heading)
        progress.frame=NSRect(x:391,y:303,width:88,height:24);progress.font = .monospacedDigitSystemFont(ofSize:15,weight:.medium);progress.textColor = .secondaryLabelColor;progress.alignment = .right;v.addSubview(progress)
        for y in [288,215,142] {let line=NSBox();line.boxType = .separator;line.frame=NSRect(x:24,y:y,width:456,height:1);v.addSubview(line)}
        v.addSubview(ax);v.addSubview(hid)
        note.font = .systemFont(ofSize:13);note.textColor = .secondaryLabelColor;note.frame=NSRect(x:24,y:63,width:456,height:62);v.addSubview(note)
        let retry=NSButton(title:"重新检测",target:self,action:#selector(recheck));retry.frame=NSRect(x:18,y:17,width:109,height:32);v.addSubview(retry)
        let close=NSButton(title:"关闭",target:self,action:#selector(done));close.frame=NSRect(x:390,y:17,width:95,height:32);close.keyEquivalent="\r";v.addSubview(close)
    }
    func show(){
        refresh(true);NSApp.activate(ignoringOtherApps:true);window.makeKeyAndOrderFront(nil)
        timer?.invalidate();let t=Timer(timeInterval:1.0,repeats:true){[weak self] _ in self?.refresh(false)};t.tolerance=0.15;timer=t;RunLoop.main.add(t,forMode:.common)
    }
    func windowDidBecomeKey(_ n:Notification){refresh(true)}
    func windowWillClose(_ n:Notification){timer?.invalidate();timer=nil;last=nil}
    @objc func done(){window.close()}
    @objc func recheck(){refresh(true)}
    private func refresh(_ force:Bool){
        let a=AccessState.read()
        guard force || a != last || lastState != state else{return}
        if force || a != last {reconnect(a);delegate.refreshIcon()}
        last=a;lastState=state;heading.stringValue=a.title;progress.stringValue="\(a.count) / 2"
        ax.render(a.ax);hid.render(a.hid)
        if !a.ax || !a.hid {note.stringValue="点击“去授权”，在系统设置中开启 VoiceButton。此页会自动更新。如果已经开启但状态没有变化，请退出并重新打开 VoiceButton。"}
        else if !running {note.stringValue=state+"。权限已齐，无需重复授权。"}
        else {note.stringValue=paused ? "权限已齐。手势目前已暂停，可在菜单栏选择“继续使用”。" : "鼠标监听已启用。关闭这个窗口后，就可以长按鼠标说话了。"}
    }
}
