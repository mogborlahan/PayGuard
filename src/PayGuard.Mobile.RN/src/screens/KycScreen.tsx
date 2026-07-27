/**
 * KYC Verification Screen
 *
 * Users can:
 * 1. Verify their identity via the Prembly widget (NIN, Face Match, Liveness)
 * 2. Verify their BVN number
 * 3. Add a payout bank account
 * 4. View their current KYC status fetched from the PayGuard backend
 */

import React, {useState, useEffect, useCallback, useRef} from 'react';
import {
  View,
  Text,
  StyleSheet,
  ScrollView,
  TouchableOpacity,
  ActivityIndicator,
  Alert,
  TextInput,
  Modal,
  Platform,
} from 'react-native';
import PullToRefreshScrollView from '../components/PullToRefreshScrollView';
import PremblyKycWidget from '../components/PremblyKycWidget';
import api from '../services/api';

import {PREMBLY_CONFIG_ID, PREMBLY_WIDGET_KEY} from '../config';

interface KycStatus {
  ninVerified: boolean;
  ninVerificationRef?: string;
  phoneVerified: boolean;
  faceMatched: boolean;
  faceMatchRef?: string;
  bvnVerified: boolean;
  bvnVerificationRef?: string;
  trustScore: number;
  kycStatus: string;
  bankName?: string;
  bankAccountNumber?: string;
  escrowId?: string | null;
  buyerEscrowId?: string | null;
  hasEscrowId?: boolean;
  bankAccountName?: string;
  scoring?: {
    nin: number;
    phone: number;
    faceMatch: number;
    bvn: number;
    bankAccount: number;
    total: number;
  };
}

interface KycDocument {
  id: string;
  documentType: string;
  fileUrl: string;
  status: string;
  rejectionReason?: string;
  createdAt?: string;
  reviewedAt?: string;
}

const BANKS = [
  'Access Bank', 'Citibank', 'Ecobank', 'Fidelity Bank', 'First Bank',
  'First City Monument Bank (FCMB)', 'Globus Bank', 'GTBank', 'Heritage Bank',
  'Jaiz Bank', 'Keystone Bank', 'Kuda Bank', 'Moniepoint', 'OPay',
  'Polaris Bank', 'Providus Bank', 'Stanbic IBTC Bank', 'Standard Chartered',
  'Sterling Bank', 'Suntrust Bank', 'Titan Trust Bank', 'Union Bank',
  'United Bank for Africa (UBA)', 'Unity Bank', 'VFD Microfinance Bank',
  'Wema Bank', 'Zenith Bank',
];

const KycScreen: React.FC = () => {
  const [kycStatus, setKycStatus] = useState<KycStatus | null>(null);
  const [loading, setLoading] = useState(true);
  const [refreshing, setRefreshing] = useState(false);
  const [showWidget, setShowWidget] = useState(false);

  // NIN form state
  const [showNinModal, setShowNinModal] = useState(false);
  const [ninNumber, setNinNumber] = useState('');
  const [ninSelfie, setNinSelfie] = useState('');
  const [ninSubmitting, setNinSubmitting] = useState(false);

  // BVN form state
  const [showBvnModal, setShowBvnModal] = useState(false);
  const [bvnNumber, setBvnNumber] = useState('');
  const [bvnSelfie, setBvnSelfie] = useState('');
  const [bvnSubmitting, setBvnSubmitting] = useState(false);

  // Bank account form state
  const [showBankModal, setShowBankModal] = useState(false);
  const [selectedBank, setSelectedBank] = useState('');
  const [accountNumber, setAccountNumber] = useState('');
  const [accountName, setAccountName] = useState('');
  const [bankSubmitting, setBankSubmitting] = useState(false);

  // Document management state
  const [documents, setDocuments] = useState<KycDocument[] | null>(null);
  const [showDocModal, setShowDocModal] = useState(false);
  const [docType, setDocType] = useState('Identification');
  const [docUrl, setDocUrl] = useState('');
  const [docSubmitting, setDocSubmitting] = useState(false);
  const [resubmitDocId, setResubmitDocId] = useState<string | null>(null);

  const mountedRef = useRef(true);

  // Load current KYC status + documents from PayGuard backend
  const loadStatus = useCallback(async (keepContent?: boolean) => {
    try {
      if (!keepContent) setLoading(true);
      else setRefreshing(true);
      const [status, docs] = await Promise.all([
        api.getKycStatus(),
        api.getKycDocuments(),
      ]);
      if (mountedRef.current) {
        setKycStatus(status);
        setDocuments(Array.isArray(docs) ? docs : []);
      }
    } catch (err: any) {
      console.warn('Failed to load KYC status:', err.message);
    } finally {
      if (mountedRef.current) { setLoading(false); setRefreshing(false); }
    }
  }, []);

  useEffect(() => {
    mountedRef.current = true;
    loadStatus();
    return () => { mountedRef.current = false; };
  }, [loadStatus]);

  // Prembly widget callbacks
  const handleKycComplete = useCallback(
    (data: any) => {
      console.log('[KYC] Prembly verification completed:', data);
      Alert.alert('Verification Submitted', 'Your identity verification has been submitted successfully.');
      setShowWidget(false);
      loadStatus();
    },
    [loadStatus],
  );

  const handleKycError = useCallback((error: any) => {
    console.warn('[KYC] Prembly verification error:', error);
    Alert.alert('Verification Failed', error?.message || 'An error occurred during verification.');
    setShowWidget(false);
  }, []);

  // NIN verification handlers
  const handleVerifyNin = useCallback(async () => {
    if (!ninNumber || ninNumber.length !== 11) {
      Alert.alert('Error', 'NIN must be exactly 11 digits');
      return;
    }
    setNinSubmitting(true);
    try {
      if (ninSelfie.trim()) {
        await api.verifyNinWithFace(ninNumber.trim(), ninSelfie.trim());
      } else {
        await api.verifyNin(ninNumber.trim());
      }
      Alert.alert('Success', 'NIN verified! Trust score updated.');
      setShowNinModal(false);
      setNinNumber('');
      setNinSelfie('');
      loadStatus(true);
    } catch (err: any) {
      Alert.alert('Error', err.message || 'NIN verification failed');
    } finally {
      setNinSubmitting(false);
    }
  }, [ninNumber, ninSelfie, loadStatus]);

  // Document submission handler (handles both new and resubmit)
  const handleSubmitDocument = useCallback(async () => {
    if (!docUrl.trim()) {
      Alert.alert('Error', 'Please enter a file URL');
      return;
    }
    setDocSubmitting(true);
    try {
      if (resubmitDocId) {
        await api.resubmitKycDocument(resubmitDocId, docType, docUrl.trim());
      } else {
        await api.submitKycDocument(docType, docUrl.trim());
      }
      Alert.alert('Success', 'Document ' + (resubmitDocId ? 'resubmitted' : 'submitted') + ' for review');
      setShowDocModal(false);
      setDocUrl('');
      setResubmitDocId(null);
      loadStatus(true);
    } catch (err: any) {
      Alert.alert('Error', err.message || 'Failed to submit document');
    } finally {
      setDocSubmitting(false);
    }
  }, [docType, docUrl, resubmitDocId, loadStatus]);

  // BVN verification handlers
  const handleVerifyBvn = useCallback(async () => {
    if (!bvnNumber || bvnNumber.length !== 11) {
      Alert.alert('Error', 'BVN must be exactly 11 digits');
      return;
    }
    setBvnSubmitting(true);
    try {
      if (bvnSelfie.trim()) {
        await api.verifyBvnWithFace(bvnNumber.trim(), bvnSelfie.trim());
      } else {
        await api.verifyBvn(bvnNumber.trim());
      }
      Alert.alert('Success', 'BVN verified! Trust score updated.');
      setShowBvnModal(false);
      setBvnNumber('');
      setBvnSelfie('');
      loadStatus(true);
    } catch (err: any) {
      Alert.alert('Error', err.message || 'BVN verification failed');
    } finally {
      setBvnSubmitting(false);
    }
  }, [bvnNumber, bvnSelfie, loadStatus]);

  // Bank account handlers
  const handleSetBankAccount = useCallback(async () => {
    if (!selectedBank) {
      Alert.alert('Error', 'Please select a bank');
      return;
    }
    if (!accountNumber || accountNumber.length !== 10) {
      Alert.alert('Error', 'Account number must be 10 digits');
      return;
    }
    setBankSubmitting(true);
    try {
      await api.setBankAccount(
        selectedBank,
        accountNumber.trim(),
        accountName.trim() || undefined,
      );
      Alert.alert('Success', 'Bank account saved! Trust score updated.');
      setShowBankModal(false);
      setSelectedBank('');
      setAccountNumber('');
      setAccountName('');
      loadStatus(true);
    } catch (err: any) {
      Alert.alert('Error', err.message || 'Failed to save bank account');
    } finally {
      setBankSubmitting(false);
    }
  }, [selectedBank, accountNumber, accountName, loadStatus]);

  // Score ring
  const scorePercent = Math.round(((kycStatus?.trustScore || 0) / 100) * 100);
  const scoreColor =
    scorePercent >= 75 ? '#00C853' : scorePercent >= 40 ? '#F59E0B' : '#FF3B30';

  // Derived state
  const ninVerified = kycStatus?.ninVerified ?? false;
  const faceMatched = kycStatus?.faceMatched ?? false;
  const bvnVerified = kycStatus?.bvnVerified ?? false;
  const bankAdded = !!(kycStatus?.bankName && kycStatus?.bankAccountNumber);
  const docList = Array.isArray(documents) ? documents : [];

  if (loading) {
    return (
      <View style={styles.centered}>
        <ActivityIndicator size="large" color="#635BFF" />
        <Text style={styles.loadingText}>Loading KYC status...</Text>
      </View>
    );
  }

  return (
    <PullToRefreshScrollView
      style={styles.container}
      contentContainerStyle={styles.content}
      refreshing={refreshing}
      onRefresh={() => loadStatus(true)}>
      {/* Trust Score Card */}
      <View style={styles.scoreCard}>
        <View style={styles.scoreRow}>
          <View style={[styles.scoreCircle, {borderColor: scoreColor}]}>
            <Text style={[styles.scoreText, {color: scoreColor}]}>
              {scorePercent}%
            </Text>
          </View>
          <View style={styles.scoreInfo}>
            <Text style={styles.scoreTitle}>KYC Trust Score</Text>
            <Text style={styles.scoreSubtitle}>
              {kycStatus?.trustScore || 0} / 100 points
            </Text>
          </View>
        </View>

      </View>

      {/* Prembly Identity Verification */}
      {!showWidget && (
        <TouchableOpacity
          style={styles.kycButton}
          onPress={() => setShowWidget(true)}
          activeOpacity={0.8}>
          <Text style={styles.kycButtonText}>
            {kycStatus?.ninVerified && kycStatus?.faceMatched
              ? 'Identity Verified ✅'
              : 'Start Identity Verification'}
          </Text>
        </TouchableOpacity>
      )}

      {showWidget && (
        <View style={styles.widgetContainer}>
          <PremblyKycWidget
            configId={PREMBLY_CONFIG_ID}
            widgetKey={PREMBLY_WIDGET_KEY}
            metadata={{userId: 'current_user_id', platform: 'react-native'}}
            autoOpen={true}
            onComplete={handleKycComplete}
            onError={handleKycError}
          />
          <TouchableOpacity style={styles.cancelButton} onPress={() => setShowWidget(false)}>
            <Text style={styles.cancelText}>Cancel Verification</Text>
          </TouchableOpacity>
        </View>
      )}

      {/* Verification Progress Cards */}
      <Text style={styles.sectionTitle}>Verification Progress</Text>

      {/* NIN Status Card */}
      <TouchableOpacity
        style={[styles.actionCard, ninVerified && faceMatched && styles.actionCardDone]}
        onPress={() => {
          if (!ninVerified || !faceMatched) {
            setNinNumber('');
            setNinSelfie('');
            setShowNinModal(true);
          }
        }}
        activeOpacity={ninVerified && faceMatched ? 1 : 0.7}
        disabled={ninVerified && faceMatched}>
        <View style={styles.actionCardLeft}>
          <View style={[styles.actionIcon, {backgroundColor: ninVerified && faceMatched ? '#D1FAE5' : ninVerified ? '#FEF3C7' : '#FEF3C7'}]}>
            <Text style={styles.actionIconText}>{ninVerified && faceMatched ? '✓' : ninVerified ? '◐' : '!'}</Text>
          </View>
          <View style={styles.actionCardInfo}>
            <Text style={styles.actionCardTitle}>
              {ninVerified && faceMatched ? 'NIN + Face Verified' : ninVerified ? 'NIN Verified (Face pending)' : 'Verify NIN'}
            </Text>
            <Text style={styles.actionCardDesc}>
              {ninVerified && faceMatched
                ? `Ref: ${kycStatus?.ninVerificationRef || '-'}`
                : ninVerified
                ? 'NIN verified, complete face match for full points'
                : 'Verify your NIN via Prembly (+15 pts) — enables identity verification'}
            </Text>
          </View>
        </View>
        {ninVerified && faceMatched && (
          <View style={styles.actionBadge}>
            <Text style={[styles.actionBadgeText, {color: '#065F46'}]}>Done</Text>
          </View>
        )}
      </TouchableOpacity>

      {/* Face Match Status (shown when NIN is verified but face is not) */}
      {ninVerified && !faceMatched && (
        <View style={[styles.actionCard, {borderColor: '#FEF3C7', borderWidth: 1}]}>
          <View style={styles.actionCardLeft}>
            <View style={[styles.actionIcon, {backgroundColor: '#FEF3C7'}]}>
              <Text style={styles.actionIconText}>👤</Text>
            </View>
            <View style={styles.actionCardInfo}>
              <Text style={styles.actionCardTitle}>Face Match Pending</Text>
              <Text style={styles.actionCardDesc}>
                Submit a selfie with your NIN via the Prembly widget above to complete face match
              </Text>
            </View>
          </View>
        </View>
      )}

      {/* BVN Verification Section */}
      <TouchableOpacity
        style={[styles.actionCard, bvnVerified && styles.actionCardDone]}
        onPress={() => !bvnVerified && setShowBvnModal(true)}
        activeOpacity={bvnVerified ? 1 : 0.7}
        disabled={bvnVerified}>
        <View style={styles.actionCardLeft}>
          <View style={[styles.actionIcon, {backgroundColor: bvnVerified ? '#D1FAE5' : '#FEF3C7'}]}>
            <Text style={styles.actionIconText}>{bvnVerified ? '✓' : '!'}</Text>
          </View>
          <View style={styles.actionCardInfo}>
            <Text style={styles.actionCardTitle}>
              {bvnVerified ? 'BVN Verified' : 'Verify BVN'}
            </Text>
            <Text style={styles.actionCardDesc}>
              {bvnVerified
                ? `Ref: ${kycStatus?.bvnVerificationRef || '-'}`
                : 'Verify your BVN via Prembly (+10 pts) to enable bank account setup'}
            </Text>
          </View>
        </View>
        {bvnVerified && (
          <View style={styles.actionBadge}>
            <Text style={[styles.actionBadgeText, {color: '#065F46'}]}>Done</Text>
          </View>
        )}
      </TouchableOpacity>

      {/* Bank Account Section (shown only after BVN is verified) */}
      {bvnVerified && (
        <TouchableOpacity
          style={[styles.actionCard, bankAdded && styles.actionCardDone]}
          onPress={() => !bankAdded && setShowBankModal(true)}
          activeOpacity={bankAdded ? 1 : 0.7}
          disabled={bankAdded}>
          <View style={styles.actionCardLeft}>
            <View style={[styles.actionIcon, {backgroundColor: bankAdded ? '#D1FAE5' : '#FEF3C7'}]}>
              <Text style={styles.actionIconText}>{bankAdded ? '✓' : '!'}</Text>
            </View>
            <View style={styles.actionCardInfo}>
              <Text style={styles.actionCardTitle}>
                {bankAdded ? kycStatus?.bankName || 'Bank Account' : 'Add Payout Bank Account'}
              </Text>
              <Text style={styles.actionCardDesc}>
                {bankAdded
                  ? `****${(kycStatus?.bankAccountNumber || '').slice(-4)}${kycStatus?.bankAccountName ? ` (${kycStatus.bankAccountName})` : ''}`
                  : 'Add your bank account to receive payouts (+5 pts)'}
              </Text>
            </View>
          </View>
          {bankAdded && (
            <View style={styles.actionBadge}>
              <Text style={[styles.actionBadgeText, {color: '#065F46'}]}>Saved</Text>
            </View>
          )}
        </TouchableOpacity>
      )}

      {/* Status Banner */}
      <View style={styles.statusBanner}>
        <Text style={styles.statusLabel}>Status: </Text>
        <Text style={[styles.statusValue, {color: kycStatus?.kycStatus === 'Verified' ? '#00C853' : kycStatus?.kycStatus === 'Pending' ? '#F59E0B' : '#64748B'}]}>
          {kycStatus?.kycStatus || 'Incomplete'}
        </Text>
      </View>

      {/* Documents Section */}
      <TouchableOpacity
        style={styles.actionCard}
        onPress={() => { setDocType('Identification'); setDocUrl(''); setResubmitDocId(null); setShowDocModal(true); }}
        activeOpacity={0.7}>
        <View style={styles.actionCardLeft}>
          <View style={[styles.actionIcon, {backgroundColor: '#EEF2FF'}]}>
            <Text style={[styles.actionIconText, {color: '#635BFF'}]}>📄</Text>
          </View>
          <View style={styles.actionCardInfo}>
            <Text style={styles.actionCardTitle}>
              Documents ({docList.length})
            </Text>
            <Text style={styles.actionCardDesc}>
              {docList.length > 0
                ? 'Tap to view submitted documents'
                : 'No documents yet. Tap to submit.'}
            </Text>
          </View>
        </View>
        <View style={{flexDirection: 'row', gap: 4}}>
          {docList.filter(d => d.status === 'Verified').length > 0 && (
            <View style={[styles.actionBadge, {backgroundColor: '#D1FAE5'}]}>
              <Text style={[styles.actionBadgeText, {color: '#065F46', fontSize: 10}]}>
                {docList.filter(d => d.status === 'Verified').length} verified
              </Text>
            </View>
          )}
          {docList.filter(d => d.status === 'Pending').length > 0 && (
            <View style={[styles.actionBadge, {backgroundColor: '#FEF3C7'}]}>
              <Text style={[styles.actionBadgeText, {color: '#92400E', fontSize: 10}]}>
                {docList.filter(d => d.status === 'Pending').length} pending
              </Text>
            </View>
          )}
        </View>
      </TouchableOpacity>

      {/* Document List (when available) */}
      {docList.length > 0 && (
        <View style={styles.docListContainer}>
          {docList.map((doc) => (
            <View key={doc.id} style={styles.docItem}>
              <View style={styles.docItemLeft}>
                <Text style={styles.docItemType}>{doc.documentType}</Text>
                <Text style={styles.docItemStatus}>{doc.status}{doc.rejectionReason ? ' - ' + doc.rejectionReason : ''}</Text>
              </View>
              <View style={styles.docItemRight}>
                {(doc.status === 'Rejected' || doc.status === 'Expired') && (
                  <TouchableOpacity
                    style={styles.docResubmitBtn}
                    onPress={() => { setDocType(doc.documentType); setDocUrl(''); setResubmitDocId(doc.id); setShowDocModal(true); }}
                    activeOpacity={0.7}>
                    <Text style={styles.docResubmitText}>Resubmit</Text>
                  </TouchableOpacity>
                )}
              </View>
            </View>
          ))}
        </View>
      )}

      {/* BVN Verification Modal */}
      <Modal visible={showBvnModal} transparent animationType="slide" onRequestClose={() => setShowBvnModal(false)}>
        <View style={styles.modalOverlay}>
          <View style={styles.modal}>
            <Text style={styles.modalTitle}>Verify BVN</Text>
            <Text style={styles.modalDesc}>
              Enter your 11-digit BVN to verify your identity. This enables payout bank account setup.
            </Text>

            <Text style={styles.inputLabel}>BVN (11 digits)</Text>
            <TextInput
              style={styles.input}
              placeholder="22123456781"
              keyboardType="number-pad"
              maxLength={11}
              value={bvnNumber}
              onChangeText={setBvnNumber}
            />

            <Text style={styles.inputLabel}>Selfie URL (optional)</Text>
            <TextInput
              style={styles.input}
              placeholder="https://example.com/selfie.jpg"
              autoCapitalize="none"
              autoCorrect={false}
              value={bvnSelfie}
              onChangeText={setBvnSelfie}
            />
            <Text style={styles.inputHint}>Providing a selfie enables combined liveness check (faster)</Text>

            <View style={styles.modalActions}>
              <TouchableOpacity style={styles.cancelBtn} onPress={() => { setShowBvnModal(false); setBvnNumber(''); setBvnSelfie(''); }}>
                <Text style={styles.cancelBtnText}>Cancel</Text>
              </TouchableOpacity>
              <TouchableOpacity
                style={[styles.primaryBtn, bvnSubmitting && styles.btnDisabled]}
                onPress={handleVerifyBvn}
                disabled={bvnSubmitting}>
                {bvnSubmitting ? (
                  <ActivityIndicator color="#FFF" size="small" />
                ) : (
                  <Text style={styles.primaryBtnText}>Verify BVN</Text>
                )}
              </TouchableOpacity>
            </View>
          </View>
        </View>
      </Modal>

      {/* Bank Account Modal */}
      <Modal visible={showBankModal} transparent animationType="slide" onRequestClose={() => setShowBankModal(false)}>
        <View style={styles.modalOverlay}>
          <View style={styles.modal}>
            <Text style={styles.modalTitle}>Add Payout Bank Account</Text>
            <Text style={styles.modalDesc}>
              The name on this account MUST match your verified BVN/NIN name.
            </Text>

            <Text style={styles.inputLabel}>Bank Name *</Text>
            <View style={styles.pickerContainer}>
              <ScrollView style={styles.pickerScroll} nestedScrollEnabled>
                {BANKS.map(bank => (
                  <TouchableOpacity
                    key={bank}
                    style={[styles.pickerItem, selectedBank === bank && styles.pickerItemSelected]}
                    onPress={() => setSelectedBank(bank)}>
                    <Text style={[styles.pickerItemText, selectedBank === bank && styles.pickerItemTextSelected]}>
                      {bank}
                    </Text>
                  </TouchableOpacity>
                ))}
              </ScrollView>
            </View>

            <Text style={styles.inputLabel}>Account Number * (10 digits)</Text>
            <TextInput
              style={styles.input}
              placeholder="0123456789"
              keyboardType="number-pad"
              maxLength={10}
              value={accountNumber}
              onChangeText={setAccountNumber}
            />

            <Text style={styles.inputLabel}>Account Holder Name (optional)</Text>
            <TextInput
              style={styles.input}
              placeholder="John Doe"
              value={accountName}
              onChangeText={setAccountName}
            />

            <View style={styles.modalActions}>
              <TouchableOpacity style={styles.cancelBtn} onPress={() => { setShowBankModal(false); setSelectedBank(''); setAccountNumber(''); setAccountName(''); }}>
                <Text style={styles.cancelBtnText}>Cancel</Text>
              </TouchableOpacity>
              <TouchableOpacity
                style={[styles.primaryBtn, bankSubmitting && styles.btnDisabled]}
                onPress={handleSetBankAccount}
                disabled={bankSubmitting}>
                {bankSubmitting ? (
                  <ActivityIndicator color="#FFF" size="small" />
                ) : (
                  <Text style={styles.primaryBtnText}>Save Account</Text>
                )}
              </TouchableOpacity>
            </View>
          </View>
        </View>
      </Modal>

      {/* NIN Verification Modal */}
      <Modal visible={showNinModal} transparent animationType="slide" onRequestClose={() => setShowNinModal(false)}>
        <View style={styles.modalOverlay}>
          <View style={styles.modal}>
            <Text style={styles.modalTitle}>Verify NIN</Text>
            <Text style={styles.modalDesc}>
              Enter your 11-digit National Identification Number (NIN) to verify your identity.
              Providing a selfie enables combined liveness check (faster).
            </Text>
            <Text style={styles.inputLabel}>NIN (11 digits) *</Text>
            <TextInput style={styles.input} placeholder="12345678901" keyboardType="number-pad" maxLength={11} value={ninNumber} onChangeText={setNinNumber} />
            <Text style={styles.inputLabel}>Selfie URL (optional)</Text>
            <TextInput style={styles.input} placeholder="https://example.com/selfie.jpg" autoCapitalize="none" autoCorrect={false} value={ninSelfie} onChangeText={setNinSelfie} />
            <Text style={styles.inputHint}>Add a selfie to verify face match simultaneously (+15 pts total)</Text>
            <View style={styles.modalActions}>
              <TouchableOpacity style={styles.cancelBtn} onPress={() => { setShowNinModal(false); setNinNumber(''); setNinSelfie(''); }}>
                <Text style={styles.cancelBtnText}>Cancel</Text>
              </TouchableOpacity>
              <TouchableOpacity style={[styles.primaryBtn, ninSubmitting && styles.btnDisabled]} onPress={handleVerifyNin} disabled={ninSubmitting}>
                {ninSubmitting ? <ActivityIndicator color="#FFF" size="small" /> : <Text style={styles.primaryBtnText}>Verify NIN</Text>}
              </TouchableOpacity>
            </View>
          </View>
        </View>
      </Modal>

      {/* Document Submission Modal */}
      <Modal visible={showDocModal} transparent animationType="slide" onRequestClose={() => setShowDocModal(false)}>
        <View style={styles.modalOverlay}>
          <View style={styles.modal}>
            <Text style={styles.modalTitle}>Submit Document</Text>
            <Text style={styles.modalDesc}>Submit a KYC document for review. Provide a direct URL to the file.</Text>
            <Text style={styles.inputLabel}>Document Type *</Text>
            <View style={styles.docTypeRow}>
              {['Identification', 'ProofOfAddress', 'Selfie', 'Other'].map(type => (
                <TouchableOpacity key={type} style={[styles.dispTypeBtn, docType === type && styles.dispTypeBtnActive]} onPress={() => setDocType(type)} activeOpacity={0.7}>
                  <Text style={[styles.dispTypeBtnText, docType === type && styles.dispTypeBtnTextActive]}>{type === 'ProofOfAddress' ? 'Address' : type}</Text>
                </TouchableOpacity>
              ))}
            </View>
            <Text style={styles.inputLabel}>File URL *</Text>
            <TextInput style={styles.input} placeholder="https://example.com/document.pdf" autoCapitalize="none" autoCorrect={false} keyboardType="url" value={docUrl} onChangeText={setDocUrl} />
            <View style={styles.modalActions}>
              <TouchableOpacity style={styles.cancelBtn} onPress={() => { setShowDocModal(false); setDocUrl(''); setResubmitDocId(null); }}>
                <Text style={styles.cancelBtnText}>Cancel</Text>
              </TouchableOpacity>
              <TouchableOpacity style={[styles.primaryBtn, docSubmitting && styles.btnDisabled]} onPress={handleSubmitDocument} disabled={docSubmitting}>
                {docSubmitting ? <ActivityIndicator color="#FFF" size="small" /> : <Text style={styles.primaryBtnText}>Submit Document</Text>}
              </TouchableOpacity>
            </View>
          </View>
        </View>
      </Modal>
    </PullToRefreshScrollView>
  );
};



const styles = StyleSheet.create({
  container: {flex: 1, backgroundColor: '#F8FAFC'},
  content: {padding: 16, paddingBottom: 40},
  centered: {flex: 1, justifyContent: 'center', alignItems: 'center', backgroundColor: '#F8FAFC'},
  loadingText: {marginTop: 12, color: '#64748B', fontSize: 14},

  // Trust Score Card
  scoreCard: {
    backgroundColor: '#FFFFFF', borderRadius: 20, padding: 20,
    marginBottom: 16,
    shadowColor: '#000', shadowOffset: {width: 0, height: 2},
    shadowOpacity: 0.05, shadowRadius: 8, elevation: 2,
  },
  scoreRow: {flexDirection: 'row', alignItems: 'center', marginBottom: 16},
  scoreCircle: {
    width: 64, height: 64, borderRadius: 32, borderWidth: 3,
    justifyContent: 'center', alignItems: 'center', marginRight: 16,
  },
  scoreText: {fontSize: 18, fontWeight: '700'},
  scoreInfo: {flex: 1},
  scoreTitle: {fontSize: 16, fontWeight: '600', color: '#0A2540'},
  scoreSubtitle: {fontSize: 13, color: '#64748B', marginTop: 2},


  // Prembly Widget
  kycButton: {
    backgroundColor: '#635BFF', borderRadius: 14, paddingVertical: 16,
    alignItems: 'center', marginBottom: 16,
  },
  kycButtonText: {color: '#FFFFFF', fontSize: 16, fontWeight: '600'},
  widgetContainer: {height: 500, marginBottom: 16, borderRadius: 14, overflow: 'hidden', backgroundColor: '#FFFFFF'},
  cancelButton: {paddingVertical: 12, alignItems: 'center'},
  cancelText: {color: '#FF3B30', fontSize: 14, fontWeight: '500'},

  // Action Cards (BVN, Bank Account)
  actionCard: {
    backgroundColor: '#FFFFFF', borderRadius: 14, padding: 16,
    marginBottom: 12, flexDirection: 'row', alignItems: 'center',
    justifyContent: 'space-between',
    shadowColor: '#000', shadowOffset: {width: 0, height: 1},
    shadowOpacity: 0.04, shadowRadius: 4, elevation: 1,
  },
  actionCardDone: {
    borderWidth: 1, borderColor: '#D1FAE5',
  },
  actionCardLeft: {flexDirection: 'row', alignItems: 'center', flex: 1},
  actionIcon: {
    width: 36, height: 36, borderRadius: 18,
    justifyContent: 'center', alignItems: 'center', marginRight: 12,
  },
  actionIconText: {fontSize: 16, fontWeight: '700'},
  actionCardInfo: {flex: 1},
  actionCardTitle: {fontSize: 14, fontWeight: '600', color: '#0A2540'},
  actionCardDesc: {fontSize: 11, color: '#64748B', marginTop: 2},
  actionBadge: {
    paddingHorizontal: 10, paddingVertical: 4,
    borderRadius: 12, backgroundColor: '#D1FAE5',
  },
  actionBadgeText: {fontSize: 11, fontWeight: '600'},

  // Status Banner
  statusBanner: {
    flexDirection: 'row', justifyContent: 'center',
    alignItems: 'center', paddingVertical: 12,
  },
  statusLabel: {fontSize: 14, color: '#64748B'},
  statusValue: {fontSize: 14, fontWeight: '600'},

  // Modal
  modalOverlay: {
    flex: 1, backgroundColor: 'rgba(0,0,0,0.5)',
    justifyContent: 'flex-end',
  },
  modal: {
    backgroundColor: '#FFFFFF', borderTopLeftRadius: 28, borderTopRightRadius: 28,
    padding: 24, paddingBottom: Platform.OS === 'ios' ? 40 : 24,
    maxHeight: '80%',
  },
  modalTitle: {fontSize: 18, fontWeight: '700', color: '#0A2540', marginBottom: 4},
  modalDesc: {fontSize: 13, color: '#64748B', marginBottom: 20, lineHeight: 18},
  inputLabel: {fontSize: 12, fontWeight: '600', color: '#0A2540', marginBottom: 6, marginTop: 12},
  input: {
    backgroundColor: '#F8FAFC', borderWidth: 1, borderColor: '#E5E7EB',
    borderRadius: 12, paddingHorizontal: 14, paddingVertical: 12,
    fontSize: 15, color: '#0A2540',
  },
  inputHint: {fontSize: 11, color: '#94A3B8', marginTop: 4},
  modalActions: {
    flexDirection: 'row', justifyContent: 'flex-end',
    gap: 10, marginTop: 24,
  },
  cancelBtn: {
    paddingHorizontal: 20, paddingVertical: 12, borderRadius: 12,
    backgroundColor: '#F1F5F9',
  },
  cancelBtnText: {fontSize: 14, fontWeight: '600', color: '#64748B'},
  primaryBtn: {
    paddingHorizontal: 24, paddingVertical: 12, borderRadius: 12,
    backgroundColor: '#635BFF', minWidth: 100, alignItems: 'center',
  },
  primaryBtnText: {fontSize: 14, fontWeight: '600', color: '#FFFFFF'},
  btnDisabled: {opacity: 0.6},

  sectionTitle: {
    fontSize: 15,
    fontWeight: '700',
    color: '#0A2540',
    marginBottom: 10,
    marginTop: 4,
  },

  // Document List
  docListContainer: { marginBottom: 12 },
  docItem: {
    backgroundColor: '#FFFFFF', borderRadius: 10, padding: 12,
    marginBottom: 6, flexDirection: 'row', alignItems: 'center',
    justifyContent: 'space-between',
    shadowColor: '#000', shadowOffset: {width: 0, height: 1},
    shadowOpacity: 0.03, shadowRadius: 3, elevation: 1,
  },
  docItemLeft: { flex: 1 },
  docItemType: { fontSize: 13, fontWeight: '600', color: '#0A2540' },
  docItemStatus: { fontSize: 11, color: '#64748B', marginTop: 2 },
  docItemRight: { marginLeft: 8 },
  docResubmitBtn: { backgroundColor: '#FEF3C7', borderRadius: 8, paddingHorizontal: 12, paddingVertical: 6 },
  docResubmitText: { fontSize: 11, fontWeight: '600', color: '#92400E' },
  docTypeRow: { flexDirection: 'row', flexWrap: 'wrap', gap: 6, marginBottom: 8 },
  dispTypeBtn: { paddingHorizontal: 14, paddingVertical: 8, borderRadius: 10, backgroundColor: '#F1F5F9', borderWidth: 1, borderColor: '#E5E7EB' },
  dispTypeBtnActive: { backgroundColor: '#EEF2FF', borderColor: '#635BFF' },
  dispTypeBtnText: { fontSize: 12, fontWeight: '500', color: '#64748B' },
  dispTypeBtnTextActive: { color: '#635BFF', fontWeight: '600' },

  // Bank Picker
  pickerContainer: {
    backgroundColor: '#F8FAFC', borderWidth: 1, borderColor: '#E5E7EB',
    borderRadius: 12, maxHeight: 160,
  },
  pickerScroll: {paddingHorizontal: 4},
  pickerItem: {
    paddingVertical: 10, paddingHorizontal: 12, borderRadius: 8,
  },
  pickerItemSelected: {backgroundColor: '#EEF2FF'},
  pickerItemText: {fontSize: 14, color: '#0A2540'},
  pickerItemTextSelected: {fontWeight: '600', color: '#635BFF'},
});

export default KycScreen;
