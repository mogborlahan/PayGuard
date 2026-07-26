/**
 * PayGuard API Service
 *
 * Axios-based HTTP client for communicating with the PayGuard.Web backend.
 * Handles authentication tokens, request/response interceptors, and
 * endpoints for KYC verification status and document submission.
 */

import axios, {AxiosInstance, AxiosError} from 'axios';

import {API_BASE_URL} from '../config';

/** PayGuard API base URL with /api suffix */
const BASE_URL = `${API_BASE_URL}/api`;

interface ApiErrorResponse {
  error?: string;
  message?: string;
  title?: string;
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

    // Response interceptor: normalize errors
    this.client.interceptors.response.use(
      response => response,
      (error: AxiosError<ApiErrorResponse>) => {
        const message =
          error.response?.data?.error ||
          error.response?.data?.message ||
          error.response?.data?.title ||
          error.message ||
          'An unexpected error occurred';
        return Promise.reject(new Error(message));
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

  // ── Escrow / Payment Links ────────────────────────────────────────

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
