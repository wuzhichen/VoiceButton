import Cocoa
import IOKit.hid
import Darwin
import Carbon
import ServiceManagement
import OSLog

let log=Logger(subsystem:"local.voicebutton.mac",category:"app")

// IOHID drives speech independently of the optional Quartz gate.
let testing = CommandLine.arguments.contains("--check")
let prefs=UserDefaults.standard
prefs.register(defaults:["hold":180,"trigger":3,"double":true,"finder":true,"guardCaret":true])
var threshold = testing ? 0.18 : Double(prefs.integer(forKey:"hold"))/1000
var trigger:UInt32 = testing ? 3 : UInt32(clamping:prefs.integer(forKey:"trigger"))
var doubleEnabled=testing || prefs.bool(forKey:"double")
var finderEnabled=testing || prefs.bool(forKey:"finder")
var paused=false, running=testing, lastStatus="等待操作"
func resetInput(_ reason:String){
    voiceSettings?.endTest();voiceSettings?.stopRecording();stop(reason);cancelClicks();clearPanel();forgetPosition();clearGate();generation += 1;blockedUntil=now()+0.3
}
var clock = 0.0
func now() -> Double { testing ? clock : ProcessInfo.processInfo.systemUptime }
var owner: UInt32?
var generation = 0, began = 0.0, active = false, before = 0
var testEvents = [Bool]()
func modifiers() -> CGEventFlags { testing ? [] : CGEventSource.flagsState(.hidSystemState) }
func busy() -> Bool { simBusy || !modifiers().intersection([.maskAlternate,.maskShift,.maskControl,.maskCommand]).isEmpty }
var routing=testing ? Routing() : Routing.load()
let lease=KeyLease()
var nextVoiceKey:Shortcut?
var voiceSettings:VoiceSettings?
func selectedVoiceKey()->Shortcut? {
    if routing.mode == .follow {return routing.key(InputIdentity.current().id)}
    return routing.key("")
}
func sendVoiceKey(_ down:Bool)->Bool {
    if down {guard let key=nextVoiceKey,lease.begin(key,dry:testing) else{return false}}
    else if !lease.end(dry:testing){return false}
    if testing {testEvents.append(down)}
    return true
}


// Only store element identifiers and gesture metadata, never the field contents.
struct Focus {
    let pid:pid_t
    let node:AXUIElement?
    func same(_ other:Focus?) -> Bool {
        guard let other=other, pid==other.pid else {return false}
        if testing {return true}
        guard let lhs=node,let rhs=other.node else {return false}
        return CFEqual(lhs,rhs)
    }
}
struct Click {let focus:Focus;let point:CGPoint;let device:UInt32;let time:Double}
var first:Click?,press:Click?,blockedUntil=0.0
var simFocus:pid_t=1,simPoint=CGPoint.zero,simEditable=true,simBusy=false,simSelection=0,simMarked=0,returns:[Int64]=[]
let excludedBundles:Set<String>=[
    "com.apple.Terminal","com.googlecode.iterm2","com.mitchellh.ghostty","dev.warp.Warp-Stable",
    "net.kovidgoyal.kitty","org.alacritty","com.github.wez.wezterm","co.zeit.hyper","org.tabby",
    "com.kingtoolbox.WindTerm","com.1password.1password","com.agilebits.onepassword7",
    "com.bitwarden.desktop","org.keepassxc.keepassxc","com.microsoft.rdc.macos",
    "com.carriez.flutter_hbb","tv.parsec.www","com.edovia.screens.mac"
]
func isExcludedBundle(_ id:String)->Bool {excludedBundles.contains(id)}
func attr(_ node:AXUIElement,_ name:String)->CFTypeRef? {
    var value:CFTypeRef?
    guard AXUIElementCopyAttributeValue(node,name as CFString,&value) == .success else {return nil}
    return value
}
func asNode(_ value:CFTypeRef?)->AXUIElement? {
    guard let value=value, CFGetTypeID(value)==AXUIElementGetTypeID() else {return nil}
    return (value as! AXUIElement)
}
func rangeLength(_ el:AXUIElement,_ key:String)->Int? {
    guard let v=attr(el,key),CFGetTypeID(v)==AXValueGetTypeID() else{return nil}
    var r=CFRange(location:0,length:0)
    guard AXValueGetValue(v as! AXValue,.cfRange,&r) else{return nil}
    return max(0,r.length)
}
func permitsReturn(_ selectedLen:Int?,_ markedLen:Int?)->Bool {
    if let s=selectedLen,s>0 {return false}
    if let m=markedLen,m>0 {return false}
    return true
}
func currentFocus()->Focus? {
    if testing {return simFocus>0 ? Focus(pid:simFocus,node:nil) : nil}
    guard capture==nil,!IsSecureEventInputEnabled(),let app=NSWorkspace.shared.frontmostApplication,
          app.processIdentifier != getpid(),let id=app.bundleIdentifier,
          !isExcludedBundle(id) else {return nil}
    let ax=AXUIElementCreateApplication(app.processIdentifier)
    AXUIElementSetMessagingTimeout(ax,0.05)
    guard let target=asNode(attr(ax,"AXFocusedUIElement")) else {return nil}
    AXUIElementSetMessagingTimeout(target,0.05)
    return Focus(pid:app.processIdentifier,node:target)
}
func permits(_ role:String,_ sub:String,_ enabled:Bool,_ editable:Bool) -> Bool {
    let kind=(role+sub).lowercased()
    return enabled && editable && !kind.contains("secure") && !kind.contains("password") &&
        ["AXTextArea","AXTextField","AXComboBox","AXSearchField","AXGroup","AXWebArea"].contains(role)
}
func writable(_ el:AXUIElement,_ key:String)->Bool {
    var flag=DarwinBoolean(false)
    return AXUIElementIsAttributeSettable(el,key as CFString,&flag) == .success && flag.boolValue
}
func editable(_ target:Focus)->Bool {
    if testing {return simEditable}
    guard let el=target.node else {return false}
    let role=attr(el,"AXRole") as? String ?? "",sub=attr(el,"AXSubrole") as? String ?? ""
    let enabled=(attr(el,"AXEnabled") as? Bool) != false && (attr(el,"AXReadOnly") as? Bool) != true
    guard permits(role,sub,enabled,true) else {lastStatus="未发送：非可用文本框";return false}
    let declared=attr(el,"AXEditable") as? Bool
    let selfEditable=asNode(attr(el,"AXEditableAncestor")).map{CFEqual($0,el)} ?? false
    let rich=role=="AXWebArea" || role=="AXGroup"
    let ok=declared ?? (selfEditable || (!rich && (writable(el,"AXValue") || writable(el,"AXSelectedText"))))
    if !ok {lastStatus="未发送：无法确认可编辑"}
    return ok
}
// Mouse gating operates on Quartz button 2. IOHID usage 3 still drives voice.
var protect = testing || prefs.bool(forKey:"guardCaret")
var downPoint=CGPoint.zero,dragCancelled=false
let replayTag:Int64=0x56424D494444
struct MiddleGate {
    enum Result {case pass,block,replay,passthrough}
    var downAt:Double?,origin:CGPoint?,discard=false,passed=false
    mutating func take(_ type:CGEventType,_ t:Double,_ enabled:Bool,_ voice:Bool,_ limit:Double,_ point:CGPoint?=nil)->Result {
        if type == .otherMouseDown {
            downAt=nil;origin=nil;discard=false;passed=false
            guard enabled else{return .pass}
            downAt=t;origin=point;discard=voice;return .block
        }
        if passed {
            if type == .otherMouseUp {passed=false}
            return .pass
        }
        guard let since=downAt else {return enabled && voice ? .block : .pass}
        if type == .otherMouseDragged,!discard,!voice,t-since<limit,let start=origin,let cur=point,!near(start,cur) {
            downAt=nil;origin=nil;discard=false;passed=true
            return .passthrough
        }
        discard=discard || voice || t-since>=limit
        if type == .otherMouseUp {
            defer {downAt=nil;origin=nil;discard=false}
            return discard || t<since ? .block : .replay
        }
        return .block
    }
}
var mg=MiddleGate()
final class GateRunner {
    private var lock=os_unfair_lock()
    private var thread:Thread?,runLoop:CFRunLoop?,port:CFMachPort?,source:CFRunLoopSource?
    private var pendingMouse:CGEvent?,gateState=MiddleGate()
    private var runningFlag=false,pausedFlag=false,protectFlag=false,triggerFlag:UInt32=3,thresholdVal=0.18
    private var heldVoice=false,tailUntil=0.0,sawMiddleFlag=false
    private func synced<T>(_ body:()->T)->T {os_unfair_lock_lock(&lock);defer{os_unfair_lock_unlock(&lock)};return body()}
    var isInstalled:Bool {synced{port != nil}}
    var sawMiddle:Bool {synced{sawMiddleFlag}}
    func syncConfig(){
        let r=running,p=paused,g=protect,t=trigger,h=threshold
        synced{runningFlag=r;pausedFlag=p;protectFlag=g;triggerFlag=t;thresholdVal=h}
    }
    func clear(){synced{pendingMouse=nil;gateState=MiddleGate();heldVoice=false;tailUntil=0}}
    func clearTail(){synced{tailUntil=0}}
    func clearPendingIfIdle(){
        synced{
            guard !heldVoice else{return}
            pendingMouse=nil;gateState.downAt=nil;gateState.origin=nil;gateState.discard=false;gateState.passed=false
        }
    }
    func beginVoice(){
        synced{
            heldVoice=true;sawMiddleFlag=gateState.downAt != nil
            if gateState.downAt != nil {gateState.discard=true}
        }
    }
    func endVoice(_ normal:Bool)->Bool {
        synced{
            guard heldVoice else{return false}
            heldVoice=false;tailUntil=ProcessInfo.processInfo.systemUptime+(normal ? 0.10 : 0)
            return true
        }
    }
    func install(){
        syncConfig()
        guard !isInstalled,protect,trigger==3,running,!paused else{return}
        let ready=DispatchSemaphore(value:0)
        let worker=Thread{[weak self] in
            guard let self=self else{ready.signal();return}
            let rl=CFRunLoopGetCurrent()!
            let mask=[CGEventType.otherMouseDown,.otherMouseDragged,.otherMouseUp].reduce(UInt64(0)){$0 | (1 << $1.rawValue)}
            let refcon=Unmanaged.passUnretained(self).toOpaque()
            guard let tap=CGEvent.tapCreate(tap:.cgSessionEventTap,place:.tailAppendEventTap,options:.defaultTap,eventsOfInterest:mask,callback:{proxy,type,event,userInfo in
                guard let userInfo=userInfo else{return Unmanaged.passUnretained(event)}
                return Unmanaged<GateRunner>.fromOpaque(userInfo).takeUnretainedValue().handle(proxy:proxy,type:type,event:event)
            },userInfo:refcon) else{ready.signal();return}
            let src=CFMachPortCreateRunLoopSource(kCFAllocatorDefault,tap,0)
            self.synced{self.runLoop=rl;self.port=tap;self.source=src}
            if let src=src {CFRunLoopAddSource(rl,src,.commonModes)}
            CGEvent.tapEnable(tap:tap,enable:true)
            ready.signal()
            CFRunLoopRun()
            CGEvent.tapEnable(tap:tap,enable:false);CFMachPortInvalidate(tap)
            if let src=src {CFRunLoopRemoveSource(rl,src,.commonModes)}
            self.synced{if self.port === tap {self.port=nil;self.source=nil;self.runLoop=nil};self.pendingMouse=nil;self.gateState=MiddleGate()}
        }
        worker.name="VoiceButton.MiddleGate";worker.qualityOfService = .userInteractive
        synced{thread=worker};worker.start()
        _ = ready.wait(timeout:.now()+1.0)
    }
    func remove(){
        let (tap,src,rl):(CFMachPort?,CFRunLoopSource?,CFRunLoop?)=synced{
            guard port != nil else {return (nil,nil,nil)}
            heldVoice=false;tailUntil=0;pendingMouse=nil;gateState=MiddleGate()
            let out=(port,source,runLoop);port=nil;source=nil;runLoop=nil;thread=nil;return out
        }
        if let tap=tap {CGEvent.tapEnable(tap:tap,enable:false);CFMachPortInvalidate(tap)}
        if let rl=rl {if let src=src {CFRunLoopRemoveSource(rl,src,.commonModes)};CFRunLoopStop(rl)}
    }
    private func handle(proxy:CGEventTapProxy,type:CGEventType,event e:CGEvent)->Unmanaged<CGEvent>? {
        if type == .tapDisabledByTimeout || type == .tapDisabledByUserInput {
            let tap:CFMachPort?=synced{pendingMouse=nil;gateState=MiddleGate();return port}
            if let tap=tap {CGEvent.tapEnable(tap:tap,enable:true)}
            return Unmanaged.passUnretained(e)
        }
        guard e.getIntegerValueField(.mouseEventButtonNumber)==2,e.getIntegerValueField(.eventSourceUserData) != replayTag else{return Unmanaged.passUnretained(e)}
        let pressed=type == .otherMouseDown
        let uptime=ProcessInfo.processInfo.systemUptime
        let modified=pressed && !e.flags.intersection([.maskShift,.maskControl,.maskCommand,.maskAlternate]).isEmpty
        let eventTime=Double(e.timestamp)/1e9,loc=e.location
        enum Decision {case pass,block,replay(CGEvent),passthrough(CGEvent?)}
        let decision:Decision=synced{
            let voice=heldVoice || uptime<tailUntil
            let enabled=runningFlag && !pausedFlag && protectFlag && triggerFlag==3 && (voice || !modified)
            let action=gateState.take(type,eventTime,enabled,voice,thresholdVal,loc)
            if pressed {pendingMouse=action == .block ? e.copy() : nil}
            if voice && action == .block {sawMiddleFlag=true}
            defer {if type == .otherMouseUp {pendingMouse=nil}}
            switch action {
            case .pass:return .pass
            case .block:return .block
            case .replay:if let d=pendingMouse {pendingMouse=nil;return .replay(d)};return .block
            case .passthrough:let d=pendingMouse;pendingMouse=nil;return .passthrough(d)
            }
        }
        switch decision {
        case .pass:return Unmanaged.passUnretained(e)
        case .block:return nil
        case .replay(let d):
            if let u=e.copy(){
                d.setIntegerValueField(.eventSourceUserData,value:replayTag);u.setIntegerValueField(.eventSourceUserData,value:replayTag)
                d.tapPostEvent(proxy);u.tapPostEvent(proxy)
            }
            return nil
        case .passthrough(let d):
            if let d=d {d.setIntegerValueField(.eventSourceUserData,value:replayTag);d.tapPostEvent(proxy)}
            DispatchQueue.main.async{cancelDraggedPress()}
            return Unmanaged.passUnretained(e)
        }
    }
}
let gate=GateRunner()
func clearGate(){mg=MiddleGate();gate.clear()}
func gestureAppName(_ bundleId:String?,_ localizedName:String?)->String? {
    let id=(bundleId ?? "").lowercased(),name=(localizedName ?? "").lowercased()
    guard !id.hasSuffix("helper") && !id.hasSuffix("launcher") else {return nil}
    if id.contains("betterandbetter") || name.contains("betterandbetter") {return localizedName ?? "BetterAndBetter"}
    if id == "com.hegenberg.bettertouchtool" || name == "bettertouchtool" {return localizedName ?? "BetterTouchTool"}
    if id.contains("mac-mouse-fix") || name == "mac mouse fix" {return localizedName ?? "Mac Mouse Fix"}
    return nil
}
func conflictingGestureApp()->String? {
    guard !testing else {return nil}
    for app in NSWorkspace.shared.runningApplications where !app.isTerminated && app.processIdentifier != getpid() {
        if let name=gestureAppName(app.bundleIdentifier,app.localizedName) {return name}
    }
    return nil
}
func installGate(){
    guard conflictingGestureApp() == nil else {removeGate();return}
    gate.install()
}
func removeGate(){gate.remove();mg=MiddleGate()}
func cancelDraggedPress(){guard !active,owner != nil else{return};dragCancelled=true;cancelClicks()}
// Offset-only fallback for drivers that do not expose a Quartz middle click.
// Never ask for AXValue or the selected text. Never move to a guessed end.
struct Position {
    let offset:Int, length:Int, count:Int, time:Double
    func correction(_ after:Position,_ interrupted:Bool)->Int? {
        guard !interrupted, length==0,after.length==0,offset>0,offset<=count,
            after.count==count,after.offset>=0,after.offset<offset,
            after.time>=time,after.time-time<0.50 else {return nil}
        return offset
    }
}
var lastPos:Position?,watched:Focus?,sampler:Timer?
func forgetPosition(){sampler?.invalidate();sampler=nil;lastPos=nil;watched=nil}
func readPosition(_ el:AXUIElement)->Position? {
    guard let n=attr(el,"AXNumberOfCharacters") as? NSNumber,
          let v=attr(el,"AXSelectedTextRange"),CFGetTypeID(v)==AXValueGetTypeID() else{return nil}
    var r=CFRange(location:0,length:0)
    guard AXValueGetValue(v as! AXValue,.cfRange,&r),r.location>=0,r.location<=n.intValue else{return nil}
    return Position(offset:r.location,length:r.length,count:n.intValue,time:now())
}
func startProtect(){
    guard !testing,protect,trigger==3 else{return}
    gate.beginVoice()
    forgetPosition()
    guard capture==nil,let f=currentFocus(),let el=f.node,editable(f),writable(el,"AXSelectedTextRange") else{return}
    watched=f;lastPos=readPosition(el)
    let id=generation
    let timer=Timer(timeInterval:0.105,repeats:true){ _ in
        guard id==generation,active,f.same(currentFocus()) else {forgetPosition();return}
        lastPos=readPosition(el)
    }
    sampler=timer;RunLoop.main.add(timer,forMode:.common)
}
func endProtect(_ normal:Bool){
    guard gate.endVoice(normal) else{return}
    defer {forgetPosition()}
    guard normal,capture==nil,let f=watched,let el=f.node,let prev=lastPos,prev.length==0,prev.offset>0 else{return}
    let token=generation, released=now()
    var finished=false
    for delay in [0.0,0.035,0.09,0.17,0.25] {
        DispatchQueue.main.asyncAfter(deadline:.now()+delay){
            guard !finished,token==generation,!paused,running,protect,owner==nil else{return}
            let elapsed=now()-prev.time
            let userInput=[CGEventType.leftMouseDown,.rightMouseDown,.leftMouseDragged,.keyDown,.scrollWheel].contains{CGEventSource.secondsSinceLastEventType(.combinedSessionState,eventType:$0)<=elapsed}
            guard !userInput,now()-released<0.32,f.same(currentFocus()),let pos=readPosition(el),pos.count==prev.count,pos.length==0,pos.offset<=prev.offset else {finished=true;return}
            guard let at=prev.correction(pos,false) else{return}
            finished=true
            guard f.same(currentFocus()),let check=readPosition(el),check.offset==pos.offset,prev.correction(check,false)==at else{return}
            var range=CFRange(location:at,length:0)
            if let v=AXValueCreate(.cfRange,&range),AXUIElementSetAttributeValue(el,kAXSelectedTextRangeAttribute as CFString,v) == .success {lastStatus="已纠正松手时的光标回跳"}
        }
    }
}

func pointer()->CGPoint {testing ? simPoint : NSEvent.mouseLocation}
func near(_ a:CGPoint,_ b:CGPoint)->Bool {hypot(a.x-b.x,a.y-b.y)<=10}
func cancelClicks(){press=nil;first=nil}
func clickDown(_ device:UInt32){
    press=nil
    guard doubleEnabled,began>=blockedUntil,let focus=currentFocus() else {first=nil;return}
    press=Click(focus:focus,point:pointer(),device:device,time:began)
}
func returnAllowed(_ target:Focus)->Bool {
    guard editable(target) else {return false}
    if testing {return permitsReturn(simSelection,simMarked)}
    guard let el=target.node else {return false}
    let marked=rangeLength(el,"AXMarkedTextRange")
    if let m=marked,m>0 {lastStatus="未发送：输入法组字中";return false}
    let selected=rangeLength(el,"AXSelectedTextRange")
    if let s=selected,s>0 {lastStatus="未发送：存在选中文字";return false}
    return permitsReturn(selected,marked)
}
func emitReturn(_ focus:Focus,_ token:Int,_ time:Double){
    guard running,!paused,doubleEnabled,generation==token,owner==nil,!active,capture==nil,!busy(),focus.same(currentFocus()),returnAllowed(focus) else {return}
    guard let down=CGEvent(keyboardEventSource:nil,virtualKey:36,keyDown:true),let up=CGEvent(keyboardEventSource:nil,virtualKey:36,keyDown:false) else {return}
    down.flags=[];up.flags=[]
    guard focus.same(currentFocus()),!busy(),now()-time<0.5 else {return}
    if testing {
        for e in [down,up]{precondition(e.getIntegerValueField(.keyboardEventKeycode)==36 && e.flags.isEmpty);returns.append(e.type == .keyDown ? 36 : -36)}
    } else {down.postToPid(focus.pid);up.postToPid(focus.pid);lastStatus="已发送一次 Enter"}
}
func clickUp(){
    let released=now()
    guard let current=press, released-current.time<threshold, !busy(),near(current.point,pointer()),current.focus.same(currentFocus()) else {cancelClicks();return}
    press=nil
    let interval=testing ? 0.4 : min(0.5,max(0.25,NSEvent.doubleClickInterval))
    guard let previous=first,current.device==previous.device,current.time-previous.time<=interval,
          current.focus.same(previous.focus),near(previous.point,current.point) else {first=current;return}
    first=nil;blockedUntil=released+0.45
    let ticket=generation
    #if VECTOR_TESTS
    if testing { pendingReturn = (current.focus, ticket, released); return }
    #endif
    if testing {emitReturn(current.focus,ticket,released)} else {
        DispatchQueue.main.asyncAfter(deadline:.now()+0.045){emitReturn(current.focus,ticket,released)}
    }
}

func shouldCapture(_ bundle:String?,_ role:String)->Bool {
    guard bundle=="com.apple.finder" else {return false}
    return ["AXList","AXCollection","AXGrid","AXTable","AXOutline","AXBrowser","AXScrollArea","AXGroup","AXWindow","AXRow","AXCell","AXImage","AXButton","AXLayoutArea","AXUnknown","AXIcon"].contains(role)
}
func isFinderArea()->Bool {
    guard let app=NSWorkspace.shared.frontmostApplication,app.bundleIdentifier=="com.apple.finder" else {return false}
    let ax=AXUIElementCreateApplication(app.processIdentifier)
    AXUIElementSetMessagingTimeout(ax,0.2)
    var focus:CFTypeRef?,role:CFTypeRef?
    guard AXUIElementCopyAttributeValue(ax,kAXFocusedUIElementAttribute as CFString,&focus) == .success,let obj=focus,CFGetTypeID(obj)==AXUIElementGetTypeID(),AXUIElementCopyAttributeValue(obj as! AXUIElement,kAXRoleAttribute as CFString,&role) == .success,let value=role as? String else {log.debug("访达焦点未知，沿用原快捷键");return false}
    log.debug("访达焦点：\(value,privacy:.public)")
    return shouldCapture(app.bundleIdentifier,value)
}
func safeToWrite(_ initial:Int,_ current:Int)->Bool { initial==current }
func ready(_ nonempty:Bool,_ marked:Bool,_ silence:Double,_ elapsed:Double)->Bool {nonempty && !marked && silence>=0.65 && elapsed>=0.85}
final class VoicePanel:NSPanel {override var canBecomeKey:Bool {true}}
final class VoiceText:NSTextView {
    override func cancelOperation(_ sender:Any?) {dismissCapture(restore:true)}
}
var capture:VoicePanel?, editor:VoiceText?, info:NSTextField?, captureOrigin:NSRunningApplication?, lastEdit=0.0, waiting=false
var noteToken:NSObjectProtocol?,resignToken:NSObjectProtocol?
func clearPanel(restore:Bool=false){
    if let t=noteToken {NotificationCenter.default.removeObserver(t)}
    if let t=resignToken {NotificationCenter.default.removeObserver(t)}
    noteToken=nil;resignToken=nil;waiting=false
    let origin=captureOrigin;captureOrigin=nil
    editor?.string="";capture?.orderOut(nil);capture=nil;editor=nil;info=nil
    if restore,let app=origin,!app.isTerminated {app.activate(options:[])}
}
func dismissCapture(restore:Bool=false){clearPanel(restore:restore);stop("取消访达转写")}
func showPanel(){
    captureOrigin=NSWorkspace.shared.frontmostApplication
    let panel=VoicePanel(contentRect:NSRect(x:0,y:0,width:450,height:118),styleMask:[.titled,.nonactivatingPanel,.fullSizeContentView],backing:.buffered,defer:false)
    panel.titleVisibility = .hidden;panel.titlebarAppearsTransparent=true;panel.isReleasedWhenClosed=false
    panel.level = .floating;panel.hidesOnDeactivate=false;panel.becomesKeyOnlyIfNeeded=false
    panel.collectionBehavior=[.moveToActiveSpace,.fullScreenAuxiliary]
    let label=NSTextField(labelWithString:"访达听写  ·  松开后复制到剪贴板      Esc 取消")
    label.frame=NSRect(x:16,y:86,width:420,height:21);label.textColor = .secondaryLabelColor
    let scroll=NSScrollView(frame:NSRect(x:14,y:12,width:422,height:68));scroll.hasVerticalScroller=true
    let text=VoiceText(frame: NSRect(origin:.zero,size:scroll.contentSize));text.isRichText=false;text.allowsUndo=false
    text.font=NSFont.systemFont(ofSize:16);text.textContainerInset=NSSize(width:5,height:4)
    text.isVerticallyResizable=true;text.isHorizontallyResizable=false;text.autoresizingMask=[.width];text.textContainer?.widthTracksTextView=true
    scroll.documentView=text;panel.contentView?.addSubview(scroll);panel.contentView?.addSubview(label)
    if let r=(NSScreen.screens.first{$0.frame.contains(NSEvent.mouseLocation)} ?? NSScreen.main)?.visibleFrame {panel.setFrameOrigin(NSPoint(x:r.midX-225,y:r.minY+85))}
    capture=panel;editor=text;info=label;lastEdit=now()
    noteToken=NotificationCenter.default.addObserver(forName:NSText.didChangeNotification,object:text,queue:.main){_ in lastEdit=now()}
    panel.makeKeyAndOrderFront(nil);panel.makeFirstResponder(text)
    resignToken=NotificationCenter.default.addObserver(forName:NSWindow.didResignKeyNotification,object:panel,queue:.main){_ in
        DispatchQueue.main.async {if let p=capture,!p.isKeyWindow {dismissCapture(restore:false)}}
    }
}
func settle(_ token:Int,_ released:Double){
    guard token==generation,let text=editor,let panel=capture,waiting else{return}
    guard panel.isKeyWindow else {clearPanel();return}
    let elapsed=now()-released
    let nonempty = !text.string.trimmingCharacters(in:.whitespacesAndNewlines).isEmpty
    if ready(nonempty,text.hasMarkedText(),now()-lastEdit,elapsed) {
        waiting=false
        let board=NSPasteboard.general
        guard safeToWrite(before,board.changeCount) else {info?.stringValue="剪贴板已变化，未覆盖。可按 ⌘A、⌘C 复制，Esc 关闭";log.info("剪贴板已变更，保留听写框");return}
        let value=text.string
        board.clearContents()
        if board.setString(value,forType:.string) {lastStatus="访达转写已复制";clearPanel(restore:true)}
        else {info?.stringValue="自动复制失败，可按 ⌘A、⌘C 复制，Esc 关闭"}
        return
    }
    if elapsed>8 {
        waiting=false
        if nonempty || text.hasMarkedText(){info?.stringValue="未确认转写结束，请手动复制，Esc 关闭"}
        else {lastStatus="访达未收到文字，剪贴板未改动";clearPanel(restore:true)};return
    }
    DispatchQueue.main.asyncAfter(deadline:.now()+0.1){settle(token,released)}
}
func waitPanelFocus(_ token:Int,_ deadline:Double){
    guard token==generation,owner != nil,capture != nil else{return}
    if capture?.isKeyWindow == true && capture?.firstResponder === editor {beginKey(token);return}
    if now()<deadline {
        capture?.makeKeyAndOrderFront(nil)
        if let text=editor {capture?.makeFirstResponder(text)}
        DispatchQueue.main.asyncAfter(deadline:.now()+0.04){waitPanelFocus(token,deadline)}
        return
    }
    log.info("访达听写框未获得焦点，沿用原快捷键")
    clearPanel(restore:false);beginKey(token)
}
func beginKey(_ token:Int){
    guard token==generation,owner != nil,!active else{return}
    if !testing && busy(){clearPanel();return}
    active=sendVoiceKey(true)
    if !testing {delegate.refreshIcon()}
    if active {startProtect()}
    if active && !testing {lastStatus=capture == nil ? "语音快捷键已按下" : "访达听写框已启动"}
    if !active {lastStatus="未发键：检查权限、按键占用或安全输入";clearPanel()}
}
func start(_ token:Int) {
    guard token==generation,owner != nil,!active,!dragCancelled,!busy(),voiceSettings?.trying != true,voiceSettings?.recording != true else{return}
    guard near(downPoint,pointer()) else {dragCancelled=true;cancelClicks();return}
    cancelClicks()
    nextVoiceKey=selectedVoiceKey()
    guard nextVoiceKey != nil else {lastStatus="当前输入源未设置，请打开语音设置";return}
    if !testing {
        before=NSPasteboard.general.changeCount
        if finderEnabled && isFinderArea(){
            showPanel()
            let deadline=now()+0.40
            DispatchQueue.main.asyncAfter(deadline:.now()+0.04){waitPanelFocus(token,deadline)}
            return
        }
    }
    beginKey(token)
}
func stop(_ reason:String) {
    if !reason.isEmpty {cancelClicks()}
    guard owner != nil else {return}
    if active && !sendVoiceKey(false) {return}
    let usedKey=nextVoiceKey?.label ?? "语音键";nextVoiceKey=nil
    owner=nil; generation += 1
    guard active else {clearPanel();return}
    active=false
    if !testing {delegate.refreshIcon()}
    endProtect(reason.isEmpty)
    if capture != nil {
        if reason.isEmpty {waiting=true;info?.stringValue="等待输入法提交文字…    Esc 取消";settle(generation,now())} else {clearPanel()};return
    }
    if !testing {
        lastStatus=String(format:"已释放%@ · %.1f 秒",usedKey,now()-began)
        if protect && trigger==3 && gate.sawMiddle {lastStatus="已隔离长按中键点击"}
    }
}
func input(_ device:UInt32,_ usage:UInt32,_ down:Bool) {
    guard running,!paused,usage==trigger else {return}
    if !down {
        if owner==device {
            let moved = dragCancelled || !near(downPoint,pointer())
            let short = !active && !moved && capture==nil && now()-began<threshold
            stop("")
            dragCancelled=false
            if moved && !testing {gate.clearPendingIfIdle()}
            if short {clickUp()} else {cancelClicks()}
        };return
    }
    guard owner==nil,voiceSettings?.recording != true,voiceSettings?.trying != true else {return}
    guard capture==nil,!busy() else {cancelClicks();return}
    generation += 1;owner=device;began=now();downPoint=pointer();dragCancelled=false
    if !testing {gate.clearTail()}
    let token=generation
    if !testing {DispatchQueue.main.asyncAfter(deadline:.now()+threshold){start(token)}}
    clickDown(device)
}
func removed(_ device:UInt32){if first?.device==device {first=nil};if owner==device {stop("鼠标已断开")}}
if testing {
    #if VECTOR_TESTS
    try runVectors()
    exit(0)
    #else
    AccessState.check()
    checkVoiceKeys()
    var testGate=MiddleGate()
    func g(_ kind:CGEventType,_ when:Double,_ voice:Bool=false,_ enable:Bool=true,_ pt:CGPoint?=nil)->MiddleGate.Result {testGate.take(kind,when,enable,voice,0.18,pt)}
    precondition(g(.otherMouseDown,1) == .block && g(.otherMouseUp,1.06) == .replay)
    precondition(g(.otherMouseDown,1.15) == .block && g(.otherMouseUp,1.21) == .replay)
    precondition(g(.otherMouseDown,2,false,true,CGPoint(x:100,y:100)) == .block && g(.otherMouseDragged,2.1,false,true,CGPoint(x:104,y:102)) == .block && g(.otherMouseDragged,2.5,true,true,CGPoint(x:220,y:200)) == .block && g(.otherMouseUp,8,true,true,CGPoint(x:220,y:200)) == .block)
    precondition(g(.otherMouseDown,8.5,false,true,CGPoint(x:100,y:100)) == .block && g(.otherMouseDragged,8.53,false,true,CGPoint(x:120,y:100)) == .passthrough && g(.otherMouseDragged,8.75,false,true,CGPoint(x:200,y:150)) == .pass && g(.otherMouseUp,8.9,false,true,CGPoint(x:200,y:150)) == .pass)
    precondition(g(.otherMouseDown,9) == .block && g(.otherMouseUp,100) == .block)
    precondition(g(.otherMouseDown,101,true) == .block && g(.otherMouseUp,101.01) == .block)
    precondition(g(.otherMouseDown,102,false,false) == .pass && g(.otherMouseUp,103,false,false) == .pass)
    precondition(g(.otherMouseUp,104,true) == .block && g(.otherMouseUp,105) == .pass)
    let baseline=Position(offset:42,length:0,count:78,time:12)
    func repair(_ offset:Int,_ count:Int=78,_ length:Int=0,_ time:Double=12.08,_ action:Bool=false)->Int? {baseline.correction(Position(offset:offset,length:length,count:count,time:time),action)}
    precondition(repair(3)==42 && repair(3,79)==nil && repair(3,77)==nil && repair(46)==nil && repair(2,78,5)==nil && repair(3,78,0,13)==nil && repair(3,78,0,12.1,true)==nil)
    precondition(gestureAppName("cn.better365.BetterAndBetter","BetterAndBetter") == "BetterAndBetter")
    precondition(gestureAppName("com.better365.BetterAndBetterHelper","BetterAndBetterHelper") == nil)
    precondition(gestureAppName("com.hegenberg.BetterTouchTool","BetterTouchTool") == "BetterTouchTool")
    precondition(gestureAppName("com.apple.Safari","Safari") == nil)
    print("PASS: short click replay, voice release/drag, delayed driver event, bypass, caret mid-text, typing/selection/timeout guards")
    precondition(safeToWrite(15,15) && !safeToWrite(15,16))
    precondition(shouldCapture("com.apple.finder","AXList") && shouldCapture("com.apple.finder","AXCollection"))
    for role in ["AXTextField","AXTextArea","AXComboBox","AXSearchField"] {precondition(!shouldCapture("com.apple.finder",role))}
    precondition(!shouldCapture("com.apple.Safari","AXList"))
    precondition(!ready(false,false,1,1) && !ready(true,true,2,2) && !ready(true,false,0.1,1) && ready(true,false,1,1))
    print("PASS: Finder routing, editing exclusions, empty/marked/settled text")
    input(1,1,true);input(1,1,false);precondition(owner==nil)
    input(1,3,true);let stale=generation;clock=0.07;input(1,3,false)
    input(1,3,true);start(stale);precondition(testEvents.isEmpty)
    clock+=threshold;start(generation);input(1,3,true);removed(2);input(2,3,false)
    for t in [31.0,181.0,3600.0] {clock=t;precondition(active && testEvents==[true])}
    input(1,3,false);input(1,3,false);precondition(!active && testEvents==[true,false])
    input(1,3,true);start(generation);removed(1);precondition(!active && owner==nil)
    input(1,3,true);start(generation);stop("休眠");precondition(testEvents==[true,false,true,false,true,false])

    func tap(_ device:UInt32=1){input(device,3,true);clock+=0.065;input(device,3,false);clock+=0.055}
    func resetCase(){clock+=1;cancelClicks();simFocus=1;simEditable=true;simBusy=false;simSelection=0;simMarked=0;simPoint = .zero;returns=[]}
    precondition(permits("AXTextArea","",true,true) && permits("AXTextField","",true,true))
    precondition(!permits("AXTextField","AXSecureTextField",true,true) && !permits("AXButton","",true,true))
    precondition(!permits("AXTextArea","",true,false) && !permits("AXTextArea","",false,true))
    precondition(permitsReturn(0,0) && permitsReturn(nil,nil) && !permitsReturn(3,0) && !permitsReturn(0,2) && !permitsReturn(1,1))
    for id in ["com.apple.Terminal","com.github.wez.wezterm","com.1password.1password","com.microsoft.rdc.macos"] {precondition(isExcludedBundle(id))}
    precondition(!isExcludedBundle("com.apple.TextEdit"))
    resetCase();tap();precondition(returns.isEmpty);tap();precondition(returns==[36,-36]);tap();tap();precondition(returns==[36,-36])
    resetCase();simSelection=4;tap();tap();precondition(returns.isEmpty)
    resetCase();simMarked=2;tap();tap();precondition(returns.isEmpty)
    resetCase();tap();clock+=0.55;tap();precondition(returns.isEmpty)
    resetCase();tap();simFocus=2;tap();precondition(returns.isEmpty)
    resetCase();tap();input(1,3,true);simFocus=2;clock+=0.06;input(1,3,false);precondition(returns.isEmpty)
    resetCase();simEditable=false;tap();tap();precondition(returns.isEmpty)
    resetCase();simFocus=0;tap();tap();precondition(returns.isEmpty)
    resetCase();tap();simBusy=true;tap();precondition(returns.isEmpty)
    resetCase();tap();simPoint.x=33;tap();precondition(returns.isEmpty)
    resetCase();tap();tap(2);precondition(returns.isEmpty)
    resetCase();tap();input(1,3,true);clock+=threshold;start(generation);clock+=10;input(1,3,false);precondition(returns.isEmpty && !active && testEvents.suffix(2)==[true,false]);clock+=0.1;tap();precondition(returns.isEmpty)
    resetCase();let evCount=testEvents.count;input(1,3,true);simPoint.x=30;clock+=threshold;start(generation);precondition(!active && testEvents.count==evCount);input(1,3,false);precondition(returns.isEmpty && owner==nil)
    resetCase();tap();removed(1);tap();precondition(returns.isEmpty)
    resetCase();let tmpFocus=currentFocus()!;emitReturn(tmpFocus,generation-1,now());precondition(returns.isEmpty)
    print("PASS: single, double (one Return down/up), triple, slow pair, focus, secure, disabled, readonly, modifiers, movement, disconnect, tap + hold, stale request")

    resetCase();doubleEnabled=false;tap();tap();precondition(returns.isEmpty);doubleEnabled=true
    resetCase();trigger=4;tap();tap();precondition(returns.isEmpty);input(1,4,true);start(generation);precondition(active);resetInput("暂停");precondition(!active && owner==nil);trigger=3
    resetCase();paused=true;tap();tap();precondition(returns.isEmpty && owner==nil);paused=false
    print("PASS: disabled Return, alternate mouse button, pause while holding, paused input")
    resetCase();routing.mode = .fixed;routing.fixed="Other";input(1,3,true);start(generation);precondition(!active && lease.held==nil);input(1,3,false)
    routing.assign(Shortcut([62,49])!,"");input(1,3,true);start(generation);precondition(active && lease.held?.keys==[62,49]);routing.mode = .direct;input(1,3,false);precondition(!active && lease.held==nil)
    print("PASS: unmapped profile blocked, in-flight mapping change released original key pair")
    print("PASS: tap, stale timer, simulated 31/181/3600s, duplicate, unrelated device, release, disconnect, sleep");exit(0)
    #endif
}

// MARK: - Menu bar app lifecycle
let app=NSApplication.shared
app.setActivationPolicy(.accessory)
let manager=IOHIDManagerCreate(kCFAllocatorDefault,0)
IOHIDManagerSetDeviceMatching(manager,["DeviceUsagePage":1,"DeviceUsage":2] as CFDictionary)
func updateHIDMatching(){IOHIDManagerSetInputValueMatching(manager,["ElementUsagePage":9,"ElementUsage":Int(trigger)] as CFDictionary)}
updateHIDMatching()
IOHIDManagerRegisterInputValueCallback(manager,{_,status,_,value in
    guard status==0 else {return}
    let element=IOHIDValueGetElement(value)
    guard IOHIDElementGetUsagePage(element)==9,IOHIDElementGetUsage(element)==trigger else {return}
    let device=IOHIDElementGetDevice(element)
    input(IOHIDDeviceGetService(device),trigger,IOHIDValueGetIntegerValue(value) != 0)
},nil)
IOHIDManagerRegisterDeviceRemovalCallback(manager,{_,_,_,device in removed(IOHIDDeviceGetService(device))},nil)
let lockPath=FileManager.default.temporaryDirectory.appendingPathComponent("VoiceButton-Continuous.lock").path
let lockFD=Darwin.open(lockPath,O_CREAT|O_RDWR|O_NOFOLLOW,0o600)
var locked=false, scheduled=false, state="正在初始化"
func disconnect(){
    resetInput("停止监听")
    running=false;gate.syncConfig();removeGate()
    if scheduled {IOHIDManagerUnscheduleFromRunLoop(manager,CFRunLoopGetMain(),CFRunLoopMode.defaultMode.rawValue);IOHIDManagerClose(manager,0);scheduled=false}
}
func reconnect(_ access:AccessState = .read()){
    if !locked {locked=lockFD>=0 && flock(lockFD,LOCK_EX|LOCK_NB)==0}
    guard locked else {state="请退出其他 VoiceButton 实例，再点重新检测";return}
    guard access.ready else {
        if running {disconnect()}
        state = access.count==2 ? "按键模拟尚未生效，请退出并重新打开应用" : access.title;return
    }
    if !running {
        updateHIDMatching()
        IOHIDManagerScheduleWithRunLoop(manager,CFRunLoopGetMain(),CFRunLoopMode.defaultMode.rawValue);scheduled=true
        guard IOHIDManagerOpen(manager,0)==kIOReturnSuccess else {disconnect();state="鼠标监听失败，请退出重开";return}
        running=true
    }
    gate.syncConfig()
    if paused || !protect || trigger != 3 || conflictingGestureApp() != nil {removeGate()} else {installGate()}
    state=paused ? "已暂停" : "已启用"
}
final class MenuController:NSObject,NSApplicationDelegate,NSMenuDelegate {
    var status:NSStatusItem!
    private lazy var accessPanel=AccessPanel()
    let menu=NSMenu()
    private var pulse:Timer?
    private var frame=0
    private let still=IconArt.status(-1),stopped=IconArt.status(-2),alertIcon=IconArt.status(-3)
    private let wave=IconArt.frames.indices.map{IconArt.status($0)}
    var observers=[NSObjectProtocol]()
    var distObservers=[NSObjectProtocol]()
    func applicationDidFinishLaunching(_ notification:Notification){
        if !locked {locked=lockFD>=0 && flock(lockFD,LOCK_EX|LOCK_NB)==0}
        if !locked,let bundleId=Bundle.main.bundleIdentifier,
           let existing=NSRunningApplication.runningApplications(withBundleIdentifier:bundleId).first(where:{$0.processIdentifier != getpid()}){
            existing.activate(options:[.activateIgnoringOtherApps])
            let targetURL=existing.bundleURL ?? Bundle.main.bundleURL
            NSWorkspace.shared.openApplication(at:targetURL,configuration:.init()){_,_ in DispatchQueue.main.async{exit(0)}}
            DispatchQueue.main.asyncAfter(deadline:.now()+1.0){exit(0)}
            return
        }
        status=NSStatusBar.system.statusItem(withLength:NSStatusItem.variableLength)
        menu.autoenablesItems=false;menu.delegate=self;status.menu=menu
        for name in [NSWorkspace.willSleepNotification,NSWorkspace.sessionDidResignActiveNotification,NSWorkspace.screensDidSleepNotification] {
            observers.append(NSWorkspace.shared.notificationCenter.addObserver(forName:name,object:nil,queue:.main){_ in resetInput("休眠或锁屏")})
        }
        for name in [NSWorkspace.didLaunchApplicationNotification,NSWorkspace.didTerminateApplicationNotification] {
            observers.append(NSWorkspace.shared.notificationCenter.addObserver(forName:name,object:nil,queue:.main){note in
                guard running,let other=note.userInfo?[NSWorkspace.applicationUserInfoKey] as? NSRunningApplication,
                      gestureAppName(other.bundleIdentifier,other.localizedName) != nil else {return}
                reconnect()
            })
        }
        distObservers.append(DistributedNotificationCenter.default().addObserver(forName:Notification.Name(kTISNotifySelectedKeyboardInputSourceChanged as String),object:nil,queue:.main){[weak self] _ in self?.refreshIcon()})
        reconnect();refreshIcon()
        if !running {showAccess()} else if !prefs.bool(forKey:"DidShowVoiceSettingsV2") {
            prefs.set(true,forKey:"DidShowVoiceSettingsV2");DispatchQueue.main.async { [weak self] in if !active && owner==nil {self?.setupVoice()} }
        }
    }
    func applicationShouldHandleReopen(_ sender:NSApplication,hasVisibleWindows flag:Bool)->Bool {
        if !running {showAccess()} else if !active && capture==nil {setupVoice()};return true
    }
    func refreshIcon(){
        guard let button=status?.button else{return}
        pulse?.invalidate();pulse=nil;frame=0
        let speaking=(active || voiceSettings?.trying == true) && running && !paused
        let missing=running && !paused && selectedVoiceKey() == nil
        button.image = (!running || missing) ? alertIcon : (paused ? stopped : (speaking ? wave[0] : still))
        let statusText=speaking ? "语音快捷键已按下" : (missing ? "当前输入源未配置" : state)
        let description="VoiceButton · "+statusText
        button.toolTip=description;button.setAccessibilityLabel(description)
        guard speaking,!NSWorkspace.shared.accessibilityDisplayShouldReduceMotion else{return}
        let timer=Timer(timeInterval:0.095,repeats:true){[weak self] timer in
            guard let self=self,(active || voiceSettings?.trying == true),running,!paused else {timer.invalidate();return}
            self.frame=(self.frame+1)%self.wave.count
            self.status.button?.image=self.wave[self.frame]
        }
        timer.tolerance=0.015;pulse=timer;RunLoop.main.add(timer,forMode:.common)
    }
    func item(_ title:String,_ selector:Selector?=nil,_ parent:NSMenu?=nil,_ checked:Bool=false,_ tag:Int=0){
        let row=NSMenuItem(title:title,action:selector,keyEquivalent:"");row.target=self;row.isEnabled=selector != nil;row.state=checked ? .on : .off;row.tag=tag;(parent ?? menu).addItem(row)
    }
    func options(_ title:String,_ rows:[(String,Int)],_ selected:Int,_ selector:Selector){
        let row=NSMenuItem(title:title,action:nil,keyEquivalent:"");let sub=NSMenu(title:title);row.submenu=sub;menu.addItem(row)
        for (label,tag) in rows {item(label,selector,sub,selected==tag,tag)}
    }
    func menuNeedsUpdate(_ menu:NSMenu){
        let permissions=AccessState.read();reconnect(permissions);refreshIcon();menu.removeAllItems()
        let version = Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "开发版"
        item("VoiceButton  \(version)  ·  "+state);item(active ? "语音快捷键已按下" : lastStatus)
        let source=InputIdentity.current()
        let label=routing.mode == .direct ? "纯快捷键" : (routing.mode == .fixed ? routing.fixed : source.label)
        item(label+"   ·   "+(routing.key(source.id)?.label ?? "未设置"))
        item("语音工具与快捷键…",#selector(setupVoice))
        menu.addItem(.separator());item(paused ? "继续使用" : "暂停所有手势",#selector(togglePause))
        item("中键听写时防光标回跳",#selector(toggleProtection),nil,protect)
        if protect && trigger==3 && running && !paused && !gate.isInstalled {
            if let other=conflictingGestureApp() {item("检测到 \(other)，已自动改用纯光标纠偏以防手势冲突")}
            else {item("系统中键过滤不可用，仅尝试光标保护")}
        }
        item("双击发送 Enter",#selector(toggleDouble),nil,doubleEnabled)
        item("访达空白区域听写并复制",#selector(toggleFinder),nil,finderEnabled)
        options("触发键",[("滚轮中键",3),("侧键 4",4),("侧键 5",5)],Int(trigger),#selector(changeButton(_:)))
        options("长按等待时间",[("120 毫秒",120),("180 毫秒（默认）",180),("250 毫秒",250),("350 毫秒",350)],Int((threshold*1000).rounded()),#selector(changeHold(_:)))
        menu.addItem(.separator())
        let status=SMAppService.mainApp.status
        item(status == .requiresApproval ? "登录项待批准…" : "登录时启动",#selector(toggleLogin),nil,status == .enabled)
        item("权限检查（\(permissions.count)/2）…",#selector(showAccess))
        for (title,ok,action) in [("辅助功能",permissions.ax,#selector(axSettings)),("输入监控",permissions.hid,#selector(hidSettings))]{
            item(title+" · "+AccessState.label(ok)+"…",action)
            menu.items.last?.image=AccessState.menuIcon(ok)
        }
        item("重新检测权限与鼠标",#selector(retryConnect));item("使用说明…",#selector(showHelp))
        menu.addItem(.separator());item("退出 VoiceButton",#selector(quitApp))
    }
    @objc func setupVoice(){
        guard !active,owner==nil,capture==nil else{return}
        if voiceSettings == nil {voiceSettings=VoiceSettings()}
        voiceSettings?.open()
    }
    @objc func togglePause(){resetInput("暂停");paused.toggle();reconnect();refreshIcon()}
    @objc func toggleProtection(){resetInput("更改光标保护");protect.toggle();prefs.set(protect,forKey:"guardCaret");reconnect()}
    @objc func toggleDouble(){resetInput("更改设置");doubleEnabled.toggle();prefs.set(doubleEnabled,forKey:"double")}
    @objc func toggleFinder(){resetInput("更改设置");finderEnabled.toggle();prefs.set(finderEnabled,forKey:"finder")}
    @objc func changeButton(_ row:NSMenuItem){resetInput("切换按键");trigger=UInt32(row.tag);prefs.set(row.tag,forKey:"trigger");updateHIDMatching();reconnect()}
    @objc func changeHold(_ row:NSMenuItem){resetInput("切换时长");threshold=Double(row.tag)/1000;prefs.set(row.tag,forKey:"hold");gate.syncConfig()}
    @objc func toggleLogin(){
        let service=SMAppService.mainApp
        do {
            switch service.status {
            case .enabled:try service.unregister()
            case .requiresApproval:SMAppService.openSystemSettingsLoginItems()
            default:try service.register();if service.status == .requiresApproval {SMAppService.openSystemSettingsLoginItems()}
            }
        }catch {message("无法修改登录项","请确认应用已放入“应用程序”文件夹。\n"+error.localizedDescription)}
    }
    func settings(_ pane:String){if let url=URL(string:"x-apple.systempreferences:com.apple.preference.security?Privacy_"+pane){NSWorkspace.shared.open(url)}}
    @objc func axSettings(){settings("Accessibility")}
    @objc func hidSettings(){settings("ListenEvent")}
    @objc func showAccess(){accessPanel.show()}
    @objc func retryConnect(){if !active && owner==nil && capture==nil && voiceSettings?.trying != true {disconnect()};showAccess()}
    func message(_ title:String,_ body:String){let a=NSAlert();a.messageText=title;a.informativeText=body;a.addButton(withTitle:"知道了");app.activate(ignoringOtherApps:true);a.runModal()}
    @objc func showHelp(){
        let a=NSAlert();a.messageText="VoiceButton · "+state
        a.informativeText="在菜单栏的“语音工具与快捷键”中配置按住说话键，默认右 Option。长按中键说话，松开结束；文本框内双击发送普通 Enter，可能直接发送消息。\n\n点“权限检查”可分别查看辅助功能和输入监控是否已授权。"
        a.addButton(withTitle:"知道了");a.addButton(withTitle:"权限检查…");app.activate(ignoringOtherApps:true)
        if a.runModal() == .alertSecondButtonReturn {showAccess()}
    }
    @objc func quitApp(){app.terminate(nil)}
    func applicationWillTerminate(_ notification:Notification){
        pulse?.invalidate()
        for t in observers {NSWorkspace.shared.notificationCenter.removeObserver(t)}
        for t in distObservers {DistributedNotificationCenter.default().removeObserver(t)}
        observers.removeAll();distObservers.removeAll()
        disconnect()
    }
}
let delegate=MenuController();app.delegate=delegate
let signals=[SIGINT,SIGTERM,SIGHUP].map { n -> DispatchSourceSignal in
    signal(n,SIG_IGN);let s=DispatchSource.makeSignalSource(signal:n,queue:.main);s.setEventHandler{disconnect();exit(0)};s.resume();return s
}
withExtendedLifetime((signals,delegate)){app.run()}
