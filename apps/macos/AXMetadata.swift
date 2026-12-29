import Cocoa

// Batch only metadata. In particular, neither AXValue nor AXSelectedText is
// fetched. Optional attributes may be unsupported, but a timeout is not "no".
enum AXMetadata {
    static let markedKey=NSAccessibility.Attribute.textInputMarkedRangeAttribute.rawValue
    static let selectionKey="AXSelectedTextRange"
    static let selectionsKey="AXSelectedTextRanges"
    static let legacyMarkedKey="AXMarkedTextRange"
    typealias Values=[String:CFTypeRef]

    static func decode(_ keys:[String],_ values:[AnyObject])->Values? {
        guard values.count==keys.count else{return nil}
        var result=Values()
        for (key,value) in zip(keys,values) {
            if value is NSNull {continue}
            if CFGetTypeID(value)==AXValueGetTypeID(),AXValueGetType(value as! AXValue) == .axError {
                var error=AXError.success
                guard AXValueGetValue(value as! AXValue,.axError,&error),
                      error == .attributeUnsupported || error == .noValue else{return nil}
                continue
            }
            result[key]=value
        }
        return result
    }
    static func read(_ node:AXUIElement,_ keys:[String])->Values? {
        var values:CFArray?
        let status=AXUIElementCopyMultipleAttributeValues(node,keys as CFArray,[],&values)
        if status == .success,let array=values as? [AnyObject] {return decode(keys,array)}
        guard status == .notImplemented || status == .attributeUnsupported else{return nil}
        // Some providers expose only the individual attribute API.
        return individual(node,keys)
    }
    private static func individual(_ node:AXUIElement,_ keys:[String])->Values? {
        var result=Values()
        for key in keys {
            var value:CFTypeRef?
            let status=AXUIElementCopyAttributeValue(node,key as CFString,&value)
            if status == .success {result[key]=value}
            else if status != .attributeUnsupported && status != .noValue {return nil}
        }
        return result
    }
    // A provider can omit a range in a successful batch, yet answer an
    // individual request. Retry before treating a marked range as unavailable.
    static func inputRanges(_ node:AXUIElement)->Values? {
        let keys=[selectionKey,selectionsKey,markedKey,legacyMarkedKey]
        guard let values=read(node,keys) else{return nil}
        return completeRanges(values){individual(node,$0)}
    }
    private static func completeRanges(_ values:Values,_ fetch:([String])->Values?)->Values? {
        var missing=[String]()
        if values[selectionKey]==nil && values[selectionsKey]==nil {missing += [selectionKey,selectionsKey]}
        if values[markedKey]==nil && values[legacyMarkedKey]==nil {missing += [markedKey,legacyMarkedKey]}
        guard !missing.isEmpty else{return values}
        guard let extra=fetch(missing) else{return nil}
        return values.merging(extra){first,_ in first}
    }
    static func range(_ value:CFTypeRef?,marked:Bool=false)->CFRange? {
        guard let value=value,CFGetTypeID(value)==AXValueGetTypeID() else{return nil}
        var r=CFRange()
        guard AXValueGetValue(value as! AXValue,.cfRange,&r),r.length>=0 else{return nil}
        if marked && r.length==0 && (r.location==NSNotFound || r.location == -1) {return r}
        guard r.location>=0,r.location != NSNotFound,r.length<=Int.max-r.location else{return nil}
        return r
    }
    enum Composition {case unavailable, clear, active, invalid}
    static func composition(_ values:Values)->Composition {
        // Absence is allowed only for an otherwise verified double click.
        // A malformed response is not absence. Either key can veto a send.
        var state=Composition.unavailable
        for key in [markedKey,legacyMarkedKey] {
            guard let value=values[key] else{continue}
            guard let r=range(value,marked:true) else{state = .invalid;continue}
            if r.length>0 {return .active}
            if state == .unavailable {state = .clear}
        }
        return state
    }
    static func selection(_ values:Values)->CFRange? {
        let single=range(values[selectionKey])
        if values[selectionKey] != nil && single==nil {return nil}
        guard let many=values[selectionsKey] else{return single}
        guard let list=many as? [AnyObject],list.count==1,let only=range(list[0]) else{return nil}
        if let r=single,r.location != only.location || r.length != only.length {return nil}
        return only
    }

    // AX hit testing uses the top-left origin of the main display. A text
    // run inside its editor is acceptable, a link, button or another editor
    // inside the same window is not. Do not inspect titles or text values.
    static func hitsEditor(_ editor:AXUIElement,at point:CGPoint)->Bool {
        let y=CGDisplayBounds(CGMainDisplayID()).height-point.y
        var hit:AXUIElement?
        guard AXUIElementCopyElementAtPosition(AXUIElementCreateSystemWide(),Float(point.x),Float(y),&hit) == .success,
              let hit=hit else{return false}
        return belongsToEditor(hit,editor)
    }
    static func belongsToEditor(_ hit:AXUIElement,_ editor:AXUIElement)->Bool {
        var node=hit
        var pid:pid_t=0,owner:pid_t=0
        guard AXUIElementGetPid(editor,&pid) == .success,pid>0 else{return false}
        for _ in 0..<5 {
            guard AXUIElementGetPid(node,&owner) == .success,owner==pid else{return false}
            if CFEqual(node,editor) {return true}
            AXUIElementSetMessagingTimeout(node,0.05)
            guard let role=attr(node,"AXRole") as? String,role=="AXStaticText" || role=="AXGroup",
                  let parent=asNode(attr(node,"AXParent")) else{return false}
            node=parent
        }
        return false
    }

    static func check(){
        func rangeValue(_ start:Int,_ length:Int)->AXValue {
            var r=CFRange(location:start,length:length)
            return AXValueCreate(.cfRange,&r)!
        }
        func failure(_ error:AXError)->AXValue {
            var value=error
            return AXValueCreate(.axError,&value)!
        }
        let empty=rangeValue(0,0),busy=rangeValue(3,1),absent=failure(.attributeUnsupported)
        let keys=[selectionKey,markedKey,legacyMarkedKey]
        let normal=decode(keys,[empty,empty,absent])!
        precondition(range(normal[selectionKey])?.length==0 && composition(normal) == .clear)
        precondition(composition(decode(keys,[empty,absent,empty])!) == .clear)
        precondition(composition(decode(keys,[empty,empty,busy])!) == .active)
        precondition(composition(decode(keys,[empty,busy,empty])!) == .active)
        precondition(composition(decode(keys,[empty,NSNull(),absent])!) == .unavailable)
        precondition(composition(decode(keys,[empty,absent,failure(.noValue)])!) == .unavailable)
        precondition(composition([markedKey:rangeValue(2,-1)]) == .invalid)
        precondition(composition([markedKey:NSNumber(value:0),legacyMarkedKey:empty]) == .invalid)
        precondition(composition([markedKey:empty,legacyMarkedKey:NSNumber(value:0)]) == .invalid)
        precondition(composition([markedKey:NSNumber(value:0),legacyMarkedKey:busy]) == .active)
        precondition(decode(keys,[empty,empty,failure(.cannotComplete)])==nil)
        precondition(decode(keys,[empty,empty])==nil && range(NSNumber(value:0))==nil)
        precondition(range(rangeValue(-1,0))==nil && range(rangeValue(0,-1))==nil)
        precondition(range(rangeValue(NSNotFound,0))==nil && range(rangeValue(NSNotFound,0),marked:true)?.length==0)
        let partial:Values=[selectionsKey:[empty] as NSArray]
        let filled=completeRanges(partial){missing in
            precondition(missing == [markedKey,legacyMarkedKey])
            return [markedKey:empty]
        }!
        precondition(selection(filled)?.length==0 && composition(filled) == .clear)
        precondition(completeRanges(partial){_ in nil} == nil)
        precondition(composition(completeRanges(partial){_ in [:]}!) == .unavailable)
        precondition(composition(completeRanges(partial){_ in [legacyMarkedKey:busy]}!) == .active)
        precondition(selection([selectionKey:empty,selectionsKey:[busy] as NSArray]) == nil)
        precondition(selection([selectionsKey:[empty,empty] as NSArray]) == nil)
        precondition(selection([selectionKey:empty,selectionsKey:[empty] as NSArray])?.length==0)
        precondition(selection([selectionsKey:[busy] as NSArray])?.length==1)
        precondition(selection([selectionKey:empty,selectionsKey:[rangeValue(1,0)] as NSArray]) == nil)
        precondition(selection([selectionKey:rangeValue(27,0)])?.location==27)
        print("PASS: AX batch partial errors, missing/invalid ranges, native and legacy composition states")
    }
}

// Observe from the initial press through expiry, cancellation or dispatch.
// Compare the observer identity to ignore late notifications from an old pair.
final class ClickFocusMonitor {
    private var observer:AXObserver?
    private var editor:AXUIElement?
    func stop(){
        guard let previous=observer else{return}
        observer=nil;editor=nil
        CFRunLoopRemoveSource(CFRunLoopGetMain(),AXObserverGetRunLoopSource(previous),.commonModes)
    }
    private func changed(_ sender:AXObserver,_ element:AXUIElement,_ name:String) {
        guard observer === sender else{return}
        if name == kAXFocusedUIElementChangedNotification {
            cancelClicks("未发送：输入焦点已变化")
        } else if let editor=editor,CFEqual(element,editor) {
            cancelClicks("未发送：输入内容或组字状态已变化")
        }
    }
    func start(_ target:Focus)->Bool {
        stop()
        var pid:pid_t=0
        guard let node=target.node,AXUIElementGetPid(node,&pid) == .success,
              pid>0,pid==target.pid else{return false}
        var result:AXObserver?
        let status=AXObserverCreate(pid,{sender,element,name,context in
            guard let context=context else{return}
            let monitor=Unmanaged<ClickFocusMonitor>.fromOpaque(context).takeUnretainedValue()
            monitor.changed(sender,element,name as String)
        },&result)
        guard status == .success,let focus=result else{return false}
        let app=AXUIElementCreateApplication(pid)
        AXUIElementSetMessagingTimeout(app,0.05)
        let refcon=Unmanaged.passUnretained(self).toOpaque()
        guard AXObserverAddNotification(focus,app,kAXFocusedUIElementChangedNotification as CFString,refcon) == .success else{return false}
        // A dictation result or IME edit can arrive between two unchanged
        // caret snapshots. Only a notification from this exact editor vetoes
        // the pair. Silence never substitutes for any of the range checks.
        // AppKit also posts selectedTextChanged when setting an unchanged
        // empty range. Compare the actual caret offsets on the return queue.
        for event:NSAccessibility.Notification in [.valueChanged,.NSAccessibilityTextInputMarkingSessionBegan] {
            let added=AXObserverAddNotification(focus,node,event.rawValue as CFString,refcon)
            guard added == .success || added == .notificationUnsupported else{return false}
        }
        observer=focus;editor=node
        CFRunLoopAddSource(CFRunLoopGetMain(),AXObserverGetRunLoopSource(focus),.commonModes)
        return true
    }
}
