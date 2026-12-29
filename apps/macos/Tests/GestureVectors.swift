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
    precondition(cases.count >= 64 && testing)
    for example in cases {
        let id = example["id"] as! String
        let initial = defaults.merging(example["initial"] as? Object ?? [:]) { _, new in new }
        let field = initial["field"] as! String
        let device = initial["device"] as! String
        clock = 0; blockedUntil = 0; paused = false; running = true
        cancelClicks(); clearGate(); testEvents = []; returns = []
        simFocus = 1; simPoint = .zero; simBusy = initial["physicalAlt"] as? Bool ?? false
        simSelection = initial["selection"] as? Bool == true ? 1 : 0
        let idle: AXMetadata.Composition = initial["unknownComposition"] as? Bool == true ? .unavailable : .clear
        simComposition = initial["composing"] as? Bool == true ? .active : idle
        if initial["unknownSelection"] as? Bool == true { simSelection = -1 }
        simOverEditor = initial["overEditor"] as? Bool ?? true
        simInterruptedAt = -.infinity
        simEditable = permits("AXTextField", initial["password"] as? Bool == true ? "AXSecureTextField" : "", true, initial["editable"] as! Bool)
        doubleEnabled = initial["doubleEnabled"] as! Bool
        var clicks = 0, released: Double?
        func advance(_ time: Double) {
            if let request = pendingReturn, GestureTime.elapsed(request.released, time) >= delay {
                clock = request.released + delay; emitReturn(request.token)
            }
            if owner != nil && !active && GestureTime.elapsed(began, time) >= threshold {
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
                let mouse = arg as! String
                input(mouse == device ? 1 : (mouse == "?" ? 0 : 2), trigger, down)
            case "selection": simSelection = arg as! Bool ? 1 : 0
            case "composition": simComposition = arg as! Bool ? .active : idle
            case "interrupt": simInterruptedAt = clock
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
    runHIDTimingTrials()
    runHoldChoices()
}

// Delay the main-thread callbacks independently of the physical presses. The
// voice timer is deliberately starved here: a late up must never invent a tap.
private func runHIDTimingTrials() {
    precondition(testing && GestureTime.hid(0) == nil)
    let uptime = ProcessInfo.processInfo.systemUptime
    let hid = GestureTime.hid(mach_absolute_time())!
    precondition(hid >= uptime - 0.000001 && hid <= ProcessInfo.processInfo.systemUptime + 0.000001)
    precondition(GestureTime.fresh(nil, at: 1) == nil)
    precondition(GestureTime.fresh(.nan, at: 1) == nil)
    precondition(GestureTime.fresh(1.001, at: 1) == nil)
    func prepare() {
        precondition(owner == nil && !active)
        cancelClicks(); blockedUntil = 0; clock = 0; running = true; paused = false
        doubleEnabled = true; simPoint = .zero; simFocus = 1; simEditable = true
        simBusy = false; simOverEditor = true; simInterruptedAt = -.infinity
        simSelection = 0; simComposition = .clear; returns = []; testEvents = []
    }
    func finish(_ allowed: Bool) {
        clock += 0.045
        if let ticket = pendingReturn?.token { emitReturn(ticket); emitReturn(ticket) }
        precondition(returns == (allowed ? [36, -36] : []) && testEvents.isEmpty)
        precondition(owner == nil && !active && pendingReturn == nil)
    }
    var trials = 0
    for gap in [250, 350, 399, 400, 401, 450, 500] {
        for length in [55, 179, 180, 181] {
            for lag1 in stride(from: 0, through: 150, by: 10) {
                for lag2 in stride(from: 0, through: 150, by: 10) {
                    prepare()
                    let physical = [0, 55, gap, gap + length]
                    let lag = [lag1, 0, lag2, 0]
                    for index in physical.indices {
                        let stamp = Double(physical[index] + 45281282) / 1000
                        clock = max(clock, stamp + Double(lag[index]) / 1000)
                        input(1, trigger, index % 2 == 0, at: stamp)
                    }
                    finish(gap <= 400 && length < 180)
                    trials += 1
                }
            }
        }
    }
    for bad in 0..<4 {
        for stamp in [Double.nan, -1, -0.151, 0.001] {
            prepare()
            for (index, ms) in [0, 50, 120, 170].enumerated() {
                clock = 1 + Double(ms) / 1000
                let edge = index == bad ? clock + stamp : clock
                input(1, trigger, index % 2 == 0, at: edge)
            }
            finish(false)
        }
    }
    func tap(_ ms: Int) {
        clock = Double(ms) / 1000
        input(1, trigger, true)
        clock += 0.05
        input(1, trigger, false)
    }
    prepare(); tap(0); tap(120)
    let old = pendingReturn!.first
    rejectEdge(old, "test")
    finish(false)
    tap(800); tap(920)
    rejectEdge(old, "test")
    finish(true)
    prepare(); tap(0); clock = 0.10; input(2, trigger, false); tap(120); finish(false)
    prepare(); tap(0); clock = 0.10; input(1, trigger, true, at: 0.04)
    clock = 0.15; input(1, trigger, false); finish(false)
    prepare(); tap(0); clock = 0.10; input(1, trigger, true); input(1, trigger, true)
    clock = 0.15; input(1, trigger, false); finish(false)
    prepare(); tap(0); tap(120); simOverEditor = false; finish(false)
    prepare(); tap(0); tap(120)
    let request = pendingReturn!
    let checked = clock + 0.045
    clock = checked + 0.151
    completeReturn(request, nil, checkedAt: checked)
    finish(false)
    print("PASS: \(trials) delayed HID pairs, malformed edges, stale checks, duplicate and unrelated input, hit test")
}

// Every configured hold threshold is exclusive for a tap. Check both the
// speech state and native middle click replay across different clock origins.
private func runHoldChoices() {
    let saved = threshold
    defer { threshold = saved }
    var cases = 0
    for hold in [120, 180, 250, 350] {
        threshold = Double(hold) / 1000
        for origin in [0, 282, 45281282, 86400282, 864000282] {
            for gap in [399, 400, 401] {
                for firstLength in [1, 55, hold - 1] {
                    for secondLength in [1, 55, hold - 1, hold, hold + 1] {
                        cancelClicks(); clearGate(); blockedUntil = 0; simOverEditor = true
                        testEvents = []; returns = []
                        let holdSecond = secondLength >= hold
                        func deliver(_ t: Int, _ down: Bool) -> MiddleGate.Result {
                            clock = Double(origin + t) / 1000
                            let result = mg.take(down ? .otherMouseDown : .otherMouseUp, clock, true, active, threshold, simPoint)
                            input(1, trigger, down)
                            return result
                        }
                        precondition(deliver(0, true) == .block && deliver(firstLength, false) == .replay)
                        precondition(deliver(gap, true) == .block)
                        if holdSecond {
                            clock = Double(origin + gap + hold) / 1000
                            start(generation)
                        }
                        precondition(deliver(gap + secondLength, false) == (holdSecond ? .block : .replay))
                        clock += 0.045
                        if let token = pendingReturn?.token { emitReturn(token) }
                        precondition(testEvents == (holdSecond ? [true, false] : []))
                        precondition(returns == (!holdSecond && gap <= 400 ? [36, -36] : []))
                        precondition(owner == nil && !active && pendingReturn == nil)
                        cases += 1
                    }
                }
            }
        }
    }
    print("PASS: \(cases) hold choices, second tap vs speech, native replay, nonzero clock origins")
}
