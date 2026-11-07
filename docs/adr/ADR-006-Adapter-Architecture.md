# ADR-006: Hexagonal Isolation — Adapter Provider Architecture

**Status:** Accepted (July 2026)
**Domain:** Adapter Provider Selection, Runtime Service Switching
**Scope:** Payment providers, identity verification vendors, IVR/telephony gateways, SMS/email providers

---

## Context

PayGuard integrates with multiple external services for core operations — payment processing, identity verification, and telephony (voice/SMS). Each category has multiple potential providers:

- **Payment:** Paystack, Flutterwave, Mono, Anchor Bank, SunTrust, Providus, VFD
- **Identity:** Prembly, Appruve (future), VerifyMe (future)
- **IVR (Telephony):** Africa's Talking, Twilio
- **SMS:** Africa's Talking, Twilio, Termii (future)
- **Email:** SendGrid, Mailgun (future)

Managing provider selection, failover, and runtime toggling through hardcoded if/else chains or manual config changes is error-prone and creates tight coupling between business logic and provider-specific code.

---

## Decision

Use a **generic, config-driven adapter selector** (`IAdapterSelector<T>`) that provides runtime-switchable provider selection with four routing modes, health-check-based automatic failover, and persistent configuration via the SystemConfiguration table.

---

## Architecture

### Core Interface

```csharp
// PayGuard.Shared/Abstractions/IAdapterSelector.cs
public interface IAdapterSelector<T>
{
    T GetActiveAdapter(string? userPreference = null);
    IReadOnlyList<AdapterProviderInfo> GetAllAdapterInfos();
    IReadOnlyList<T> GetAllAdapters();
    Task RefreshConfigurationAsync();
    Task SetActiveProviderAsync(string providerName, Guid updatedBy);
    Task SetRoutingModeAsync(RoutingMode mode, Guid updatedBy);
    Task SetProviderEnabledAsync(string providerName, bool enabled, Guid updatedBy);
    Task SetProviderPriorityAsync(string providerName, int priority, Guid updatedBy);

    RoutingMode CurrentRoutingMode { get; }
    string ActiveProviderName { get; }
    string ConfigPrefix { get; }
}
```

### Routing Modes

| Mode | Behavior | Use Case |
|---|---|---|
| `SingleActive` | One provider processes all traffic | Simplicity, predictable billing |
| `ManualFailover` | Admin flips active provider via dashboard | Controlled migration |
| `AutomaticFailover` | Health checks trigger automatic route-around | Production HA |
| `UserChoice` | User selects provider at checkout | Multi-tenant SaaS |

### Implementation

`ConfigDrivenAdapterSelector<T>` (`PayGuard.Shared/Abstractions/ConfigDrivenAdapterSelector.cs`) is the concrete implementation. Key design:

1. **Configuration source:** Adapter state is read from `SystemConfiguration` table via `AdapterConfigurationProvider` — keys follow the pattern `{prefix}.adapter.{providerName}_{property}`.

2. **In-memory state:** A `Dictionary<string, ProviderState>` holds the current routing state (`enabled`, `priority`, `healthy`). Refreshed on read with a 30-second TTL cache.

3. **Write delegation:** A `writeConfig` lambda delegate is injected at DI registration time, allowing write operations to flow back to the `SystemConfiguration` table via `ConfigurationService`.

4. **Health checks:** An optional `healthCheck` lambda is injected at DI registration — called periodically and on adapter resolution to mark providers as healthy/unhealthy.

5. **Thread safety:** All state mutations are guarded by a `lock` on `_lock`.

```csharp
// Simplified DI registration example (AdminApi/Program.cs)
builder.Services.AddSingleton<IAdapterSelector<IIvrGateway>>(sp =>
{
    var adapters = sp.GetRequiredService<IEnumerable<IIvrGateway>>();
    var configProvider = sp.GetRequiredService<AdapterConfigurationProvider>();
    var logger = sp.GetRequiredService<ILogger<ConfigDrivenAdapterSelector<IIvrGateway>>>();
    var configService = sp.GetRequiredService<ConfigurationService>();

    return new ConfigDrivenAdapterSelector<IIvrGateway>(
        adapters,
        a => a switch
        {
            AfricaTalkingVoiceGateway => "africastalking",
            TwilioVoiceGateway => "twilio",
            _ => "mock"
        },
        healthCheck: async a => true,
        configProvider,
        logger,
        configPrefix: "ivr",
        defaultProvider: "africastalking",
        writeConfig: async (key, value) =>
        {
            var result = await configService.SetConfigurationAsync(
                new SetConfigurationCommand(key, value, $"IVR adapter config change: {key}", adminId));
            // ...
        });
});
```

---

## Adapter Implementations

### Payment Providers (`IPaymentProviderAdapter`)

| Provider | File | Status | Notes |
|---|---|---|---|
| **Paystack** | `PayGuard.Payments/Infrastructure/PaystackAdapter.cs` | ✅ Primary | Real API, full implementation |
| **Flutterwave** | `PayGuard.Payments/Infrastructure/FlutterwaveAdapter.cs` | ✅ Backup | Mock mode when `Flutterwave:SecretKey` empty |
| **Mono** | `PayGuard.Payments/Infrastructure/MonoAdapter.cs` | ✅ Backup | Mock mode when `Mono:SecretKey` empty |
| **Anchor Bank** | `PayGuard.Payments/Infrastructure/AnchorBankAdapter.cs` | ✅ Backup | Mock mode when credentials empty |
| **SunTrust** | `PayGuard.Payments/Infrastructure/SunTrustAdapter.cs` | ✅ Backup | Mock mode when credentials empty |
| **Providus** | `PayGuard.Payments/Infrastructure/ProvidusAdapter.cs` | ✅ Backup | Mock mode when credentials empty |
| **VFD** | `PayGuard.Payments/Infrastructure/VFDAdapter.cs` | ✅ Backup | Mock mode when credentials empty |
| **Mock** | `PayGuard.Payments/Infrastructure/MockPaymentAdapter.cs` | ✅ Dev/Test | Auto-approves all transactions, no API calls |

### Identity Verification Vendors (`IIdentityVendorAdapter`)

| Provider | File | Status | Notes |
|---|---|---|---|
| **Prembly** | `PayGuard.KYC/Infrastructure/PremblyIdentityAdapter.cs` | ✅ Primary | Real BVN/NIN/face match API |
| **Mock** | `PayGuard.KYC/Infrastructure/MockIdentityAdapter.cs` | ✅ Dev/Test | Auto-approves, synthetic data |

### IVR / Telephony Gateways (`IIvrGateway`)

| Provider | File | Status | Notes |
|---|---|---|---|
| **Africa's Talking** | `PayGuard.Escrow/Services/AfricaTalkingVoiceGateway.cs` | ✅ Primary | Mock mode when `AfricaTalking__ApiKey` empty |
| **Twilio** | `PayGuard.Escrow/Services/TwilioVoiceGateway.cs` | ✅ Backup | Mock mode when `Twilio__AuthToken` empty |
| **Mock** | `PayGuard.Escrow/Services/IvrGateway.cs` (in-file) | ✅ Dev/Test | In-memory PIN storage, DTMF simulation |

### SMS Gateways (`ISmsService`)

| Provider | File | Status | Notes |
|---|---|---|---|
| **Africa's Talking SMS** | `PayGuard.Identity/Infrastructure/AfricaTalkingSmsService.cs` | ✅ Implemented | Mock mode when credentials empty |
| **Twilio SMS** | `PayGuard.Identity/Infrastructure/TwilioSmsService.cs` | ✅ Implemented | Mock mode when credentials empty |
| **Mock** | Built-in fallback | ✅ Dev/Test | Logs instead of sending |

### Email Gateways (`IEmailService`)

| Provider | File | Status | Notes |
|---|---|---|---|
| **SendGrid** | `PayGuard.Identity/Infrastructure/SendGridEmailService.cs` | ✅ Implemented | Mock mode when `SendGrid__ApiKey` empty |
| **Mock** | Built-in fallback | ✅ Dev/Test | Logs instead of sending |

### Voice OTP (`IVoiceOtpService`)

| Provider | File | Status | Notes |
|---|---|---|---|
| **Twilio Voice OTP** | `PayGuard.Identity/Infrastructure/TwilioVoiceOtpService.cs` | ✅ Implemented | Reads OTP via Twilio Voice API |

---

## DI Registration Locations

| API | Adapter Type | Read Mode | Write Mode | File |
|---|---|---|---|---|
| **Admin API** | `IPaymentProviderAdapter` | ✅ Read-write | ✅ Write delegate via `ConfigurationService` | `AdminApi/Program.cs` |
| **Admin API** | `IIdentityVendorAdapter` | ✅ Read-write | ✅ Write delegate via `ConfigurationService` | `AdminApi/Program.cs` |
| **Admin API** | `IIvrGateway` | ✅ Read-write | ✅ Write delegate via `ConfigurationService` | `AdminApi/Program.cs` |
| **Web API (User)** | `IPaymentProviderAdapter` | ✅ Read-only | ❌ No write delegate | `Web/Program.cs` |
| **Web API (User)** | `IIdentityVendorAdapter` | ✅ Read-only | ❌ No write delegate | `Web/Program.cs` |
| **Web API (User)** | `IIvrGateway` | ✅ Read-only | ❌ No write delegate | `Web/Program.cs` |

**Design rationale:** Admin-facing API has write delegates to persist adapter changes. User-facing API is read-only — adapter management is an admin-only operation.

---

## Admin UI

The adapter management page is the **Adapters** view in the React admin console (`src/PayGuard.AdminWeb/src/views/Adapters.tsx`), served under `/admin`.

**Features:**
- View all providers grouped by type (Payment, Identity, IVR)
- Toggle providers on/off individually
- Set the active provider per group
- Set routing mode per group (SingleActive, ManualFailover, AutomaticFailover, UserChoice)
- Edit provider priority (lower number = higher priority for auto-failover)
- View real-time health status per provider
- IVR adapter test endpoint (`POST /api/v1/adapter/ivr/{providerName}/test`)

---

## Configuration Keys

Adapter state is stored in the `admin.system_configurations` table with the following key patterns:

| Key Pattern | Purpose | Example |
|---|---|---|
| `{prefix}.adapter.active` | Active provider name | `ivr.adapter.active = africastalking` |
| `{prefix}.adapter.routing_mode` | Routing mode enum | `payment.adapter.routing_mode = SingleActive` |
| `{prefix}.adapter.{name}_enabled` | Provider enabled flag | `ivr.adapter.twilio_enabled = false` |
| `{prefix}.adapter.{name}_priority` | Provider priority | `payment.adapter.paystack_priority = 1` |

Where `{prefix}` is one of: `payment`, `identity`, `ivr`.

---

## Future Adapter Categories

The pattern is designed to extend to any provider category. Candidates:

- **Storage:** MinIO ↔ AWS S3 ↔ Supabase Storage
- **SMS (as adapter):** Africa's Talking ↔ Twilio ↔ Termii
- **Email (as adapter):** SendGrid ↔ Mailgun ↔ AWS SES
- **Event Bus:** RabbitMQ ↔ InMemory ↔ Kafka (future)
- **Fraud Detection:** Rule-based ↔ ML-based (future)

---

## Consequences

### Positive
- Zero code changes needed to add/remove providers — just implement the interface and register in DI
- Runtime provider switching from admin dashboard without redeployment
- Automatic failover between providers when health checks detect failures
- Each provider implementation is independently testable
- Mock implementations for every category enable full offline development

### Negative
- Two DI registration points needed (Admin API read-write, User API read-only)
- Write delegation lambda adds complexity to the DI wire-up
- 30-second TTL cache means config changes take up to 30s to propagate
- No provider-specific routing logic — all providers in a category must implement the same interface

### Mitigations
- The `writeConfig` lambda is a single-function delegate, easily tested
- TTL is configurable per registration
- Interface contracts are well-defined with capability flags (`ProviderCapabilities` enum)

---

## Related Documents

- `docs/System Specs/Trust Score System - Hardened Architecture.txt` — Identity adapter usage
- `docs/System Specs/Dispatch Architecture.txt` — IVR adapter usage in dispatch delivery
- `src/PayGuard.AdminWeb/src/views/Adapters.tsx` — Adapter management UI
- `src/PayGuard.Shared/Abstractions/IAdapterSelector.cs` — Interface definition
- `src/PayGuard.Shared/Abstractions/ConfigDrivenAdapterSelector.cs` — Implementation
