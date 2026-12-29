import Cocoa

// Compiled only into build/vector-tests. Drive the app's real input, gate and
// Return handlers with a virtual clock; no event taps, speech or key posting.
func runVectors() throws {
    typealias Object = [String: Any]
    let data = try Data(contentsOf: URL(fileURLWithPath: CommandLine.arguments.last!))
    let suite = try JSONSerialization.jsonObject(with: data) as! Object
    let defaults = suite["defaults"] as! Object
    let cases = suite["cases"] as! [Object]
    let delay = (defaults["recheckMs"] as! Double) / 1000
    precondition(threshold * 1000 == defaults["holdMs"] as! Double)
    precondition(cases.count >= 36 && testing)
    for example in cases {
        let id = example["id"] as! String
        let initial = defaults.merging(example["initial"] as? Object ?? [:]) { _, new in new }
        let field = initial["field"] as! String
        let device = initial["device"] as! String
        clock = 0; blockedUntil = 0; paused = false; running = true
        cancelClicks(); clearGate(); testEvents = []; returns = []
        simFocus = 1; simPoint = .zero; simBusy = initial["physicalAlt"] as? Bool ?? false
        simSelection = initial["selection"] as? Bool == true ? 1 : 0
        simMarked = initial["composing"] as? Bool == true ? 1 : 0
        simEditable = permits("AXTextField", initial["password"] as? Bool == true ? "AXSecureTextField" : "", true, initial["editable"] as! Bool)
        doubleEnabled = initial["doubleEnabled"] as! Bool
        var clicks = 0, released: Double?
        func advance(_ time: Double) {
            if let request = pendingReturn, request.released + delay <= time {
                clock = request.released + delay; emitReturn(request.token)
            }
            if owner != nil && !active && began + threshold <= time {
                clock = began + threshold; start(generation)
            }
            clock = time
        }
        for event in example["events"] as! [[Any]] {
            advance((event[0] as! Double) / 1000)
            let action = event[1] as! String
            let arg = event.count > 2 ? event[2] : device
            let wasActive = active
            switch action {
            case "D", "U":
                let down = action == "D"
                let result = mg.take(down ? .otherMouseDown : .otherMouseUp, clock, running && !paused, active, threshold, simPoint)
                if result == .replay { clicks += 1 }
                input((arg as! String) == device ? 1 : 2, trigger, down)
            case "focus":
                cancelClicks()
                simFocus = (arg as! String) == field ? 1 : 2
            case "move":
                simPoint.x += CGFloat(arg as! Double)
                observeMotion(simPoint)
                if owner != nil { _ = mg.take(.otherMouseDragged, clock, running && !paused, active, threshold, simPoint) }
            case "detach": removed((arg as! String) == device ? 1 : 2)
            case "pause": resetInput("暂停"); paused = true
            case "sleep": resetInput("休眠或锁屏"); running = false
            case "wake": running = true
            // Only HID controls the voice key. Synthetic or secondary events
            // are not HID input. This tests routing, not a real OS driver.
            case "otherSource", "injected": break
            default: fatalError("Unknown event: \(action)")
            }
            if wasActive && !active { released = clock * 1000 }
        }
        advance(clock + 1)
        let counts = [testEvents.filter { $0 }.count, testEvents.filter { !$0 }.count, returns.count / 2]
        precondition(counts == example["counts"] as! [Int] && owner == nil && !active && pendingReturn == nil, "\(id): \(counts)")
        precondition(returns == Array(repeating: [Int64(36), -36], count: counts[2]).flatMap { $0 }, id)
        if let n = example["nativeClicks"] as? Int { precondition(clicks == n, id) }
        if let t = example["releasedByMs"] as? Double { precondition((released ?? .infinity) <= t, id) }
        if let t = example["notReleasedBeforeMs"] as? Double { precondition((released ?? -1) >= t, id) }
    }
    print("PASS: \(cases.count) shared macOS gesture vectors (simulated)")
}
