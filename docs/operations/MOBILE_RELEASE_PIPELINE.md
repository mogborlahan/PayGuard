# PayGuard Mobile — Release Pipeline (EAS)

> Created: September 22, 2026
> Scope: Android/iOS release builds, OTA update channels, signing, store submission, and rollback for `src/PayGuard.Mobile`.
> Status: configuration and runbook complete; the "Credentials & store access" steps require account owners and cannot be executed from a dev machine.

The EAS project already exists (`projectId` in `app.json`). `eas.json` defines three profiles:

| Profile | Purpose | Android artifact | Notes |
|---|---|---|---|
| `development` | dev-client builds for daily work | APK (`developmentClient`) | internal distribution |
| `preview` | QA/internal testing builds | APK | internal distribution |
| `production` | store submissions | AAB (`app-bundle`) | `autoIncrement: true`; sets `EXPO_PUBLIC_API_BASE_URL` from the `production` EAS secret |

## 1. API configuration per environment

The app inlines its API base URL at build time from `EXPO_PUBLIC_API_BASE_URL` (see
`src/utils/network.ts`). Each EAS profile sets it via `env`, resolved from EAS secrets:

```bash
# one-time per project
eas secret:create --name EXPO_PUBLIC_API_BASE_URL --value https://api.payguard.ng
```

`preview` builds fall back to the same production URL unless a `preview`-scoped secret
is created (e.g. pointing at staging). Never point a production build at a dev machine.

## 2. OTA update channels

`eas.json` sets `channel` on `preview` and `production` and uses
`"runtimeVersion": { "policy": "appVersion" }` so JS-only changes are OTA-publishable
within the same app version; native changes bump the version and require a new build.

```bash
# JS-only fix → publish over the air (no store review):
eas update --channel production -m "Fix OTP paste handling"

# JS-only rollout to QA first:
eas update --channel preview -m "Candidate fix for #123"
```

## 3. Builds and submission

```bash
# Production Android (Play Store .aab)
eas build --profile production --platform android

# Production iOS (requires Apple credentials; see §4)
eas build --profile production --platform ios

# Submit after review of the build
eas submit --platform android   # uses google-play-service-account.json
eas submit --platform ios       # uses the appleId / ascAppId in eas.json
```

## 4. Credentials & store access (one-time, account owners)

- **Android:** create a Google Play service account, download the JSON key, and place it
  at `src/PayGuard.Mobile/google-play-service-account.json` (gitignored). First release
  must be uploaded manually once to establish the app in Play Console; AAB signing keys
  are managed by Play App Signing.
- **iOS:** `eas credentials` walks through generating/holding the distribution
  certificate and provisioning profile. Fill the `appleId`, `appleTeamId`, and
  `ascAppId` placeholders in the `submit.production.ios` block of `eas.json`.
- **Push credentials:** `eas credentials` also registers APNs keys / FCM credentials
  when push is enabled.

## 5. Rollback strategy

- **JS regression:** publish a prior commit as a new update on the same channel
  (`git checkout <good-sha> && eas update --channel production -m rollback`). Clients
  pick it up on next launch — no store review needed.
- **Native regression:** there is no binary rollback on the stores. Stop the rollout in
  Play Console / App Store Connect (halt staged release), build a fixed binary, and
  submit an expedited review if user impact is severe.
- **Server-side kill switch:** if a regression corrupts local state, the backend feature
  flags can gate the offending API behavior while a client fix ships.

## 6. Release checklist (per release)

1. Bump `version` in `app.json` (and `android.versionCode`/`ios.buildNumber` are
   handled by `autoIncrement`).
2. `npm run typecheck && npm run lint && npm test` — all green.
3. `eas build --profile production --platform <all>` and smoke-test the `preview` APK
   against staging.
4. `eas submit` after QA sign-off; watch staged rollout percentages.
5. `eas update --channel production` only for JS-only hotfixes after the binary ships.

## 7. Crash reporting — not yet integrated

No crash-reporting SDK (Sentry/Crashlytics) is wired in. This is the one deliberate gap:
choose a vendor, then add `expo-sentry` (or `@react-native-firebase/crashlytics`) plus
a release health check to the checklist above. Tracked in the remediation plan.
