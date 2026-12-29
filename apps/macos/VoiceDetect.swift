import Cocoa

// Known WeType MMKV field layout (see compatibility notes in README).
// The settings file is never changed. Only a validated PTT candidate can reach the UI.
struct WeTypeProbe {
    enum Format:Error {case invalid}
    struct Cursor {
        var data:[UInt8];var pos=0
        mutating func uint() throws -> Int {
            var n=0
            for i in 0..<5 {guard pos<data.count else{throw Format.invalid};let b=Int(data[pos]);pos+=1
                n += (b%128) << (7*i); if b<128{return n}
            };throw Format.invalid
        }
        mutating func segment() throws -> ArraySlice<UInt8> {
            let length=try uint();guard length<=data.count-pos else {throw Format.invalid}
            let first=pos;pos+=length;return data[first..<pos]
        }
    }
    static func candidate(_ file:Data)throws -> Shortcut? {
        guard (5...1048576).contains(file.count) else{return nil}
        let n=file.withUnsafeBytes{Int(UInt32(littleEndian:$0.loadUnaligned(as:UInt32.self)))}
        guard n>0,n<=file.count-4 else{return nil}
        var cur=Cursor(data:Array(file[4..<(4+n)]));_=try cur.uint()
        var codes:[UInt8]=[],taps=false,enabled:Bool?,global:Bool?
        while cur.pos<n {
            let key=try cur.segment(),value=try cur.segment()
            guard key.count<=80 else{continue}
            switch String(decoding:key,as:UTF8.self){
            case "voicePTTShortcut_keyCodes":codes=value.count<=150 ? Array(value) : []
            case "voicePTTShortcut_tapCount":taps=value.elementsEqual([1])
            case "voicePTTHotKey":enabled=value.elementsEqual([1])
            case "voiceRecorderShortcut_enabled":global=value.elementsEqual([1])
            default:break
            }
        }
        guard !codes.isEmpty,taps,enabled != false,global != false else{return nil}
        var encoded=Cursor(data:codes)
        let array=try encoded.segment()
        guard encoded.pos==codes.count,let keys=try? JSONDecoder().decode([VK].self,from:Data(array)) else{return nil}
        return Shortcut(keys)
    }
    static func detect()->Shortcut? {
        guard let folder=FileManager.default.urls(for:.applicationSupportDirectory,in:.userDomainMask).first else{return nil}
        let path=folder.appendingPathComponent("WeType/mmkv/wetype.settings")
        guard let meta=try? path.resourceValues(forKeys:[.isRegularFileKey,.fileSizeKey,.isSymbolicLinkKey]),meta.isRegularFile==true,meta.isSymbolicLink != true,(meta.fileSize ?? 0)<=1048576,
              let data=try? Data(contentsOf:path) else{return nil}
        return try? candidate(data)
    }
}

// Accumulate one chord only; never infer modifiers from characters, text or clipboard.
struct RecorderState {
    var captured=[VK](), held=Set<VK>()
    enum Result:Equatable {case waiting, cancel, invalid, accepted(Shortcut)}
    static func modifierDown(_ code:VK,_ flags:UInt64,_ wasHeld:Bool)->Bool? {
        guard let mask=Shortcut.mods[code]?.1 else{return nil}
        let dev=mask & 0xFFFF
        if dev==0 {return (flags & mask)==mask}
        if (flags & dev) != 0 {return true}
        if (flags & mask)==0 {return false}
        return (flags & 0xFFFF)==0 ? !wasHeld : false
    }
    mutating func edge(_ key:VK,_ pressed:Bool)->Result {
        if key==53 {return .cancel}
        if pressed {
            guard !held.contains(key) else{return .waiting}
            guard !captured.contains(key),captured.count<5 else{return .invalid}
            captured.append(key);held.insert(key)
            if Shortcut.mods[key] == nil && Shortcut(captured)==nil {return .invalid}
            return .waiting
        }
        guard held.remove(key) != nil else{return .waiting}
        guard held.isEmpty else{return .waiting}
        if let valid=Shortcut(captured) {return .accepted(valid)};return .invalid
    }
}

func checkVoiceKeys(){
    let mock:[VK]=[61,54,55,59,62,56,60,58,63,122,90]
    let lock=KeyLease()
    for code in mock {let a=Shortcut([code])!;precondition(a.edges.last?.bits==0 && lock.begin(a,dry:true));precondition(!lock.begin(.original,dry:true));precondition(lock.end(dry:true) && lock.held==nil && !lock.end(dry:true))}
    let hot=Shortcut([62,61,49])!
    precondition(hot.edges.map{$0.key}==[62,61,49,49,61,62]);precondition(hot.edges.map{$0.bits}==[0x42000,0xc2040,0xc2040,0xc2040,0x42000,0]);precondition(Shortcut.original.edges[0].bits==0x80040)
    for bad:[VK] in [[],[36],[0],[61,61],[55,12],[55,13],[63,36],[51],[49],[61,49,1],[999]] {precondition(Shortcut(bad)==nil)}
    var p=Routing();precondition(p.key("unconfigured")==Shortcut.original);p.mode = .follow
    precondition(p.key("wetype")==nil);p.assign(hot,"wetype");p.assign(.original,"doubao");precondition(p.key("wetype")==hot && p.key("doubao")==Shortcut.original && p.key("abc")==nil)
    p.mode = .fixed;p.fixed="Typeless";p.assign(Shortcut([63])!,"");precondition(p.key("wetype")==Shortcut([63]));p.mode = .direct;precondition(p.key("abc")==Shortcut.original)
    let copy=try! JSONDecoder().decode(Routing.self,from:JSONEncoder().encode(p));precondition(copy.saved==p.saved)
    var r=RecorderState()
    precondition(r.edge(58,false) == .waiting)
    precondition(r.edge(61,true) == .waiting)
    precondition(r.edge(61,true) == .waiting)
    precondition(r.edge(49,true) == .waiting)
    precondition(r.edge(49,false) == .waiting)
    precondition(r.edge(61,false) == .accepted(Shortcut([61,49])!))
    precondition(RecorderState.modifierDown(61,0x80040,false)==true)
    precondition(RecorderState.modifierDown(61,0x80020,true)==false)
    precondition(RecorderState.modifierDown(61,0x80060,false)==true)
    precondition(RecorderState.modifierDown(63,0x800000,false)==true)
    precondition(RecorderState.modifierDown(63,0,true)==false)
    precondition(RecorderState.modifierDown(61,0x80000,false)==true)
    precondition(RecorderState.modifierDown(61,0x80000,true)==false)
    var esc=RecorderState();precondition(esc.edge(53,true) == .cancel)
    print("PASS: physical sides, Fn, F keys, chord release order, single lease, recorder, mode isolation and persistence")
    var bytes=[UInt8(0)];func add(_ key:String,_ val:[UInt8]){bytes.append(UInt8(key.utf8.count));bytes+=key.utf8;bytes.append(UInt8(val.count));bytes+=val}
    func data()->Data{var count=UInt32(bytes.count).littleEndian;return withUnsafeBytes(of:&count){Data($0)}+Data(bytes)}
    add("voiceToggleShortcut_keyCodes",[4]+Array("[55]".utf8));add("voicePTTShortcut_tapCount",[1]);add("voicePTTShortcut_keyCodes",[4]+Array("[61]".utf8));add("voicePTTHotKey",[1]);let ok=data();precondition((try? WeTypeProbe.candidate(ok))==Shortcut.original)
    for n in 0..<ok.count {precondition((try? WeTypeProbe.candidate(Data(ok.prefix(n))))==nil)}
    add("voicePTTShortcut_keyCodes",[7]+Array("[62,49]".utf8));precondition((try? WeTypeProbe.candidate(data()))==Shortcut([62,49]))
    add("voicePTTHotKey",[0]);precondition((try? WeTypeProbe.candidate(data()))==nil);add("voicePTTHotKey",[1]);add("voicePTTShortcut_tapCount",[2]);precondition((try? WeTypeProbe.candidate(data()))==nil)
    print("PASS: WeType single/combination, ignored toggle, truncated data, disabled and unsupported tap count")
}
