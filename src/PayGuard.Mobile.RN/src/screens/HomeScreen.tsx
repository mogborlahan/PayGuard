import React from 'react';
import {View, Text, StyleSheet, TouchableOpacity} from 'react-native';
import type {NativeStackScreenProps} from '@react-navigation/native-stack';
import type {RootStackParamList} from '../../App';

type Props = NativeStackScreenProps<RootStackParamList, 'Home'>;

const HomeScreen: React.FC<Props> = ({navigation}) => {
  return (
    <View style={styles.container}>
      <View style={styles.hero}>
        <View style={styles.logo}>
          <Text style={styles.logoText}>PG</Text>
        </View>
        <Text style={styles.title}>PayGuard</Text>
        <Text style={styles.subtitle}>Pay First Without Risk</Text>
      </View>

      <View style={styles.actions}>
        <TouchableOpacity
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
        </TouchableOpacity>
        <TouchableOpacity
          style={styles.secondaryButton}
          onPress={() => navigation.navigate('KYC')}
          activeOpacity={0.8}>
          <Text style={styles.secondaryButtonText}>Verify Identity (KYC)</Text>
        </TouchableOpacity>
        <TouchableOpacity
          style={styles.secondaryButton}
          onPress={() => navigation.navigate('Profile')}
          activeOpacity={0.8}>
          <Text style={styles.secondaryButtonText}>View Profile</Text>
        </TouchableOpacity>
        <TouchableOpacity
          style={styles.secondaryButton}
          onPress={() => navigation.navigate('Disputes')}
          activeOpacity={0.8}>
          <Text style={styles.secondaryButtonText}>Disputes</Text>
        </TouchableOpacity>
      </View>
    </View>
  );
};

const styles = StyleSheet.create({
  container: {flex: 1, backgroundColor: '#0A2540', justifyContent: 'center', padding: 24},
  hero: {alignItems: 'center', marginBottom: 48},
  logo: {
    width: 72,
    height: 72,
    borderRadius: 20,
    backgroundColor: '#635BFF',
    justifyContent: 'center',
    alignItems: 'center',
    marginBottom: 16,
  },
  logoText: {color: '#FFFFFF', fontSize: 28, fontWeight: '800'},
  title: {color: '#FFFFFF', fontSize: 32, fontWeight: '700', marginBottom: 4},
  subtitle: {color: '#64748B', fontSize: 16},
  actions: {gap: 12},
  primaryButton: {
    backgroundColor: '#635BFF',
    borderRadius: 14,
    paddingVertical: 16,
    alignItems: 'center',
  },
  primaryButtonText: {color: '#FFFFFF', fontSize: 16, fontWeight: '600'},
  secondaryButton: {
    backgroundColor: 'transparent',
    borderRadius: 14,
    paddingVertical: 16,
    alignItems: 'center',
    borderWidth: 1,
    borderColor: '#635BFF',
  },
  secondaryButtonText: {color: '#635BFF', fontSize: 16, fontWeight: '600'},
});

export default HomeScreen;
