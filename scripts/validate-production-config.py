#!/usr/bin/env python3
import os
import sys

errors = []
def required(name):
    value = os.getenv(name, "").strip()
    if not value or value.lower().startswith(("your_", "your-", "test_", "change", "replace", "path/to")):
        errors.append(f"{name} must contain a real production value")

for key in (
    "ConnectionStrings__Default",
    "ConnectionStrings__Redis",
    "ConnectionStrings__RabbitMQ",
    "JWT__SECRET",
    "Paystack__SecretKey",
    "Prembly__SecretKey",
    "PiiEncryption__Key",
    "NIN_HMAC_SECRET",
    "IMMUDB_PASSWORD",
):
    required(key)

if os.getenv("PiiEncryption__Key", "").strip() and len(os.getenv("PiiEncryption__Key", "").strip()) != 64:
    errors.append("PiiEncryption__Key must be exactly 64 hex characters")

if os.getenv("NIN_HMAC_SECRET", "").strip() and len(os.getenv("NIN_HMAC_SECRET", "").strip()) < 32:
    errors.append("NIN_HMAC_SECRET must be at least 32 characters")

if os.getenv("EventBus__Mode", "rabbitmq").lower() != "rabbitmq":
    errors.append("EventBus__Mode must be rabbitmq in production")

if os.getenv("Database__ApplyMigrationsOnStartup", "false").lower() == "true":
    errors.append("Database__ApplyMigrationsOnStartup must be false for API production deployments")

if errors:
    print("Production configuration validation failed:")
    print("\n".join(f"- {error}" for error in errors))
    sys.exit(1)

print("Production configuration validation passed")
