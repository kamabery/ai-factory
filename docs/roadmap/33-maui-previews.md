# 33: Previewing a Blazor MAUI Hybrid app, on an emulator and on a phone, with no app store

**Status:** **scheduled after 40 and before 35 (Kurt, 2026-12-24).** Drafted 2026-12-09, pulled 2026-12-15, not grilled, not started. **Branch:** `feature/33-maui-previews`.
**Depends on:** 40. Local board only, most likely (Kurt, 2026-12-24): it needs an emulator, which the cloud board's
Container Apps jobs do not have.

## Why

The templates scaffold `ui: blazor-maui` (`aspire-addon add ui-blazor --web true --maui true`), and the factory
accepts it, but a job's preview proves only the web half: the deploy applies the Blazor web host to a `j<NNN>`
preview, and the approver, smoke and SRE stage read that. The MAUI app is built and unit-tested in the gate, and
nothing runs it. Kurt plans a Blazor MAUI Hybrid epic (2026-12-09) and wants its previews to show the native app too,
on an emulator, and to skip the app stores entirely (sideloaded builds only). The canary has no `blazor-maui` case
yet, so the epic's bootstrap is also the first real run of that scaffold.

## Asked for (Kurt, 2026-12-24)

- The emulator runs beside the local board; the cloud board may never have this.
- **Kurt can install a job's app directly on his phone,** skipping the Play Store.

## What is there today (checked 2026-12-24)

- **This machine** has the `android` workload, the Android SDK (platform 34, `adb`, the emulator) and the `maui-windows`
  workload. The emulator says it can use Windows' own virtualization (WHPX), so Hyper-V and WSL can probably stay on. **Missing:** the `maui-android` workload, a system image and a virtual
  device; nothing has been started yet.
- **Android's rules on apps from outside the store** ([FAQ](https://developer.android.com/developer-verification/guides/faq)).
  Google is starting to require apps on certified devices to come from a verified developer: from 2026-09-30 in Brazil, Indonesia,
  Singapore and Thailand, and elsewhere from 2027. An install with `adb` is exempt. An `.apk` opened on the phone will need either a one-time setup
  on it (developer mode, then a day's wait) or a verified developer; a free limited account covers up to 20 devices.
  Check again in the grill.

## Scope (to settle in the grill)

- **How it gets onto the phone.** Proposed: `adb install` from this machine, over USB or wireless debugging, behind an
  **Install on my phone** action on the Ready for review card, since the board runs here and `adb` is exempt from the rules above. The alternative is a
  link or QR code to the `.apk`, which works away from this machine but meets those rules.
- **One signing key, kept.** Android installs an update over an app only when both are signed with the same key, so the
  builds need one stable key in the factory's secret store. Also to settle: whether a job's preview build installs beside the
  accepted app (its own application id) or replaces it.
- **Which API the phone's app talks to.** A job's build points at its `j<NNN>` preview, which is deleted after the merge. The app
  Kurt keeps needs a lasting one, and nothing in the factory deploys prod.
- **Which platforms.** Android, for the emulator and the phone. Whether Windows desktop is proven too is a grill question.
  iOS needs a Mac and Apple signing, so it is out unless the grill says otherwise.
- **Where the emulator runs.** On this machine, beside the local board (Kurt, 2026-12-24): free, one at a time. To settle:
  what a MAUI job does on a board with no emulator. Proposed: it skips the native run and says so loudly, as 35 proposes for gates that need Docker.
- **What a preview is for the native app.** A sideloadable artifact per job (an unpackaged Windows build or a
  self-signed MSIX, an `.apk`), attached to the job's PR or the preview, pointed at the job's `j<NNN>` API; and a
  scripted run on the emulator: launch, sign in against the previews' External tenant, read one page, screenshots.
- **Who checks it.** The approver and the SRE stage read the native run's screenshots and log, as they read the web
  preview's; the telemetry proof (step 7b) may need a native read too (the app's requests carry the trace).
- **No stores.** Nothing publishes to the Microsoft Store, Google Play or the App Store; signing is self-signed or
  none. Settle how a human installs the artifact (Windows Developer Mode for an MSIX; the phone is above).
- **The canary.** A `blazor-maui` scaffold case, so template changes are proven before a MAUI job runs.
- **Contract first:** "Deploy" (a native preview step), the deploy workflow's outputs, and the approver's inputs.
