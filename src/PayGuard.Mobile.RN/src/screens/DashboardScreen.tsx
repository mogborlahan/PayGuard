/**
 * Dashboard Screen
 *
 * Displays stat cards with the redesigned layout:
 * - Icon + label on same line (top)
 * - Value centered bigger (middle)
 * - Description bottom-center (smaller, dull)
 */

import React, {useState, useEffect, useCallback} from 'react';
import {
  View,
  Text,
  StyleSheet,
  ScrollView,
  TouchableOpacity,
  ActivityIndicator,
  RefreshControl,
  Platform,
} from 'react-native';
import {useNavigation} from '@react-navigation/native';
import type {NativeStackNavigationProp} from '@react-navigation/native-stack';
import type {RootStackParamList} from '../../App';
import api from '../services/api';
import type {ApiError} from '../services/api';

type Nav = NativeStackNavigationProp<RootStackParamList>;

interface DashboardData {
  trustScore: number;
  kycStatus: string;
  kycScore: number;
  escrowCount: number;
  totalTransactions: number;
  fundsInEscrow: number;
  fundsReleased: number;
  emailVerified: boolean;
  phoneVerified: boolean;
  withdrawalAccount: boolean;
  disputeCount: number;
}

const DashboardScreen: React.FC = () => {
  const navigation = useNavigation<Nav>();
  const [data, setData] = useState<DashboardData | null>(null);
  const [loading, setLoading] = useState(true);
  const [refreshing, setRefreshing] = useState(false);
  const [activeTransactions, setActiveTransactions] = useState<any[]>([]);

  const loadDashboard = useCallback(async (pullRefresh?: boolean) => {
    try {
      if (pullRefresh) {
        setRefreshing(true);
      } else {
        setLoading(true);
      }
      const [profile, kyc, transactions, disputes] = await Promise.all([
        api.getProfile(),
        api.getKycStatus(),
        api.getTransactions(),
        api.getDisputes(),
      ]);

      const txns = Array.isArray(transactions) ? transactions : [];
      const activeTxns = txns.filter(
        (t: any) =>
          !['Released', 'Cancelled', 'Refunded', 'Closed'].includes(t.status),
      );
      setActiveTransactions(activeTxns.slice(0, 5));
      const fundsInEscrow = txns
        .filter((t: any) =>
          [
            'AwaitingFunding',
            'Funded',
            'InProgress',
            'Delivered',
            'Disputed',
            'BuyerAccepted',
            'AwaitingBuyerAccept',
          ].includes(t.status),
        )
        .reduce((s: number, t: any) => s + Number(t.amount || 0), 0);
      const fundsReleased = txns
        .filter((t: any) => t.status === 'Released')
        .reduce((s: number, t: any) => s + Number(t.amount || 0), 0);

      const disputeList = Array.isArray(disputes) ? disputes : [];
      setData({
        trustScore: profile.trustScore || 0,
        kycStatus: profile.kycStatus || 'Incomplete',
        kycScore: kyc?.trustScore || profile.trustScore || 0,
        escrowCount: activeTxns.length,
        totalTransactions: txns.length,
        fundsInEscrow,
        fundsReleased,
        emailVerified: profile.emailVerified || false,
        phoneVerified: profile.phoneVerified || false,
        withdrawalAccount: !!(kyc?.bankName && kyc?.bankAccountNumber),
        disputeCount: disputeList.length,
      });
    } catch (err: any) {
      const apiErr = err as ApiError;
      console.warn('Failed to load dashboard:', apiErr.message);
      // If lockdown is detected globally, the LockdownBanner handles the UI
    } finally {
      setLoading(false);
      setRefreshing(false);
    }
  }, []);

  useEffect(() => {
    loadDashboard();
  }, [loadDashboard]);

  if (loading) {
    return (
      <View style={styles.centered}>
        <ActivityIndicator size="large" color="#635BFF" />
        <Text style={styles.loadingText}>Loading dashboard...</Text>
      </View>
    );
  }

  if (!data) {
    return (
      <View style={styles.centered}>
        <Text style={styles.loadingText}>Could not load dashboard.</Text>
        <TouchableOpacity style={styles.retryBtn} onPress={() => loadDashboard()}>
          <Text style={styles.retryBtnText}>Retry</Text>
        </TouchableOpacity>
      </View>
    );
  }

  const scorePercent = Math.min(Math.round(data.trustScore), 100);
  const scoreColor = scorePercent >= 75 ? '#00C853' : scorePercent >= 40 ? '#F59E0B' : '#FF3B30';

  return (
    <ScrollView
      style={styles.container}
      contentContainerStyle={styles.content}
      refreshControl={
        <RefreshControl refreshing={refreshing} onRefresh={() => loadDashboard(true)} />
      }>
      {/* Header */}
      <View style={styles.header}>
        <Text style={styles.headerTitle}>Dashboard</Text>
        <Text style={styles.headerDate}>
          {new Date().toLocaleDateString('en-US', {
            weekday: 'long',
            year: 'numeric',
            month: 'long',
            day: 'numeric',
          })}
        </Text>
      </View>

      {/* Stat Cards Grid */}
      <View style={styles.cardsGrid}>
        {/* Trust Score Card */}
        <TouchableOpacity
          style={styles.statCard}
          activeOpacity={0.8}
          onPress={() => navigation.navigate('Profile')}>
          <View style={styles.cardHeader}>
            <View style={[styles.cardIcon, {backgroundColor: scoreColor + '20'}]}>
              <Text style={[styles.cardIconText, {color: scoreColor}]}>★</Text>
            </View>
            <Text style={styles.cardLabel}>Trust Score</Text>
          </View>
          <Text style={[styles.cardValue, {color: scoreColor}]}>
            {data.trustScore}
          </Text>
          <Text style={styles.cardSub}>
            {scorePercent >= 75
              ? 'Verified — reliable trader'
              : scorePercent >= 40
              ? 'Notice — limited history'
              : 'Critical — high risk'}
          </Text>
        </TouchableOpacity>

        {/* KYC Status Card */}
        <TouchableOpacity
          style={styles.statCard}
          activeOpacity={0.8}
          onPress={() => navigation.navigate('KYC')}>
          <View style={styles.cardHeader}>
            <View
              style={[
                styles.cardIcon,
                {
                  backgroundColor:
                    data.kycStatus === 'Verified'
                      ? '#00C85320'
                      : data.kycStatus === 'Pending'
                      ? '#F59E0B20'
                      : '#94A3B820',
                },
              ]}>
              <Text
                style={[
                  styles.cardIconText,
                  {
                    color:
                      data.kycStatus === 'Verified'
                        ? '#00C853'
                        : data.kycStatus === 'Pending'
                        ? '#F59E0B'
                        : '#94A3B8',
                  },
                ]}>
                🛡
              </Text>
            </View>
            <Text style={styles.cardLabel}>KYC Status</Text>
          </View>
          <Text
            style={[
              styles.cardValue,
              {fontSize: 22},
              {
                color:
                  data.kycStatus === 'Verified'
                    ? '#00C853'
                    : data.kycStatus === 'Pending'
                    ? '#F59E0B'
                    : '#94A3B8',
              },
            ]}>
            {data.kycStatus}
          </Text>
          <Text style={styles.cardSub}>
            {data.kycStatus === 'Verified'
              ? 'All verifications complete'
              : data.kycStatus === 'Pending'
              ? 'Under review'
              : 'Complete verification'}
          </Text>
        </TouchableOpacity>

        {/* Verification Progress Card */}
        <View style={styles.statCard}>
          <View style={styles.cardHeader}>
            <View style={[styles.cardIcon, {backgroundColor: '#635BFF20'}]}>
              <Text style={[styles.cardIconText, {color: '#635BFF'}]}>✓</Text>
            </View>
            <Text style={styles.cardLabel}>Verifications</Text>
          </View>
          <Text style={[styles.cardValue, {color: '#635BFF', fontSize: 22}]}>
            {[data.emailVerified, data.phoneVerified, data.withdrawalAccount].filter(Boolean).length}
            <Text style={{fontSize: 14, color: '#94A3B8'}}> /3</Text>
          </Text>
          <Text style={styles.cardSub}>
            {data.emailVerified ? 'Email ✓' : 'Email ✗'}{' | '}
            {data.phoneVerified ? 'Phone ✓' : 'Phone ✗'}
          </Text>
        </View>

        {/* Total Transactions Card */}
        <View style={styles.statCard}>
          <View style={styles.cardHeader}>
            <View style={[styles.cardIcon, {backgroundColor: '#3B82F620'}]}>
              <Text style={[styles.cardIconText, {color: '#3B82F6'}]}>📄</Text>
            </View>
            <Text style={styles.cardLabel}>Transactions</Text>
          </View>
          <Text style={[styles.cardValue, {color: '#3B82F6'}]}>
            {data.totalTransactions}
          </Text>
          <Text style={styles.cardSub}>
            {data.totalTransactions > 0
              ? data.totalTransactions + ' total'
              : 'No transactions yet'}
          </Text>
        </View>

        {/* Funds Released Card */}
        <View style={styles.statCard}>
          <View style={styles.cardHeader}>
            <View style={[styles.cardIcon, {backgroundColor: '#00C85320'}]}>
              <Text style={[styles.cardIconText, {color: '#00C853'}]}>✓</Text>
            </View>
            <Text style={styles.cardLabel}>Funds Released</Text>
          </View>
          <Text style={[styles.cardValue, {color: '#00C853', fontSize: 22}]}>
            ₦{Number(data.fundsReleased).toLocaleString()}
          </Text>
          <Text style={styles.cardSub}>
            {data.fundsReleased > 0 ? 'Released to sellers' : 'No releases yet'}
          </Text>
        </View>

        {/* Escrow Status Card */}
        <View style={styles.statCard}>
          <View style={styles.cardHeader}>
            <View style={[styles.cardIcon, {backgroundColor: '#8B5CF620'}]}>
              <Text style={[styles.cardIconText, {color: '#8B5CF6'}]}>🔒</Text>
            </View>
            <Text style={styles.cardLabel}>Funds in Escrow</Text>
          </View>
          <Text style={[styles.cardValue, {color: '#8B5CF6', fontSize: 22}]}>
            ₦{Number(data.fundsInEscrow).toLocaleString()}
          </Text>
          <Text style={styles.cardSub}>
            {data.escrowCount > 0
              ? data.escrowCount + ' active escrow' + (data.escrowCount > 1 ? 's' : '')
              : 'No active escrows'}
          </Text>
        </View>

        {/* Disputes Card */}
        <TouchableOpacity
          style={styles.statCard}
          activeOpacity={0.8}
          onPress={() => navigation.navigate('Disputes')}>
          <View style={styles.cardHeader}>
            <View style={[styles.cardIcon, {backgroundColor: '#F59E0B20'}]}>
              <Text style={[styles.cardIconText, {color: '#F59E0B'}]}>⚖</Text>
            </View>
            <Text style={styles.cardLabel}>Disputes</Text>
          </View>
          <Text style={[styles.cardValue, {color: '#F59E0B', fontSize: 22}]}>
            {data.disputeCount}
          </Text>
          <Text style={styles.cardSub}>
            {data.disputeCount > 0
              ? 'Open dispute' + (data.disputeCount > 1 ? 's' : '') + ' to resolve'
              : 'No disputes'}
          </Text>
        </TouchableOpacity>
      </View>

      {/* Quick Actions */}
      <Text style={styles.sectionTitle}>Quick Actions</Text>
      <View style={styles.actionsGrid}>
        <TouchableOpacity
          style={styles.actionCard}
          onPress={() => navigation.navigate('KYC')}
          activeOpacity={0.8}>
          <Text style={styles.actionIcon}>🛡</Text>
          <Text style={styles.actionLabel}>KYC</Text>
          <Text style={styles.actionDesc}>Verify identity</Text>
        </TouchableOpacity>

        <TouchableOpacity
          style={styles.actionCard}
          onPress={() => navigation.navigate('Profile')}
          activeOpacity={0.8}>
          <Text style={styles.actionIcon}>👤</Text>
          <Text style={styles.actionLabel}>Profile</Text>
          <Text style={styles.actionDesc}>View account</Text>
        </TouchableOpacity>

        <TouchableOpacity
          style={styles.actionCard}
          onPress={() => navigation.navigate('Disputes')}
          activeOpacity={0.8}>
          <Text style={styles.actionIcon}>⚖️</Text>
          <Text style={styles.actionLabel}>Disputes</Text>
          <Text style={styles.actionDesc}>Resolve issues</Text>
        </TouchableOpacity>
      </View>

      {/* Active Transactions */}
      {activeTransactions.length > 0 && (
        <View style={{marginTop: 16}}>
          <View style={{flexDirection: 'row', justifyContent: 'space-between', alignItems: 'center', marginBottom: 10}}>
            <Text style={styles.sectionTitle}>Active Transactions</Text>
            <TouchableOpacity onPress={() => {
              if (activeTransactions.length > 0) {
                navigation.navigate('TransactionDetail', {transactionId: activeTransactions[0].id});
              }
            }} activeOpacity={0.7}>
              <Text style={{fontSize: 12, color: '#635BFF', fontWeight: '600'}}>View latest</Text>
            </TouchableOpacity>
          </View>
          {activeTransactions.slice(0, 5).map((t: any) => {
            const txnStatusColor = (['Released','Completed'].includes(t.status) ? '#00C853' :
              ['AwaitingFunding','Pending'].includes(t.status) ? '#F59E0B' :
              ['Disputed'].includes(t.status) ? '#FF3B30' : '#635BFF');
            return (
              <TouchableOpacity
                key={t.id}
                style={{
                  backgroundColor: '#FFFFFF', borderRadius: 12, padding: 14,
                  marginBottom: 8, flexDirection: 'row', alignItems: 'center',
                  shadowColor: '#000', shadowOffset: {width: 0, height: 1},
                  shadowOpacity: 0.04, shadowRadius: 4, elevation: 1,
                }}
                activeOpacity={0.7}
                onPress={() => navigation.navigate('TransactionDetail', {transactionId: t.id})}>
                <View style={{flex: 1}}>
                  <Text style={{fontSize: 13, fontWeight: '600', color: '#0A2540'}}>
                    {t.reference || t.description?.substring(0, 30) || t.id?.substring(0, 8) || 'Transaction'}
                  </Text>
                  <Text style={{fontSize: 11, color: '#94A3B8', marginTop: 2}}>
                    ₦{Number(t.amount || 0).toLocaleString()} · {t.currency || 'NGN'}
                  </Text>
                </View>
                <View style={{backgroundColor: txnStatusColor + '15', borderRadius: 6, paddingHorizontal: 8, paddingVertical: 3}}>
                  <Text style={{fontSize: 11, fontWeight: '600', color: txnStatusColor}}>{t.status}</Text>
                </View>
              </TouchableOpacity>
            );
          })}
        </View>
      )}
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
  retryBtn: {
    marginTop: 12,
    backgroundColor: '#635BFF',
    borderRadius: 10,
    paddingHorizontal: 20,
    paddingVertical: 10,
  },
  retryBtnText: {color: '#FFF', fontSize: 14, fontWeight: '600'},

  // Header
  header: {marginBottom: 20},
  headerTitle: {fontSize: 24, fontWeight: '700', color: '#0A2540', marginBottom: 2},
  headerDate: {fontSize: 13, color: '#64748B'},

  // Section
  sectionTitle: {
    fontSize: 15,
    fontWeight: '600',
    color: '#0A2540',
    marginBottom: 12,
    marginTop: 4,
  },

  // Cards Grid
  cardsGrid: {
    flexDirection: 'row',
    flexWrap: 'wrap',
    gap: 12,
    marginBottom: 20,
  },

  // Redesigned Stat Card — icon+label top row, value centered, desc bottom
  statCard: {
    backgroundColor: '#FFFFFF',
    borderRadius: 16,
    padding: 16,
    width: Platform.OS === 'web' ? '48%' : '47%',
    minHeight: 150,
    shadowColor: '#000',
    shadowOffset: {width: 0, height: 1},
    shadowOpacity: 0.04,
    shadowRadius: 4,
    elevation: 1,
  },
  cardHeader: {
    flexDirection: 'row',
    alignItems: 'center',
    gap: 8,
    marginBottom: 0,
  },
  cardIcon: {
    width: 28,
    height: 28,
    borderRadius: 8,
    justifyContent: 'center',
    alignItems: 'center',
  },
  cardIconText: {fontSize: 14, fontWeight: '700'},
  cardLabel: {
    fontSize: 10,
    fontWeight: '600',
    color: '#64748B',
    textTransform: 'uppercase',
    letterSpacing: 0.4,
  },
  cardValue: {
    flex: 1,
    textAlign: 'center',
    textAlignVertical: 'center',
    fontSize: 28,
    fontWeight: '800',
    letterSpacing: -0.5,
    includeFontPadding: false,
    paddingVertical: 8,
  },
  cardSub: {
    textAlign: 'center',
    fontSize: 11,
    color: '#94A3B8',
    lineHeight: 15,
  },

  // Quick Actions
  actionsGrid: {
    flexDirection: 'row',
    gap: 12,
  },
  actionCard: {
    flex: 1,
    backgroundColor: '#FFFFFF',
    borderRadius: 14,
    padding: 16,
    alignItems: 'center',
    shadowColor: '#000',
    shadowOffset: {width: 0, height: 1},
    shadowOpacity: 0.04,
    shadowRadius: 4,
    elevation: 1,
  },
  actionIcon: {fontSize: 24, marginBottom: 6},
  actionLabel: {fontSize: 13, fontWeight: '600', color: '#0A2540', marginBottom: 2},
  actionDesc: {fontSize: 11, color: '#94A3B8'},

});

export default DashboardScreen;
