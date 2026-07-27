const fs = require('fs');
const path = require('path');

const projectRoot = path.resolve(__dirname, '..');

// Helper: escape single quotes in content for use in JS strings
function q(s) { return s.replace(/'/g, "\\'").replace(/\n/g, '\\n'); }

// ── 1. Update KycScreen ──────────────────────────────────────────────

const kycPath = path.join(projectRoot, 'src/PayGuard.Mobile.RN/src/screens/KycScreen.tsx');
let c = fs.readFileSync(kycPath, 'utf8');

// Document management section to inject before BVN modal
const bannerEnd = "      </View>\n\n      {/* BVN Verification Modal */}";
const docSection = "      </View>\n\n" +
  "      {/* Documents Section */}\n" +
  "      <TouchableOpacity\n" +
  "        style={styles.actionCard}\n" +
  "        onPress={() => { setDocType('Identification'); setDocUrl(''); setShowDocModal(true); }}\n" +
  "        activeOpacity={0.7}>\n" +
  "        <View style={styles.actionCardLeft}>\n" +
  "          <View style={[styles.actionIcon, {backgroundColor: '#EEF2FF'}]}>\n" +
  "            <Text style={[styles.actionIconText, {color: '#635BFF'}]}>📄</Text>\n" +
  "          </View>\n" +
  "          <View style={styles.actionCardInfo}>\n" +
  "            <Text style={styles.actionCardTitle}>\n" +
  "              Documents ({docList.length})\n" +
  "            </Text>\n" +
  "            <Text style={styles.actionCardDesc}>\n" +
  "              {docList.length > 0\n" +
  "                ? 'Tap to view submitted documents'\n" +
  "                : 'No documents yet. Tap to submit.'}\n" +
  "            </Text>\n" +
  "          </View>\n" +
  "        </View>\n" +
  "        <View style={{flexDirection: 'row', gap: 4}}>\n" +
  "          {docList.filter(d => d.status === 'Verified').length > 0 && (\n" +
  "            <View style={[styles.actionBadge, {backgroundColor: '#D1FAE5'}]}>\n" +
  "              <Text style={[styles.actionBadgeText, {color: '#065F46', fontSize: 10}]}>\n" +
  "                {docList.filter(d => d.status === 'Verified').length} verified\n" +
  "              </Text>\n" +
  "            </View>\n" +
  "          )}\n" +
  "          {docList.filter(d => d.status === 'Pending').length > 0 && (\n" +
  "            <View style={[styles.actionBadge, {backgroundColor: '#FEF3C7'}]}>\n" +
  "              <Text style={[styles.actionBadgeText, {color: '#92400E', fontSize: 10}]}>\n" +
  "                {docList.filter(d => d.status === 'Pending').length} pending\n" +
  "              </Text>\n" +
  "            </View>\n" +
  "          )}\n" +
  "        </View>\n" +
  "      </TouchableOpacity>\n\n" +
  "      {/* Document List (when available) */}\n" +
  "      {docList.length > 0 && (\n" +
  "        <View style={styles.docListContainer}>\n" +
  "          {docList.map((doc) => (\n" +
  "            <View key={doc.id} style={styles.docItem}>\n" +
  "              <View style={styles.docItemLeft}>\n" +
  "                <Text style={styles.docItemType}>{doc.documentType}</Text>\n" +
  "                <Text style={styles.docItemStatus}>{doc.status}{doc.rejectionReason ? ' - ' + doc.rejectionReason : ''}</Text>\n" +
  "              </View>\n" +
  "              <View style={styles.docItemRight}>\n" +
  "                {(doc.status === 'Rejected' || doc.status === 'Expired') && (\n" +
  "                  <TouchableOpacity\n" +
  "                    style={styles.docResubmitBtn}\n" +
  "                    onPress={() => { setDocType(doc.documentType); setDocUrl(''); setShowDocModal(true); }}\n" +
  "                    activeOpacity={0.7}>\n" +
  "                    <Text style={styles.docResubmitText}>Resubmit</Text>\n" +
  "                  </TouchableOpacity>\n" +
  "                )}\n" +
  "              </View>\n" +
  "            </View>\n" +
  "          ))}\n" +
  "        </View>\n" +
  "      )}\n\n" +
  "      {/* BVN Verification Modal */}";

c = c.replace(bannerEnd, docSection);

// NIN modal + Document submission modal before closing
const modalEnd = "      </Modal>\n    </PullToRefreshScrollView>";
const newModals = "      </Modal>\n\n" +
  "      {/* NIN Verification Modal */}\n" +
  "      <Modal visible={showNinModal} transparent animationType=\"slide\" onRequestClose={() => setShowNinModal(false)}>\n" +
  "        <View style={styles.modalOverlay}>\n" +
  "          <View style={styles.modal}>\n" +
  "            <Text style={styles.modalTitle}>Verify NIN</Text>\n" +
  "            <Text style={styles.modalDesc}>\n" +
  "              Enter your 11-digit National Identification Number (NIN) to verify your identity.\n" +
  "              Providing a selfie enables combined liveness check (faster).\n" +
  "            </Text>\n" +
  "            <Text style={styles.inputLabel}>NIN (11 digits) *</Text>\n" +
  "            <TextInput style={styles.input} placeholder=\"12345678901\" keyboardType=\"number-pad\" maxLength={11} value={ninNumber} onChangeText={setNinNumber} />\n" +
  "            <Text style={styles.inputLabel}>Selfie URL (optional)</Text>\n" +
  "            <TextInput style={styles.input} placeholder=\"https://example.com/selfie.jpg\" autoCapitalize=\"none\" autoCorrect={false} value={ninSelfie} onChangeText={setNinSelfie} />\n" +
  "            <Text style={styles.inputHint}>Add a selfie to verify face match simultaneously (+15 pts total)</Text>\n" +
  "            <View style={styles.modalActions}>\n" +
  "              <TouchableOpacity style={styles.cancelBtn} onPress={() => { setShowNinModal(false); setNinNumber(''); setNinSelfie(''); }}>\n" +
  "                <Text style={styles.cancelBtnText}>Cancel</Text>\n" +
  "              </TouchableOpacity>\n" +
  "              <TouchableOpacity style={[styles.primaryBtn, ninSubmitting && styles.btnDisabled]} onPress={handleVerifyNin} disabled={ninSubmitting}>\n" +
  "                {ninSubmitting ? <ActivityIndicator color=\"#FFF\" size=\"small\" /> : <Text style={styles.primaryBtnText}>Verify NIN</Text>}\n" +
  "              </TouchableOpacity>\n" +
  "            </View>\n" +
  "          </View>\n" +
  "        </View>\n" +
  "      </Modal>\n\n" +
  "      {/* Document Submission Modal */}\n" +
  "      <Modal visible={showDocModal} transparent animationType=\"slide\" onRequestClose={() => setShowDocModal(false)}>\n" +
  "        <View style={styles.modalOverlay}>\n" +
  "          <View style={styles.modal}>\n" +
  "            <Text style={styles.modalTitle}>Submit Document</Text>\n" +
  "            <Text style={styles.modalDesc}>Submit a KYC document for review. Provide a direct URL to the file.</Text>\n" +
  "            <Text style={styles.inputLabel}>Document Type *</Text>\n" +
  "            <View style={styles.docTypeRow}>\n" +
  "              {['Identification', 'ProofOfAddress', 'Selfie', 'Other'].map(type => (\n" +
  "                <TouchableOpacity key={type} style={[styles.dispTypeBtn, docType === type && styles.dispTypeBtnActive]} onPress={() => setDocType(type)} activeOpacity={0.7}>\n" +
  "                  <Text style={[styles.dispTypeBtnText, docType === type && styles.dispTypeBtnTextActive]}>{type === 'ProofOfAddress' ? 'Address' : type}</Text>\n" +
  "                </TouchableOpacity>\n" +
  "              ))}\n" +
  "            </View>\n" +
  "            <Text style={styles.inputLabel}>File URL *</Text>\n" +
  "            <TextInput style={styles.input} placeholder=\"https://example.com/document.pdf\" autoCapitalize=\"none\" autoCorrect={false} keyboardType=\"url\" value={docUrl} onChangeText={setDocUrl} />\n" +
  "            <View style={styles.modalActions}>\n" +
  "              <TouchableOpacity style={styles.cancelBtn} onPress={() => { setShowDocModal(false); setDocUrl(''); }}>\n" +
  "                <Text style={styles.cancelBtnText}>Cancel</Text>\n" +
  "              </TouchableOpacity>\n" +
  "              <TouchableOpacity style={[styles.primaryBtn, docSubmitting && styles.btnDisabled]} onPress={handleSubmitDocument} disabled={docSubmitting}>\n" +
  "                {docSubmitting ? <ActivityIndicator color=\"#FFF\" size=\"small\" /> : <Text style={styles.primaryBtnText}>Submit Document</Text>}\n" +
  "              </TouchableOpacity>\n" +
  "            </View>\n" +
  "          </View>\n" +
  "        </View>\n" +
  "      </Modal>\n" +
  "    </PullToRefreshScrollView>";

c = c.replace(modalEnd, newModals);

// Add styles
const styleSection = "  sectionTitle: {\n" +
  "    fontSize: 15,\n" +
  "    fontWeight: '700',\n" +
  "    color: '#0A2540',\n" +
  "    marginBottom: 10,\n" +
  "    marginTop: 4,\n" +
  "  },\n\n" +
  "  // Document List\n" +
  "  docListContainer: { marginBottom: 12 },\n" +
  "  docItem: {\n" +
  "    backgroundColor: '#FFFFFF', borderRadius: 10, padding: 12,\n" +
  "    marginBottom: 6, flexDirection: 'row', alignItems: 'center',\n" +
  "    justifyContent: 'space-between',\n" +
  "    shadowColor: '#000', shadowOffset: {width: 0, height: 1},\n" +
  "    shadowOpacity: 0.03, shadowRadius: 3, elevation: 1,\n" +
  "  },\n" +
  "  docItemLeft: { flex: 1 },\n" +
  "  docItemType: { fontSize: 13, fontWeight: '600', color: '#0A2540' },\n" +
  "  docItemStatus: { fontSize: 11, color: '#64748B', marginTop: 2 },\n" +
  "  docItemRight: { marginLeft: 8 },\n" +
  "  docResubmitBtn: { backgroundColor: '#FEF3C7', borderRadius: 8, paddingHorizontal: 12, paddingVertical: 6 },\n" +
  "  docResubmitText: { fontSize: 11, fontWeight: '600', color: '#92400E' },\n" +
  "  docTypeRow: { flexDirection: 'row', flexWrap: 'wrap', gap: 6, marginBottom: 8 },\n" +
  "  dispTypeBtn: { paddingHorizontal: 14, paddingVertical: 8, borderRadius: 10, backgroundColor: '#F1F5F9', borderWidth: 1, borderColor: '#E5E7EB' },\n" +
  "  dispTypeBtnActive: { backgroundColor: '#EEF2FF', borderColor: '#635BFF' },\n" +
  "  dispTypeBtnText: { fontSize: 12, fontWeight: '500', color: '#64748B' },\n" +
  "  dispTypeBtnTextActive: { color: '#635BFF', fontWeight: '600' },\n\n";

c = c.replace("  // Bank Picker", styleSection + "  // Bank Picker");

fs.writeFileSync(kycPath, c);
console.log('1/4 KycScreen updated successfully');

// ── 2. Create EscrowCreationScreen ──────────────────────────────────

const escrowPath = path.join(projectRoot, 'src/PayGuard.Mobile.RN/src/screens/EscrowCreationScreen.tsx');
const escrowContent = 
`/**
 * Escrow Creation Screen
 *
 * Allows the authenticated user to create a new escrow transaction:
 * 1. Enter the seller's Escrow ID → resolves to seller name/trust
 * 2. Enter amount, description, timeline
 * 3. Create the escrow → navigates to TransactionDetail
 */

import React, {useState, useCallback} from 'react';
import {
  View,
  Text,
  StyleSheet,
  ScrollView,
  TouchableOpacity,
  ActivityIndicator,
  Alert,
  TextInput,
  Platform,
} from 'react-native';
import type {NativeStackScreenProps} from '@react-navigation/native-stack';
import type {RootStackParamList} from '../../App';
import api from '../services/api';
import type {ApiError} from '../services/api';

type Props = NativeStackScreenProps<RootStackParamList, 'NewEscrow'>;

interface ResolvedSeller {
  id: string;
  firstName: string;
  lastName: string;
  trustBand: string;
  trustScore: number;
}

const DOC_TYPES = ['Identification', 'ProofOfAddress', 'Selfie', 'Other'];

const EscrowCreationScreen: React.FC<Props> = ({navigation}) => {
  // Step 1: Resolve seller
  const [sellerId, setSellerId] = useState('');
  const [seller, setSeller] = useState<ResolvedSeller | null>(null);
  const [resolving, setResolving] = useState(false);
  const [resolved, setResolved] = useState(false);

  // Step 2: Transaction details
  const [amount, setAmount] = useState('');
  const [currency, setCurrency] = useState('NGN');
  const [description, setDescription] = useState('');
  const [timelineDays, setTimelineDays] = useState('7');

  // Submission
  const [submitting, setSubmitting] = useState(false);

  const handleResolveSeller = useCallback(async () => {
    const clean = sellerId.replace(/-/g, '').trim();
    if (!clean || clean.length < 5) {
      Alert.alert('Error', 'Please enter a valid Escrow ID');
      return;
    }
    setResolving(true);
    setSeller(null);
    try {
      const result = await api.resolveEscrowId(clean);
      setSeller({
        id: result.id,
        firstName: result.firstName,
        lastName: result.lastName,
        trustBand: result.trustBand,
        trustScore: result.trustScore,
      });
      setResolved(true);
    } catch (err: any) {
      const apiErr = err as ApiError;
      Alert.alert('Not Found', apiErr.message || 'No user found with that Escrow ID');
      setSeller(null);
      setResolved(false);
    } finally {
      setResolving(false);
    }
  }, [sellerId]);

  const handleCreateEscrow = useCallback(async () => {
    if (!seller) {
      Alert.alert('Error', 'Please resolve the seller first');
      return;
    }
    const amt = parseFloat(amount);
    if (!amt || amt <= 0) {
      Alert.alert('Error', 'Please enter a valid amount');
      return;
    }
    if (amt > 50000000) {
      Alert.alert('Error', 'Amount cannot exceed NGN 50,000,000');
      return;
    }
    if (!description.trim()) {
      Alert.alert('Error', 'Please describe the transaction');
      return;
    }
    const days = parseInt(timelineDays, 10);
    if (!days || days < 1 || days > 90) {
      Alert.alert('Error', 'Timeline must be between 1 and 90 days');
      return;
    }
    setSubmitting(true);
    try {
      const txn = await api.createTransaction({
        sellerId: seller.id,
        amount: amt,
        currency: currency,
        description: description.trim(),
        timelineDays: days,
      });
      Alert.alert('Escrow Created!', 'Reference: ' + (txn.reference || txn.id?.substring(0, 8)), [
        {
          text: 'View Transaction',
          onPress: () => {
            navigation.replace('TransactionDetail', {transactionId: txn.id});
          },
        },
        {
          text: 'Done',
          style: 'cancel',
        },
      ]);
    } catch (err: any) {
      const apiErr = err as ApiError;
      Alert.alert('Error', apiErr.message || 'Failed to create escrow');
    } finally {
      setSubmitting(false);
    }
  }, [seller, amount, currency, description, timelineDays, navigation]);

  const handleReset = useCallback(() => {
    setSellerId('');
    setSeller(null);
    setResolved(false);
    setAmount('');
    setDescription('');
    setTimelineDays('7');
  }, []);

  const trustColor = (band: string) => {
    switch (band) {
      case 'Excellent': return '#00C853';
      case 'Average': return '#F59E0B';
      default: return '#FF3B30';
    }
  };

  return (
    <ScrollView
      style={styles.container}
      contentContainerStyle={styles.content}
      keyboardShouldPersistTaps="handled">
      <Text style={styles.pageTitle}>New Escrow Transaction</Text>
      <Text style={styles.pageDesc}>
        Create a secure escrow to buy or sell with confidence.
        Funds are held by PayGuard and only released when both parties confirm.
      </Text>

      {/* Step 1: Seller Lookup */}
      <View style={styles.card}>
        <Text style={styles.stepLabel}>Step 1</Text>
        <Text style={styles.sectionTitle}>Seller Escrow ID</Text>
        <Text style={styles.sectionDesc}>
          Enter the seller's Escrow ID to look up their identity.
        </Text>

        <TextInput
          style={[styles.input, resolved && styles.inputDone]}
          placeholder="e.g. 7K4M-8QRT-C"
          autoCapitalize="characters"
          autoCorrect={false}
          value={sellerId}
          onChangeText={(t) => {
            setSellerId(t.toUpperCase());
            if (resolved) { setResolved(false); setSeller(null); }
          }}
          editable={!resolved}
        />

        {resolved && seller ? (
          <View style={styles.sellerInfo}>
            <View style={styles.sellerAvatar}>
              <Text style={styles.sellerAvatarText}>
                {seller.firstName[0]}{seller.lastName[0]}
              </Text>
            </View>
            <View style={styles.sellerDetails}>
              <Text style={styles.sellerName}>{seller.firstName} {seller.lastName}</Text>
              <View style={styles.sellerTrustRow}>
                <View style={[styles.trustDot, {backgroundColor: trustColor(seller.trustBand)}]} />
                <Text style={[styles.trustText, {color: trustColor(seller.trustBand)}]}>
                  {seller.trustBand} ({seller.trustScore})
                </Text>
              </View>
            </View>
            <TouchableOpacity onPress={handleReset} activeOpacity={0.7}>
              <Text style={styles.changeBtn}>Change</Text>
            </TouchableOpacity>
          </View>
        ) : (
          <View style={styles.resolveRow}>
            <TouchableOpacity
              style={[styles.resolveBtn, resolving && styles.btnDisabled]}
              onPress={handleResolveSeller}
              disabled={resolving}>
              {resolving ? (
                <ActivityIndicator color="#FFF" size="small" />
              ) : (
                <Text style={styles.resolveBtnText}>Look Up</Text>
              )}
            </TouchableOpacity>
          </View>
        )}
      </View>

      {/* Step 2: Transaction Details */}
      {resolved && seller && (
        <View style={styles.card}>
          <Text style={styles.stepLabel}>Step 2</Text>
          <Text style={styles.sectionTitle}>Transaction Details</Text>

          <Text style={styles.inputLabel}>Amount *</Text>
          <View style={styles.amountRow}>
            <View style={styles.currencyPicker}>
              <Text style={styles.currencyText}>{currency}</Text>
            </View>
            <TextInput
              style={[styles.input, styles.amountInput]}
              placeholder="0.00"
              keyboardType="decimal-pad"
              value={amount}
              onChangeText={setAmount}
            />
          </View>

          {parseFloat(amount) > 0 && (
            <View style={styles.feePreview}>
              <View style={styles.feeRow}>
                <Text style={styles.feeLabel}>Platform Fee (1%)</Text>
                <Text style={styles.feeValue}>-' + String.fromCharCode(8358) + '{(parseFloat(amount) * 0.01).toFixed(2)}</Text>
              </View>
              <View style={styles.feeRow}>
                <Text style={styles.feeLabel}>Seller Payout</Text>
                <Text style={styles.feeValueBold}>' + String.fromCharCode(8358) + '{(parseFloat(amount) * 0.99).toFixed(2)}</Text>
              </View>
            </View>
          )}

          <Text style={styles.inputLabel}>Description *</Text>
          <TextInput
            style={[styles.input, styles.textArea]}
            placeholder="What are you buying/selling? Include key details..."
            multiline
            numberOfLines={3}
            maxLength={1000}
            value={description}
            onChangeText={setDescription}
          />
          <Text style={styles.charCount}>{description.length}/1000</Text>

          <Text style={styles.inputLabel}>Inspection Window (days) *</Text>
          <TextInput
            style={styles.input}
            placeholder="7"
            keyboardType="number-pad"
            maxLength={2}
            value={timelineDays}
            onChangeText={setTimelineDays}
          />
          <Text style={styles.inputHint}>
            Buyer has this many days to inspect the item before auto-release.
          </Text>

          <TouchableOpacity
            style={[styles.createBtn, submitting && styles.btnDisabled]}
            onPress={handleCreateEscrow}
            disabled={submitting}>
            {submitting ? (
              <ActivityIndicator color="#FFF" size="small" />
            ) : (
              <Text style={styles.createBtnText}>Create Escrow</Text>
            )}
          </TouchableOpacity>
        </View>
      )}

      {/* Info */}
      <View style={styles.infoBox}>
        <Text style={styles.infoIcon}>' + String.fromCharCode(128274) + '</Text>
        <Text style={styles.infoText}>
          PayGuard holds funds in escrow until both parties confirm satisfaction.
          A 1% platform fee is deducted from the seller's payout.
        </Text>
      </View>
    </ScrollView>
  );
};

const styles = StyleSheet.create({
  container: {flex: 1, backgroundColor: '#F8FAFC'},
  content: {padding: 16, paddingBottom: 40},
  pageTitle: {fontSize: 24, fontWeight: '700', color: '#0A2540', marginBottom: 4},
  pageDesc: {fontSize: 13, color: '#64748B', lineHeight: 18, marginBottom: 20},

  card: {
    backgroundColor: '#FFFFFF', borderRadius: 16, padding: 20, marginBottom: 16,
    shadowColor: '#000', shadowOffset: {width: 0, height: 2},
    shadowOpacity: 0.05, shadowRadius: 8, elevation: 2,
  },
  stepLabel: {
    fontSize: 10, fontWeight: '700', color: '#635BFF',
    textTransform: 'uppercase', letterSpacing: 1, marginBottom: 4,
  },
  sectionTitle: {fontSize: 16, fontWeight: '700', color: '#0A2540', marginBottom: 4},
  sectionDesc: {fontSize: 12, color: '#64748B', marginBottom: 14, lineHeight: 16},

  inputLabel: {fontSize: 12, fontWeight: '600', color: '#0A2540', marginBottom: 6, marginTop: 12},
  input: {
    backgroundColor: '#F8FAFC', borderWidth: 1, borderColor: '#E5E7EB',
    borderRadius: 12, paddingHorizontal: 14, paddingVertical: 12,
    fontSize: 15, color: '#0A2540',
  },
  inputDone: {borderColor: '#D1FAE5', backgroundColor: '#F0FDF4'},
  inputHint: {fontSize: 11, color: '#94A3B8', marginTop: 4},
  textArea: {minHeight: 80, textAlignVertical: 'top'},
  charCount: {fontSize: 10, color: '#94A3B8', textAlign: 'right', marginTop: 4},

  amountRow: {flexDirection: 'row', alignItems: 'center', gap: 10},
  currencyPicker: {
    backgroundColor: '#EEF2FF', borderRadius: 12, paddingHorizontal: 14,
    paddingVertical: 12, borderWidth: 1, borderColor: '#C7D2FE',
  },
  currencyText: {fontSize: 15, fontWeight: '700', color: '#635BFF'},
  amountInput: {flex: 1, fontSize: 20, fontWeight: '700'},

  feePreview: {backgroundColor: '#F8FAFC', borderRadius: 10, padding: 12, marginTop: 8},
  feeRow: {flexDirection: 'row', justifyContent: 'space-between', marginBottom: 4},
  feeLabel: {fontSize: 12, color: '#64748B'},
  feeValue: {fontSize: 12, color: '#64748B'},
  feeValueBold: {fontSize: 13, fontWeight: '700', color: '#0A2540'},

  resolveRow: {flexDirection: 'row', justifyContent: 'flex-end', marginTop: 12},
  resolveBtn: {backgroundColor: '#635BFF', borderRadius: 12, paddingHorizontal: 28, paddingVertical: 12},
  resolveBtnText: {color: '#FFF', fontSize: 14, fontWeight: '600'},
  btnDisabled: {opacity: 0.6},

  sellerInfo: {
    flexDirection: 'row', alignItems: 'center',
    backgroundColor: '#F0FDF4', borderRadius: 12, padding: 14, marginTop: 8,
  },
  sellerAvatar: {
    width: 44, height: 44, borderRadius: 22,
    backgroundColor: '#635BFF', justifyContent: 'center', alignItems: 'center', marginRight: 12,
  },
  sellerAvatarText: {color: '#FFF', fontSize: 16, fontWeight: '700'},
  sellerDetails: {flex: 1},
  sellerName: {fontSize: 15, fontWeight: '700', color: '#0A2540'},
  sellerTrustRow: {flexDirection: 'row', alignItems: 'center', marginTop: 4},
  trustDot: {width: 8, height: 8, borderRadius: 4, marginRight: 6},
  trustText: {fontSize: 12, fontWeight: '600'},
  changeBtn: {fontSize: 13, color: '#635BFF', fontWeight: '600'},

  createBtn: {
    backgroundColor: '#00C853', borderRadius: 14, paddingVertical: 16,
    alignItems: 'center', marginTop: 20,
  },
  createBtnText: {color: '#FFF', fontSize: 16, fontWeight: '700'},

  infoBox: {
    flexDirection: 'row', backgroundColor: '#EEF2FF', borderRadius: 12,
    padding: 14, alignItems: 'flex-start',
  },
  infoIcon: {fontSize: 16, marginRight: 10, marginTop: 1},
  infoText: {flex: 1, fontSize: 12, color: '#4338CA', lineHeight: 17},
});

export default EscrowCreationScreen;
`;

fs.writeFileSync(escrowPath, escrowContent);
console.log('2/4 EscrowCreationScreen created');

// ── 3. Update App.tsx ────────────────────────────────────────────────

const appPath = path.join(projectRoot, 'src/PayGuard.Mobile.RN/App.tsx');
let appContent = fs.readFileSync(appPath, 'utf8');

appContent = appContent.replace(
  "import TransactionDetailScreen from './src/screens/TransactionDetailScreen';",
  "import TransactionDetailScreen from './src/screens/TransactionDetailScreen';\nimport EscrowCreationScreen from './src/screens/EscrowCreationScreen';"
);

appContent = appContent.replace(
  '  TransactionDetail: {transactionId: string};',
  '  TransactionDetail: {transactionId: string};\n  NewEscrow: undefined;'
);

appContent = appContent.replace(
  '          <Stack.Screen\n            name="TransactionDetail"\n            component={TransactionDetailScreen}',
  '          <Stack.Screen\n            name="NewEscrow"\n            component={EscrowCreationScreen}\n            options={{\n              title: \'New Escrow\',\n              headerBackTitle: \'Back\',\n            }}\n          />\n          <Stack.Screen\n            name="TransactionDetail"\n            component={TransactionDetailScreen}'
);

fs.writeFileSync(appPath, appContent);
console.log('3/4 App.tsx updated');

// ── 4. Update HomeScreen ────────────────────────────────────────────

const homePath = path.join(projectRoot, 'src/PayGuard.Mobile.RN/src/screens/HomeScreen.tsx');
let homeContent = fs.readFileSync(homePath, 'utf8');

homeContent = homeContent.replace(
  `        <TouchableOpacity
          style={styles.primaryButton}
          onPress={() => navigation.navigate('Dashboard')}
          activeOpacity={0.8}>
          <Text style={styles.primaryButtonText}>Dashboard</Text>
        </TouchableOpacity>`,
  `        <TouchableOpacity
          style={styles.primaryButton}
          onPress={() => navigation.navigate('NewEscrow')}
          activeOpacity={0.8}>
          <Text style={styles.primaryButtonText}>New Escrow</Text>
        </TouchableOpacity>
        <TouchableOpacity
          style={styles.secondaryButton}
          onPress={() => navigation.navigate('Dashboard')}
          activeOpacity={0.8}>
          <Text style={styles.secondaryButtonText}>Dashboard</Text>
        </TouchableOpacity>`
);

fs.writeFileSync(homePath, homeContent);
console.log('4/4 HomeScreen updated');

console.log('\nAll mobile screen updates complete!');
