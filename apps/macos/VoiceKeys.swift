import Cocoa
import Carbon

typealias VK = UInt16
struct Shortcut:Equatable {
    // Physical macOS virtual key codes. Values combine generic and device-specific bits.
    static let mods:[VK:(String,UInt64)] = [
        61:("右 Option",0x80040),58:("左 Option",0x80020),54:("右 Command",0x100010),55:("左 Command",0x100008),
        59:("左 Control",0x40001),62:("右 Control",0x42000),56:("左 Shift",0x20002),60:("右 Shift",0x20004),63:("Fn / 地球仪",0x800000)]
    static let fkeys:[VK]=[122,120,99,118,96,97,98,100,101,109,103,111,105,107,113,106,64,79,80,90]
    static let names:[VK:String] = {
        var labels:[VK:String]=[49:"空格",50:"`",43:",",47:".",44:"/",41:";",39:"'",30:"]",33:"[",42:"\\",27:"-",24:"="]
        for (i,k) in fkeys.enumerated(){labels[k]="F\(i+1)"}
        let c:[VK]=[0,11,8,2,14,3,5,4,34,38,40,37,46,45,31,35,12,15,1,17,32,9,13,7,16,6,29,18,19,20,21,23,22,26,28,25]
        for (i,l) in "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789".enumerated(){labels[c[i]]=String(l)}
        return labels
    }()
    let keys:[VK]
    init?(_ codes:[VK]) {
        guard (1...5).contains(codes.count),Set(codes).count==codes.count else{return nil}
        let m=codes.filter{Self.mods[$0] != nil}, k=codes.filter{Self.mods[$0] == nil}
        guard k.count<=1 else{return nil}
        if let key=k.first {
            guard Self.names[key] != nil, !m.isEmpty || Self.fkeys.contains(key) else{return nil}
            // Reject common destructive shortcuts and commands that quit, close or lock.
            if m.contains(55) || m.contains(54) {
                if [12,13,46,4,48,51,53,7,9,8,0,1,6,31,35,3,17,45,15,37].contains(key) && m.count==1 {return nil}
                if [12,13,51].contains(key) {return nil}
            }
        }
        keys=m+k
    }
    static let original=Shortcut([61])!
    var label:String {keys.map{Self.mods[$0]?.0 ?? Self.names[$0] ?? "?"}.joined(separator:" + ")}
    var mask:UInt64 {keys.reduce(UInt64(0)){$0 | (Self.mods[$1]?.1 ?? 0)}}
    struct Edge {let key:VK; let down:Bool; let bits:UInt64}
    var edges:[Edge] {
        var steps=[Edge](),pressed=[VK]()
        for k in keys {pressed.append(k);steps.append(Edge(key:k,down:true,bits:pressed.reduce(0){$0 | (Self.mods[$1]?.1 ?? 0)}))}
        for k in keys.reversed(){pressed.removeLast();steps.append(Edge(key:k,down:false,bits:pressed.reduce(0){$0 | (Self.mods[$1]?.1 ?? 0)}))}
        return steps
    }
}

// Prepare BOTH halves before posting anything. Source changes must not strand a held key.
final class KeyLease {
    private(set) var held:Shortcut?
    private var release:[(CGEvent,UInt64)]=[]
    @discardableResult func begin(_ chord:Shortcut, dry:Bool=false)->Bool {
        guard held==nil else{return false}
        if !dry {
            guard CGPreflightPostEventAccess(),!IsSecureEventInputEnabled(),!busy() else{return false}
            guard !chord.keys.contains(where:{CGEventSource.keyState(.hidSystemState,key:$0)}) else{return false}
        }
        let base:UInt64 = dry ? 0 : modifiers().rawValue
        var start:[CGEvent]=[],end:[(CGEvent,UInt64)]=[]
        for edge in chord.edges {
            guard let e=CGEvent(keyboardEventSource:nil,virtualKey:edge.key,keyDown:edge.down) else{return false}
            if Shortcut.mods[edge.key] != nil {e.type = .flagsChanged}
            e.flags=CGEventFlags(rawValue:base|edge.bits)
            if edge.down {start.append(e)} else {end.append((e,edge.bits))}
        }
        held=chord;release=end
        if !dry {for e in start {e.post(tap:.cghidEventTap)}}
        return true
    }
    @discardableResult func end(dry:Bool=false)->Bool {
        guard let chord=held else{return false}
        var base:UInt64=dry ? 0 : modifiers().rawValue & ~chord.mask
        for (_,value) in Shortcut.mods where value.1 & 0xFFFF != 0 && base & (value.1 & 0xFFFF) != 0 {base |= value.1}
        for (e,bits) in release {e.flags=CGEventFlags(rawValue:base|bits);if !dry {e.post(tap:.cghidEventTap)}}
        release.removeAll();held=nil;return true
    }
}

enum Mapping:Int,Codable,CaseIterable {case direct,follow,fixed
    var title:String { ["纯快捷键","自动跟随输入法","固定语音工具"][rawValue] }
}
struct Routing:Codable,Equatable {
    var mode:Mapping = .direct
    var fixed="微信输入法"
    var saved:[String:[VK]]=["direct":[61]]
    func slot(_ source:String)->String {
        switch mode {case .direct:return "direct";case .follow:return "source:"+source;case .fixed:return "tool:"+fixed}
    }
    func key(_ source:String)->Shortcut? {if mode == .follow && source.isEmpty {return nil};return saved[slot(source)].flatMap(Shortcut.init)}
    mutating func assign(_ value:Shortcut,_ source:String){saved[slot(source)]=value.keys}
    static func load()->Routing {
        guard let d=UserDefaults.standard.data(forKey:"VoiceRoutingV2"),let config=try? JSONDecoder().decode(Routing.self,from:d) else{return Routing()};return config
    }
    func save(){if let data=try? JSONEncoder().encode(self){UserDefaults.standard.set(data,forKey:"VoiceRoutingV2")}}
}

struct InputIdentity:Equatable {
    let id:String;let label:String
    static func get(_ source:TISInputSource,_ property:CFString)->String {
        guard let value=TISGetInputSourceProperty(source,property) else{return ""}
        return Unmanaged<CFString>.fromOpaque(value).takeUnretainedValue() as String
    }
    init(_ source:TISInputSource){
        let raw=Self.get(source,kTISPropertyInputSourceID),bundle=Self.get(source,kTISPropertyBundleID)
        let name=Self.get(source,kTISPropertyLocalizedName)
        let text=(bundle+" "+raw+" "+name).lowercased()
        if text.contains("com.tencent.inputmethod.wetype") || name.contains("微信输入法"){id="wetype";label="微信输入法"}
        else if text.contains("doubaoime") || name.contains("豆包输入法"){id="doubao";label="豆包输入法"}
        else if text.contains("sogou") || name.contains("搜狗"){id="sogou";label="搜狗输入法"}
        else {id=raw.isEmpty ? bundle : raw;label=name.isEmpty ? (id.isEmpty ? "未识别" : id) : name}
    }
    init(id:String,label:String){self.id=id;self.label=label}
    static func current()->InputIdentity {
        guard let item=TISCopyCurrentKeyboardInputSource()?.takeRetainedValue() else{return InputIdentity(id:"",label:"未识别")}
        return InputIdentity(item)
    }
    static func sources(_ current:InputIdentity)->[InputIdentity]{
        var result=current.id.isEmpty ? [] : [current]
        let query=[kTISPropertyInputSourceCategory as String:kTISCategoryKeyboardInputSource as String] as CFDictionary
        if let sources=TISCreateInputSourceList(query,false)?.takeRetainedValue() as? [TISInputSource] {
            for s in sources {let item=InputIdentity(s);if !item.id.isEmpty && !result.contains(where:{$0.id==item.id}){result.append(item)}}
        }
        return result
    }
    static let tools=["微信输入法","豆包输入法","搜狗输入法","闪电说","Typeless","Wispr Flow","其他全局语音工具"]
    static func installed(_ enabled:[InputIdentity])->Set<String>{
        var result=Set(enabled.map{$0.label}.filter{tools.contains($0)})
        let fm=FileManager.default
        let locations=["/Applications","/Library/Input Methods",NSHomeDirectory()+"/Applications",NSHomeDirectory()+"/Library/Input Methods"]
        let matches=[["wetype","微信输入法"],["doubaoime","doubao input method","豆包输入法"],["sogouinput","sogou input","搜狗输入法"],["闪电说","shandianshuo"],["typeless"],["wispr flow","wisprflow"]]
        for folder in locations {
            for file in (try? fm.contentsOfDirectory(atPath:folder)) ?? [] where file.hasSuffix(".app") {
                if let n=matches.firstIndex(where:{$0.contains(String(file.dropLast(4)).lowercased())}){result.insert(tools[n])}
            }
        }
        for app in NSWorkspace.shared.runningApplications {if let name=app.localizedName,tools.contains(name){result.insert(name)}}
        return result
    }
}
