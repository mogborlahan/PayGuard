/**
 * Profile Screen
 *
 * Shows the authenticated user's profile information including:
 * - Name, email, username
 * - KYC status and trust score
 * - Role-relevant Escrow ID (Buyer sees Buyer Escrow ID, Seller sees Seller Escrow ID)
 */

import React, {useState, useEffect, useCallback} from 'react';
import Clipboard from '@react-native-clipboard/clipboard';
import {
  View,
  Text,
  StyleSheet,
  TouchableOpacity,
  ActivityIndicator,
  Alert,
  Platform,
  ToastAndroid,
} from 'react-native';
import PullToRefreshScrollView from '../components/PullToRefreshScrollView';
import api from '../services/api';

interface UserProfile {
  id: string;
  email: string;
  firstName: string;
  lastName: string;
  emailVerified: boolean;
  phoneVerified: boolean;
  kycStatus: string;
  trustScore: number;
  username?: string;
  escrowId?: string | null;
  buyerEscrowId?: string | null;
  roles?: string[];
}

const ProfileScreen: React.FC = () => {
  const [profile, setProfile] = useState<UserProfile | null>(null);
  const [loading, setLoading] = useState(true);
  const [refreshing, setRefreshing] = useState(false);

  const loadProfile = useCallback(async (keepContent?: boolean) => {
    try {
      if (keepContent) {
        setRefreshing(true);
      } else {
        setLoading(true);
      }
      const data = await api.getProfile();
      setProfile(data);
    } catch (err: any) {
      console.warn('Failed to load profile:', err.message);
    } finally {
      setLoading(false);
      setRefreshing(false);
    }
  }, []);

  useEffect(() => {
    loadProfile();
  }, [loadProfile]);

  if (loading) {
    return (
      <View style={styles.centered}>
        <ActivityIndicator size="large" color="#635BFF" />
        <Text style={styles.loadingText}>Loading profile...</Text>
      </View>
    );
  }

  if (!profile) {
    return (
      <View style={styles.centered}>
        <Text style={styles.loadingText}>Could not load profile.</Text>
        <TouchableOpacity style={styles.retryBtn} onPress={() => loadProfile()}>
          <Text style={styles.retryBtnText}>Retry</Text>
        </TouchableOpacity>
      </View>
    );
  }

  const copyEscrowId = useCallback((id: string) => {
    if (!id) return;
    const formatted = formatEscrowId(id);
    Clipboard.setString(formatted);
    if (Platform.OS === 'android') {
      ToastAndroid.show('Escrow ID copied!', ToastAndroid.SHORT);
    } else {
      Alert.alert('Copied!', 'Escrow ID copied to clipboard.');
    }
  }, []);

  const rotateEscrowId = useCallback(async () => {
    Alert.alert(
      'Rotate Escrow ID',
      'Are you sure? This will generate new IDs and the old ones will stop working.',
      [
        {text: 'Cancel', style: 'cancel'},
        {text: 'Rotate', style: 'destructive', onPress: async () => {
          try {
            const res = await api.post('/v1/kyc/rotate-escrow-id', {});
            Alert.alert('Success', 'Escrow IDs rotated!');
            loadProfile();
          } catch (err: any) {
            Alert.alert('Error', err.message || 'Failed to rotate Escrow IDs');
          }
        }},
      ],
    );
  }, [loadProfile]);

  const initials = ((profile.firstName?.[0] || '') + (profile.lastName?.[0] || '')).toUpperCase() || '?';
  const scorePercent = Math.min(Math.round(profile.trustScore || 0), 100);
  const scoreColor = scorePercent >= 75 ? '#00C853' : scorePercent >= 40 ? '#F59E0B' : '#FF3B30';

  // Format raw EscrowID (e.g. "7K4M8QRTC") into hyphenated form (e.g. "7K4M-8QRT-C")
  const formatEscrowId = (id: string | null | undefined): string => {
    if (!id || id.length < 9) return id || '-';
    return id.replace(/^(.{4})(.{4})(.)$/, '$1-$2-$3');
  };

  // Role-relative escrow ID: buyer sees Buyer ID, seller sees Seller ID
  const isSeller = Array.isArray(profile.roles) && profile.roles.some(r => r.toLowerCase() === 'seller');
  const relevantEscrowId = isSeller ? (profile.escrowId || null) : (profile.buyerEscrowId || null);
  const hasEscrow = !!relevantEscrowId;

  return (
    <PullToRefreshScrollView
      style={styles.container}
      contentContainerStyle={styles.content}
      refreshing={refreshing}
      onRefresh={() => loadProfile(true)}>
      {/* Refresh Button */}          <TouchableOpacity style={styles.refreshBtn} onPress={() => loadProfile(true)} activeOpacity={0.7}>
        <Text style={styles.refreshBtnText}>⟳ Refresh</Text>
      </TouchableOpacity>

      {/* Profile Header — avatar left, name right, username below */}
      <View style={styles.headerCard}>
        <View style={styles.headerRow}>
          <View style={styles.avatar}>
            <Text style={styles.avatarText}>{initials}</Text>
          </View>
          <View style={styles.headerInfo}>
            <Text style={styles.fullName}>{profile.firstName} {profile.lastName}</Text>
            {profile.username ? (
              <Text style={styles.username}>@{profile.username}</Text>
            ) : null}
            <View style={styles.headerRole}>
              <Text style={styles.roleBadge}>{isSeller ? 'Seller' : 'Buyer'}</Text>
            </View>
          </View>
        </View>
      </View>

      {/* KYC Status */}
      <View style={styles.card}>
        <View style={styles.row}>
          <View style={styles.statusBadge}>
            <View style={[styles.statusDot, {backgroundColor: profile.kycStatus === 'Verified' ? '#00C853' : profile.kycStatus === 'Pending' ? '#F59E0B' : '#94A3B8'}]} />
            <Text style={styles.statusText}>{profile.kycStatus || 'Incomplete'}</Text>
          </View>
          <View style={styles.scoreCircle}>
            <Text style={[styles.scoreCircleText, {color: scoreColor}]}>{scorePercent}%</Text>
          </View>
        </View>
      </View>

      {/* Trust Score */}
      <View style={styles.card}>
        <Text style={styles.sectionTitle}>Trust Score</Text>
        <View style={styles.scoreBarBg}>
          <View style={[styles.scoreBarFill, {width: `${scorePercent}%`, backgroundColor: scoreColor}]} />
        </View>
        <Text style={styles.scoreValue}>{profile.trustScore || 0}</Text>
      </View>

      {/* Account Details */}
      <View style={styles.card}>
        <Text style={styles.sectionTitle}>Account Details</Text>
        <View style={styles.detailRow}>
          <Text style={styles.detailLabel}>Email</Text>
          <Text style={styles.detailValue}>{profile.email}</Text>
        </View>
        <View style={styles.detailRow}>
          <Text style={styles.detailLabel}>Email Verified</Text>
          <Text style={[styles.detailValue, {color: profile.emailVerified ? '#00C853' : '#FF3B30'}]}>
            {profile.emailVerified ? 'Yes' : 'No'}
          </Text>
        </View>
        <View style={styles.detailRow}>
          <Text style={styles.detailLabel}>Phone Verified</Text>
          <Text style={[styles.detailValue, {color: profile.phoneVerified ? '#00C853' : '#FF3B30'}]}>
            {profile.phoneVerified ? 'Yes' : 'No'}
          </Text>
        </View>
      </View>

      {/* Escrow ID — role-relative with Copy + Rotate */}
      <View style={styles.card}>
        <Text style={styles.sectionTitle}>{isSeller ? 'Seller' : 'Buyer'} Escrow ID</Text>
        {hasEscrow ? (
          <>
            <View style={styles.escrowRow}>
              <Text style={styles.escrowIcon}>{isSeller ? '🔒' : '🔑'}</Text>
              <View style={styles.escrowInfo}>
                <Text style={styles.escrowLabel}>{isSeller ? 'Seller Escrow ID' : 'Buyer Escrow ID'}</Text>
                <Text style={styles.escrowValue}>{formatEscrowId(relevantEscrowId)}</Text>
              </View>
            </View>
            <View style={styles.escrowActions}>
              <TouchableOpacity
                style={styles.escrowCopyBtn}
                onPress={() => copyEscrowId(relevantEscrowId!)}
                activeOpacity={0.7}>
                <Text style={styles.escrowCopyText}>Copy</Text>
              </TouchableOpacity>
              {!isSeller && (
                <TouchableOpacity
                  style={styles.escrowRotateBtn}
                  onPress={rotateEscrowId}
                  activeOpacity={0.7}>
                  <Text style={styles.escrowRotateText}>Rotate</Text>
                </TouchableOpacity>
              )}
            </View>
          </>
        ) : (
          <>
            <Text style={styles.emptyText}>No Escrow ID assigned yet</Text>
            <Text style={styles.emptyHint}>Complete KYC verification to receive your Escrow ID</Text>
          </>
        )}
      </View>
    </PullToRefreshScrollView>
  );
};

const styles = StyleSheet.create({
  container: {flex: 1, backgroundColor: '#F8FAFC'},
  content: {padding: 16, paddingBottom: 40},
  centered: {flex: 1, justifyContent: 'center', alignItems: 'center', backgroundColor: '#F8FAFC'},
  loadingText: {marginTop: 12, color: '#64748B', fontSize: 14},
  retryBtn: {marginTop: 12, backgroundColor: '#635BFF', borderRadius: 10, paddingHorizontal: 20, paddingVertical: 10},
  retryBtnText: {color: '#FFF', fontSize: 14, fontWeight: '600'},
  refreshBtn: {
    alignSelf: 'flex-end', paddingHorizontal: 14, paddingVertical: 6,
    marginBottom: 4,
  },
  refreshBtnText: {fontSize: 13, color: '#635BFF', fontWeight: '600'},

  // Header
  headerCard: {
    backgroundColor: '#FFFFFF', borderRadius: 20, padding: 20,
    marginBottom: 16,
    shadowColor: '#000', shadowOffset: {width: 0, height: 2},
    shadowOpacity: 0.05, shadowRadius: 8, elevation: 2,
  },
  headerRow: {
    flexDirection: 'row', alignItems: 'center',
  },
  headerInfo: {
    flex: 1, marginLeft: 50,
  },
  avatar: {
    width: 64, height: 64, borderRadius: 32,
    backgroundColor: '#635BFF', justifyContent: 'center', alignItems: 'center',
  },
  avatarText: {color: '#FFFFFF', fontSize: 24, fontWeight: '800'},
  fullName: {fontSize: 20, fontWeight: '700', color: '#0A2540'},
  username: {fontSize: 14, color: '#64748B', marginTop: 2},
  headerRole: {marginTop: 4},
  roleBadge: {
    fontSize: 11, fontWeight: '600', color: '#635BFF',
    backgroundColor: '#EEF2FF', paddingHorizontal: 8, paddingVertical: 2,
    borderRadius: 8, overflow: 'hidden', alignSelf: 'flex-start',
  },

  // Card
  card: {
    backgroundColor: '#FFFFFF', borderRadius: 14, padding: 16,
    marginBottom: 12,
    shadowColor: '#000', shadowOffset: {width: 0, height: 1},
    shadowOpacity: 0.04, shadowRadius: 4, elevation: 1,
  },
  row: {flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between'},
  statusBadge: {flexDirection: 'row', alignItems: 'center'},
  statusDot: {width: 10, height: 10, borderRadius: 5, marginRight: 8},
  statusText: {fontSize: 15, fontWeight: '600', color: '#0A2540'},

  // Trust Score
  scoreBarBg: {
    height: 8, backgroundColor: '#E5E7EB', borderRadius: 4,
    marginTop: 8, overflow: 'hidden',
  },
  scoreBarFill: {height: '100%', borderRadius: 4},
  scoreValue: {fontSize: 13, color: '#64748B', marginTop: 6, textAlign: 'right'},
  scoreCircle: {
    width: 48, height: 48, borderRadius: 24,
    backgroundColor: '#F1F5F9', justifyContent: 'center', alignItems: 'center',
  },
  scoreCircleText: {fontSize: 14, fontWeight: '700'},

  // Section
  sectionTitle: {fontSize: 14, fontWeight: '600', color: '#0A2540', marginBottom: 10},
  detailRow: {
    flexDirection: 'row', justifyContent: 'space-between',
    paddingVertical: 8, borderBottomWidth: 1, borderBottomColor: '#F1F5F9',
  },
  detailLabel: {fontSize: 13, color: '#64748B'},
  detailValue: {fontSize: 13, fontWeight: '500', color: '#0A2540'},

  // Escrow
  escrowRow: {
    flexDirection: 'row', alignItems: 'center',
    marginTop: 8, paddingVertical: 6,
  },
  escrowIcon: {fontSize: 20, marginRight: 10},
  escrowInfo: {flex: 1},
  escrowLabel: {fontSize: 12, color: '#64748B', fontWeight: '500'},
  escrowValue: {
    fontSize: 15, fontWeight: '700', color: '#635BFF',
    fontFamily: 'monospace', marginTop: 2, letterSpacing: 1,
  },
  escrowActions: {
    flexDirection: 'row', gap: 10, marginTop: 12,
  },
  escrowCopyBtn: {
    flex: 1, backgroundColor: '#635BFF', borderRadius: 10,
    paddingVertical: 10, alignItems: 'center',
  },
  escrowCopyText: {color: '#FFF', fontSize: 13, fontWeight: '600'},
  escrowRotateBtn: {
    flex: 1, backgroundColor: '#FEF3C7', borderRadius: 10,
    paddingVertical: 10, alignItems: 'center', borderWidth: 1, borderColor: '#F59E0B',
  },
  escrowRotateText: {color: '#92400E', fontSize: 13, fontWeight: '600'},
  emptyText: {fontSize: 13, color: '#64748B', textAlign: 'center'},
  emptyHint: {fontSize: 11, color: '#94A3B8', textAlign: 'center', marginTop: 4},
});

export default ProfileScreen;
