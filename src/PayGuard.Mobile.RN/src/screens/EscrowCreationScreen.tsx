/**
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
