// PayGuard Admin — live dispute conversation over SignalR (A10, parity with
// admin.js R6). One HubConnection per session; join/leave per open dispute.
// Every path degrades to REST fallback in the caller when `live` is false.

import { useCallback, useEffect, useRef, useState } from 'react';
import * as signalR from '@microsoft/signalr';
import { getToken } from '../lib/auth';
import { hubBaseUrl } from '../lib/format';
import type { ChatMessage } from '../lib/types';

interface LiveState {
  live: boolean;
  locked: boolean;
  typing: string | null;
}

let sharedHub: signalR.HubConnection | null = null;
let activeDisputeId: string | null = null;

const listeners = new Set<() => void>();
let liveState: LiveState = { live: false, locked: false, typing: null };

function emit() {
  listeners.forEach((l) => l());
}

function notify(newState: Partial<LiveState>) {
  liveState = { ...liveState, ...newState };
  emit();
}

function normalize(raw: Record<string, unknown>): ChatMessage {
  return {
    id: (raw.id ?? raw.Id) as string,
    senderId: (raw.senderId ?? raw.SenderId) as string | undefined,
    message: (raw.message ?? raw.Message) as string,
    isAdminMessage: (raw.isAdminMessage ?? raw.IsAdminMessage) as boolean | undefined,
    createdAt: (raw.createdAt ?? raw.CreatedAt) as string | undefined,
    flagged: (raw.flagged ?? raw.Flagged) as boolean | undefined,
    flaggedReason: (raw.flaggedReason ?? raw.FlaggedReason) as string | undefined,
  };
}

async function ensureHub(): Promise<signalR.HubConnection | null> {
  if (sharedHub) return sharedHub;
  const hub = new signalR.HubConnectionBuilder()
    .withUrl(`${hubBaseUrl()}/hubs/dispute-chat`, { accessTokenFactory: () => getToken() || '' })
    .withAutomaticReconnect([0, 2000, 5000, 10000, 30000])
    .configureLogging(signalR.LogLevel.Warning)
    .build();

  hub.on('NewMessage', (raw: Record<string, unknown>) => {
    const m = normalize(raw);
    if (m.disputeId && m.disputeId !== activeDisputeId) return;
    onNewMessage?.(m);
  });
  hub.on('userTyping', (raw: Record<string, unknown>) => {
    const m = normalize(raw);
    if (m.disputeId && m.disputeId !== activeDisputeId) return;
    const mine = String(m.senderId ?? '').toLowerCase() === (myAdminId || '').toLowerCase();
    notify({ typing: mine ? null : (m.isAdminMessage ? 'PayGuard is typing…' : 'The other side is typing…') });
  });
  hub.on('chat:locked', (raw: Record<string, unknown>) => {
    const m = normalize(raw);
    if (m.disputeId && m.disputeId !== activeDisputeId) return;
    notify({ locked: true });
  });
  hub.on('Error', (err: unknown) => {
    if (err) console.warn('[dispute-chat]', err);
  });
  hub.onreconnected(async () => {
    if (activeDisputeId) {
      try {
        await hub.invoke('JoinDisputeGroup', activeDisputeId);
        notify({ live: true });
      } catch {
        notify({ live: false });
      }
    }
  });
  hub.onclose(() => notify({ live: false }));

  sharedHub = hub;
  try {
    await hub.start();
  } catch {
    /* REST fallback — auto-reconnect retries */
  }
  return hub;
}

let onNewMessage: ((m: ChatMessage) => void) | null = null;
let myAdminId = '';

/**
 * Connects to the dispute chat hub and joins `disputeId`. Returns live state
 * plus send/typing helpers. Set `adminId` once (the current admin's id) so
 * typing from self is suppressed.
 */
export function useDisputeChat(disputeId: string | null, adminId: string) {
  const [state, setState] = useState<LiveState>(liveState);
  const disputeRef = useRef<string | null>(null);

  useEffect(() => {
    listeners.add(sync);
    return () => { listeners.delete(sync); };
  }, []);

  function sync() {
    setState({ ...liveState });
  }

  // Keep latest dispute id + admin id for hub callbacks.
  useEffect(() => {
    disputeRef.current = disputeId;
    myAdminId = adminId || myAdminId;
  }, [disputeId, adminId]);

  useEffect(() => {
    if (!disputeId) {
      if (activeDisputeId) {
        void leave(activeDisputeId);
        activeDisputeId = null;
      }
      notify({ live: false, typing: null });
      return;
    }
    activeDisputeId = disputeId;
    void (async () => {
      const hub = await ensureHub();
      if (!hub || hub.state !== signalR.HubConnectionState.Connected) {
        notify({ live: false });
        return;
      }
      try {
        await hub.invoke('JoinDisputeGroup', disputeId);
        notify({ live: true });
      } catch {
        notify({ live: false });
      }
    })();
    return () => {
      if (activeDisputeId === disputeId) {
        activeDisputeId = null;
        notify({ live: false, typing: null });
        void leave(disputeId);
      }
    };
  }, [disputeId]);

  const send = useCallback(async (message: string): Promise<boolean> => {
    const id = disputeRef.current;
    if (!id) return false;
    const hub = sharedHub;
    if (hub && liveState.live && hub.state === signalR.HubConnectionState.Connected) {
      try {
        await hub.invoke('SendMessage', id, message);
        return true;
      } catch {
        return false;
      }
    }
    return false;
  }, []);

  const typing = useCallback(async (isTyping: boolean) => {
    const id = disputeRef.current;
    const hub = sharedHub;
    if (!id || !hub || !liveState.live || hub.state !== signalR.HubConnectionState.Connected) return;
    try {
      await hub.invoke('UserTyping', id, isTyping);
    } catch {
      /* best-effort */
    }
  }, []);

  const lockChat = useCallback(async (): Promise<boolean> => {
    const id = disputeRef.current;
    const hub = sharedHub;
    if (!id || !hub || !liveState.live || hub.state !== signalR.HubConnectionState.Connected) return false;
    try {
      await hub.invoke('LockChat', id);
      notify({ locked: true });
      return true;
    } catch {
      return false;
    }
  }, []);

  return {
    live: state.live,
    locked: state.locked,
    typingLine: state.typing,
    send,
    typing,
    lockChat,
    onNewMessage: (fn: (m: ChatMessage) => void) => { onNewMessage = fn; },
  };
}

async function leave(id: string) {
  const hub = sharedHub;
  if (hub && hub.state === signalR.HubConnectionState.Connected) {
    try {
      await hub.invoke('LeaveDisputeGroup', id);
    } catch {
      /* best-effort */
    }
  }
}