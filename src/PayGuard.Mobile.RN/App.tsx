/**
 * PayGuard Mobile — React Native
 *
 * Entry point for the mobile app.
 * Integrates react-native-identity-kyc (Prembly) for in-app KYC verification.
 *
 * Navigation: React Navigation (Native Stack)
 * KYC: Prembly IdentityPass via <IdentityKyc /> component
 * API: Axios client connecting to PayGuard.Web backend
 */

import React from 'react';
import {StatusBar, View, StyleSheet} from 'react-native';
import {NavigationContainer} from '@react-navigation/native';
import {createNativeStackNavigator} from '@react-navigation/native-stack';
import {SafeAreaProvider} from 'react-native-safe-area-context';
import HomeScreen from './src/screens/HomeScreen';
import KycScreen from './src/screens/KycScreen';
import ProfileScreen from './src/screens/ProfileScreen';
import DashboardScreen from './src/screens/DashboardScreen';
import DisputesScreen from './src/screens/DisputesScreen';
import TransactionDetailScreen from './src/screens/TransactionDetailScreen';
import EscrowCreationScreen from './src/screens/EscrowCreationScreen';
import LockdownBanner from './src/components/LockdownBanner';

export type RootStackParamList = {
  Home: undefined;
  KYC: undefined;
  Profile: undefined;
  Dashboard: undefined;
  Disputes: undefined;
  TransactionDetail: {transactionId: string};
  NewEscrow: undefined;
};

const Stack = createNativeStackNavigator<RootStackParamList>();

const App: React.FC = () => {
  return (
    <SafeAreaProvider>
      <View style={styles.root}>
        <StatusBar barStyle="light-content" backgroundColor="#0A2540" />
        <LockdownBanner />
        <NavigationContainer>
          <Stack.Navigator
          initialRouteName="Home"
          screenOptions={{
            headerStyle: {backgroundColor: '#0A2540'},
            headerTintColor: '#FFFFFF',
            headerTitleStyle: {fontWeight: '600'},
          }}>
          <Stack.Screen
            name="Home"
            component={HomeScreen}
            options={{title: 'PayGuard'}}
          />
          <Stack.Screen
            name="KYC"
            component={KycScreen}
            options={{
              title: 'KYC Verification',
              headerBackTitle: 'Back',
            }}
          />
          <Stack.Screen
            name="Profile"
            component={ProfileScreen}
            options={{
              title: 'Profile',
              headerBackTitle: 'Back',
            }}
          />
          <Stack.Screen
            name="Dashboard"
            component={DashboardScreen}
            options={{
              title: 'Dashboard',
              headerBackTitle: 'Back',
            }}
          />
          <Stack.Screen
            name="Disputes"
            component={DisputesScreen}
            options={{
              title: 'Disputes',
              headerBackTitle: 'Back',
            }}
          />
          <Stack.Screen
            name="NewEscrow"
            component={EscrowCreationScreen}
            options={{
              title: 'New Escrow',
              headerBackTitle: 'Back',
            }}
          />
          <Stack.Screen
            name="TransactionDetail"
            component={TransactionDetailScreen}
            options={{
              title: 'Transaction',
              headerBackTitle: 'Back',
            }}
          />
        </Stack.Navigator>
      </NavigationContainer>
    </View>
    </SafeAreaProvider>
  );
};

const styles = StyleSheet.create({
  root: {
    flex: 1,
  },
});

export default App;
