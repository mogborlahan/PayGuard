// PayGuard Admin — small shared UI primitives.

import { useEffect, useRef, useState, type ReactNode } from 'react';

export function Spinner() {
  return <div className="loading"><div className="spinner" /></div>;
}

export function Badge({ className = 'badge-gray', children }: { className?: string; children: ReactNode }) {
  return <span className={`badge ${className}`}>{children}</span>;
}

export function Modal({
  title,
  onClose,
  children,
  width = 720,
}: {
  title?: ReactNode;
  onClose: () => void;
  children: ReactNode;
  width?: number;
}) {
  return (
    <div className="modal-overlay" onMouseDown={(e) => { if (e.target === e.currentTarget) onClose(); }}>
      <div className="modal" style={{ width, maxWidth: '94vw', maxHeight: '92vh', display: 'flex', flexDirection: 'column' }}>
        {title !== undefined && (
          <div className="modal-head">
            <h3 style={{ margin: 0 }}>{title}</h3>
            <button className="close-btn" onClick={onClose} title="Close">×</button>
          </div>
        )}
        <div className="modal-body">{children}</div>
      </div>
    </div>
  );
}

// Tiny toast host. Imperative API keeps call sites simple. An optional action
// renders a clickable link inside the toast (e.g. "View audit log" after a
// destructive action), so confirmation and follow-up stay one click apart.
type ToastAction = { label: string; onClick: () => void };
type Toast = { id: number; message: string; kind: 'info' | 'success' | 'error' | 'warning'; action?: ToastAction };
let pushToast: ((t: Omit<Toast, 'id'>) => void) | null = null;

export function toast(message: string, kind: Toast['kind'] = 'info', action?: ToastAction) {
  pushToast?.({ message, kind, action });
}

export function Toaster() {
  const [items, setItems] = useState<Toast[]>([]);
  const counter = useRef(0);

  useEffect(() => {
    pushToast = (t) => {
      const id = ++counter.current;
      setItems((prev) => [...prev, { ...t, id }]);
      setTimeout(() => setItems((prev) => prev.filter((i) => i.id !== id)), 3200);
    };
    return () => { pushToast = null; };
  }, []);

  return (
    <div className="toast-container">
      {items.map((t) => (
        <div key={t.id} className={`toast ${t.kind}`}>
          <span>{t.message}</span>
          {t.action && (
            <button
              className="toast-action"
              style={{ marginLeft: 10, background: 'none', border: 'none', color: 'inherit', textDecoration: 'underline', cursor: 'pointer', font: 'inherit', padding: 0 }}
              onClick={t.action.onClick}
            >
              {t.action.label}
            </button>
          )}
        </div>
      ))}
    </div>
  );
}

export function ConfirmButton({
  onConfirm,
  message,
  children,
  className = 'btn btn-sm btn-outline',
}: {
  onConfirm: () => void;
  message: string;
  children: ReactNode;
  className?: string;
}) {
  return (
    <button
      className={className}
      onClick={() => { if (window.confirm(message)) onConfirm(); }}
    >
      {children}
    </button>
  );
}