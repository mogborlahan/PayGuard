/**
 * Disputes Screen
 *
 * Lists the authenticated user's disputes with pull-to-refresh.
 * Tap a dispute to view detail: status, reason, transaction ID, dates,
 * messages thread, and evidence.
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
import {WebView} from 'react-native-webview';
import api from '../services/api';

const DisputesScreen: React.FC = () => {
  const [disputes, setDisputes] = useState<any[] | null>(null);
  const [loading, setLoading] = useState(true);
  const [refreshing, setRefreshing] = useState(false);

  // Detail modal state
  const [selectedDispute, setSelectedDispute] = useState<any | null>(null);
  const [showDetailModal, setShowDetailModal] = useState(false);
  const [messages, setMessages] = useState<any[] | null>(null);
  const [messagesLoading, setMessagesLoading] = useState(false);

  // Evidence state
  const [evidenceList, setEvidenceList] = useState<any[] | null>(null);
  const [showEvidenceModal, setShowEvidenceModal] = useState(false);
  const [evFileUrl, setEvFileUrl] = useState('');
  const [evDescription, setEvDescription] = useState('');
  const [evSubmitting, setEvSubmitting] = useState(false);

  // Evidence preview state
  const [showPreviewModal, setShowPreviewModal] = useState(false);
  const [previewUrl, setPreviewUrl] = useState('');

  // Cancel transaction state
  const [showCancelModal, setShowCancelModal] = useState(false);
  const [cancelReason, setCancelReason] = useState('');
  const [cancelSubmitting, setCancelSubmitting] = useState(false);

  // Open dispute modal state
  const [showOpenModal, setShowOpenModal] = useState(false);
  const [openTxnId, setOpenTxnId] = useState('');
  const [openReason, setOpenReason] = useState('');
  const [openSubmitting, setOpenSubmitting] = useState(false);
  const [availableTxns, setAvailableTxns] = useState<any[] | null>(null);
  const [txnsLoading, setTxnsLoading] = useState(false);

  const loadDisputes = useCallback(async (pullRefresh?: boolean) => {
    try {
      if (pullRefresh) setRefreshing(true);
      else setLoading(true);
      const data = await api.getDisputes();
      setDisputes(data);
    } catch (err: any) {
      console.warn('Failed to load disputes:', err.message);
      setDisputes([]);
    } finally {
      setLoading(false);
      setRefreshing(false);
    }
  }, []);

  useEffect(() => {
    loadDisputes();
  }, [loadDisputes]);

  const handleSelectDispute = useCallback(async (dispute: any) => {
    setSelectedDispute(dispute);
    setShowDetailModal(true);
    setMessagesLoading(true);
    try {
      const detail = await api.getDispute(dispute.id);
      setSelectedDispute(detail);
      // Evidence is included in the dispute detail response
      if (detail && detail.evidence) {
        setEvidenceList(Array.isArray(detail.evidence) ? detail.evidence : []);
      } else {
        setEvidenceList([]);
      }
    } catch (_) {
      setEvidenceList([]);
    }
    try {
      const msgs = await api.getDisputeMessages(dispute.id);
      setMessages(Array.isArray(msgs) ? msgs : []);
    } catch (_) {
      setMessages([]);
    } finally {
      setMessagesLoading(false);
    }
  }, []);

  const handleOpenDispute = useCallback(async () => {
    if (!openTxnId.trim()) {
      Alert.alert('Error', 'Please select a transaction');
      return;
    }
    if (!openReason.trim()) {
      Alert.alert('Error', 'Please describe the reason for the dispute');
      return;
    }
    setOpenSubmitting(true);
    try {
      await api.openDispute(openTxnId.trim(), openReason.trim());
      Alert.alert('Success', 'Dispute opened successfully');
      setShowOpenModal(false);
      setOpenTxnId('');
      setOpenReason('');
      loadDisputes();
    } catch (err: any) {
      Alert.alert('Error', err.message || 'Failed to open dispute');
    } finally {
      setOpenSubmitting(false);
    }
  }, [openTxnId, openReason, loadDisputes]);

  const handleCancelTransaction = useCallback(async () => {
    if (!cancelReason.trim()) {
      Alert.alert('Error', 'Please provide a reason for cancellation');
      return;
    }
    if (!selectedDispute?.transactionId) {
      Alert.alert('Error', 'No transaction associated with this dispute');
      return;
    }
    setCancelSubmitting(true);
    try {
      await api.cancelTransaction(selectedDispute.transactionId, cancelReason.trim());
      Alert.alert('Success', 'Transaction cancelled.');
      setShowCancelModal(false);
      setCancelReason('');
      loadDisputes();
    } catch (err: any) {
      Alert.alert('Error', err.message || 'Failed to cancel transaction');
    } finally {
      setCancelSubmitting(false);
    }
  }, [cancelReason, selectedDispute, loadDisputes]);

  const handleAddEvidence = useCallback(async () => {
    if (!evFileUrl.trim()) {
      Alert.alert('Error', 'Please enter a file URL');
      return;
    }
    if (!selectedDispute?.id) {
      Alert.alert('Error', 'No dispute selected');
      return;
    }
    setEvSubmitting(true);
    try {
      const result = await api.addDisputeEvidence(
        selectedDispute.id,
        evFileUrl.trim(),
        evDescription.trim() || undefined,
      );
      Alert.alert('Success', 'Evidence added successfully');
      setShowEvidenceModal(false);
      setEvFileUrl('');
      setEvDescription('');
      // Refresh dispute detail to show new evidence
      try {
        const detail = await api.getDispute(selectedDispute.id);
        setSelectedDispute(detail);
        if (detail && detail.evidence) {
          setEvidenceList(Array.isArray(detail.evidence) ? detail.evidence : []);
        }
      } catch (_) {}
    } catch (err: any) {
      Alert.alert('Error', err.message || 'Failed to add evidence');
    } finally {
      setEvSubmitting(false);
    }
  }, [evFileUrl, evDescription, selectedDispute]);

  const handleOpenModalOpen = useCallback(async () => {
    setShowOpenModal(true);
    setOpenTxnId('');
    setOpenReason('');
    setTxnsLoading(true);
    try {
      const txns = await api.getTransactions();
      // Only show transactions that can be disputed (active ones)
      const disputable = (Array.isArray(txns) ? txns : []).filter((t: any) =>
        ['AwaitingFunding', 'Funded', 'InProgress', 'Delivered', 'BuyerAccepted', 'AwaitingBuyerAccept'].includes(t.status)
      );
      setAvailableTxns(disputable);
    } catch (_) {
      setAvailableTxns([]);
    } finally {
      setTxnsLoading(false);
    }
  }, []);

  const statusColor = (s: string) => {
    switch (s) {
      case 'Open': return '#F59E0B';
      case 'UnderReview': return '#635BFF';
      case 'Resolved': return '#00C853';
      case 'Dismissed': return '#94A3B8';
      default: return '#64748B';
    }
  };

  if (loading) {
    return (
      <View style={styles.centered}>
        <ActivityIndicator size="large" color="#635BFF" />
        <Text style={styles.loadingText}>Loading disputes...</Text>
      </View>
    );
  }

  const disputeList = Array.isArray(disputes) ? disputes : [];

  return (
    <ScrollView
      style={styles.container}
      contentContainerStyle={styles.content}
      refreshControl={
        <RefreshControl refreshing={refreshing} onRefresh={() => loadDisputes(true)} />
      }>
      {/* Header */}
      <View style={styles.header}>
        <Text style={styles.headerTitle}>Disputes</Text>
        <TouchableOpacity
          style={styles.openBtn}
          onPress={handleOpenModalOpen}
          activeOpacity={0.8}>
          <Text style={styles.openBtnText}>+ New</Text>
        </TouchableOpacity>
      </View>

      {/* Empty state */}
      {disputeList.length === 0 ? (
        <View style={styles.emptyState}>
          <Text style={styles.emptyIcon}>⚖️</Text>
          <Text style={styles.emptyTitle}>No disputes</Text>
          <Text style={styles.emptyDesc}>
            Disputes are opened when there's an issue with a transaction.
          </Text>
          <TouchableOpacity
            style={styles.emptyBtn}
            onPress={handleOpenModalOpen}
            activeOpacity={0.8}>
            <Text style={styles.emptyBtnText}>Open a Dispute</Text>
          </TouchableOpacity>
        </View>
      ) : (
        /* Dispute list */
        disputeList.map((d: any) => (
          <TouchableOpacity
            key={d.id}
            style={styles.card}
            activeOpacity={0.7}
            onPress={() => handleSelectDispute(d)}>
            <View style={styles.cardTop}>
              <View
                style={[styles.statusDot, {backgroundColor: statusColor(d.status)}]}
              />
              <Text style={styles.cardStatus}>{d.status || 'Open'}</Text>
              <Text style={styles.cardDate}>
                {d.createdAt
                  ? new Date(d.createdAt).toLocaleDateString('en-US', {
                      month: 'short',
                      day: 'numeric',
                    })
                  : ''}
              </Text>
            </View>
            <Text style={styles.cardReason} numberOfLines={2}>
              {d.reason || 'No reason provided'}
            </Text>
            <View style={styles.cardBottom}>
              <Text style={styles.cardTxn}>
                Txn: {d.transactionId ? d.transactionId.substring(0, 8) + '...' : '-'}
              </Text>
              {d.resolvedAt && (
                <Text style={styles.cardSub}>
                  Resolved{' '}
                  {new Date(d.resolvedAt).toLocaleDateString('en-US', {
                    month: 'short',
                    day: 'numeric',
                  })}
                </Text>
              )}
            </View>
          </TouchableOpacity>
        ))
      )}

      {/* Detail Modal */}
      <Modal
        visible={showDetailModal}
        transparent
        animationType="slide"
        onRequestClose={() => setShowDetailModal(false)}>
        <View style={styles.modalOverlay}>
          <View style={styles.modal}>
            <View style={styles.modalHeader}>
              <Text style={styles.modalTitle}>Dispute Detail</Text>
              <TouchableOpacity onPress={() => setShowDetailModal(false)}>
                <Text style={styles.modalClose}>✕</Text>
              </TouchableOpacity>
            </View>

            {selectedDispute && (
              <>
                {/* Status cards */}
                <View style={styles.detailGrid}>
                  <View style={styles.detailCard}>
                    <Text style={styles.detailLabel}>Status</Text>
                    <Text
                      style={[
                        styles.detailValue,
                        {color: statusColor(selectedDispute.status)},
                      ]}>
                      {selectedDispute.status}
                    </Text>
                  </View>
                  <View style={styles.detailCard}>
                    <Text style={styles.detailLabel}>Transaction</Text>
                    <Text style={[styles.detailValue, styles.mono]}>
                      {selectedDispute.transactionId
                        ? selectedDispute.transactionId.substring(0, 8) + '...'
                        : '-'}
                    </Text>
                  </View>
                </View>

                {/* Reason */}
                <View style={styles.section}>
                  <Text style={styles.sectionTitle}>Reason</Text>
                  <Text style={styles.sectionBody}>
                    {selectedDispute.reason || 'No reason provided'}
                  </Text>
                </View>

                {/* Resolution */}
                {selectedDispute.resolution && (
                  <View style={styles.section}>
                    <Text style={styles.sectionTitle}>Resolution</Text>
                    <Text style={styles.sectionBody}>
                      {selectedDispute.resolution}
                    </Text>
                  </View>
                )}

                {/* Timeline */}
                <View style={styles.section}>
                  <Text style={styles.sectionTitle}>Timeline</Text>
                  <View style={styles.timelineRow}>
                    <Text style={styles.timelineLabel}>Opened</Text>
                    <Text style={styles.timelineValue}>
                      {selectedDispute.createdAt
                        ? new Date(selectedDispute.createdAt).toLocaleDateString(
                            'en-US',
                            {
                              month: 'short',
                              day: 'numeric',
                              year: 'numeric',
                            },
                          )
                        : '-'}
                    </Text>
                  </View>
                  {selectedDispute.resolvedAt && (
                    <View style={styles.timelineRow}>
                      <Text style={styles.timelineLabel}>Resolved</Text>
                      <Text style={styles.timelineValue}>
                        {new Date(selectedDispute.resolvedAt).toLocaleDateString(
                          'en-US',
                          {
                            month: 'short',
                            day: 'numeric',
                            year: 'numeric',
                          },
                        )}
                      </Text>
                    </View>
                  )}
                </View>

                {/* Evidence */}
                <View style={styles.section}>
                  <View style={styles.sectionHeaderRow}>
                    <Text style={styles.sectionTitle}>
                      Evidence ({evidenceList?.length || 0})
                    </Text>
                    {selectedDispute.status !== 'Resolved' && selectedDispute.status !== 'Dismissed' && (
                      <TouchableOpacity
                        style={styles.addEvBtn}
                        onPress={() => {
                          setEvFileUrl('');
                          setEvDescription('');
                          setShowEvidenceModal(true);
                        }}
                        activeOpacity={0.7}>
                        <Text style={styles.addEvBtnText}>+ Add</Text>
                      </TouchableOpacity>
                    )}
                  </View>
                  {evidenceList && evidenceList.length > 0 ? (
                    evidenceList.map((ev: any, i: number) => (
                      <TouchableOpacity
                        key={ev.id || i}
                        style={styles.evidenceItem}
                        activeOpacity={0.7}
                        onPress={() => {
                          if (ev.fileUrl) {
                            setPreviewUrl(ev.fileUrl);
                            setShowPreviewModal(true);
                          }
                        }}>
                        <View style={styles.evidenceTop}>
                          <Text style={styles.evidenceIcon}>📎</Text>
                          <Text style={styles.evidenceUrl} numberOfLines={1}>
                            {ev.fileUrl || 'No file URL'}
                          </Text>
                          <Text style={styles.previewArrow}>→</Text>
                        </View>
                        {ev.description && (
                          <Text style={styles.evidenceDesc}>
                            {ev.description}
                          </Text>
                        )}
                        <Text style={styles.evidenceDate}>
                          {ev.uploadedAt || ev.createdAt
                            ? new Date(ev.uploadedAt || ev.createdAt).toLocaleDateString(
                                'en-US',
                                {month: 'short', day: 'numeric', year: 'numeric'},
                              )
                            : ''}
                        </Text>
                      </TouchableOpacity>
                    ))
                  ) : (
                    <Text style={styles.emptyHint}>
                      No evidence attached yet. Add screenshots or documents to support your case.
                    </Text>
                  )}
                </View>

                {/* Messages */}
                <View style={styles.section}>
                  <Text style={styles.sectionTitle}>
                    Messages ({messages?.length || 0})
                  </Text>
                  {messagesLoading ? (
                    <ActivityIndicator
                      size="small"
                      color="#635BFF"
                      style={{marginVertical: 8}}
                    />
                  ) : messages && messages.length > 0 ? (
                    messages.map((m: any, i: number) => (
                      <View key={m.id || i} style={styles.messageBubble}>
                        <View style={styles.messageHeader}>
                          <Text style={styles.messageSender}>
                            {m.isAdminMessage ? 'Admin' : 'You'}
                          </Text>
                          <Text style={styles.messageDate}>
                            {m.createdAt
                              ? new Date(m.createdAt).toLocaleDateString('en-US', {
                                  month: 'short',
                                  day: 'numeric',
                                  hour: '2-digit',
                                  minute: '2-digit',
                                })
                              : ''}
                          </Text>
                        </View>
                        <Text style={styles.messageText}>
                          {m.message || m.text || ''}
                        </Text>
                      </View>
                    ))
                  ) : (
                    <Text style={styles.emptyHint}>
                      No messages yet. Messages from admins will appear here.
                    </Text>
                  )}
                </View>
              </>
            )}

            {/* Cancel Transaction */}
            {selectedDispute && selectedDispute.status !== 'Resolved' && selectedDispute.status !== 'Dismissed' && selectedDispute.transactionId && (
              <TouchableOpacity
                style={styles.cancelTxBtn}
                onPress={() => {
                  setCancelReason('');
                  setShowCancelModal(true);
                }}
                activeOpacity={0.8}>
                <Text style={styles.cancelTxBtnText}>Cancel Transaction</Text>
              </TouchableOpacity>
            )}

            <TouchableOpacity
              style={styles.closeBtn}
              onPress={() => setShowDetailModal(false)}>
              <Text style={styles.closeBtnText}>Close</Text>
            </TouchableOpacity>
          </View>
        </View>
      </Modal>

      {/* Evidence Preview Modal */}
      <Modal
        visible={showPreviewModal}
        transparent
        animationType="slide"
        onRequestClose={() => setShowPreviewModal(false)}>
        <View style={styles.previewOverlay}>
          <View style={styles.previewContainer}>
            <View style={styles.previewHeader}>
              <TouchableOpacity onPress={() => setShowPreviewModal(false)}>
                <Text style={styles.previewClose}>✕</Text>
              </TouchableOpacity>
              <Text style={styles.previewTitle} numberOfLines={1}>
                {previewUrl?.split('/').pop() || 'Evidence'}
              </Text>
              <TouchableOpacity onPress={() => {
                setShowPreviewModal(false);
                if (previewUrl) Linking.openURL(previewUrl);
              }}>
                <Text style={styles.shareBtn}>↗</Text>
              </TouchableOpacity>
            </View>
            <WebView
              source={{uri: previewUrl}}
              style={styles.webview}
              startInLoadingState
              renderLoading={() => (
                <View style={styles.webviewLoader}>
                  <ActivityIndicator size="large" color="#635BFF" />
                </View>
              )}
              onError={() => {
                // Fallback: open in browser if WebView fails
                Linking.openURL(previewUrl);
              }}
            />
          </View>
        </View>
      </Modal>

      {/* Evidence Upload Modal */}
      <Modal
        visible={showEvidenceModal}
        transparent
        animationType="slide"
        onRequestClose={() => setShowEvidenceModal(false)}>
        <View style={styles.modalOverlay}>
          <View style={styles.modal}>
            <Text style={styles.modalTitle}>Add Evidence</Text>
            <Text style={styles.modalDesc}>
              Provide a URL to a screenshot, document, or other evidence file.
              The file must be accessible via a direct link.
            </Text>

            <Text style={styles.inputLabel}>File URL *</Text>
            <TextInput
              style={styles.input}
              placeholder="https://example.com/evidence.jpg"
              autoCapitalize="none"
              autoCorrect={false}
              keyboardType="url"
              value={evFileUrl}
              onChangeText={setEvFileUrl}
            />

            <Text style={styles.inputLabel}>Description</Text>
            <TextInput
              style={[styles.input, styles.textArea]}
              placeholder="Briefly describe what this evidence shows..."
              multiline
              numberOfLines={3}
              value={evDescription}
              onChangeText={setEvDescription}
            />

            <View style={styles.modalActions}>
              <TouchableOpacity
                style={styles.cancelBtn}
                onPress={() => {
                  setShowEvidenceModal(false);
                  setEvFileUrl('');
                  setEvDescription('');
                }}>
                <Text style={styles.cancelBtnText}>Cancel</Text>
              </TouchableOpacity>
              <TouchableOpacity
                style={[styles.primaryBtn, evSubmitting && styles.btnDisabled]}
                onPress={handleAddEvidence}
                disabled={evSubmitting}>
                {evSubmitting ? (
                  <ActivityIndicator color="#FFF" size="small" />
                ) : (
                  <Text style={styles.primaryBtnText}>Upload Evidence</Text>
                )}
              </TouchableOpacity>
            </View>
          </View>
        </View>
      </Modal>

      {/* Cancel Transaction Modal */}
      <Modal
        visible={showCancelModal}
        transparent
        animationType="slide"
        onRequestClose={() => setShowCancelModal(false)}>
        <View style={styles.modalOverlay}>
          <View style={styles.modal}>
            <Text style={styles.modalTitle}>Cancel Transaction</Text>
            <Text style={styles.modalDesc}>
              Cancel the transaction associated with this dispute. This action cannot be undone.
              Funds will be refunded to the buyer if already paid.
            </Text>

            <Text style={styles.inputLabel}>Reason for Cancellation *</Text>
            <TextInput
              style={[styles.input, styles.textArea]}
              placeholder="Explain why you want to cancel this transaction..."
              multiline
              numberOfLines={4}
              value={cancelReason}
              onChangeText={setCancelReason}
            />

            <View style={styles.modalActions}>
              <TouchableOpacity
                style={styles.cancelBtn}
                onPress={() => {
                  setShowCancelModal(false);
                  setCancelReason('');
                }}>
                <Text style={styles.cancelBtnText}>Back</Text>
              </TouchableOpacity>
              <TouchableOpacity
                style={[styles.primaryBtn, cancelSubmitting && styles.btnDisabled, {backgroundColor: '#FF3B30'}]}
                onPress={handleCancelTransaction}
                disabled={cancelSubmitting}>
                {cancelSubmitting ? (
                  <ActivityIndicator color="#FFF" size="small" />
                ) : (
                  <Text style={styles.primaryBtnText}>Confirm Cancel</Text>
                )}
              </TouchableOpacity>
            </View>
          </View>
        </View>
      </Modal>

      {/* Open Dispute Modal */}
      <Modal
        visible={showOpenModal}
        transparent
        animationType="slide"
        onRequestClose={() => setShowOpenModal(false)}>
        <View style={styles.modalOverlay}>
          <View style={styles.modal}>
            <Text style={styles.modalTitle}>Open a Dispute</Text>
            <Text style={styles.modalDesc}>
              Disputes let you escalate issues on a transaction. Provide the
              transaction ID and describe the problem clearly.
            </Text>

            <Text style={styles.inputLabel}>Transaction *</Text>
            {txnsLoading ? (
              <ActivityIndicator size="small" color="#635BFF" style={{marginVertical: 12}} />
            ) : availableTxns && availableTxns.length > 0 ? (
              <ScrollView style={styles.txnPickerList} nestedScrollEnabled>
                {availableTxns.map((t: any) => {
                  const selected = openTxnId === t.id;
                  return (
                    <TouchableOpacity
                      key={t.id}
                      style={[styles.txnPickerItem, selected && styles.txnPickerItemSelected]}
                      onPress={() => setOpenTxnId(selected ? '' : t.id)}
                      activeOpacity={0.7}>
                      <View style={styles.txnPickerLeft}>
                        <Text style={styles.txnPickerRef}>
                          {t.reference || t.id?.substring(0, 8) || 'Unknown'}
                        </Text>
                        <Text style={styles.txnPickerDetail}>
                          ₦{Number(t.amount || 0).toLocaleString()} · {t.status}
                        </Text>
                      </View>
                      <View
                        style={[
                          styles.txnPickerRadio,
                          selected && styles.txnPickerRadioSelected,
                        ]}>
                        {selected && <View style={styles.txnPickerRadioInner} />}
                      </View>
                    </TouchableOpacity>
                  );
                })}
              </ScrollView>
            ) : (
              <Text style={styles.emptyHint}>
                No disputable transactions found. Only active transactions can be disputed.
              </Text>
            )}

            <Text style={styles.inputLabel}>Reason *</Text>
            <TextInput
              style={[styles.input, styles.textArea]}
              placeholder="Describe the issue in detail..."
              multiline
              numberOfLines={4}
              value={openReason}
              onChangeText={setOpenReason}
            />

            <View style={styles.modalActions}>
              <TouchableOpacity
                style={styles.cancelBtn}
                onPress={() => {
                  setShowOpenModal(false);
                  setOpenTxnId('');
                  setOpenReason('');
                }}>
                <Text style={styles.cancelBtnText}>Cancel</Text>
              </TouchableOpacity>
              <TouchableOpacity
                style={[styles.primaryBtn, openSubmitting && styles.btnDisabled]}
                onPress={handleOpenDispute}
                disabled={openSubmitting}>
                {openSubmitting ? (
                  <ActivityIndicator color="#FFF" size="small" />
                ) : (
                  <Text style={styles.primaryBtnText}>Submit Dispute</Text>
                )}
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
  centered: {
    flex: 1,
    justifyContent: 'center',
    alignItems: 'center',
    backgroundColor: '#F8FAFC',
  },
  loadingText: {marginTop: 12, color: '#64748B', fontSize: 14},

  // Header
  header: {
    flexDirection: 'row',
    justifyContent: 'space-between',
    alignItems: 'center',
    marginBottom: 16,
  },
  headerTitle: {fontSize: 24, fontWeight: '700', color: '#0A2540'},
  openBtn: {
    backgroundColor: '#635BFF',
    borderRadius: 10,
    paddingHorizontal: 16,
    paddingVertical: 8,
  },
  openBtnText: {color: '#FFF', fontSize: 14, fontWeight: '600'},

  // Empty state
  emptyState: {alignItems: 'center', paddingTop: 60},
  emptyIcon: {fontSize: 48, marginBottom: 12},
  emptyTitle: {fontSize: 18, fontWeight: '700', color: '#0A2540', marginBottom: 8},
  emptyDesc: {
    fontSize: 13,
    color: '#64748B',
    textAlign: 'center',
    lineHeight: 18,
    paddingHorizontal: 24,
    marginBottom: 20,
  },
  emptyBtn: {
    backgroundColor: '#635BFF',
    borderRadius: 14,
    paddingHorizontal: 24,
    paddingVertical: 14,
  },
  emptyBtnText: {color: '#FFF', fontSize: 15, fontWeight: '600'},

  // Card
  card: {
    backgroundColor: '#FFFFFF',
    borderRadius: 14,
    padding: 16,
    marginBottom: 10,
    shadowColor: '#000',
    shadowOffset: {width: 0, height: 1},
    shadowOpacity: 0.04,
    shadowRadius: 4,
    elevation: 1,
  },
  cardTop: {
    flexDirection: 'row',
    alignItems: 'center',
    marginBottom: 8,
  },
  statusDot: {width: 8, height: 8, borderRadius: 4, marginRight: 6},
  cardStatus: {fontSize: 12, fontWeight: '600', color: '#0A2540', flex: 1},
  cardDate: {fontSize: 11, color: '#94A3B8'},
  cardReason: {fontSize: 14, color: '#0A2540', lineHeight: 19, marginBottom: 8},
  cardBottom: {
    flexDirection: 'row',
    alignItems: 'center',
    justifyContent: 'space-between',
  },
  cardTxn: {fontSize: 11, color: '#94A3B8', fontFamily: Platform.OS === 'ios' ? 'Menlo' : 'monospace'},
  cardSub: {fontSize: 11, color: '#94A3B8'},

  // Modal
  modalOverlay: {
    flex: 1,
    backgroundColor: 'rgba(0,0,0,0.5)',
    justifyContent: 'flex-end',
  },
  modal: {
    backgroundColor: '#FFFFFF',
    borderTopLeftRadius: 28,
    borderTopRightRadius: 28,
    padding: 24,
    paddingBottom: Platform.OS === 'ios' ? 40 : 24,
    maxHeight: '85%',
  },
  modalHeader: {
    flexDirection: 'row',
    justifyContent: 'space-between',
    alignItems: 'center',
    marginBottom: 16,
  },
  modalTitle: {fontSize: 18, fontWeight: '700', color: '#0A2540'},
  modalClose: {fontSize: 20, color: '#94A3B8', paddingHorizontal: 4},
  modalDesc: {
    fontSize: 13,
    color: '#64748B',
    marginBottom: 20,
    lineHeight: 18,
  },

  // Detail grid
  detailGrid: {
    flexDirection: 'row',
    gap: 10,
    marginBottom: 16,
  },
  detailCard: {
    flex: 1,
    backgroundColor: '#F8FAFC',
    borderRadius: 12,
    padding: 14,
  },
  detailLabel: {fontSize: 11, fontWeight: '600', color: '#64748B', marginBottom: 4, textTransform: 'uppercase', letterSpacing: 0.3},
  detailValue: {fontSize: 15, fontWeight: '700', color: '#0A2540'},
  mono: {fontFamily: Platform.OS === 'ios' ? 'Menlo' : 'monospace', fontSize: 13},

  // Section
  section: {marginBottom: 16},
  sectionHeaderRow: {
    flexDirection: 'row',
    justifyContent: 'space-between',
    alignItems: 'center',
    marginBottom: 8,
  },
  sectionTitle: {
    fontSize: 13,
    fontWeight: '600',
    color: '#0A2540',
  },
  addEvBtn: {
    backgroundColor: '#EEF2FF',
    borderRadius: 8,
    paddingHorizontal: 12,
    paddingVertical: 4,
  },
  addEvBtnText: {fontSize: 12, fontWeight: '600', color: '#635BFF'},

  // Evidence items
  evidenceItem: {
    backgroundColor: '#F8FAFC',
    borderRadius: 10,
    padding: 12,
    marginBottom: 8,
  },
  evidenceTop: {
    flexDirection: 'row',
    alignItems: 'center',
  },
  evidenceIcon: {fontSize: 14, marginRight: 6},
  evidenceUrl: {
    flex: 1,
    fontSize: 12,
    color: '#635BFF',
    fontFamily: Platform.OS === 'ios' ? 'Menlo' : 'monospace',
  },
  evidenceDesc: {
    fontSize: 12,
    color: '#475569',
    marginTop: 4,
    lineHeight: 16,
  },
  evidenceDate: {
    fontSize: 10,
    color: '#94A3B8',
    marginTop: 4,
  },
  sectionBody: {
    fontSize: 13,
    color: '#475569',
    lineHeight: 19,
    backgroundColor: '#F8FAFC',
    borderRadius: 10,
    padding: 12,
  },

  // Timeline
  timelineRow: {
    flexDirection: 'row',
    justifyContent: 'space-between',
    paddingVertical: 6,
    borderBottomWidth: 1,
    borderBottomColor: '#F1F5F9',
  },
  timelineLabel: {fontSize: 13, color: '#64748B'},
  timelineValue: {fontSize: 13, fontWeight: '500', color: '#0A2540'},

  // Messages
  messageBubble: {
    backgroundColor: '#F1F5F9',
    borderRadius: 12,
    padding: 12,
    marginBottom: 8,
  },
  messageHeader: {
    flexDirection: 'row',
    justifyContent: 'space-between',
    marginBottom: 4,
  },
  messageSender: {fontSize: 12, fontWeight: '600', color: '#635BFF'},
  messageDate: {fontSize: 10, color: '#94A3B8'},
  messageText: {fontSize: 13, color: '#0A2540', lineHeight: 18},

  // Close button
  closeBtn: {
    backgroundColor: '#F1F5F9',
    borderRadius: 12,
    paddingVertical: 14,
    alignItems: 'center',
    marginTop: 8,
  },
  closeBtnText: {fontSize: 15, fontWeight: '600', color: '#64748B'},

  // Form
  inputLabel: {fontSize: 12, fontWeight: '600', color: '#0A2540', marginBottom: 6, marginTop: 12},
  input: {
    backgroundColor: '#F8FAFC',
    borderWidth: 1,
    borderColor: '#E5E7EB',
    borderRadius: 12,
    paddingHorizontal: 14,
    paddingVertical: 12,
    fontSize: 15,
    color: '#0A2540',
  },
  textArea: {minHeight: 80, textAlignVertical: 'top'},
  modalActions: {
    flexDirection: 'row',
    justifyContent: 'flex-end',
    gap: 10,
    marginTop: 24,
  },
  cancelBtn: {
    paddingHorizontal: 20,
    paddingVertical: 12,
    borderRadius: 12,
    backgroundColor: '#F1F5F9',
  },
  cancelBtnText: {fontSize: 14, fontWeight: '600', color: '#64748B'},
  primaryBtn: {
    paddingHorizontal: 24,
    paddingVertical: 12,
    borderRadius: 12,
    backgroundColor: '#635BFF',
    minWidth: 100,
    alignItems: 'center',
  },
  primaryBtnText: {fontSize: 14, fontWeight: '600', color: '#FFFFFF'},
  btnDisabled: {opacity: 0.6},
  // Cancel transaction
  cancelTxBtn: {
    backgroundColor: '#FFF5F5',
    borderRadius: 12,
    paddingVertical: 14,
    alignItems: 'center',
    marginTop: 8,
    borderWidth: 1,
    borderColor: '#FECACA',
  },
  cancelTxBtnText: {fontSize: 14, fontWeight: '600', color: '#FF3B30'},

  emptyHint: {fontSize: 12, color: '#94A3B8', fontStyle: 'italic'},

  // Evidence preview
  previewArrow: {fontSize: 14, color: '#635BFF', marginLeft: 4, fontWeight: '700'},
  previewOverlay: {
    flex: 1,
    backgroundColor: '#000',
  },
  previewContainer: {
    flex: 1,
    marginTop: Platform.OS === 'ios' ? 50 : 0,
    backgroundColor: '#0A2540',
  },
  previewHeader: {
    flexDirection: 'row',
    alignItems: 'center',
    justifyContent: 'space-between',
    paddingHorizontal: 16,
    paddingVertical: 12,
    backgroundColor: '#0A2540',
  },
  previewClose: {fontSize: 20, color: '#FFFFFF', paddingHorizontal: 4},
  previewTitle: {
    flex: 1,
    fontSize: 14,
    fontWeight: '600',
    color: '#FFFFFF',
    textAlign: 'center',
    marginHorizontal: 12,
  },
  shareBtn: {fontSize: 20, color: '#FFFFFF', paddingHorizontal: 4},
  webview: {flex: 1, backgroundColor: '#FFFFFF'},
  webviewLoader: {
    position: 'absolute',
    top: 0, left: 0, right: 0, bottom: 0,
    justifyContent: 'center',
    alignItems: 'center',
    backgroundColor: '#FFFFFF',
  },

  // Transaction picker (Open Dispute modal)
  txnPickerList: {
    maxHeight: 200,
    backgroundColor: '#F8FAFC',
    borderRadius: 12,
    borderWidth: 1,
    borderColor: '#E5E7EB',
  },
  txnPickerItem: {
    flexDirection: 'row',
    alignItems: 'center',
    justifyContent: 'space-between',
    paddingVertical: 10,
    paddingHorizontal: 14,
    borderBottomWidth: 1,
    borderBottomColor: '#E5E7EB',
  },
  txnPickerLeft: {flex: 1, marginRight: 12},
  txnPickerRef: {fontSize: 13, fontWeight: '600', color: '#0A2540'},
  txnPickerDetail: {fontSize: 11, color: '#64748B', marginTop: 2},
  txnPickerRadio: {
    width: 22,
    height: 22,
    borderRadius: 11,
    borderWidth: 2,
    borderColor: '#D1D5DB',
    justifyContent: 'center',
    alignItems: 'center',
  },
  txnPickerRadioSelected: {borderColor: '#635BFF'},
  txnPickerRadioInner: {
    width: 12,
    height: 12,
    borderRadius: 6,
    backgroundColor: '#635BFF',
  },
  txnPickerItemSelected: {backgroundColor: '#EEF2FF'},
});

export default DisputesScreen;
