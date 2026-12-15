# 33: Previewing a Blazor MAUI Hybrid app, on an emulator, with no app store

**Status:** **pulled from the roadmap (Kurt, 2026-12-15), unscheduled.** Drafted 2026-12-09, not grilled, not started. **Branch:** `feature/33-maui-previews`.
**Depends on:** 32 (run order to settle in the grill: before or after the first MAUI epic's features). Proven on the
local board.

## Why

The templates scaffold `ui: blazor-maui` (`aspire-addon add ui-blazor --web true --maui true`), and the factory
accepts it, but a job's preview proves only the web half: the deploy applies the Blazor web host to a `j<NNN>`
preview, and the approver, smoke and SRE stage read that. The MAUI app is built and unit-tested in the gate, and
nothing runs it. Kurt plans a Blazor MAUI Hybrid epic (2026-12-09) and wants its previews to show the native app too,
on an emulator, and to skip the app stores entirely (sideloaded builds only). The canary has no `blazor-maui` case
yet, so the epic's bootstrap is also the first real run of that scaffold.

## Scope (to settle in the grill)

- **Which platforms.** This machine has the `maui-windows` workload only. Windows desktop is the cheap first target;
  Android needs the Android workload, SDK and an emulator (Hyper-V / WHPX here, or KVM on a Linux runner). iOS needs
  a Mac and Apple signing, so it is out unless the grill says otherwise.
- **Where the emulator runs.** On this machine, beside the local board (free, Windows only, one at a time), or on a
  GitHub-hosted runner in the target's deploy workflow (Actions minutes, Linux + KVM for Android). The cloud board's
  Linux runner cannot build the Windows head.
- **What a preview is for the native app.** A sideloadable artifact per job (an unpackaged Windows build or a
  self-signed MSIX, an `.apk`), attached to the job's PR or the preview, pointed at the job's `j<NNN>` API; and a
  scripted run on the emulator: launch, sign in against the previews' External tenant, read one page, screenshots.
- **Who checks it.** The approver and the SRE stage read the native run's screenshots and log, as they read the web
  preview's; the telemetry proof (step 7b) may need a native read too (the app's requests carry the trace).
- **No stores.** Nothing publishes to the Microsoft Store, Google Play or the App Store; signing is self-signed or
  none. Settle how a human installs the artifact (Windows Developer Mode for an MSIX, `adb install` for an `.apk`).
- **The canary.** A `blazor-maui` scaffold case, so template changes are proven before a MAUI job runs.
- **Contract first:** "Deploy" (a native preview step), the deploy workflow's outputs, and the approver's inputs.
