# PayGuard Mobile (React Native)

React Native app with Prembly IdentityPass KYC integration for in-app identity verification.

## Prerequisites

- Node.js 18+
- React Native CLI (`npx react-native doctor`)
- Xcode (iOS) or Android Studio (Android)
- Docker & Docker Compose (for backend services)

## Quick Start

### Option A: Docker Compose (recommended)

Starts the Metro bundler + all backend services (PostgreSQL, Redis, RabbitMQ, MinIO, immudb):

```bash
# 1. Configure environment
cp .env.example .env
cp src/PayGuard.Mobile.RN/.env.example src/PayGuard.Mobile.RN/.env

# 2. Edit .env files with your Prembly credentials and API URL
#    (src/PayGuard.Mobile.RN/.env)

# 3. Start all services
docker compose -f docker-compose.mobile.yml up --build

# 4. The Metro bundler starts on http://localhost:8081
#    The PayGuard API starts on http://localhost:5000
```

### Option B: Local development

```bash
# 1. Install dependencies
cd src/PayGuard.Mobile.RN
npm install
cd ios && pod install && cd ..

# 2. Run the PayGuard API locally (separate terminal)
dotnet run --project src/PayGuard.Web

# 3. Run the React Native app
npx react-native run-ios
# or
npx react-native run-android
```

## Environment Variables

| Variable | Default | Description |
|----------|---------|-------------|
| `PAYGUARD_API_URL` | `http://localhost:5000` | PayGuard.Web API base URL |
| `PREMBLY_CONFIG_ID` | `YOUR_CONFIG_ID` | Prembly IdentityPass config ID |
| `PREMBLY_WIDGET_KEY` | `YOUR_WIDGET_KEY` | Prembly IdentityPass widget key |
| `APP_SCHEME` | `payguard` | Deep linking URL scheme |

These are consumed from `src/config.ts` and used by the API service and KYC screens.

## Prembly KYC Configuration

1. Sign up at [prembly.com](https://prembly.com) and create an identity verification configuration
2. Get your `configId` and `widgetKey` from the Prembly dashboard
3. Set them in your `.env` file:

```bash
PREMBLY_CONFIG_ID=your_actual_config_id
PREMBLY_WIDGET_KEY=your_actual_widget_key
```

## iOS Permissions

Add to `ios/PayGuardMobile/Info.plist`:

```xml
<key>NSCameraUsageDescription</key>
<string>To capture your photo for identity verification</string>
<key>NSPhotoLibraryUsageDescription</key>
<string>To upload documents for KYC verification</string>
```

## Android Permissions

Add to `android/app/src/main/AndroidManifest.xml`:

```xml
<uses-permission android:name="android.permission.CAMERA" />
<uses-permission android:name="android.permission.RECORD_AUDIO" />
<uses-permission android:name="android.permission.VIDEO_CAPTURE" />
```

## Docker Usage

### Development Mode

Starts Metro bundler with hot-reload and all backing services:

```bash
docker compose -f docker-compose.mobile.yml up --build
```

**Important:** Source files are mounted into the Metro container. Changes to `.tsx`/`.ts` files trigger automatic hot-reload. The `node_modules` directory is NOT volume-mounted — it uses the pre-installed dependencies from the Docker build for reliability.

### Production Build

To generate the production JS bundle for both iOS and Android:

```bash
docker build -f src/PayGuard.Mobile.RN/Dockerfile \
  --target build \
  -t payguard-mobile-builder \
  src/PayGuard.Mobile.RN

# Extract the build artifacts
docker create --name extract payguard-mobile-builder
docker cp extract:/app/build ./mobile-build
docker rm extract
```

The bundled JavaScript files will be in `./mobile-build/`.

### Native Build Integration

The JS bundles can be integrated into the native Xcode/Android Studio builds:

- **Android**: Copy `build/index.android.bundle` to `android/app/src/main/assets/index.android.bundle`
- **iOS**: Copy `build/index.ios.bundle` to `ios/PayGuardMobile/main.jsbundle`

## Project Structure

```
src/PayGuard.Mobile.RN/
├── Dockerfile                     # Multi-stage Docker build
├── .env.example                   # Environment variable template
├── App.tsx                        # Root component with navigation
├── index.js                       # Entry point
├── src/
│   ├── config.ts                  # Environment config (env vars)
│   ├── screens/
│   │   ├── HomeScreen.tsx         # Home / landing screen
│   │   └── KycScreen.tsx          # KYC verification screen
│   ├── components/
│   │   └── PremblyKycWidget.tsx   # Prembly IdentityKyc wrapper
│   └── services/
│       └── api.ts                 # PayGuard API client
├── package.json
├── tsconfig.json
├── babel.config.js
└── app.json
```

## KYC Flow

1. User taps "Start Identity Verification" on the KYC screen
2. The Prembly IdentityKyc widget opens with in-app camera access
3. User completes identity verification (NIN, face match, liveness)
4. Callback notifies PayGuard backend of the verification status
5. Trust score is updated and displayed on the KYC screen
