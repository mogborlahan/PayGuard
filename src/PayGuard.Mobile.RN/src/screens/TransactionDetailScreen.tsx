/**
 * Transaction Detail Screen
 *
 * Shows full escrow transaction detail including:
 * - Stat cards (Amount, Status, Reference)
 * - Escrow timeline (created → funded → delivered → released)
 * - Delivery status (rider info, dispatch/confirmation dates)
 * - Dispute / fund / release action buttons for active transactions
 */

import React, {useState, useEffect, useCallback} from 'react';
import {
  View,
  Text,
  StyleSheet,
  ScrollView,
  TouchableOpacity,
  ActivityIndicator,
  TextInput,
  Modal,
  Platform,
  RefreshControl,
  Alert,
  Linking,
} from 'react-native';
import type {NativeStackScreenProps} from '@react-navigation/native-stack';
import type {RootStackParamList} from '../../App';
import api from '../services/api';

// Delivery overdue timeout: 48 hours from dispatch by default
const DELIVERY_TIMEOUT_HOURS = 48;

type Props = NativeStackScreenProps<RootStackParamList, 'TransactionDetail'>;

const statusColor = (s: string) => {
  switch (s) {
    case 'Released': case 'Completed': return '#00C853';
    case 'AwaitingFunding': case 'Pending': return '#F59E0B';
    case 'Funded': case 'InProgress': return '#635BFF';
    case 'Delivered': case 'BuyerAccepted': return '#3B82F6';
    case 'Disputed': return '#FF3B30';
    case 'Cancelled': case 'Refunded': case 'Closed': return '#94A3B8';
    default: return '#64748B';
  }
};

const statusLabel = (s: string) => {
  switch (s) {
    case 'AwaitingFunding': return 'Awaiting Funding';
    case 'Funded': return 'Funded';
    case 'InProgress': return 'In Progress';
    case 'Delivered': return 'Delivered';
    case 'Disputed': return 'Disputed';
    case 'Released': return 'Released';
    case 'Cancelled': return 'Cancelled';
    case 'Refunded': return 'Refunded';
    case 'Closed': return 'Closed';
    case 'BuyerAccepted': return 'Buyer Accepted';
    case 'AwaitingBuyerAccept': return 'Awaiting Buyer';
    default: return s || 'Unknown';
  }
};

const formatCountdown = (ms: number): string => {
  const totalHours = Math.floor(ms / 3600000);
  const days = Math.floor(totalHours / 24);
  const hours = totalHours % 24;
  const minutes = Math.floor((ms % 3600000) / 60000);
  if (days > 0) return `${days}d ${hours}h ${minutes}m`;
  if (hours > 0) return `${hours}h ${minutes}m`;
  return `${minutes}m remaining`;
};

const TransactionDetailScreen: React.FC<Props> = ({navigation, route}) => {
  const {transactionId} = route.params;
  const [txn, setTxn] = useState<any | null>(null);
  const [delivery, setDelivery] = useState<any | null>(null);
  const [loading, setLoading] = useState(true);
  const [refreshing, setRefreshing] = useState(false);

  // Dispute form modal
  const [showDisputeModal, setShowDisputeModal] = useState(false);
  const [disputeReason, setDisputeReason] = useState('');
  const [disputeSubmitting, setDisputeSubmitting] = useState(false);

  // Fund/release cancel modal
  const [showActionModal, setShowActionModal] = useState(false);
  const [actionType, setActionType] = useState<'fund' | 'release' | 'cancel'>('fund');
  const [actionRef, setActionRef] = useState('');
  const [actionSubmitting, setActionSubmitting] = useState(false);

  // Dispatch modal state
  const [showDispatchModal, setShowDispatchModal] = useState(false);
  const [dispType, setDispType] = useState('InformalRider');
  const [dispRiderName, setDispRiderName] = useState('');
  const [dispRiderPhone, setDispRiderPhone] = useState('');
  const [dispStationName, setDispStationName] = useState('');
  const [dispStationAddr, setDispStationAddr] = useState('');
  const [dispCourierName, setDispCourierName] = useState('');
  const [dispTrackingCode, setDispTrackingCode] = useState('');
  const [dispPhotoUrl, setDispPhotoUrl] = useState('');
  const [dispAck, setDispAck] = useState(false);
  const [dispSubmitting, setDispSubmitting] = useState(false);

  // Return flow state
  const [ret, setRet] = useState<any | null>(null);
  const [userId, setUserId] = useState<string | null>(null);
  const [showReturnDispatchModal, setShowReturnDispatchModal] = useState(false);
  const [retRiderName, setRetRiderName] = useState('');
  const [retRiderPhone, setRetRiderPhone] = useState('');
  const [retStation, setRetStation] = useState('');
  const [retPhotoUrl, setRetPhotoUrl] = useState('');
  const [retSubmitting, setRetSubmitting] = useState(false);
  const [showReturnPinModal, setShowReturnPinModal] = useState(false);
  const [retPin, setRetPin] = useState('');
  const [retPinSubmitting, setRetPinSubmitting] = useState(false);

  // Delivery PIN confirmation state
  const [showDeliveryPinModal, setShowDeliveryPinModal] = useState(false);
  const [delPin, setDelPin] = useState('');
  const [delPinSubmitting, setDelPinSubmitting] = useState(false);

  // Delivery countdown timer
  const [timeRemaining, setTimeRemaining] = useState<number | null>(null);

  // Receipt summary modal
  const [showReceiptModal, setShowReceiptModal] = useState(false);

  const loadDetail = useCallback(async (pullRefresh?: boolean) => {
    try {
      if (pullRefresh) setRefreshing(true);
      else setLoading(true);
      const [detail, del, returnRec, profile] = await Promise.all([
        api.getTransactionDetail(transactionId),
        api.getDeliveryByTransaction(transactionId),
        api.getReturnByTransaction(transactionId),
        api.getProfile(),
      ]);
      setTxn(detail);
      setDelivery(del);
      setRet(returnRec);
      setUserId(profile?.id || null);
    } catch (err: any) {
      console.warn('Failed to load transaction:', err.message);
    } finally {
      setLoading(false);
      setRefreshing(false);
    }
  }, [transactionId]);

  useEffect(() => {
    loadDetail();
  }, [loadDetail]);

  // Delivery countdown: recalculate every 30 seconds when delivery is active (dispatched but not confirmed)
  useEffect(() => {
    if (!delivery?.dispatchedAt || delivery?.confirmedAt) {
      setTimeRemaining(null);
      return;
    }
    const calcRemaining = () => {
      const deadline = new Date(delivery.dispatchedAt).getTime() + DELIVERY_TIMEOUT_HOURS * 60 * 60 * 1000;
      const remaining = deadline - Date.now();
      setTimeRemaining(remaining);
    };
    calcRemaining();
    const interval = setInterval(calcRemaining, 30000); // update every 30s
    return () => clearInterval(interval);
  }, [delivery?.dispatchedAt, delivery?.confirmedAt]);

  const handleAction = useCallback(async () => {
    setActionSubmitting(true);
    try {
      if (actionType === 'fund') {
        await api.fundTransaction(transactionId);
        Alert.alert('Success', 'Escrow funded! Funds are now held securely.');
      } else if (actionType === 'release') {
        if (!actionRef.trim()) {
          Alert.alert('Error', 'Please enter a settlement reference');
          setActionSubmitting(false);
          return;
        }
        await api.releaseTransactionFunds(transactionId, actionRef.trim());
        Alert.alert('Success', 'Funds released to seller!');
      } else if (actionType === 'cancel') {
        await api.cancelTransaction(transactionId, actionRef.trim() || 'Cancelled by user');
        Alert.alert('Success', 'Transaction cancelled.');
      }
      setShowActionModal(false);
      setActionRef('');
      loadDetail();
    } catch (err: any) {
      Alert.alert('Error', err.message || 'Action failed');
    } finally {
      setActionSubmitting(false);
    }
  }, [actionType, actionRef, transactionId, loadDetail]);

  const handleOpenDispute = useCallback(async () => {
    if (!disputeReason.trim()) {
      Alert.alert('Error', 'Please describe the issue');
      return;
    }
    setDisputeSubmitting(true);
    try {
      await api.openDispute(transactionId, disputeReason.trim());
      Alert.alert('Dispute Opened', 'An admin will review your dispute.');
      setShowDisputeModal(false);
      setDisputeReason('');
      loadDetail();
    } catch (err: any) {
      Alert.alert('Error', err.message || 'Failed to open dispute');
    } finally {
      setDisputeSubmitting(false);
    }
  }, [transactionId, disputeReason, loadDetail]);

  const handleSubmitDispatch = useCallback(async () => {
    if (!dispRiderName.trim()) {
      Alert.alert('Error', 'Please enter the rider name');
      return;
    }
    if (!dispRiderPhone.trim()) {
      Alert.alert('Error', 'Please enter the rider phone');
      return;
    }
    if (dispType === 'InformalRider' && !dispAck) {
      Alert.alert('Error', 'Please acknowledge the informal rider warning');
      return;
    }
    setDispSubmitting(true);
    try {
      await api.submitDispatch(transactionId, {
        dispatchType: dispType,
        riderOrBusName: dispRiderName.trim(),
        riderOrBusPhone: dispRiderPhone.trim(),
        pickupStationName: dispStationName.trim() || null,
        pickupStationAddress: dispStationAddr.trim() || null,
        formalCourierName: dispCourierName.trim() || null,
        formalCourierTrackingCode: dispTrackingCode.trim() || null,
        handoffPhotoUrl: dispPhotoUrl.trim() || null,
        informalAcknowledged: dispType === 'InformalRider' ? dispAck : false,
      });
      Alert.alert('Success', 'Delivery dispatch submitted!');
      setShowDispatchModal(false);
      loadDetail();
    } catch (err: any) {
      Alert.alert('Error', err.message || 'Dispatch failed');
    } finally {
      setDispSubmitting(false);
    }
  }, [transactionId, dispType, dispRiderName, dispRiderPhone, dispStationName, dispStationAddr, dispCourierName, dispTrackingCode, dispPhotoUrl, dispAck, loadDetail]);

  const handleSubmitReturn = useCallback(async () => {
    if (!retRiderName.trim()) {
      Alert.alert('Error', 'Please enter the rider name');
      return;
    }
    if (!retRiderPhone.trim()) {
      Alert.alert('Error', 'Please enter the rider phone');
      return;
    }
    if (!retPhotoUrl.trim()) {
      Alert.alert('Error', 'Handoff photo URL is required for returns');
      return;
    }
    setRetSubmitting(true);
    try {
      await api.submitReturnDispatch(transactionId, {
        riderOrBusName: retRiderName.trim(),
        riderOrBusPhone: retRiderPhone.trim(),
        pickupStationName: retStation.trim() || null,
        handoffPhotoUrl: retPhotoUrl.trim(),
        handoffPhotoTakenAt: new Date().toISOString(),
      });
      Alert.alert('Success', 'Return dispatched! PIN sent to seller.');
      setShowReturnDispatchModal(false);
      loadDetail();
    } catch (err: any) {
      Alert.alert('Error', err.message || 'Return dispatch failed');
    } finally {
      setRetSubmitting(false);
    }
  }, [transactionId, retRiderName, retRiderPhone, retStation, retPhotoUrl, loadDetail]);

  const handleConfirmReturn = useCallback(async () => {
    const pin = retPin.trim();
    if (!pin || pin.length !== 6 || !/^[0-9]{6}$/.test(pin)) {
      Alert.alert('Error', 'Please enter a valid 6-digit PIN');
      return;
    }
    setRetPinSubmitting(true);
    try {
      await api.confirmReturnReceipt(transactionId, pin);
      Alert.alert('Success', 'Return confirmed! Refund will proceed.');
      setShowReturnPinModal(false);
      setRetPin('');
      loadDetail();
    } catch (err: any) {
      Alert.alert('Error', err.message || 'PIN confirmation failed');
    } finally {
      setRetPinSubmitting(false);
    }
  }, [transactionId, retPin, loadDetail]);

  const handleDisputeReturnCondition = useCallback(async () => {
    try {
      await api.disputeReturnCondition(transactionId);
      Alert.alert('Dispute Filed', 'Return condition disputed. Admin will review.');
      loadDetail();
    } catch (err: any) {
      Alert.alert('Error', err.message || 'Failed to dispute return condition');
    }
  }, [transactionId, loadDetail]);

  const handlePingStillWaiting = useCallback(async () => {
    try {
      await api.pingStillWaiting(transactionId);
      Alert.alert('Still Waiting', 'Your ping has been recorded. The overdue timer has been extended.');
      loadDetail();
    } catch (err: any) {
      Alert.alert('Error', err.message || 'Failed to ping');
    }
  }, [transactionId, loadDetail]);

  const handleConfirmDelivery = useCallback(async () => {
    const pin = delPin.trim();
    if (!pin || pin.length !== 6 || !/^[0-9]{6}$/.test(pin)) {
      Alert.alert('Error', 'Please enter a valid 6-digit PIN');
      return;
    }
    setDelPinSubmitting(true);
    try {
      await api.confirmDeliveryByPin(transactionId, pin);
      setShowDeliveryPinModal(false);
      setDelPin('');
      await loadDetail();
      setShowReceiptModal(true);
    } catch (err: any) {
      Alert.alert('Error', err.message || 'PIN confirmation failed');
    } finally {
      setDelPinSubmitting(false);
    }
  }, [transactionId, delPin, loadDetail]);

  if (loading) {
    return (
      <View style={styles.centered}>
        <ActivityIndicator size="large" color="#635BFF" />
        <Text style={styles.loadingText}>Loading transaction...</Text>
      </View>
    );
  }

  if (!txn) {
    return (
      <View style={styles.centered}>
        <Text style={styles.loadingText}>Could not load transaction.</Text>
        <TouchableOpacity style={styles.retryBtn} onPress={() => loadDetail()}>
          <Text style={styles.retryBtnText}>Retry</Text>
        </TouchableOpacity>
      </View>
    );
  }

  const isActive = !['Released', 'Cancelled', 'Refunded', 'Closed'].includes(txn.status);
  const isBuyer = userId !== null && txn.buyerId === userId;
  const isSeller = userId !== null && txn.sellerId === userId;
  const canFund = txn.status === 'AwaitingFunding';
  const canRelease = txn.status === 'Delivered' || txn.status === 'BuyerAccepted';
  const canCancel = txn.status === 'AwaitingFunding';
  const canDispute = isActive && txn.status !== 'Disputed';
  const canDispatch = txn.status === 'Funded' || txn.status === 'InProgress';
  const canConfirmDelivery = delivery && delivery.status === 'DispatchSubmitted' && txn.status === 'InProgress' && isBuyer;
  const canStillWait = delivery && delivery.status === 'DispatchSubmitted' && txn.status === 'InProgress' && isBuyer;
  const canSubmitReturn = ret && ret.status === 'ReturnRequired' && isBuyer;
  const canConfirmReturn = ret && ret.status === 'ReturnDispatchSubmitted' && isSeller;
  const canDisputeReturn = ret && (ret.status === 'ReturnDispatchSubmitted' || ret.status === 'ReturnReceiptConfirmed') && isSeller && !ret.sellerDisputedCondition;
  const events: any[] = Array.isArray(txn.events) ? txn.events : [];

  // Build timeline steps from events
  const timelineSteps = [
    {key: 'Created', label: 'Created', date: txn.createdAt},
    {key: 'Funded', label: 'Funded', date: txn.fundedAt},
    {key: 'Delivered', label: 'Delivered', date: txn.deliveredAt},
    {key: 'Released', label: 'Released', date: txn.releasedAt},
  ];

  return (
    <ScrollView
      style={styles.container}
      contentContainerStyle={styles.content}
      refreshControl={
        <RefreshControl refreshing={refreshing} onRefresh={() => loadDetail(true)} />
      }>
      {/* Stat Cards Row */}
      <View style={styles.cardsGrid}>
        <View style={styles.statCard}>
          <View style={styles.cardHeader}>
            <View style={[styles.cardIcon, {backgroundColor: '#635BFF20'}]}>
              <Text style={[styles.cardIconText, {color: '#635BFF'}]}>₦</Text>
            </View>
            <Text style={styles.cardLabel}>Amount</Text>
          </View>
          <Text style={[styles.cardValue, {color: '#635BFF', fontSize: 20}]}>
            {txn.currency || 'NGN'} {Number(txn.amount || 0).toLocaleString()}
          </Text>
        </View>

        <View style={styles.statCard}>
          <View style={styles.cardHeader}>
            <View style={[styles.cardIcon, {backgroundColor: statusColor(txn.status) + '20'}]}>
              <Text style={[styles.cardIconText, {color: statusColor(txn.status)}]}>●</Text>
            </View>
            <Text style={styles.cardLabel}>Status</Text>
          </View>
          <View style={{flex: 1, justifyContent: 'center', alignItems: 'center', paddingVertical: 6}}>
            <Text style={[styles.statusBadgeText, {color: statusColor(txn.status), backgroundColor: statusColor(txn.status) + '15', borderRadius: 8, overflow: 'hidden', paddingHorizontal: 10, paddingVertical: 4}]}>
              {statusLabel(txn.status)}
            </Text>
          </View>
        </View>

        <View style={styles.statCard}>
          <View style={styles.cardHeader}>
            <View style={[styles.cardIcon, {backgroundColor: '#94A3B820'}]}>
              <Text style={[styles.cardIconText, {color: '#94A3B8'}]}>#</Text>
            </View>
            <Text style={styles.cardLabel}>Reference</Text>
          </View>
          <Text style={[styles.cardValue, {color: '#0A2540', fontSize: 14, fontFamily: Platform.OS === 'ios' ? 'Menlo' : 'monospace'}]}>
            {txn.reference || txn.id?.substring(0, 8) || '-'}
          </Text>
        </View>
      </View>

      {/* Description */}
      {txn.description && (
        <View style={styles.card}>
          <Text style={styles.sectionTitle}>Description</Text>
          <Text style={styles.description}>{txn.description}</Text>
        </View>
      )}

      {/* Delivery Status */}
      {delivery && delivery.status !== 'AwaitingDispatch' && (
        <View style={styles.card}>
          <Text style={styles.sectionTitle}>Delivery</Text>
          <View style={styles.deliveryRow}>
            <Text style={styles.deliveryLabel}>Status</Text>
            <Text style={[styles.deliveryValue, {color: statusColor(delivery.status)}]}>
              {delivery.status || 'Dispatched'}
            </Text>
          </View>
          {/* Delivery Countdown Timer */}
          {delivery.dispatchedAt && !delivery.confirmedAt && timeRemaining !== null && (
            <View style={styles.countdownRow}>
              <Text style={styles.deliveryLabel}>
                {timeRemaining > 0 ? 'Time Remaining' : 'Status'}
              </Text>
              <View style={styles.countdownRight}>
                <View style={[
                  styles.countdownBadge,
                  {backgroundColor: timeRemaining > 12 * 3600000 ? '#D1FAE5' : timeRemaining > 2 * 3600000 ? '#FEF3C7' : '#FEE2E2'},
                ]}>
                  <Text style={[
                    styles.countdownText,
                    {color: timeRemaining > 12 * 3600000 ? '#065F46' : timeRemaining > 2 * 3600000 ? '#92400E' : '#991B1B'},
                  ]}>
                    {timeRemaining > 0
                      ? formatCountdown(timeRemaining)
                      : 'OVERDUE'
                    }
                  </Text>
                </View>
              </View>
            </View>
          )}
          {delivery.riderOrBusName && (
            <View style={styles.deliveryRow}>
              <Text style={styles.deliveryLabel}>Rider</Text>
              <Text style={styles.deliveryValue}>{delivery.riderOrBusName}</Text>
            </View>
          )}
          {delivery.riderOrBusPhone && (
            <View style={styles.deliveryRow}>
              <Text style={styles.deliveryLabel}>Phone</Text>
              <Text style={styles.deliveryValue}>{delivery.riderOrBusPhone}</Text>
            </View>
          )}
          {delivery.dispatchedAt && (
            <View style={styles.deliveryRow}>
              <Text style={styles.deliveryLabel}>Dispatched</Text>
              <Text style={styles.deliveryValue}>
                {new Date(delivery.dispatchedAt).toLocaleDateString('en-US', {month: 'short', day: 'numeric', hour: '2-digit', minute: '2-digit'})}
              </Text>
            </View>
          )}
          {delivery.confirmedAt && (
            <View style={styles.deliveryRow}>
              <Text style={styles.deliveryLabel}>Confirmed</Text>
              <Text style={styles.deliveryValue}>
                {new Date(delivery.confirmedAt).toLocaleDateString('en-US', {month: 'short', day: 'numeric', hour: '2-digit', minute: '2-digit'})}
              </Text>
            </View>
          )}
          {delivery.dispatchType && (
            <View style={styles.deliveryRow}>
              <Text style={styles.deliveryLabel}>Type</Text>
              <Text style={styles.deliveryValue}>{delivery.dispatchType}</Text>
            </View>
          )}
        </View>
      )}

      {/* Return Details */}
      {ret && (
        <View style={styles.card}>
          <Text style={styles.sectionTitle}>Return Details</Text>
          <View style={styles.deliveryRow}>
            <Text style={styles.deliveryLabel}>Status</Text>
            <Text style={[styles.deliveryValue, {color: statusColor(ret.status)}]}>{ret.status}</Text>
          </View>
          {ret.faultParty && (
            <View style={styles.deliveryRow}>
              <Text style={styles.deliveryLabel}>Fault</Text>
              <Text style={styles.deliveryValue}>{ret.faultParty}</Text>
            </View>
          )}
          {ret.costResponsibility && (
            <View style={styles.deliveryRow}>
              <Text style={styles.deliveryLabel}>Cost</Text>
              <Text style={styles.deliveryValue}>{ret.costResponsibility}</Text>
            </View>
          )}
          {ret.returnDeadline && (
            <View style={styles.deliveryRow}>
              <Text style={styles.deliveryLabel}>Deadline</Text>
              <Text style={styles.deliveryValue}>
                {new Date(ret.returnDeadline).toLocaleDateString('en-US', {month: 'short', day: 'numeric', hour: '2-digit', minute: '2-digit'})}
              </Text>
            </View>
          )}
          {ret.riderOrBusName && (
            <View style={styles.deliveryRow}>
              <Text style={styles.deliveryLabel}>Rider</Text>
              <Text style={styles.deliveryValue}>{ret.riderOrBusName}</Text>
            </View>
          )}
          {ret.riderOrBusPhone && (
            <View style={styles.deliveryRow}>
              <Text style={styles.deliveryLabel}>Phone</Text>
              <Text style={styles.deliveryValue}>{ret.riderOrBusPhone}</Text>
            </View>
          )}
          {ret.handoffPhotoUrl && (
            <View style={styles.deliveryRow}>
              <Text style={styles.deliveryLabel}>Photo</Text>
              <Text style={[styles.deliveryValue, {color: '#635BFF'}]} onPress={() => Linking.openURL(ret.handoffPhotoUrl)}>
                View Photo ↗
              </Text>
            </View>
          )}
          {ret.dispatchedAt && (
            <View style={styles.deliveryRow}>
              <Text style={styles.deliveryLabel}>Dispatched</Text>
              <Text style={styles.deliveryValue}>
                {new Date(ret.dispatchedAt).toLocaleDateString('en-US', {month: 'short', day: 'numeric', hour: '2-digit', minute: '2-digit'})}
              </Text>
            </View>
          )}
          {ret.confirmedAt && (
            <View style={styles.deliveryRow}>
              <Text style={styles.deliveryLabel}>Confirmed</Text>
              <Text style={styles.deliveryValue}>
                {new Date(ret.confirmedAt).toLocaleDateString('en-US', {month: 'short', day: 'numeric', hour: '2-digit', minute: '2-digit'})}
              </Text>
            </View>
          )}
          {ret.sellerDisputedCondition && (
            <View style={styles.deliveryRow}>
              <Text style={styles.deliveryLabel}>Condition</Text>
              <Text style={[styles.deliveryValue, {color: '#FF3B30'}]}>Disputed</Text>
            </View>
          )}
        </View>
      )}

      {/* Escrow Timeline */}
      <View style={styles.card}>
        <Text style={styles.sectionTitle}>Escrow Timeline</Text>
        {timelineSteps.map((step, i) => {
          const isPast = !!step.date;
          return (
            <View key={step.key} style={styles.timelineStep}>
              <View style={styles.timelineLeft}>
                <View style={[styles.timelineDot, {backgroundColor: isPast ? statusColor(step.key === 'Created' ? 'AwaitingFunding' : step.key) : '#E5E7EB'}]} />
                {i < timelineSteps.length - 1 && <View style={[styles.timelineLine, {backgroundColor: isPast ? statusColor(step.key === 'Created' ? 'AwaitingFunding' : step.key) : '#E5E7EB'}]} />}
              </View>
              <View style={styles.timelineContent}>
                <Text style={[styles.timelineLabel, {color: isPast ? '#0A2540' : '#94A3B8'}]}>{step.label}</Text>
                {step.date && (
                  <Text style={styles.timelineDate}>
                    {new Date(step.date).toLocaleDateString('en-US', {month: 'short', day: 'numeric', year: 'numeric', hour: '2-digit', minute: '2-digit'})}
                  </Text>
                )}
              </View>
            </View>
          );
        })}
      </View>

      {/* Event History */}
      {events.length > 0 && (
        <View style={styles.card}>
          <Text style={styles.sectionTitle}>Event History ({events.length})</Text>
          {events.map((ev: any, i: number) => (
            <View key={ev.id || i} style={styles.eventRow}>
              <View style={styles.eventColors}>
                <View style={[styles.eventFrom, {backgroundColor: statusColor(ev.fromStatus || '') + '20'}]}>
                  <Text style={[styles.eventStatusText, {color: statusColor(ev.fromStatus || '')}]}>{ev.fromStatus || '-'}</Text>
                </View>
                <Text style={styles.eventArrow}>→</Text>
                <View style={[styles.eventTo, {backgroundColor: statusColor(ev.toStatus || '') + '20'}]}>
                  <Text style={[styles.eventStatusText, {color: statusColor(ev.toStatus || '')}]}>{ev.toStatus || '-'}</Text>
                </View>
              </View>
              <View style={styles.eventMeta}>
                {ev.reason && <Text style={styles.eventReason}>{ev.reason}</Text>}
                <Text style={styles.eventDate}>
                  {ev.createdAt ? new Date(ev.createdAt).toLocaleDateString('en-US', {month: 'short', day: 'numeric', hour: '2-digit', minute: '2-digit'}) : ''}
                </Text>
              </View>
            </View>
          ))}
        </View>
      )}

      {/* Action Buttons */}
      {isActive && (
        <View style={styles.actionsCard}>
          <Text style={styles.sectionTitle}>Actions</Text>
          <View style={styles.actionBtnRow}>
            {canFund && (
              <TouchableOpacity
                style={styles.actionBtnPrimary}
                onPress={() => { setActionType('fund'); setActionRef(''); setShowActionModal(true); }}
                activeOpacity={0.8}>
                <Text style={styles.actionBtnText}>Fund Escrow</Text>
              </TouchableOpacity>
            )}
            {canRelease && (
              <TouchableOpacity
                style={styles.actionBtnSuccess}
                onPress={() => { setActionType('release'); setActionRef(''); setShowActionModal(true); }}
                activeOpacity={0.8}>
                <Text style={styles.actionBtnText}>Release Funds</Text>
              </TouchableOpacity>
            )}
            {canDispute && (
              <TouchableOpacity
                style={styles.actionBtnDanger}
                onPress={() => { setDisputeReason(''); setShowDisputeModal(true); }}
                activeOpacity={0.8}>
                <Text style={styles.actionBtnText}>Open Dispute</Text>
              </TouchableOpacity>
            )}
            {canDispatch && !delivery && (
              <TouchableOpacity
                style={styles.actionBtnSuccess}
                onPress={() => {
                  setDispType('InformalRider');
                  setDispRiderName('');
                  setDispRiderPhone('');
                  setDispStationName('');
                  setDispStationAddr('');
                  setDispCourierName('');
                  setDispTrackingCode('');
                  setDispPhotoUrl('');
                  setDispAck(false);
                  setShowDispatchModal(true);
                }}
                activeOpacity={0.8}>
                <Text style={styles.actionBtnText}>Submit Dispatch</Text>
              </TouchableOpacity>
            )}
            {canCancel && (
              <TouchableOpacity
                style={styles.actionBtnOutline}
                onPress={() => { setActionType('cancel'); setActionRef(''); setShowActionModal(true); }}
                activeOpacity={0.8}>
                <Text style={styles.actionBtnOutlineText}>Cancel</Text>
              </TouchableOpacity>
            )}
            {canConfirmDelivery && (
              <TouchableOpacity
                style={styles.actionBtnSuccess}
                onPress={() => { setDelPin(''); setShowDeliveryPinModal(true); }}
                activeOpacity={0.8}>
                <Text style={styles.actionBtnText}>Confirm Delivery</Text>
              </TouchableOpacity>
            )}
            {canStillWait && (
              <TouchableOpacity
                style={[styles.actionBtnOutline, {borderColor: '#F59E0B'}]}
                onPress={handlePingStillWaiting}
                activeOpacity={0.8}>
                <Text style={{color: '#F59E0B', fontSize: 13, fontWeight: '600'}}>Still Waiting</Text>
              </TouchableOpacity>
            )}
            {canSubmitReturn && (
              <TouchableOpacity
                style={[styles.actionBtnPrimary, {backgroundColor: '#F59E0B'}]}
                onPress={() => {
                  setRetRiderName('');
                  setRetRiderPhone('');
                  setRetStation('');
                  setRetPhotoUrl('');
                  setShowReturnDispatchModal(true);
                }}
                activeOpacity={0.8}>
                <Text style={styles.actionBtnText}>Submit Return</Text>
              </TouchableOpacity>
            )}
            {canConfirmReturn && (
              <TouchableOpacity
                style={styles.actionBtnSuccess}
                onPress={() => { setRetPin(''); setShowReturnPinModal(true); }}
                activeOpacity={0.8}>
                <Text style={styles.actionBtnText}>Confirm Return</Text>
              </TouchableOpacity>
            )}
            {canDisputeReturn && (
              <TouchableOpacity
                style={styles.actionBtnDanger}
                onPress={() => {
                  Alert.alert(
                    'Dispute Return Condition',
                    'Are you sure? This will flag the returned item for review. An admin will investigate.',
                    [
                      {text: 'Cancel', style: 'cancel'},
                      {text: 'Dispute', style: 'destructive', onPress: handleDisputeReturnCondition},
                    ],
                  );
                }}
                activeOpacity={0.8}>
                <Text style={styles.actionBtnText}>Dispute Return</Text>
              </TouchableOpacity>
            )}
          </View>
        </View>
      )}

      {/* Dispatch Modal */}
      <Modal visible={showDispatchModal} transparent animationType="slide" onRequestClose={() => setShowDispatchModal(false)}>
        <View style={styles.modalOverlay}>
          <ScrollView style={styles.modal} nestedScrollEnabled>
            <Text style={styles.modalTitle}>Submit Dispatch Details</Text>
            <Text style={styles.modalDesc}>
              Provide the rider or courier information for delivering the item.
            </Text>

            <Text style={styles.inputLabel}>Dispatch Type *</Text>
            <View style={styles.dispTypeRow}>
              {['InformalRider', 'BusPark', 'FormalCourier'].map(type => (
                <TouchableOpacity
                  key={type}
                  style={[styles.dispTypeBtn, dispType === type && styles.dispTypeBtnActive]}
                  onPress={() => setDispType(type)}
                  activeOpacity={0.7}>
                  <Text style={[styles.dispTypeBtnText, dispType === type && styles.dispTypeBtnTextActive]}>
                    {type === 'InformalRider' ? 'Rider' : type === 'BusPark' ? 'Bus Park' : 'Courier'}
                  </Text>
                </TouchableOpacity>
              ))}
            </View>

            <Text style={styles.inputLabel}>Rider / Driver Name *</Text>
            <TextInput style={styles.input} placeholder="e.g. Emeka Nwosu" value={dispRiderName} onChangeText={setDispRiderName} />

            <Text style={styles.inputLabel}>Rider / Driver Phone *</Text>
            <TextInput style={styles.input} placeholder="e.g. 08051234569" keyboardType="phone-pad" value={dispRiderPhone} onChangeText={setDispRiderPhone} />

            {dispType === 'BusPark' && (
              <>
                <Text style={styles.inputLabel}>Pickup Station Name</Text>
                <TextInput style={styles.input} placeholder="e.g. Oshodi Bus Stop" value={dispStationName} onChangeText={setDispStationName} />
                <Text style={styles.inputLabel}>Pickup Station Address</Text>
                <TextInput style={styles.input} placeholder="e.g. Oshodi, Lagos" value={dispStationAddr} onChangeText={setDispStationAddr} />
              </>
            )}

            {dispType === 'FormalCourier' && (
              <>
                <Text style={styles.inputLabel}>Courier Company Name</Text>
                <TextInput style={styles.input} placeholder="e.g. GIG Logistics" value={dispCourierName} onChangeText={setDispCourierName} />
                <Text style={styles.inputLabel}>Tracking Code</Text>
                <TextInput style={styles.input} placeholder="e.g. GIG-123456" value={dispTrackingCode} onChangeText={setDispTrackingCode} />
              </>
            )}

            <Text style={styles.inputLabel}>Handoff Photo URL</Text>
            <TextInput style={styles.input} placeholder="https://example.com/photo.jpg" autoCapitalize="none" keyboardType="url" value={dispPhotoUrl} onChangeText={setDispPhotoUrl} />
            <Text style={styles.inputHint}>Optional — take a photo of the rider receiving the item for proof.</Text>

            {dispType === 'InformalRider' && (
              <TouchableOpacity
                style={styles.ackRow}
                onPress={() => setDispAck(!dispAck)}
                activeOpacity={0.7}>
                <View style={[styles.checkbox, dispAck && styles.checkboxChecked]}>
                  {dispAck && <Text style={styles.checkmark}>✓</Text>}
                </View>
                <Text style={styles.ackText}>
                  I acknowledge that informal riders are not verified by PayGuard. I take responsibility for this delivery method.
                </Text>
              </TouchableOpacity>
            )}

            <View style={styles.modalActions}>
              <TouchableOpacity style={styles.cancelBtn} onPress={() => setShowDispatchModal(false)}>
                <Text style={styles.cancelBtnText}>Cancel</Text>
              </TouchableOpacity>
              <TouchableOpacity style={[styles.primaryBtn, dispSubmitting && styles.btnDisabled, {backgroundColor: '#00C853'}]} onPress={handleSubmitDispatch} disabled={dispSubmitting}>
                {dispSubmitting ? <ActivityIndicator color="#FFF" size="small" /> : <Text style={styles.primaryBtnText}>Submit Dispatch</Text>}
              </TouchableOpacity>
            </View>
          </ScrollView>
        </View>
      </Modal>

      {/* Delivery PIN Confirmation Modal */}
      <Modal visible={showDeliveryPinModal} transparent animationType="slide" onRequestClose={() => setShowDeliveryPinModal(false)}>
        <View style={styles.modalOverlay}>
          <View style={styles.modal}>
            <Text style={styles.modalTitle}>Confirm Delivery</Text>
            <Text style={styles.modalDesc}>
              Enter the 6-digit delivery PIN you received from the rider. Only confirm when you have inspected the item and it matches the description.
            </Text>
            <Text style={styles.inputLabel}>Delivery PIN (6 digits) *</Text>
            <TextInput
              style={[styles.input, {fontSize: 24, letterSpacing: 8, textAlign: 'center', fontFamily: Platform.OS === 'ios' ? 'Menlo' : 'monospace'}]}
              placeholder="000000"
              keyboardType="number-pad"
              maxLength={6}
              value={delPin}
              onChangeText={setDelPin}
            />
            <View style={styles.modalActions}>
              <TouchableOpacity style={styles.cancelBtn} onPress={() => setShowDeliveryPinModal(false)}>
                <Text style={styles.cancelBtnText}>Cancel</Text>
              </TouchableOpacity>
              <TouchableOpacity style={[styles.primaryBtn, delPinSubmitting && styles.btnDisabled, {backgroundColor: '#00C853'}]} onPress={handleConfirmDelivery} disabled={delPinSubmitting}>
                {delPinSubmitting ? <ActivityIndicator color="#FFF" size="small" /> : <Text style={styles.primaryBtnText}>Confirm Delivery</Text>}
              </TouchableOpacity>
            </View>
          </View>
        </View>
      </Modal>

      {/* Return Dispatch Modal */}
      <Modal visible={showReturnDispatchModal} transparent animationType="slide" onRequestClose={() => setShowReturnDispatchModal(false)}>
        <View style={styles.modalOverlay}>
          <ScrollView style={styles.modal} nestedScrollEnabled>
            <Text style={styles.modalTitle}>Submit Return Dispatch</Text>
            <Text style={styles.modalDesc}>
              Please submit return dispatch details. A photo of the handoff is mandatory. Make sure the item is securely packaged.
            </Text>

            <Text style={styles.inputLabel}>Rider / Driver Name *</Text>
            <TextInput style={styles.input} placeholder="e.g. Emeka Nwosu" value={retRiderName} onChangeText={setRetRiderName} />

            <Text style={styles.inputLabel}>Rider / Driver Phone *</Text>
            <TextInput style={styles.input} placeholder="e.g. 08051234569" keyboardType="phone-pad" value={retRiderPhone} onChangeText={setRetRiderPhone} />

            <Text style={styles.inputLabel}>Pickup Station (optional)</Text>
            <TextInput style={styles.input} placeholder="e.g. Oshodi Bus Stop" value={retStation} onChangeText={setRetStation} />

            <Text style={styles.inputLabel}>Handoff Photo URL *</Text>
            <TextInput style={styles.input} placeholder="https://example.com/return-photo.jpg" autoCapitalize="none" keyboardType="url" value={retPhotoUrl} onChangeText={setRetPhotoUrl} />
            <Text style={styles.inputHint}>Include a slip with the transaction reference written on it in the photo.</Text>

            <View style={styles.modalActions}>
              <TouchableOpacity style={styles.cancelBtn} onPress={() => setShowReturnDispatchModal(false)}>
                <Text style={styles.cancelBtnText}>Cancel</Text>
              </TouchableOpacity>
              <TouchableOpacity style={[styles.primaryBtn, retSubmitting && styles.btnDisabled, {backgroundColor: '#F59E0B'}]} onPress={handleSubmitReturn} disabled={retSubmitting}>
                {retSubmitting ? <ActivityIndicator color="#FFF" size="small" /> : <Text style={styles.primaryBtnText}>Submit Return</Text>}
              </TouchableOpacity>
            </View>
          </ScrollView>
        </View>
      </Modal>

      {/* Return PIN Confirmation Modal */}
      <Modal visible={showReturnPinModal} transparent animationType="slide" onRequestClose={() => setShowReturnPinModal(false)}>
        <View style={styles.modalOverlay}>
          <View style={styles.modal}>
            <Text style={styles.modalTitle}>Confirm Return Receipt</Text>
            <Text style={styles.modalDesc}>
              Enter the 6-digit return PIN you received from the buyer. Confirm only after inspecting the returned item.
            </Text>
            <Text style={styles.inputLabel}>Return PIN (6 digits) *</Text>
            <TextInput
              style={[styles.input, {fontSize: 24, letterSpacing: 8, textAlign: 'center', fontFamily: Platform.OS === 'ios' ? 'Menlo' : 'monospace'}]}
              placeholder="000000"
              keyboardType="number-pad"
              maxLength={6}
              value={retPin}
              onChangeText={setRetPin}
            />
            <View style={styles.modalActions}>
              <TouchableOpacity style={styles.cancelBtn} onPress={() => setShowReturnPinModal(false)}>
                <Text style={styles.cancelBtnText}>Cancel</Text>
              </TouchableOpacity>
              <TouchableOpacity style={[styles.primaryBtn, retPinSubmitting && styles.btnDisabled, {backgroundColor: '#00C853'}]} onPress={handleConfirmReturn} disabled={retPinSubmitting}>
                {retPinSubmitting ? <ActivityIndicator color="#FFF" size="small" /> : <Text style={styles.primaryBtnText}>Confirm Receipt</Text>}
              </TouchableOpacity>
            </View>
          </View>
        </View>
      </Modal>

      {/* Dispute Modal */}
      <Modal visible={showDisputeModal} transparent animationType="slide" onRequestClose={() => setShowDisputeModal(false)}>
        <View style={styles.modalOverlay}>
          <View style={styles.modal}>
            <Text style={styles.modalTitle}>Open Dispute</Text>
            <Text style={styles.modalDesc}>Describe the issue with this transaction. An admin will review your case.</Text>
            <Text style={styles.inputLabel}>Reason *</Text>
            <TextInput
              style={[styles.input, styles.textArea]}
              placeholder="Describe the issue in detail..."
              multiline
              numberOfLines={4}
              value={disputeReason}
              onChangeText={setDisputeReason}
            />
            <View style={styles.modalActions}>
              <TouchableOpacity style={styles.cancelBtn} onPress={() => setShowDisputeModal(false)}>
                <Text style={styles.cancelBtnText}>Cancel</Text>
              </TouchableOpacity>
              <TouchableOpacity style={[styles.primaryBtn, disputeSubmitting && styles.btnDisabled]} onPress={handleOpenDispute} disabled={disputeSubmitting}>
                {disputeSubmitting ? <ActivityIndicator color="#FFF" size="small" /> : <Text style={styles.primaryBtnText}>Submit Dispute</Text>}
              </TouchableOpacity>
            </View>
          </View>
        </View>
      </Modal>

      {/* Receipt Summary Modal */}
      <Modal visible={showReceiptModal} transparent animationType="slide" onRequestClose={() => setShowReceiptModal(false)}>
        <View style={styles.receiptOverlay}>
          <ScrollView style={styles.receiptModal}>
            {/* Success Header */}
            <View style={styles.receiptHeader}>
              <View style={styles.receiptCheckCircle}>
                <Text style={styles.receiptCheckmark}>✓</Text>
              </View>
              <Text style={styles.receiptTitle}>Delivery Confirmed!</Text>
              <Text style={styles.receiptSubtitle}>
                {txn?.reference || txn?.id?.substring(0, 8) || ''}
              </Text>
            </View>

            {/* Divider */}
            <View style={styles.receiptDivider} />

            {/* Completed Timeline */}
            <Text style={styles.receiptSectionTitle}>Transaction Flow</Text>
            <View style={styles.receiptTimeline}>
              {[
                {key: 'Created', label: 'Created', date: txn?.createdAt},
                {key: 'Funded', label: 'Funded / Paid', date: txn?.fundedAt},
                {key: 'InProgress', label: 'Dispatched', date: delivery?.dispatchedAt},
                {key: 'Delivered', label: 'Delivered', date: txn?.deliveredAt || delivery?.confirmedAt},
              ].map((step, i) => (
                <View key={step.key} style={styles.receiptTimelineStep}>
                  <View style={styles.receiptTimelineLeft}>
                    <View style={styles.receiptTimelineDot}>
                      <Text style={styles.receiptTimelineCheck}>✓</Text>
                    </View>
                    {i < 3 && <View style={styles.receiptTimelineLine} />}
                  </View>
                  <View style={styles.receiptTimelineContent}>
                    <Text style={styles.receiptTimelineLabel}>{step.label}</Text>
                    {step.date && (
                      <Text style={styles.receiptTimelineDate}>
                        {new Date(step.date).toLocaleDateString('en-US', {month: 'short', day: 'numeric', hour: '2-digit', minute: '2-digit'})}
                      </Text>
                    )}
                  </View>
                </View>
              ))}
            </View>

            {/* Transaction Summary */}
            <View style={styles.receiptCard}>
              <Text style={styles.receiptSectionTitle}>Transaction Summary</Text>
              <View style={styles.receiptRow}>
                <Text style={styles.receiptLabel}>Amount</Text>
                <Text style={styles.receiptValueBold}>
                  {txn?.currency || 'NGN'} {Number(txn?.amount || 0).toLocaleString()}
                </Text>
              </View>
              <View style={styles.receiptRow}>
                <Text style={styles.receiptLabel}>Reference</Text>
                <Text style={[styles.receiptValue, styles.receiptMono]}>
                  {txn?.reference || txn?.id?.substring(0, 8) || '-'}
                </Text>
              </View>
              <View style={styles.receiptRow}>
                <Text style={styles.receiptLabel}>Buyer</Text>
                <Text style={styles.receiptValue}>
                  {txn?.buyerName || txn?.buyerEmail || 'Buyer'}
                </Text>
              </View>
              <View style={styles.receiptRow}>
                <Text style={styles.receiptLabel}>Seller</Text>
                <Text style={styles.receiptValue}>
                  {txn?.sellerName || txn?.sellerEmail || 'Seller'}
                </Text>
              </View>
            </View>

            {/* Delivery Summary */}
            {delivery && (
              <View style={styles.receiptCard}>
                <Text style={styles.receiptSectionTitle}>Delivery Details</Text>
                <View style={styles.receiptRow}>
                  <Text style={styles.receiptLabel}>Rider</Text>
                  <Text style={styles.receiptValue}>{delivery.riderOrBusName || '-'}</Text>
                </View>
                <View style={styles.receiptRow}>
                  <Text style={styles.receiptLabel}>Phone</Text>
                  <Text style={styles.receiptValue}>{delivery.riderOrBusPhone || '-'}</Text>
                </View>
                {delivery.dispatchType && (
                  <View style={styles.receiptRow}>
                    <Text style={styles.receiptLabel}>Type</Text>
                    <Text style={styles.receiptValue}>{delivery.dispatchType}</Text>
                  </View>
                )}
                <View style={styles.receiptRow}>
                  <Text style={styles.receiptLabel}>Dispatched</Text>
                  <Text style={styles.receiptValue}>
                    {delivery.dispatchedAt ? new Date(delivery.dispatchedAt).toLocaleDateString('en-US', {month: 'short', day: 'numeric', hour: '2-digit', minute: '2-digit'}) : '-'}
                  </Text>
                </View>
                <View style={styles.receiptRow}>
                  <Text style={styles.receiptLabel}>Confirmed</Text>
                  <Text style={[styles.receiptValue, {color: '#00C853', fontWeight: '700'}]}>
                    {delivery.confirmedAt ? new Date(delivery.confirmedAt).toLocaleDateString('en-US', {month: 'short', day: 'numeric', hour: '2-digit', minute: '2-digit'}) : 'Just now'}
                  </Text>
                </View>
              </View>
            )}

            {/* Done button */}
            <TouchableOpacity
              style={styles.receiptDoneBtn}
              onPress={() => setShowReceiptModal(false)}
              activeOpacity={0.8}>
              <Text style={styles.receiptDoneBtnText}>Done</Text>
            </TouchableOpacity>
          </ScrollView>
        </View>
      </Modal>

      {/* Fund / Release / Cancel Modal */}
      <Modal visible={showActionModal} transparent animationType="slide" onRequestClose={() => setShowActionModal(false)}>
        <View style={styles.modalOverlay}>
          <View style={styles.modal}>
            <Text style={styles.modalTitle}>
              {actionType === 'fund' ? 'Fund Escrow' : actionType === 'release' ? 'Release Funds' : 'Cancel Transaction'}
            </Text>
            <Text style={styles.modalDesc}>
              {actionType === 'fund'
                ? 'Confirm that you want to fund this escrow transaction. Funds will be held securely.'
                : actionType === 'release'
                ? 'Enter a settlement reference to release funds to the seller.'
                : 'Are you sure you want to cancel this transaction?'}
            </Text>
            {actionType !== 'fund' && (
              <>
                <Text style={styles.inputLabel}>{actionType === 'release' ? 'Settlement Reference' : 'Reason'} *</Text>
                <TextInput
                  style={styles.input}
                  placeholder={actionType === 'release' ? 'e.g. PAYSTACK_REF_123' : 'Why cancel?'}
                  value={actionRef}
                  onChangeText={setActionRef}
                  autoCapitalize="none"
                />
              </>
            )}
            <View style={styles.modalActions}>
              <TouchableOpacity style={styles.cancelBtn} onPress={() => setShowActionModal(false)}>
                <Text style={styles.cancelBtnText}>Cancel</Text>
              </TouchableOpacity>
              <TouchableOpacity
                style={[styles.primaryBtn, actionSubmitting && styles.btnDisabled, actionType === 'cancel' && {backgroundColor: '#FF3B30'}]}
                onPress={handleAction}
                disabled={actionSubmitting}>
                {actionSubmitting ? <ActivityIndicator color="#FFF" size="small" /> : <Text style={styles.primaryBtnText}>{actionType === 'fund' ? 'Confirm Fund' : actionType === 'release' ? 'Release' : 'Confirm Cancel'}</Text>}
              </TouchableOpacity>
            </View>
          </View>
        </View>
      </Modal>
    </ScrollView>
  );
};

const styles = StyleSheet.create({
  container: {flex: 1, backgroundColor: '#F8FAFC'},
  content: {padding: 16, paddingBottom: 40},
  centered: {flex: 1, justifyContent: 'center', alignItems: 'center', backgroundColor: '#F8FAFC'},
  loadingText: {marginTop: 12, color: '#64748B', fontSize: 14},
  retryBtn: {marginTop: 12, backgroundColor: '#635BFF', borderRadius: 10, paddingHorizontal: 20, paddingVertical: 10},
  retryBtnText: {color: '#FFF', fontSize: 14, fontWeight: '600'},

  // Cards grid
  cardsGrid: {flexDirection: 'row', flexWrap: 'wrap', gap: 10, marginBottom: 12},
  statCard: {
    backgroundColor: '#FFFFFF', borderRadius: 14, padding: 14,
    width: Platform.OS === 'web' ? '48%' : '48%', minHeight: 100,
    shadowColor: '#000', shadowOffset: {width: 0, height: 1},
    shadowOpacity: 0.04, shadowRadius: 4, elevation: 1,
  },
  cardHeader: {flexDirection: 'row', alignItems: 'center', gap: 8},
  cardIcon: {width: 26, height: 26, borderRadius: 8, justifyContent: 'center', alignItems: 'center'},
  cardIconText: {fontSize: 13, fontWeight: '700'},
  cardLabel: {fontSize: 10, fontWeight: '600', color: '#64748B', textTransform: 'uppercase', letterSpacing: 0.3},
  cardValue: {flex: 1, textAlign: 'center', textAlignVertical: 'center', fontWeight: '700', includeFontPadding: false, paddingVertical: 6},

  // Card
  card: {backgroundColor: '#FFFFFF', borderRadius: 14, padding: 16, marginBottom: 12,
    shadowColor: '#000', shadowOffset: {width: 0, height: 1}, shadowOpacity: 0.04, shadowRadius: 4, elevation: 1,},
  sectionTitle: {fontSize: 14, fontWeight: '600', color: '#0A2540', marginBottom: 8},
  description: {fontSize: 13, color: '#475569', lineHeight: 19},

  // Status badge
  statusBadgeText: {fontSize: 12, fontWeight: '600', alignSelf: 'flex-start'},

  // Delivery
  deliveryRow: {flexDirection: 'row', justifyContent: 'space-between', paddingVertical: 6, borderBottomWidth: 1, borderBottomColor: '#F1F5F9'},
  deliveryLabel: {fontSize: 13, color: '#64748B'},
  deliveryValue: {fontSize: 13, fontWeight: '500', color: '#0A2540'},
  countdownRow: {
    flexDirection: 'row', justifyContent: 'space-between', alignItems: 'center',
    paddingVertical: 10, borderBottomWidth: 1, borderBottomColor: '#F1F5F9',
  },
  countdownRight: {flexDirection: 'row', alignItems: 'center', gap: 8},
  countdownBadge: {
    borderRadius: 8, paddingHorizontal: 10, paddingVertical: 4,
  },
  countdownText: {fontSize: 13, fontWeight: '700', fontFamily: Platform.OS === 'ios' ? 'Menlo' : 'monospace'},

  // Timeline
  timelineStep: {flexDirection: 'row', marginBottom: 0},
  timelineLeft: {width: 24, alignItems: 'center'},
  timelineDot: {width: 12, height: 12, borderRadius: 6, marginTop: 4},
  timelineLine: {width: 2, flex: 1, marginVertical: 2},
  timelineContent: {flex: 1, paddingLeft: 10, paddingBottom: 16},
  timelineLabel: {fontSize: 14, fontWeight: '600'},
  timelineDate: {fontSize: 11, color: '#94A3B8', marginTop: 2},

  // Event history
  eventRow: {paddingVertical: 6, borderBottomWidth: 1, borderBottomColor: '#F1F5F9'},
  eventColors: {flexDirection: 'row', alignItems: 'center'},
  eventFrom: {borderRadius: 6, paddingHorizontal: 8, paddingVertical: 2},
  eventTo: {borderRadius: 6, paddingHorizontal: 8, paddingVertical: 2},
  eventStatusText: {fontSize: 11, fontWeight: '600'},
  eventArrow: {marginHorizontal: 6, color: '#94A3B8', fontSize: 12},
  eventMeta: {marginTop: 4},
  eventReason: {fontSize: 11, color: '#64748B'},
  eventDate: {fontSize: 10, color: '#94A3B8', marginTop: 2},

  // Action buttons
  actionsCard: {backgroundColor: '#FFFFFF', borderRadius: 14, padding: 16, marginBottom: 12,
    shadowColor: '#000', shadowOffset: {width: 0, height: 1}, shadowOpacity: 0.04, shadowRadius: 4, elevation: 1,},
  actionBtnRow: {flexDirection: 'row', flexWrap: 'wrap', gap: 8, marginTop: 4},
  actionBtnPrimary: {
    backgroundColor: '#635BFF', borderRadius: 10, paddingHorizontal: 16, paddingVertical: 12, flex: 1, minWidth: 120, alignItems: 'center',
  },
  actionBtnSuccess: {
    backgroundColor: '#00C853', borderRadius: 10, paddingHorizontal: 16, paddingVertical: 12, flex: 1, minWidth: 120, alignItems: 'center',
  },
  actionBtnDanger: {
    backgroundColor: '#FF3B30', borderRadius: 10, paddingHorizontal: 16, paddingVertical: 12, flex: 1, minWidth: 120, alignItems: 'center',
  },
  actionBtnOutline: {
    borderWidth: 1, borderColor: '#D1D5DB', borderRadius: 10, paddingHorizontal: 16, paddingVertical: 12, flex: 1, minWidth: 120, alignItems: 'center',
  },
  actionBtnText: {color: '#FFF', fontSize: 13, fontWeight: '600'},
  actionBtnOutlineText: {color: '#64748B', fontSize: 13, fontWeight: '600'},

  // Modal
  modalOverlay: {flex: 1, backgroundColor: 'rgba(0,0,0,0.5)', justifyContent: 'flex-end'},
  modal: {backgroundColor: '#FFFFFF', borderTopLeftRadius: 28, borderTopRightRadius: 28, padding: 24, paddingBottom: Platform.OS === 'ios' ? 40 : 24},
  modalTitle: {fontSize: 18, fontWeight: '700', color: '#0A2540', marginBottom: 4},
  modalDesc: {fontSize: 13, color: '#64748B', marginBottom: 16, lineHeight: 18},
  inputLabel: {fontSize: 12, fontWeight: '600', color: '#0A2540', marginBottom: 6, marginTop: 12},
  input: {
    backgroundColor: '#F8FAFC', borderWidth: 1, borderColor: '#E5E7EB', borderRadius: 12,
    paddingHorizontal: 14, paddingVertical: 12, fontSize: 15, color: '#0A2540',
  },
  textArea: {minHeight: 80, textAlignVertical: 'top'},
  inputHint: {fontSize: 11, color: '#94A3B8', marginTop: 4},
  modalActions: {flexDirection: 'row', justifyContent: 'flex-end', gap: 10, marginTop: 24},

  // Dispatch form
  dispTypeRow: {flexDirection: 'row', gap: 8, marginBottom: 8},
  dispTypeBtn: {
    flex: 1, borderRadius: 10, paddingVertical: 10, alignItems: 'center',
    backgroundColor: '#F1F5F9', borderWidth: 1, borderColor: '#E5E7EB',
  },
  dispTypeBtnActive: {backgroundColor: '#EEF2FF', borderColor: '#635BFF'},
  dispTypeBtnText: {fontSize: 13, fontWeight: '600', color: '#64748B'},
  dispTypeBtnTextActive: {color: '#635BFF'},
  ackRow: {
    flexDirection: 'row', alignItems: 'flex-start', gap: 10,
    marginTop: 12, padding: 12, backgroundColor: '#FFF7ED',
    borderRadius: 10, borderWidth: 1, borderColor: '#FED7AA',
  },
  checkbox: {
    width: 22, height: 22, borderRadius: 6, borderWidth: 2,
    borderColor: '#D1D5DB', justifyContent: 'center', alignItems: 'center',
    marginTop: 1,
  },
  checkboxChecked: {backgroundColor: '#635BFF', borderColor: '#635BFF'},
  checkmark: {fontSize: 14, color: '#FFF', fontWeight: '700'},
  ackText: {flex: 1, fontSize: 12, color: '#92400E', lineHeight: 17},
  cancelBtn: {paddingHorizontal: 20, paddingVertical: 12, borderRadius: 12, backgroundColor: '#F1F5F9'},
  cancelBtnText: {fontSize: 14, fontWeight: '600', color: '#64748B'},
  primaryBtn: {paddingHorizontal: 24, paddingVertical: 12, borderRadius: 12, backgroundColor: '#635BFF', minWidth: 100, alignItems: 'center'},
  primaryBtnText: {fontSize: 14, fontWeight: '600', color: '#FFFFFF'},
  btnDisabled: {opacity: 0.6},

  // Receipt summary
  receiptOverlay: {
    flex: 1,
    backgroundColor: 'rgba(0,0,0,0.5)',
    justifyContent: 'flex-end',
  },
  receiptModal: {
    backgroundColor: '#FFFFFF',
    borderTopLeftRadius: 28,
    borderTopRightRadius: 28,
    padding: 24,
    paddingBottom: Platform.OS === 'ios' ? 40 : 24,
    maxHeight: '90%',
  },
  receiptHeader: {
    alignItems: 'center',
    paddingVertical: 20,
  },
  receiptCheckCircle: {
    width: 72,
    height: 72,
    borderRadius: 36,
    backgroundColor: '#D1FAE5',
    justifyContent: 'center',
    alignItems: 'center',
    marginBottom: 16,
  },
  receiptCheckmark: {
    fontSize: 32,
    color: '#00C853',
    fontWeight: '700',
  },
  receiptTitle: {
    fontSize: 22,
    fontWeight: '700',
    color: '#0A2540',
    marginBottom: 4,
  },
  receiptSubtitle: {
    fontSize: 13,
    color: '#64748B',
    fontFamily: Platform.OS === 'ios' ? 'Menlo' : 'monospace',
  },
  receiptDivider: {
    height: 1,
    backgroundColor: '#E5E7EB',
    marginVertical: 16,
  },
  receiptSectionTitle: {
    fontSize: 14,
    fontWeight: '600',
    color: '#0A2540',
    marginBottom: 12,
  },
  receiptTimeline: {
    marginBottom: 20,
  },
  receiptTimelineStep: {
    flexDirection: 'row',
    marginBottom: 0,
  },
  receiptTimelineLeft: {
    width: 32,
    alignItems: 'center',
  },
  receiptTimelineDot: {
    width: 22,
    height: 22,
    borderRadius: 11,
    backgroundColor: '#00C853',
    justifyContent: 'center',
    alignItems: 'center',
    marginTop: 2,
  },
  receiptTimelineCheck: {
    fontSize: 12,
    color: '#FFF',
    fontWeight: '700',
  },
  receiptTimelineLine: {
    width: 2,
    flex: 1,
    backgroundColor: '#00C853',
    marginVertical: 2,
  },
  receiptTimelineContent: {
    flex: 1,
    paddingLeft: 12,
    paddingBottom: 20,
  },
  receiptTimelineLabel: {
    fontSize: 14,
    fontWeight: '600',
    color: '#0A2540',
  },
  receiptTimelineDate: {
    fontSize: 11,
    color: '#64748B',
    marginTop: 2,
  },
  receiptCard: {
    backgroundColor: '#F8FAFC',
    borderRadius: 14,
    padding: 16,
    marginBottom: 16,
  },
  receiptRow: {
    flexDirection: 'row',
    justifyContent: 'space-between',
    paddingVertical: 6,
    borderBottomWidth: 1,
    borderBottomColor: '#E5E7EB',
  },
  receiptLabel: {
    fontSize: 13,
    color: '#64748B',
  },
  receiptValue: {
    fontSize: 13,
    fontWeight: '500',
    color: '#0A2540',
    textAlign: 'right',
    maxWidth: '55%',
  },
  receiptValueBold: {
    fontSize: 15,
    fontWeight: '700',
    color: '#0A2540',
  },
  receiptMono: {
    fontFamily: Platform.OS === 'ios' ? 'Menlo' : 'monospace',
    fontSize: 12,
  },
  receiptDoneBtn: {
    backgroundColor: '#00C853',
    borderRadius: 14,
    paddingVertical: 16,
    alignItems: 'center',
    marginTop: 8,
    marginBottom: 8,
  },
  receiptDoneBtnText: {
    fontSize: 16,
    fontWeight: '700',
    color: '#FFFFFF',
  },
});

export default TransactionDetailScreen;
