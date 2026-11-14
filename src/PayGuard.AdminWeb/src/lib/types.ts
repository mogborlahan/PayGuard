// PayGuard Admin — API types (mirror the AdminApi DTOs consumed by the vanilla SPA).

export interface AdminUser {
  adminId: string;
  roles: string[];
  mustChangePassword?: boolean;
  name?: string;
}

export type DisputeStatus =
  | 'Open'
  | 'UnderReview'
  | 'Escalated'
  | 'Resolved'
  | 'Dismissed'
  | 'Finalized';

export interface DisputeListItem {
  id: string;
  transactionReference: string;
  status: DisputeStatus;
  reason?: string;
  openedBy?: string;
  openedByName?: string;
  openedByEmail?: string;
  createdAt: string;
  severity?: number;
}

export interface PendingRuling {
  id: string;
  approvalCount: number;
  requiredApprovals: number;
  resolutionType: number;
  buyerBps?: number | null;
  sellerBps?: number | null;
  faultParty?: number;
  severity?: number;
  resolution?: string;
  createdAt?: string;
  isMine?: boolean;
}

export interface EvidenceItem {
  id: string;
  description?: string;
  uploadedBy?: string;
  uploadedAt?: string;
  fileUrl?: string;
  fileHash?: string;
}

export interface ChatMessage {
  id: string;
  senderId?: string;
  senderName?: string;
  message: string;
  isAdminMessage?: boolean;
  createdAt?: string;
  flagged?: boolean;
  flaggedReason?: string;
  disputeId?: string;
}

export interface TxnContext {
  id: string;
  buyerId?: string;
  buyerName?: string;
  buyerEmail?: string;
  sellerId?: string;
  sellerName?: string;
  sellerEmail?: string;
  description?: string;
  escrowAmount?: number;
  amount?: number;
  currency?: string;
  deliveryFee?: number;
  status?: string;
  displayStatus?: string;
  createdAt?: string;
  fundedAt?: string;
  deliveredAt?: string;
}

export interface DisputeDetail extends DisputeListItem {
  transactionId: string;
  transactionReference: string;
  transaction?: TxnContext;
  escalated?: boolean;
  appealed?: boolean;
  evidenceDeadline?: string;
  slaDeadline?: string;
  riskFlags?: string[];
  pendingRuling?: PendingRuling;
  resolutionType?: number;
  resolutionBuyerBps?: number | null;
  resolutionSellerBps?: number | null;
  resolution?: string;
  severity?: number;
  faultParty?: number;
  resolvedByName?: string;
  resolvedBy?: string;
  resolvedAt?: string;
  adminNotes?: string;
  evidence: EvidenceItem[];
  messages: ChatMessage[];
  evidenceMerkleRoot?: string;
}

export interface DashboardMetrics {
  totalUsers: number;
  activeUsers: number;
  totalTransactions: number;
  completedTransactions: number;
  activeDisputes: number;
  pendingKycReviews: number;
  totalEscrowVolume: number;
  pendingEscrowVolume?: number;
  platformRevenue: number;
  successfulPayments: number;
  totalPayments: number;
  averageSettlementVelocityHours?: number | null;
  activeSessions?: number;
  pendingPayouts?: number;
  pendingPayoutVolume?: number;
  totalTelephonyCalls?: number;
  totalTelephonyCost?: number;
  averageCostPerCall?: number;
}

export interface DashboardTrendPoint {
  date: string;
  transactions: number;
  volume: number;
  newUsers: number;
  disputes: number;
}

export interface DashboardTrendResult {
  period: 'daily' | 'weekly' | 'monthly';
  data: DashboardTrendPoint[];
}

export interface ErrorTrends {
  unresolvedCount?: number;
  totalErrors?: number;
  dailyTrends?: { date?: string; count?: number }[];
}

export interface PaymentOpsHealth {
  byStatus?: { status: string; count: number }[];
  staleSubmittedCount?: number;
}

export interface PaymentOp {
  id: string;
  disputeId?: string;
  opType?: string;
  status: string;
  providerReference?: string;
  attemptCount: number;
  transactionId?: string;
  idempotencyKey?: string;
  lastError?: string;
  submittedAt?: string;
  confirmedAt?: string;
  payloadJson?: string;
}

export interface ReconciliationAnomaly {
  id: string;
  anomalyType: string;
  details?: string;
  transactionId?: string;
  disputeId?: string;
  detectedAt?: string;
}

export interface TransactionListItem {
  id: string;
  reference: string;
  buyerId?: string;
  buyerName?: string;
  sellerId?: string;
  sellerName?: string;
  amount: number;
  status: string;
  createdAt?: string;
}

export interface TransactionDetail extends TransactionListItem {
  buyerEmail?: string;
  buyerPhone?: string;
  sellerEmail?: string;
  sellerPhone?: string;
  currency?: string;
  description?: string;
  displayStatus?: string;
  fundedAt?: string;
  deliveredAt?: string;
  releasedAt?: string;
  deliveryStatus?: string;
  riderName?: string;
  riderPhone?: string;
  payoutTransferRef?: string;
  payoutFailedReason?: string;
  payoutSettledAt?: string;
  refundedAt?: string;
  events?: { createdAt?: string; fromStatus?: string; toStatus?: string; reason?: string }[];
}

export interface DeliveryRecord {
  status?: string;
  dispatchType?: string;
  riderOrBusName?: string;
  riderOrBusPhone?: string;
  pickupStationName?: string;
  pickupStationAddress?: string;
  formalCourierName?: string;
  formalCourierTrackingCode?: string;
  handoffPhotoUrl?: string;
  dispatchedAt?: string;
  confirmedAt?: string;
  stillWaitingPingCount?: number;
  lastStillWaitingPing?: string;
  pinAttemptCount?: number;
  deliveryAttemptCount?: number;
  flaggedForReview?: boolean;
  flaggedReviewReason?: string;
  lockedReason?: string;
  reissueCount?: number;
  hasReissueAvailable?: boolean;
}

export interface KycDocument {
  id: string;
  userId: string;
  documentType: string;
  status: string;
  createdAt?: string;
}

export interface AuditLogEntry {
  adminName?: string;
  userName?: string;
  adminId?: string;
  userId?: string;
  action: string;
  entityType?: string;
  entityId?: string;
  actorType?: string;
  source?: string;
  createdAt?: string;
}

export interface AuditRetention {
  retentionDays: number;
  outsideRetentionCount: number;
  totalRecords: number;
}

export interface AuditChainVerification {
  isValid: boolean;
  verifiedRecords: number;
  totalRecords: number;
  mismatchedRecords: number;
}

export interface AuditExportResult {
  exportId: string;
  manifestHash: string;
  signature: string;
  recordCount: number;
  signatureAlgorithm: string;
  chainVerification?: AuditChainVerification;
}

export interface ErrorEvent {
  id: string;
  severity: string;
  source: string;
  category: string;
  message: string;
  correlationId?: string;
  createdAt: string;
  isResolved?: boolean;
  status?: string;
  resolutionNote?: string;
  exceptionType?: string;
  stackTrace?: string;
  userId?: string;
}

export interface ErrorTrends {
  totalErrors?: number;
  unresolvedCount?: number;
  categoryBreakdown?: { category: string; count: number; criticalCount: number }[];
  dailyTrends?: { date?: string; count?: number }[];
}

export interface AppUser {
  id: string;
  firstName?: string;
  lastName?: string;
  email?: string;
  phoneNumber?: string;
  kycStatus?: string;
  trustScore?: number | null;
  isDisabled?: boolean;
  roles?: string[];
  createdAt?: string;
  lastLoginAt?: string;
}

export interface SessionInfo {
  id: string;
  name?: string;
  email?: string;
  activeRole?: string;
  status: string;
  currentJtiLegacy?: boolean;
  deviceLabel?: string;
  ipAddress?: string;
  createdAt?: string;
  lastActivityAt?: string;
  absoluteExpiresAt?: string;
  revokedBy?: string;
}

export interface PaymentRecord {
  id: string;
  reference?: string;
  amount: number;
  currency?: string;
  status: string;
  createdAt?: string;
}

export interface ApprovalRequest {
  id: string;
  requestType: string;
  transactionId?: string;
  amount?: number;
  requestedBy?: string;
  reason?: string;
  createdAt?: string;
  status?: string;
  reviewedBy?: string;
  reviewedAt?: string;
  rejectionReason?: string | null;
  /**
   * Structured intent for a Tier 2/3 config change: the key and the value the maker
   * proposed. Absent on transaction approvals and on requests created before the
   * columns existed (those cannot be applied and must be re-submitted).
   */
  configKey?: string | null;
  proposedValue?: string | null;
  /** Set on the approve response for config changes: what was actually applied. */
  appliedMessage?: string | null;
}

export interface KybSeller {
  id: string;
  firstName?: string;
  lastName?: string;
  email?: string;
  monthlyVolume: number;
  transactionCount: number;
  lastTransactionDate?: string;
}

export interface EscrowRule {
  id: string;
  label: string;
  fromStatusCode: number;
  transitionName: string;
  toStatusCode: number;
  isEnabled: boolean;
  isOverride?: boolean;
  notes?: string;
}

export interface ConfigItem {
  id: string;
  key: string;
  value: string;
  description?: string;
  category?: string;
  tier: number;
  version: number;
  valueType?: string;
  isSecret?: boolean;
}

/**
 * Result of a config write. `status` is `applied` or `pending_approval` — a Tier 2/3 change
 * is queued, not live, until a second SuperAdmin approves it, and reporting it as saved would
 * tell an operator a kill switch (or the emergency bypass token) is in force when it is not.
 */
export interface ConfigChangeResponse {
  key: string;
  currentValue: string;
  tier: number;
  version: number;
  status: 'applied' | 'pending_approval' | string;
  approvalId?: string | null;
  message?: string | null;
  proposedValue?: string | null;
}

export interface ConfigHistoryEntry {
  newVersion: number;
  oldValueMasked?: string;
  newValueMasked?: string;
  action?: string;
  approvalStatus?: string;
  changedAt?: string;
  reason?: string;
}

export interface LockdownStatus {
  activeAspects: number;
  message?: string;
  aspects: Record<string, { enabled: boolean; updatedAt?: string }>;
}

export interface MockStatus {
  enabled: boolean;
  configs?: { key: string; value?: string }[];
  mockTransactionCount?: number;
  riders?: { id: string; name: string }[];
  testData?: Record<string, unknown>;
}

export interface BreakGlassSession {
  id: string;
  aspect: string;
  status: string;
  isDrill?: boolean;
  isActive?: boolean;
  reason?: string;
  createdAt?: string;
  expiresAt?: string;
  revocationReason?: string;
}

export interface AdapterProviderInfo {
  name: string;
  healthy: boolean;
  enabled: boolean;
  priority: number;
}

export interface AdapterGroup {
  activeProvider?: string;
  routingMode?: string;
  providers: AdapterProviderInfo[];
}

export interface AdapterStatus {
  payment?: AdapterGroup;
  identity?: AdapterGroup;
  ivr?: AdapterGroup;
  email?: AdapterGroup;
}