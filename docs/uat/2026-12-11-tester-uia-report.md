> Archived copy of the independent tester persona's UI Automation acceptance run, from `artifacts/uat-tester/uat-report.md` (raw dumps and scratch profiles stayed local). The defects D-01 to D-08 below were fixed afterwards; see "Retest after fixes" at the end. This is supplementary automation in a disconnected session, not interactive human UAT. See [interactive-uat-checklist.md](interactive-uat-checklist.md).
# Beam UAT report — independent end-user tester

Build/commit: `C:\code\Beam\artifacts\uat-build\Beam.exe` — Release, self-contained single-file x64, 202,879,129 bytes, written 2026-12-11 10:17:14. SHA-256 first 16 chars: **2192306C54FCC7E2**. FileVersion 0.1.0.0, ProductVersion `0.1.0+05c03337343c5602806a6d60870819fade2c485b` (commit 05c0333 + uncommitted Settings/History work as stated by the orchestrator). Note: repository HEAD moved to 69e6f10 while testing was in progress. That commit is not the build under test.

Milestone and requirements: settings, history, about, lifecycle and single-instance parts of M1/M4/M5 (CAP-05, CAP-07, UX-03, UX-04, UX-05, HIS-02, HIS-03, HIS-04, HIS-07, SEC-01, SEC-02, EXP-03/04 configuration only). Capture, annotation and export journeys (M1–M3) are in scope for the product but could not be observed (see BLOCKED).

Environment and tools:
- Windows 11 Pro 10.0.26200, AMD64, Hyper-V VM, one virtual display (Microsoft Hyper-V Video, 1024×768), AppliedDPI 96. Time zone UTC. Network available: the GitHub API was reachable, and `wouterplanet/Beam` has no releases (`/releases` returns `[]`).
- The RDP session (ID 2) was **disconnected**, so there was no input desktop. Screen capture, SendInput, mouse and keyboard did not work.
- All interaction used **UI Automation patterns** (Invoke, Toggle, SelectionItem, ExpandCollapse, Value, RangeValue, Window, SetFocus) from PowerShell 7.7.1. This drove the real application windows, but no real mouse or keyboard was used, so it counts as supplementary automation and not full human-equivalent UAT. Clipboard contents were checked with `System.Windows.Forms.Clipboard` in an STA PowerShell.
- Each scenario used its own isolated profile (`BEAM_PROFILE_ROOT`) under `C:\code\Beam\artifacts\uat-tester\p*`. The profiles are kept as evidence. Helper scripts are in `artifacts\uat-tester\scripts\` (`uia-lib.ps1`, `seed-history.ps1`). Only synthetic PNGs (solid colours and rectangles) were used.
- I did not read product source code (`src\**`).

**Verdict: REJECT.** Eleven minor defects were observed through the UI (no critical or major ones). In addition, all capture, overlay, annotation, hotkey-press and paste journeys are **BLOCKED** by the disconnected session. The build cannot be ACCEPTed even after the minor defects are fixed until those journeys are observed on an interactive desktop.

## Results

### 1. Start/exit lifecycle (CAP-05, CAP-07)
| Scenario / requirement | Expected | Observed | Result | Evidence |
|---|---|---|---|---|
| 1a `--background` start | Process stays alive in the tray with no window | pid 17240 alive with 0 top-level windows; WS 80.8 MB at +3 s | PASS | p1 log: `[INF] Beam: Beam 0.1.0 starting (X64, portable: True)`, `[INF] AppRuntime: Started in the background` |
| 1b Second plain launch (CAP-07) | Existing instance is activated; no second process | Launcher exit=0 in 164 ms; still only pid 17240; the running instance opened the `Beam Settings` window | PASS | log `Forwarded 1 argument(s) to the running instance: True` |
| 1c Second `--background` launch | No second process | Launcher exit=0 in 121 ms; only pid 17240 | PASS | same log line |
| 1d Burst of 6 concurrent launches (3× `--settings`, 2× `--history`, 1× `--about`) | One process; one window of each type | All 6 launchers exit=0; one Beam process (13572); windows: `About Beam`, `Beam History`, `Beam Settings` (one each). `--frobnicate` and plain launches did not crash or add windows | PASS | p8 log has 6 `Forwarded` lines within 100 ms |
| 1e `--exit` | Clean shutdown | Launcher exit=0 (172–213 ms); main process exited (234 ms end-to-end in p9; exit code 0 in p10); the tray icon disappeared from the overflow area | PASS | p9: `Main exited=True after 234ms`; overflow list after exit no longer contains `Beam` |
| 1f `--exit` with no instance running | No error, no process left | exit=0 in 112 ms; no Beam process | PASS | — |
| 1g Tray icon present (CAP-05) | Icon in the notification area | UIA `Button " Beam"` found in `System tray overflow window.` (TopLevelWindowForOverflowXamlIsland) while running, and gone after exit | PASS (presence only) | Overflow icons: ` Beam \| Podman Desktop … \| Copilot \| Windows Security …` |
| 1h Tray left-click / right-click menu | Capture starts / menu opens | Not exercised: needs real mouse, and a left-click starts a capture | BLOCKED | — |
| 1i Log check | No errors in normal lifecycle | p1, p2, p8, p9 logs: no WRN/ERR lines | PASS | Observation: no "stopping/exited" line is logged on shutdown |

### 2. About window (UX-05)
| Scenario / requirement | Expected | Observed | Result | Evidence |
|---|---|---|---|---|
| 2a Content | Logo, version, credit, copyright | `Image "Beam logo"`, `Text "Version 0.1.0"`, `Text "A tool by Wouter Planet"`, `Text "Copyright © Wouter Planet"`, `Button "https://github.com/wouterplanet/Beam"` (help `Website`) | PASS (UIA presence) | p2 UIA dump |
| 2b Logo matches approved asset | Approved logo is rendered | Pixels cannot be captured | BLOCKED | — |
| 2c Third-party notices expander | Expands and lists notices | The expander expands (`expand=Expanded`, header `toggle=On`), but the only content is `Text "Third-party notices are not available in this build."` | **FAIL** (D-01) | p2 UIA dump |
| 2d Check for updates | Status updates; no crash | The status changed from `Updates have not been checked yet.` to `Checking for updates…` with the button disabled, then to `Beam is up to date.` (about 2.6 s) with the button enabled again. Process alive | PASS | No releases exist upstream, so "up to date" is consistent |
| 2e Single About window | `--about` twice gives one window | 1 `About Beam` window | PASS | — |
| 2f Close via WindowPattern | Window closes; app keeps running | 0 windows; pid alive | PASS | — |
| 2g Website link | Opens browser | Not invoked (would launch an external browser) | NOT TESTED | — |

### 3. Settings window (UX-03, UX-04, UX-06)
| Scenario / requirement | Expected | Observed | Result | Evidence |
|---|---|---|---|---|
| 3a Six sections reachable | Every section opens | `List "Settings sections"` contains `General`, `Shortcuts`, `Saving and history`, `Watermark`, `Cloud sharing`, `Privacy`. Each was selected with SelectionItemPattern and its page content was dumped | PASS | p3 dumps |
| 3b `--settings <section>` | Opens the requested section in the single window | general→General, hotkeys→Shortcuts, saving→Saving and history, watermark→Watermark, cloud→Cloud sharing, privacy→Privacy, `bogus`→General. Always 1 Settings window | PASS | — |
| 3c Theme Dark and back (auto-apply) | Change is persisted immediately | Options `Use Windows setting \| Light \| Dark`. Dark gave `"theme": "Dark"` in settings.json; switching back gave `"theme": "System"` | PASS | p3 settings.json |
| 3d Theme visually applied | Dark theme is rendered | Pixel inspection not possible | BLOCKED | — |
| 3e Default capture mode | Persisted | Options `Region \| Window \| Monitor \| Freeform \| Element`. Window gave `"defaultCaptureMode": "Window"` | PASS | — |
| 3f Show notifications toggle | Persisted | Toggled On→Off; `"showNotifications": false` | PASS | — |
| 3g History limit, valid value | Persisted | 50 gave `"historyMaxCount": 50`. The +/− spinners step by 10 (75→65, 10→20) | PASS | — |
| 3h History limit, invalid values | A visible validation message, or a consistent correction | No validation message for any invalid value; only the static hint `Between 10 and 10000 screenshots…` is shown. 5→10 and 20000→10000 are clamped (the box corrects itself after focus loss). `abc` silently reverts to the last value. **Empty: the box stays blank while settings.json keeps 20, and it stays blank after navigating away and back** | **FAIL** (D-02) | Values: `Typed '' then focus away: box='' json=20`; `Typed 'abc' … box='20' json=20` |
| 3i Watermark text, colour, size, opacity, position | Persisted; live preview | Text `UAT synthetic watermark`, Blue swatch then `#00AA00` → `"color": "#FF00AA00"`, font size 32 (999 is clamped to 200), opacity slider 35 → `"opacity": 0.35` and label `35%`, position `Top left` → `"position": "TopLeft"`. Preview text updated. An invalid colour shows `Enter a color as #RRGGBB or #AARRGGBB.` and is not persisted | PASS | p3 settings-before-restart.json |
| 3j Persistence across restart | Values survive `--exit` and restart | After restart: theme `Dark`, mode `Window`, notifications `Off`, history `50`, watermark text/colour/32/35/`Top left` all restored. settings.json is byte-identical to the pre-restart snapshot | PASS | `settings.json unchanged by restart: True` |
| 3k Reset to defaults, Cancel | Confirmation dialog; Cancel keeps values | Dialog `Window "Reset settings?"` with text `All settings, including shortcuts, will return to their defaults. Your history and the cloud keys stored in Windows Credential Manager are kept.` and buttons `Reset` / `Cancel`. Cancel: dialog closed and settings unchanged. Closing the dialog via its title bar also cancels | PASS | — |
| 3l Reset to defaults, confirm | Defaults restored in the file and the UI | json: theme System, Region, 500, notifications true, hotkeys restored, watermark defaults. UI: `Use Windows setting`, `Region`, `On`, `500`, watermark `''`/`#FFFFFFFF`/60/`Bottom right` | PASS | p3 Roaming\settings.json |
| 3m Save-folder validation (exploratory) | Invalid paths rejected | A relative path is rejected (`Enter a full folder path, for example C:\Users\you\Pictures\Beam.`), but `C:\bad<>\|name` is **accepted and persisted** | **FAIL** (D-03) | p4 settings-with-invalid-savefolder.json: `"saveFolder": "C:\\bad<>\|name"` |
| 3n Corrupt settings.json (exploratory) | Recovers | Defaults are used; backup `settings.json.corrupt-20261211104035` is created; log `[ERR] JsonSettingsStore: Settings file is corrupt; using defaults and keeping a backup`; no crash | PASS | p10 |
| 3o Startup / desktop-shortcut toggles | — | `Start Beam when I sign in to Windows` = Off and `Show a capture shortcut on the desktop` = Off by default. Not toggled, to avoid changing the host | NOT TESTED (host change avoided) | — |
| 3p Translation-ready (UX-04) | — | All UI is English; translatability cannot be judged from the UI | N/A | — |

### 4. Shortcuts section (CAP-04, UX-03 conflict detection)
| Scenario / requirement | Expected | Observed | Result | Evidence |
|---|---|---|---|---|
| 4a Rows show hotkey and status | Each action shows its hotkey and registration state | Capture region `PrintScreen` `Active`; Capture window `Alt+PrintScreen` `Active`; Capture monitor `Ctrl+PrintScreen` `Active`; Capture freeform / element `Not assigned` (Clear disabled). Each row has `Change the shortcut for …` and `Clear the shortcut for …` buttons | PASS | p3 dump |
| 4b PrintScreen ownership guidance | Conflict or guidance shown if Windows owns PrtScn | Shown as `Active` and no guidance is displayed. `HKCU\Control Panel\Keyboard\PrintScreenKeyForSnippingEnabled` is not set (read only). Whether a real PrtScn press reaches Beam rather than Snipping Tool cannot be tested | BLOCKED | See UX-4 |
| 4c Conflict detection | Unavailable state with guidance | A tester process registered Ctrl+PrintScreen (`RegisterHotKey … True`) before Beam started. The row then showed `Unavailable: another app or Windows uses this shortcut` and `Another app already uses this shortcut. Choose a different shortcut or close the other app.` | PASS | p4 log `[WAR] Win32HotkeyService: Hotkey Ctrl+PrintScreen for CaptureMonitor could not be registered (error 1409)` |
| 4d Recovery after the other app releases the key | Following the guidance ("close the other app") fixes it | After the holder released the key, the status stayed `Unavailable…` after navigating away and back and after closing and reopening Settings. It only became `Active` after Clear followed by Reset to defaults | **FAIL** (D-04) | p4 |
| 4e Clear one row | Status and json update | Clearing Capture monitor gave `Not assigned` (Clear disabled) and `"captureMonitor": null` | PASS | — |
| 4f Change (record) shortcut | Recording state | Invoking Change shows `Press the new shortcut…` and `Press the keys now. Esc cancels, Backspace removes the shortcut.`; navigating away cancels it. Recording itself needs key presses | PASS (UI state) / BLOCKED (recording) | — |
| 4g Restore with Reset to defaults | Hotkeys restored | `Ctrl+PrintScreen` `Active` again | PASS | — |

### 5. Cloud section (EXP-03, EXP-04, SEC-01)
| Scenario / requirement | Expected | Observed | Result | Evidence |
|---|---|---|---|---|
| 5a Provider choices | Off, R2 and gateway | `Off (local only) \| Cloudflare R2 (direct) \| Upload gateway (HTTPS)`. Default Off: `Cloud sharing is off. Screenshots stay on this PC.` | PASS | — |
| 5b Fields | R2 and gateway fields present | R2: Account ID, Bucket, Access key ID, Secret access key (Save key / Remove), Public base URL, Link expiry (days, max 7), Maximum uploads per minute, Status, Test connection. Gateway: Gateway URL, Gateway API key (Save key / Remove), Maximum uploads per minute, Status, Test connection | PASS | p3 dump |
| 5c http:// gateway URL | Rejected with a message | `http://gateway.example.invalid/upload` showed `Enter a complete https:// address.` and `gatewayUrl` stayed `""`. An http:// R2 Public base URL is rejected the same way | PASS | — |
| 5d Readiness without credentials | Graceful | `Test connection` is disabled; status `Not ready yet. Still needed: Gateway URL, Gateway API key.` | PASS | — |
| 5e Dummy key handling (SEC-01) | Key goes to Credential Manager, never to files | Typed `dummy-key-for-test`, then Save key: Credential Manager gained `LegacyGeneric:target=Beam:GatewayApiKey`, the field cleared, hint `Stored securely. Enter a new key to replace it.` Remove deleted the target (0 Beam targets afterwards). A search of every file in every UAT profile (settings, logs, history) for the dummy string found **0 hits**; `%LOCALAPPDATA%\Beam` and `%APPDATA%\Beam` do not exist; no hits in recent `%TEMP%` files | PASS | Note: the unsaved key is readable through UIA; see D-05 |
| 5f Test connection fails gracefully | Error message, no crash | Gateway `https://gateway.example.invalid/upload` with the dummy key: `Network error. Check your connection and try again.` within about 2.8 s; button re-enabled; process alive | PASS | p3 log `[WAR] SettingsViewModel: Cloud connection test failed: CloudException` |
| 5g Status text in gateway mode | Accurate | Status says `The link expires after 0 day(s) and is rate limited by your upload gateway.`, which contradicts `Its link policy and retention are decided by the gateway.` | **FAIL** (D-06) | p3 dump |
| 5h R2 Account ID format | Hint says 32 characters | `abc` is accepted and persisted (`"r2AccountId":"abc"`) and is not listed as "still needed" | Observation (UX-3) | — |
| 5i R2 test connection / real upload | — | Not attempted; it would contact Cloudflare | NOT TESTED (safety) | — |

### 6. Privacy section (SEC-02)
| Scenario / requirement | Expected | Observed | Result | Evidence |
|---|---|---|---|---|
| 6a Crash reporting default | Off | `CheckBox "Offer to send crash reports" toggle=Off`; json `crashReportingEnabled: false`; endpoint field disabled while Off | PASS | — |
| 6b Endpoint validation | HTTPS only | With reporting enabled, `http://reports.example.invalid` showed `Enter a complete https:// address.` and was not persisted. Toggled back Off | PASS | — |
| 6c Review reports | — | `No crash reports are waiting.`; `Review reports…` disabled | PASS | — |
| 6d Open logs folder | Button exists | `Button "Open logs folder"` (Invoke). Not invoked: Explorer windows belong to the shell process, which the tester did not start | PASS (exists) / NOT TESTED (invoke) | — |

### 7. History window (HIS-02, HIS-03, HIS-04, HIS-07)
| Scenario / requirement | Expected | Observed | Result | Evidence |
|---|---|---|---|---|
| 7a Index rebuilt from 3 seeded PNGs (no index.json) | Newest first, with dimensions and time | `3 screenshot(s)`: `12/10/2026 9:42 AM · 800 × 450 · 4 KB`, `12/9/2026 12:00 PM · 640 × 360 · 3 KB`, `12/8/2026 8:15 AM · 400 × 300 · 2 KB`. Each entry has `Copy image`, `Edit again`, `Open file location`, `Delete from history`, `Upload` | PASS | p7 dump. Accessible names: see D-07 |
| 7b Copy image | Clipboard holds the exact image | Status `Image copied to the clipboard.` Clipboard formats `PNG, Format17, DeviceIndependentBitmap, System.Drawing.Bitmap, Bitmap`; image **800×450**; pixel(10,10)=`ff4169e1` (RoyalBlue background), (150,100)=`ffffa500` (orange rect), (450,250)=`ff000000` (black rect), all matching the seeded file. A second entry copied as **640×360** | PASS | Pasting into another app: BLOCKED |
| 7c Delete, Cancel | Nothing deleted | Dialog `Delete from history?` / `Remove the screenshot from 12/8/2026 8:15 AM from the history? Copies you saved elsewhere are kept.` / `Delete` `Cancel`. Cancel kept 3 files | PASS | — |
| 7d Delete, confirm | File removed and count updated | `Screenshot_2026-12-08_081500.png` removed from disk; `2 screenshot(s)`; status `Screenshot deleted from history.`; index.json written with 2 entries | PASS | p7 index-before-corruption.json |
| 7e Open file location | Present | Present on every entry (help `Show the file in File Explorer`). Not invoked (Explorer) | PASS (exists) | — |
| 7f Upload with cloud Off | Graceful | Dialog `Cloud upload not configured` / `Open settings` `Cancel`; `Open settings` opened Settings on `Cloud sharing` | PASS | No upload was performed |
| 7g Corrupt index.json | Recovers | Garbage index: entries rebuilt from PNGs (2), corrupt file kept as `index.json.corrupt-20261211103359`, log `[ERR] JsonHistoryStore: History index is corrupt; rebuilding from image files`. Copy afterwards gave a **320×200** clipboard image | PASS | p7 History folder and log |
| 7h Empty state | Helpful text | `0 screenshot(s)`, `No screenshots yet`, `Screenshots you copy, save or upload appear here so you can copy, edit or share them again.` Seen on a fresh profile and after deleting every entry | PASS | p3, p7 |
| 7i 30-day retention (exploratory, HIS-02) | Entries older than 30 days removed | Seeded 2026-10-01, 2026-11-01 and 2026-12-10 files. At startup the two old ones were removed from disk and from the list (`1 screenshot(s)`). Log `[INF] HistoryService: History cleanup removed 2 entries` | PASS | p7b. The cleanup notification (EXP-07) is not observable: BLOCKED |
| 7j File deleted outside Beam, then Refresh (exploratory) | Entry dropped, or a clear error when used | After the PNG was deleted externally, Refresh still lists `12/9/2026 12:00 PM 640 × 360`. `Copy image` on it does nothing: no status message, no dialog, no log line, clipboard unchanged (sentinel text kept). A PNG added externally is not picked up by Refresh (index-based; acceptable) | **FAIL** (D-08) | p7 |
| 7k Open from Settings | Opens History | `Open history` (Saving section) opened the `Beam History` window | PASS | — |
| 7l Edit again, right-click menu, Enter/Ctrl+C/Del keys | — | Needs the editor overlay, a mouse or a keyboard | BLOCKED | — |

### 8. Single instance and robustness
| Scenario / requirement | Expected | Observed | Result | Evidence |
|---|---|---|---|---|
| 8a `--settings` twice | One Settings window | 1 window after 7 `--settings` invocations and after the concurrent burst | PASS | — |
| 8b Close windows via WindowPattern | Windows close; Beam stays in the tray | Settings, History and About closed; 0 windows; process alive 3 s later; `--exit` still works | PASS | — |
| 8c Modal dialog closed via title bar | Equivalent to Cancel | Reset dialog closed and no settings.json was created | PASS | p8 |
| 8d Resource note (informational, not a benchmark) | — | After opening and closing all three windows: WS 170.6 MB, private 97 MB, 35 threads, 624 handles. At start in the background: WS 80.8 MB | Info | Refer to performance-review; the target is ≤50 MB idle |

### 9. BLOCKED: requires an interactive desktop
| Scenario | Reason |
|---|---|
| PrintScreen / Alt+PrtScn / Ctrl+PrtScn hotkey presses; frozen overlay; Beam UI absent from the capture (CAP-01–04, CAP-06) | No input desktop: synthetic keys and BitBlt fail |
| Region drag in all directions, edges, tiny regions, move/resize, selection dimensions | Needs a real mouse and pixel inspection |
| Window, monitor, UI-element, freeform and delayed capture; fallback (CAP-01, CAP-03, CAP-08) | Same as above |
| Inline annotation toolbar, shapes, colours, thickness, blur/pixelate/redact, undo/redo, zoom/crop, Shift constraint (EDT-01–05, EDT-07) | Needs overlay rendering and mouse input |
| Watermark rendered on a real export (EDT-06) | Needs a capture |
| Copy from the overlay and paste into Paint; save PNG; native share; upload preview (EXP-01, EXP-02, EXP-04) | Needs a capture and a target application |
| Paste of a history copy into another application | Needs input into another app (clipboard contents were verified directly, see 7b) |
| Notifications / toasts (EXP-07) and theme rendering (UX-02) | Pixel inspection |
| Tray icon click and context menu; tooltips | Needs a mouse |
| Multi-monitor, mixed DPI, portrait, ARM64, installer/winget/uninstall | Single 1024×768 VM display, x64 only; not in this build's scope |

## Defects
All defects were observed on build 2192306C54FCC7E2 (Windows 11 26200 x64 VM, disconnected RDP session, UIA-driven, isolated `BEAM_PROFILE_ROOT`). Unless stated otherwise, the prerequisite is `Beam.exe --background` running with a fresh profile. Frequency is 1/1 unless noted.

**D-01 — Minor (release/compliance risk): the Release build shows no third-party notices.**
Steps: 1) `Beam.exe --about`. 2) Expand "Third-party notices".
Expected: the third-party license notices are listed (the repository contains THIRD-PARTY-NOTICES.md).
Actual: `Third-party notices are not available in this build.`
Evidence: p2 UIA dump. Workaround: none in the app.

**D-02 — Minor: the history limit field gives no validation feedback, and a blank field hides the value in effect.**
Steps: 1) `--settings saving`. 2) Clear "Screenshots to keep in history" (empty) and move focus away. 3) Navigate to General and back.
Expected: a validation message, or the field reverts to the effective value.
Actual: the field stays blank while settings.json keeps the previous value (20). Out-of-range values (5, 20000) are silently clamped and `abc` silently reverts; none of them shows a message. The colour and URL fields do show messages, so the behaviour is inconsistent.
Evidence: `Typed '' then focus away: box='' json=20`. Frequency 2/2.

**D-03 — Minor: the save folder accepts a path with illegal characters.**
Steps: 1) `--settings saving`. 2) Set "Save screenshots to" to `C:\bad<>|name` and move focus away.
Expected: rejected with a message, as relative paths are.
Actual: no message, and `"saveFolder": "C:\\bad<>|name"` is persisted. What happens on a later save was not tested (it needs a capture).
Evidence: p4 `settings-with-invalid-savefolder.json`. Workaround: Reset to defaults or correct the field.

**D-04 — Minor: the hotkey "Unavailable" status is never re-checked after the conflicting app releases the key.**
Steps: 1) Another process registers Ctrl+PrintScreen. 2) Start Beam and open `--settings hotkeys`; Capture monitor shows `Unavailable…`. 3) Close or unregister the other process. 4) Navigate away and back, or close and reopen Settings.
Expected: per the shown guidance ("…or close the other app"), the shortcut becomes Active, or a retry option is offered.
Actual: it stays `Unavailable` until the user clears the shortcut and resets, reassigns it, or restarts Beam.
Evidence: p4 dumps and log (error 1409 at start, no re-registration later). Workaround: Clear, then Reset to defaults; or restart Beam.

**D-05 — Minor (security hardening): secret key fields are not exposed as password fields, and their contents can be read through UI Automation.**
Steps: 1) `--settings cloud`, choose Upload gateway (or R2). 2) Type into "Gateway API key" or "Secret access key". 3) Read the field with UIA ValuePattern.
Expected: `IsPassword=True`, and the value is not readable by accessibility clients (standard password-box behaviour).
Actual: `IsPassword=False`, and ValuePattern returns `dummy-key-for-test` until Save key is pressed. Whether the text is visually masked could not be checked (BLOCKED).
Evidence: p3 output `Key field read back via UIA ValuePattern: 'dummy-key-for-test'`.

**D-06 — Minor: the gateway status text says links expire after "0 day(s)".**
Steps: 1) `--settings cloud`, choose Upload gateway. 2) Enter an https URL and save a dummy key.
Expected: no expiry claim, or the gateway's policy, matching the help text "retention is decided by the gateway".
Actual: `The link expires after 0 day(s) and is rate limited by your upload gateway.`
Evidence: p3 dump.

**D-07 — Minor (accessibility): history entries and number spinners expose internal type names as accessible names.**
Steps: open `--history` (with entries) or `--settings saving`/`watermark`/`cloud` and inspect with Narrator or any UIA tool.
Expected: meaningful names, for example "Screenshot 12/10/2026 9:42 AM, 800 × 450".
Actual: every history entry is `ListItem "Beam.UI.ViewModels.HistoryItemViewModel"` and thumbnails are `Image ""`. NumericUpDown buttons are named `Button "Avalonia.Controls.PathIcon"` and their text boxes `Edit ""` (history limit, font size, link expiry, uploads per minute). The swatch list and slider thumb have empty names. Invoking the decrease button at the minimum value throws through UIA even though it reports IsEnabled=True.
Evidence: p3 and p7 dumps.

**D-08 — Minor: a history entry whose file was removed outside Beam stays listed, and Copy on it fails silently.**
Steps: 1) With entries listed, delete one entry's PNG in `<profile>\Local\History` outside Beam. 2) Press Refresh. 3) Press "Copy image" on that entry.
Expected: the entry is dropped on Refresh, or Copy shows an error such as "File not found".
Actual: the entry is still listed (`2 screenshot(s)`). Copy gives no status, no dialog and no log line, and the clipboard is unchanged, so the user may believe it was copied.
Evidence: p7 output (status polled every 200 ms showed no message). Workaround: delete the stale entry.

## User experience (subjective unless measured)
- UX-1 (positive): Feedback is clear and immediate: "Image copied to the clipboard.", "Screenshot deleted from history.", delete and reset confirmations name what is kept. Cloud and privacy copy explains HTTPS, no automatic upload and Credential Manager storage. The empty state is friendly.
- UX-2: A plain second launch opens Settings. This is reasonable activation behaviour, but users who double-click Beam expecting a capture may be surprised (subjective).
- UX-3: The R2 Account ID hint says "32-character account ID", but any value is accepted, so typos surface only at Test connection.
- UX-4: PrintScreen shows "Active" with no hint about the Windows "Use the Print screen key to open screen capture" setting. Whether PrtScn reaches Beam on this host is unverified (BLOCKED). Consider guidance text when Windows may intercept the key.
- UX-5: The Privacy text says "Nothing leaves this PC unless you upload a screenshot or choose to send a crash report", but automatic update checks (default On) contact GitHub. General does disclose this; Privacy could mention it too.
- UX-6: "Remove" for a stored key deletes it from Credential Manager with no confirmation. The Credential Manager target `Beam:GatewayApiKey` is shared across profiles and portable copies (not isolated by the profile root).
- UX-7: Nothing is logged when Beam exits, so logs cannot show a clean shutdown.
- UX-8: History list is newest first, with date, dimensions and size, and actions on every row. It took one action to copy an image (measured only as UIA invoke → status within 2 s; no human timing).
- UX-9: Watermark preview updates live. The "800 × 450 preview" note is helpful.

## Coverage and handoff
- **Method:** real Beam windows were driven through UI Automation patterns (programmatic, no real mouse or keyboard) in a disconnected RDP session. This is supplementary automation, not human-equivalent UAT. Clipboard contents were verified directly. No pixels were inspected.
- **Covered:** lifecycle, single instance, tray presence, About, all six Settings sections (auto-apply, validation, persistence, restart, reset), hotkey status and conflict detection via a real competing RegisterHotKey, cloud field validation and Credential Manager handling with a dummy key, privacy defaults, the History list/copy/delete/upload-not-configured/empty state, corrupt index and settings recovery, 30-day retention, and robustness against concurrent launches.
- **NOT TESTED (deliberate):** Start-with-Windows and desktop-shortcut toggles (host change); Open logs folder, Open folder, Browse…, Open file location and Website invocations (shell/browser windows not owned by the tester); R2 test connection and any upload (external service); Edit again (opens the editor overlay).
- **BLOCKED:** everything in section 9: all capture, overlay, annotation and export journeys; hotkey presses; tray click and menu; paste into other apps; notifications; theme rendering; multi-monitor/DPI; ARM64; installer.
- **Required fixes before retest:** D-01 through D-08 (all minor; the owner decides whether D-01 blocks release).
- **Next retest:** on an **interactive** Windows 11 desktop (connected console or RDP), run the M1–M3 capture journeys end to end, including paste into Paint and pixel checks, plus a regression of sections 3, 4 and 7 on the fixed build. Use x64 and ARM64 separately, and a multi-monitor/mixed-DPI setup if available.
- **Cleanup:** every Beam process started by the tester was stopped with `--exit` (final `Get-Process -Name Beam` was empty). The dummy credential was removed (0 Beam targets in `cmdkey /list`), and the temporary Ctrl+PrintScreen registration was released. The scratch profiles p1–p10 are kept under `C:\code\Beam\artifacts\uat-tester\` as evidence. No repository files were modified.

## Retest after fixes
_Build: commit 417d2ed, published `Beam-0.1.0-win-x64-portable.zip` (SHA256 `330CECB3…A882D`). Method: UI Automation only, isolated `BEAM_PROFILE_ROOT` profiles, the same synthetic PNGs and a real competing `RegisterHotKey` holder process. Run by the implementing agent; not repeated by an independent tester._

| Defect | Result | Evidence |
|---|---|---|
| D-01 | **Fixed (PASS)** | After expanding "Third-party notices", About exposes the notices file plus the full text of `ANGLE-LICENSE.txt`, `Apache-2.0.txt` ("Version 2.0, January 2004"), `Interop.UIAutomationClient-LICENSE.txt` and `SkiaSharp-THIRD-PARTY-NOTICES.txt`. The expander now has the accessible name "Third-party notices". |
| D-02 | **Fixed (PASS)** | With focus in the history-limit box, "" and "5" both show `Enter a whole number from 10 to 10000. Beam keeps the last valid limit until then.` When focus leaves, the box shows `500` again and the message clears. |
| D-03 | **Fixed (PASS)** | `C:\bad<>\|name` shows `Folder names can't contain any of these characters: < > : " \| ? *`. No settings file was written. |
| D-04 | **Fixed (PASS)** | Holder registered Ctrl+PrintScreen (`held=True`). Capture monitor showed one `Unavailable…` row with a "Try the shortcut for … again" button. After the holder exited and Shortcuts was reopened, no row was Unavailable. |
| D-05 | **Fixed (PASS), with a residual gap** | The UIA ValuePattern returns `''` after typing a dummy key, and the box is masked. `IsPassword` is still `False`, because Avalonia 11.3 cannot report password fields to UI Automation. |
| D-06 | **Fixed (PASS)** | Gateway mode with a stored dummy key: `Links and retention follow your upload gateway's policy, which also rate limits uploads.` The upload dialog now says the gateway decides the link lifetime (unit test). The dummy credential was removed afterwards; 0 `Beam:` credentials remained. |
| D-07 | **Fixed (PASS)** | History entries are named `Screenshot from 12/10/2026 9:42 AM, 800 × 450 · 4 KB` (and similar); 3 thumbnails are named `Screenshot preview`. Number boxes have Increase/Decrease buttons and named edit boxes. `Preset colors` is present. No type-named elements; 0 unnamed edit boxes on Watermark. |
| D-08 | **Fixed (PASS)** | After one seeded PNG was deleted outside Beam, Refresh lists 2 entries (`2 screenshot(s)`) and logs `[WAR] HistoryViewModel: 1 history entries are not shown because their image files no longer exist`. |
| UX-5 | **Fixed (PASS)** | The Privacy text names the automatic GitHub update check and says where to turn it off. |
| UX-7 | **Fixed (PASS)** | The log ends with `[INF] AppRuntime: Beam exiting`. |

Open after retest:
- `IsPassword` cannot be set (framework limitation).
- Invoking Decrease through UIA at the minimum value throws inside Avalonia's automation peer. Mouse use is unaffected.
- An entry whose file vanished stays in `index.json` until the next start, which removes it.
- UX-2 (a plain second launch opens Settings) and UX-6 (credential target shared across profiles; Remove has no confirmation) are design notes kept as known limitations.
- Every capture, overlay, hotkey-press, paste, notification, theme and multi-monitor scenario remains **BLOCKED** until an interactive desktop is available.
