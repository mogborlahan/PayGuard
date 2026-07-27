/**
 * PayGuard API Service
 *
 * Axios-based HTTP client for communicating with the PayGuard.Web backend.
 * Handles authentication tokens, request/response interceptors, and
 * endpoints for KYC verification status and document submission.
 *
 * Error Handling:
 * - Parses PayGuard's standardized ErrorCatalog response format
 *   (errorCode, message, retryable, correlationId, nextAction)
 * - Detects system lockdown status (503 + specific error codes)
 * - Exposes lockdown state so UI can show banners
 */

import axios, {AxiosInstance, AxiosError} from 'axios';

import {API_BASE_URL} from '../config';

/** PayGuard API base URL with /api suffix */
const BASE_URL = `${API_BASE_URL}/api`;

/**
 * Standardized error response from PayGuard's ExceptionHandlingMiddleware
 * using the centralized ErrorCatalog.
 */
interface ApiErrorResponse {
  error?: string;
  message?: string;
  title?: string;
  /** ErrorCatalog error code (e.g. CONFLICT, VALIDATION_ERROR, DB_ERROR) */
  errorCode?: string;
  /** Whether the operation can be retried safely */
  retryable?: boolean;
  /** Correlation ID for tracing the request across services */
  correlationId?: string;
  /** Suggested next action (e.g. REVIEW_INPUT, RETRY_LATER, CONTACT_SUPPORT) */
  nextAction?: string;
}

/**
 * Parsed error details extracted from the ErrorCatalog response.
 */
export interface ApiError {
  message: string;
  errorCode?: string;
  retryable: boolean;
  correlationId?: string;
  nextAction?: string;
  /** True if the error indicates the system is in lockdown */
  isLockdown: boolean;
  /** HTTP status code */
  status?: number;
}

/** Global lockdown state – UI can check this to show banners */
export interface LockdownStatus {
  active: boolean;
  aspects: string[];
  message?: string;
}

export let globalLockdownStatus: LockdownStatus = {
  active: false,
  aspects: [],
};

/**
 * Notify listeners (UI components) when lockdown status changes.
 * Subscribe via `onLockdownChange(callback)` and unsubscribe via the returned function.
 */
type LockdownListener = (status: LockdownStatus) => void;
const lockdownListeners = new Set<LockdownListener>();

export function onLockdownChange(listener: LockdownListener): () => void {
  lockdownListeners.add(listener);
  return () => lockdownListeners.delete(listener);
}

function updateLockdownStatus(status: LockdownStatus) {
  globalLockdownStatus = status;
  lockdownListeners.forEach(l => l(status));
}

class PayGuardApi {
  private client: AxiosInstance;
  private token: string | null = null;

  constructor() {
    this.client = axios.create({
      baseURL: BASE_URL,
      timeout: 15000,
      headers: {
        'Content-Type': 'application/json',
      },
    });

    // Request interceptor: attach auth token
    this.client.interceptors.request.use(
      config => {
        if (this.token) {
          config.headers.Authorization = `Bearer ${this.token}`;
        }
        return config;
      },
      error => Promise.reject(error),
    );

    // Response interceptor: normalize errors with ErrorCatalog support
    this.client.interceptors.response.use(
      response => response,
      (error: AxiosError<ApiErrorResponse>) => {
        const status = error.response?.status;
        const data = error.response?.data;

        // Extract standardized error fields from ErrorCatalog response
        const errorCode = data?.errorCode;
        const rawMessage =
          data?.message ||
          data?.error ||
          data?.title ||
          error.message ||
          'An unexpected error occurred';
        const retryable = data?.retryable ?? false;
        const correlationId = data?.correlationId;
        const nextAction = data?.nextAction;

        // Detect lockdown: 503 Service Unavailable with specific error codes
        const isLockdown =
          status === 503 &&
          (errorCode === 'SERVICE_UNAVAILABLE' ||
           errorCode === 'LOCKDOWN' ||
           rawMessage.toLowerCase().includes('lockdown') ||
           rawMessage.toLowerCase().includes('temporarily unavailable'));

        if (isLockdown) {
          updateLockdownStatus({
            active: true,
            aspects: ['system'],
            message: rawMessage,
          });
        }

        // Build enhanced ApiError with all metadata
        const apiError: ApiError = {
          message: rawMessage,
          errorCode,
          retryable,
          correlationId,
          nextAction,
          isLockdown,
          status,
        };

        return Promise.reject(apiError);
      },
    );
  }

  /** Set the JWT access token for authenticated requests */
  setToken(token: string | null): void {
    this.token = token;
  }

  /** Generic POST request (for endpoints without a dedicated method) */
  async post(path: string, data?: any) {
    const res = await this.client.post(path, data);
    return res.data;
  }

  // ── Auth ─────────────────────────────────────────────────────────

  /** Get authenticated user profile (includes escrow IDs, KYC status, trust score) */
  async getProfile() {
    const res = await this.client.get('/v1/auth/profile');
    return res.data;
  }

  // ── KYC ──────────────────────────────────────────────────────────

  /** Get KYC verification status (NIN, BVN, Face Match, Trust Score) */
  async getKycStatus() {
    const res = await this.client.get('/v1/kyc/verification-status');
    return res.data;
  }

  /** Get simple KYC documents status */
  async getKycDocuments() {
    const res = await this.client.get('/v1/kyc/documents');
    return res.data;
  }

  /** Submit a KYC document */
  async submitKycDocument(documentType: string, fileUrl: string) {
    const res = await this.client.post('/v1/kyc/documents', { documentType, fileUrl });
    return res.data;
  }

  /** Resubmit a rejected/expired KYC document */
  async resubmitKycDocument(documentId: string, documentType: string, fileUrl: string) {
    const res = await this.client.post(`/v1/kyc/documents/${documentId}/resubmit`, { documentType, fileUrl });
    return res.data;
  }

  /** Verify NIN (basic) */
  async verifyNin(ninNumber: string) {
    const res = await this.client.post('/v1/kyc/verify-nin', { ninNumber });
    return res.data;
  }

  /** Verify NIN + Face Match in a single combined call (optimized) */
  async verifyNinWithFace(ninNumber: string, selfieUrl: string) {
    const res = await this.client.post('/v1/kyc/verify-nin-with-face', {
      ninNumber,
      selfieUrl,
    });
    return res.data;
  }

  /** Verify BVN (basic) */
  async verifyBvn(bvnNumber: string) {
    const res = await this.client.post('/v1/kyc/verify-bvn', {bvnNumber});
    return res.data;
  }

  /** Verify BVN + Face Match in a single combined call (optimized) */
  async verifyBvnWithFace(bvnNumber: string, selfieUrl: string) {
    const res = await this.client.post('/v1/kyc/verify-bvn-with-face', {
      bvnNumber,
      selfieUrl,
    });
    return res.data;
  }

  /** Set up payout bank account */
  async setBankAccount(bankName: string, accountNumber: string, accountName?: string) {
    const res = await this.client.post('/v1/kyc/bank-account', {
      bankName,
      accountNumber,
      accountName: accountName || null,
    });
    return res.data;
  }

  // ── Escrow Transactions ───────────────────────────────────────────

  /**
   * Resolve an Escrow ID to a user's verified identity.
   * Returns { id, firstName, lastName, trustBand, trustScore }
   */
  async resolveEscrowId(escrowId: string) {
    const clean = escrowId.replace(/-/g, '').trim();
    const res = await this.client.get(`/v1/escrow/resolve/${clean}`);
    return res.data;
  }

  /** Create a new escrow transaction */
  async createTransaction(params: {
    sellerId: string;
    amount: number;
    currency?: string;
    description: string;
    timelineDays?: number;
  }) {
    const res = await this.client.post('/escrow', {
      sellerId: params.sellerId,
      amount: params.amount,
      currency: params.currency || 'NGN',
      description: params.description,
      timelineDays: params.timelineDays || 7,
    });
    return res.data;
  }

  // ── Payment Links ───────────────────────────────────────────────

  /**
   * Helper: makes a GET request and retries once on failure (1s delay).
   * Returns the response data on success, or null if both attempts fail.
   */
  private async getWithRetry<T>(path: string): Promise<T | null> {
    try {
      return (await this.client.get<T>(path)).data;
    } catch (firstErr) {
      console.warn(`[API] GET ${path} failed, retrying in 1s...`, firstErr);
      await new Promise(r => setTimeout(r, 1000));
      try {
        return (await this.client.get<T>(path)).data;
      } catch (secondErr) {
        console.warn(`[API] GET ${path} retry also failed`, secondErr);
        return null;
      }
    }
  }

  /** List the authenticated user's escrow transactions. Retries once on failure. */
  async getTransactions() {
    return this.getWithRetry<any[]>('/v1/escrow');
  }

  /** List the authenticated seller's payment links. Retries once on failure. */
  async getPaymentLinks() {
    return this.getWithRetry<any[]>('/v1/payment-links');
  }

  /** Get payment link analytics for the authenticated seller. Retries once on failure. */
  async getPaymentLinksAnalytics() {
    return this.getWithRetry<any>('/v1/payment-links/analytics');
  }

  // ── Disputes ───────────────────────────────────────────────────────

  /** List the authenticated user's disputes. Retries once on failure. */
  async getDisputes() {
    return this.getWithRetry<any[]>('/v1/dispute');
  }

  /** Get a single dispute by ID */
  async getDispute(id: string) {
    const res = await this.client.get(`/v1/dispute/${id}`);
    return res.data;
  }

  /** Open a dispute on a transaction */
  async openDispute(transactionId: string, reason: string) {
    const res = await this.client.post('/v1/dispute', { transactionId, reason });
    return res.data;
  }

  /** Add a message to a dispute thread */
  async addDisputeMessage(disputeId: string, message: string) {
    const res = await this.client.post(`/v1/dispute/${disputeId}/messages`, { message });
    return res.data;
  }

  /** Get messages for a dispute thread */
  async getDisputeMessages(disputeId: string) {
    const res = await this.client.get(`/v1/dispute/${disputeId}/messages`);
    return res.data;
  }

  /** Add evidence to a dispute */
  async addDisputeEvidence(disputeId: string, fileUrl: string, description?: string) {
    const res = await this.client.post(`/v1/dispute/${disputeId}/evidence`, { fileUrl, description });
    return res.data;
  }

  // ── Transaction Detail / Delivery ─────────────────────────────────

  /** Get a single transaction with full detail (timeline events, parties) */
  async getTransactionDetail(id: string) {
    const res = await this.client.get(`/v1/escrow/${id}`);
    return res.data;
  }

  /** Get delivery record by transaction ID */
  async getDeliveryByTransaction(transactionId: string) {
    try {
      const res = await this.client.get(`/v1/delivery/by-transaction/${transactionId}`);
      return res.data;
    } catch (_) {
      return null;
    }
  }

  /** Fund an escrow transaction (buyer) */
  async fundTransaction(id: string) {
    const res = await this.client.post(`/v1/escrow/${id}/fund`);
    return res.data;
  }

  /** Release funds to seller */
  async releaseTransactionFunds(id: string, settlementRef: string) {
    const res = await this.client.post(`/v1/escrow/${id}/release`, { settlementRef });
    return res.data;
  }

  /** Cancel a transaction */
  async cancelTransaction(id: string, reason: string) {
    const res = await this.client.post(`/v1/escrow/${id}/cancel`, { reason });
    return res.data;
  }

  /** Submit delivery dispatch details (seller) */
  async submitDispatch(
    id: string,
    params: {
      dispatchType: string;
      riderOrBusName: string;
      riderOrBusPhone: string;
      pickupStationName?: string | null;
      pickupStationAddress?: string | null;
      formalCourierName?: string | null;
      formalCourierTrackingCode?: string | null;
      handoffPhotoUrl?: string | null;
      informalAcknowledged?: boolean;
    },
  ) {
    const res = await this.client.post(`/v1/escrow/${id}/start-delivery`, params);
    return res.data;
  }

  // ── Return / Refund Flow ────────────────────────────────────────────

  /** Get return record by transaction ID */
  async getReturnByTransaction(transactionId: string) {
    try {
      const res = await this.client.get(`/v1/delivery/${transactionId}/return`);
      return res.data;
    } catch (_) {
      return null;
    }
  }

  /** Submit return dispatch details (buyer returning item) */
  async submitReturnDispatch(
    transactionId: string,
    params: {
      riderOrBusName: string;
      riderOrBusPhone: string;
      pickupStationName?: string | null;
      handoffPhotoUrl: string;
      handoffPhotoTakenAt?: string;
    },
  ) {
    const res = await this.client.post(`/v1/delivery/${transactionId}/submit-return`, params);
    return res.data;
  }

  /** Confirm return receipt by PIN (seller) */
  async confirmReturnReceipt(transactionId: string, pin: string) {
    const res = await this.client.post(`/v1/delivery/${transactionId}/confirm-return`, { pin });
    return res.data;
  }

  /** Dispute return condition (seller) */
  async disputeReturnCondition(transactionId: string) {
    const res = await this.client.post(`/v1/delivery/${transactionId}/dispute-return`);
    return res.data;
  }

  /** Ping still-waiting (buyer extends overdue timer) */
  async pingStillWaiting(transactionId: string) {
    const res = await this.client.post(`/v1/delivery/${transactionId}/still-waiting`);
    return res.data;
  }

  /** Confirm delivery by 6-digit PIN (buyer) */
  async confirmDeliveryByPin(transactionId: string, pin: string) {
    const res = await this.client.post(`/v1/delivery/${transactionId}/confirm-delivery`, { pin });
    return res.data;
  }

}

export const api = new PayGuardApi();
export default api;
