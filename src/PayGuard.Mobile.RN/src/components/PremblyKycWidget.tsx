/**
 * Prembly KYC Widget Component
 *
 * Wraps the react-native-identity-kyc <IdentityKyc /> component for
 * PayGuard's in-app KYC verification flow.
 *
 * Setup:
 * 1. Get your configId and widgetKey from the Prembly dashboard
 * 2. Pass them via environment variables or app configuration
 * 3. Ensure iOS Info.plist has NSCameraUsageDescription + NSPhotoLibraryUsageDescription
 * 4. Ensure Android AndroidManifest.xml has CAMERA + RECORD_AUDIO permissions
 *
 * Props:
 * - configId: Prembly configuration ID (from dashboard)
 * - widgetKey: Prembly widget key (from dashboard)
 * - metadata: Custom data to pass (e.g., userId, transactionRef)
 * - onComplete: Callback on successful verification
 * - onError: Callback on verification error
 * - autoOpen: Auto-open the widget on mount
 */

import React, {useCallback} from 'react';
import {View, StyleSheet} from 'react-native';
// @ts-ignore — react-native-identity-kyc has no TypeScript declarations yet
import IdentityKyc from 'react-native-identity-kyc';

interface PremblyKycWidgetProps {
  configId?: string;
  widgetKey?: string;
  metadata?: Record<string, string>;
  autoOpen?: boolean;
  onComplete?: (data: any) => void;
  onError?: (error: any) => void;
  onLoad?: () => void;
}

const PremblyKycWidget: React.FC<PremblyKycWidgetProps> = ({
  configId,
  widgetKey,
  metadata,
  autoOpen = false,
  onComplete,
  onError,
  onLoad,
}) => {
  const handleComplete = useCallback(
    (data: any) => {
      console.log('[PremblyKYC] Verification completed:', data);
      onComplete?.(data);
    },
    [onComplete],
  );

  const handleError = useCallback(
    (error: any) => {
      console.warn('[PremblyKYC] Verification error:', error);
      onError?.(error);
    },
    [onError],
  );

  const handleLoad = useCallback(() => {
    console.log('[PremblyKYC] Widget loaded');
    onLoad?.();
  }, [onLoad]);

  return (
    <View style={styles.container}>
      <IdentityKyc
        configId={configId}
        widgetKey={widgetKey}
        metadata={metadata}
        autoOpen={autoOpen}
        showDefaultButton={false}
        onComplete={handleComplete}
        onError={handleError}
        onLoad={handleLoad}
      />
    </View>
  );
};

const styles = StyleSheet.create({
  container: {
    flex: 1,
  },
});

export {PremblyKycWidget};
export default PremblyKycWidget;
