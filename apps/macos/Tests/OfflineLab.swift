import Cocoa

// This is compiled into the test target only. Both processes use --check:
// no HID manager, keyboard output, clipboard, or system-wide filtering.
private let fixtureID = "local.voicebutton.tests.fixture"
private(set) var offlineEditor: AXUIElement?

// A nonactivating panel can still become key. These controls must never
// take even a single keystroke from the user's foreground application.
private final class FixturePanel: NSPanel {
    override var canBecomeKey: Bool { false }
    override var canBecomeMain: Bool { false }
}

private enum Disturbance: String, CaseIterable {
    case focus, edit, composition, unrelated, editUnknown, compositionUnknown
    var useSingleLine: Bool { self == .editUnknown || self == .compositionUnknown }
}

func runFixture() {
    precondition(testing && Bundle.main.bundleIdentifier == fixtureID)
    let disturbance = Disturbance(rawValue: CommandLine.arguments.last!)!
    let application = NSApplication.shared
    let panel = FixturePanel(contentRect: NSRect(x: 0, y: 0, width: 220, height: 228),
                             styleMask: [.nonactivatingPanel, .titled], backing: .buffered, defer: false)
    panel.alphaValue = 0
    panel.ignoresMouseEvents = true
    func field(_ row: Int) -> NSTextView {
        let view = NSTextView(frame: NSRect(x: 0, y: row * 38, width: 220, height: 36))
        panel.contentView?.addSubview(view)
        view.string = "AB"
        view.setSelectedRange(NSRange(location: 1, length: 0))
        return view
    }
    let plain = field(0), selected = field(1), marked = field(2), readOnly = field(3)
    let secure = NSSecureTextField(frame: NSRect(x: 0, y: 154, width: 220, height: 30))
    panel.contentView?.addSubview(secure)
    let singleLine = NSTextField(frame: NSRect(x: 0, y: 190, width: 220, height: 30))
    panel.contentView?.addSubview(singleLine)
    // The AXTextField observed by the other process is the cell. Posting to
    // the enclosing view would never exercise that editor's notifications.
    guard let cell = singleLine.cell else { preconditionFailure("No text field cell") }
    let source: Any = disturbance.useSingleLine ? cell : plain
    selected.setSelectedRange(NSRange(location: 1, length: 1))
    readOnly.isEditable = false
    panel.orderFront(nil)
    marked.setMarkedText("X", selectedRange: NSRange(location: 1, length: 0),
                         replacementRange: NSRange(location: NSNotFound, length: 0))
    // Drive the same cross-process observer that guards a physical pair.
    let notify = Timer.scheduledTimer(withTimeInterval: 0.15, repeats: true) { _ in
        precondition(!panel.isKeyWindow && !panel.isMainWindow && !panel.canBecomeKey)
        switch disturbance {
        case .focus: NSAccessibility.post(element: plain, notification: .focusedUIElementChanged)
        case .edit, .editUnknown: NSAccessibility.post(element: source, notification: .valueChanged)
        case .composition, .compositionUnknown: NSAccessibility.post(element: source, notification: .NSAccessibilityTextInputMarkingSessionBegan)
        case .unrelated:
            NSAccessibility.post(element: selected, notification: .valueChanged)
            plain.setSelectedRange(plain.selectedRange())
        }
    }
    _ = Timer.scheduledTimer(withTimeInterval: 1.5, repeats: false) { _ in
        notify.invalidate()
        panel.orderOut(nil)
        application.terminate(nil)
    }
    application.run()
}

// Exercise both physical edges of each tap, the delayed commit and the
// production AX checks against this process's isolated AppKit fixture. Only
// the device, clock and focus identity are simulated. --check never posts keys.
private func checkDouble(_ element: AXUIElement, _ pid: pid_t, allow: Bool) -> Bool {
    precondition(testing)
    var owner: pid_t = 0
    guard NSRunningApplication(processIdentifier: pid)?.bundleIdentifier == fixtureID,
          AXUIElementGetPid(element, &owner) == .success, owner == pid else { return false }
    offlineEditor = element
    defer { offlineEditor = nil; cancelClicks() }
    cancelClicks()
    clock += 1
    simFocus = pid
    returns = []
    for _ in 0..<2 {
        input(1, 3, true)
        clock += 0.05
        input(1, 3, false)
        clock += 0.146
    }
    guard tapTiming.gap == 0.196 else { return false }
    if !allow {
        return pendingReturn == nil && first == nil && returns.isEmpty &&
            tapTiming.describe(lastStatus, limit: doubleInterval).contains("间隔 196 ms")
    }
    guard let request = pendingReturn, request.first.caret === request.click.caret else { return false }
    emitReturn(request.token)
    emitReturn(request.token)
    return pendingReturn == nil && returns == [36, -36]
}

private func checkFixture(_ pid: pid_t, _ trial: Disturbance, _ watched: inout AXUIElement?) -> Set<String> {
    let app = AXUIElementCreateApplication(pid)
    var results = Set<String>()
    var areas = [AXUIElement]()
    func visit(_ element: AXUIElement, _ depth: Int) {
        guard depth < 5 else { return }
        if attr(element, "AXRole") as? String == "AXWindow",
           checkDouble(element, pid, allow: false), lastStatus.contains("窗口焦点") {
            results.insert("window-only")
        }
        if attr(element, "AXSubrole") as? String == "AXSecureTextField" {
            if checkDouble(element, pid, allow: false) { results.insert("secure") }
            return
        }
        if attr(element, "AXRole") as? String == "AXTextField" {
            guard let values = AXMetadata.inputRanges(element),
                  AXMetadata.composition(values) == .unavailable,
                  AXMetadata.selection(values)?.length == 0, editable(element),
                  checkDouble(element, pid, allow: true),
                  lastStatus == "已发送 Enter · 组字未知" else { return }
            if trial.useSingleLine { watched = element }
            results.insert("unknown-composition")
            return
        }
        if attr(element, "AXRole") as? String == "AXTextArea" {
            areas.append(element)
            guard let pos = readPosition(element), let values = AXMetadata.inputRanges(element) else { return }
            let composition = AXMetadata.composition(values)
            let allowed = editable(element) && pos.length == 0 && composition == .clear
            guard checkDouble(element, pid, allow: allowed) else { return }
            if !editable(element) { results.insert("read-only") }
            else if allowed && pos.count == 2 && pos.offset == 1 && lastStatus == "已发送一次普通 Enter" {
                let different = ClickCaret()
                guard different.accepts(0), editorBlockReason(element, caret: different) == "未发送：光标位置已变化" else { return }
                if !trial.useSingleLine { watched = element }
                results.insert("caret")
            }
            else if !allowed && composition == .active { results.insert("composition") }
            else if !allowed && pos.length == 1 { results.insert("selection") }
            return
        }
        for child in attr(element, "AXChildren") as? [AXUIElement] ?? [] { visit(child, depth + 1) }
    }
    visit(app, 0)
    // An invisible panel is absent from the system hit-test order. Give the
    // production identity check each possible hit from this fixture only.
    if areas.count == 4 && areas.allSatisfy({ editor in
        areas.allSatisfy { hit in AXMetadata.belongsToEditor(hit, editor) == CFEqual(hit, editor) }
    }) { results.insert("same-editor") }
    return results
}

func runOfflineLab() throws {
    guard testing, AXIsProcessTrusted() else {
        throw NSError(domain: "OfflineLab", code: 1, userInfo: [NSLocalizedDescriptionKey: "AX unavailable. No permissions requested."])
    }
    let url = URL(fileURLWithPath: CommandLine.arguments.last!, isDirectory: true)
    precondition(Bundle(url: url)?.bundleIdentifier == fixtureID)
    var added = Set<pid_t>(), removed = Set<pid_t>(), previous = Set<pid_t>()
    let observer = observeRunningApps {
        let running = Set(NSWorkspace.shared.runningApplications.filter { $0.bundleIdentifier == fixtureID }.map(\.processIdentifier))
        added.formUnion(running.subtracting(previous))
        removed.formUnion(previous.subtracting(running))
        previous = running
    }
    defer { observer.invalidate(); cancelClicks() }
    let required: Set<String> = ["caret", "unknown-composition", "selection", "composition", "read-only", "secure", "same-editor", "window-only"]
    for trial in Disturbance.allCases {
        let config = NSWorkspace.OpenConfiguration()
        config.activates = false
        config.addsToRecentItems = false
        config.createsNewApplicationInstance = true
        config.arguments = ["--check", "--fixture", trial.rawValue]
        var child: NSRunningApplication?, error: Error?
        NSWorkspace.shared.openApplication(at: url, configuration: config) { child = $0; error = $1 }
        let deadline = nowForLab() + 5
        var fields = Set<String>(), watching = false, verified = false
        var watched: AXUIElement?, started = 0.0
        while nowForLab() < deadline {
            RunLoop.main.run(until: Date().addingTimeInterval(0.05))
            if let error = error { throw error }
            guard let host = child, host.bundleIdentifier == fixtureID else { continue }
            let pid = host.processIdentifier
            if host.isTerminated {
                if removed.contains(pid) { break }
                continue
            }
            guard host.isFinishedLaunching, host.activationPolicy == .accessory else { continue }
            if fields != required { fields = checkFixture(pid, trial, &watched) }
            if fields == required && !watching, let editor = watched {
                let target = Focus(pid: pid, node: editor)
                precondition(!clickMonitor.start(Focus(pid: getpid(), node: editor)))
                watching = clickMonitor.start(target)
                started = nowForLab()
                lastStatus = ""
                let click = Click(focus: target, point: .zero, device: 1, time: 0)
                pendingReturn = PendingReturn(first: click, click: click, token: generation, released: 0)
            }
            if watching && !verified && nowForLab() - started > 0.45 {
                switch trial {
                case .unrelated: verified = pendingReturn != nil && lastStatus.isEmpty
                case .focus: verified = pendingReturn == nil && lastStatus.contains("焦点已变化")
                case .edit, .composition, .editUnknown, .compositionUnknown:
                    verified = pendingReturn == nil && lastStatus.contains("输入内容或组字")
                }
                cancelClicks()
            }
        }
        guard let host = child, host.isTerminated, added.contains(host.processIdentifier),
              removed.contains(host.processIdentifier), watching, verified, pendingReturn == nil,
              fields == required else {
            print("FAIL: fixture \(trial), fields=\(fields.sorted()), observing=\(watching), verified=\(verified), added=\(added.count), removed=\(removed.count)")
            exit(1)
        }
        print("PASS: offline accessory \(trial), non-key panel, 196 ms pair at clear and unknown composition each returns once, selection/active composition/read-only/secure/window-only blocked, same-editor hits, observer verified")
    }
}

private func nowForLab() -> Double { ProcessInfo.processInfo.systemUptime }
