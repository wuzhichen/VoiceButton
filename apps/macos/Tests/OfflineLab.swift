import Cocoa

// This is compiled into the test target only. Both processes use --check:
// no HID manager, keyboard output, clipboard, or system-wide filtering.
private let fixtureID = "local.voicebutton.tests.fixture"

func runFixture() {
    precondition(testing && Bundle.main.bundleIdentifier == fixtureID)
    let application = NSApplication.shared
    let panel = NSPanel(contentRect: NSRect(x: 0, y: 0, width: 220, height: 192),
                        styleMask: [.nonactivatingPanel, .titled], backing: .buffered, defer: false)
    panel.alphaValue = 0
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
    selected.setSelectedRange(NSRange(location: 1, length: 1))
    readOnly.isEditable = false
    panel.orderFront(nil)
    marked.setMarkedText("X", selectedRange: NSRange(location: 1, length: 0),
                         replacementRange: NSRange(location: NSNotFound, length: 0))
    // Exercise the real AX observer without taking keyboard focus from the user.
    let notify = Timer.scheduledTimer(withTimeInterval: 0.15, repeats: true) { _ in
        NSAccessibility.post(element: plain, notification: .focusedUIElementChanged)
    }
    _ = Timer.scheduledTimer(withTimeInterval: 1.5, repeats: false) { _ in
        notify.invalidate()
        panel.orderOut(nil)
        application.terminate(nil)
    }
    application.run()
}

private func checkFixture(_ pid: pid_t) -> Set<String> {
    let app = AXUIElementCreateApplication(pid)
    var results = Set<String>()
    func visit(_ element: AXUIElement, _ depth: Int) {
        guard depth < 5 else { return }
        if attr(element, "AXSubrole") as? String == "AXSecureTextField" {
            if !editable(element) { results.insert("secure") }
            return
        }
        if attr(element, "AXRole") as? String == "AXTextArea" {
            guard let pos = readPosition(element),
                  let values = AXMetadata.read(element, [AXMetadata.markedKey, AXMetadata.legacyMarkedKey]),
                  let marked = AXMetadata.markedLength(values) else { return }
            let allowed = permitsReturn(pos.length, marked)
            if !editable(element) { results.insert("read-only") }
            else if allowed && pos.count == 2 && pos.offset == 1 { results.insert("caret") }
            else if !allowed && marked == 1 { results.insert("composition") }
            else if !allowed && pos.length == 1 { results.insert("selection") }
            return
        }
        for child in attr(element, "AXChildren") as? [AXUIElement] ?? [] { visit(child, depth + 1) }
    }
    visit(app, 0)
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
    for trial in 1...3 {
        let config = NSWorkspace.OpenConfiguration()
        config.activates = false
        config.addsToRecentItems = false
        config.createsNewApplicationInstance = true
        config.arguments = ["--check", "--fixture"]
        var child: NSRunningApplication?, error: Error?
        NSWorkspace.shared.openApplication(at: url, configuration: config) { child = $0; error = $1 }
        let deadline = nowForLab() + 5
        var fields = Set<String>(), watching = false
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
            if !watching {
                watching = clickMonitor.start(pid)
                let click = Click(focus: Focus(pid: pid, node: nil), point: .zero, device: 1, time: 0)
                pendingReturn = PendingReturn(click: click, token: generation, released: 0)
            }
            if fields.count < 5 { fields = checkFixture(pid) }
        }
        guard let host = child, host.isTerminated, added.contains(host.processIdentifier),
              removed.contains(host.processIdentifier), watching, pendingReturn == nil,
              fields == ["caret", "selection", "composition", "read-only", "secure"] else {
            print("FAIL: fixture \(trial), fields=\(fields.sorted()), observing=\(watching), cancelled=\(pendingReturn == nil), added=\(added.count), removed=\(removed.count)")
            exit(1)
        }
        print("PASS: offline accessory \(trial), launch/exit, AX caret, selection, composition, read-only, secure, focus cancellation")
    }
}

private func nowForLab() -> Double { ProcessInfo.processInfo.systemUptime }
