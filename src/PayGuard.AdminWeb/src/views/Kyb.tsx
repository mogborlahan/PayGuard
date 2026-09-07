// PayGuard Admin — KYB Threshold (A12 parity): sellers over the monthly volume
// threshold without KYB verification.

import { useEffect, useState } from 'react';
import { api } from '../lib/api';
import { esc, money, shortId } from '../lib/format';
import type { KybSeller } from '../lib/types';
import { Spinner } from '../components/ui';

export default function Kyb() {
  const [sellers, setSellers] = useState<KybSeller[] | null>(null);

  useEffect(() => {
    void (async () => {
      try {
        const list = await api.get<KybSeller[]>('/kyb/threshold-sellers');
        setSellers(Array.isArray(list) ? list : []);
      } catch {
        setSellers([]);
      }
    })();
  }, []);

  return (
    <div>
      <div className="section-header">
        <h2>KYB Threshold Sellers</h2>
        {sellers && (
          <p className="section-subtitle">
            Sellers exceeding ₦20M monthly volume without KYB verification — {sellers.length} found
          </p>
        )}
      </div>
      {!sellers ? <Spinner /> : sellers.length === 0 ? (
        <p className="text-muted">No sellers have hit the ₦20M monthly threshold without completing KYB.</p>
      ) : (
        <div className="table-container">
          <table>
            <thead><tr><th>ID</th><th>Name</th><th>Email</th><th>Monthly Volume</th><th>Txns</th><th>Last Txn</th></tr></thead>
            <tbody>
              {sellers.map((s) => (
                <tr key={s.id}>
                  <td><code style={{ fontSize: 11 }}>{shortId(s.id)}</code></td>
                  <td>{esc(s.firstName)} {esc(s.lastName)}</td>
                  <td>{esc(s.email)}</td>
                  <td>{money(s.monthlyVolume)}</td>
                  <td>{s.transactionCount}</td>
                  <td>{s.lastTransactionDate ? new Date(s.lastTransactionDate).toLocaleDateString() : '-'}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </div>
  );
}