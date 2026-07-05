# ADR-001: Event Broker & Object Storage Architecture for PayGuard

**Status:** Accepted (Draft)

**Date:** 2026-06-29

**Deciders:** Platform Engineering Team

---

## Table of Contents

1. [Context & Problem Statement](#1-context--problem-statement)
2. [Decision 1: Event Broker — RabbitMQ](#2-decision-1-event-broker--rabbitmq)
3. [Decision 2: Object Storage — MinIO (Dev) → Managed S3 (Prod)](#3-decision-2-object-storage--minio-dev--managed-s3-prod)
4. [Integration Patterns](#4-integration-patterns)
5. [Consequences](#5-consequences)
6. [Compliance & Regulatory Notes](#6-compliance--regulatory-notes)
7. [References](#7-references)

---

## 1. Context & Problem Statement

PayGuard is a modular-monolith escrow platform for Nigerian online commerce. Currently, the system handles critical operations synchronously within HTTP request/response cycles:

- When a user funds an escrow transaction, the system must simultaneously update PostgreSQL, log to the audit trail, call the Paystack verification API, trigger OTP delivery (voice/SMS/email), and send push notifications.
- When a KYC document is uploaded, it must be stored securely, referenced from PostgreSQL, and made available for admin review — without bloating the relational database.

### 1.1 Key Drivers

| Driver | Description |
|--------|-------------|
| **Transaction reliability** | If a voice OTP API call times out, the entire payment flow should not crash. External API failures must be isolated. |
| **Asynchronous decoupling** | Payment confirmation, notification delivery, and wallet crediting should be independent processes. |
| **KYC compliance** | Nigerian KYC regulations require storing NIN slips, passports, and business registration documents with retention policies and audit trails. |
| **Operational simplicity** | As a startup, the team must minimize infrastructure operational overhead. |
| **.NET ecosystem fit** | All decisions must support mature C#/.NET clients. |

### 1.2 Scope

This ADR addresses two infrastructure decisions:

1. **Event Broker** — Choosing RabbitMQ or Apache Kafka for async task queuing.
2. **Object Storage** — Choosing MinIO or alternatives for secure document storage.

---

## 2. Decision 1: Event Broker — RabbitMQ

### 2.1 Decision

**Use RabbitMQ** as the message broker for async event processing.

### 2.2 Options Considered

| Option | Description |
|--------|-------------|
| **RabbitMQ** | AMQP-based message broker, mature .NET support (`RabbitMQ.Client`), dead-letter exchanges, intuitive routing. |
| **Apache Kafka** | Distributed streaming platform, log-based persistence, excellent for event sourcing and replay. |
| **Skip (in-process)** | Continue using synchronous in-process calls with Polly retry policies. |

### 2.3 Evaluation

#### Fit for PayGuard's Event Patterns

PayGuard's event patterns map naturally to RabbitMQ's exchange/queue model:

| Event | Exchange | Routing Key | Consumer(s) |
|-------|----------|-------------|-------------|
| `Payment.Received` | `escrow.events` | `payment.received` | EscrowService (fund), NotificationService, WalletService |
| `Delivery.Confirmed` | `escrow.events` | `delivery.confirmed` | EscrowService (release timer), NotificationService |
| `Funds.Released` | `escrow.events` | `funds.released` | NotificationService, AuditService |
| `Dispute.Opened` | `dispute.events` | `dispute.opened` | NotificationService, AdminAlertService |
| `KYC.Document.Submitted` | `kyc.events` | `kyc.submitted` | NotificationService (admin), FraudService |

#### Comparison

| Criteria | RabbitMQ | Apache Kafka | In-Process |
|----------|----------|--------------|------------|
| **Operational complexity** | Low — single Erlang process | High — requires ZooKeeper/KRaft, multiple brokers | None |
| **.NET client maturity** | Excellent (`RabbitMQ.Client`, `MassTransit`, `NServiceBus`, `EasyNetQ`) | Excellent (`Confluent.Kafka`) | N/A |
| **Dead-letter / retry** | First-class: Dead Letter Exchanges (DLX) with TTL-based retry queues | Requires custom implementation with consumer offset management | Requires Polly + external state |
| **Message ordering** | Strict order per queue (sufficient for escrow events) | Strict order per partition | N/A |
| **Docker Dev Setup** | Single container, simple config | Requires broker + schema registry + (historically) ZooKeeper | N/A |
| **Startup-friendly managed hosting** | CloudAMQP — dedicated RabbitMQ, excellent DX | Confluent Cloud — powerful but expensive at small scale | N/A |
| **Event replay** | Not designed for replay; messages consumed and acknowledged | Built-in log retention — can replay from any offset | N/A |
| **Throughput ceiling** | ~50K msg/s per node (adequate for launch) | ~1M+ msg/s per node (overkill for early stage) | N/A |

#### Recommendation Rationale

1. **Operational simplicity wins.** RabbitMQ's Docker setup is trivial (`rabbitmq:3-management`), and CloudAMQP provides a managed tier that requires zero DevOps overhead.

2. **Dead Letter Exchanges (DLX).** For a fintech app, message retry is critical. RabbitMQ's built-in DLX + TTL pattern allows automatic retries with exponential backoff for transient failures (e.g., SMS provider down, voice API timeout).

3. **Escrow events are task-oriented, not stream-oriented.** Each event triggers a discrete set of side effects. RabbitMQ's routing model fits this naturally. Kafka's log-based streaming is better suited for event sourcing / CQRS — a pattern PayGuard is not adopting at this stage.

4. **Scaling path.** If PayGuard grows to need event sourcing or replay (e.g., replaying all payment events for analytics), the team can migrate to Kafka via Aiven's multi-protocol support without changing the fundamental event schema.

### 2.4 Managed Hosting Recommendation

**Stage** | **Provider** | **Rationale**
---|---|---
**Development** | Docker Compose (`rabbitmq:3-management`) | Free, replicable, management UI at port 15672
**Production (Launch)** | **CloudAMQP** (Standard plan) | Automatic HA, monitoring, CloudAMQP's Lemur base AMQP protocol — no vendor lock-in
**Production (Scale)** | **Aiven** (RabbitMQ or Kafka) | Multi-cloud, easy migration path if Kafka becomes necessary

### 2.5 Configuration

```yaml
# docker-compose.yml addition
rabbitmq:
  image: rabbitmq:3-management-alpine
  container_name: payguard-rabbitmq
  environment:
    RABBITMQ_DEFAULT_USER: ${RABBITMQ_USER:-payguard}
    RABBITMQ_DEFAULT_PASS: ${RABBITMQ_PASSWORD:-payguard_dev}
  ports:
    - "${RABBITMQ_PORT:-5672}:5672"   # AMQP
    - "${RABBITMQ_MGMT_PORT:-15672}:15672"  # Management UI
  volumes:
    - rabbitmq_data:/var/lib/rabbitmq
  healthcheck:
    test: ["CMD", "rabbitmq-diagnostics", "check_port_connectivity"]
    interval: 10s
    timeout: 5s
    retries: 5
```

```env
# .env additions
RABBITMQ_USER=payguard
RABBITMQ_PASSWORD=payguard_dev
RABBITMQ_PORT=5672
RABBITMQ_MGMT_PORT=15672
CONNECTIONSTRINGS__RABBITMQ=amqp://payguard:payguard_dev@localhost:5672
```

---

## 3. Decision 2: Object Storage — MinIO (Dev) → Managed S3 (Prod)

### 3.1 Decision

**Use MinIO for local development** and **a managed S3-compatible provider for production** (AWS S3, DigitalOcean Spaces, or similar).

### 3.2 Options Considered

| Option | Description |
|--------|-------------|
| **MinIO** | Self-hosted, S3-compatible object storage. Community edition is in maintenance mode (no new features). |
| **SeaweedFS** | Active, distributed file storage system, S3-compatible API. |
| **Garage** | Geo-distributed, open-source object storage for small deployments. |
| **AWS S3** | Managed cloud S3 from AWS — gold standard for compliance. |
| **DigitalOcean Spaces** | S3-compatible, simpler pricing, good for Nigerian latency with DO's NYC/AMS regions. |

### 3.3 Evaluation

#### Why MinIO for Development

1. **S3 API compatibility.** MinIO implements the Amazon S3 API v4. Code written against MinIO works against AWS S3, DigitalOcean Spaces, or any S3-compatible provider with a single connection string change.

2. **Docker simplicity.** Single container, minimal config, built-in web console at port 9001.

3. **Developer experience.** Teams can develop and test KYC upload flows locally without any cloud account or internet connectivity.

4. **API client choice.** The project can use either `Minio.DotNet` SDK or `AWSSDK.S3` NuGet package. **Recommendation: Use `AWSSDK.S3`** to avoid vendor lock-in and simplify the production migration path.

#### Why Not MinIO for Production

The MinIO community edition has entered **maintenance mode** (no new features, no active community enhancement). For a fintech application handling sensitive KYC documents under Nigerian data protection regulations, the risk profile is:

| Risk | Impact | Mitigation |
|------|--------|------------|
| Security patches lag | Compliance exposure | Use managed S3 in production |
| No new features | Cannot leverage improvements | Acceptable for storage — the S3 API is stable |
| Community abandonment | Long-term maintenance burden | Migration path is zero-code (same S3 API) |

#### Production Recommendation

| Tier | Provider | Rationale |
|------|----------|-----------|
| **Best fit** | **AWS S3** (via `AWSSDK.S3`) | Gold standard for compliance, server-side encryption (SSE-S3 or SSE-KMS), object lock for WORM compliance, lifecycle policies, detailed CloudTrail audit logging |
| **Simpler alternative** | **DigitalOcean Spaces** | S3-compatible, simpler pricing ($5/mo for 250GB), good for startups, lower operational overhead |
| **NGN-local fallback** | **MinIO Enterprise** | If data residency becomes a hard requirement, MinIO Enterprise offers commercial support with active development |

### 3.4 Bucket Architecture

```mermaid
graph TD
    A[KYC Upload Endpoint] --> B[MinIO / S3]
    B --> C[kyc-documents bucket]
    B --> D[dispute-evidence bucket]
    B --> E[receipts bucket]
    C --> F[User ID prefix / Document ID]
    D --> G[Dispute ID prefix / Evidence ID]
    E --> H[Transaction ID prefix / Receipt ID]
```

| Bucket | Purpose | Access Control | Retention | Encryption |
|--------|---------|---------------|-----------|------------|
| `payguard-kyc-{env}` | NIN slips, passports, business registration, utility bills | Private — user + admin roles via pre-signed URLs | Regulatory minimum (7 years) — S3 Object Lock in GOVERNANCE mode | SSE-S3 |
| `payguard-evidence-{env}` | Dispute evidence: receipts, screenshots, chat logs | Private — dispute parties + admin via pre-signed URLs | Until case resolution + 90 days | SSE-S3 |
| `payguard-receipts-{env}` | Payment receipts (PDF) | Private — transaction parties via pre-signed URLs | 7 years (Nigerian tax/regulatory) | SSE-S3 |

### 3.5 Integration Pattern: Pre-signed URLs

KYC documents should **never** be uploaded directly to the API server and then proxied to object storage. Use **pre-signed URLs**:

```
POST /api/kyc/upload-request  →  Service generates pre-signed PUT URL  →  Client uploads directly to S3
POST /api/kyc/confirm         →  Client sends object key  →  Service records in PostgreSQL
```

This pattern:
- Reduces server CPU/memory load (no file buffering)
- Eliminates request size limits on the API server
- Provides direct S3 upload speed
- Allows the server to control access duration and object size

### 3.6 Configuration

```yaml
# docker-compose.yml addition
minio:
  image: minio/minio:latest
  container_name: payguard-minio
  command: server /data --console-address ":9001"
  environment:
    MINIO_ROOT_USER: ${MINIO_ACCESS_KEY:-payguard}
    MINIO_ROOT_PASSWORD: ${MINIO_SECRET_KEY:-payguard_dev}
  ports:
    - "${MINIO_PORT:-9000}:9000"    # S3 API
    - "${MINIO_CONSOLE_PORT:-9001}:9001"  # Web console
  volumes:
    - minio_data:/data
  healthcheck:
    test: ["CMD", "curl", "-f", "http://localhost:9000/minio/health/live"]
    interval: 10s
    timeout: 5s
    retries: 5
```

```env
# .env additions
MINIO_ACCESS_KEY=payguard
MINIO_SECRET_KEY=payguard_dev
MINIO_PORT=9000
MINIO_CONSOLE_PORT=9001
MINIO_ENDPOINT=localhost:9000
MINIO_USE_SSL=false
```

---

## 4. Integration Patterns

### 4.1 Event Flow with RabbitMQ

```
                   ┌──────────────────┐
                   │  Paystack        │
                   │  Webhook         │
                   └────────┬─────────┘
                            │ Payment.Verified
                            ▼
                   ┌──────────────────┐
                   │  RabbitMQ        │
                   │  escrow.events   │
                   │  exchange        │
                   └──┬────┬────┬─────┘
                      │    │    │
          ┌───────────┘    │    └───────────┐
          ▼                ▼                ▼
   ┌────────────┐  ┌────────────┐  ┌────────────┐
   │ Escrow     │  │ Notification│  │ Wallet     │
   │ Service    │  │ Service     │  │ Service    │
   │            │  │            │  │            │
   │ Fund       │  │ Send SMS   │  │ Credit     │
   │ transaction│  │ Send Email │  │ wallet     │
   │ Update     │  │ Push notify│  │            │
   │ immudb log │  │ Voice OTP  │  │            │
   └────────────┘  └────────────┘  └────────────┘
```

### 4.2 .NET Integration Strategy

#### RabbitMQ Client

```csharp
// Service Registration (Program.cs)
services.AddSingleton<IConnectionFactory>(sp => new ConnectionFactory
{
    Uri = new Uri(configuration.GetConnectionString("RabbitMQ")),
    DispatchConsumersAsync = true  // Enable async consumers
});
services.AddSingleton<IConnection>(sp =>
    sp.GetRequiredService<IConnectionFactory>().CreateConnection());
services.AddSingleton<IEventBus, RabbitMqEventBus>();
```

```csharp
// Event Publishing (in EscrowService)
public class EscrowService : IEscrowService
{
    private readonly IEventBus _eventBus;

    public async Task<Result> FundTransactionAsync(Guid transactionId, Guid userId)
    {
        // 1. Update state in PostgreSQL
        // 2. Publish event asynchronously
        await _eventBus.PublishAsync("escrow.events", "payment.received", new
        {
            TransactionId = transactionId,
            ActorId = userId,
            Timestamp = DateTime.UtcNow
        });
    }
}
```

```csharp
// Event Consumer (in NotificationService)
public class PaymentReceivedConsumer : IAsyncConsumer<PaymentReceivedEvent>
{
    private readonly INotificationService _notificationService;

    public async Task HandleAsync(PaymentReceivedEvent @event)
    {
        await _notificationService.SendAsync(
            userId: @event.BuyerId,
            type: "email",
            template: "payment-confirmed",
            data: new { TransactionId = @event.TransactionId }
        );
    }
}
```

#### Object Storage Client

```csharp
// Use AWSSDK.S3 for cloud portability
services.AddSingleton<IAmazonS3>(sp =>
{
    var config = sp.GetRequiredService<IConfiguration>();
    var useMinio = config.GetValue<bool>("MinIO:UseMinio");

    var s3Config = new AmazonS3Config
    {
        RegionEndpoint = RegionEndpoint.USEast1,
        ForcePathStyle = useMinio,  // Required for MinIO
        ServiceURL = useMinio
            ? config["MinIO:Endpoint"]
            : null                   // Use default AWS endpoint for production
    };

    return new AmazonS3Client(
        config["MinIO:AccessKey"],
        config["MinIO:SecretKey"],
        s3Config
    );
});
```

### 4.3 Idempotency

Every event consumer MUST be idempotent. This is a hard requirement for fintech:

| Pattern | Implementation |
|---------|---------------|
| **Deduplication** | Store processed event IDs in Redis with TTL (e.g., 5 minutes) |
| **Transaction-scoped** | Use `TransactionId` as idempotency key; skip if already processed |
| **At-least-once delivery** | RabbitMQ auto-ack after successful processing; no-ack before |

### 4.4 Dead Letter & Retry Strategy

```mermaid
graph LR
    A[Main Queue] -->|nack / reject| B[DLX - Retry Exchange]
    B -->|TTL: 30s| C[Retry Queue 1]
    C --> A
    B -->|TTL: 60s| D[Retry Queue 2]
    D --> A
    B -->|TTL: 5m| E[Retry Queue 3]
    E --> A
    B -->|Exhausted| F[Dead Letter Queue]
    F --> G[Admin Alert]
```

Policy:
- **3 retry levels**: 30 seconds, 60 seconds, 5 minutes
- **After exhaustion**: Route to dead-letter queue → notify admin via SignalR hub
- **Manual recovery**: Admin can replay from DLQ via management UI

---

## 5. Consequences

### 5.1 Positive

- **Fault isolation.** A failed voice OTP call will not crash the entire transaction flow. The message remains in the queue and retries automatically.
- **KYC document scalability.** Documents are stored in object storage, not PostgreSQL, preventing database bloat and keeping query performance predictable.
- **Simpler webhook handling.** Paystack webhooks can be published to RabbitMQ immediately (fast ack) and processed asynchronously, reducing webhook timeout risk.
- **Clear upgrade path.** The S3 API abstraction means MinIO can be swapped for AWS S3, DigitalOcean Spaces, or any S3-compatible provider with zero code changes.
- **Auditability.** Both RabbitMQ (management UI, firehose tracing) and S3 (access logs, CloudTrail) provide built-in audit trails.

### 5.2 Negative

- **Infrastructure complexity.** The Docker Compose stack grows from 2 services (PostgreSQL, Redis) to 4 (adding RabbitMQ, MinIO).
- **Eventual consistency.** Async processing introduces a window where the database is updated but notifications haven't been sent yet. For an escrow platform, this is acceptable (funds are safe; communication is secondary).
- **Learning curve.** The team must learn RabbitMQ concepts (exchanges, queues, bindings, DLX) and the S3 API.

### 5.3 Mitigations

| Risk | Mitigation |
|------|------------|
| Message loss | RabbitMQ publisher confirms + persistent queues (delivery_mode=2) |
| Double processing | Idempotent consumers with Redis-based deduplication |
| Queue growth under load | Configure max queue length; use TTL-based message expiry |
| MinIO production risk | Use `AWSSDK.S3` abstracted client; swap endpoint for production |
| KYC document compliance | S3 Object Lock + server-side encryption + access logging |

---

## 6. Compliance & Regulatory Notes

### 6.1 Nigerian Data Protection Regulation (NDPR)

- KYC documents contain personally identifiable information (PII) — they must be encrypted at rest and in transit.
- Retention period: Minimum 5 years after the end of the business relationship (CBN KYC guidelines).
- Right to erasure: Users may request deletion, but PayGuard must retain records for the regulatory minimum period.

### 6.2 CBN KYC Guidelines for Financial Technology

| Requirement | Implementation |
|-------------|---------------|
| Customer identification documents | Stored in `kyc-documents` bucket with Object Lock |
| Business registration (CAC) | Stored in `kyc-documents` with 7-year retention |
| Transaction records | In PostgreSQL (immutable via immudb for cryptographic proof) |
| Audit trail of document access | S3 Server Access Logs → sent to analytics pipeline |

### 6.3 Recommended S3 Bucket Policy (Production)

```json
{
  "Version": "2012-10-17",
  "Statement": [
    {
      "Effect": "Allow",
      "Principal": { "AWS": "arn:aws:iam::ACCOUNT:role/PayGuardAppRole" },
      "Action": [
        "s3:PutObject",
        "s3:GetObject"
      ],
      "Resource": "arn:aws:s3:::payguard-kyc-prod/*",
      "Condition": {
        "StringEquals": {
          "s3:x-amz-server-side-encryption": "AES256"
        }
      }
    }
  ]
}
```

---

## 7. References

| Resource | Link |
|----------|------|
| RabbitMQ .NET Client Guide | [rabbitmq.com/dotnet](https://www.rabbitmq.com/dotnet.html) |
| RabbitMQ Dead Letter Exchanges | [rabbitmq.com/dlx.html](https://www.rabbitmq.com/dlx.html) |
| MassTransit (.NET distributed application framework) | [masstransit.io](https://masstransit.io) |
| CloudAMQP RabbitMQ Plans | [cloudamqp.com](https://www.cloudamqp.com/plans.html) |
| AWSSDK.S3 NuGet Package | [nuget.org/AWSSDK.S3](https://www.nuget.org/packages/AWSSDK.S3/) |
| MinIO .NET SDK | [min.io/docs/minio/linux/developers/dotnet/minio-dotnet.html](https://min.io/docs/minio/linux/developers/dotnet/minio-dotnet.html) |
| S3 Pre-signed URLs | [docs.aws.amazon.com/AmazonS3/latest/userguide/using-presigned-url.html](https://docs.aws.amazon.com/AmazonS3/latest/userguide/using-presigned-url.html) |
| CBN Regulatory Framework for FinTech | [cbn.gov.ng](https://www.cbn.gov.ng) |
| Nigeria Data Protection Regulation | [ndpr.gov.ng](https://ndpr.gov.ng) |
