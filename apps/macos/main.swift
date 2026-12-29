import Cocoa
import IOKit.hid
import Darwin
import Carbon
import ServiceManagement
import OSLog

let log=Logger(subsystem:"local.voicebutton.mac",category:"app")

// IOHID drives speech independently of the optional Quartz gate.
let testing = CommandLine.arguments.contains("--check")
#if VECTOR_TESTS
// A test binary opened outside the harness must never enter the HID lifecycle.
if !testing {exit(2)}
#endif
let prefs=UserDefaults.standard
prefs.register(defaults:["hold":180,"trigger":3,"double":true,"finder":true,"guardCaret":true])
var threshold = testing ? 0.18 : Double(prefs.integer(forKey:"hold"))/1000
var trigger:UInt32 = testing ? 3 : UInt32(clamping:prefs.integer(forKey:"trigger"))
var doubleEnabled=testing || prefs.bool(forKey:"double")
var finderEnabled=testing || prefs.bool(forKey:"finder")
var paused=false, running=testing, lastStatus="等待操作"
func resetInput(_ reason:String){
    tapTiming=TapTiming()
    voiceSettings?.endTest();voiceSettings?.stopRecording();stop(reason);cancelClicks();clearPanel();forgetPosition();clearGate();generation += 1;blockedUntil=max(blockedUntil,now()+0.3)
}
var clock = 0.0
func now() -> Double { testing ? clock : ProcessInfo.processInfo.systemUptime }
// HID timestamps are mach_absolute_time ticks. Quartz timestamps are nanoseconds.
// Compare physical edges, not the delivery times of callbacks on the UI thread.
enum GestureTime {
    static let maxLag = 0.15
    private static let tickSeconds:Double = {
        var info=mach_timebase_info_data_t()
        guard mach_timebase_info(&info)==KERN_SUCCESS,info.denom != 0 else{return .nan}
        return Double(info.numer)/Double(info.denom)/1e9
    }()
    static func hid(_ ticks:UInt64)->Double? {
        ticks==0 ? nil : Double(ticks)*tickSeconds
    }
    static func elapsed(_ start:Double,_ end:Double)->Double {
        // Remove floating-point subtraction noise at inclusive/exclusive limits.
        ((end-start)*1e9).rounded()/1e9
    }
    static func fresh(_ stamp:Double?,at received:Double)->Double? {
        guard let stamp=stamp,stamp>=0,(0...maxLag).contains(elapsed(stamp,received)) else{return nil}
        return stamp
    }
}
// Menu feedback only. An editor can veto the first tap before the second
// arrives. Keep their physical interval independent of the send decision.
struct TapTiming {
    private var down:Double?
    private var previous:(device:UInt32,down:Double,up:Double)?
    private(set) var gap:Double?
    mutating func begin(_ time:Double?) {down=time;gap=nil}
    mutating func end(_ device:UInt32,_ time:Double?,_ limit:Double) {
        guard device != 0,let start=down,let end=time,end>=start,
              GestureTime.elapsed(start,end)<limit else{self=TapTiming();return}
        if let prev=previous,prev.device==device,start>=prev.up {
            let delta=GestureTime.elapsed(prev.down,start)
            if delta<=2 {gap=delta}
        }
        down=nil;previous=(device,start,end)
    }
    func describe(_ status:String,limit:Double)->String {
        guard let gap=gap else{return status}
        let ms=Int((gap*1000).rounded(gap>limit ? .up : .toNearestOrAwayFromZero))
        if gap>limit {return "短按间隔约 \(ms) ms，超过 \(Int((limit*1000).rounded())) ms 上限"}
        return "\(status) · 间隔 \(ms) ms"
    }
}
var tapTiming=TapTiming()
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
// Both taps and the final recheck share the original insertion point. Only
// returnQueue updates the pair. The main queue reads its final status on success.
final class ClickCaret {
    private var location:Int?
    private var missingComposition=false
    var sentStatus:String {missingComposition ? "已发送 Enter · 组字未知" : "已发送一次普通 Enter"}
    func accepts(_ offset:Int,composition:AXMetadata.Composition = .clear)->Bool {
        if composition == .unavailable {missingComposition=true}
        if let location=location {return location==offset}
        location=offset
        return true
    }
}
// Identity ties asynchronous checks to just this press, including after mouse-up.
final class Click {
    let focus:Focus,point:CGPoint,device:UInt32,time:Double
    let caret:ClickCaret
    var ended:Double?
    init(focus:Focus,point:CGPoint,device:UInt32,time:Double,caret:ClickCaret=ClickCaret()){
        self.focus=focus;self.point=point;self.device=device;self.time=time
        self.caret=caret
    }
}
struct PendingReturn {let first:Click;let click:Click;let token:Int;let released:Double}
var first:Click?,press:Click?,blockedUntil=0.0
var pendingReturn:PendingReturn?
let clickMonitor=ClickFocusMonitor()
var simFocus:pid_t=1,simPoint=CGPoint.zero,simEditable=true,simBusy=false,simSelection=0,returns:[Int64]=[]
var simComposition=AXMetadata.Composition.clear
var simOverEditor=true,simInterruptedAt = -Double.infinity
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
func permitsReturn(_ selectedLen:Int?,_ composition:AXMetadata.Composition)->Bool {
    selectedLen==0 && (composition == .clear || composition == .unavailable)
}
func frontPID()->pid_t? {
    guard capture==nil,!IsSecureEventInputEnabled(),let app=NSWorkspace.shared.frontmostApplication,
          app.processIdentifier != getpid(),let id=app.bundleIdentifier,
          !isExcludedBundle(id) else {return nil}
    return app.processIdentifier
}
func focusedElement(_ pid:pid_t)->Focus? {
    let ax=AXUIElementCreateApplication(pid)
    AXUIElementSetMessagingTimeout(ax,0.05)
    guard let target=asNode(attr(ax,"AXFocusedUIElement")) else {return nil}
    AXUIElementSetMessagingTimeout(target,0.05)
    return Focus(pid:pid,node:target)
}
func currentFocus()->Focus? {
    if testing {return simFocus>0 ? Focus(pid:simFocus,node:nil) : nil}
    return frontPID().flatMap(focusedElement)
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
func editable(_ el:AXUIElement)->Bool {
    let keys=["AXRole","AXSubrole","AXEnabled","AXReadOnly","AXEditable","AXEditableAncestor"]
    guard let values=AXMetadata.read(el,keys),let role=values["AXRole"] as? String else{return false}
    let sub=values["AXSubrole"] as? String ?? ""
    let enabled=(values["AXEnabled"] as? Bool) != false && (values["AXReadOnly"] as? Bool) != true
    guard permits(role,sub,enabled,true) else{return false}
    if let declared=values["AXEditable"] as? Bool {return declared}
    // Electron may name a read-only text field as its own editable ancestor.
    // A settable selection range only proves that the user can select text.
    if role=="AXWebArea" || role=="AXGroup" {
        guard let ancestor=asNode(values["AXEditableAncestor"]),CFEqual(ancestor,el) else{return false}
    }
    // Some read-only web fields expose a settable selection. Require explicit
    // write access before using that fallback. Never fetch either text value.
    return writable(el,"AXValue") || (values["AXReadOnly"] as? Bool == false && writable(el,"AXSelectedText"))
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
        let duration=GestureTime.elapsed(since,t)
        if type == .otherMouseDragged,!discard,!voice,duration<limit,let start=origin,let cur=point,!near(start,cur) {
            downAt=nil;origin=nil;discard=false;passed=true
            return .passthrough
        }
        discard=discard || voice || duration>=limit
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
    private var preferredLocation:CGEventTapLocation?
    private var pendingMouse:CGEvent?,gateState=MiddleGate()
    private var pressToken:Int?
    private var runningFlag=false,pausedFlag=false,protectFlag=false,triggerFlag:UInt32=3,thresholdVal=0.18
    private var heldVoice=false,tailUntil=0.0,sawMiddleFlag=false
    private func synced<T>(_ body:()->T)->T {os_unfair_lock_lock(&lock);defer{os_unfair_lock_unlock(&lock)};return body()}
    var isInstalled:Bool {synced{port != nil}}
    var sawMiddle:Bool {synced{sawMiddleFlag}}
    var handlingButton:Bool {synced{heldVoice || gateState.downAt != nil || gateState.passed}}
    var tailRemaining:Double {synced{tailUntil-ProcessInfo.processInfo.systemUptime}}
    func syncConfig(){
        let r=running,p=paused,g=protect,t=trigger,h=threshold
        synced{runningFlag=r;pausedFlag=p;protectFlag=g;triggerFlag=t;thresholdVal=h}
    }
    func clear(){synced{pendingMouse=nil;gateState=MiddleGate();pressToken=nil;heldVoice=false;tailUntil=0}}
    // Quartz and HID can arrive in either order. Bind a delayed cancellation
    // to the original HID press, even when the event has no timestamp.
    func beginPress(_ token:Int)->Bool {
        synced{pressToken=token;return gateState.passed || ProcessInfo.processInfo.systemUptime<tailUntil}
    }
    func endPress(){synced{pressToken=nil}}
    func clearPendingIfIdle(){
        synced{
            guard !heldVoice,!gateState.discard else{return}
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
    func install(_ location:CGEventTapLocation){
        syncConfig()
        if synced({thread != nil && preferredLocation != location}) {remove()}
        guard synced({thread==nil}),protect,trigger==3,running,!paused else{return}
        let ready=DispatchSemaphore(value:0)
        let worker=Thread{[weak self] in
            guard let self=self else{ready.signal();return}
            defer {
                self.synced{
                    guard self.thread === Thread.current else{return}
                    self.thread=nil;self.port=nil;self.source=nil;self.runLoop=nil
                    self.pendingMouse=nil;self.gateState=MiddleGate()
                }
            }
            let rl=CFRunLoopGetCurrent()!
            let mask=[CGEventType.otherMouseDown,.otherMouseDragged,.otherMouseUp].reduce(UInt64(0)){$0 | (1 << $1.rawValue)}
            let refcon=Unmanaged.passUnretained(self).toOpaque()
            let callback:CGEventTapCallBack={proxy,type,event,userInfo in
                guard let userInfo=userInfo else{return Unmanaged.passUnretained(event)}
                return Unmanaged<GateRunner>.fromOpaque(userInfo).takeUnretainedValue().handle(proxy:proxy,type:type,event:event)
            }
            func create(_ point:CGEventTapLocation)->CFMachPort? {
                CGEvent.tapCreate(tap:point,place:.tailAppendEventTap,options:.defaultTap,
                                  eventsOfInterest:mask,callback:callback,userInfo:refcon)
            }
            guard let tap=create(location) ?? (location == .cgAnnotatedSessionEventTap ? create(.cgSessionEventTap) : nil)
                else{ready.signal();return}
            let src=CFMachPortCreateRunLoopSource(kCFAllocatorDefault,tap,0)
            let attached=self.synced{()->Bool in
                guard self.thread === Thread.current,src != nil else{return false}
                self.runLoop=rl;self.port=tap;self.source=src;return true
            }
            guard attached else{CFMachPortInvalidate(tap);ready.signal();return}
            if let src=src {CFRunLoopAddSource(rl,src,.commonModes)}
            CGEvent.tapEnable(tap:tap,enable:true)
            ready.signal()
            CFRunLoopRun()
            CGEvent.tapEnable(tap:tap,enable:false);CFMachPortInvalidate(tap)
            if let src=src {CFRunLoopRemoveSource(rl,src,.commonModes)}
        }
        worker.name="VoiceButton.MiddleGate";worker.qualityOfService = .userInteractive
        synced{preferredLocation=location;thread=worker};worker.start()
        _ = ready.wait(timeout:.now()+1.0)
    }
    func remove(){
        let (tap,src,rl):(CFMachPort?,CFRunLoopSource?,CFRunLoop?)=synced{
            guard thread != nil else {return (nil,nil,nil)}
            heldVoice=false;tailUntil=0;pendingMouse=nil;gateState=MiddleGate()
            let out=(port,source,runLoop);port=nil;source=nil;runLoop=nil;thread=nil;return out
        }
        if let tap=tap {CGEvent.tapEnable(tap:tap,enable:false);CFMachPortInvalidate(tap)}
        if let rl=rl {if let src=src {CFRunLoopRemoveSource(rl,src,.commonModes)};CFRunLoopStop(rl)}
    }
    private func handle(proxy:CGEventTapProxy,type:CGEventType,event e:CGEvent)->Unmanaged<CGEvent>? {
        if type == .tapDisabledByTimeout || type == .tapDisabledByUserInput {
            let tap:CFMachPort?=synced{
                guard thread === Thread.current else{return nil}
                pendingMouse=nil;gateState=MiddleGate();return port
            }
            if let tap=tap {CGEvent.tapEnable(tap:tap,enable:true)}
            return Unmanaged.passUnretained(e)
        }
        guard e.getIntegerValueField(.mouseEventButtonNumber)==2,e.getIntegerValueField(.eventSourceUserData) != replayTag else{return Unmanaged.passUnretained(e)}
        let pressed=type == .otherMouseDown
        let uptime=ProcessInfo.processInfo.systemUptime
        let modified=pressed && !e.flags.intersection([.maskShift,.maskControl,.maskCommand,.maskAlternate]).isEmpty
        let eventTime=e.timestamp==0 ? uptime : Double(e.timestamp)/1e9,loc=e.location
        enum Decision {case pass,block,replay(CGEvent),passthrough(CGEvent?,Int?)}
        let decision:Decision=synced{
            guard thread === Thread.current else{return .pass}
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
            case .passthrough:let d=pendingMouse;pendingMouse=nil;return .passthrough(d,pressToken)
            }
        }
        if type == .otherMouseUp {DispatchQueue.main.async{applyDeferredGate()}}
        switch decision {
        case .pass:return Unmanaged.passUnretained(e)
        case .block:return nil
        case .replay(let d):
            if let u=e.copy(){
                d.setIntegerValueField(.eventSourceUserData,value:replayTag);u.setIntegerValueField(.eventSourceUserData,value:replayTag)
                d.tapPostEvent(proxy);u.tapPostEvent(proxy)
            }
            return nil
        case .passthrough(let d,let token):
            if let d=d {d.setIntegerValueField(.eventSourceUserData,value:replayTag);d.tapPostEvent(proxy)}
            if let token=token {DispatchQueue.main.async{cancelDraggedPress(token)}}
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
// Workspace launch/termination notifications omit background accessory apps.
// Only reconcile a changed set, except when the menu explicitly rechecks it.
struct GestureTools {
    private(set) var names=Set<String>()
    private(set) var deferred=false
    // Let gesture utilities see the original stream first, then suppress
    // long presses and any middle clicks they replay to the target app.
    func filterLocation(protect:Bool,trigger:UInt32,paused:Bool)->CGEventTapLocation? {
        guard protect,trigger==3,!paused else{return nil}
        return names.isEmpty ? .cgSessionEventTap : .cgAnnotatedSessionEventTap
    }
    mutating func update(_ found:Set<String>,force:Bool=false){
        if force || names != found {names=found;deferred=true}
    }
    mutating func takeChange(busy:Bool)->Bool {
        guard deferred,!busy else{return false}
        deferred=false;return true
    }
}
var gestureTools=GestureTools()
func observeRunningApps(_ changed:@escaping ()->Void)->NSKeyValueObservation {
    NSWorkspace.shared.observe(\.runningApplications,options:[]){_,_ in
        DispatchQueue.main.async{changed()}
    }
}
func refreshGestureTools(force:Bool=false){
    guard !testing,running else{return}
    let found=NSWorkspace.shared.runningApplications.compactMap { app -> String? in
        guard !app.isTerminated,app.processIdentifier != getpid() else{return nil}
        return gestureAppName(app.bundleIdentifier,app.localizedName)
    }
    gestureTools.update(Set(found),force:force)
    applyDeferredGate()
}
func applyDeferredGate(){
    guard !testing,running,gestureTools.deferred else{return}
    let tail=gate.tailRemaining
    if tail>0 {
        DispatchQueue.main.asyncAfter(deadline:.now()+tail){applyDeferredGate()}
        return
    }
    guard gestureTools.takeChange(busy:owner != nil || active || gate.handlingButton) else{return}
    guard let location=gestureTools.filterLocation(protect:protect,trigger:trigger,paused:paused) else{removeGate();return}
    gate.install(location)
}
func removeGate(){gate.remove();mg=MiddleGate()}
func cancelDraggedPress(_ token:Int){
    guard token==generation,!active,owner != nil else{return}
    dragCancelled=true;stopMotionWatch();cancelClicks("未发送：鼠标已移出范围")
}
// A gesture utility can own the middle button. Observe its motion only for
// the duration of a press, an unexpired first tap or the delayed recheck.
var globalMotion:Any?,localMotion:Any?,motionWatchID=0
func stopMotionWatch(){
    motionWatchID += 1
    if let monitor=globalMotion {NSEvent.removeMonitor(monitor);globalMotion=nil}
    if let monitor=localMotion {NSEvent.removeMonitor(monitor);localMotion=nil}
}
func observeMotion(_ point:CGPoint){
    if owner != nil && !active && !near(downPoint,point) {cancelDraggedPress(generation)}
    if let first=first,!near(first.point,point) {cancelClicks("未发送：鼠标已移出范围")}
    if let request=pendingReturn,!near(request.first.point,point) || !near(request.click.point,point) {cancelClicks("未发送：鼠标已移出范围")}
}
func watchMotion(){
    // Keep the same monitors while a short press becomes a first tap or a
    // pending Return. Reinstalling at each edge loses motion during AX queries.
    guard !testing,globalMotion==nil,localMotion==nil else{return}
    let token=motionWatchID
    let mask:NSEvent.EventTypeMask=[.otherMouseDown,.otherMouseDragged,.mouseMoved]
    func observe(_ event:NSEvent){
        guard token==motionWatchID else{return}
        if event.type == .otherMouseDown {
            if event.buttonNumber != Int(trigger)-1 {cancelClicks("未发送：有其他鼠标输入")}
            return
        }
        guard event.type == .mouseMoved || event.buttonNumber==Int(trigger)-1 else{return}
        observeMotion(event.cgEvent?.unflippedLocation ?? pointer())
    }
    globalMotion=NSEvent.addGlobalMonitorForEvents(matching:mask,handler:observe)
    localMotion=NSEvent.addLocalMonitorForEvents(matching:mask){event in observe(event);return event}
}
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
let positionQueue=DispatchQueue(label:"VoiceButton.Caret",qos:.userInitiated)
var readingPosition=false
func forgetPosition(){sampler?.invalidate();sampler=nil;lastPos=nil;watched=nil}
func readPosition(_ el:AXUIElement)->Position? {
    let started=now()
    guard let values=AXMetadata.read(el,["AXNumberOfCharacters",AXMetadata.selectionKey]),
          let n=values["AXNumberOfCharacters"] as? NSNumber,
          let r=AXMetadata.range(values[AXMetadata.selectionKey]),
          r.location<=n.intValue,r.length<=n.intValue-r.location else{return nil}
    return Position(offset:r.location,length:r.length,count:n.intValue,time:started)
}
// A slow AX provider must not hold up mouse-up. Never queue a backlog or
// accept a result from the previous press, target, or application.
func samplePosition(_ id:Int,_ pid:pid_t){
    guard id==generation,active,sampler != nil else{return}
    guard frontPID()==pid else {forgetPosition();return}
    guard !readingPosition else{return}
    readingPosition=true
    let previous=watched
    positionQueue.async {
        let focus=focusedElement(pid)
        let element=focus?.node.flatMap { node -> AXUIElement? in
            if let prior=previous {return prior.same(focus) ? node : nil}
            return editable(node) && writable(node,AXMetadata.selectionKey) ? node : nil
        }
        let position=element.flatMap(readPosition)
        DispatchQueue.main.async {
            readingPosition=false
            guard id==generation,active,sampler != nil else{return}
            guard let focus=focus,element != nil,frontPID()==pid else {forgetPosition();return}
            watched=focus;lastPos=position
        }
    }
}
func startProtect(){
    guard !testing,protect,trigger==3 else{return}
    gate.beginVoice()
    forgetPosition()
    guard let pid=frontPID() else{return}
    let id=generation
    let timer=Timer(timeInterval:0.105,repeats:true){ _ in samplePosition(id,pid) }
    sampler=timer;RunLoop.main.add(timer,forMode:.common)
    samplePosition(id,pid)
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
func cancelClicks(_ reason:String?=nil){
    if let reason=reason,press != nil || first != nil || pendingReturn != nil {lastStatus=reason}
    press=nil;first=nil;pendingReturn=nil;clickMonitor.stop()
    if owner==nil {stopMotionWatch()}
}
var doubleInterval:Double {testing ? 0.4 : min(0.5,max(0.25,NSEvent.doubleClickInterval))}
// Query only elapsed times. No key codes, characters or clipboard contents.
// The middle-button replay is intentionally absent from this list.
func interveningInput(since time:Double)->Bool {
    if testing {return simInterruptedAt>=time}
    let elapsed=now()-time
    let events:[CGEventType]=[.keyDown,.flagsChanged,.leftMouseDown,.leftMouseUp,.rightMouseDown,
                              .rightMouseUp,.leftMouseDragged,.rightMouseDragged,.scrollWheel]
    return events.contains { CGEventSource.secondsSinceLastEventType(.combinedSessionState,eventType:$0)<=elapsed }
}
func clickDown(_ device:UInt32,_ time:Double?){
    if pendingReturn != nil {cancelClicks()}
    press=nil
    guard doubleEnabled else {cancelClicks();return}
    guard let time=time else {lastStatus="未发送：无法确认按下时间";cancelClicks();return}
    guard GestureTime.elapsed(blockedUntil,time)>=0 else {lastStatus="未发送：双击冷却中";cancelClicks();return}
    guard !interveningInput(since:time) else {lastStatus="未发送：有其他输入";cancelClicks();return}
    guard device != 0 else {lastStatus="双击不可用：无法确认鼠标";cancelClicks();return}
    guard testing || (globalMotion != nil && localMotion != nil) else {
        lastStatus="双击不可用：无法监听鼠标移动";cancelClicks();return
    }
    guard let focus=currentFocus() else {lastStatus="双击不可用：无法确认输入焦点";cancelClicks();return}
    if let previous=first {
        guard let end=previous.ended,time>=end else {cancelClicks("未发送：按松顺序异常");return}
        if previous.device != device || !previous.focus.same(focus) || !near(previous.point,downPoint) ||
            GestureTime.elapsed(previous.time,time)>doubleInterval || interveningInput(since:previous.time) {
            cancelClicks("未发送：两次短按的时间、位置或输入状态不符")
        }
    }
    guard first != nil || testing || clickMonitor.start(focus) else {
        lastStatus="双击不可用：无法监听输入框变化";cancelClicks();return
    }
    let click=Click(focus:focus,point:downPoint,device:device,time:time,caret:first?.caret ?? ClickCaret())
    press=click
    checkEdge(click,at:downPoint,time:time)
}
func editorUnavailable(_ el:AXUIElement,_ fallback:String)->String {
    attr(el,"AXRole") as? String == "AXWindow" ? "未发送：应用只提供了窗口焦点" : fallback
}
func editorBlockReason(_ el:AXUIElement,caret:ClickCaret)->String? {
    guard editable(el) else{return editorUnavailable(el,"未发送：无法确认可编辑文本框")}
    guard let values=AXMetadata.inputRanges(el) else{return "未发送：无法读取选区或组字状态"}
    let selected=AXMetadata.selection(values)
    let composition=AXMetadata.composition(values)
    if composition == .active {return "未发送：输入法组字中"}
    if let s=selected,s.length>0 {return "未发送：存在选中文字"}
    guard let selection=selected else{return "未发送：无法确认单一插入点"}
    guard permitsReturn(selection.length,composition) else{return "未发送：输入法组字范围无效"}
    guard caret.accepts(selection.location,composition:composition) else{return "未发送：光标位置已变化"}
    return nil
}
func returnBlockReason(_ click:Click,at point:CGPoint)->String? {
    if testing {
        guard simOverEditor,simEditable,permitsReturn(simSelection,simComposition) else{return "未发送"}
        #if VECTOR_TESTS
        if let editor=offlineEditor {return editorBlockReason(editor,caret:click.caret)}
        #endif
        return click.caret.accepts(0,composition:simComposition) ? nil : "未发送"
    }
    let target=click.focus
    guard let el=target.node,target.same(focusedElement(target.pid)) else{return "未发送：输入焦点已变化"}
    guard AXMetadata.hitsEditor(el,at:point) else{return editorUnavailable(el,"未发送：鼠标不在当前输入框内")}
    return editorBlockReason(el,caret:click.caret)
}
func rejectEdge(_ click:Click,_ reason:String){
    guard press === click || first === click || pendingReturn?.first === click || pendingReturn?.click === click else{return}
    lastStatus=reason
    cancelClicks()
}
func checkedEditor(_ click:Click,at point:CGPoint,since time:Double)->String? {
    let expired="未发送：输入状态已过期"
    guard GestureTime.fresh(time,at:now()) != nil else{return expired}
    if let reason=returnBlockReason(click,at:point) {return reason}
    return GestureTime.fresh(time,at:now()) == nil ? expired : nil
}
// Resolve every edge and the final check on one serial queue. A failed edge
// reaches the main queue before completion, even if mouse-up has already run.
func checkEdge(_ click:Click,at point:CGPoint,time:Double){
    if testing {if let reason=checkedEditor(click,at:point,since:time) {rejectEdge(click,reason)};return}
    returnQueue.async {
        if let reason=checkedEditor(click,at:point,since:time) {
            DispatchQueue.main.async {rejectEdge(click,reason)}
        }
    }
}
func returnStillValid(_ request:PendingReturn)->Bool {
    let point=pointer()
    return running && !paused && doubleEnabled && generation==request.token && pendingReturn?.token==request.token &&
        owner==nil && !active && capture==nil && !busy() && request.click.device != 0 &&
        near(request.first.point,point) && near(request.click.point,point) && !interveningInput(since:request.first.time) &&
        now()>=request.released && now()-request.released<0.5
}
func completeReturn(_ request:PendingReturn,_ reason:String?,checkedAt:Double){
    guard pendingReturn?.token==request.token else{return}
    defer {cancelClicks()}
    guard returnStillValid(request) else{lastStatus="未发送：复核期间输入状态已变化";return}
    if let reason=reason {lastStatus=reason;return}
    let focus=request.click.focus
    if !testing {
        guard AccessState.read().ready,let devices=IOHIDManagerCopyDevices(manager) as? Set<IOHIDDevice>,
              devices.contains(where:{IOHIDDeviceGetService($0)==request.click.device}) else{
            lastStatus="未发送：请检查权限和鼠标连接";return
        }
    }
    guard let down=CGEvent(keyboardEventSource:nil,virtualKey:36,keyDown:true),let up=CGEvent(keyboardEventSource:nil,virtualKey:36,keyDown:false) else {lastStatus="未发送：无法创建回车事件";return}
    down.flags=[];up.flags=[]
    guard focus.same(currentFocus()),returnStillValid(request),GestureTime.fresh(checkedAt,at:now()) != nil else {lastStatus="未发送：输入焦点已变化或复核超时";return}
    if testing {
        for e in [down,up]{precondition(e.getIntegerValueField(.keyboardEventKeycode)==36 && e.flags.isEmpty);returns.append(e.type == .keyDown ? 36 : -36)}
    } else {down.postToPid(focus.pid);up.postToPid(focus.pid)}
    lastStatus=request.click.caret.sentStatus
}
let returnQueue=DispatchQueue(label:"VoiceButton.Return",qos:.userInitiated)
func emitReturn(_ token:Int){
    guard let request=pendingReturn,request.token==token else{return}
    guard returnStillValid(request) else {cancelClicks("未发送：复核期间输入状态已变化");return}
    let point=pointer(),at=now()
    if testing {completeReturn(request,checkedEditor(request.click,at:point,since:at),checkedAt:at);return}
    guard frontPID()==request.click.focus.pid else {cancelClicks("未发送：输入焦点已变化");return}
    returnQueue.async {
        let blocked=checkedEditor(request.click,at:point,since:at)
        DispatchQueue.main.async {completeReturn(request,blocked,checkedAt:at)}
    }
}
func clickUp(_ time:Double?){
    let point=pointer()
    guard let current=press,let released=time,released>=current.time,
          GestureTime.elapsed(current.time,released)<threshold,!busy(),near(current.point,point),
          !interveningInput(since:first?.time ?? current.time),current.focus.same(currentFocus()) else {cancelClicks("未发送：按键、位置或焦点已变化");return}
    checkEdge(current,at:point,time:released)
    guard press === current else{return}
    current.ended=released
    press=nil
    guard let previous=first else {
        first=current
        // A rejected first tap may already have a precise reason. Do not
        // replace it with a generic single-tap message on the second up.
        if (tapTiming.gap ?? .infinity)>doubleInterval || !(lastStatus.hasPrefix("未发送") || lastStatus.hasPrefix("双击不可用")) {
            lastStatus="已识别一次有效短按"
        }
        let token=generation
        if !testing {
            // A queued second down may have occurred on time. Its HID timestamp
            // still has to meet the original system interval in clickDown.
            DispatchQueue.main.asyncAfter(deadline:.now()+doubleInterval+GestureTime.maxLag){
                if token==generation && first != nil {cancelClicks()}
            }
        }
        return
    }
    guard near(previous.point,point) else{cancelClicks("未发送：鼠标已移出范围");return}
    first=nil;blockedUntil=released+0.45
    let ticket=generation
    pendingReturn=PendingReturn(first:previous,click:current,token:ticket,released:released)
    lastStatus="已识别双击，正在复核"
    if testing {
        #if !VECTOR_TESTS
        emitReturn(ticket)
        #endif
    } else {
        DispatchQueue.main.asyncAfter(deadline:.now()+0.045){emitReturn(ticket)}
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
struct CaptureWait {
    let token:Int,released:Double
    static let quiet=0.65,minAfterUp=0.85,timeout=8.0
    var deadline:Double {released+Self.timeout}
    func readyAt(_ edited:Double)->Double {max(released+Self.minAfterUp,edited+Self.quiet)}
    func nextCheck(_ edited:Double)->Double {min(deadline,readyAt(edited))}
    func canCopy(_ nonempty:Bool,_ marked:Bool,_ edited:Double,_ time:Double)->Bool {
        nonempty && !marked && readyAt(edited)<=deadline && time>=readyAt(edited)
    }
}
final class VoicePanel:NSPanel {override var canBecomeKey:Bool {true}}
final class VoiceText:NSTextView {
    override func cancelOperation(_ sender:Any?) {dismissCapture(restore:true)}
}
var capture:VoicePanel?, editor:VoiceText?, info:NSTextField?, captureOrigin:NSRunningApplication?, lastEdit=0.0
var waiting:CaptureWait?,settleTimer:Timer?
var noteToken:NSObjectProtocol?,resignToken:NSObjectProtocol?
func stopWaiting(){settleTimer?.invalidate();settleTimer=nil;waiting=nil}
func clearPanel(restore:Bool=false){
    if let t=noteToken {NotificationCenter.default.removeObserver(t)}
    if let t=resignToken {NotificationCenter.default.removeObserver(t)}
    noteToken=nil;resignToken=nil;stopWaiting()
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
    noteToken=NotificationCenter.default.addObserver(forName:NSText.didChangeNotification,object:text,queue:.main){_ in
        lastEdit=now()
        if let wait=waiting {scheduleSettle(wait,wait.nextCheck(lastEdit))}
    }
    panel.makeKeyAndOrderFront(nil);panel.makeFirstResponder(text)
    resignToken=NotificationCenter.default.addObserver(forName:NSWindow.didResignKeyNotification,object:panel,queue:.main){[weak panel] _ in
        DispatchQueue.main.async {if let p=panel,p===capture,!p.isKeyWindow {dismissCapture(restore:false)}}
    }
}
func scheduleSettle(_ wait:CaptureWait,_ at:Double){
    settleTimer?.invalidate()
    let timer=Timer(timeInterval:max(0.001,at-now()),repeats:false){ timer in
        guard timer===settleTimer else{return}
        settle(wait)
    }
    settleTimer=timer;RunLoop.main.add(timer,forMode:.common)
}
func settle(_ wait:CaptureWait){
    guard wait.token==generation,waiting?.token==wait.token,let text=editor,let panel=capture else{return}
    guard panel.isKeyWindow else {clearPanel();return}
    let time=now()
    if time<wait.nextCheck(lastEdit) {scheduleSettle(wait,wait.nextCheck(lastEdit));return}
    let marked=text.hasMarkedText()
    let nonempty = !text.string.trimmingCharacters(in:.whitespacesAndNewlines).isEmpty
    if wait.canCopy(nonempty,marked,lastEdit,time) {
        stopWaiting()
        let board=NSPasteboard.general
        guard safeToWrite(before,board.changeCount) else {info?.stringValue="剪贴板已变化，未覆盖。可按 ⌘A、⌘C 复制，Esc 关闭";log.info("剪贴板已变更，保留听写框");return}
        let value=text.string
        board.clearContents()
        if board.setString(value,forType:.string) {lastStatus="访达转写已复制";clearPanel(restore:true)}
        else {info?.stringValue="自动复制失败，可按 ⌘A、⌘C 复制，Esc 关闭"}
        return
    }
    if time>=wait.deadline {
        stopWaiting()
        if nonempty || marked {info?.stringValue="未确认转写结束，请手动复制，Esc 关闭"}
        else {lastStatus="访达未收到文字，剪贴板未改动";clearPanel(restore:true)};return
    }
    // Edits wake an empty panel. Some IMEs unmark without another text change.
    scheduleSettle(wait,marked ? min(wait.deadline,time+0.1) : wait.deadline)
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
    guard token==generation,owner != nil,!active else{return}
    stopMotionWatch()
    guard !dragCancelled,!busy(),voiceSettings?.trying != true,voiceSettings?.recording != true else{return}
    guard near(downPoint,pointer()) else {dragCancelled=true;cancelClicks();return}
    cancelClicks()
    nextVoiceKey=selectedVoiceKey()
    guard nextVoiceKey != nil else {lastStatus="当前输入源未设置，请打开语音设置";return}
    if !testing && finderEnabled && NSWorkspace.shared.frontmostApplication?.bundleIdentifier=="com.apple.finder" {
        before=NSPasteboard.general.changeCount
        if isFinderArea(){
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
    if !testing {gate.endPress()}
    if press==nil {stopMotionWatch()}
    let usedKey=nextVoiceKey?.label ?? "语音键";nextVoiceKey=nil
    owner=nil; generation += 1
    defer {
        if !testing && gestureTools.deferred {
            DispatchQueue.main.async{applyDeferredGate()}
        }
    }
    guard active else {clearPanel();return}
    active=false
    if !testing {delegate.refreshIcon()}
    endProtect(reason.isEmpty)
    if capture != nil {
        if reason.isEmpty {
            let wait=CaptureWait(token:generation,released:now())
            waiting=wait;info?.stringValue="等待输入法提交文字…    Esc 取消"
            scheduleSettle(wait,wait.nextCheck(lastEdit))
        } else {clearPanel()}
        return
    }
    if !testing {
        lastStatus=String(format:"已释放%@ · %.1f 秒",usedKey,now()-began)
        if protect && trigger==3 && gate.sawMiddle {lastStatus="已隔离长按中键点击"}
    }
}
func input(_ device:UInt32,_ usage:UInt32,_ down:Bool,at eventTime:Double?=nil) {
    guard running,!paused,usage==trigger else {return}
    let received=now()
    let edge=GestureTime.fresh(eventTime ?? (testing ? received : nil),at:received)
    if !down {
        if owner==device {
            let moved = dragCancelled || !near(downPoint,pointer())
            tapTiming.end(device,!active && !moved && capture==nil ? edge : nil,threshold)
            let candidate = !active && !moved && capture==nil && press != nil
            stop("")
            dragCancelled=false
            if moved && !testing {gate.clearPendingIfIdle()}
            if candidate {clickUp(edge)} else {cancelClicks(moved ? "未发送：鼠标已移出范围" : nil)}
        } else {tapTiming=TapTiming();cancelClicks("未发送：无法配对鼠标按松")}
        return
    }
    if owner != nil {tapTiming=TapTiming();cancelClicks("未发送：重复按下或鼠标已变化");return}
    guard voiceSettings?.recording != true,voiceSettings?.trying != true else {cancelClicks();return}
    guard capture==nil,!busy() else {
        if doubleEnabled && capture==nil {lastStatus="未发送：有其他输入"}
        tapTiming=TapTiming();cancelClicks();return
    }
    generation += 1;owner=device;began=now();downPoint=pointer();dragCancelled=false
    tapTiming.begin(doubleEnabled ? edge : nil)
    let token=generation
    if !testing && gate.beginPress(token) {cancelDraggedPress(token);return}
    watchMotion()
    if !testing {DispatchQueue.main.asyncAfter(deadline:.now()+threshold){start(token)}}
    clickDown(device,edge)
}
func removed(_ device:UInt32){
    if device==0 || first?.device==device || press?.device==device || pendingReturn?.click.device==device {tapTiming=TapTiming();cancelClicks("未发送：鼠标已断开")}
    if owner != nil && (device==0 || owner==device) {stop("鼠标已断开");clearGate()}
}
if testing {
    #if VECTOR_TESTS
    if CommandLine.arguments.contains("--fixture") {runFixture()}
    else if CommandLine.arguments.contains("--offline-lab") {try runOfflineLab()}
    else {try runVectors()}
    exit(0)
    #else
    AccessState.check()
    AXMetadata.check()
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
    var tools=GestureTools()
    tools.update([]);precondition(!tools.deferred)
    precondition(tools.filterLocation(protect:true,trigger:3,paused:false) == .cgSessionEventTap)
    tools.update(["BetterAndBetter"]);precondition(!tools.takeChange(busy:true))
    precondition(tools.filterLocation(protect:true,trigger:3,paused:false) == .cgAnnotatedSessionEventTap)
    precondition(tools.filterLocation(protect:false,trigger:3,paused:false) == nil)
    precondition(tools.filterLocation(protect:true,trigger:4,paused:false) == nil)
    precondition(tools.filterLocation(protect:true,trigger:3,paused:true) == nil)
    for name in ["BetterAndBetter","BetterTouchTool","Mac Mouse Fix"] {
        var utility=GestureTools()
        utility.update([name])
        let enabled=utility.filterLocation(protect:true,trigger:3,paused:false) != nil
        var middle=MiddleGate()
        func next(_ type:CGEventType,_ t:Double,_ live:Bool=false)->MiddleGate.Result {
            middle.take(type,t,enabled,live,0.18,.zero)
        }
        // The app must see neither the down nor the up, even if the third-party
        // utility replays a short click after the HID release.
        precondition(next(.otherMouseDown,1) == .block && next(.otherMouseUp,1.6,true) == .block)
        precondition(next(.otherMouseDown,1.66,true) == .block && next(.otherMouseUp,1.78) == .block)
        precondition(next(.otherMouseDown,2) == .block && next(.otherMouseUp,2.06) == .replay)
    }
    print("PASS: middle down/up and delayed replay blocked with gesture utilities, short click restored")
    tools.update(["BetterAndBetter","Mac Mouse Fix"]);tools.update(["Mac Mouse Fix"])
    precondition(tools.takeChange(busy:false) && tools.names==["Mac Mouse Fix"])
    tools.update(["Mac Mouse Fix"]);precondition(!tools.takeChange(busy:false))
    tools.update([]);precondition(tools.takeChange(busy:false) && tools.names.isEmpty)
    tools.update([],force:true);precondition(tools.takeChange(busy:false))
    print("PASS: accessory tool changes, no redundant switches, defer until release and menu recheck")
    print("PASS: short click replay, voice release/drag, delayed driver event, bypass, caret mid-text, typing/selection/timeout guards")
    precondition(safeToWrite(15,15) && !safeToWrite(15,16))
    precondition(shouldCapture("com.apple.finder","AXList") && shouldCapture("com.apple.finder","AXCollection"))
    for role in ["AXTextField","AXTextArea","AXComboBox","AXSearchField"] {precondition(!shouldCapture("com.apple.finder",role))}
    precondition(!shouldCapture("com.apple.Safari","AXList"))
    let wait=CaptureWait(token:1,released:0)
    precondition(!wait.canCopy(false,false,0,1) && !wait.canCopy(true,true,0,2))
    precondition(!wait.canCopy(true,false,0,0.849) && wait.canCopy(true,false,0,0.85))
    precondition(wait.nextCheck(0.5)==1.15 && !wait.canCopy(true,false,0.5,1.149))
    precondition(wait.canCopy(true,false,0.5,1.15) && wait.nextCheck(7.5)==8)
    precondition(!wait.canCopy(true,false,7.5,8.3) && !wait.canCopy(true,true,7.0,8.0))
    waiting=wait;scheduleSettle(wait,wait.nextCheck(0));let originalTimer=settleTimer!
    scheduleSettle(wait,wait.nextCheck(0.5));precondition(!originalTimer.isValid && settleTimer?.isValid==true)
    stopWaiting();precondition(waiting==nil && settleTimer==nil)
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
    func resetCase(){clock+=1;cancelClicks();simFocus=1;simEditable=true;simBusy=false;simSelection=0;simComposition = .clear;simPoint = .zero;returns=[]}
    precondition(permits("AXTextArea","",true,true) && permits("AXTextField","",true,true))
    precondition(!permits("AXTextField","AXSecureTextField",true,true) && !permits("AXButton","",true,true))
    precondition(!permits("AXTextArea","",true,false) && !permits("AXTextArea","",false,true))
    for state:AXMetadata.Composition in [.clear,.unavailable,.active,.invalid] {
        precondition(!permitsReturn(nil,state) && !permitsReturn(-1,state) && !permitsReturn(1,state))
    }
    precondition(permitsReturn(0,.clear) && permitsReturn(0,.unavailable))
    precondition(!permitsReturn(0,.active) && !permitsReturn(0,.invalid))
    for id in ["com.apple.Terminal","com.github.wez.wezterm","com.1password.1password","com.microsoft.rdc.macos"] {precondition(isExcludedBundle(id))}
    precondition(!isExcludedBundle("com.apple.TextEdit"))
    var timing=TapTiming()
    func record(_ stamp:Double,_ length:Double=0.06,_ device:UInt32=1) {
        timing.begin(stamp);timing.end(device,stamp+length,0.18)
    }
    record(100.0);record(100.232)
    precondition(timing.describe("未发送",limit:0.5)=="未发送 · 间隔 232 ms")
    record(100.732);precondition(timing.gap==0.5 && !timing.describe("已发送",limit:0.5).contains("超过"))
    record(101.233);precondition(timing.describe("",limit:0.5).contains("超过 500 ms"))
    record(101.433,0.18);precondition(timing.gap==nil)
    record(101.7);precondition(timing.gap==nil)
    record(101.9,0.06,2);precondition(timing.gap==nil)
    record(102.1,0.06,0);precondition(timing.gap==nil)
    record(102.3);timing.begin(nil);timing.end(1,102.6,0.18);precondition(timing.gap==nil)
    let stable=ClickCaret()
    precondition(stable.accepts(3) && stable.accepts(3) && !stable.accepts(4) && !stable.accepts(4))
    resetCase();tap();cancelClicks("未发送：输入内容或组字状态已变化");tap()
    precondition(lastStatus=="未发送：输入内容或组字状态已变化" && tapTiming.gap==0.12 && returns.isEmpty)
    resetCase();tap();precondition(lastStatus=="已识别一次有效短按")
    print("PASS: physical short-tap intervals, cancelled pair feedback, stable caret, resets after holds and device changes")
    resetCase();tap();precondition(returns.isEmpty);tap();precondition(returns==[36,-36]);tap();tap();precondition(returns==[36,-36])
    resetCase();simSelection=4;tap();tap();precondition(returns.isEmpty)
    resetCase();simComposition = .unavailable;tap();simComposition = .clear;tap()
    precondition(returns==[36,-36] && lastStatus=="已发送 Enter · 组字未知")
    resetCase();tap();tap();precondition(returns==[36,-36] && lastStatus=="已发送一次普通 Enter")
    resetCase();simComposition = .unavailable;tap();simComposition = .active;tap();precondition(returns.isEmpty)
    resetCase();simComposition = .active;tap();simComposition = .unavailable;tap();precondition(returns.isEmpty)
    resetCase();simComposition = .invalid;tap();tap();precondition(returns.isEmpty)
    print("PASS: unavailable composition alone allows one Return, active or malformed composition still blocked")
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
    resetCase();input(1,3,true);let oldPress=generation;input(1,3,false)
    input(1,3,true);cancelDraggedPress(oldPress);precondition(!dragCancelled)
    cancelDraggedPress(generation);simPoint = .zero;clock+=threshold;start(generation)
    precondition(!active && dragCancelled);input(1,3,false);precondition(returns.isEmpty)
    resetCase();tap();removed(1);tap();precondition(returns.isEmpty)
    resetCase();tap(0);tap(0);precondition(returns.isEmpty)
    resetCase();let tmpClick=Click(focus:currentFocus()!,point:pointer(),device:1,time:now())
    pendingReturn=PendingReturn(first:tmpClick,click:tmpClick,token:generation-1,released:now())
    emitReturn(generation-1);precondition(returns.isEmpty && pendingReturn==nil)
    pendingReturn=PendingReturn(first:tmpClick,click:tmpClick,token:generation,released:now())
    emitReturn(generation-1);precondition(pendingReturn?.token==generation)
    clock+=0.51;emitReturn(generation);precondition(returns.isEmpty && pendingReturn==nil)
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
    input(IOHIDDeviceGetService(device),trigger,IOHIDValueGetIntegerValue(value) != 0,
          at:GestureTime.hid(IOHIDValueGetTimeStamp(value)))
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
    refreshGestureTools(force:true)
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
    private var runningAppsObservation:NSKeyValueObservation?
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
        runningAppsObservation=observeRunningApps{refreshGestureTools()}
        observers.append(NSWorkspace.shared.notificationCenter.addObserver(forName:NSWorkspace.didActivateApplicationNotification,object:nil,queue:.main){_ in cancelClicks("未发送：前台应用已变化")})
        distObservers.append(DistributedNotificationCenter.default().addObserver(forName:Notification.Name(kTISNotifySelectedKeyboardInputSourceChanged as String),object:nil,queue:.main){[weak self] _ in cancelClicks("未发送：输入法已切换");self?.refreshIcon()})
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
        item("VoiceButton  \(version)  ·  "+state);item(active ? "语音快捷键已按下" : tapTiming.describe(lastStatus,limit:doubleInterval))
        let source=InputIdentity.current()
        let label=routing.mode == .direct ? "纯快捷键" : (routing.mode == .fixed ? routing.fixed : source.label)
        item(label+"   ·   "+(routing.key(source.id)?.label ?? "未设置"))
        item("语音工具与快捷键…",#selector(setupVoice))
        menu.addItem(.separator());item(paused ? "继续使用" : "暂停所有手势",#selector(togglePause))
        item("中键听写时防光标回跳",#selector(toggleProtection),nil,protect)
        if protect && trigger==3 && running && !paused {
            if !gate.isInstalled {item("系统中键过滤不可用，仅尝试光标保护")}
            else if let other=gestureTools.names.sorted().first {item("检测到 \(other)，中键长按保护已开启")}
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
    @objc func toggleDouble(){
        resetInput("更改设置");doubleEnabled.toggle();prefs.set(doubleEnabled,forKey:"double")
        lastStatus=doubleEnabled ? "双击发送已开启" : "双击发送已关闭"
    }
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
        runningAppsObservation?.invalidate();runningAppsObservation=nil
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
