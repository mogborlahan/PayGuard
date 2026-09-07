// PayGuard Admin — configuration governance metadata (parity with admin.js).
// Human-friendly display names/descriptions for raw config keys; raw keys stay in
// the database, only the UI uses this mapping.

export const CONFIG_CATEGORIES = ['All', 'Money', 'Timing', 'BaaS', 'Identity', 'Fraud', 'Security', 'Notifications', 'FeatureFlags'];

export const TIER_LABELS: Record<number, string> = { 1: 'Standard', 2: 'Sensitive', 3: 'Critical' };
export const TIER_COLORS: Record<number, string> = { 1: '#16a34a', 2: '#eab308', 3: '#dc2626' };

const CONFIG_DISPLAY_NAMES: Record<string, string> = {
  BUYER_FEE_BPS: 'Buyer Fee',
  SELLER_FEE_BPS: 'Seller Fee',
  MIN_TRANSACTION_AMOUNT_KOBO: 'Minimum Transaction',
  MAX_TRANSACTION_AMOUNT_KOBO: 'Maximum Transaction',
  REFUND_POLICY_MATRIX: 'Refund Policy Rules',
  PAYMENT_WINDOW_MINUTES: 'Payment Window',
  INSPECTION_WINDOW_MIN_HOURS: 'Inspection Window (Min)',
  INSPECTION_WINDOW_MAX_HOURS: 'Inspection Window (Max)',
  INSPECTION_WINDOW_BY_CATEGORY: 'Inspection by Category',
  AUTO_RELEASE_DAYS: 'Auto-Release Period',
  DISPUTE_EVIDENCE_WINDOW_HOURS: 'Dispute Evidence Window',
  DISPUTE_AUTO_ESCALATION_DAYS: 'Dispute Auto-Escalation',
  APPEAL_WINDOW_HOURS: 'Appeal Window',
  APPEAL_ELIGIBLE_MIN_KOBO: 'Appeal Minimum Amount',
  PAYMENT_LINK_DEFAULT_EXPIRY_DAYS: 'Payment Link Expiry',
  PENDING_PAYMENT_REMINDER_INTERVAL_HOURS: 'Payment Reminder Interval',
  PROVIDER_PAYSTACK_ENABLED: 'Paystack Enabled',
  PROVIDER_PAYSTACK_PRIORITY: 'Paystack Priority',
  PROVIDER_ROUTING_MODE: 'Provider Routing Mode',
  AUTO_FAILOVER_ERROR_RATE_THRESHOLD: 'Auto-Failover Error Threshold',
  AUTO_FAILOVER_TIMEOUT_MS: 'Auto-Failover Timeout',
  WEBHOOK_IDEMPOTENCY_TTL_HOURS: 'Webhook Idempotency Window',
  OUTBOUND_RETRY_MAX_ATTEMPTS: 'Retry Max Attempts',
  OUTBOUND_RETRY_BACKOFF_MS: 'Retry Backoff Delay',
  IDENTITY_ACTIVE_VENDOR: 'Identity Vendor',
  FACE_MATCH_CONFIDENCE_THRESHOLD: 'Face Match Threshold',
  NAME_CROSS_MATCH_SIMILARITY_THRESHOLD: 'Name Match Threshold',
  DOB_MISMATCH_HANDLING: 'DOB Mismatch Policy',
  REGISTRATION_EXPIRY_DAYS: 'Registration Expiry',
  FRAUD_AMOUNT_THRESHOLD_KOBO: 'Fraud Amount Threshold',
  FRAUD_NEW_USER_POINTS: 'New User Risk Points',
  FRAUD_VELOCITY_MAX_TXNS_PER_24H: 'Velocity Limit (24h)',
  FRAUD_DEVIATION_MULTIPLIER: 'Deviation Multiplier',
  FRAUD_LOW_RISK_MAX_SCORE: 'Low Risk Max Score',
  FRAUD_MEDIUM_RISK_MAX_SCORE: 'Medium Risk Max Score',
  FRAUD_HIGH_RISK_MAX_SCORE: 'High Risk Max Score',
  FRAUD_TRUST_SCORE_WEIGHT: 'Trust Score Weight',
  VPN_DETECTION_ENABLED: 'VPN Detection',
  VPN_BLOCKING_MODE: 'VPN Blocking Mode',
  JWT_EXPIRY_MINUTES: 'JWT Expiry',
  REFRESH_TOKEN_LIFETIME_DAYS: 'Refresh Token Lifetime',
  DEVICE_BINDING_REQUIRED: 'Device Binding',
  MAKER_CHECKER_THRESHOLD_KOBO: 'Maker-Checker Threshold',
  PASSWORD_MIN_LENGTH: 'Minimum Password Length',
  PASSWORD_REQUIRE_SPECIAL_CHARS: 'Require Special Characters',
  NOTIFICATION_SMS_ENABLED: 'SMS Notifications',
  NOTIFICATION_EMAIL_ENABLED: 'Email Notifications',
  NOTIFICATION_PUSH_ENABLED: 'Push Notifications',
  DIGEST_FREQUENCY_HOURS: 'Digest Frequency',
  'mock.enabled': 'Mock Mode',
  'mock.default_buyer_email': 'Default Buyer Email',
  'mock.default_seller_email': 'Default Seller Email',
  'mock.default_amount': 'Default Amount',
  'mock.default_description': 'Default Description',
  'mock.default_rider_name': 'Default Rider Name',
  'mock.default_rider_phone': 'Default Rider Phone',
  'mock.step_delay_ms': 'Step Delay',
  'mock.auto_refresh': 'Auto Refresh',
};

const CONFIG_DESCRIPTIONS: Record<string, string> = {
  BUYER_FEE_BPS: 'Percentage charged to buyers (basis points)',
  SELLER_FEE_BPS: 'Percentage charged to sellers (basis points)',
  MIN_TRANSACTION_AMOUNT_KOBO: 'Lowest allowed transaction in kobo',
  MAX_TRANSACTION_AMOUNT_KOBO: 'Highest allowed transaction in kobo',
  REFUND_POLICY_MATRIX: 'JSON rules for refund eligibility',
  PAYMENT_WINDOW_MINUTES: 'Time limit for buyer to complete payment',
  INSPECTION_WINDOW_MIN_HOURS: 'Minimum hours buyer has to inspect goods',
  INSPECTION_WINDOW_MAX_HOURS: 'Maximum hours buyer has to inspect goods',
  INSPECTION_WINDOW_BY_CATEGORY: 'Custom inspection windows per item category',
  AUTO_RELEASE_DAYS: 'Days after which escrow auto-releases funds',
  DISPUTE_EVIDENCE_WINDOW_HOURS: 'Time window to submit dispute evidence',
  DISPUTE_AUTO_ESCALATION_DAYS: 'Days before unresolved disputes escalate',
  APPEAL_WINDOW_HOURS: 'Time window to file an appeal after resolution',
  APPEAL_ELIGIBLE_MIN_KOBO: 'Minimum transaction amount eligible for appeal',
  PAYMENT_LINK_DEFAULT_EXPIRY_DAYS: 'Default expiry for payment links',
  PENDING_PAYMENT_REMINDER_INTERVAL_HOURS: 'How often to remind about pending payments',
  PROVIDER_PAYSTACK_ENABLED: 'Whether Paystack payment provider is active',
  PROVIDER_PAYSTACK_PRIORITY: 'Priority ranking for Paystack routing',
  PROVIDER_ROUTING_MODE: 'How payments are routed to providers',
  AUTO_FAILOVER_ERROR_RATE_THRESHOLD: 'Error rate that triggers automatic failover',
  AUTO_FAILOVER_TIMEOUT_MS: 'Provider timeout before failover kicks in',
  WEBHOOK_IDEMPOTENCY_TTL_HOURS: 'How long webhook IDs are remembered',
  OUTBOUND_RETRY_MAX_ATTEMPTS: 'Maximum retry attempts for failed outbound calls',
  OUTBOUND_RETRY_BACKOFF_MS: 'Delay between retry attempts',
  IDENTITY_ACTIVE_VENDOR: 'Active KYC/identity verification provider',
  FACE_MATCH_CONFIDENCE_THRESHOLD: 'Minimum face match score to pass',
  NAME_CROSS_MATCH_SIMILARITY_THRESHOLD: 'Minimum name similarity for cross-match',
  DOB_MISMATCH_HANDLING: 'How to handle date of birth mismatches',
  REGISTRATION_EXPIRY_DAYS: 'Days before unverified registrations expire',
  FRAUD_AMOUNT_THRESHOLD_KOBO: 'Transaction amount triggering fraud review',
  FRAUD_NEW_USER_POINTS: 'Risk points assigned to new users',
  FRAUD_VELOCITY_MAX_TXNS_PER_24H: 'Max transactions per 24 hours before flagging',
  FRAUD_DEVIATION_MULTIPLIER: 'Multiplier for detecting spending deviations',
  FRAUD_LOW_RISK_MAX_SCORE: 'Score below which risk is considered low',
  FRAUD_MEDIUM_RISK_MAX_SCORE: 'Score below which risk is considered medium',
  FRAUD_HIGH_RISK_MAX_SCORE: 'Score below which risk is considered high',
  FRAUD_TRUST_SCORE_WEIGHT: 'Weight of trust score in fraud calculation',
  VPN_DETECTION_ENABLED: 'Detect VPN/proxy usage on transactions',
  VPN_BLOCKING_MODE: 'How to handle detected VPN connections',
  JWT_EXPIRY_MINUTES: 'Access token lifetime in minutes',
  REFRESH_TOKEN_LIFETIME_DAYS: 'Refresh token lifetime in days',
  DEVICE_BINDING_REQUIRED: 'Require device binding for user accounts',
  MAKER_CHECKER_THRESHOLD_KOBO: 'Amount above which maker-checker approval is needed',
  PASSWORD_MIN_LENGTH: 'Minimum required password length',
  PASSWORD_REQUIRE_SPECIAL_CHARS: 'Require special characters in passwords',
  NOTIFICATION_SMS_ENABLED: 'Enable SMS notifications',
  NOTIFICATION_EMAIL_ENABLED: 'Enable email notifications',
  NOTIFICATION_PUSH_ENABLED: 'Enable push notifications',
  DIGEST_FREQUENCY_HOURS: 'How often to send notification digests',
};

export function configDisplayName(key: string): string {
  return CONFIG_DISPLAY_NAMES[key] || key.replace(/[-_.]/g, ' ').replace(/\b\w/g, (c) => c.toUpperCase());
}

export function configDescription(key: string, fallback?: string): string {
  return CONFIG_DESCRIPTIONS[key] || fallback || '';
}

export function maskSecretValue(val?: string): string {
  if (!val) return '****';
  return '****' + String(val).slice(-4);
}
