# ADR 0009: Notifications, sharing and shell integration

- Status: Accepted
- Date: 2026-12-11
- Scope: Toasts, tray, share sheet, startup registration, desktop shortcut, app identity

## Context

EXP-07 requires notifications for completed actions, failures and history cleanup; EXP-02 native sharing; CAP-05
start with Windows and a desktop shortcut; the app ships unpackaged (portable ZIP and installer).

## Decision

- **App identity:** at startup Beam registers an AppUserModelID (`WouterPlanet.Beam`) under HKCU with display name
  and an icon file extracted to `%LocalAppData%\Beam`, which unpackaged apps need for toasts.
- **Toasts** via `ToastNotificationManager`; info/success toasts honour the "show notifications" setting, warnings
  and errors always show. While a capture overlay is open, quick confirmations (copied, saved) are shown as
  in-overlay toasts instead.
- **Tray icon** (Avalonia `TrayIcon` with native menu): capture modes, delayed capture, history, settings, about,
  exit.
- **Share:** `IDataTransferManagerInterop.ShowShareUIForWindow` with a transparent, capture-excluded owner window,
  sharing a temporary PNG (StorageFile). When sharing is unsupported the Share button is hidden.
- **Startup:** HKCU `Run` value `"<exe>" --background`, reconciled at startup (repairs moved portable EXEs).
- **Desktop shortcut:** `.lnk` via the Shell Link COM interface pointing at `--capture region`.

## Consequences

- No MSIX packaging required for V1; uninstall cleanup removes the AUMID, Run value and shortcut.
- If toast registration fails (policy), Beam still works and logs a warning.
