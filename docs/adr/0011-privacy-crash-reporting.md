# ADR 0011: Privacy, logging and crash reporting

- Status: Accepted
- Date: 2026-12-11
- Scope: Telemetry, logs, crash reports, consent, network use

## Context

SEC-02..SEC-04 and BUILD-ALL.md: crash reporting is opt-in and off by default; reports must be sanitized and
previewed with consent and sent only to a configured endpoint; no automatic upload of screenshots; the local workflow
must not depend on the network.

## Decision

- **No telemetry.** The only network calls are: update checks (GitHub releases API, can be disabled), cloud uploads
  and deletions the user explicitly confirms, cloud "test connection", and crash report submission the user
  explicitly approves.
- **Logs:** local files in `%LocalAppData%\Beam\Logs`, 7 daily files, written asynchronously through a bounded
  channel. Code must not log secrets, signed URLs or image data.
- **Crash reports:** unhandled exceptions are logged and stored locally as sanitized `CrashReport`s (exception type,
  message and stack with user paths, e-mail addresses, URLs/query strings and long tokens redacted; app version, OS
  description and architecture). UI-thread exceptions are handled: the active capture is closed and Beam stays in
  the tray.
- **Consent:** only when crash reporting is enabled **and** an HTTPS endpoint is configured does Beam show each
  pending report (preview of the exact content) and send it after the user chooses *Send*; *Don't send* deletes it.
  No endpoint is configured by default, so nothing is ever sent out of the box.

## Consequences

- Crash diagnosis for end users relies on users sharing logs or opting in with their own endpoint.
- Privacy statements in Settings and README match this behaviour.
