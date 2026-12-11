# Beam interactive UAT checklist

Use this checklist when an interactive Windows 11 desktop is available: a physical console or a connected RDP session. It covers every scenario that automated tests and UI Automation probes cannot observe, because they need real keyboard and mouse input, screen capture or the clipboard. It follows the scenario catalog in [.agents/skills/tester/references/scenarios.md](../../.agents/skills/tester/references/scenarios.md), and results should be written up with [the report template](../../.agents/skills/tester/references/report.md).

Record PASS, FAIL or BLOCKED per row. Never mark a row PASS without observing the behaviour.

## Setup

1. Build or download the portable package:

   ```powershell
   .\tools\Publish-Beam.ps1 -Runtime win-x64
   ```

   For ARM64, run the win-arm64 package on ARM64 hardware.
2. Use a disposable profile and start Beam:

   ```powershell
   $env:BEAM_PROFILE_ROOT = "$env:TEMP\beam-uat"
   .\artifacts\publish\win-x64\Beam.exe
   ```

3. Show only synthetic, non-sensitive content on screen, for example Paint with coloured shapes or a test-pattern web page.
4. To let Beam own Print Screen, turn off *Settings → Accessibility → Keyboard → Use the Print screen key to open screen capture* in Windows. Restore the setting afterwards.
5. Keep `<profile>\Local\Logs\beam-*.log` open. It contains `Capture overlay shown: freeze X ms, total Y ms` lines for latency evidence.

## M1: core capture and clipboard

| # | Req | Steps | Expected |
|---|---|---|---|
| 1 | CAP-05 | Look in the notification area | Beam tray icon is present. Its menu lists capture modes, History, Settings, About and Exit |
| 2 | CAP-04, CAP-02 | Focus another app and press Print Screen | The desktop freezes immediately with a dimmed overlay. Beam's own UI is not in the frozen image |
| 3 | CAP-03, UX-02 | Drag rectangles in all four directions, including a 1×1 px rectangle and one at the screen edges | Selection dimensions are shown and the handles resize. Dragging inside the selection moves it |
| 4 | EXP-01, EXP-02, EDT-07 | Press Ctrl+C, paste into Paint | The pasted image matches the selection exactly, with no overlay, handles or toolbar. The overlay stays open |
| 5 | CAP-06 | Press Esc with no tool active | The overlay closes and the clipboard is not changed by the cancel |
| 6 | CAP-06 | Start a capture, then press the hotkey again | Beam asks before discarding the active capture |
| 7 | CAP-07 | With Beam running, launch `Beam.exe` again | No second instance starts, and the existing instance responds |
| 8 | perf | Do 30 region captures and read the log | Record the median and p95 of the `total` values (budget ≤100 ms warm) |

## M2: inline annotation

| # | Req | Steps | Expected |
|---|---|---|---|
| 9 | EDT-01, UX-01 | Inspect the toolbar against `assets/capture-reference.jpg` | It has the same tool order and layout. Placement adapts near screen edges |
| 10 | EDT-02, EDT-03 | Draw an arrow, rectangle and line in each colour (1–6) and thickness ([ and ]) | Colours and thicknesses match the palette |
| 11 | EDT-05 | Hold Shift while drawing a line and a rectangle | The line snaps to 45° and the rectangle becomes a square |
| 12 | EDT-04 | Move, resize and delete an annotation, then Ctrl+Z and Ctrl+Y | Undo and redo restore each step |
| 13 | EDT-02, EDT-07 | Blur, pixelate and redact over text, then copy and paste | Redacted areas are solid, and no original pixels are recoverable. Blur and pixelate are visibly applied |
| 14 | EDT-07 | Add a redaction, then a blur that overlaps it, then copy and paste | The redaction remains solid on top |
| 15 | EDT-05 | Zoom with Ctrl+Plus, Ctrl+Minus and Ctrl+0, then crop (C) | Zoom does not change the export resolution. Crop changes the exported area |
| 16 | EDT-05 | Close and reopen a capture | The last tool, colour and thickness are remembered |
| 17 | UX-02 | Hover over toolbar buttons, then right-click the selection | Tooltips show shortcuts, and the context menu offers the same actions |

## M3: advanced capture

| # | Req | Steps | Expected |
|---|---|---|---|
| 18 | CAP-01 | Use window capture (Alt+Print Screen) and press Enter on the highlighted window | The window bounds are captured exactly |
| 19 | CAP-01 | Use monitor capture (Ctrl+Print Screen) | The whole current monitor is selected |
| 20 | CAP-01, CAP-08 | Use element capture from the tray. Hover over controls in Explorer, then over a window without UI Automation support | Elements are highlighted. Unsupported windows fall back to manual selection |
| 21 | CAP-01 | Use freeform capture: draw a lasso, then copy and paste | The area outside the lasso is transparent |
| 22 | CAP-03 | Capture with a 3, 5 and 10 s delay (tray, mode toolbar or `--delay`) | The countdown runs, then the screen freezes at the end of the delay |
| 23 | CAP-02 | With multiple monitors or mixed DPI, drag a selection across monitors | The selection is seamless and the export has correct pixels (BLOCKED without hardware) |

## M4: local productivity

| # | Req | Steps | Expected |
|---|---|---|---|
| 24 | EXP-01, HIS-06 | Press Ctrl+S | A PNG named like `Screenshot_YYYY-MM-DD_HHMMSS.png` appears in the save folder with no dialog. Saving twice in one second adds a suffix |
| 25 | EXP-07 | Copy, then save | Native notifications appear |
| 26 | HIS-03, HIS-04 | Press Ctrl+H or use the history button | The compact history window opens and lists the captures. Copy, open location and delete work |
| 27 | HIS-05 | Re-annotate a history entry | It opens in the overlay with the flattened image and no old layers |
| 28 | EXP-01 | Press Ctrl+E | The Windows share sheet opens with the PNG |
| 29 | UX-03 | Change each setting: startup, hotkeys (set a conflicting one), save folder, history count, theme and watermark. Reset to defaults | The changes apply immediately, conflicts are flagged, and settings persist after a restart |
| 30 | EDT-06 | Enable the watermark and set its text, colour, size, opacity and position | The exported image has the watermark at the chosen position |
| 31 | UX-02 | Switch the theme between Light, Dark and System | All windows follow the theme |

## M5: cloud (authorized test bucket only)

| # | Req | Steps | Expected |
|---|---|---|---|
| 32 | EXP-03, SEC-01 | Configure a test R2 bucket and run Test connection | It succeeds, and the credentials appear in Credential Manager rather than in settings.json |
| 33 | EXP-04 | Press Ctrl+U, check the preview, and cancel | Nothing is uploaded |
| 34 | EXP-04, EXP-05 | Upload, then open the link in a private browser window | The image is shown without metadata. The link has been copied |
| 35 | EXP-04 | Disconnect the network and upload | A failure notification appears and manual retry works |
| 36 | HIS-04 | In history, copy the link, then delete it remotely | The link stops working |
| 37 | SEC-04 | Go offline and do a local capture, copy and save | Everything works without the network |

## M6: distribution

| # | Req | Steps | Expected |
|---|---|---|---|
| 38 | DST-01 | Run the installer per user, launch Beam from the Start menu, then uninstall | The app and Beam data are removed, and exported files are kept |
| 39 | DST-02 | After a GitHub release exists, run a build with a lower version (`Publish-Beam.ps1 -Version 0.0.1`) and use About → Check for updates | A notification appears and nothing is installed automatically. BLOCKED until a release is published |
| 40 | GEN-02 | Repeat rows 2–4, 13 and 24 on ARM64 hardware | Same results (BLOCKED without hardware) |
