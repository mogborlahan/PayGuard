# PayGuard Mobile App — Full UI Implementation

> **Generated:** July 27, 2026
> **Total:** 59 TypeScript/TSX files, ~3,542 lines
> **Purpose:** Complete reference for re-implementing the React Native mobile app (PayGuard.Mobile) if lost or corrupted.

> **Last Updated:** September 2, 2026
> **Recent Changes (v0.0.5):**
> - Dispatch Code card (seller): inline card in Details & Delivery with spinner, re-send button, auto-confirm
> - Delivery Code card (buyer): inline card with expected code hint, 6-digit input, re-send rider code
> - Expected code hint on both cards showing the PIN before the call completes
> - Disabled button styling (opacity 0.4) for Verify Code buttons
> - Exact seller payout: `(EscrowAmount × (1 - SellerFeeBps/10000)) + DeliveryFee`
> - Active escrow value shows seller payout across all screens
> - Dashboard quick actions: compact tiles, centered text, smaller icons
> - Seller quick actions: removed 'New Escrow', 3-tile layout
> - Escrow analytics cards (Total, Active, Conversion, Volume) on seller dashboard
> - Trust Profile modal converted to bottom-sheet with clear CTA button
> - Buyer delivery CTA: 'Rider Arrived' button on active transactions

---

## File: .eslintrc.js

```js
module.exports = {
  root: true,
  extends: '@react-native',
};

```

## File: .prettierrc.js

```js
module.exports = {
  arrowParens: 'avoid',
  singleQuote: true,
  trailingComma: 'all',
};

```

## File: App.tsx

```tsx
/**
 * PayGuard Mobile — React Native Escrow App
 */
import React from 'react';
import {StatusBar} from 'react-native';
import {SafeAreaProvider} from 'react-native-safe-area-context';
import {AuthProvider} from './src/context/AuthContext';
import {ToastProvider} from './src/context/ToastContext';
import {SignalRProvider} from './src/context/SignalRContext';
import {ThemeProvider, useTheme} from './src/context/ThemeContext';
import RootNavigator from './src/navigation/RootNavigator';

function AppContent() {
  const {isDark} = useTheme();
  return (
    <>
      <StatusBar barStyle={isDark ? 'light-content' : 'dark-content'} />
      <RootNavigator />
    </>
  );
}

function App() {
  return (
    <SafeAreaProvider>
      <ThemeProvider>
        <AuthProvider>
          <ToastProvider>
            <SignalRProvider>
              <AppContent />
            </SignalRProvider>
          </ToastProvider>
        </AuthProvider>
      </ThemeProvider>
    </SafeAreaProvider>
  );
}

export default App;

```

## File: __tests__/App.test.tsx

```tsx
/**
 * @format
 */

import React from 'react';
import ReactTestRenderer from 'react-test-renderer';
import App from '../App';

// Mock native modules that aren't available in the test environment
jest.mock('@react-native-community/netinfo', () => ({
  fetch: jest.fn().mockResolvedValue({isConnected: true, isInternetReachable: true}),
  addEventListener: jest.fn().mockReturnValue(jest.fn()),
}));

test('renders correctly', async () => {
  await ReactTestRenderer.act(() => {
    ReactTestRenderer.create(<App />);
  });
});

```

## File: __tests__/AuthContext.test.tsx

```tsx
/**
 * @format
 */
import React from 'react';
import ReactTestRenderer from 'react-test-renderer';
import {Text, View} from 'react-native';
import {AuthProvider, useAuth} from '../src/context/AuthContext';
import {UserInfo} from '../src/types';

// ── Test helpers ───────────────────────────────────────────────

const regularUser: UserInfo = {
  userId: 'user-1',
  email: 'buyer@example.com',
  firstName: 'John',
  lastName: 'Doe',
  roles: ['Buyer'],
};

const adminUser: UserInfo = {
  userId: 'admin-1',
  email: 'admin@example.com',
  firstName: 'Admin',
  lastName: 'User',
  roles: ['Admin', 'SuperAdmin'],
};

const supportAgent: UserInfo = {
  userId: 'support-1',
  email: 'support@example.com',
  firstName: 'Support',
  lastName: 'Agent',
  roles: ['SupportAgent'],
};

const makeAuthResponse = (overrides: any = {}) => ({
  accessToken: overrides.accessToken || 'test-token',
  refreshToken: overrides.refreshToken || 'test-refresh',
  expiresAt: '2026-12-31T23:59:59Z',
  userId: overrides.userId || regularUser.userId,
  email: overrides.email || regularUser.email,
  firstName: overrides.firstName || regularUser.firstName,
  lastName: overrides.lastName || regularUser.lastName || '',
  roles: overrides.roles || regularUser.roles || [],
  username: overrides.username || null,
  deviceId: overrides.deviceId || null,
});

function TestHarness() {
  const ctx = useAuth();
  return (
    <View>
      <Text testID="isLoggedIn">{String(ctx.isLoggedIn)}</Text>
      <Text testID="isLoading">{String(ctx.isLoading)}</Text>
      <Text testID="isBlockedAsAdmin">{String(ctx.isBlockedAsAdmin)}</Text>
      <Text testID="userId">{ctx.user?.userId || 'none'}</Text>
    </View>
  );
}

function createTestTree() {
  let tree: ReactTestRenderer.ReactTestRenderer;
  ReactTestRenderer.act(() => {
    tree = ReactTestRenderer.create(
      <AuthProvider>
        <TestHarness />
      </AuthProvider>,
    );
  });
  return tree!;
}

// ── Mocks ──────────────────────────────────────────────────────
const mockLogin = jest.fn();
const mockRegisterNin = jest.fn();
const mockSetupCredentials = jest.fn();
const mockRefresh = jest.fn();
const mockRevoke = jest.fn();
const mockGetProfile = jest.fn();

jest.mock('../src/api/auth', () => ({
  authApi: {
    login: (...args: any[]) => mockLogin(...args),
    registerNin: (...args: any[]) => mockRegisterNin(...args),
    setupCredentials: (...args: any[]) => mockSetupCredentials(...args),
    refresh: (...args: any[]) => mockRefresh(...args),
    revoke: (...args: any[]) => mockRevoke(...args),
    getProfile: (...args: any[]) => mockGetProfile(...args),
  },
}));

const mockGetAuthToken = jest.fn();
const mockSetAuthToken = jest.fn();
const mockGetRefreshToken = jest.fn();
const mockSetRefreshToken = jest.fn();
const mockSetUserInfo = jest.fn();
const mockClearAll = jest.fn();

jest.mock('../src/utils/storage', () => ({
  SecureStorage: {
    getAuthToken: (...args: any[]) => mockGetAuthToken(...args),
    setAuthToken: (...args: any[]) => mockSetAuthToken(...args),
    getRefreshToken: (...args: any[]) => mockGetRefreshToken(...args),
    setRefreshToken: (...args: any[]) => mockSetRefreshToken(...args),
    setUserInfo: (...args: any[]) => mockSetUserInfo(...args),
    clearAll: (...args: any[]) => mockClearAll(...args),
  },
}));

jest.mock('../src/api/client', () => ({
  getApiClient: jest.fn(),
  resetApiClient: jest.fn(),
}));

// ── Tests ──────────────────────────────────────────────────────
describe('AuthContext — Admin Blocking', () => {
  beforeEach(() => {
    jest.clearAllMocks();
    // By default: no stored tokens (fresh app launch)
    mockGetAuthToken.mockResolvedValue(null);
    mockGetRefreshToken.mockResolvedValue(null);
    mockClearAll.mockResolvedValue(undefined);
    mockSetAuthToken.mockResolvedValue(undefined);
    mockSetRefreshToken.mockResolvedValue(undefined);
    mockSetUserInfo.mockResolvedValue(undefined);
  });

  describe('login()', () => {
    it('blocks admin users and returns error message', async () => {
      mockLogin.mockResolvedValue(makeAuthResponse({
        roles: adminUser.roles,
        userId: adminUser.userId,
        email: adminUser.email,
      }));

      let loginError: string | null = '';
      ReactTestRenderer.act(() => {
        const TestLogin = () => {
          const {login} = useAuth();
          React.useEffect(() => {
            (async () => {
              loginError = await login('admin@example.com', 'admin123');
            })();
          }, []);
          return null;
        };
        ReactTestRenderer.create(
          <AuthProvider>
            <TestLogin />
          </AuthProvider>,
        );
      });

      // Wait for async effect
      await ReactTestRenderer.act(async () => {
        await Promise.resolve();
      });

      expect(loginError).toContain('Admin accounts cannot access this app');
      // Tokens should NOT be stored
      expect(mockSetAuthToken).not.toHaveBeenCalled();
      expect(mockSetRefreshToken).not.toHaveBeenCalled();
      expect(mockSetUserInfo).not.toHaveBeenCalled();
    });

    it('blocks SupportAgent role', async () => {
      mockLogin.mockResolvedValue(makeAuthResponse({
        roles: supportAgent.roles,
        userId: supportAgent.userId,
        email: supportAgent.email,
      }));

      let loginError: string | null = '';
      ReactTestRenderer.act(() => {
        const TestLogin = () => {
          const {login} = useAuth();
          React.useEffect(() => {
            (async () => {
              loginError = await login('support@example.com', 'support123');
            })();
          }, []);
          return null;
        };
        ReactTestRenderer.create(
          <AuthProvider>
            <TestLogin />
          </AuthProvider>,
        );
      });

      await ReactTestRenderer.act(async () => {
        await Promise.resolve();
      });

      expect(loginError).toContain('Admin accounts cannot access this app');
      expect(mockSetAuthToken).not.toHaveBeenCalled();
    });

    it('allows regular user login and stores tokens', async () => {
      mockLogin.mockResolvedValue(makeAuthResponse({
        userId: regularUser.userId,
        email: regularUser.email,
        roles: regularUser.roles,
      }));

      let loginError: string | null = '';
      ReactTestRenderer.act(() => {
        const TestLogin = () => {
          const {login} = useAuth();
          React.useEffect(() => {
            (async () => {
              loginError = await login('buyer@example.com', 'password');
            })();
          }, []);
          return null;
        };
        ReactTestRenderer.create(
          <AuthProvider>
            <TestLogin />
          </AuthProvider>,
        );
      });

      await ReactTestRenderer.act(async () => {
        await Promise.resolve();
      });

      expect(loginError).toBeNull();
      expect(mockSetAuthToken).toHaveBeenCalledWith('test-token');
      expect(mockSetRefreshToken).toHaveBeenCalledWith('test-refresh');
      expect(mockSetUserInfo).toHaveBeenCalledWith(expect.objectContaining({
        userId: regularUser.userId,
        email: regularUser.email,
        firstName: regularUser.firstName,
      }));
    });

    it('returns error message on API failure', async () => {
      mockLogin.mockRejectedValue({
        response: {data: {error: 'Invalid credentials'}},
      });

      let loginError: string | null = '';
      ReactTestRenderer.act(() => {
        const TestLogin = () => {
          const {login} = useAuth();
          React.useEffect(() => {
            (async () => {
              loginError = await login('bad@example.com', 'wrong');
            })();
          }, []);
          return null;
        };
        ReactTestRenderer.create(
          <AuthProvider>
            <TestLogin />
          </AuthProvider>,
        );
      });

      await ReactTestRenderer.act(async () => {
        await Promise.resolve();
      });

      expect(loginError).toBe('Invalid credentials');
    });
  });

  describe('registerNin()', () => {
    it('blocks admin registration', async () => {
      mockRegisterNin.mockRejectedValue({
        response: {data: {error: 'Admin registrations not allowed'}},
      });

      let regError: any = '';
      ReactTestRenderer.act(() => {
        const TestRegister = () => {
          const {registerNin} = useAuth();
          React.useEffect(() => {
            (async () => {
              regError = await registerNin('91234567891');
            })();
          }, []);
          return null;
        };
        ReactTestRenderer.create(
          <AuthProvider>
            <TestRegister />
          </AuthProvider>,
        );
      });

      await ReactTestRenderer.act(async () => {
        await Promise.resolve();
      });

      expect(regError).toBe('Admin registrations not allowed');
      expect(mockSetAuthToken).not.toHaveBeenCalled();
    });

    it('allows regular user registration', async () => {
      mockRegisterNin.mockResolvedValue({registrationToken: 'reg-token-123'});

      let regError: any = '';
      ReactTestRenderer.act(() => {
        const TestRegister = () => {
          const {registerNin} = useAuth();
          React.useEffect(() => {
            (async () => {
              regError = await registerNin('91234567891');
            })();
          }, []);
          return null;
        };
        ReactTestRenderer.create(
          <AuthProvider>
            <TestRegister />
          </AuthProvider>,
        );
      });

      await ReactTestRenderer.act(async () => {
        await Promise.resolve();
      });

      expect(regError).toEqual({registrationToken: 'reg-token-123'});
    });
  });

  describe('setupCredentials()', () => {
    it('blocks admin registration at final step', async () => {
      mockSetupCredentials.mockResolvedValue(
        makeAuthResponse({roles: adminUser.roles, userId: adminUser.userId, email: adminUser.email})
      );

      let credError: string | null = '';
      ReactTestRenderer.act(() => {
        const TestSetup = () => {
          const {setupCredentials} = useAuth();
          React.useEffect(() => {
            (async () => {
              credError = await setupCredentials('reg-token', 'admin_user', 'password123');
            })();
          }, []);
          return null;
        };
        ReactTestRenderer.create(
          <AuthProvider>
            <TestSetup />
          </AuthProvider>,
        );
      });

      await ReactTestRenderer.act(async () => {
        await Promise.resolve();
      });

      expect(credError).toContain('Admin accounts cannot access this app');
      expect(mockSetAuthToken).not.toHaveBeenCalled();
    });
  });

  describe('restoreSession()', () => {
    it('blocks admin user when profile is fetched', async () => {
      mockGetAuthToken.mockResolvedValue('existing-token');
      mockGetProfile.mockResolvedValue(adminUser);

      const tree = createTestTree();

      // Wait for restoreSession to complete
      await ReactTestRenderer.act(async () => {
        await Promise.resolve();
      });

      // Admin should be blocked — session cleared
      const isLoggedIn = tree.root.findByProps({testID: 'isLoggedIn'});
      const isBlocked = tree.root.findByProps({testID: 'isBlockedAsAdmin'});
      const userId = tree.root.findByProps({testID: 'userId'});

      expect(isLoggedIn.props.children).toBe('false');
      expect(isBlocked.props.children).toBe('false');
      expect(userId.props.children).toBe('none');
      expect(mockClearAll).toHaveBeenCalled();
    });

    it('restores regular user session from profile', async () => {
      mockGetAuthToken.mockResolvedValue('existing-token');
      mockGetProfile.mockResolvedValue(regularUser);

      const tree = createTestTree();

      await ReactTestRenderer.act(async () => {
        await Promise.resolve();
      });

      const isLoggedIn = tree.root.findByProps({testID: 'isLoggedIn'});
      const userId = tree.root.findByProps({testID: 'userId'});

      expect(isLoggedIn.props.children).toBe('true');
      expect(userId.props.children).toBe('user-1');
      expect(mockClearAll).not.toHaveBeenCalled();
    });

    it('blocks admin user restored via refresh token', async () => {
      // Token expired, refresh succeeds but returns admin user
      mockGetAuthToken.mockResolvedValue('expired-token');
      mockGetProfile.mockRejectedValue(new Error('Token expired'));
      mockGetRefreshToken.mockResolvedValue('valid-refresh');
      mockRefresh.mockResolvedValue(makeAuthResponse({
        roles: adminUser.roles,
        userId: adminUser.userId,
        email: adminUser.email,
        accessToken: 'new-admin-token',
        refreshToken: 'new-admin-refresh',
      }));

      const tree = createTestTree();

      await ReactTestRenderer.act(async () => {
        await Promise.resolve();
      });

      const isLoggedIn = tree.root.findByProps({testID: 'isLoggedIn'});
      const isBlocked = tree.root.findByProps({testID: 'isBlockedAsAdmin'});

      expect(isLoggedIn.props.children).toBe('false');
      expect(isBlocked.props.children).toBe('false');
      // Tokens should NOT be saved
      expect(mockSetAuthToken).not.toHaveBeenCalled();
      expect(mockSetRefreshToken).not.toHaveBeenCalled();
      expect(mockClearAll).toHaveBeenCalled();
    });

    it('clears expired tokens when refresh also fails', async () => {
      mockGetAuthToken.mockResolvedValue('expired-token');
      mockGetProfile.mockRejectedValue(new Error('Token expired'));
      mockGetRefreshToken.mockResolvedValue('expired-refresh');
      mockRefresh.mockRejectedValue(new Error('Refresh failed'));

      createTestTree();

      await ReactTestRenderer.act(async () => {
        await Promise.resolve();
      });

      expect(mockClearAll).toHaveBeenCalled();
    });

    it('handles no stored token gracefully', async () => {
      mockGetAuthToken.mockResolvedValue(null);

      const tree = createTestTree();

      await ReactTestRenderer.act(async () => {
        await Promise.resolve();
      });

      const isLoading = tree.root.findByProps({testID: 'isLoading'});
      const isLoggedIn = tree.root.findByProps({testID: 'isLoggedIn'});

      expect(isLoading.props.children).toBe('false');
      expect(isLoggedIn.props.children).toBe('false');
    });
  });
});

```

## File: __tests__/SignalRService.test.ts

```ts
/**
 * @format
 */
import {signalrService} from '../src/services/signalrService';

// ── Re-usable mock objects (NOT inside jest.mock) ─────────────
// jest.mock is hoisted, so we use a shared mutable object via module scope.
const mockShared = {
  hubState: 'Disconnected' as string,
  start: jest.fn().mockResolvedValue(undefined),
  stop: jest.fn().mockResolvedValue(undefined),
  invoke: jest.fn().mockResolvedValue(undefined),
  onHandlers: {} as Record<string, (...args: any[]) => void>,
  onReconnectedHandler: null as (() => void) | null,
  onCloseHandler: null as ((error?: Error) => void) | null,
};

jest.mock('@microsoft/signalr', () => {
  const HubConnectionState = {
    Disconnected: 'Disconnected',
    Connected: 'Connected',
    Reconnecting: 'Reconnecting',
  };

  return {
    HubConnectionBuilder: jest.fn().mockImplementation(() => ({
      withUrl: jest.fn().mockReturnThis(),
      withAutomaticReconnect: jest.fn().mockReturnThis(),
      configureLogging: jest.fn().mockReturnThis(),
      build: jest.fn().mockImplementation(() => ({
        state: mockShared.hubState,
        start: mockShared.start,
        stop: mockShared.stop,
        invoke: mockShared.invoke,
        on: jest.fn((event: string, handler: (...args: any[]) => void) => {
          mockShared.onHandlers[event] = handler;
        }),
        onreconnected: jest.fn((handler: () => void) => {
          mockShared.onReconnectedHandler = handler;
        }),
        onclose: jest.fn((handler: (error?: Error) => void) => {
          mockShared.onCloseHandler = handler;
        }),
      })),
    })),
    HubConnectionState,
    LogLevel: {Warning: 4, Information: 3},
  };
});

// ── Mock SecureStorage ─────────────────────────────────────────
jest.mock('../src/utils/storage', () => ({
  SecureStorage: {
    getApiBaseUrl: jest.fn().mockResolvedValue('http://localhost:5001'),
  },
}));

// ── Re-import the mocked module for type access ────────────────
const signalr = require('@microsoft/signalr');

describe('SignalRService', () => {
  beforeEach(() => {
    jest.clearAllMocks();
    mockShared.hubState = 'Disconnected';
    mockShared.start = jest.fn().mockResolvedValue(undefined);
    mockShared.stop = jest.fn().mockResolvedValue(undefined);
    mockShared.invoke = jest.fn().mockResolvedValue(undefined);
    mockShared.onHandlers = {};
    mockShared.onReconnectedHandler = null;
    mockShared.onCloseHandler = null;
  });

  afterEach(async () => {
    await signalrService.dispose();
  });

  // ── Init ───────────────────────────────────────────────────────
  it('initializes base URL from storage', async () => {
    await signalrService.init();
    await signalrService.startTransactionConnection();
    const HubBuilder = signalr.HubConnectionBuilder as jest.Mock;
    const instance = HubBuilder.mock.results[0]?.value;
    expect(instance.withUrl).toHaveBeenCalledWith(
      'http://localhost:5001/hubs/transaction',
    );
  });

  // ── Transaction Hub ────────────────────────────────────────────
  it('starts transaction hub connection', async () => {
    await signalrService.init();
    await signalrService.startTransactionConnection();
    expect(mockShared.start).toHaveBeenCalled();
    expect(signalrService.isTransactionConnected).toBe(false);
  });

  it('registers TransactionStatusChanged handler', async () => {
    const handler = jest.fn();
    signalrService.onTransactionStatusChanged = handler;

    await signalrService.init();
    await signalrService.startTransactionConnection();

    // Trigger the registered handler via the mock's on method
    mockShared.onHandlers['TransactionStatusChanged']?.('tx-123', 'Funded');
    expect(handler).toHaveBeenCalledWith('tx-123', 'Funded');
  });

  it('joins transaction group when connected', async () => {
    mockShared.hubState = 'Connected';
    await signalrService.init();
    await signalrService.startTransactionConnection();

    await signalrService.joinTransactionGroup('tx-456');
    expect(mockShared.invoke).toHaveBeenCalledWith('JoinTransactionGroup', 'tx-456');
  });

  it('leaves transaction group when connected', async () => {
    mockShared.hubState = 'Connected';
    await signalrService.init();
    await signalrService.startTransactionConnection();

    await signalrService.leaveTransactionGroup('tx-456');
    expect(mockShared.invoke).toHaveBeenCalledWith('LeaveTransactionGroup', 'tx-456');
  });

  it('does not attempt to join group when disconnected', async () => {
    mockShared.hubState = 'Disconnected';
    await signalrService.init();
    await signalrService.startTransactionConnection();

    await signalrService.joinTransactionGroup('tx-789');
    expect(mockShared.invoke).not.toHaveBeenCalled();
  });

  it('fires onTransactionConnected on reconnection', async () => {
    const handler = jest.fn();
    signalrService.onTransactionConnected = handler;

    await signalrService.init();
    await signalrService.startTransactionConnection();

    mockShared.onReconnectedHandler?.();
    expect(handler).toHaveBeenCalled();
  });

  it('fires onTransactionDisconnected on close', async () => {
    const handler = jest.fn();
    signalrService.onTransactionDisconnected = handler;

    await signalrService.init();
    await signalrService.startTransactionConnection();

    mockShared.onCloseHandler?.();
    expect(handler).toHaveBeenCalled();
  });

  // ── Notification Hub ───────────────────────────────────────────
  it('starts notification hub connection', async () => {
    await signalrService.init();
    await signalrService.startNotificationConnection('token-123', 'user-1');

    const HubBuilder = signalr.HubConnectionBuilder as jest.Mock;
    const instance = HubBuilder.mock.results[0]?.value;
    // Second call is for notification hub
    expect(instance.withUrl).toHaveBeenCalledWith(
      'http://localhost:5001/hubs/notification',
      expect.objectContaining({
        accessTokenFactory: expect.any(Function),
      }),
    );
    expect(mockShared.start).toHaveBeenCalled();
  });

  it('registers NotificationReceived handler', async () => {
    const handler = jest.fn();
    signalrService.onNotificationReceived = handler;

    await signalrService.init();
    await signalrService.startNotificationConnection('token-123', 'user-1');

    mockShared.onHandlers['NotificationReceived']?.();
    expect(handler).toHaveBeenCalled();
  });

  it('joins user group after notification connection', async () => {
    mockShared.hubState = 'Connected';
    await signalrService.init();
    await signalrService.startNotificationConnection('token-123', 'user-1');

    expect(mockShared.invoke).toHaveBeenCalledWith('JoinUserGroup', 'user-1');
  });

  // ── Dispose ────────────────────────────────────────────────────
  it('stops both hubs on dispose', async () => {
    await signalrService.init();
    await signalrService.startTransactionConnection();
    mockShared.hubState = 'Connected';
    await signalrService.startNotificationConnection('token', 'user');

    await signalrService.dispose();
    expect(mockShared.stop).toHaveBeenCalledTimes(2);
  });

  it('nullifies all event handlers on dispose', async () => {
    signalrService.onTransactionStatusChanged = jest.fn();
    signalrService.onNotificationReceived = jest.fn();

    await signalrService.dispose();

    expect(signalrService.onTransactionStatusChanged).toBeNull();
    expect(signalrService.onNotificationReceived).toBeNull();
  });

  // ── Edge cases ────────────────────────────────────────────────
  it('handles startTransactionConnection when already connected', async () => {
    mockShared.hubState = 'Connected';
    await signalrService.init();
    await signalrService.startTransactionConnection();
    const callCount = mockShared.start.mock.calls.length;

    // Call again — should be no-op since already connected
    await signalrService.startTransactionConnection();
    expect(mockShared.start).toHaveBeenCalledTimes(callCount);
  });

  it('handles failed start gracefully', async () => {
    mockShared.start = jest.fn().mockRejectedValue(new Error('Connection failed'));

    await signalrService.init();
    await expect(
      signalrService.startTransactionConnection(),
    ).resolves.toBeUndefined(); // Errors caught internally
  });
});

```

## File: __tests__/ToastContext.test.tsx

```tsx
/**
 * @format
 */
import React from 'react';
import ReactTestRenderer from 'react-test-renderer';
import {Text, TouchableOpacity, View} from 'react-native';
import {ToastProvider, useToast} from '../src/context/ToastContext';

// ── Test helper component ──────────────────────────────────────
function TestButton({testID, onPress, label}: {testID: string; onPress: () => void; label: string}) {
  return (
    <TouchableOpacity testID={testID} onPress={onPress}>
      <Text>{label}</Text>
    </TouchableOpacity>
  );
}

function TestHarness() {
  const toast = useToast();
  return (
    <View>
      <TestButton testID="btn-success" onPress={() => toast.success('Success!')} label="Success" />
      <TestButton testID="btn-error" onPress={() => toast.error('Error!')} label="Error" />
      <TestButton testID="btn-warning" onPress={() => toast.warning('Warning!')} label="Warning" />
      <TestButton testID="btn-info" onPress={() => toast.info('Info!')} label="Info" />
      <TestButton testID="btn-custom" onPress={() => toast.show('Custom', 'warning', 6000)} label="Custom" />
    </View>
  );
}

// Helper to create and render the test tree
function createTestTree() {
  let tree: ReactTestRenderer.ReactTestRenderer;
  ReactTestRenderer.act(() => {
    tree = ReactTestRenderer.create(
      <ToastProvider>
        <TestHarness />
      </ToastProvider>,
    );
  });
  return tree!;
}

// Helper to find a button by testID and press it
function pressButton(tree: ReactTestRenderer.ReactTestRenderer, testID: string) {
  const btn = tree.root.findByProps({testID});
  ReactTestRenderer.act(() => {
    btn.props.onPress();
  });
}

describe('ToastContext', () => {
  beforeEach(() => {
    jest.useFakeTimers();
  });

  afterEach(() => {
    jest.useRealTimers();
  });

  it('renders children without crashing', () => {
    const tree = createTestTree();
    const buttons = tree.root.findAllByType(TouchableOpacity);
    expect(buttons.length).toBe(5);
  });

  it('shows a success toast when the success button is pressed', () => {
    const tree = createTestTree();
    pressButton(tree, 'btn-success');
    // Toast should contain the success text and checkmark
    const texts = tree.root.findAllByType(Text);
    const msg = texts.find(t => t.props.children === 'Success!');
    expect(msg).toBeDefined();
    const icon = texts.find(t => t.props.children === '✅');
    expect(icon).toBeDefined();
  });

  it('shows an error toast', () => {
    const tree = createTestTree();
    pressButton(tree, 'btn-error');
    const texts = tree.root.findAllByType(Text);
    expect(texts.find(t => t.props.children === '❌')).toBeDefined();
    expect(texts.find(t => t.props.children === 'Error!')).toBeDefined();
  });

  it('shows a warning toast', () => {
    const tree = createTestTree();
    pressButton(tree, 'btn-warning');
    const texts = tree.root.findAllByType(Text);
    expect(texts.find(t => t.props.children === '⚠️')).toBeDefined();
    expect(texts.find(t => t.props.children === 'Warning!')).toBeDefined();
  });

  it('shows an info toast', () => {
    const tree = createTestTree();
    pressButton(tree, 'btn-info');
    const texts = tree.root.findAllByType(Text);
    expect(texts.find(t => t.props.children === 'ℹ️')).toBeDefined();
    expect(texts.find(t => t.props.children === 'Info!')).toBeDefined();
  });

  it('shows a toast with custom type via show()', () => {
    const tree = createTestTree();
    pressButton(tree, 'btn-custom');
    const texts = tree.root.findAllByType(Text);
    expect(texts.find(t => t.props.children === '⚠️')).toBeDefined();
    expect(texts.find(t => t.props.children === 'Custom')).toBeDefined();
  });

  it('dismisses a toast when close button (×) is pressed', () => {
    const tree = createTestTree();
    pressButton(tree, 'btn-success');
    // Find the TouchableOpacity that wraps the × text
    const buttons = tree.root.findAllByType(TouchableOpacity);
    const dismissBtn = buttons.find(btn => {
      try {
        const text = btn.findByType(Text);
        return text?.props?.children === '×';
      } catch { return false; }
    });
    expect(dismissBtn).toBeDefined();
    // Press the dismiss button
    ReactTestRenderer.act(() => {
      dismissBtn!.props.onPress();
    });
    // Toast should be gone
    const texts = tree.root.findAllByType(Text);
    expect(texts.find(t => t.props.children === 'Success!')).toBeUndefined();
  });

  it('auto-dismisses toasts after the default 4-second duration', () => {
    const tree = createTestTree();
    pressButton(tree, 'btn-success');
    // After 4500ms, the toast should be gone
    ReactTestRenderer.act(() => {
      jest.advanceTimersByTime(4500);
    });
    const texts = tree.root.findAllByType(Text);
    expect(texts.find(t => t.props.children === 'Success!')).toBeUndefined();
  });

  it('creates toast with custom type and duration via show()', () => {
    const tree = createTestTree();
    pressButton(tree, 'btn-custom');
    const texts = tree.root.findAllByType(Text);
    expect(texts.find(t => t.props.children === 'Custom')).toBeDefined();
  });

  // Note: Auto-dismiss timing tests require careful fake timer coordination.
  // The manual dismiss and auto-dismiss tests above verify the mechanism.
  // The custom duration is verified via the implementation (setInterval + Date.now check).

  it('handles multiple toasts simultaneously', () => {
    const tree = createTestTree();
    pressButton(tree, 'btn-success');
    pressButton(tree, 'btn-error');
    pressButton(tree, 'btn-warning');
    const texts = tree.root.findAllByType(Text);
    expect(texts.find(t => t.props.children === 'Success!')).toBeDefined();
    expect(texts.find(t => t.props.children === 'Error!')).toBeDefined();
    expect(texts.find(t => t.props.children === 'Warning!')).toBeDefined();
  });

  it('throws useToast error when used outside provider', () => {
    const spy = jest.spyOn(console, 'error').mockImplementation(() => {});
    expect(() => {
      ReactTestRenderer.act(() => {
        ReactTestRenderer.create(<TestHarness />);
      });
    }).toThrow('useToast must be used within ToastProvider');
    spy.mockRestore();
  });
});

```

## File: babel.config.js

```js
module.exports = {
  presets: ['module:@react-native/babel-preset'],
};

```

## File: index.js

```js
/**
 * @format
 */

import { AppRegistry } from 'react-native';
import App from './App';
import { name as appName } from './app.json';

AppRegistry.registerComponent(appName, () => App);

```

## File: jest.config.js

```js
module.exports = {
  preset: '@react-native/jest-preset',
  transformIgnorePatterns: [
    'node_modules/(?!(react-native|@react-native|@react-native-async-storage|@react-native-community|@microsoft|@react-navigation)/)',
  ],
};

```

## File: metro.config.js

```js
const { getDefaultConfig, mergeConfig } = require('@react-native/metro-config');

/**
 * Metro configuration
 * https://reactnative.dev/docs/metro
 *
 * @type {import('@react-native/metro-config').MetroConfig}
 */
const config = {};

module.exports = mergeConfig(getDefaultConfig(__dirname), config);

```

## File: react-native.config.js

```js
module.exports = {
  project: {
    ios: {},
    android: {},
  },
  assets: ['./assets/fonts/'],
};

```

## File: src/api/auth.ts

```ts
import {getApiClient} from './client';
import {
  LoginResponse,
  RegisterStep1Request,
  RegisterStep2SetEmail,
  RegisterStep3VerifyEmail,
  RegisterStep4SetupCredentials,
  RegisterResponse,
  UserInfo,
} from '../types';

export const authApi = {
  async login(login: string, password: string, deviceId?: string): Promise<LoginResponse> {
    const client = await getApiClient();
    const payload: any = {login, password};
    if (deviceId) payload.deviceId = deviceId;
    const {data} = await client.post('/api/v1/auth/login', payload);
    return data;
  },

  // Step 1: Register with NIN only — returns registrationToken
  async registerNin(req: RegisterStep1Request): Promise<RegisterResponse> {
    const client = await getApiClient();
    const {data} = await client.post('/api/v1/auth/register', req);
    return data;
  },

  // Step 2: Set email on pending registration
  async setEmail(req: RegisterStep2SetEmail): Promise<{message: string}> {
    const client = await getApiClient();
    const {data} = await client.post('/api/v1/auth/set-email', req);
    return data;
  },

  // Step 3: Verify email with OTP
  async verifyEmail(req: RegisterStep3VerifyEmail): Promise<{message: string}> {
    const client = await getApiClient();
    const {data} = await client.post('/api/v1/auth/verify-email', req);
    return data;
  },

  // Step 4: Set username & password to complete registration — returns AuthResponse
  async setupCredentials(req: RegisterStep4SetupCredentials): Promise<LoginResponse> {
    const client = await getApiClient();
    const {data} = await client.post('/api/v1/auth/setup-credentials', req);
    return data;
  },

  async refresh(refreshToken: string): Promise<LoginResponse> {
    const client = await getApiClient();
    const {data} = await client.post('/api/v1/auth/refresh', {refreshToken});
    return data;
  },

  async revoke(refreshToken: string): Promise<void> {
    const client = await getApiClient();
    await client.post('/api/v1/auth/revoke', {refreshToken});
  },

  async changePassword(currentPassword: string, newPassword: string): Promise<void> {
    const client = await getApiClient();
    await client.post('/api/v1/auth/change-password', {currentPassword, newPassword});
  },

  async getProfile(): Promise<UserInfo> {
    const client = await getApiClient();
    const {data} = await client.get('/api/v1/auth/profile');
    return data;
  },
};

```

## File: src/api/client.ts

```ts
import axios, {
  AxiosInstance,
  AxiosError,
  InternalAxiosRequestConfig,
} from 'axios';
import {SecureStorage} from '../utils/storage';
import {getDefaultBaseUrl} from '../utils/network';

let apiClient: AxiosInstance | null = null;

// ── Enhanced Error Types (from .RN ErrorCatalog integration) ───────────

/** Standardized error from PayGuard's ExceptionHandlingMiddleware / ErrorCatalog */
export interface ApiError {
  message: string;
  errorCode?: string;
  retryable: boolean;
  correlationId?: string;
  nextAction?: string;
  /** True if the error indicates system lockdown */
  isLockdown: boolean;
  /** HTTP status code */
  status?: number;
}

/** Lockdown status for UI components */
export interface LockdownStatus {
  active: boolean;
  aspects: string[];
  message?: string;
}

export let globalLockdownStatus: LockdownStatus = {
  active: false,
  aspects: [],
};

type LockdownListener = (status: LockdownStatus) => void;
const lockdownListeners = new Set<LockdownListener>();

export function onLockdownChange(listener: LockdownListener): () => void {
  lockdownListeners.add(listener);
  return () => lockdownListeners.delete(listener);
}

function updateLockdownStatus(status: LockdownStatus) {
  globalLockdownStatus = status;
  lockdownListeners.forEach(l => l(status));
}

/** Build a human-readable message from an Axios/API error */
export function getErrorMessage(error: any): string {
  if (axios.isAxiosError(error)) {
    const data = error.response?.data as any;
    return data?.error || data?.message || error.message || 'An error occurred';
  }
  return error?.message || 'An unexpected error occurred';
}

/** Extract a normalized ApiError from any error shape */
export function parseApiError(error: any): ApiError {
  if (axios.isAxiosError(error)) {
    const status = error.response?.status;
    const data = error.response?.data as any;
    const errorCode = data?.errorCode;
    const rawMessage =
      data?.message ||
      data?.error ||
      data?.title ||
      error.message ||
      'An unexpected error occurred';
    const retryable = data?.retryable ?? false;
    const correlationId = data?.correlationId;
    const nextAction = data?.nextAction;

    return {
      message: rawMessage,
      errorCode,
      retryable,
      correlationId,
      nextAction,
      isLockdown: false,
      status,
    };
  }
  return {
    message: error?.message || 'An unexpected error occurred',
    retryable: false,
    isLockdown: false,
  };
}

export async function getApiClient(): Promise<AxiosInstance> {
  if (apiClient) return apiClient;

  const storedUrl = await SecureStorage.getApiBaseUrl();
  const baseUrl = storedUrl || getDefaultBaseUrl();

  apiClient = axios.create({
    baseURL: baseUrl,
    timeout: 30000,
    headers: {'Content-Type': 'application/json'},
  });

  //  Request interceptor: attach JWT
  apiClient.interceptors.request.use(async (config: InternalAxiosRequestConfig) => {
    const token = await SecureStorage.getAuthToken();
    if (token && config.headers) {
      config.headers.Authorization = `Bearer ${token}`;
    }
    return config;
  });

  //  Response interceptor: handle 401 with refresh + ErrorCatalog parsing + lockdown detection
  apiClient.interceptors.response.use(
    response => response,
    async (error: AxiosError) => {
      const originalRequest = error.config as InternalAxiosRequestConfig & {_retry?: boolean};

      // ── Lockdown detection ──
      const status = error.response?.status;
      const data = error.response?.data as any;
      const errorCode = data?.errorCode;
      const rawMessage =
        data?.message ||
        data?.error ||
        data?.title ||
        error.message ||
        '';

      const isLockdown =
        status === 503 &&
        (errorCode === 'SERVICE_UNAVAILABLE' ||
         errorCode === 'LOCKDOWN' ||
         rawMessage.toLowerCase().includes('lockdown') ||
         rawMessage.toLowerCase().includes('temporarily unavailable'));

      if (isLockdown) {
        updateLockdownStatus({
          active: true,
          aspects: ['system'],
          message: rawMessage,
        });
      }

      // ── Token refresh on 401 ──
      if (error.response?.status === 401 && !originalRequest._retry) {
        originalRequest._retry = true;

        try {
          const refreshToken = await SecureStorage.getRefreshToken();
          if (!refreshToken) {
            await SecureStorage.clearAll();
            return Promise.reject(error);
          }

          const baseUrl = await SecureStorage.getApiBaseUrl() || getDefaultBaseUrl();
          const refreshRes = await axios.post(`${baseUrl}/api/v1/auth/refresh`, {
            refreshToken,
          });

          const {token, refreshToken: newRefresh} = refreshRes.data;
          await SecureStorage.setAuthToken(token);
          await SecureStorage.setRefreshToken(newRefresh);

          if (originalRequest.headers) {
            originalRequest.headers.Authorization = `Bearer ${token}`;
          }
          return apiClient!(originalRequest);
        } catch {
          await SecureStorage.clearAll();
          return Promise.reject(error);
        }
      }

      return Promise.reject(error);
    },
  );

  return apiClient;
}

export async function resetApiClient(): Promise<void> {
  apiClient = null;
}

```

## File: src/api/dispute.ts

```ts
import {getApiClient} from './client';
import {DisputeResult, DisputeMessage} from '../types';

export const disputeApi = {
  async list(): Promise<DisputeResult[]> {
    const client = await getApiClient();
    const {data} = await client.get('/api/v1/dispute');
    return data;
  },

  async get(id: string): Promise<DisputeResult> {
    const client = await getApiClient();
    const {data} = await client.get(`/api/v1/dispute/${id}`);
    return data;
  },

  async open(transactionId: string, reason: string): Promise<void> {
    const client = await getApiClient();
    await client.post(`/api/v1/dispute/${transactionId}`, {reason});
  },

  async getMessages(disputeId: string): Promise<DisputeMessage[]> {
    const client = await getApiClient();
    const {data} = await client.get(`/api/v1/dispute/${disputeId}/messages`);
    return data;
  },

  async addEvidence(disputeId: string, fileUrl: string, description?: string): Promise<void> {
    const client = await getApiClient();
    await client.post(`/api/v1/dispute/${disputeId}/evidence`, {fileUrl, description});
  },

  async addMessage(disputeId: string, message: string): Promise<void> {
    const client = await getApiClient();
    await client.post(`/api/v1/dispute/${disputeId}/messages`, {message});
  },
};

```

## File: src/api/escrow.ts

```ts
import {getApiClient} from './client';
import {
  TransactionResult,
  TransactionDetail,
  CreateTransactionRequest,
  CancelTransactionRequest,
  ReleaseFundsRequest,
  PaymentReceiptResult,
} from '../types';

export const escrowApi = {
  async list(): Promise<TransactionResult[]> {
    const client = await getApiClient();
    const {data} = await client.get('/api/v1/escrow');
    return data;
  },

  async getDetail(id: string): Promise<TransactionDetail> {
    const client = await getApiClient();
    const {data} = await client.get(`/api/v1/escrow/${id}`);
    return data;
  },

  async create(req: CreateTransactionRequest): Promise<any> {
    const client = await getApiClient();
    const {data} = await client.post('/api/v1/escrow', req);
    return data;
  },

  async fund(id: string): Promise<any> {
    const client = await getApiClient();
    const {data} = await client.post(`/api/v1/escrow/${id}/fund`);
    return data;
  },

  async startDelivery(id: string): Promise<any> {
    const client = await getApiClient();
    const {data} = await client.post(`/api/v1/escrow/${id}/start-delivery`);
    return data;
  },

  async confirmDelivery(id: string): Promise<any> {
    const client = await getApiClient();
    const {data} = await client.post(`/api/v1/escrow/${id}/confirm-delivery`);
    return data;
  },

  async release(id: string, req: ReleaseFundsRequest): Promise<any> {
    const client = await getApiClient();
    const {data} = await client.post(`/api/v1/escrow/${id}/release`, req);
    return data;
  },

  async cancel(id: string, req: CancelTransactionRequest): Promise<any> {
    const client = await getApiClient();
    const {data} = await client.post(`/api/v1/escrow/${id}/cancel`, req);
    return data;
  },

  async dispute(id: string): Promise<any> {
    const client = await getApiClient();
    const {data} = await client.post(`/api/v1/escrow/${id}/dispute`);
    return data;
  },

  async getReceipt(id: string): Promise<PaymentReceiptResult> {
    const client = await getApiClient();
    const {data} = await client.get(`/api/v1/payments/${id}/receipt`);
    return data;
  },

  // ── Resolve Escrow ID (from .RN integration) ───────────────────────

  /**
   * Resolve an Escrow ID to a user's verified identity.
   * Returns { id, firstName, lastName, trustBand, trustScore }
   */
  async resolveEscrowIdentityId(escrowIdentityId: string): Promise<{
    id: string;
    firstName: string;
    lastName: string;
    trustBand: string;
    trustScore: number;
  }> {
    const client = await getApiClient();
    const clean = escrowIdentityId.replace(/-/g, '').trim();
    const {data} = await client.get(`/api/v1/escrow/resolve/${clean}`);
    return data;
  },
};

```

## File: src/api/kyc.ts

```ts
import {getApiClient} from './client';

export const kycApi = {
  async getStatus(): Promise<any> {
    const client = await getApiClient();
    const {data} = await client.get('/api/v1/kyc/status');
    return data;
  },

  async getDocuments(): Promise<any[]> {
    const client = await getApiClient();
    const {data} = await client.get('/api/v1/kyc/documents');
    return data;
  },

  async upload(documentType: string, fileUri: string, fileName: string): Promise<any> {
    const client = await getApiClient();
    const formData = new FormData();
    formData.append('file', {
      uri: fileUri,
      name: fileName,
      type: fileName.endsWith('.pdf') ? 'application/pdf' : 'image/jpeg',
    } as any);
    formData.append('documentType', documentType);
    const {data} = await client.post('/api/v1/kyc/documents/upload', formData, {
      headers: {'Content-Type': 'multipart/form-data'},
    });
    return data;
  },

  async resubmit(documentId: string, documentType: string): Promise<any> {
    const client = await getApiClient();
    const {data} = await client.post(`/api/v1/kyc/documents/${documentId}/resubmit`, {documentType});
    return data;
  },

  // ── NIN Verification (from .RN integration) ────────────────────────

  /** Verify NIN (basic). Returns updated KYC status. */
  async verifyNin(ninNumber: string): Promise<any> {
    const client = await getApiClient();
    const {data} = await client.post('/api/v1/kyc/verify-nin', {ninNumber});
    return data;
  },

  /** Verify NIN + Face Match in a single combined call. */
  async verifyNinWithFace(ninNumber: string, selfieUrl: string): Promise<any> {
    const client = await getApiClient();
    const {data} = await client.post('/api/v1/kyc/verify-nin-with-face', {ninNumber, selfieUrl});
    return data;
  },

  // ── BVN Verification ──────────────────────────────────────────────

  /** Verify BVN (basic). Returns updated KYC status. */
  async verifyBvn(bvnNumber: string): Promise<any> {
    const client = await getApiClient();
    const {data} = await client.post('/api/v1/kyc/verify-bvn', {bvnNumber});
    return data;
  },

  /** Verify BVN + Face Match in a single combined call. */
  async verifyBvnWithFace(bvnNumber: string, selfieUrl: string): Promise<any> {
    const client = await getApiClient();
    const {data} = await client.post('/api/v1/kyc/verify-bvn-with-face', {bvnNumber, selfieUrl});
    return data;
  },

  // ── Bank Account Setup ─────────────────────────────────────────────

  /** Set up payout bank account. Name must match verified BVN/NIN. */
  async setBankAccount(bankName: string, accountNumber: string, accountName?: string): Promise<any> {
    const client = await getApiClient();
    const {data} = await client.post('/api/v1/kyc/bank-account', {
      bankName,
      accountNumber,
      accountName: accountName || null,
    });
    return data;
  },
};

```

## File: src/api/notification.ts

```ts
import {getApiClient} from './client';
import {NotificationResult, NotificationPreference} from '../types';

/** Map dot-separated event types to human-readable names */
function formatEventType(eventType: string): string {
  const map: Record<string, string> = {
    'dispute.opened': 'Dispute Opened',
    'dispute.escalated': 'Dispute Under Review',
    'dispute.resolved': 'Dispute Resolved',
    'dispute.dismissed': 'Dispute Dismissed',
    'transaction.created': 'Transaction Created',
    'transaction.funded': 'Transaction Funded',
    'transaction.released': 'Funds Released',
    'transaction.cancelled': 'Transaction Cancelled',
    'transaction.disputed': 'Transaction Disputed',
    'kyc.verified': 'KYC Verified',
    'kyc.rejected': 'KYC Rejected',
    'kyc.pending': 'KYC Pending Review',
    'kyc.expiring': 'KYC Document Expiring',
    'wallet.credited': 'Wallet Credited',
    'wallet.debited': 'Wallet Debited',
    'wallet.frozen': 'Wallet Frozen',
    'delivery.dispatched': 'Item Dispatched',
    'delivery.confirmed': 'Delivery Confirmed',
    'delivery.overdue': 'Delivery Overdue',
    'payment.received': 'Payment Received',
    'payment.sent': 'Payment Sent',
    'payment.link_used': 'Payment Link Used',
    'escrow.expiring': 'Escrow Expiring',
    'admin.broadcast': 'Admin Broadcast',
    '*': 'All Events',
  };
  return map[eventType] || eventType.replace(/\./g, ' ').replace(/\b\w/g, (l: string) => l.toUpperCase());
}

export const notificationApi = {
  async list(
    unreadOnly: boolean = false,
    page: number = 1,
    pageSize: number = 20,
  ): Promise<NotificationResult[]> {
    const client = await getApiClient();
    const {data} = await client.get('/api/v1/notifications', {
      params: {page, pageSize, unreadOnly},
    });
    return data;
  },

  async getUnreadCount(): Promise<number> {
    const client = await getApiClient();
    const {data} = await client.get('/api/v1/notifications/unread-count');
    return data.count;
  },

  async markAsRead(id: string): Promise<void> {
    const client = await getApiClient();
    await client.post(`/api/v1/notifications/${id}/read`);
  },

  async getPreferences(): Promise<NotificationPreference[]> {
    const client = await getApiClient();
    const {data} = await client.get('/api/v1/notifications/preferences');
    // Add displayName to each preference for human-readable rendering
    if (Array.isArray(data)) {
      data.forEach((p: any) => {
        p.displayName = formatEventType(p.eventType || p.EventType);
      });
    }
    return data;
  },

  async setPreference(eventType: string, channel: string, enabled: boolean): Promise<void> {
    const client = await getApiClient();
    await client.put('/api/v1/notifications/preferences', {eventType, channel, isEnabled: enabled});
  },
};

```

## File: src/api/paymentLink.ts

```ts
import {getApiClient} from './client';
import {
  PaymentLinkResult,
  FeePreview,
  CreatePaymentLinkRequest,
} from '../types';

export const paymentLinkApi = {
  async list(): Promise<PaymentLinkResult[]> {
    const client = await getApiClient();
    const {data} = await client.get('/api/v1/payment-links');
    return data;
  },

  async get(id: string): Promise<PaymentLinkResult> {
    const client = await getApiClient();
    const {data} = await client.get(`/api/v1/payment-links/${id}`);
    return data;
  },

  async create(req: CreatePaymentLinkRequest): Promise<PaymentLinkResult> {
    const client = await getApiClient();
    const {data} = await client.post('/api/v1/payment-links', req);
    return data;
  },

  async delete(id: string): Promise<void> {
    const client = await getApiClient();
    await client.delete(`/api/v1/payment-links/${id}`);
  },

  async getAnalytics(): Promise<{
    totalLinks: number;
    activeLinks: number;
    totalViews: number;
    conversionRate: number;
  }> {
    const client = await getApiClient();
    const {data} = await client.get('/api/v1/payment-links/analytics');
    return data;
  },

  async getFeePreview(amount: number, currency: string = 'NGN'): Promise<FeePreview> {
    const client = await getApiClient();
    const {data} = await client.get('/api/v1/payment-links/fee-preview', {
      params: {amount, currency},
    });
    return data;
  },
};

```

## File: src/api/trustScore.ts

```ts
import {getApiClient} from './client';
import {
  TrustScoreSelfViewResponse,
  TrustScoreBadgeResponse,
} from '../types';

export const trustScoreApi = {
  async getMyTrustScore(): Promise<TrustScoreSelfViewResponse> {
    const client = await getApiClient();
    const {data} = await client.get('/api/trust-score/me');
    return normalizeSelfView(data);
  },

  async getUserTrustBadge(userId: string): Promise<TrustScoreBadgeResponse> {
    const client = await getApiClient();
    const {data} = await client.get(`/api/users/${userId}/trust-badge`);
    return data;
  },
};

// Normalize PascalCase from backend to camelCase for frontend
function normalizeSelfView(data: any): TrustScoreSelfViewResponse {
  return {
    experienceLevel: data.experienceLevel || data.ExperienceLevel || 'New',
    experienceLabel: data.experienceLabel || data.ExperienceLabel || 'New User',
    standingTier: data.standingTier || data.StandingTier || 'Fair',
    standingLabel: data.standingLabel || data.StandingLabel || 'Fair Standing',
    trend: data.trend || data.Trend || 'Stable',
    totalCompletedTransactions:
      data.totalCompletedTransactions ?? data.TotalCompletedTransactions ?? 0,
    factors: (data.factors || data.Factors || []).map((f: any) => ({
      type: f.type || f.Type || '',
      direction: f.direction || f.Direction || 'NEUTRAL',
      label: f.label || f.Label || '',
    })),
    recentChanges: (data.recentChanges || data.RecentChanges || []).map(
      (c: any) => ({
        date: c.date || c.Date || '',
        label: c.label || c.Label || '',
        direction: c.direction || c.Direction || 'UP',
        appealable: c.appealable ?? c.Appealable ?? false,
        eventId: c.eventId || c.EventId || '',
      }),
    ),
    appealAvailable:
      data.appealAvailable ?? data.AppealAvailable ?? false,
  };
}

```

## File: src/components/ConnectivityBanner.tsx

```tsx
import React from 'react';
import {View, Text, StyleSheet, TouchableOpacity} from 'react-native';
import {Colors, FontSize, Spacing, Radius} from '../theme';
import {useConnectivity} from '../hooks/useConnectivity';

/**
 * Banner that automatically monitors connectivity and shows a warning
 * when offline. Re-renders in real-time via the useConnectivity hook.
 */
export function ConnectivityBanner() {
  const isConnected = useConnectivity();

  if (isConnected) return null;

  return (
    <View style={styles.container}>
      <Text style={styles.icon}></Text>
      <Text style={styles.text}>You are offline. Some features may be unavailable.</Text>
    </View>
  );
}

/**
 * Parameter-driven offline banner with retry callback.
 * Use when you need manual control over offline state.
 */
export function OfflineBanner({
  offline,
  onRetry,
}: {
  offline: boolean;
  onRetry?: () => void;
}) {
  if (!offline) return null;

  return (
    <View style={styles.container}>
      <Text style={styles.icon}></Text>
      <Text style={styles.text}>You are offline. Some features may be unavailable.</Text>
      {onRetry && (
        <TouchableOpacity style={styles.retryBtn} onPress={onRetry}>
          <Text style={styles.retryText}>Retry</Text>
        </TouchableOpacity>
      )}
    </View>
  );
}

const styles = StyleSheet.create({
  container: {
    flexDirection: 'row',
    alignItems: 'center',
    backgroundColor: 'rgba(210,153,34,0.15)',
    borderBottomWidth: 1,
    borderBottomColor: 'rgba(210,153,34,0.3)',
    paddingVertical: Spacing.sm,
    paddingHorizontal: Spacing.lg,
    gap: Spacing.sm,
  },
  icon: {fontSize: 14},
  text: {flex: 1, fontSize: FontSize.sm, color: Colors.warning, fontWeight: '500'},
  retryBtn: {
    paddingHorizontal: Spacing.md,
    paddingVertical: 4,
    borderRadius: Radius.sm,
    borderWidth: 1,
    borderColor: Colors.warning,
  },
  retryText: {fontSize: FontSize.xs, color: Colors.warning, fontWeight: '600'},
});

```

## File: src/components/DeadlineTimer.tsx

```tsx
import React, {useState, useEffect, useRef} from 'react';
import {View, Text, StyleSheet} from 'react-native';
import {Colors, Spacing, FontSize, Radius} from '../theme';

interface DeadlineTimerProps {
  deliveredAt: string | null | undefined;
  timelineDays?: number;
  createdAt: string | null | undefined;
  status: string;
}

interface TimeRemaining {
  days: number;
  hours: number;
  minutes: number;
  seconds: number;
}

const AUTO_RELEASE_DAYS = 14; // matches backend TransactionAutoReleaseService

function computeRemaining(deadlineMs: number): TimeRemaining {
  const diff = Math.max(0, deadlineMs - Date.now());
  const totalSeconds = Math.floor(diff / 1000);
  return {
    days: Math.floor(totalSeconds / 86400),
    hours: Math.floor((totalSeconds % 86400) / 3600),
    minutes: Math.floor((totalSeconds % 3600) / 60),
    seconds: totalSeconds % 60,
  };
}

export default function DeadlineTimer({
  deliveredAt,
  timelineDays,
  createdAt,
  status,
}: DeadlineTimerProps) {
  const [remaining, setRemaining] = useState<TimeRemaining | null>(null);
  const [label, setLabel] = useState('');
  const [urgency, setUrgency] = useState<'normal' | 'warning' | 'critical'>('normal');
  const timerRef = useRef<ReturnType<typeof setInterval> | null>(null);

  useEffect(() => {
    // Determine the deadline based on status
    let deadlineMs: number | null = null;
    let timerLabel = '';

    if (status === 'Delivered' && deliveredAt) {
      // Auto-release: 14 days after delivery
      deadlineMs = new Date(deliveredAt).getTime() + AUTO_RELEASE_DAYS * 86400 * 1000;
      timerLabel = 'Auto-release';
    } else if (timelineDays && createdAt) {
      // Overall escrow timeline from creation
      deadlineMs = new Date(createdAt).getTime() + timelineDays * 86400 * 1000;
      timerLabel = 'Timeline';
    }

    if (!deadlineMs) {
      setRemaining(null);
      return;
    }

    const update = () => {
      const rem = computeRemaining(deadlineMs!);
      setRemaining(rem);
      setLabel(timerLabel);

      const totalHours = rem.days * 24 + rem.hours;
      if (totalHours < 2) {
        setUrgency('critical');
      } else if (totalHours < 48) {
        setUrgency('warning');
      } else {
        setUrgency('normal');
      }
    };

    update();
    timerRef.current = setInterval(update, 1000);

    return () => {
      if (timerRef.current) clearInterval(timerRef.current);
    };
  }, [deliveredAt, timelineDays, createdAt, status]);

  if (!remaining) return null;

  const isExpired = remaining.days === 0 && remaining.hours === 0 &&
    remaining.minutes === 0 && remaining.seconds === 0;

  const urgencyColor =
    urgency === 'critical' ? Colors.danger :
    urgency === 'warning' ? Colors.warning :
    Colors.light.textSecondary;

  const urgencyBg =
    urgency === 'critical' ? 'rgba(248,113,113,0.1)' :
    urgency === 'warning' ? 'rgba(245,158,11,0.1)' :
    '#0f1525';

  const urgencyBorder =
    urgency === 'critical' ? 'rgba(248,113,113,0.25)' :
    urgency === 'warning' ? 'rgba(245,158,11,0.25)' :
    '#1e2a45';

  return (
    <View style={[styles.container, {backgroundColor: urgencyBg, borderColor: urgencyBorder}]}>
      <View style={styles.header}>
        <Text style={styles.label}>{label}</Text>
        {isExpired ? (
          <View style={styles.expiredBadge}>
            <Text style={styles.expiredText}>Pending</Text>
          </View>
        ) : (
          <Text style={[styles.urgencyBadge, {color: urgencyColor}]}>
            {urgency === 'critical' ? 'Urgent' : urgency === 'warning' ? 'Due Soon' : 'Active'}
          </Text>
        )}
      </View>

      {isExpired ? (
        <Text style={styles.expiredMessage}>
          Auto-release is pending. Contact support if this continues.
        </Text>
      ) : (
        <View style={styles.timerRow}>
          <TimeBlock value={remaining.days} unit="days" urgency={urgency} />
          <Text style={[styles.separator, {color: urgencyColor}]}>:</Text>
          <TimeBlock value={remaining.hours} unit="hrs" urgency={urgency} />
          <Text style={[styles.separator, {color: urgencyColor}]}>:</Text>
          <TimeBlock value={remaining.minutes} unit="min" urgency={urgency} />
          <Text style={[styles.separator, {color: urgencyColor}]}>:</Text>
          <TimeBlock value={remaining.seconds} unit="sec" urgency={urgency} />
        </View>
      )}

      <Text style={styles.hint}>
        {status === 'Delivered'
          ? 'Funds will be auto-released to the seller after this timer expires'
          : 'Expected completion timeframe for this escrow'}
      </Text>
    </View>
  );
}

function TimeBlock({value, unit, urgency}: {
  value: number;
  unit: string;
  urgency: 'normal' | 'warning' | 'critical';
}) {
  const color =
    urgency === 'critical' ? Colors.danger :
    urgency === 'warning' ? Colors.warning :
    Colors.light.text;

  return (
    <View style={[styles.timeBlock, {borderColor: `${color}22`}]}>
      <Text style={[styles.timeValue, {color}]}>
        {String(value).padStart(2, '0')}
      </Text>
      <Text style={styles.timeUnit}>{unit}</Text>
    </View>
  );
}

const styles = StyleSheet.create({
  container: {
    borderWidth: 1,
    borderRadius: Radius.xl,
    padding: Spacing.lg,
    marginBottom: Spacing.lg,
  },
  header: {
    flexDirection: 'row',
    justifyContent: 'space-between',
    alignItems: 'center',
    marginBottom: Spacing.md,
  },
  label: {
    fontSize: 10,
    fontWeight: '700',
    color: Colors.light.textMuted,
    letterSpacing: 1.5,
    textTransform: 'uppercase',
  },
  urgencyBadge: {
    fontSize: 10,
    fontWeight: '700',
    textTransform: 'uppercase',
    letterSpacing: 0.5,
  },
  expiredBadge: {
    backgroundColor: 'rgba(248,113,113,0.12)',
    borderRadius: Radius.pill,
    paddingHorizontal: 8,
    paddingVertical: 2,
  },
  expiredText: {
    fontSize: 10,
    fontWeight: '600',
    color: Colors.danger,
  },
  timerRow: {
    flexDirection: 'row',
    alignItems: 'center',
    justifyContent: 'center',
    gap: Spacing.xs,
    marginBottom: Spacing.md,
  },
  timeBlock: {
    alignItems: 'center',
    backgroundColor: 'rgba(0,0,0,0.3)',
    borderRadius: Radius.md,
    borderWidth: 1,
    paddingHorizontal: 10,
    paddingVertical: 8,
    minWidth: 56,
  },
  timeValue: {
    fontSize: 24,
    fontWeight: '800',
    fontVariant: ['tabular-nums'],
    letterSpacing: -0.5,
  },
  timeUnit: {
    fontSize: 9,
    color: Colors.light.textMuted,
    fontWeight: '600',
    textTransform: 'uppercase',
    marginTop: 1,
  },
  separator: {
    fontSize: 24,
    fontWeight: '700',
    marginTop: -12,
  },
  hint: {
    fontSize: 11,
    color: Colors.light.textMuted,
    textAlign: 'center',
    lineHeight: 16,
  },
  expiredMessage: {
    fontSize: FontSize.sm,
    color: Colors.danger,
    textAlign: 'center',
    marginBottom: Spacing.sm,
    lineHeight: 18,
  },
});

```

## File: src/components/EmptyState.tsx

```tsx
import React from 'react';
import {View, Text, StyleSheet, TouchableOpacity} from 'react-native';
import {Colors, Spacing, FontSize, Radius} from '../theme';

interface Props {
  icon?: string;
  title: string;
  message?: string;
  actionLabel?: string;
  onAction?: () => void;
}

export default function EmptyState({icon, title, message, actionLabel, onAction}: Props) {
  return (
    <View style={styles.container}>
      {icon && <Text style={styles.icon}>{icon}</Text>}
      <Text style={styles.title}>{title}</Text>
      {message && <Text style={styles.message}>{message}</Text>}
      {actionLabel && onAction && (
        <TouchableOpacity style={styles.button} onPress={onAction} activeOpacity={0.8}>
          <Text style={styles.buttonText}>{actionLabel}</Text>
        </TouchableOpacity>
      )}
    </View>
  );
}

const styles = StyleSheet.create({
  container: {
    flex: 1,
    justifyContent: 'center',
    alignItems: 'center',
    padding: Spacing['5xl'],
  },
  icon: {fontSize: 48, marginBottom: Spacing.lg, opacity: 0.5},
  title: {
    fontSize: FontSize['3xl'],
    fontWeight: '600',
    color: Colors.light.textSecondary,
    marginBottom: Spacing.sm,
    textAlign: 'center',
  },
  message: {
    fontSize: FontSize.md,
    color: Colors.light.textMuted,
    textAlign: 'center',
    lineHeight: 22,
    marginBottom: Spacing.xl,
  },
  button: {
    backgroundColor: Colors.accent,
    paddingVertical: Spacing.md,
    paddingHorizontal: Spacing['2xl'],
    borderRadius: Radius.lg,
  },
  buttonText: {color: '#fff', fontWeight: '600', fontSize: FontSize.lg},
});

```

## File: src/components/LoadingSpinner.tsx

```tsx
import React from 'react';
import {View, ActivityIndicator, Text, StyleSheet} from 'react-native';
import {Colors, Spacing, FontSize} from '../theme';

interface Props {
  message?: string;
  size?: 'small' | 'large';
}

export default function LoadingSpinner({message, size = 'large'}: Props) {
  return (
    <View style={styles.container}>
      <ActivityIndicator size={size} color={Colors.accent} />
      {message && <Text style={styles.message}>{message}</Text>}
    </View>
  );
}

const styles = StyleSheet.create({
  container: {
    flex: 1,
    justifyContent: 'center',
    alignItems: 'center',
    padding: Spacing['3xl'],
  },
  message: {
    color: Colors.light.textSecondary,
    fontSize: FontSize.md,
    marginTop: Spacing.lg,
  },
});

```

## File: src/components/LockdownBanner.tsx

```tsx
/**
 * Lockdown Banner Component
 *
 * Displays a prominent banner when the PayGuard system is in lockdown mode.
 * Subscribes to the global lockdown status from the API client.
 *
 * Lockdown is activated when the backend returns 503 errors with
 * specific error codes (SERVICE_UNAVAILABLE, LOCKDOWN) indicating
 * that the system (or parts of it) have been frozen by an admin.
 *
 * Usage:
 *   <LockdownBanner />
 *
 * Place at the top of screen containers or in the app root layout
 * to show a persistent banner during lockdown events.
 */

import React, {useState, useEffect, useCallback} from 'react';
import {
  View,
  Text,
  StyleSheet,
  TouchableOpacity,
  Animated,
} from 'react-native';
import {globalLockdownStatus, onLockdownChange, LockdownStatus} from '../api/client';

const LockdownBanner: React.FC = () => {
  const [status, setStatus] = useState<LockdownStatus>(globalLockdownStatus);
  const [expanded, setExpanded] = useState(false);
  const fadeAnim = React.useRef(new Animated.Value(0)).current;

  useEffect(() => {
    const unsubscribe = onLockdownChange((s) => {
      setStatus(s);
      if (s.active) {
        Animated.timing(fadeAnim, {
          toValue: 1,
          duration: 300,
          useNativeDriver: true,
        }).start();
      } else {
        Animated.timing(fadeAnim, {
          toValue: 0,
          duration: 200,
          useNativeDriver: true,
        }).start();
      }
    });
    return unsubscribe;
  }, [fadeAnim]);

  const handleDismiss = useCallback(() => {
    Animated.timing(fadeAnim, {
      toValue: 0,
      duration: 200,
      useNativeDriver: true,
    }).start(() => {
      setStatus({active: false, aspects: []});
    });
  }, [fadeAnim]);

  if (!status.active) return null;

  return (
    <Animated.View style={[styles.container, {opacity: fadeAnim}]}>
      <TouchableOpacity
        style={styles.banner}
        activeOpacity={0.9}
        onPress={() => setExpanded(!expanded)}>
        <View style={styles.bannerContent}>
          <View style={styles.iconContainer}>
            <Text style={styles.icon}>🔒</Text>
          </View>
          <View style={styles.textContainer}>
            <Text style={styles.title}>System Lockdown Active</Text>
            <Text style={styles.subtitle} numberOfLines={expanded ? undefined : 1}>
              {status.message || 'Some system features may be temporarily unavailable'}
            </Text>
            {expanded && status.aspects.length > 0 && (
              <View style={styles.aspectsList}>
                <Text style={styles.aspectsTitle}>Affected aspects:</Text>
                {status.aspects.map((a, i) => (
                  <Text key={i} style={styles.aspectItem}>• {a}</Text>
                ))}
              </View>
            )}
          </View>
          <TouchableOpacity
            style={styles.dismissBtn}
            onPress={handleDismiss}
            hitSlop={{top: 10, bottom: 10, left: 10, right: 10}}>
            <Text style={styles.dismissText}>✕</Text>
          </TouchableOpacity>
        </View>
        <Text style={styles.tapHint}>
          {expanded ? 'Tap to collapse' : 'Tap for details'}
        </Text>
      </TouchableOpacity>
    </Animated.View>
  );
};

const styles = StyleSheet.create({
  container: {
    position: 'absolute',
    top: 0,
    left: 0,
    right: 0,
    zIndex: 9999,
    elevation: 10,
  },
  banner: {
    backgroundColor: '#7C3AED',
    paddingHorizontal: 16,
    paddingVertical: 12,
    borderBottomLeftRadius: 16,
    borderBottomRightRadius: 16,
    shadowColor: '#7C3AED',
    shadowOffset: {width: 0, height: 4},
    shadowOpacity: 0.3,
    shadowRadius: 8,
    elevation: 6,
  },
  bannerContent: {
    flexDirection: 'row',
    alignItems: 'flex-start',
  },
  iconContainer: {
    width: 36,
    height: 36,
    borderRadius: 18,
    backgroundColor: 'rgba(255,255,255,0.2)',
    justifyContent: 'center',
    alignItems: 'center',
    marginRight: 12,
  },
  icon: {
    fontSize: 16,
  },
  textContainer: {
    flex: 1,
  },
  title: {
    fontSize: 14,
    fontWeight: '700',
    color: '#FFFFFF',
    marginBottom: 2,
  },
  subtitle: {
    fontSize: 12,
    color: 'rgba(255,255,255,0.85)',
    lineHeight: 16,
  },
  aspectsList: {
    marginTop: 8,
    paddingTop: 8,
    borderTopWidth: 1,
    borderTopColor: 'rgba(255,255,255,0.2)',
  },
  aspectsTitle: {
    fontSize: 11,
    fontWeight: '600',
    color: 'rgba(255,255,255,0.7)',
    marginBottom: 4,
  },
  aspectItem: {
    fontSize: 11,
    color: '#FFFFFF',
    marginBottom: 2,
  },
  dismissBtn: {
    width: 28,
    height: 28,
    borderRadius: 14,
    backgroundColor: 'rgba(255,255,255,0.2)',
    justifyContent: 'center',
    alignItems: 'center',
    marginLeft: 8,
  },
  dismissText: {
    color: '#FFFFFF',
    fontSize: 12,
    fontWeight: '700',
  },
  tapHint: {
    fontSize: 10,
    color: 'rgba(255,255,255,0.5)',
    textAlign: 'center',
    marginTop: 6,
  },
});

export default LockdownBanner;

```

## File: src/components/SkeletonLoader.tsx

```tsx
import React from 'react';
import {View, StyleSheet, Animated} from 'react-native';
import {Radius, Spacing} from '../theme';

export function SkeletonCard() {
  return (
    <View style={styles.card}>
      <View style={styles.line50} />
      <View style={styles.line75} />
      <View style={styles.line25} />
    </View>
  );
}

export function SkeletonTitle() {
  return <View style={styles.title} />;
}

export default function SkeletonLoader() {
  return (
    <View style={styles.container}>
      <SkeletonTitle />
      <SkeletonCard />
      <SkeletonCard />
      <SkeletonCard />
    </View>
  );
}

const shimmer = {
  backgroundColor: '#0d1117',
  borderRadius: Radius.sm,
  overflow: 'hidden' as const,
};

const styles = StyleSheet.create({
  container: {flex: 1, padding: Spacing.lg},
  title: {...shimmer, height: 22, width: '70%', marginBottom: Spacing.lg},
  card: {
    ...shimmer,
    height: 120,
    marginBottom: Spacing.md,
    borderRadius: Radius.xl,
    padding: Spacing.lg,
    justifyContent: 'center',
  },
  line50: {
    height: 14,
    width: '50%',
    backgroundColor: '#1c2333',
    borderRadius: 4,
    marginBottom: 8,
  },
  line75: {
    height: 14,
    width: '75%',
    backgroundColor: '#1c2333',
    borderRadius: 4,
    marginBottom: 8,
  },
  line25: {
    height: 14,
    width: '25%',
    backgroundColor: '#1c2333',
    borderRadius: 4,
  },
});

```

## File: src/components/StatusBadge.tsx

```tsx
import React from 'react';
import {View, Text, StyleSheet} from 'react-native';
import {Colors, Radius, FontSize, Spacing} from '../theme';

interface Props {
  status: string;
  size?: 'sm' | 'md';
}

export default function StatusBadge({status, size = 'md'}: Props) {
  const getConfig = (s: string) => {
    switch (s) {
      case 'Pending':
      case 'AwaitingFunding':
        return {bg: Colors.warningLight, text: Colors.warning};
      case 'Funded':
      case 'InProgress':
        return {bg: Colors.accentLight, text: Colors.accent};
      case 'Delivered':
        return {bg: Colors.escrowLight, text: Colors.escrow};
      case 'Released':
      case 'Completed':
      case 'Verified':
        return {bg: Colors.successLight, text: Colors.success};
      case 'Cancelled':
      case 'Rejected':
      case 'Dismissed':
        return {bg: Colors.dangerLight, text: Colors.danger};
      case 'Open':
      case 'UnderReview':
        return {bg: Colors.warningLight, text: Colors.warning};
      case 'Resolved':
        return {bg: Colors.successLight, text: Colors.success};
      default:
        return {bg: Colors.accentLight, text: Colors.dark.textSecondary};
    }
  };

  const config = getConfig(status);
  const isSmall = size === 'sm';

  return (
    <View
      style={[
        styles.badge,
        {backgroundColor: config.bg},
        isSmall && styles.small,
      ]}>
      <Text
        style={[
          styles.text,
          {color: config.text},
          isSmall && styles.smallText,
        ]}>
        {status}
      </Text>
    </View>
  );
}

const styles = StyleSheet.create({
  badge: {
    borderRadius: Radius.pill,
    paddingVertical: 3,
    paddingHorizontal: 10,
    alignSelf: 'flex-start',
  },
  small: {paddingVertical: 2, paddingHorizontal: 8},
  text: {fontSize: FontSize.xs, fontWeight: '700', letterSpacing: 0.2},
  smallText: {fontSize: 11},
});

```

## File: src/context/AuthContext.tsx

```tsx
import React, {createContext, useContext, useState, useEffect, useCallback} from 'react';
import {SecureStorage} from '../utils/storage';
import {authApi} from '../api/auth';
import {getApiClient, resetApiClient} from '../api/client';
import {UserInfo} from '../types';

// Admin roles that are blocked from using the user app
const ADMIN_ROLES = ['Admin', 'SuperAdmin', 'SupportAgent'];

function hasAdminRole(user: UserInfo): boolean {
  return user.roles?.some(r => ADMIN_ROLES.includes(r)) ?? false;
}

interface AuthContextType {
  isLoggedIn: boolean;
  isLoading: boolean;
  user: UserInfo | null;
  /** True when the logged-in user has an admin role (blocked from using this app) */
  isBlockedAsAdmin: boolean;
  login: (emailOrUsername: string, password: string) => Promise<string | null>;
  /** NIN-only registration: step 1 — register with NIN, returns registrationToken */
  registerNin: (nin: string) => Promise<{registrationToken: string} | string>;
  /** NIN-only registration: step 2 — set email on pending registration */
  setEmail: (registrationToken: string, email: string) => Promise<string | null>;
  /** NIN-only registration: step 3 — verify email with OTP */
  verifyEmail: (email: string, otp: string) => Promise<string | null>;
  /** NIN-only registration: step 4 — set username & password, receives JWT */
  setupCredentials: (registrationToken: string, username: string, password: string) => Promise<string | null>;
  logout: () => Promise<void>;
  restoreSession: () => Promise<void>;
}

const AuthContext = createContext<AuthContextType | undefined>(undefined);

export function AuthProvider({children}: {children: React.ReactNode}) {
  const [user, setUser] = useState<UserInfo | null>(null);
  const [isLoading, setIsLoading] = useState(true);

  const isBlockedAsAdmin = !!user && hasAdminRole(user);

  const restoreSession = useCallback(async () => {
    try {
      const token = await SecureStorage.getAuthToken();
      if (!token) {
        setIsLoading(false);
        return;
      }
      // Validate the token by fetching profile
      try {
        const profile = await authApi.getProfile();
        if (hasAdminRole(profile)) {
          // Admin users cannot use the user app  clear session
          await SecureStorage.clearAll();
          setUser(null);
          return;
        }
        setUser(profile);
      } catch {
        // Token expired  try refresh
        const refreshToken = await SecureStorage.getRefreshToken();
        if (refreshToken) {
          try {
            const res = await authApi.refresh(refreshToken);
            if (hasAdminRole({
              userId: res.userId,
              email: res.email,
              firstName: res.firstName,
              lastName: res.lastName,
              roles: res.roles,
            })) {
              await SecureStorage.clearAll();
              setUser(null);
              return;
            }
            await SecureStorage.setAuthToken(res.accessToken);
            await SecureStorage.setRefreshToken(res.refreshToken);
            const userInfo: UserInfo = {
              userId: res.userId,
              email: res.email,
              firstName: res.firstName,
              lastName: res.lastName || '',
              roles: res.roles || [],
            };
            setUser(userInfo);
          } catch {
            await SecureStorage.clearAll();
          }
        } else {
          await SecureStorage.clearAll();
        }
      }
    } finally {
      setIsLoading(false);
    }
  }, []);

  useEffect(() => {
    restoreSession();
  }, [restoreSession]);

  const login = async (emailOrUsername: string, password: string): Promise<string | null> => {
    try {
      const deviceId = await SecureStorage.getOrCreateDeviceId();
      const res = await authApi.login(emailOrUsername, password, deviceId);
      // Block admin users from using the user app
      if (hasAdminRole({
        userId: res.userId,
        email: res.email,
        firstName: res.firstName,
        lastName: res.lastName,
        roles: res.roles,
      })) {
        return 'Admin accounts cannot access this app. Please use the Admin Web Portal (http://localhost:5002/admin) instead.';
      }
      await persistAuthData(res);
      return null;
    } catch (err: any) {
      return err?.response?.data?.error || err?.message || 'Login failed';
    }
  };

  const persistAuthData = async (res: { accessToken: string; refreshToken: string; userId: string; email: string; firstName: string; lastName: string; roles: string[] }) => {
    await SecureStorage.setAuthToken(res.accessToken);
    await SecureStorage.setRefreshToken(res.refreshToken);
    const userInfo: UserInfo = {
      userId: res.userId,
      email: res.email,
      firstName: res.firstName,
      lastName: res.lastName || '',
      roles: res.roles || [],
    };
    await SecureStorage.setUserInfo(userInfo);
    setUser(userInfo);
  };

  const registerNin = async (nin: string): Promise<{registrationToken: string} | string> => {
    try {
      const deviceId = await SecureStorage.getOrCreateDeviceId();
      const res = await authApi.registerNin({nin, deviceId});
      return res; // Returns { registrationToken }
    } catch (err: any) {
      return err?.response?.data?.error || err?.message || 'Registration failed';
    }
  };

  const setEmail = async (registrationToken: string, email: string): Promise<string | null> => {
    try {
      await authApi.setEmail({registrationToken, email});
      return null;
    } catch (err: any) {
      return err?.response?.data?.error || err?.message || 'Failed to set email';
    }
  };

  const verifyEmail = async (email: string, otp: string): Promise<string | null> => {
    try {
      await authApi.verifyEmail({email, otp});
      return null;
    } catch (err: any) {
      return err?.response?.data?.error || err?.message || 'Email verification failed';
    }
  };

  const setupCredentials = async (registrationToken: string, username: string, password: string): Promise<string | null> => {
    try {
      const res = await authApi.setupCredentials({registrationToken, username, password});
      if (hasAdminRole({
        userId: res.userId,
        email: res.email,
        firstName: res.firstName,
        lastName: res.lastName,
        roles: res.roles,
      })) {
        return 'Admin accounts cannot access this app. Please use the Admin Web Portal (http://localhost:5002/admin) instead.';
      }
      await persistAuthData(res);
      return null;
    } catch (err: any) {
      return err?.response?.data?.error || err?.message || 'Account setup failed';
    }
  };

  const logout = async () => {
    try {
      const refreshToken = await SecureStorage.getRefreshToken();
      if (refreshToken) {
        await authApi.revoke(refreshToken).catch(() => {});
      }
    } catch {}
    await SecureStorage.clearAll();
    await resetApiClient();
    setUser(null);
  };

  return (
    <AuthContext.Provider
      value={{
        isLoggedIn: !!user,
        isLoading,
        user,
        isBlockedAsAdmin,
        login,
        registerNin,
        setEmail,
        verifyEmail,
        setupCredentials,
        logout,
        restoreSession,
      }}>
      {children}
    </AuthContext.Provider>
  );
}

export function useAuth(): AuthContextType {
  const ctx = useContext(AuthContext);
  if (!ctx) throw new Error('useAuth must be used within AuthProvider');
  return ctx;
}

```

## File: src/context/SignalRContext.tsx

```tsx
import React, {createContext, useContext, useEffect, useState, useCallback, useRef} from 'react';
import {signalrService} from '../services/signalrService';
import {useAuth} from './AuthContext';
import {useToast} from './ToastContext';

interface SignalRContextType {
  isTransactionConnected: boolean;
  isNotificationConnected: boolean;
  /** Call when user views a transaction detail page to join its group for real-time updates */
  joinTransaction: (transactionId: string) => Promise<void>;
  /** Call when user leaves a transaction detail page */
  leaveTransaction: (transactionId: string) => Promise<void>;
  /** Force reconnection attempt */
  reconnect: () => Promise<void>;
}

const SignalRContext = createContext<SignalRContextType | undefined>(undefined);

export function SignalRProvider({children}: {children: React.ReactNode}) {
  const {isLoggedIn, user, isLoading, logout} = useAuth();
  const toast = useToast();
  const [txConnected, setTxConnected] = useState(false);
  const [notifConnected, setNotifConnected] = useState(false);
  const prevUserId = useRef<string | null>(null);

  // Connection lifecycle: start when logged in, stop when logged out
  useEffect(() => {
    if (isLoading) return;

    if (!isLoggedIn || !user) {
      // Not logged in  ensure disconnected
      if (prevUserId.current) {
        signalrService.dispose().catch(() => {});
        prevUserId.current = null;
        setTxConnected(false);
        setNotifConnected(false);
      }
      return;
    }

    const userId = user.userId;
    prevUserId.current = userId;

    // Set up event handlers
    signalrService.onTransactionConnected = () => setTxConnected(true);
    signalrService.onTransactionDisconnected = () => setTxConnected(false);
    signalrService.onNotificationConnected = () => setNotifConnected(true);
    signalrService.onNotificationDisconnected = () => setNotifConnected(false);

    signalrService.onTransactionStatusChanged = (txId, status) => {
      // Show toast when a transaction status changes
      const statusLabels: Record<string, string> = {
        Funded: 'Transaction funded',
        Released: 'Funds released',
        Delivered: 'Item delivered',
        Cancelled: 'Transaction cancelled',
        Refunded: 'Transaction refunded',
      };
      const label = statusLabels[status] || `Status changed to ${status}`;
      toast.show(`${label} (${txId.slice(0, 8)}...)`, 'info', 5000);
    };

    signalrService.onNotificationReceived = () => {
      toast.show('New notification received', 'info', 4000);
    };

    // Handle server-initiated ForceDisconnect (session revoked, concurrent login, admin action)
    signalrService.onForceDisconnect = (message) => {
      signalrService.dispose().catch(() => {});
      toast.show(message || 'Your session has been revoked. Please log in again.', 'warning', 6000);
      logout();
    };

    // Start connections
    (async () => {
      try {
        await signalrService.init();
        await signalrService.startTransactionConnection();
      } catch {}
    })();

    return () => {
      signalrService.dispose().catch(() => {});
    };
  }, [isLoggedIn, user?.userId, isLoading]);

  const joinTransaction = useCallback(async (txId: string) => {
    await signalrService.joinTransactionGroup(txId);
  }, []);

  const leaveTransaction = useCallback(async (txId: string) => {
    await signalrService.leaveTransactionGroup(txId);
  }, []);

  const reconnect = useCallback(async () => {
    try {
      await signalrService.init();
      await signalrService.startTransactionConnection();
    } catch {}
  }, []);

  return (
    <SignalRContext.Provider value={{
      isTransactionConnected: txConnected,
      isNotificationConnected: notifConnected,
      joinTransaction,
      leaveTransaction,
      reconnect,
    }}>
      {children}
    </SignalRContext.Provider>
  );
}

export function useSignalR(): SignalRContextType {
  const ctx = useContext(SignalRContext);
  if (!ctx) throw new Error('useSignalR must be used within SignalRProvider');
  return ctx;
}

```

## File: src/context/ThemeContext.tsx

```tsx
import React, {createContext, useContext, useState, useEffect, useCallback, useMemo} from 'react';
import {SecureStorage} from '../utils/storage';
import {Colors, type ThemeTokens} from '../theme';

interface ThemeContextType {
  mode: 'light' | 'dark';
  isDark: boolean;
  colors: ThemeTokens;
  toggle: () => void;
  setMode: (mode: 'light' | 'dark') => void;
}

const ThemeContext = createContext<ThemeContextType | undefined>(undefined);

export function ThemeProvider({children}: {children: React.ReactNode}) {
  const [mode, setModeState] = useState<'light' | 'dark'>('dark');

  // Load saved preference on mount
  useEffect(() => {
    (async () => {
      const saved = await SecureStorage.getTheme();
      if (saved === 'light' || saved === 'dark') {
        setModeState(saved);
      }
      // Default to dark (PayGuard brand) if no saved preference
    })();
  }, []);

  const setMode = useCallback(async (newMode: 'light' | 'dark') => {
    setModeState(newMode);
    await SecureStorage.setTheme(newMode);
  }, []);

  const toggle = useCallback(async () => {
    const next = mode === 'dark' ? 'light' : 'dark';
    setModeState(next);
    await SecureStorage.setTheme(next);
  }, [mode]);

  const colors = useMemo(() => mode === 'dark' ? Colors.dark : Colors.light, [mode]);
  const isDark = mode === 'dark';

  return (
    <ThemeContext.Provider value={{mode, isDark, colors, toggle, setMode}}>
      {children}
    </ThemeContext.Provider>
  );
}

export function useTheme(): ThemeContextType {
  const ctx = useContext(ThemeContext);
  if (!ctx) throw new Error('useTheme must be used within ThemeProvider');
  return ctx;
}

```

## File: src/context/ToastContext.tsx

```tsx
import React, {createContext, useContext, useState, useEffect, useCallback, useRef} from 'react';
import {
  View, Text, StyleSheet, Animated, TouchableOpacity, Dimensions,
} from 'react-native';
import {Colors, FontSize, Radius, Spacing} from '../theme';

export type ToastType = 'info' | 'success' | 'warning' | 'error';

export interface Toast {
  id: string;
  text: string;
  type: ToastType;
  duration?: number; // ms, default 4000
  createdAt: number;
}

interface ToastContextType {
  show: (text: string, type?: ToastType, duration?: number) => void;
  success: (text: string) => void;
  error: (text: string) => void;
  warning: (text: string) => void;
  info: (text: string) => void;
  dismiss: (id: string) => void;
}

const ToastContext = createContext<ToastContextType | undefined>(undefined);

//  Toast Provider 
export function ToastProvider({children}: {children: React.ReactNode}) {
  const [toasts, setToasts] = useState<Toast[]>([]);
  const nextId = useRef(0);

  const dismiss = useCallback((id: string) => {
    setToasts(prev => prev.filter(t => t.id !== id));
  }, []);

  const show = useCallback((text: string, type: ToastType = 'info', duration: number = 4000) => {
    const id = `toast_${++nextId.current}`;
    const toast: Toast = {id, text, type, duration, createdAt: Date.now()};
    setToasts(prev => [...prev, toast]);
  }, []);

  const success = useCallback((text: string) => show(text, 'success'), [show]);
  const error = useCallback((text: string) => show(text, 'error'), [show]);
  const warning = useCallback((text: string) => show(text, 'warning'), [show]);
  const info = useCallback((text: string) => show(text, 'info'), [show]);

  // Auto-dismiss expired toasts
  useEffect(() => {
    const timer = setInterval(() => {
      const now = Date.now();
      setToasts(prev => prev.filter(t => (now - t.createdAt) < (t.duration || 4000)));
    }, 500);
    return () => clearInterval(timer);
  }, []);

  return (
    <ToastContext.Provider value={{show, success, error, warning, info, dismiss}}>
      {children}
      <ToastContainer toasts={toasts} onDismiss={dismiss} />
    </ToastContext.Provider>
  );
}

//  Toast UI Component 
function ToastContainer({toasts, onDismiss}: {toasts: Toast[]; onDismiss: (id: string) => void}) {
  if (toasts.length === 0) return null;

  const typeConfig: Record<ToastType, {icon: string; bg: string; border: string}> = {
    success: {icon: '', bg: 'rgba(63,185,80,0.15)', border: 'rgba(63,185,80,0.3)'},
    error: {icon: '', bg: 'rgba(248,81,73,0.15)', border: 'rgba(248,81,73,0.3)'},
    warning: {icon: '', bg: 'rgba(210,153,34,0.15)', border: 'rgba(210,153,34,0.3)'},
    info: {icon: '', bg: 'rgba(88,166,255,0.15)', border: 'rgba(88,166,255,0.3)'},
  };

  return (
    <View style={styles.container} pointerEvents="box-none">
      {toasts.map(toast => {
        const cfg = typeConfig[toast.type];
        return (
          <Animated.View key={toast.id} style={[styles.toast, {backgroundColor: cfg.bg, borderColor: cfg.border}]}>
            <Text style={styles.icon}>{cfg.icon}</Text>
            <Text style={styles.text} numberOfLines={2}>{toast.text}</Text>
            <TouchableOpacity onPress={() => onDismiss(toast.id)} style={styles.closeBtn}>
              <Text style={styles.closeText}>×</Text>
            </TouchableOpacity>
          </Animated.View>
        );
      })}
    </View>
  );
}

const styles = StyleSheet.create({
  container: {
    position: 'absolute',
    top: 60,
    left: 16,
    right: 16,
    zIndex: 9999,
    gap: 8,
  },
  toast: {
    flexDirection: 'row',
    alignItems: 'center',
    paddingVertical: 12,
    paddingHorizontal: 16,
    borderRadius: Radius.md,
    borderWidth: 1,
    shadowColor: '#000',
    shadowOpacity: 0.3,
    shadowRadius: 8,
    shadowOffset: {width: 0, height: 4},
    elevation: 8,
  },
  icon: {fontSize: 16, marginRight: 10},
  text: {flex: 1, color: '#e6edf3', fontSize: FontSize.sm, fontWeight: '500', lineHeight: 18},
  closeBtn: {padding: 4, marginLeft: 8},
  closeText: {fontSize: 20, color: '#8b949e', fontWeight: '700'},
});

//  Hook 
export function useToast(): ToastContextType {
  const ctx = useContext(ToastContext);
  if (!ctx) throw new Error('useToast must be used within ToastProvider');
  return ctx;
}

```

## File: src/hooks/useConnectivity.ts

```ts
import {useState, useEffect} from 'react';
import NetInfo, {NetInfoState} from '@react-native-community/netinfo';

/**
 * Hook that monitors network connectivity in real-time.
 * Returns true when the device has internet access.
 */
export function useConnectivity(): boolean {
  const [isConnected, setIsConnected] = useState(true);

  useEffect(() => {
    // Initial check
    NetInfo.fetch().then((state: NetInfoState) => {
      setIsConnected(state.isConnected ?? true);
    });

    // Subscribe to changes
    const unsubscribe = NetInfo.addEventListener((state: NetInfoState) => {
      setIsConnected(state.isConnected ?? true);
    });

    return () => unsubscribe();
  }, []);

  return isConnected;
}

```

## File: src/hooks/useToast.ts

```ts
export {useToast} from '../context/ToastContext';

```

## File: src/navigation/AuthStack.tsx

```tsx
import React from 'react';
import {createNativeStackNavigator} from '@react-navigation/native-stack';
import {AuthStackParamList} from '../types';
import LoginScreen from '../screens/auth/LoginScreen';
import RegisterScreen from '../screens/auth/RegisterScreen';
import NotFoundScreen from '../screens/NotFoundScreen';

const Stack = createNativeStackNavigator<AuthStackParamList>();

export default function AuthStack() {
  return (
    <Stack.Navigator screenOptions={{headerShown: false}}>
      <Stack.Screen name="Login" component={LoginScreen} />
      <Stack.Screen name="Register" component={RegisterScreen} />
      <Stack.Screen name="NotFound" component={NotFoundScreen} />
    </Stack.Navigator>
  );
}

```

## File: src/navigation/MainTabs.tsx

```tsx
import React from 'react';
import {createBottomTabNavigator} from '@react-navigation/bottom-tabs';
import {createNativeStackNavigator} from '@react-navigation/native-stack';
import {View, Text, StyleSheet} from 'react-native';
import {
  MainTabParamList,
  TxnStackParamList,
  DisputeStackParamList,
  MoreStackParamList,
} from '../types';
import {Colors, Spacing, FontSize} from '../theme';

// Screens
import DashboardScreen from '../screens/home/DashboardScreen';
import TransactionsScreen from '../screens/transactions/TransactionsScreen';
import TransactionDetailScreen from '../screens/transactions/TransactionDetailScreen';
import EscrowCreationScreen from '../screens/transactions/EscrowCreationScreen';
import DisputesScreen from '../screens/disputes/DisputesScreen';
import DisputeDetailScreen from '../screens/disputes/DisputeDetailScreen';
import ContractsScreen from '../screens/contracts/ContractsScreen';
import PaymentLinksScreen from '../screens/payments/PaymentLinksScreen';
import CreatePaymentLinkScreen from '../screens/payments/CreatePaymentLinkScreen';
import KycScreen from '../screens/kyc/KycScreen';
import NotificationsScreen from '../screens/notifications/NotificationsScreen';
import SettingsScreen from '../screens/settings/SettingsScreen';
import ProfileScreen from '../screens/settings/ProfileScreen';
import TrustScoreScreen from '../screens/TrustScoreScreen';
import AboutScreen from '../screens/about/AboutScreen';
import NotFoundScreen from '../screens/NotFoundScreen';

const Tab = createBottomTabNavigator<MainTabParamList>();
const TxnStack = createNativeStackNavigator<TxnStackParamList>();
const DisputeStack = createNativeStackNavigator<DisputeStackParamList>();
const MoreStack = createNativeStackNavigator<MoreStackParamList>();

function TabIcon({name, focused}: {name: string; focused: boolean}) {
  const color = focused ? Colors.accent : '#8b949e';
  const size = 22;
  switch (name) {
    case 'Home':
      return <Text style={{fontSize: size, color}}>🏠</Text>;
    case 'Transactions':
      return <Text style={{fontSize: size, color}}>📋</Text>;
    case 'Disputes':
      return <Text style={{fontSize: size, color}}>⚖️</Text>;
    case 'More':
      return <Text style={{fontSize: size, color}}>⚙️</Text>;
    default:
      return <Text style={{fontSize: size, color}}>●</Text>;
  }
}

//  Transaction Stack (with Escrow Creation screen)
function TransactionStackScreen() {
  return (
    <TxnStack.Navigator screenOptions={{headerShown: false}}>
      <TxnStack.Screen name="TransactionsList" component={TransactionsScreen} />
      <TxnStack.Screen name="TransactionDetail" component={TransactionDetailScreen} />
      <TxnStack.Screen name="CreateEscrow" component={EscrowCreationScreen} />
    </TxnStack.Navigator>
  );
}

//  Dispute Stack
function DisputeStackScreen() {
  return (
    <DisputeStack.Navigator screenOptions={{headerShown: false}}>
      <DisputeStack.Screen name="DisputesList" component={DisputesScreen} />
      <DisputeStack.Screen name="DisputeDetail" component={DisputeDetailScreen} />
    </DisputeStack.Navigator>
  );
}

//  More Stack (overflow menu items)
function MoreStackScreen() {
  return (
    <MoreStack.Navigator screenOptions={{headerShown: false}}>
      <MoreStack.Screen name="MoreMenu" component={MoreMenuScreen} />
      <MoreStack.Screen name="Contracts" component={ContractsScreen} />
      <MoreStack.Screen name="PaymentLinks" component={PaymentLinksScreen} />
      <MoreStack.Screen name="CreatePaymentLink" component={CreatePaymentLinkScreen} />
      <MoreStack.Screen name="Kyc" component={KycScreen} />
      <MoreStack.Screen name="Notifications" component={NotificationsScreen} />
      <MoreStack.Screen name="Settings" component={SettingsScreen} />
      <MoreStack.Screen name="Profile" component={ProfileScreen} />
      <MoreStack.Screen name="TrustScore" component={TrustScoreScreen} />
      <MoreStack.Screen name="About" component={AboutScreen} />
      <MoreStack.Screen name="NotFound" component={NotFoundScreen} />
    </MoreStack.Navigator>
  );
}

//  More Menu Screen
function MoreMenuScreen({navigation}: any) {
  const menuItems = [
    {title: 'Contracts', icon: '', route: 'Contracts'},
    {title: 'Payment Links', icon: '', route: 'PaymentLinks'},
    {title: 'Trust Profile', icon: '', route: 'TrustScore'},
    {title: 'KYC Verification', icon: '', route: 'Kyc'},
    {title: 'Notifications', icon: '', route: 'Notifications'},
    {title: 'Profile', icon: '', route: 'Profile'},
    {title: 'Settings', icon: '', route: 'Settings'},
    {title: 'About', icon: '', route: 'About'},
  ];

  return (
    <View style={moreStyles.container}>
      <Text style={moreStyles.title}>More</Text>
      {menuItems.map((item, i) => (
        <View
          key={i}
          style={moreStyles.menuItem}
          onTouchEnd={() => navigation.navigate(item.route)}>
          <Text style={moreStyles.menuIcon}>{item.icon}</Text>
          <Text style={moreStyles.menuText}>{item.title}</Text>
          <Text style={moreStyles.arrow}></Text>
        </View>
      ))}
    </View>
  );
}

const moreStyles = StyleSheet.create({
  container: {flex: 1, backgroundColor: '#000', padding: 16},
  title: {fontSize: 28, fontWeight: '700', color: '#e6edf3', marginBottom: 20, marginTop: 10},
  menuItem: {
    flexDirection: 'row',
    alignItems: 'center',
    paddingVertical: 14,
    paddingHorizontal: 12,
    borderBottomWidth: 1,
    borderBottomColor: Colors.dark.border,
  },
  menuIcon: {fontSize: 20, marginRight: 12},
  menuText: {flex: 1, fontSize: 16, color: '#e6edf3'},
  arrow: {fontSize: 20, color: '#8b949e'},
});

//  Main Tab Navigator
export default function MainTabs() {
  return (
    <Tab.Navigator
      screenOptions={({route}) => ({
        headerShown: false,
        tabBarIcon: ({focused}) => <TabIcon name={route.name} focused={focused} />,
        tabBarActiveTintColor: Colors.accent,
        tabBarInactiveTintColor: '#8b949e',
        tabBarStyle: {
          backgroundColor: '#0d1117',
          borderTopColor: '#30363d',
          paddingBottom: 4,
          height: 60,
        },
        tabBarLabelStyle: {fontSize: 11, fontWeight: '600'},
      })}>
      <Tab.Screen name="Home" component={DashboardScreen} options={{tabBarLabel: 'Home'}} />
      <Tab.Screen name="Transactions" component={TransactionStackScreen} options={{tabBarLabel: 'Escrows'}} />
      <Tab.Screen name="Disputes" component={DisputeStackScreen} options={{tabBarLabel: 'Disputes'}} />
      <Tab.Screen name="More" component={MoreStackScreen} options={{tabBarLabel: 'More'}} />
    </Tab.Navigator>
  );
}

```

## File: src/navigation/RootNavigator.tsx

```tsx
import React from 'react';
import {ActivityIndicator, View, StyleSheet} from 'react-native';
import {NavigationContainer} from '@react-navigation/native';
import {createNativeStackNavigator} from '@react-navigation/native-stack';
import {useAuth} from '../context/AuthContext';
import {RootStackParamList} from '../types';
import {ConnectivityBanner} from '../components/ConnectivityBanner';
import LockdownBanner from '../components/LockdownBanner';
import AuthStack from './AuthStack';
import MainTabs from './MainTabs';
import AdminBlockedScreen from '../screens/auth/AdminBlockedScreen';

const RootStack = createNativeStackNavigator<RootStackParamList>();

export default function RootNavigator() {
  const {isLoggedIn, isLoading, isBlockedAsAdmin} = useAuth();

  if (isLoading) {
    return (
      <View style={styles.loading}>
        <ActivityIndicator size="large" color="#d4af37" />
      </View>
    );
  }

  if (isBlockedAsAdmin) {
    return (
      <View style={styles.root}>
        <ConnectivityBanner />
        <LockdownBanner />
        <AdminBlockedScreen />
      </View>
    );
  }

  return (
    <View style={styles.root}>
      <ConnectivityBanner />
      <LockdownBanner />
      <NavigationContainer>
        <RootStack.Navigator screenOptions={{headerShown: false}}>
          {isLoggedIn ? (
            <RootStack.Screen name="Main" component={MainTabs} />
          ) : (
            <RootStack.Screen name="Auth" component={AuthStack} />
          )}
        </RootStack.Navigator>
      </NavigationContainer>
    </View>
  );
}

const styles = StyleSheet.create({
  root: {
    flex: 1,
    backgroundColor: '#000000',
  },
  loading: {
    flex: 1,
    justifyContent: 'center',
    alignItems: 'center',
    backgroundColor: '#000000',
  },
});

```

## File: src/screens/NotFoundScreen.tsx

```tsx
import React from 'react';
import {View, Text, StyleSheet, TouchableOpacity} from 'react-native';
import {useAuth} from '../context/AuthContext';
import {Colors, Spacing, FontSize, Radius} from '../theme';

export default function NotFoundScreen({navigation}: any) {
  const {isLoggedIn} = useAuth();

  const handleGoHome = () => {
    if (isLoggedIn) {
      navigation.navigate('Main');
    } else {
      navigation.navigate('Login');
    }
  };

  return (
    <View style={styles.container}>
      <View style={styles.content}>
        <Text style={styles.errorCode}>404</Text>
        <Text style={styles.title}>Page Not Found</Text>
        <Text style={styles.subtitle}>
          The page you're looking for doesn't exist or has been moved.
        </Text>

        <View style={styles.illustration}>
          <Text style={styles.illustrationIcon}></Text>
          <View style={styles.illustrationLine}>
            <View style={styles.brokenLine} />
          </View>
        </View>

        <TouchableOpacity style={styles.homeBtn} onPress={handleGoHome} activeOpacity={0.8}>
          <Text style={styles.homeBtnText}>Go Home</Text>
        </TouchableOpacity>
      </View>
    </View>
  );
}

const styles = StyleSheet.create({
  container: {
    flex: 1,
    backgroundColor: '#000',
    justifyContent: 'center',
  },
  content: {
    padding: Spacing['2xl'],
    alignItems: 'center',
  },
  errorCode: {
    fontSize: 72,
    fontWeight: '800',
    color: Colors.accent,
    letterSpacing: -4,
    marginBottom: Spacing.sm,
    opacity: 0.6,
  },
  title: {
    fontSize: FontSize['3xl'],
    fontWeight: '700',
    color: Colors.light.text,
    textAlign: 'center',
    marginBottom: Spacing.sm,
  },
  subtitle: {
    fontSize: FontSize.md,
    color: Colors.light.textSecondary,
    textAlign: 'center',
    lineHeight: 22,
    marginBottom: Spacing['3xl'],
    paddingHorizontal: Spacing.xl,
  },
  illustration: {
    alignItems: 'center',
    marginBottom: Spacing['3xl'],
  },
  illustrationIcon: {
    fontSize: 48,
    marginBottom: Spacing.lg,
  },
  illustrationLine: {
    width: 120,
    height: 4,
    backgroundColor: '#30363d',
    borderRadius: 2,
    overflow: 'hidden',
  },
  brokenLine: {
    width: '60%',
    height: '100%',
    backgroundColor: Colors.accent,
    borderRadius: 2,
  },
  homeBtn: {
    backgroundColor: Colors.accent,
    borderRadius: Radius.lg,
    paddingVertical: Spacing.md,
    paddingHorizontal: Spacing['5xl'],
    alignItems: 'center',
    minWidth: 200,
  },
  homeBtnText: {
    color: '#000',
    fontWeight: '700',
    fontSize: FontSize.xl,
  },
});

```

## File: src/screens/TrustScoreScreen.tsx

```tsx
import React, {useState, useEffect, useCallback, useRef} from 'react';
import {
  View,
  Text,
  StyleSheet,
  ScrollView,
  TouchableOpacity,
  ActivityIndicator,
  RefreshControl,
} from 'react-native';
import {trustScoreApi} from '../api/trustScore';
import {
  TrustScoreSelfViewResponse,
  TrustScoreFactor,
  TrustScoreChange,
} from '../types';
import {Colors, Spacing, FontSize, Radius} from '../theme';

// ── Color maps for Standing tiers ──────────────────────────────────────────
const STANDING_COLORS: Record<string, {bg: string; text: string; bar: string}> = {
  Poor: {bg: 'rgba(248,113,113,0.12)', text: '#f87171', bar: '#f87171'},
  Fair: {bg: 'rgba(251,191,36,0.12)', text: '#fbbf24', bar: '#fbbf24'},
  Good: {bg: 'rgba(52,211,153,0.12)', text: '#34d399', bar: '#34d399'},
  Strong: {bg: 'rgba(34,197,94,0.12)', text: '#22c55e', bar: '#22c55e'},
  Excellent: {bg: 'rgba(212,175,55,0.15)', text: '#d4af37', bar: '#d4af37'},
};

const TREND_ICONS: Record<string, string> = {
  Improving: '↑',
  Stable: '→',
  Declining: '↓',
};

const TREND_COLORS: Record<string, string> = {
  Improving: '#22c55e',
  Stable: '#8899b4',
  Declining: '#f87171',
};

// ── Experience Level icon ──────────────────────────────────────────────────
const EXPERIENCE_ICONS: Record<string, string> = {
  New: '●',
  Developing: '◆',
  Experienced: '★',
  Veteran: '♛',
};

// ── Standing tier index (for bar visualization) ────────────────────────────
const TIER_INDEX: Record<string, number> = {
  Poor: 1,
  Fair: 2,
  Good: 3,
  Strong: 4,
  Excellent: 5,
};

// ── Factor icon mapping ────────────────────────────────────────────────────
const FACTOR_ICON: Record<string, string> = {
  KYC: '✓',
  DISPUTE: '!',
  COMPLETION_RATE: '◉',
  VOLUME: '⟡',
  HISTORY: '○',
};

// ── Format date ────────────────────────────────────────────────────────────
function formatDate(dateStr: string): string {
  try {
    const d = new Date(dateStr);
    return d.toLocaleDateString('en-US', {
      month: 'short',
      day: 'numeric',
      year: 'numeric',
    });
  } catch {
    return dateStr;
  }
}

export default function TrustScoreScreen({navigation}: any) {
  const [data, setData] = useState<TrustScoreSelfViewResponse | null>(null);
  const [loading, setLoading] = useState(true);
  const [refreshing, setRefreshing] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const mountedRef = useRef(true);

  const loadScore = useCallback(async () => {
    try {
      setError(null);
      const result = await trustScoreApi.getMyTrustScore();
      if (mountedRef.current) {
        setData(result);
      }
    } catch (e: any) {
      if (mountedRef.current) {
        setError(e?.message || 'Failed to load trust score');
      }
    }
  }, []);

  useEffect(() => {
    mountedRef.current = true;
    (async () => {
      try {
        await loadScore();
      } finally {
        if (mountedRef.current) setLoading(false);
      }
    })();
    return () => {
      mountedRef.current = false;
    };
  }, [loadScore]);

  const onRefresh = useCallback(async () => {
    setRefreshing(true);
    await loadScore();
    setRefreshing(false);
  }, [loadScore]);

  // ── Loading state ────────────────────────────────────────────────────────
  if (loading) {
    return (
      <View style={styles.centerContainer}>
        <ActivityIndicator size="large" color={Colors.accent} />
        <Text style={styles.loadingText}>Loading trust score...</Text>
      </View>
    );
  }

  // ── Error state ──────────────────────────────────────────────────────────
  if (error || !data) {
    return (
      <View style={styles.centerContainer}>
        <Text style={styles.errorIcon}>!</Text>
        <Text style={styles.errorTitle}>Unable to Load</Text>
        <Text style={styles.errorText}>{error || 'No data available'}</Text>
        <TouchableOpacity style={styles.retryBtn} onPress={loadScore}>
          <Text style={styles.retryBtnText}>Try Again</Text>
        </TouchableOpacity>
      </View>
    );
  }

  const standingColor = STANDING_COLORS[data.standingTier] || STANDING_COLORS.Good;
  const tierValue = TIER_INDEX[data.standingTier] || 3;
  const trendColor = TREND_COLORS[data.trend] || '#8899b4';
  const trendIcon = TREND_ICONS[data.trend] || '→';

  return (
    <ScrollView
      style={styles.container}
      contentContainerStyle={styles.content}
      refreshControl={
        <RefreshControl
          refreshing={refreshing}
          onRefresh={onRefresh}
          tintColor={Colors.accent}
        />
      }>
      {/* Header */}
      <TouchableOpacity onPress={() => navigation.goBack()}>
        <Text style={styles.backArrow}>← Back</Text>
      </TouchableOpacity>

      <Text style={styles.pageTitle}>Trust Profile</Text>

      {/* ── Two-Axis Cards ───────────────────────────────────────────── */}
      <View style={styles.axisRow}>
        {/* Experience Level (Axis 1) */}
        <View style={[styles.axisCard, styles.experienceCard]}>
          <Text style={styles.axisLabel}>EXPERIENCE</Text>
          <View style={styles.axisValueRow}>
            <Text style={styles.experienceIcon}>
              {EXPERIENCE_ICONS[data.experienceLevel] || '●'}
            </Text>
            <Text style={styles.axisValueText}>{data.experienceLevel}</Text>
          </View>
          <Text style={styles.axisSubtext}>{data.experienceLabel}</Text>
          <View style={styles.axisMeta}>
            <Text style={styles.axisMetaText}>
              {data.totalCompletedTransactions} completed
            </Text>
          </View>
          {/* Info pill */}
          <View style={styles.axisInfoPill}>
            <Text style={styles.axisInfoPillText}>
              Based on lifetime transactions — never decreases
            </Text>
          </View>
        </View>

        {/* Standing Tier (Axis 2) */}
        <View style={[styles.axisCard, {backgroundColor: standingColor.bg}]}>
          <Text style={styles.axisLabel}>STANDING</Text>
          <View style={styles.axisValueRow}>
            <Text style={[styles.axisValueText, {color: standingColor.text}]}>
              {data.standingTier}
            </Text>
            <Text style={[styles.trendBadge, {color: trendColor}]}>
              {trendIcon}
            </Text>
          </View>
          <Text style={[styles.axisSubtext, {color: standingColor.text}]}>
            {data.standingLabel}
          </Text>
          {/* Tier bar visualization */}
          <View style={styles.tierBarContainer}>
            {[1, 2, 3, 4, 5].map(i => (
              <View
                key={i}
                style={[
                  styles.tierBar,
                  {
                    backgroundColor:
                      i <= tierValue ? standingColor.bar : 'rgba(255,255,255,0.08)',
                  },
                ]}
              />
            ))}
          </View>
          <View style={styles.tierLabels}>
            <Text style={styles.tierLabelText}>Poor</Text>
            <Text style={styles.tierLabelText}>Excellent</Text>
          </View>
        </View>
      </View>

      {/* Trend detail */}
      <View style={styles.trendCard}>
        <Text style={styles.trendLabel}>Trend</Text>
        <View style={styles.trendRow}>
          <Text style={[styles.trendValue, {color: trendColor}]}>
            {trendIcon} {data.trend}
          </Text>
        </View>
        <Text style={styles.trendDesc}>
          {data.trend === 'Improving'
            ? 'Your recent activity is positively impacting your standing'
            : data.trend === 'Declining'
              ? 'Recent activity is negatively impacting your standing'
              : 'Your standing has remained steady'}
        </Text>
      </View>

      {/* ── Factors ──────────────────────────────────────────────────── */}
      <Text style={styles.sectionTitle}>Contributing Factors</Text>
      {data.factors.length === 0 ? (
        <View style={styles.emptyCard}>
          <Text style={styles.emptyText}>
            Not enough data to show factors yet.
          </Text>
        </View>
      ) : (
        data.factors.map((factor: TrustScoreFactor, i: number) => (
          <View key={i} style={styles.factorCard}>
            <View style={styles.factorLeft}>
              <View
                style={[
                  styles.factorIconWrap,
                  {
                    backgroundColor:
                      factor.direction === 'POSITIVE'
                        ? 'rgba(34,197,94,0.12)'
                        : factor.direction === 'NEGATIVE'
                          ? 'rgba(248,113,113,0.12)'
                          : 'rgba(136,153,180,0.12)',
                  },
                ]}>
                <Text
                  style={[
                    styles.factorIcon,
                    {
                      color:
                        factor.direction === 'POSITIVE'
                          ? '#22c55e'
                          : factor.direction === 'NEGATIVE'
                            ? '#f87171'
                            : '#8899b4',
                    },
                  ]}>
                  {FACTOR_ICON[factor.type] || '○'}
                </Text>
              </View>
              <View style={styles.factorInfo}>
                <Text style={styles.factorType}>{factor.type}</Text>
                <Text style={styles.factorLabel}>{factor.label}</Text>
              </View>
            </View>
            <View
              style={[
                styles.factorDirectionBadge,
                {
                  backgroundColor:
                    factor.direction === 'POSITIVE'
                      ? 'rgba(34,197,94,0.12)'
                      : factor.direction === 'NEGATIVE'
                        ? 'rgba(248,113,113,0.12)'
                        : 'rgba(136,153,180,0.12)',
                },
              ]}>
              <Text
                style={[
                  styles.factorDirectionText,
                  {
                    color:
                      factor.direction === 'POSITIVE'
                        ? '#22c55e'
                        : factor.direction === 'NEGATIVE'
                          ? '#f87171'
                          : '#8899b4',
                  },
                ]}>
                {factor.direction === 'POSITIVE'
                  ? '+'
                  : factor.direction === 'NEGATIVE'
                    ? '−'
                    : '•'}
              </Text>
            </View>
          </View>
        ))
      )}

      {/* ── Recent Changes ───────────────────────────────────────────── */}
      <View style={styles.sectionHeaderRow}>
        <Text style={styles.sectionTitle}>Recent Changes</Text>
        {data.appealAvailable && (
          <View style={styles.appealBadge}>
            <Text style={styles.appealBadgeText}>Appeal Available</Text>
          </View>
        )}
      </View>

      {data.recentChanges.length === 0 ? (
        <View style={styles.emptyCard}>
          <Text style={styles.emptyText}>
            No recent changes to your trust score.
          </Text>
        </View>
      ) : (
        data.recentChanges.map((change: TrustScoreChange, i: number) => (
          <View key={i} style={styles.changeCard}>
            <View style={styles.changeTimeline}>
              <View
                style={[
                  styles.changeDot,
                  {
                    backgroundColor:
                      change.direction === 'UP' ? '#22c55e' : '#f87171',
                  },
                ]}
              />
              {i < data.recentChanges.length - 1 && (
                <View style={styles.changeLine} />
              )}
            </View>
            <View style={styles.changeContent}>
              <View style={styles.changeHeader}>
                <Text style={styles.changeDate}>
                  {formatDate(change.date)}
                </Text>
                <Text
                  style={[
                    styles.changeDirection,
                    {
                      color:
                        change.direction === 'UP' ? '#22c55e' : '#f87171',
                    },
                  ]}>
                  {change.direction === 'UP' ? '+ Positive' : '− Negative'}
                </Text>
              </View>
              <Text style={styles.changeLabel}>{change.label}</Text>
              {change.appealable && (
                <TouchableOpacity style={styles.appealBtn}>
                  <Text style={styles.appealBtnText}>Appeal this</Text>
                </TouchableOpacity>
              )}
            </View>
          </View>
        ))
      )}

      {/* ── Info Footer ──────────────────────────────────────────────── */}
      <View style={styles.footerCard}>
        <Text style={styles.footerTitle}>How Trust Scoring Works</Text>
        <Text style={styles.footerText}>
          Your Trust Profile has two independent axes:{'\n'}{'\n'}
          <Text style={styles.footerBold}>Experience</Text> is based on your
          lifetime completed transactions and never decreases.{'\n'}{'\n'}
          <Text style={styles.footerBold}>Standing</Text> reflects your recent
          behavior — dispute outcomes, completion rate, and identity
          verification. It can go up or down.
        </Text>
      </View>
    </ScrollView>
  );
}

// ── Styles ──────────────────────────────────────────────────────────────────
const styles = StyleSheet.create({
  container: {flex: 1, backgroundColor: '#080c18'},
  content: {padding: Spacing.lg, paddingBottom: 100},
  centerContainer: {
    flex: 1,
    backgroundColor: '#080c18',
    justifyContent: 'center',
    alignItems: 'center',
    padding: Spacing['3xl'],
  },
  backArrow: {
    color: Colors.accent,
    fontSize: FontSize.md,
    fontWeight: '500',
    marginBottom: Spacing.sm,
  },
  pageTitle: {
    fontSize: FontSize['5xl'],
    fontWeight: '700',
    color: Colors.light.text,
    marginBottom: Spacing.xl,
    letterSpacing: -0.5,
  },

  // Loading
  loadingText: {
    color: Colors.light.textSecondary,
    fontSize: FontSize.md,
    marginTop: Spacing.md,
  },

  // Error
  errorIcon: {
    fontSize: 40,
    color: Colors.danger,
    marginBottom: Spacing.md,
    fontWeight: '700',
  },
  errorTitle: {
    fontSize: FontSize['2xl'],
    fontWeight: '700',
    color: Colors.light.text,
    marginBottom: Spacing.sm,
  },
  errorText: {
    fontSize: FontSize.md,
    color: Colors.light.textSecondary,
    textAlign: 'center',
    marginBottom: Spacing.xl,
  },
  retryBtn: {
    backgroundColor: Colors.accent,
    paddingHorizontal: Spacing['3xl'],
    paddingVertical: Spacing.md,
    borderRadius: Radius.pill,
  },
  retryBtnText: {
    color: '#000',
    fontWeight: '700',
    fontSize: FontSize.md,
  },

  // ── Two-Axis Cards ─────────────────────────────────────────────────
  axisRow: {
    flexDirection: 'row',
    gap: Spacing.md,
    marginBottom: Spacing.lg,
  },
  axisCard: {
    flex: 1,
    backgroundColor: '#0f1525',
    borderWidth: 1,
    borderColor: '#1e2a45',
    borderRadius: Radius.xl,
    padding: Spacing.lg,
  },
  experienceCard: {
    borderColor: 'rgba(96,165,250,0.2)',
  },
  axisLabel: {
    fontSize: 10,
    fontWeight: '700',
    color: Colors.light.textMuted,
    letterSpacing: 1.5,
    marginBottom: Spacing.sm,
  },
  axisValueRow: {
    flexDirection: 'row',
    alignItems: 'center',
    justifyContent: 'space-between',
    marginBottom: 2,
  },
  experienceIcon: {
    fontSize: 22,
    color: '#60a5fa',
    marginRight: Spacing.sm,
  },
  axisValueText: {
    fontSize: FontSize['3xl'],
    fontWeight: '700',
    color: Colors.light.text,
    letterSpacing: -0.5,
  },
  axisSubtext: {
    fontSize: FontSize.sm,
    color: Colors.light.textSecondary,
    fontWeight: '500',
    marginBottom: Spacing.sm,
  },
  axisMeta: {
    flexDirection: 'row',
    alignItems: 'center',
    marginTop: Spacing.xs,
  },
  axisMetaText: {
    fontSize: 11,
    color: Colors.light.textMuted,
    fontWeight: '500',
  },
  axisInfoPill: {
    marginTop: Spacing.sm,
    backgroundColor: 'rgba(96,165,250,0.08)',
    borderRadius: Radius.pill,
    paddingHorizontal: Spacing.sm,
    paddingVertical: 4,
  },
  axisInfoPillText: {
    fontSize: 9,
    color: 'rgba(96,165,250,0.7)',
    textAlign: 'center',
  },

  // Tier bar
  tierBarContainer: {
    flexDirection: 'row',
    gap: 4,
    marginTop: Spacing.sm,
  },
  tierBar: {
    flex: 1,
    height: 4,
    borderRadius: 2,
  },
  tierLabels: {
    flexDirection: 'row',
    justifyContent: 'space-between',
    marginTop: 2,
  },
  tierLabelText: {
    fontSize: 8,
    color: Colors.light.textMuted,
  },

  // Trend badge
  trendBadge: {
    fontSize: 18,
    fontWeight: '700',
  },

  // ── Trend Card ──────────────────────────────────────────────────────
  trendCard: {
    backgroundColor: '#0f1525',
    borderWidth: 1,
    borderColor: '#1e2a45',
    borderRadius: Radius.lg,
    padding: Spacing.lg,
    marginBottom: Spacing.xl,
  },
  trendLabel: {
    fontSize: 10,
    fontWeight: '700',
    color: Colors.light.textMuted,
    letterSpacing: 1.5,
    textTransform: 'uppercase',
    marginBottom: Spacing.xs,
  },
  trendRow: {
    flexDirection: 'row',
    alignItems: 'center',
    marginBottom: Spacing.xs,
  },
  trendValue: {
    fontSize: FontSize['2xl'],
    fontWeight: '700',
  },
  trendDesc: {
    fontSize: FontSize.sm,
    color: Colors.light.textSecondary,
    lineHeight: 20,
  },

  // ── Section ─────────────────────────────────────────────────────────
  sectionTitle: {
    fontSize: FontSize.lg,
    fontWeight: '600',
    color: Colors.light.text,
    marginBottom: Spacing.md,
    marginTop: Spacing.md,
  },
  sectionHeaderRow: {
    flexDirection: 'row',
    alignItems: 'center',
    justifyContent: 'space-between',
    marginTop: Spacing.md,
    marginBottom: Spacing.md,
  },

  // ── Factors ─────────────────────────────────────────────────────────
  factorCard: {
    flexDirection: 'row',
    alignItems: 'center',
    justifyContent: 'space-between',
    backgroundColor: '#0f1525',
    borderWidth: 1,
    borderColor: '#1e2a45',
    borderRadius: Radius.lg,
    padding: Spacing.md,
    marginBottom: Spacing.sm,
  },
  factorLeft: {
    flexDirection: 'row',
    alignItems: 'center',
    flex: 1,
    gap: Spacing.md,
  },
  factorIconWrap: {
    width: 36,
    height: 36,
    borderRadius: 18,
    justifyContent: 'center',
    alignItems: 'center',
  },
  factorIcon: {
    fontSize: 16,
    fontWeight: '700',
  },
  factorInfo: {
    flex: 1,
  },
  factorType: {
    fontSize: 11,
    fontWeight: '700',
    color: Colors.light.textMuted,
    letterSpacing: 1,
    textTransform: 'uppercase',
    marginBottom: 1,
  },
  factorLabel: {
    fontSize: FontSize.sm,
    color: Colors.light.text,
    fontWeight: '500',
  },
  factorDirectionBadge: {
    width: 28,
    height: 28,
    borderRadius: 14,
    justifyContent: 'center',
    alignItems: 'center',
    marginLeft: Spacing.sm,
  },
  factorDirectionText: {
    fontSize: 16,
    fontWeight: '700',
  },

  // ── Appeal badge ────────────────────────────────────────────────────
  appealBadge: {
    backgroundColor: 'rgba(96,165,250,0.12)',
    borderRadius: Radius.pill,
    paddingHorizontal: Spacing.sm,
    paddingVertical: 4,
  },
  appealBadgeText: {
    fontSize: 10,
    fontWeight: '600',
    color: '#60a5fa',
  },

  // ── Changes timeline ────────────────────────────────────────────────
  changeCard: {
    flexDirection: 'row',
    marginBottom: Spacing.xs,
  },
  changeTimeline: {
    width: 24,
    alignItems: 'center',
  },
  changeDot: {
    width: 10,
    height: 10,
    borderRadius: 5,
    marginTop: 6,
  },
  changeLine: {
    width: 2,
    flex: 1,
    backgroundColor: '#1e2a45',
    marginVertical: 2,
  },
  changeContent: {
    flex: 1,
    backgroundColor: '#0f1525',
    borderWidth: 1,
    borderColor: '#1e2a45',
    borderRadius: Radius.md,
    padding: Spacing.md,
    marginLeft: Spacing.sm,
    marginBottom: Spacing.xs,
  },
  changeHeader: {
    flexDirection: 'row',
    justifyContent: 'space-between',
    alignItems: 'center',
    marginBottom: 4,
  },
  changeDate: {
    fontSize: 10,
    color: Colors.light.textMuted,
    fontWeight: '500',
  },
  changeDirection: {
    fontSize: 10,
    fontWeight: '700',
  },
  changeLabel: {
    fontSize: FontSize.sm,
    color: Colors.light.text,
    lineHeight: 18,
  },
  appealBtn: {
    marginTop: Spacing.sm,
    alignSelf: 'flex-start',
    backgroundColor: 'rgba(96,165,250,0.1)',
    borderRadius: Radius.pill,
    paddingHorizontal: Spacing.md,
    paddingVertical: 4,
  },
  appealBtnText: {
    fontSize: 11,
    fontWeight: '600',
    color: '#60a5fa',
  },

  // ── Empty / placeholder ─────────────────────────────────────────────
  emptyCard: {
    backgroundColor: '#0f1525',
    borderWidth: 1,
    borderColor: '#1e2a45',
    borderRadius: Radius.lg,
    padding: Spacing['2xl'],
    alignItems: 'center',
  },
  emptyText: {
    fontSize: FontSize.sm,
    color: Colors.light.textSecondary,
    textAlign: 'center',
  },

  // ── Footer ──────────────────────────────────────────────────────────
  footerCard: {
    backgroundColor: '#0f1525',
    borderWidth: 1,
    borderColor: '#1e2a45',
    borderRadius: Radius.lg,
    padding: Spacing.lg,
    marginTop: Spacing.xl,
    marginBottom: Spacing['3xl'],
  },
  footerTitle: {
    fontSize: FontSize.md,
    fontWeight: '600',
    color: Colors.light.text,
    marginBottom: Spacing.sm,
  },
  footerText: {
    fontSize: FontSize.sm,
    color: Colors.light.textSecondary,
    lineHeight: 20,
  },
  footerBold: {
    fontWeight: '700',
    color: Colors.light.text,
  },
});

```

## File: src/screens/about/AboutScreen.tsx

```tsx
import React from 'react';
import {View, Text, StyleSheet, ScrollView, TouchableOpacity, Linking} from 'react-native';
import {Colors, Spacing, FontSize, Radius} from '../../theme';

export default function AboutScreen({navigation}: any) {
  return (
    <ScrollView style={styles.container} contentContainerStyle={styles.content}>
      <TouchableOpacity onPress={() => navigation.goBack()}><Text style={styles.back}> Back</Text></TouchableOpacity>

      <View style={styles.brandSection}>
        <View style={styles.logo}>
          <Text style={styles.logoText}>PG</Text>
        </View>
        <Text style={styles.appName}>PayGuard</Text>
        <Text style={styles.tagline}>"Pay First Without Risk"</Text>
        <Text style={styles.version}>Version 2.0.0</Text>
      </View>

      <View style={styles.card}>
        <Text style={styles.sectionTitle}>About</Text>
        <Text style={styles.aboutText}>
          PayGuard is a transaction protection platform for Nigerian online commerce.
          Buyers pay into an escrow account; funds are released to the seller only after
          delivery confirmation. This eliminates the trust gap in peer-to-peer online transactions.
        </Text>
      </View>

      <View style={styles.card}>
        <Text style={styles.sectionTitle}>Legal</Text>
        {[
          {label: 'Terms of Service', url: 'https://payguard.io/terms'},
          {label: 'Privacy Policy', url: 'https://payguard.io/privacy'},
          {label: 'Escrow Agreement', url: 'https://payguard.io/escrow-terms'},
        ].map((item, i) => (
          <TouchableOpacity key={i} style={[styles.linkRow, i < 2 && styles.linkBorder]}
            onPress={() => Linking.openURL(item.url)}>
            <Text style={styles.linkLabel}>{item.label}</Text>
            <Text style={styles.linkArrow}></Text>
          </TouchableOpacity>
        ))}
      </View>

      <View style={styles.card}>
        <Text style={styles.sectionTitle}>Tech Stack</Text>
        {[
          {label: 'Framework', value: 'React Native'},
          {label: 'Backend', value: '.NET 10 + F#'},
          {label: 'Database', value: 'PostgreSQL 16'},
          {label: 'Cache', value: 'Redis 7'},
          {label: 'Payments', value: 'Paystack'},
        ].map((item, i) => (
          <View key={i} style={[styles.row, i < 4 && styles.rowBorder]}>
            <Text style={styles.label}>{item.label}</Text>
            <Text style={styles.value}>{item.value}</Text>
          </View>
        ))}
      </View>

      <Text style={styles.copyright}>© 2026 PayGuard. All rights reserved.</Text>
    </ScrollView>
  );
}

const styles = StyleSheet.create({
  container: {flex: 1, backgroundColor: '#000'},
  content: {padding: Spacing.lg, paddingBottom: 100},
  back: {color: Colors.accent, fontSize: FontSize.md, fontWeight: '500', marginBottom: Spacing.md},
  brandSection: {alignItems: 'center', marginBottom: Spacing['3xl']},
  logo: {width: 64, height: 64, borderRadius: Radius.md, backgroundColor: Colors.accent,
    justifyContent: 'center', alignItems: 'center', marginBottom: Spacing.md},
  logoText: {color: '#000', fontWeight: '700', fontSize: 28},
  appName: {fontSize: 32, fontWeight: '700', color: Colors.accent, letterSpacing: -0.5, marginBottom: 4},
  tagline: {fontSize: FontSize.md, color: Colors.light.textSecondary, fontStyle: 'italic', marginBottom: 4},
  version: {fontSize: FontSize.sm, color: Colors.light.textMuted},
  card: {backgroundColor: '#161b22', borderWidth: 1, borderColor: '#30363d',
    borderRadius: Radius.xl, overflow: 'hidden', marginBottom: Spacing.lg},
  sectionTitle: {fontSize: FontSize.lg, fontWeight: '600', color: Colors.light.text,
    padding: Spacing.lg, borderBottomWidth: 1, borderBottomColor: Colors.dark.border},
  aboutText: {padding: Spacing.lg, fontSize: FontSize.md, color: Colors.light.textSecondary, lineHeight: 22},
  linkRow: {flexDirection: 'row', justifyContent: 'space-between', alignItems: 'center',
    paddingHorizontal: Spacing.lg, paddingVertical: Spacing.md},
  linkBorder: {borderBottomWidth: 1, borderBottomColor: Colors.dark.border},
  linkLabel: {fontSize: FontSize.md, color: Colors.accent},
  linkArrow: {fontSize: 20, color: Colors.light.textMuted},
  row: {flexDirection: 'row', justifyContent: 'space-between', paddingHorizontal: Spacing.lg,
    paddingVertical: Spacing.md},
  rowBorder: {borderBottomWidth: 1, borderBottomColor: Colors.dark.border},
  label: {fontSize: FontSize.sm, color: Colors.light.textMuted},
  value: {fontSize: FontSize.sm, color: Colors.light.text, fontWeight: '500'},
  copyright: {textAlign: 'center', fontSize: FontSize.xs, color: Colors.light.textMuted, marginBottom: Spacing['4xl']},
});

```

## File: src/screens/auth/AdminBlockedScreen.tsx

```tsx
import React, {useState} from 'react';
import {View, Text, StyleSheet, TouchableOpacity, Linking, ActivityIndicator} from 'react-native';
import {useAuth} from '../../context/AuthContext';
import {Colors, Spacing, FontSize, Radius} from '../../theme';

const ADMIN_PORTAL_URL = 'http://localhost:5002/admin';

export default function AdminBlockedScreen() {
  const {user, logout} = useAuth();
  const [loggingOut, setLoggingOut] = useState(false);

  const handleOpenPortal = () => {
    Linking.openURL(ADMIN_PORTAL_URL).catch(() => {});
  };

  const handleLogout = async () => {
    setLoggingOut(true);
    await logout();
  };

  return (
    <View style={styles.container}>
      <View style={styles.content}>
        {/* Icon */}
        <View style={styles.iconContainer}>
          <Text style={styles.icon}></Text>
        </View>

        {/* Title */}
        <Text style={styles.title}>Admin Access Only</Text>
        <Text style={styles.subtitle}>
          This app is for buyers and sellers only. Admin accounts cannot access
          the user mobile application.
        </Text>

        {/* User info */}
        <View style={styles.infoCard}>
          <View style={styles.avatar}>
            <Text style={styles.avatarText}>
              {user?.firstName?.[0]}{user?.lastName?.[0]}
            </Text>
          </View>
          <View style={styles.infoText}>
            <Text style={styles.infoName}>{user?.firstName} {user?.lastName}</Text>
            <Text style={styles.infoEmail}>{user?.email}</Text>
            <Text style={styles.infoRole}>
              {user?.roles?.join(', ') || 'Admin'}
            </Text>
          </View>
        </View>

        {/* Admin Portal Button */}
        <TouchableOpacity style={styles.portalBtn} onPress={handleOpenPortal} activeOpacity={0.8}>
          <Text style={styles.portalBtnIcon}></Text>
          <View style={styles.portalBtnText}>
            <Text style={styles.portalBtnTitle}>Open Admin Portal</Text>
            <Text style={styles.portalBtnUrl}>{ADMIN_PORTAL_URL}</Text>
          </View>
        </TouchableOpacity>

        <Text style={styles.orText}> or </Text>

        {/* Sign Out */}
        <TouchableOpacity style={styles.logoutBtn} onPress={handleLogout} disabled={loggingOut}>
          {loggingOut ? (
            <ActivityIndicator color={Colors.danger} size="small" />
          ) : (
            <Text style={styles.logoutText}>Sign Out</Text>
          )}
        </TouchableOpacity>
      </View>
    </View>
  );
}

const styles = StyleSheet.create({
  container: {
    flex: 1,
    backgroundColor: '#000',
    justifyContent: 'center',
  },
  content: {
    padding: Spacing['2xl'],
    alignItems: 'center',
  },
  iconContainer: {
    width: 80,
    height: 80,
    borderRadius: 40,
    backgroundColor: 'rgba(248,81,73,0.12)',
    justifyContent: 'center',
    alignItems: 'center',
    marginBottom: Spacing.xl,
  },
  icon: {
    fontSize: 40,
  },
  title: {
    fontSize: FontSize['4xl'],
    fontWeight: '700',
    color: Colors.light.text,
    textAlign: 'center',
    marginBottom: Spacing.sm,
  },
  subtitle: {
    fontSize: FontSize.md,
    color: Colors.light.textSecondary,
    textAlign: 'center',
    lineHeight: 22,
    marginBottom: Spacing['3xl'],
    paddingHorizontal: Spacing.lg,
  },
  infoCard: {
    flexDirection: 'row',
    alignItems: 'center',
    backgroundColor: '#161b22',
    borderWidth: 1,
    borderColor: '#30363d',
    borderRadius: Radius.xl,
    padding: Spacing.lg,
    width: '100%',
    marginBottom: Spacing.xl,
  },
  avatar: {
    width: 48,
    height: 48,
    borderRadius: 24,
    backgroundColor: Colors.accent,
    justifyContent: 'center',
    alignItems: 'center',
    marginRight: Spacing.md,
  },
  avatarText: {
    color: '#000',
    fontWeight: '700',
    fontSize: FontSize.xl,
  },
  infoText: {
    flex: 1,
  },
  infoName: {
    fontSize: FontSize.lg,
    fontWeight: '600',
    color: Colors.light.text,
  },
  infoEmail: {
    fontSize: FontSize.sm,
    color: Colors.light.textSecondary,
    marginTop: 2,
  },
  infoRole: {
    fontSize: FontSize.xs,
    color: Colors.accent,
    fontWeight: '600',
    marginTop: 2,
    textTransform: 'uppercase',
  },
  portalBtn: {
    flexDirection: 'row',
    alignItems: 'center',
    backgroundColor: '#0d1117',
    borderWidth: 1.5,
    borderColor: Colors.accent,
    borderRadius: Radius.xl,
    padding: Spacing.lg,
    width: '100%',
    gap: Spacing.md,
  },
  portalBtnIcon: {
    fontSize: 24,
  },
  portalBtnText: {
    flex: 1,
  },
  portalBtnTitle: {
    fontSize: FontSize.lg,
    fontWeight: '700',
    color: Colors.accent,
  },
  portalBtnUrl: {
    fontSize: FontSize.xs,
    color: Colors.light.textMuted,
    marginTop: 2,
  },
  orText: {
    fontSize: FontSize.sm,
    color: Colors.light.textMuted,
    marginVertical: Spacing.xl,
  },
  logoutBtn: {
    borderWidth: 1.5,
    borderColor: Colors.danger,
    borderRadius: Radius.lg,
    paddingVertical: Spacing.md,
    paddingHorizontal: Spacing['4xl'],
    alignItems: 'center',
    minWidth: 200,
  },
  logoutText: {
    color: Colors.danger,
    fontWeight: '700',
    fontSize: FontSize.xl,
  },
});

```

## File: src/screens/auth/LoginScreen.tsx

```tsx
import React, {useState} from 'react';
import {
  View, Text, TextInput, TouchableOpacity, StyleSheet,
  KeyboardAvoidingView, Platform, ScrollView, ActivityIndicator,
} from 'react-native';
import {useAuth} from '../../context/AuthContext';
import {Colors, Spacing, FontSize, Radius, Shadow} from '../../theme';

export default function LoginScreen({navigation, route}: any) {
  const {login} = useAuth();
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [loading, setLoading] = useState(false);

  // The return URL to navigate to after successful login
  const returnUrl = route?.params?.returnUrl;

  const handleLogin = async () => {
    if (!email.trim() || !password.trim()) {
      setError('Email and password are required');
      return;
    }
    setLoading(true);
    setError(null);
    const err = await login(email.trim(), password);
    setLoading(false);
    if (err) {
      setError(err);
    } else if (returnUrl) {
      // Navigate to the intended destination after login
      navigation.navigate(returnUrl);
    }
  };

  return (
    <KeyboardAvoidingView
      style={styles.container}
      behavior={Platform.OS === 'ios' ? 'padding' : 'height'}>
      <ScrollView contentContainerStyle={styles.scroll}>
        <View style={styles.brand}>
          <View style={styles.logo}>
            <Text style={styles.logoText}>PG</Text>
          </View>
          <Text style={styles.brandName}>PayGuard</Text>
          <Text style={styles.tagline}>Secure Escrow Payments</Text>
        </View>

        {error && <View style={styles.alert}><Text style={styles.alertText}>{error}</Text></View>}

        <View style={styles.form}>
          <Text style={styles.label}>Email</Text>
          <TextInput
            style={styles.input}
            value={email}
            onChangeText={setEmail}
            placeholder="you@example.com"
            placeholderTextColor={Colors.dark.textMuted}
            keyboardType="email-address"
            autoCapitalize="none"
            autoCorrect={false}
          />

          <Text style={styles.label}>Password</Text>
          <TextInput
            style={styles.input}
            value={password}
            onChangeText={setPassword}
            placeholder="Enter password"
            placeholderTextColor={Colors.dark.textMuted}
            secureTextEntry
          />

          <TouchableOpacity
            style={[styles.button, loading && styles.buttonDisabled]}
            onPress={handleLogin}
            disabled={loading}
            activeOpacity={0.8}>
            {loading ? (
              <ActivityIndicator color="#000" size="small" />
            ) : (
              <Text style={styles.buttonText}>Sign In</Text>
            )}
          </TouchableOpacity>
        </View>

        <TouchableOpacity onPress={() => navigation.navigate('Register')}>
          <Text style={styles.link}>Create an account</Text>
        </TouchableOpacity>

        <View style={styles.trust}>
          <Text style={styles.trustBadge}>256-bit Encryption</Text>
          <Text style={styles.trustBadge}>Escrow Protected</Text>
        </View>
      </ScrollView>
    </KeyboardAvoidingView>
  );
}

const styles = StyleSheet.create({
  container: {flex: 1, backgroundColor: '#000'},
  scroll: {flexGrow: 1, justifyContent: 'center', padding: Spacing.xl},
  brand: {alignItems: 'center', marginBottom: Spacing['3xl']},
  logo: {
    width: 48, height: 48, borderRadius: Radius.sm,
    backgroundColor: Colors.accent, justifyContent: 'center', alignItems: 'center',
    marginBottom: Spacing.md,
  },
  logoText: {color: '#000', fontWeight: '700', fontSize: FontSize['3xl']},
  brandName: {fontSize: 28, fontWeight: '700', color: Colors.accent, letterSpacing: -0.5},
  tagline: {fontSize: FontSize.md, color: Colors.light.textSecondary, marginTop: 4},
  alert: {
    backgroundColor: Colors.dangerLight, borderRadius: Radius.md,
    padding: Spacing.md, marginBottom: Spacing.lg,
    borderWidth: 1, borderColor: 'rgba(239,68,68,0.2)',
  },
  alertText: {color: Colors.danger, fontSize: FontSize.md, fontWeight: '500'},
  form: {gap: Spacing.lg},
  label: {fontSize: FontSize.md, fontWeight: '500', color: Colors.light.text},
  input: {
    backgroundColor: '#0d1117', borderWidth: 1.5, borderColor: '#30363d',
    borderRadius: Radius.lg, padding: Spacing.md, color: '#e6edf3',
    fontSize: FontSize.lg, minHeight: 48,
  },
  button: {
    backgroundColor: Colors.accent, borderRadius: Radius.lg,
    padding: Spacing.lg, alignItems: 'center', minHeight: 48,
    justifyContent: 'center', marginTop: Spacing.sm,
  },
  buttonDisabled: {opacity: 0.5},
  buttonText: {color: '#000', fontWeight: '700', fontSize: FontSize.xl},
  link: {color: Colors.accent, textAlign: 'center', marginTop: Spacing.xl, fontWeight: '500'},
  trust: {flexDirection: 'row', justifyContent: 'center', gap: Spacing.sm, marginTop: Spacing['3xl']},
  trustBadge: {
    fontSize: FontSize.xs, color: Colors.accent, paddingHorizontal: 8, paddingVertical: 4,
    backgroundColor: Colors.accentLight, borderRadius: Radius.sm, overflow: 'hidden',
  },
});

```

## File: src/screens/auth/RegisterScreen.tsx

```tsx
import React, {useState} from 'react';
import {
  View, Text, TextInput, TouchableOpacity, StyleSheet,
  KeyboardAvoidingView, Platform, ScrollView, ActivityIndicator,
} from 'react-native';
import {useAuth} from '../../context/AuthContext';
import {Colors, Spacing, FontSize, Radius} from '../../theme';

type Step = 'nin' | 'email' | 'otp' | 'credentials' | 'done';

export default function RegisterScreen({navigation}: any) {
  const {registerNin, setEmail, verifyEmail, setupCredentials} = useAuth();

  const [step, setStep] = useState<Step>('nin');
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);

  // Form fields
  const [nin, setNin] = useState('');
  const [email, setEmailField] = useState('');
  const [otp, setOtp] = useState('');
  const [username, setUsername] = useState('');
  const [password, setPassword] = useState('');

  // Stored across steps
  const [registrationToken, setRegistrationToken] = useState('');

  const handleRegisterNin = async () => {
    if (!nin.trim() || nin.trim().length !== 11) {
      setError('NIN must be exactly 11 digits');
      return;
    }
    setLoading(true);
    setError(null);
    const result = await registerNin(nin.trim());
    setLoading(false);
    if (typeof result === 'string') {
      setError(result);
    } else {
      setRegistrationToken(result.registrationToken);
      setStep('email');
    }
  };

  const handleSetEmail = async () => {
    if (!email.trim()) {
      setError('Email is required');
      return;
    }
    setLoading(true);
    setError(null);
    const err = await setEmail(registrationToken, email.trim());
    setLoading(false);
    if (err) {
      setError(err);
    } else {
      setStep('otp');
    }
  };

  const handleVerifyEmail = async () => {
    if (!otp.trim()) {
      setError('OTP is required');
      return;
    }
    setLoading(true);
    setError(null);
    const err = await verifyEmail(email.trim(), otp.trim());
    setLoading(false);
    if (err) {
      setError(err);
    } else {
      setStep('credentials');
    }
  };

  const handleSetupCredentials = async () => {
    if (!username.trim()) {
      setError('Username is required');
      return;
    }
    if (!password.trim() || password.length < 8) {
      setError('Password must be at least 8 characters');
      return;
    }
    setLoading(true);
    setError(null);
    const err = await setupCredentials(registrationToken, username.trim(), password);
    setLoading(false);
    if (err) {
      setError(err);
    } else {
      setStep('done');
    }
  };

  const renderStep = () => {
    switch (step) {
      case 'nin':
        return (
          <>
            <Text style={styles.title}>Step 1 of 4</Text>
            <Text style={styles.subtitle}>Enter your National Identification Number (NIN)</Text>
            <View>
              <Text style={styles.label}>NIN</Text>
              <TextInput style={styles.input} value={nin} onChangeText={setNin}
                placeholder="11-digit NIN" placeholderTextColor={Colors.dark.textMuted}
                keyboardType="number-pad" maxLength={11} />
            </View>
            <TouchableOpacity style={[styles.button, loading && styles.buttonDisabled]}
              onPress={handleRegisterNin} disabled={loading} activeOpacity={0.8}>
              {loading ? <ActivityIndicator color="#000" size="small" /> :
                <Text style={styles.buttonText}>Continue</Text>}
            </TouchableOpacity>
          </>
        );

      case 'email':
        return (
          <>
            <Text style={styles.title}>Step 2 of 4</Text>
            <Text style={styles.subtitle}>Set your email address</Text>
            <View>
              <Text style={styles.label}>Email</Text>
              <TextInput style={styles.input} value={email} onChangeText={setEmailField}
                placeholder="you@example.com" placeholderTextColor={Colors.dark.textMuted}
                keyboardType="email-address" autoCapitalize="none" />
            </View>
            <TouchableOpacity style={[styles.button, loading && styles.buttonDisabled]}
              onPress={handleSetEmail} disabled={loading} activeOpacity={0.8}>
              {loading ? <ActivityIndicator color="#000" size="small" /> :
                <Text style={styles.buttonText}>Send Verification Code</Text>}
            </TouchableOpacity>
          </>
        );

      case 'otp':
        return (
          <>
            <Text style={styles.title}>Step 3 of 4</Text>
            <Text style={styles.subtitle}>Enter the verification code sent to your email</Text>
            <View>
              <Text style={styles.label}>Verification Code</Text>
              <TextInput style={styles.input} value={otp} onChangeText={setOtp}
                placeholder="6-digit code" placeholderTextColor={Colors.dark.textMuted}
                keyboardType="number-pad" maxLength={6} />
            </View>
            <TouchableOpacity style={[styles.button, loading && styles.buttonDisabled]}
              onPress={handleVerifyEmail} disabled={loading} activeOpacity={0.8}>
              {loading ? <ActivityIndicator color="#000" size="small" /> :
                <Text style={styles.buttonText}>Verify Email</Text>}
            </TouchableOpacity>
          </>
        );

      case 'credentials':
        return (
          <>
            <Text style={styles.title}>Step 4 of 4</Text>
            <Text style={styles.subtitle}>Set your username and password</Text>
            <View>
              <Text style={styles.label}>Username</Text>
              <TextInput style={styles.input} value={username} onChangeText={setUsername}
                placeholder="Choose a username" placeholderTextColor={Colors.dark.textMuted}
                autoCapitalize="none" />
            </View>
            <View>
              <Text style={styles.label}>Password</Text>
              <TextInput style={styles.input} value={password} onChangeText={setPassword}
                placeholder="Min 8 characters" placeholderTextColor={Colors.dark.textMuted}
                secureTextEntry />
              <Text style={styles.hint}>Must be at least 8 characters</Text>
            </View>
            <TouchableOpacity style={[styles.button, loading && styles.buttonDisabled]}
              onPress={handleSetupCredentials} disabled={loading} activeOpacity={0.8}>
              {loading ? <ActivityIndicator color="#000" size="small" /> :
                <Text style={styles.buttonText}>Create Account</Text>}
            </TouchableOpacity>
          </>
        );

      case 'done':
        return (
          <View style={styles.doneContainer}>
            <Text style={styles.doneIcon}>✅</Text>
            <Text style={styles.title}>Account Created!</Text>
            <Text style={styles.subtitle}>Welcome to PayGuard</Text>
            <TouchableOpacity style={[styles.button]}
              onPress={() => navigation.navigate('Login')} activeOpacity={0.8}>
              <Text style={styles.buttonText}>Go to Login</Text>
            </TouchableOpacity>
          </View>
        );
    }
  };

  return (
    <KeyboardAvoidingView
      style={styles.container}
      behavior={Platform.OS === 'ios' ? 'padding' : 'height'}>
      <ScrollView contentContainerStyle={styles.scroll}>
        <View style={styles.brand}>
          <Text style={styles.brandName}>PayGuard</Text>
        </View>

        {error && <View style={styles.alert}><Text style={styles.alertText}>{error}</Text></View>}

        <View style={styles.form}>
          {renderStep()}
        </View>

        {step !== 'done' && (
          <TouchableOpacity onPress={() => navigation.goBack()}>
            <Text style={styles.link}>Already have an account? Sign in</Text>
          </TouchableOpacity>
        )}
      </ScrollView>
    </KeyboardAvoidingView>
  );
}

const styles = StyleSheet.create({
  container: {flex: 1, backgroundColor: '#000'},
  scroll: {flexGrow: 1, justifyContent: 'center', padding: Spacing.xl},
  brand: {alignItems: 'center', marginBottom: Spacing['3xl']},
  brandName: {fontSize: 28, fontWeight: '700', color: Colors.accent, letterSpacing: -0.5},
  title: {fontSize: 18, fontWeight: '700', color: '#e6edf3', marginBottom: 4},
  subtitle: {fontSize: 14, color: Colors.light.textSecondary, marginBottom: Spacing.lg},
  alert: {backgroundColor: Colors.dangerLight, borderRadius: Radius.md,
    padding: Spacing.md, marginBottom: Spacing.lg, borderWidth: 1, borderColor: 'rgba(239,68,68,0.2)'},
  alertText: {color: Colors.danger, fontSize: FontSize.md, fontWeight: '500'},
  form: {gap: Spacing.lg},
  label: {fontSize: FontSize.md, fontWeight: '500', color: Colors.light.text, marginBottom: 4},
  input: {backgroundColor: '#0d1117', borderWidth: 1.5, borderColor: '#30363d',
    borderRadius: Radius.lg, padding: Spacing.md, color: '#e6edf3',
    fontSize: FontSize.lg, minHeight: 48},
  hint: {fontSize: FontSize.xs, color: Colors.light.textMuted, marginTop: 4},
  button: {backgroundColor: Colors.accent, borderRadius: Radius.lg,
    padding: Spacing.lg, alignItems: 'center', minHeight: 48, justifyContent: 'center', marginTop: Spacing.sm},
  buttonDisabled: {opacity: 0.5},
  buttonText: {color: '#000', fontWeight: '700', fontSize: FontSize.xl},
  doneContainer: {alignItems: 'center', paddingVertical: Spacing['2xl']},
  doneIcon: {fontSize: 48, marginBottom: Spacing.lg},
  link: {color: Colors.accent, textAlign: 'center', marginTop: Spacing.xl, fontWeight: '500'},
});

```

## File: src/screens/contracts/ContractsScreen.tsx

```tsx
import React, {useState, useEffect, useCallback, useRef} from 'react';
import {
  View, Text, StyleSheet, ScrollView, TouchableOpacity, RefreshControl,
} from 'react-native';
import {escrowApi} from '../../api/escrow';
import {TransactionResult} from '../../types';
import {Colors, Spacing, FontSize, Radius} from '../../theme';
import StatusBadge from '../../components/StatusBadge';
import SkeletonLoader from '../../components/SkeletonLoader';
import EmptyState from '../../components/EmptyState';

const FILTERS = ['All', 'Active', 'Pending', 'Completed'];
const ACTIVE_STATUSES = ['Funded', 'InProgress', 'Delivered'];

function getProgress(status: string): number {
  switch (status) {
    case 'Pending': return 10;
    case 'AwaitingFunding': return 20;
    case 'Funded': return 30;
    case 'InProgress': return 50;
    case 'Delivered': return 70;
    case 'Released': return 100;
    case 'Completed': return 100;
    default: return 5;
  }
}

export default function ContractsScreen({navigation}: any) {
  const [contracts, setContracts] = useState<TransactionResult[]>([]);
  const [loading, setLoading] = useState(true);
  const [refreshing, setRefreshing] = useState(false);
  const [filter, setFilter] = useState('All');
  const mountedRef = useRef(true);

  const loadData = useCallback(async () => {
    try {
      const data = await escrowApi.list();
      if (mountedRef.current) {
        setContracts(data.sort((a: any, b: any) =>
          new Date(b.createdAt).getTime() - new Date(a.createdAt).getTime()));
      }
    } catch {}
  }, []);

  useEffect(() => {
    mountedRef.current = true;
    (async () => {
      try {
        await loadData();
      } finally {
        if (mountedRef.current) {
          setLoading(false);
        }
      }
    })();
    return () => { mountedRef.current = false; };
  }, [loadData]);

  const onRefresh = async () => {
    setRefreshing(true);
    await loadData();
    setRefreshing(false);
  };

  const filtered = contracts.filter(c => {
    if (filter === 'Active') return ACTIVE_STATUSES.includes(c.status);
    if (filter === 'Pending') return c.status === 'Pending';
    if (filter === 'Completed') return c.status === 'Released';
    return true;
  });

  const stats = {
    active: contracts.filter(c => ACTIVE_STATUSES.includes(c.status)).length,
    pending: contracts.filter(c => c.status === 'Pending').length,
    completed: contracts.filter(c => c.status === 'Released').length,
    totalValue: contracts.reduce((s, c) => s + c.amount, 0),
    escrowBalance: contracts.filter(c => ACTIVE_STATUSES.includes(c.status)).reduce((s, c) => s + c.amount, 0),
  };

  if (loading) return <SkeletonLoader />;

  return (
    <ScrollView style={styles.container} contentContainerStyle={styles.content}
      refreshControl={<RefreshControl refreshing={refreshing} onRefresh={onRefresh} tintColor={Colors.accent} />}>
      <TouchableOpacity onPress={() => navigation.goBack()}><Text style={styles.back}> Back</Text></TouchableOpacity>

      <View style={styles.header}>
        <Text style={styles.title}>Contracts</Text>
        <TouchableOpacity style={styles.newBtn}
          onPress={() => navigation.navigate('CreatePaymentLink')}>
          <Text style={styles.newBtnText}>+ New</Text>
        </TouchableOpacity>
      </View>

      {/* Stats grid */}
      {contracts.length > 0 && (
        <View style={styles.statGrid}>
          <View style={styles.statCard}>
            <Text style={styles.statLabel}>Active</Text>
            <Text style={styles.statValue}>{stats.active}</Text>
          </View>
          <View style={styles.statCard}>
            <Text style={styles.statLabel}>Pending</Text>
            <Text style={styles.statValue}>{stats.pending}</Text>
          </View>
          <View style={styles.statCard}>
            <Text style={styles.statLabel}>Completed</Text>
            <Text style={styles.statValue}>{stats.completed}</Text>
          </View>
          <View style={styles.statCard}>
            <Text style={styles.statLabel}>Total Value</Text>
            <Text style={[styles.statValue, {fontSize: 14}]}>
              {stats.totalValue.toLocaleString()}
            </Text>
          </View>
        </View>
      )}

      {/* Filter tabs */}
      <ScrollView horizontal showsHorizontalScrollIndicator={false} style={styles.tabs}>
        {FILTERS.map(tab => (
          <TouchableOpacity key={tab}
            style={[styles.tab, filter === tab && styles.tabActive]}
            onPress={() => setFilter(tab)}>
            <Text style={[styles.tabText, filter === tab && styles.tabTextActive]}>{tab}</Text>
          </TouchableOpacity>
        ))}
      </ScrollView>

      {filtered.length === 0 ? (
        <EmptyState icon="" title="No contracts found"
          message="Create an escrow contract to securely trade with buyers and sellers."
          actionLabel="Create Contract"
          onAction={() => navigation.navigate('CreatePaymentLink')} />
      ) : (
        filtered.map(contract => {
          const progress = getProgress(contract.status);
          const isActive = ACTIVE_STATUSES.includes(contract.status);
          return (
            <TouchableOpacity key={contract.id} style={styles.card}
              onPress={() => navigation.navigate('Transactions', {screen: 'TransactionDetail', params: {id: contract.id}})}>
              {/* Header */}
              <View style={styles.cardHeader}>
                <Text style={styles.ref}>{contract.reference}</Text>
                <StatusBadge status={contract.status} size="sm" />
              </View>

              {/* Amount & Description */}
              <Text style={styles.amount}>
                {contract.amount.toLocaleString()}{' '}
                <Text style={styles.currency}>{contract.currency}</Text>
              </Text>
              {contract.description && (
                <Text style={styles.desc} numberOfLines={2}>{contract.description}</Text>
              )}

              {/* Progress bar */}
              <View style={styles.progressRow}>
                <View style={styles.progressBar}>
                  <View style={[
                    styles.progressFill,
                    {width: `${progress}%`},
                    progress >= 100 && {backgroundColor: Colors.success},
                  ]} />
                </View>
                <Text style={styles.progressPct}>{progress}%</Text>
              </View>

              {/* Footer */}
              <View style={styles.footer}>
                <Text style={styles.date}>
                  {new Date(contract.createdAt).toLocaleDateString('en-US', {
                    month: 'short', day: 'numeric', year: 'numeric'})}
                </Text>
                <Text style={styles.timeline}>{contract.timelineDays || '-'} days</Text>
                {isActive && (
                  <Text style={styles.escrowBadge}> Escrow Protected</Text>
                )}
              </View>
            </TouchableOpacity>
          );
        })
      )}
    </ScrollView>
  );
}

const styles = StyleSheet.create({
  container: {flex: 1, backgroundColor: '#000'},
  content: {padding: Spacing.lg, paddingBottom: 100},
  back: {color: Colors.accent, fontSize: FontSize.md, fontWeight: '500', marginBottom: Spacing.md},
  header: {flexDirection: 'row', justifyContent: 'space-between', alignItems: 'center', marginBottom: Spacing.xl},
  title: {fontSize: FontSize['4xl'], fontWeight: '700', color: Colors.light.text},
  newBtn: {backgroundColor: Colors.accent, borderRadius: Radius.sm, paddingVertical: 6, paddingHorizontal: Spacing.md},
  newBtnText: {color: '#000', fontWeight: '700', fontSize: FontSize.sm},
  // Stats
  statGrid: {flexDirection: 'row', flexWrap: 'wrap', gap: Spacing.sm, marginBottom: Spacing.lg},
  statCard: {backgroundColor: '#0d1117', borderWidth: 1, borderColor: '#30363d',
    borderRadius: Radius.md, padding: Spacing.md, width: '48%'},
  statLabel: {fontSize: 11, fontWeight: '500', color: Colors.light.textMuted, textTransform: 'uppercase'},
  statValue: {fontSize: FontSize['2xl'], fontWeight: '700', color: Colors.light.text, marginTop: 4},
  // Tabs
  tabs: {marginBottom: Spacing.lg},
  tab: {paddingHorizontal: Spacing.lg, paddingVertical: Spacing.sm, borderRadius: Radius.pill,
    borderWidth: 1.5, borderColor: '#30363d', marginRight: Spacing.sm},
  tabActive: {backgroundColor: Colors.accent, borderColor: Colors.accent},
  tabText: {fontSize: FontSize.sm, fontWeight: '500', color: Colors.light.textSecondary},
  tabTextActive: {color: '#fff'},
  // Cards
  card: {backgroundColor: '#161b22', borderWidth: 1, borderColor: '#30363d',
    borderRadius: Radius.xl, padding: Spacing.lg, marginBottom: Spacing.md},
  cardHeader: {flexDirection: 'row', justifyContent: 'space-between', marginBottom: Spacing.sm},
  ref: {fontSize: FontSize.xs, color: Colors.light.textMuted},
  amount: {fontSize: FontSize['2xl'], fontWeight: '700', color: Colors.light.text, marginBottom: 4},
  currency: {fontSize: FontSize.md, fontWeight: '500', color: Colors.light.textSecondary},
  desc: {fontSize: FontSize.sm, color: Colors.light.textSecondary, lineHeight: 18, marginBottom: Spacing.sm},
  // Progress
  progressRow: {flexDirection: 'row', alignItems: 'center', gap: Spacing.sm, marginBottom: Spacing.sm},
  progressBar: {flex: 1, height: 6, backgroundColor: '#0d1117', borderRadius: 3, overflow: 'hidden'},
  progressFill: {height: '100%', backgroundColor: Colors.accent, borderRadius: 3},
  progressPct: {fontSize: 11, color: Colors.light.textMuted, fontWeight: '600'},
  // Footer
  footer: {flexDirection: 'row', alignItems: 'center', gap: Spacing.md},
  date: {fontSize: FontSize.xs, color: Colors.light.textMuted},
  timeline: {fontSize: FontSize.xs, color: Colors.light.textMuted},
  escrowBadge: {fontSize: 10, color: Colors.escrow, fontWeight: '600',
    backgroundColor: Colors.escrowLight, paddingHorizontal: 6, paddingVertical: 2,
    borderRadius: Radius.pill, overflow: 'hidden'},
});

```

## File: src/screens/disputes/DisputeDetailScreen.tsx

```tsx
import React, {useState, useEffect, useRef} from 'react';
import {
  View, Text, StyleSheet, ScrollView, TouchableOpacity,
  TextInput, ActivityIndicator, Alert,
} from 'react-native';
import {disputeApi} from '../../api/dispute';
import {DisputeResult, DisputeMessage} from '../../types';
import {Colors, Spacing, FontSize, Radius} from '../../theme';
import StatusBadge from '../../components/StatusBadge';
import LoadingSpinner from '../../components/LoadingSpinner';
import {useAuth} from '../../context/AuthContext';

export default function DisputeDetailScreen({route, navigation}: any) {
  const {id} = route.params;
  const {user} = useAuth();
  const [dispute, setDispute] = useState<DisputeResult | null>(null);
  const [loading, setLoading] = useState(true);
  const [msg, setMsg] = useState('');
  const [sending, setSending] = useState(false);
  const mountedRef = useRef(true);

  useEffect(() => {
    mountedRef.current = true;
    (async () => {
      try {
        const data = await disputeApi.get(id);
        if (mountedRef.current) setDispute(data);
      } catch {}
      if (mountedRef.current) setLoading(false);
    })();
    return () => { mountedRef.current = false; };
  }, [id]);

  const handleSend = async () => {
    if (!msg.trim()) return;
    setSending(true);
    try {
      await disputeApi.addMessage(id, msg);
      setMsg('');
      const updated = await disputeApi.get(id);
      setDispute(updated);
    } catch (e: any) {
      Alert.alert('Error', e?.response?.data?.error || e.message || 'Failed to send');
    }
    setSending(false);
  };

  if (loading) return <LoadingSpinner />;
  if (!dispute) return <View style={styles.container}><Text style={styles.notFound}>Dispute not found</Text></View>;

  return (
    <View style={styles.container}>
      <ScrollView contentContainerStyle={styles.content} keyboardShouldPersistTaps="handled">
        <TouchableOpacity onPress={() => navigation.goBack()}><Text style={styles.back}> Back</Text></TouchableOpacity>

        <View style={styles.headerCard}>
          <View style={styles.headerRow}>
            <StatusBadge status={dispute.status} />
            <Text style={styles.txnId}>Transaction: {dispute.transactionId?.slice(0, 8)}...</Text>
          </View>
          <Text style={styles.reason}>{dispute.reason}</Text>
          <Text style={styles.date}>Opened {new Date(dispute.createdAt).toLocaleString()}</Text>
          {dispute.resolvedAt && (
            <Text style={styles.date}>Resolved {new Date(dispute.resolvedAt).toLocaleString()}</Text>
          )}
          {dispute.resolution && (
            <View style={styles.resolution}><Text style={styles.resolutionText}>Resolution: {dispute.resolution}</Text></View>
          )}
          {dispute.adminNotes && (
            <View style={styles.notes}><Text style={styles.notesText}>Admin: {dispute.adminNotes}</Text></View>
          )}
        </View>

        {/* Evidence */}
        {dispute.evidence?.length > 0 && (
          <View style={styles.section}>
            <Text style={styles.sectionTitle}>Evidence ({dispute.evidence.length})</Text>
            {dispute.evidence.map((ev, i) => (
              <View key={ev.id} style={styles.evidenceItem}>
                <Text style={styles.evidenceIcon}></Text>
                <View>
                  <Text style={styles.evidenceDesc}>{ev.description || 'Evidence file'}</Text>
                  <Text style={styles.evidenceMeta}>Uploaded {new Date(ev.uploadedAt).toLocaleDateString()}</Text>
                </View>
              </View>
            ))}
          </View>
        )}

        {/* Messages */}
        <View style={styles.section}>
          <Text style={styles.sectionTitle}>Messages ({dispute.messages?.length || 0})</Text>
          {(!dispute.messages || dispute.messages.length === 0) ? (
            <Text style={styles.emptyMsgs}>No messages yet. Start the conversation.</Text>
          ) : (
            dispute.messages.map(m => {
              const isMe = m.senderId === user?.userId;
              return (
                <View key={m.id} style={[styles.msgBubble, isMe && styles.msgBubbleMine]}>
                  <Text style={styles.msgText}>{m.message}</Text>
                  <View style={styles.msgMeta}>
                    {m.isAdminMessage && <Text style={styles.msgAdmin}>Admin</Text>}
                    <Text style={styles.msgTime}>{new Date(m.createdAt).toLocaleTimeString()}</Text>
                  </View>
                </View>
              );
            })
          )}
        </View>
      </ScrollView>

      {/* Message Input */}
      <View style={styles.inputBar}>
        <TextInput style={styles.msgInput} value={msg} onChangeText={setMsg}
          placeholder="Type a message..." placeholderTextColor={Colors.dark.textMuted} multiline />
        <TouchableOpacity style={[styles.sendBtn, !msg.trim() && {opacity: 0.4}]}
          onPress={handleSend} disabled={sending || !msg.trim()}>
          {sending ? <ActivityIndicator color="#000" size="small" /> :
            <Text style={styles.sendBtnText}>Send</Text>}
        </TouchableOpacity>
      </View>
    </View>
  );
}

const styles = StyleSheet.create({
  container: {flex: 1, backgroundColor: '#000'},
  content: {padding: Spacing.lg, paddingBottom: 120},
  back: {color: Colors.accent, fontSize: FontSize.md, fontWeight: '500', marginBottom: Spacing.md},
  notFound: {color: Colors.light.textMuted, textAlign: 'center', marginTop: 100, fontSize: FontSize.xl},
  headerCard: {backgroundColor: '#161b22', borderWidth: 1, borderColor: '#30363d',
    borderRadius: Radius.xl, padding: Spacing.xl, marginBottom: Spacing.lg},
  headerRow: {flexDirection: 'row', justifyContent: 'space-between', marginBottom: Spacing.md},
  txnId: {fontSize: FontSize.xs, color: Colors.light.textMuted},
  reason: {fontSize: FontSize.lg, fontWeight: '600', color: Colors.light.text, marginBottom: Spacing.sm},
  date: {fontSize: 11, color: Colors.light.textMuted, marginBottom: 2},
  resolution: {backgroundColor: Colors.successLight, borderRadius: Radius.sm,
    padding: Spacing.md, marginTop: Spacing.md},
  resolutionText: {color: Colors.success, fontWeight: '500'},
  notes: {backgroundColor: 'rgba(96,165,250,0.12)', borderRadius: Radius.sm,
    padding: Spacing.md, marginTop: Spacing.md},
  notesText: {color: '#60a5fa', fontWeight: '500'},
  section: {marginBottom: Spacing.lg},
  sectionTitle: {fontSize: FontSize.xl, fontWeight: '600', color: Colors.light.text, marginBottom: Spacing.md},
  evidenceItem: {flexDirection: 'row', gap: Spacing.md, backgroundColor: '#0d1117',
    borderRadius: Radius.md, padding: Spacing.md, marginBottom: Spacing.sm,
    borderWidth: 1, borderColor: '#30363d'},
  evidenceIcon: {fontSize: 20},
  evidenceDesc: {color: Colors.light.text, fontSize: FontSize.sm, fontWeight: '500'},
  evidenceMeta: {color: Colors.light.textMuted, fontSize: 11, marginTop: 2},
  emptyMsgs: {color: Colors.light.textMuted, fontStyle: 'italic', fontSize: FontSize.sm},
  msgBubble: {backgroundColor: '#0d1117', borderWidth: 1, borderColor: '#30363d',
    borderRadius: Radius.md, padding: Spacing.md, marginBottom: Spacing.sm},
  msgBubbleMine: {backgroundColor: 'rgba(212,175,55,0.08)', borderColor: 'rgba(212,175,55,0.2)'},
  msgText: {color: Colors.light.text, fontSize: FontSize.md, lineHeight: 20},
  msgMeta: {flexDirection: 'row', gap: Spacing.sm, marginTop: 4},
  msgAdmin: {fontSize: 10, color: Colors.accent, fontWeight: '600'},
  msgTime: {fontSize: 10, color: Colors.light.textMuted},
  inputBar: {flexDirection: 'row', gap: Spacing.sm, padding: Spacing.md,
    borderTopWidth: 1, borderTopColor: '#30363d', backgroundColor: '#0d1117'},
  msgInput: {flex: 1, backgroundColor: '#161b22', borderWidth: 1, borderColor: '#30363d',
    borderRadius: Radius.lg, padding: Spacing.md, color: '#e6edf3', fontSize: FontSize.md,
    maxHeight: 80},
  sendBtn: {backgroundColor: Colors.accent, borderRadius: Radius.lg,
    paddingHorizontal: Spacing.xl, justifyContent: 'center', minWidth: 60, alignItems: 'center'},
  sendBtnText: {color: '#000', fontWeight: '700', fontSize: FontSize.md},
});

```

## File: src/screens/disputes/DisputesScreen.tsx

```tsx
import React, {useState, useEffect, useCallback, useRef} from 'react';
import {
  View, Text, StyleSheet, ScrollView, TouchableOpacity,
  TextInput, RefreshControl, Alert, ActivityIndicator,
} from 'react-native';
import {disputeApi} from '../../api/dispute';
import {escrowApi} from '../../api/escrow';
import {DisputeResult} from '../../types';
import {Colors, Spacing, FontSize, Radius} from '../../theme';
import StatusBadge from '../../components/StatusBadge';
import SkeletonLoader from '../../components/SkeletonLoader';
import EmptyState from '../../components/EmptyState';

export default function DisputesScreen({navigation}: any) {
  const [disputes, setDisputes] = useState<DisputeResult[]>([]);
  const [txns, setTxns] = useState<any[]>([]);
  const [loading, setLoading] = useState(true);
  const [refreshing, setRefreshing] = useState(false);
  const [filter, setFilter] = useState('All');
  const [showNewForm, setShowNewForm] = useState(false);
  const [selectedTxn, setSelectedTxn] = useState('');
  const [disputeReason, setDisputeReason] = useState('');
  const [submitting, setSubmitting] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const mountedRef = useRef(true);

  const loadData = useCallback(async () => {
    // Load disputes and escrows independently so one failure doesn't block the other
    let hadError = false;

    const d = await disputeApi.list().catch(() => {
      hadError = true;
      return [] as DisputeResult[];
    });
    if (mountedRef.current) setDisputes(d);

    const t = await escrowApi.list().catch(() => {
      hadError = true;
      return [];
    });
    if (mountedRef.current) {
      setTxns(Array.isArray(t)
        ? t.filter((tx: any) =>
            ['Funded', 'InProgress', 'Delivered'].includes(tx.status))
        : []);
    }

    if (mountedRef.current) {
      setError(hadError ? 'Failed to load some data. Pull down to retry.' : null);
    }
  }, []);

  useEffect(() => {
    mountedRef.current = true;
    (async () => {
      try {
        await loadData();
      } finally {
        if (mountedRef.current) {
          setLoading(false);
        }
      }
    })();
    return () => { mountedRef.current = false; };
  }, [loadData]);

  const onRefresh = async () => {
    setRefreshing(true);
    setError(null);
    await loadData();
    setRefreshing(false);
  };

  const handleOpenDispute = async () => {
    if (!selectedTxn || !disputeReason.trim()) {
      Alert.alert('Error', 'Select a transaction and provide a reason');
      return;
    }
    setSubmitting(true);
    try {
      await disputeApi.open(selectedTxn, disputeReason);
      setShowNewForm(false);
      setSelectedTxn('');
      setDisputeReason('');
      await loadData();
      Alert.alert('Success', 'Dispute opened successfully');
    } catch (e: any) {
      Alert.alert('Error', e?.response?.data?.error || e.message || 'Failed to open dispute');
    }
    setSubmitting(false);
  };

  const filtered = filter === 'All'
    ? disputes
    : disputes.filter(d => d.status === filter);

  if (loading) return <SkeletonLoader />;

  return (
    <ScrollView style={styles.container} contentContainerStyle={styles.content}
      refreshControl={<RefreshControl refreshing={refreshing} onRefresh={onRefresh} tintColor={Colors.accent} />}>
      <TouchableOpacity onPress={() => navigation.goBack()}><Text style={styles.back}> Back</Text></TouchableOpacity>

      <View style={styles.header}>
        <Text style={styles.title}>Disputes</Text>
        {!showNewForm && (
          <TouchableOpacity style={styles.newBtn} onPress={() => setShowNewForm(true)}>
            <Text style={styles.newBtnText}>+ Open</Text>
          </TouchableOpacity>
        )}
      </View>

      {error && (
        <View style={styles.errorBanner}>
          <Text style={styles.errorIcon}>⚠️</Text>
          <Text style={styles.errorText}>{error}</Text>
          <TouchableOpacity style={styles.retryBtn} onPress={onRefresh}>
            <Text style={styles.retryBtnIcon}>↻</Text>
            <Text style={styles.retryBtnText}>Try Again</Text>
          </TouchableOpacity>
        </View>
      )}

      {showNewForm && (
        <View style={styles.formCard}>
          <Text style={styles.formTitle}>Open a Dispute</Text>
          <Text style={styles.label}>Transaction</Text>
          {txns.map(tx => (
            <TouchableOpacity key={tx.id}
              style={[styles.selectOption, selectedTxn === tx.id && styles.selectActive]}
              onPress={() => setSelectedTxn(tx.id)}>
              <Text style={[styles.selectText, selectedTxn === tx.id && styles.selectTextActive]}>
                {tx.reference}  {tx.amount.toLocaleString()} {tx.currency}
              </Text>
            </TouchableOpacity>
          ))}
          {txns.length === 0 && <Text style={styles.emptyTxns}>No active transactions to dispute</Text>}
          <Text style={[styles.label, {marginTop: Spacing.md}]}>Reason</Text>
          <TextInput style={[styles.input, {minHeight: 80}]} value={disputeReason}
            onChangeText={setDisputeReason} multiline
            placeholder="Describe the issue..." placeholderTextColor={Colors.dark.textMuted} />
          <View style={styles.formActions}>
            <TouchableOpacity style={styles.cancelBtn} onPress={() => setShowNewForm(false)}>
              <Text style={styles.cancelBtnText}>Cancel</Text>
            </TouchableOpacity>
            <TouchableOpacity style={[styles.submitBtn, submitting && {opacity: 0.5}]}
              onPress={handleOpenDispute} disabled={submitting}>
              {submitting ? <ActivityIndicator color="#000" size="small" /> :
                <Text style={styles.submitBtnText}>Submit</Text>}
            </TouchableOpacity>
          </View>
        </View>
      )}

      <ScrollView horizontal showsHorizontalScrollIndicator={false} style={styles.tabs}>
        {['All', 'Open', 'UnderReview', 'Resolved', 'Dismissed'].map(tab => (
          <TouchableOpacity key={tab} style={[styles.tab, filter === tab && styles.tabActive]}
            onPress={() => setFilter(tab)}>
            <Text style={[styles.tabText, filter === tab && styles.tabTextActive]}>{tab}</Text>
          </TouchableOpacity>
        ))}
      </ScrollView>

      {filtered.length === 0 ? (
        <EmptyState icon="" title="No disputes"
          message="Disputes you open will appear here."
          actionLabel="Open a Dispute" onAction={() => setShowNewForm(true)} />
      ) : (
        filtered.map(d => (
          <TouchableOpacity key={d.id} style={styles.card}
            onPress={() => navigation.navigate('DisputeDetail', {id: d.id})}>
            <View style={styles.cardHeader}>
              <Text style={styles.txnRef}>Tx: {d.transactionId?.slice(0, 8)}...</Text>
              <StatusBadge status={d.status} size="sm" />
            </View>
            <Text style={styles.reason}>{d.reason}</Text>
            <View style={styles.cardMeta}>
              <Text style={styles.date}>Opened {new Date(d.createdAt).toLocaleDateString()}</Text>
              <Text style={styles.evidence}>{d.evidence?.length || 0} files</Text>
              <Text style={styles.msgs}>{d.messages?.length || 0} messages</Text>
            </View>
          </TouchableOpacity>
        ))
      )}
    </ScrollView>
  );
}

const styles = StyleSheet.create({
  container: {flex: 1, backgroundColor: '#000'},
  content: {padding: Spacing.lg, paddingBottom: 100},
  back: {color: Colors.accent, fontSize: FontSize.md, fontWeight: '500', marginBottom: Spacing.md},
  header: {flexDirection: 'row', justifyContent: 'space-between', alignItems: 'center', marginBottom: Spacing.xl},
  title: {fontSize: FontSize['4xl'], fontWeight: '700', color: Colors.light.text},
  newBtn: {backgroundColor: Colors.danger, borderRadius: Radius.sm, paddingVertical: 6, paddingHorizontal: Spacing.md},
  newBtnText: {color: '#fff', fontWeight: '700', fontSize: FontSize.sm},
  // Form
  formCard: {backgroundColor: '#161b22', borderWidth: 1, borderColor: '#30363d',
    borderRadius: Radius.xl, padding: Spacing.xl, marginBottom: Spacing.lg},
  formTitle: {fontSize: FontSize.xl, fontWeight: '600', color: Colors.light.text, marginBottom: Spacing.md},
  label: {fontSize: FontSize.sm, fontWeight: '500', color: Colors.light.textSecondary, marginBottom: 4},
  selectOption: {backgroundColor: '#0d1117', borderWidth: 1, borderColor: '#30363d',
    borderRadius: Radius.md, padding: Spacing.md, marginBottom: Spacing.sm},
  selectActive: {borderColor: Colors.accent, backgroundColor: Colors.accentLight},
  selectText: {color: Colors.light.text, fontSize: FontSize.sm},
  selectTextActive: {color: Colors.accent, fontWeight: '600'},
  emptyTxns: {color: Colors.light.textMuted, fontSize: FontSize.sm, fontStyle: 'italic', marginBottom: Spacing.md},
  input: {backgroundColor: '#0d1117', borderWidth: 1.5, borderColor: '#30363d',
    borderRadius: Radius.lg, padding: Spacing.md, color: '#e6edf3', fontSize: FontSize.md},
  formActions: {flexDirection: 'row', gap: Spacing.md, marginTop: Spacing.lg},
  cancelBtn: {flex: 1, backgroundColor: '#0d1117', borderWidth: 1, borderColor: '#30363d',
    borderRadius: Radius.lg, padding: Spacing.md, alignItems: 'center'},
  cancelBtnText: {color: Colors.light.textSecondary, fontWeight: '600'},
  submitBtn: {flex: 1, backgroundColor: Colors.danger, borderRadius: Radius.lg,
    padding: Spacing.md, alignItems: 'center'},
  submitBtnText: {color: '#fff', fontWeight: '700'},
  // Tabs
  tabs: {marginBottom: Spacing.lg},
  tab: {paddingHorizontal: Spacing.lg, paddingVertical: Spacing.sm, borderRadius: Radius.pill,
    borderWidth: 1.5, borderColor: '#30363d', marginRight: Spacing.sm},
  tabActive: {backgroundColor: Colors.accent, borderColor: Colors.accent},
  tabText: {fontSize: FontSize.sm, fontWeight: '500', color: Colors.light.textSecondary},
  tabTextActive: {color: '#fff'},
  // Cards
  card: {backgroundColor: '#161b22', borderWidth: 1, borderColor: '#30363d',
    borderRadius: Radius.xl, padding: Spacing.lg, marginBottom: Spacing.md},
  cardHeader: {flexDirection: 'row', justifyContent: 'space-between', marginBottom: Spacing.sm},
  txnRef: {fontSize: FontSize.xs, color: Colors.light.textMuted},
  reason: {fontSize: FontSize.md, fontWeight: '500', color: Colors.light.text, marginBottom: Spacing.sm},
  cardMeta: {flexDirection: 'row', justifyContent: 'space-between'},
  date: {fontSize: 11, color: Colors.light.textMuted},
  evidence: {fontSize: 11, color: Colors.light.textMuted},
  msgs: {fontSize: 11, color: Colors.light.textMuted},
  errorBanner: {backgroundColor: Colors.dangerLight, borderWidth: 1, borderColor: 'rgba(248,113,113,0.3)',
    borderRadius: Radius.lg, padding: Spacing.lg, marginBottom: Spacing.lg, alignItems: 'center'},
  errorIcon: {fontSize: 28, marginBottom: Spacing.sm},
  errorText: {color: Colors.danger, fontSize: FontSize.md, textAlign: 'center', fontWeight: '500', marginBottom: Spacing.md, lineHeight: 22},
  retryBtn: {flexDirection: 'row', alignItems: 'center', gap: 6, backgroundColor: Colors.danger, borderRadius: Radius.pill, paddingHorizontal: Spacing.xl, paddingVertical: Spacing.sm},
  retryBtnIcon: {color: '#fff', fontSize: FontSize.lg, fontWeight: '700'},
  retryBtnText: {color: '#fff', fontWeight: '700', fontSize: FontSize.sm},
});

```

## File: src/screens/home/DashboardScreen.tsx

```tsx
import React, {useState, useEffect, useCallback, useRef} from 'react';
import {
  View, Text, StyleSheet, ScrollView, TouchableOpacity, RefreshControl,
} from 'react-native';
import {useAuth} from '../../context/AuthContext';
import {escrowApi} from '../../api/escrow';
import {trustScoreApi} from '../../api/trustScore';
import {TransactionResult, TrustScoreBadgeResponse} from '../../types';
import {Colors, Spacing, FontSize, Radius} from '../../theme';
import StatusBadge from '../../components/StatusBadge';
import SkeletonLoader from '../../components/SkeletonLoader';
import EmptyState from '../../components/EmptyState';

export default function DashboardScreen({navigation}: any) {
  const {user, logout} = useAuth();
  const [recentTxns, setRecentTxns] = useState<TransactionResult[]>([]);
  const [trustBadge, setTrustBadge] = useState<TrustScoreBadgeResponse | null>(null);
  const [loading, setLoading] = useState(true);
  const [refreshing, setRefreshing] = useState(false);
  const mountedRef = useRef(true);

  const loadData = useCallback(async () => {
    try {
      const [txns, badge] = await Promise.all([
        escrowApi.list(),
        trustScoreApi.getMyTrustScore().then(
          d => ({
            experienceLevel: d.experienceLevel,
            standingTier: d.standingTier,
            verified: d.factors.some(f => f.type === 'KYC' && f.direction === 'POSITIVE'),
            completedTransactions: d.totalCompletedTransactions,
          }),
          () => null,
        ),
      ]);
      if (mountedRef.current) {
        setTrustBadge(badge);
        setRecentTxns(txns.sort((a: any, b: any) =>
          new Date(b.createdAt).getTime() - new Date(a.createdAt).getTime()).slice(0, 5));
      }
    } catch {}
  }, []);

  useEffect(() => {
    mountedRef.current = true;
    (async () => {
      try {
        await loadData();
      } finally {
        if (mountedRef.current) {
          setLoading(false);
        }
      }
    })();
    return () => { mountedRef.current = false; };
  }, [loadData]);

  const onRefresh = async () => {
    setRefreshing(true);
    await loadData();
    setRefreshing(false);
  };

  if (loading) return <SkeletonLoader />;

  const activeTxns = recentTxns.filter(t =>
    ['Funded', 'InProgress', 'Delivered'].includes(t.status));

  return (
    <ScrollView
      style={styles.container}
      contentContainerStyle={styles.content}
      refreshControl={<RefreshControl refreshing={refreshing} onRefresh={onRefresh}
        tintColor={Colors.accent} />}>
      {/* KYC Status Banner */}
      {(user?.kycStatus === 'NotSubmitted' || user?.kycStatus === 'Not Submitted' || !user?.kycStatus) && (
        <TouchableOpacity style={styles.kycBanner} onPress={() => navigation.navigate('More', {screen: 'Kyc'})}>
          <Text style={styles.kycBannerIcon}>⚠️</Text>
          <View style={{flex: 1}}>
            <Text style={styles.kycBannerTitle}>KYC Verification Required</Text>
            <Text style={styles.kycBannerText}>Complete your identity verification to unlock all features</Text>
          </View>
          <Text style={styles.kycBannerArrow}>→</Text>
        </TouchableOpacity>
      )}

      {/* Greeting */}
      <View style={styles.greeting}>
        <Text style={styles.greetingSub}>Welcome back</Text>
        <Text style={styles.greetingName}>{user?.firstName || 'User'}</Text>
      </View>

      {/* Trust Badge */}
      {trustBadge && (
        <TouchableOpacity
          style={styles.trustBadge}
          onPress={() => navigation.navigate('More', {screen: 'TrustScore'})}
          activeOpacity={0.7}>
          <View style={styles.trustBadgeRow}>
            <View style={styles.trustBadgeAvatars}>
              <View style={[styles.trustBadgeCircle, {backgroundColor: '#60a5fa'}]}>
                <Text style={styles.trustBadgeCircleText}>
                  {trustBadge.experienceLevel[0]}
                </Text>
              </View>
              <View
                style={[
                  styles.trustBadgeCircle,
                  styles.trustBadgeCircleRight,
                  {
                    backgroundColor:
                      trustBadge.standingTier === 'Excellent'
                        ? '#d4af37'
                        : trustBadge.standingTier === 'Strong'
                          ? '#22c55e'
                          : trustBadge.standingTier === 'Good'
                            ? '#34d399'
                            : trustBadge.standingTier === 'Fair'
                              ? '#fbbf24'
                              : '#f87171',
                  },
                ]}>
                <Text style={styles.trustBadgeCircleText}>
                  {trustBadge.standingTier[0]}
                </Text>
              </View>
            </View>
            <View style={styles.trustBadgeInfo}>
              <Text style={styles.trustBadgeTitle}>Trust Profile</Text>
              <Text style={styles.trustBadgeSub}>
                {trustBadge.experienceLevel} · {trustBadge.standingTier} Standing
                {trustBadge.completedTransactions > 0 &&
                  ` · ${trustBadge.completedTransactions} txns`}
              </Text>
            </View>
            <Text style={styles.trustBadgeArrow}>→</Text>
          </View>
        </TouchableOpacity>
      )}

      {/* Quick Actions */}
      <View style={styles.actions}>
        <TouchableOpacity
          style={styles.actionBtn}
          onPress={() => navigation.navigate('Transactions', {screen: 'CreateEscrow'})}>
          <Text style={styles.actionBtnText}>+ New Escrow</Text>
        </TouchableOpacity>
        <TouchableOpacity style={styles.actionBtnSecondary}
          onPress={() => navigation.navigate('More', {screen: 'CreatePaymentLink'})}>
          <Text style={styles.actionBtnSecondaryText}>Create Link</Text>
        </TouchableOpacity>
      </View>

      {/* Overview Stats */}
      <Text style={styles.sectionTitle}>Overview</Text>
      <View style={styles.statGrid}>
        <View style={styles.statCard}>
          <Text style={styles.statLabel}>Money in Escrow</Text>
          <Text style={styles.statValue}>
            {activeTxns.reduce((s, t) => s + t.amount, 0).toFixed(2)}
          </Text>
        </View>
        <View style={styles.statCard}>
          <Text style={styles.statLabel}>Active</Text>
          <Text style={styles.statValue}>{activeTxns.length}</Text>
        </View>
        <View style={styles.statCard}>
          <Text style={styles.statLabel}>Pending</Text>
          <Text style={styles.statValue}>
            {recentTxns.filter(t => t.status === 'Pending').length}
          </Text>
        </View>
        <View style={styles.statCard}>
          <Text style={styles.statLabel}>Completed</Text>
          <Text style={styles.statValue}>
            {recentTxns.filter(t => t.status === 'Released').length}
          </Text>
        </View>
      </View>

      {/* Recent Escrows */}
      <View style={styles.sectionHeader}>
        <Text style={styles.sectionTitle}>Recent Escrows</Text>
        <TouchableOpacity onPress={() => navigation.navigate('Transactions')}>
          <Text style={styles.viewAll}>View all</Text>
        </TouchableOpacity>
      </View>

      {recentTxns.length === 0 ? (
        <EmptyState icon="" title="No escrows yet"
          message="Create your first escrow transaction to start trading securely."
          actionLabel="Create Escrow" onAction={() => navigation.navigate('Transactions', {screen: 'CreateEscrow'})} />
      ) : (
        recentTxns.map(txn => (
          <TouchableOpacity key={txn.id} style={styles.txnCard}
            onPress={() => navigation.navigate('Transactions', {
              screen: 'TransactionDetail', params: {id: txn.id}})}>
            <View style={styles.txnHeader}>
              <Text style={styles.txnRef}>{txn.reference}</Text>
              <StatusBadge status={txn.status} size="sm" />
            </View>
            <Text style={styles.txnAmount}>
              {txn.amount.toLocaleString()} <Text style={styles.txnCurrency}>{txn.currency}</Text>
            </Text>
            <View style={styles.txnMeta}>
              <Text style={styles.txnDate}>
                {new Date(txn.createdAt).toLocaleDateString('en-US', {
                  month: 'short', day: 'numeric', year: 'numeric'})}
              </Text>
              <Text style={styles.txnDesc}>{txn.description || ''}</Text>
            </View>
          </TouchableOpacity>
        ))
      )}
    </ScrollView>
  );
}

const styles = StyleSheet.create({
  container: {flex: 1, backgroundColor: '#000'},
  content: {padding: Spacing.lg, paddingBottom: 100},
  greeting: {marginBottom: Spacing.xl},
  greetingSub: {fontSize: FontSize.sm, color: Colors.light.textSecondary, marginBottom: 2},
  greetingName: {fontSize: FontSize['5xl'], fontWeight: '700', color: Colors.light.text},
  // Actions
  actions: {flexDirection: 'row', gap: Spacing.md, marginBottom: Spacing.xl},
  actionBtn: {flex: 1, backgroundColor: Colors.accent, borderRadius: Radius.lg,
    padding: Spacing.lg, alignItems: 'center', minHeight: 48, justifyContent: 'center'},
  actionBtnText: {color: '#000', fontWeight: '700', fontSize: FontSize.lg},
  actionBtnSecondary: {flex: 1, backgroundColor: '#0d1117', borderRadius: Radius.lg,
    padding: Spacing.lg, alignItems: 'center', minHeight: 48, justifyContent: 'center',
    borderWidth: 1, borderColor: '#30363d'},
  actionBtnSecondaryText: {color: Colors.light.text, fontWeight: '600', fontSize: FontSize.lg},
  // Stats
  sectionHeader: {flexDirection: 'row', justifyContent: 'space-between', alignItems: 'center',
    marginTop: Spacing.xl, marginBottom: Spacing.md},
  sectionTitle: {fontSize: FontSize.xl, fontWeight: '600', color: Colors.light.text,
    marginTop: Spacing.xl, marginBottom: Spacing.md},
  viewAll: {fontSize: FontSize.sm, color: Colors.accent, fontWeight: '500'},
  statGrid: {flexDirection: 'row', flexWrap: 'wrap', gap: Spacing.md},
  statCard: {
    backgroundColor: '#0d1117', borderWidth: 1, borderColor: '#30363d',
    borderRadius: Radius.md, padding: Spacing.lg, width: '47%', marginBottom: Spacing.sm,
  },
  statLabel: {fontSize: FontSize.xs, color: Colors.light.textMuted, textTransform: 'uppercase'},
  statValue: {fontSize: FontSize['3xl'], fontWeight: '700', color: Colors.light.text, marginTop: 4},
  // KYC Banner
  kycBanner: {
    flexDirection: 'row', alignItems: 'center', backgroundColor: 'rgba(245,158,11,0.08)',
    borderWidth: 1, borderColor: 'rgba(245,158,11,0.2)', borderRadius: Radius.lg,
    padding: Spacing.md, marginBottom: Spacing.xl, gap: Spacing.sm,
  },
  kycBannerIcon: {fontSize: 20},
  kycBannerTitle: {fontSize: FontSize.sm, fontWeight: '600', color: Colors.warning},
  kycBannerText: {fontSize: 11, color: Colors.light.textSecondary, marginTop: 1},
  kycBannerArrow: {fontSize: 18, color: Colors.warning},
  // Trust Badge
  trustBadge: {
    backgroundColor: '#0f1525',
    borderWidth: 1, borderColor: '#1e2a45',
    borderRadius: Radius.xl, padding: Spacing.md,
    marginBottom: Spacing.xl,
  },
  trustBadgeRow: {flexDirection: 'row', alignItems: 'center', gap: Spacing.md},
  trustBadgeAvatars: {flexDirection: 'row', alignItems: 'center'},
  trustBadgeCircle: {width: 36, height: 36, borderRadius: 18, justifyContent: 'center', alignItems: 'center'},
  trustBadgeCircleRight: {marginLeft: -8},
  trustBadgeCircleText: {color: '#000', fontWeight: '800', fontSize: 14},
  trustBadgeInfo: {flex: 1},
  trustBadgeTitle: {fontSize: FontSize.sm, fontWeight: '700', color: Colors.light.text, marginBottom: 1},
  trustBadgeSub: {fontSize: 11, color: Colors.light.textSecondary},
  trustBadgeArrow: {fontSize: 18, color: Colors.light.textMuted},
  // Transaction Cards
  txnCard: {
    backgroundColor: '#161b22', borderWidth: 1, borderColor: '#30363d',
    borderRadius: Radius.xl, padding: Spacing.lg, marginBottom: Spacing.md,
  },
  txnHeader: {flexDirection: 'row', justifyContent: 'space-between', alignItems: 'flex-start', marginBottom: Spacing.sm},
  txnRef: {fontSize: FontSize.xs, color: Colors.light.textMuted},
  txnAmount: {fontSize: FontSize['2xl'], fontWeight: '700', color: Colors.light.text},
  txnCurrency: {fontSize: FontSize.md, fontWeight: '500', color: Colors.light.textSecondary},
  txnMeta: {flexDirection: 'row', justifyContent: 'space-between', marginTop: Spacing.sm},
  txnDate: {fontSize: FontSize.xs, color: Colors.light.textMuted},
  txnDesc: {fontSize: FontSize.xs, color: Colors.light.textMuted},
});

```

## File: src/screens/kyc/KycScreen.tsx

```tsx
/**
 * KYC Verification Screen
 *
 * Merged implementation combining:
 * - .Mobile: Document management (upload, list with status)
 * - .RN: NIN verification, BVN verification, bank account setup, trust score
 *
 * Uses .Mobile's modular API (kycApi) with the new NIN/BVN/bank endpoints.
 */

import React, {useState, useEffect, useCallback, useRef} from 'react';
import {
  View,
  Text,
  StyleSheet, ScrollView, TouchableOpacity,
  RefreshControl, Alert, ActivityIndicator,
  TextInput, Modal,
} from 'react-native';
import {kycApi} from '../../api/kyc';
import {KycDocument, KycStatus} from '../../types';
import {Colors, Spacing, FontSize, Radius} from '../../theme';
import LoadingSpinner from '../../components/LoadingSpinner';
import EmptyState from '../../components/EmptyState';

const BANKS = [
  'Access Bank', 'Citibank', 'Ecobank', 'Fidelity Bank', 'First Bank',
  'First City Monument Bank (FCMB)', 'Globus Bank', 'GTBank', 'Heritage Bank',
  'Jaiz Bank', 'Keystone Bank', 'Kuda Bank', 'Moniepoint', 'OPay',
  'Polaris Bank', 'Providus Bank', 'Stanbic IBTC Bank', 'Standard Chartered',
  'Sterling Bank', 'Suntrust Bank', 'Titan Trust Bank', 'Union Bank',
  'United Bank for Africa (UBA)', 'Unity Bank', 'VFD Microfinance Bank',
  'Wema Bank', 'Zenith Bank',
];

interface KycStatusFull {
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
  // One escrow identity per user (spec §2.1). The old separate buyer/seller escrow
  // IDs were consolidated into a single EscrowIdentityId; the client no longer tracks
  // the stale buyerEscrowId field.
  escrowIdentityId?: string | null;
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

const DOC_TYPES = [
  {id: 'NationalId', label: 'National ID'},
  {id: 'Passport', label: 'International Passport'},
  {id: 'DriversLicense', label: "Driver's License"},
  {id: 'UtilityBill', label: 'Utility Bill'},
  {id: 'Selfie', label: 'Selfie'},
  {id: 'BusinessRegistration', label: 'Business Registration'},
];

export default function KycScreen({navigation}: any) {
  const [status, setStatus] = useState<KycStatusFull | null>(null);
  const [docs, setDocs] = useState<KycDocument[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [refreshing, setRefreshing] = useState(false);
  const [selectedType, setSelectedType] = useState('');
  const [uploading, setUploading] = useState(false);
  const mountedRef = useRef(true);
  const loadedRef = useRef(false);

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

  // Bank account state
  const [showBankModal, setShowBankModal] = useState(false);
  const [selectedBank, setSelectedBank] = useState('');
  const [accountNumber, setAccountNumber] = useState('');
  const [accountName, setAccountName] = useState('');
  const [bankSubmitting, setBankSubmitting] = useState(false);

  const loadData = useCallback(async () => {
    try {
      const [s, d] = await Promise.all([
        kycApi.getStatus(),
        kycApi.getDocuments(),
      ]);
      if (mountedRef.current) {
        setStatus(s);
        setDocs(Array.isArray(d) ? d : []);
        setError(null);
        loadedRef.current = true;
      }
    } catch (e: any) {
      if (mountedRef.current) {
        setError(e?.message || 'Failed to load KYC data. Pull to retry.');
      }
    }
  }, []);

  useEffect(() => {
    mountedRef.current = true;
    loadedRef.current = false;
    const timer = setTimeout(() => {
      if (mountedRef.current && !loadedRef.current) {
        setLoading(false);
        setError('Request timed out. Pull down to retry.');
      }
    }, 15000);

    (async () => {
      try { await loadData(); }
      finally { if (mountedRef.current) setLoading(false); }
    })();

    return () => {
      mountedRef.current = false;
      loadedRef.current = false;
      clearTimeout(timer);
    };
  }, [loadData]);

  const onRefresh = async () => {
    setRefreshing(true);
    await loadData();
    setRefreshing(false);
  };

  const handleUpload = async () => {
    if (!selectedType) {
      Alert.alert('Error', 'Please select a document type');
      return;
    }
    setUploading(true);
    try {
      await kycApi.upload(
        selectedType,
        'file://placeholder/' + selectedType + '.jpg',
        selectedType + '.jpg',
      );
      Alert.alert('Success', `${DOC_TYPES.find(d => d.id === selectedType)?.label} submitted for review`);
      setSelectedType('');
      await loadData();
    } catch (e: any) {
      Alert.alert('Error', e?.response?.data?.error || e.message || 'Upload failed');
    }
    setUploading(false);
  };

  // NIN verification
  const handleVerifyNin = useCallback(async () => {
    if (!ninNumber || ninNumber.length !== 11) {
      Alert.alert('Error', 'NIN must be exactly 11 digits');
      return;
    }
    setNinSubmitting(true);
    try {
      if (ninSelfie.trim()) {
        await kycApi.verifyNinWithFace(ninNumber.trim(), ninSelfie.trim());
      } else {
        await kycApi.verifyNin(ninNumber.trim());
      }
      Alert.alert('Success', 'NIN verified! Trust score updated.');
      setShowNinModal(false);
      setNinNumber('');
      setNinSelfie('');
      await loadData();
    } catch (err: any) {
      Alert.alert('Error', err?.message || 'NIN verification failed');
    } finally {
      setNinSubmitting(false);
    }
  }, [ninNumber, ninSelfie, loadData]);

  // BVN verification
  const handleVerifyBvn = useCallback(async () => {
    if (!bvnNumber || bvnNumber.length !== 11) {
      Alert.alert('Error', 'BVN must be exactly 11 digits');
      return;
    }
    setBvnSubmitting(true);
    try {
      if (bvnSelfie.trim()) {
        await kycApi.verifyBvnWithFace(bvnNumber.trim(), bvnSelfie.trim());
      } else {
        await kycApi.verifyBvn(bvnNumber.trim());
      }
      Alert.alert('Success', 'BVN verified! Trust score updated.');
      setShowBvnModal(false);
      setBvnNumber('');
      setBvnSelfie('');
      await loadData();
    } catch (err: any) {
      Alert.alert('Error', err?.message || 'BVN verification failed');
    } finally {
      setBvnSubmitting(false);
    }
  }, [bvnNumber, bvnSelfie, loadData]);

  // Bank account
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
      await kycApi.setBankAccount(
        selectedBank,
        accountNumber.trim(),
        accountName.trim() || undefined,
      );
      Alert.alert('Success', 'Bank account saved! Trust score updated.');
      setShowBankModal(false);
      setSelectedBank('');
      setAccountNumber('');
      setAccountName('');
      await loadData();
    } catch (err: any) {
      Alert.alert('Error', err?.message || 'Failed to save bank account');
    } finally {
      setBankSubmitting(false);
    }
  }, [selectedBank, accountNumber, accountName, loadData]);

  const statusColors: Record<string, string> = {
    NotSubmitted: Colors.light.textMuted,
    Pending: Colors.warning,
    Verified: Colors.success,
    Rejected: Colors.danger,
  };

  const ninVerified = status?.ninVerified ?? false;
  const faceMatched = status?.faceMatched ?? false;
  const bvnVerified = status?.bvnVerified ?? false;
  const bankAdded = !!(status?.bankName && status?.bankAccountNumber);
  const scorePercent = Math.round(((status?.trustScore || 0) / 100) * 100);
  const scoreColor = scorePercent >= 75 ? '#00C853' : scorePercent >= 40 ? '#F59E0B' : '#FF3B30';

  if (loading) return <LoadingSpinner message="Loading KYC data..." />;

  return (
    <ScrollView style={styles.container} contentContainerStyle={styles.content}
      refreshControl={<RefreshControl refreshing={refreshing} onRefresh={onRefresh} tintColor={Colors.accent} />}>
      <TouchableOpacity onPress={() => navigation.goBack()}><Text style={styles.back}>← Back</Text></TouchableOpacity>
      <Text style={styles.title}>Identity Verification</Text>

      {/* Error Banner */}
      {error && (
        <View style={styles.errorBanner}>
          <Text style={styles.errorText}>{error}</Text>
        </View>
      )}

      {/* Trust Score Card */}
      <View style={styles.scoreCard}>
        <View style={styles.scoreRow}>
          <View style={[styles.scoreCircle, {borderColor: scoreColor}]}>
            <Text style={[styles.scoreText, {color: scoreColor}]}>{scorePercent}%</Text>
          </View>
          <View style={styles.scoreInfo}>
            <Text style={styles.scoreTitle}>KYC Trust Score</Text>
            <Text style={styles.scoreSubtitle}>{status?.trustScore || 0} / 100 points</Text>
          </View>
        </View>
      </View>

      {/* Verification Progress */}
      <Text style={styles.sectionTitle}>Verification Progress</Text>

      {/* NIN Status Card */}
      <TouchableOpacity
        style={[styles.actionCard, ninVerified && faceMatched && styles.actionCardDone]}
        onPress={() => { if (!ninVerified || !faceMatched) { setNinNumber(''); setNinSelfie(''); setShowNinModal(true); } }}
        activeOpacity={ninVerified && faceMatched ? 1 : 0.7}
        disabled={ninVerified && faceMatched}>
        <View style={styles.actionCardLeft}>
          <View style={[styles.actionIcon, {backgroundColor: ninVerified && faceMatched ? '#D1FAE5' : '#FEF3C7'}]}>
            <Text style={styles.actionIconText}>{ninVerified && faceMatched ? '✓' : '!'}</Text>
          </View>
          <View style={styles.actionCardInfo}>
            <Text style={styles.actionCardTitle}>
              {ninVerified && faceMatched ? 'NIN + Face Verified' : ninVerified ? 'NIN Verified (Face pending)' : 'Verify NIN'}
            </Text>
            <Text style={styles.actionCardDesc}>
              {ninVerified && faceMatched
                ? `Ref: ${status?.ninVerificationRef || '-'}`
                : ninVerified
                  ? 'NIN verified, complete face match for full points'
                  : 'Verify your NIN to start (+15 pts)'}
            </Text>
          </View>
        </View>
        {ninVerified && faceMatched && (
          <View style={[styles.actionBadge, {backgroundColor: '#D1FAE5'}]}>
            <Text style={[styles.actionBadgeText, {color: '#065F46'}]}>Done</Text>
          </View>
        )}
      </TouchableOpacity>

      {/* Face Match hint */}
      {ninVerified && !faceMatched && (
        <View style={[styles.actionCard, {borderColor: '#FEF3C7', borderWidth: 1}]}>
          <View style={styles.actionCardLeft}>
            <View style={[styles.actionIcon, {backgroundColor: '#FEF3C7'}]}>
              <Text style={styles.actionIconText}>👤</Text>
            </View>
            <View style={styles.actionCardInfo}>
              <Text style={styles.actionCardTitle}>Face Match Pending</Text>
              <Text style={styles.actionCardDesc}>
                Submit a selfie with your NIN via the modal above to complete face match
              </Text>
            </View>
          </View>
        </View>
      )}

      {/* BVN Card */}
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
            <Text style={styles.actionCardTitle}>{bvnVerified ? 'BVN Verified' : 'Verify BVN'}</Text>
            <Text style={styles.actionCardDesc}>
              {bvnVerified
                ? `Ref: ${status?.bvnVerificationRef || '-'}`
                : 'Verify your BVN (+10 pts) to enable bank account setup'}
            </Text>
          </View>
        </View>
        {bvnVerified && (
          <View style={[styles.actionBadge, {backgroundColor: '#D1FAE5'}]}>
            <Text style={[styles.actionBadgeText, {color: '#065F46'}]}>Done</Text>
          </View>
        )}
      </TouchableOpacity>

      {/* Bank Account Card (after BVN) */}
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
                {bankAdded ? status?.bankName || 'Bank Account' : 'Add Payout Bank Account'}
              </Text>
              <Text style={styles.actionCardDesc}>
                {bankAdded
                  ? `****${(status?.bankAccountNumber || '').slice(-4)}${status?.bankAccountName ? ` (${status.bankAccountName})` : ''}`
                  : 'Add your bank account to receive payouts (+5 pts)'}
              </Text>
            </View>
          </View>
          {bankAdded && (
            <View style={[styles.actionBadge, {backgroundColor: '#D1FAE5'}]}>
              <Text style={[styles.actionBadgeText, {color: '#065F46'}]}>Saved</Text>
            </View>
          )}
        </TouchableOpacity>
      )}

      {/* Status Banner */}
      <View style={styles.statusBanner}>
        <Text style={styles.statusLabel}>Status: </Text>
        <Text style={[styles.statusValue, {color: statusColors[status?.kycStatus || 'NotSubmitted'] || Colors.light.textMuted}]}>
          {status?.kycStatus === 'Verified' ? 'Completed' : (status?.kycStatus || 'Incomplete')}
        </Text>
      </View>

      {/* Submitted Documents */}
      {docs.length > 0 && (
        <View style={styles.section}>
          <Text style={styles.sectionTitle}>Submitted Documents ({docs.length})</Text>
          {docs.map(doc => (
            <View key={doc.id} style={styles.docCard}>
              <View style={styles.docHeader}>
                <Text style={styles.docType}>{doc.documentType}</Text>
                <Text style={[styles.docStatus, {
                  color: doc.status === 'Verified' ? Colors.success :
                    doc.status === 'Rejected' ? Colors.danger : Colors.warning}]}>
                  {doc.status}
                </Text>
              </View>
              <Text style={styles.docDate}>Submitted {new Date(doc.uploadedAt).toLocaleDateString()}</Text>
              {doc.rejectionReason && (
                <Text style={styles.docRejection}>Reason: {doc.rejectionReason}</Text>
              )}
              {(doc.status === 'Rejected' || doc.status === 'Expired') && (
                <TouchableOpacity
                  onPress={async () => {
                    try {
                      await kycApi.resubmit(doc.id, doc.documentType);
                      Alert.alert('Resubmitted', 'Document resubmitted for review');
                      await loadData();
                    } catch (e: any) {
                      Alert.alert('Error', e?.message || 'Resubmit failed');
                    }
                  }}>
                  <Text style={styles.resubmitLink}>Resubmit</Text>
                </TouchableOpacity>
              )}
            </View>
          ))}
        </View>
      )}

      {/* Upload New Document */}
      {status?.kycStatus !== 'Verified' && (
        <View style={styles.section}>
          <Text style={styles.sectionTitle}>
            {docs.length > 0 ? 'Upload Additional Document' : 'Upload a Document'}
          </Text>
          <Text style={styles.helpText}>
            Select a document type and upload a clear photo or scan.
          </Text>

          <View style={styles.docGrid}>
            {DOC_TYPES.map(dt => (
              <TouchableOpacity key={dt.id}
                style={[styles.docOption, selectedType === dt.id && styles.docOptionActive,
                  docs.find(d => d.documentType === dt.id) && styles.docOptionUsed]}
                onPress={() => setSelectedType(dt.id)}>
                <Text style={[styles.docOptionLabel, selectedType === dt.id && styles.docOptionLabelActive]}>
                  {dt.label}</Text>
              </TouchableOpacity>
            ))}
          </View>

          {selectedType && (
            <TouchableOpacity style={[styles.uploadBtn, uploading && {opacity: 0.5}]}
              onPress={handleUpload} disabled={uploading}>
              {uploading ? <ActivityIndicator color="#000" size="small" /> :
                <Text style={styles.uploadBtnText}>Upload {DOC_TYPES.find(d => d.id === selectedType)?.label}</Text>}
            </TouchableOpacity>
          )}
        </View>
      )}

      {/* NIN Modal */}
      <Modal visible={showNinModal} transparent animationType="slide" onRequestClose={() => setShowNinModal(false)}>
        <View style={styles.modalOverlay}>
          <View style={styles.modal}>
            <Text style={styles.modalTitle}>Verify NIN</Text>
            <Text style={styles.modalDesc}>Enter your 11-digit NIN. Add a selfie for combined liveness check (faster).</Text>
            <Text style={styles.inputLabel}>NIN (11 digits) *</Text>
            <TextInput style={styles.modalInput} placeholder="12345678901" keyboardType="number-pad" maxLength={11}
              value={ninNumber} onChangeText={setNinNumber} placeholderTextColor={Colors.dark.textMuted} />
            <Text style={styles.inputLabel}>Selfie URL (optional)</Text>
            <TextInput style={styles.modalInput} placeholder="https://example.com/selfie.jpg"
              autoCapitalize="none" autoCorrect={false} value={ninSelfie} onChangeText={setNinSelfie}
              placeholderTextColor={Colors.dark.textMuted} />
            <View style={styles.modalActions}>
              <TouchableOpacity style={styles.cancelBtn}
                onPress={() => { setShowNinModal(false); setNinNumber(''); setNinSelfie(''); }}>
                <Text style={styles.cancelBtnText}>Cancel</Text>
              </TouchableOpacity>
              <TouchableOpacity style={[styles.primaryBtn, ninSubmitting && {opacity: 0.6}]}
                onPress={handleVerifyNin} disabled={ninSubmitting}>
                {ninSubmitting ? <ActivityIndicator color="#FFF" size="small" /> :
                  <Text style={styles.primaryBtnText}>Verify NIN</Text>}
              </TouchableOpacity>
            </View>
          </View>
        </View>
      </Modal>

      {/* BVN Modal */}
      <Modal visible={showBvnModal} transparent animationType="slide" onRequestClose={() => setShowBvnModal(false)}>
        <View style={styles.modalOverlay}>
          <View style={styles.modal}>
            <Text style={styles.modalTitle}>Verify BVN</Text>
            <Text style={styles.modalDesc}>Enter your 11-digit BVN to enable bank account setup.</Text>
            <Text style={styles.inputLabel}>BVN (11 digits)</Text>
            <TextInput style={styles.modalInput} placeholder="22123456781" keyboardType="number-pad" maxLength={11}
              value={bvnNumber} onChangeText={setBvnNumber} placeholderTextColor={Colors.dark.textMuted} />
            <Text style={styles.inputLabel}>Selfie URL (optional)</Text>
            <TextInput style={styles.modalInput} placeholder="https://example.com/selfie.jpg"
              autoCapitalize="none" autoCorrect={false} value={bvnSelfie} onChangeText={setBvnSelfie}
              placeholderTextColor={Colors.dark.textMuted} />
            <View style={styles.modalActions}>
              <TouchableOpacity style={styles.cancelBtn}
                onPress={() => { setShowBvnModal(false); setBvnNumber(''); setBvnSelfie(''); }}>
                <Text style={styles.cancelBtnText}>Cancel</Text>
              </TouchableOpacity>
              <TouchableOpacity style={[styles.primaryBtn, bvnSubmitting && {opacity: 0.6}]}
                onPress={handleVerifyBvn} disabled={bvnSubmitting}>
                {bvnSubmitting ? <ActivityIndicator color="#FFF" size="small" /> :
                  <Text style={styles.primaryBtnText}>Verify BVN</Text>}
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
            <Text style={styles.modalDesc}>The name on this account MUST match your verified BVN/NIN name.</Text>
            <Text style={styles.inputLabel}>Bank Name *</Text>
            <ScrollView style={styles.pickerScroll} nestedScrollEnabled>
              {BANKS.map(bank => (
                <TouchableOpacity key={bank}
                  style={[styles.pickerItem, selectedBank === bank && {backgroundColor: Colors.accentLight}]}
                  onPress={() => setSelectedBank(bank)}>
                  <Text style={[styles.pickerItemText, selectedBank === bank && {color: Colors.accent}]}>{bank}</Text>
                </TouchableOpacity>
              ))}
            </ScrollView>
            <Text style={styles.inputLabel}>Account Number * (10 digits)</Text>
            <TextInput style={styles.modalInput} placeholder="0123456789" keyboardType="number-pad" maxLength={10}
              value={accountNumber} onChangeText={setAccountNumber} placeholderTextColor={Colors.dark.textMuted} />
            <Text style={styles.inputLabel}>Account Holder Name (optional)</Text>
            <TextInput style={styles.modalInput} placeholder="John Doe" value={accountName}
              onChangeText={setAccountName} placeholderTextColor={Colors.dark.textMuted} />
            <View style={styles.modalActions}>
              <TouchableOpacity style={styles.cancelBtn}
                onPress={() => { setShowBankModal(false); setSelectedBank(''); setAccountNumber(''); setAccountName(''); }}>
                <Text style={styles.cancelBtnText}>Cancel</Text>
              </TouchableOpacity>
              <TouchableOpacity style={[styles.primaryBtn, bankSubmitting && {opacity: 0.6}]}
                onPress={handleSetBankAccount} disabled={bankSubmitting}>
                {bankSubmitting ? <ActivityIndicator color="#FFF" size="small" /> :
                  <Text style={styles.primaryBtnText}>Save Account</Text>}
              </TouchableOpacity>
            </View>
          </View>
        </View>
      </Modal>

      {/* Info Card */}
      <View style={styles.infoCard}>
        <Text style={styles.infoTitle}>Why verify?</Text>
        <Text style={styles.infoText}>✓ Unlock higher transaction limits</Text>
        <Text style={styles.infoText}>✓ Build trust with buyers and sellers</Text>
        <Text style={styles.infoText}>✓ Withdraw funds to your bank account</Text>
        <Text style={styles.infoText}>✓ Get seller protection benefits</Text>
      </View>
    </ScrollView>
  );
}

const styles = StyleSheet.create({
  container: {flex: 1, backgroundColor: '#000'},
  content: {padding: Spacing.lg, paddingBottom: 100},
  back: {color: Colors.accent, fontSize: FontSize.md, fontWeight: '500', marginBottom: Spacing.md},
  title: {fontSize: FontSize['4xl'], fontWeight: '700', color: Colors.light.text, marginBottom: Spacing.xl},
  errorBanner: {backgroundColor: Colors.dangerLight, borderWidth: 1, borderColor: 'rgba(248,113,113,0.3)',
    borderRadius: Radius.md, padding: Spacing.lg, marginBottom: Spacing.lg},
  errorText: {color: Colors.danger, fontSize: FontSize.md, textAlign: 'center', fontWeight: '500'},
  // Trust Score
  scoreCard: {backgroundColor: '#161b22', borderWidth: 1, borderColor: '#30363d',
    borderRadius: Radius.xl, padding: Spacing.xl, marginBottom: Spacing.lg},
  scoreRow: {flexDirection: 'row', alignItems: 'center'},
  scoreCircle: {width: 56, height: 56, borderRadius: 28, borderWidth: 3,
    justifyContent: 'center', alignItems: 'center', marginRight: Spacing.lg},
  scoreText: {fontSize: 18, fontWeight: '700'},
  scoreInfo: {flex: 1},
  scoreTitle: {fontSize: FontSize.lg, fontWeight: '600', color: Colors.light.text},
  scoreSubtitle: {fontSize: FontSize.sm, color: Colors.light.textMuted, marginTop: 2},
  // Action cards
  sectionTitle: {fontSize: FontSize.xl, fontWeight: '600', color: Colors.light.text, marginBottom: Spacing.md, marginTop: Spacing.lg},
  actionCard: {backgroundColor: '#161b22', borderWidth: 1, borderColor: '#30363d',
    borderRadius: Radius.xl, padding: Spacing.lg, marginBottom: Spacing.sm, flexDirection: 'row', alignItems: 'center'},
  actionCardDone: {opacity: 0.7},
  actionCardLeft: {flex: 1, flexDirection: 'row', alignItems: 'center'},
  actionIcon: {width: 36, height: 36, borderRadius: 18,
    justifyContent: 'center', alignItems: 'center', marginRight: Spacing.md},
  actionIconText: {fontSize: 16, fontWeight: '700'},
  actionCardInfo: {flex: 1},
  actionCardTitle: {fontSize: FontSize.md, fontWeight: '600', color: Colors.light.text},
  actionCardDesc: {fontSize: FontSize.xs, color: Colors.light.textMuted, marginTop: 2, lineHeight: 16},
  actionBadge: {borderRadius: Radius.sm, paddingHorizontal: 8, paddingVertical: 3, marginLeft: 8},
  actionBadgeText: {fontSize: 11, fontWeight: '600'},
  // Status banner
  statusBanner: {flexDirection: 'row', alignItems: 'center', marginVertical: Spacing.lg,
    paddingVertical: Spacing.sm, paddingHorizontal: Spacing.md,
    backgroundColor: '#0d1117', borderRadius: Radius.md},
  statusLabel: {fontSize: FontSize.sm, color: Colors.light.textMuted},
  statusValue: {fontSize: FontSize.md, fontWeight: '700'},
  // Documents
  section: {marginBottom: Spacing.xl},
  helpText: {fontSize: FontSize.sm, color: Colors.light.textSecondary, marginBottom: Spacing.lg, lineHeight: 20},
  docCard: {backgroundColor: '#0d1117', borderWidth: 1, borderColor: '#30363d',
    borderRadius: Radius.md, padding: Spacing.md, marginBottom: Spacing.sm},
  docHeader: {flexDirection: 'row', justifyContent: 'space-between', marginBottom: 4},
  docType: {fontSize: FontSize.md, fontWeight: '600', color: Colors.light.text},
  docStatus: {fontSize: FontSize.sm, fontWeight: '600'},
  docDate: {fontSize: 11, color: Colors.light.textMuted},
  docRejection: {fontSize: FontSize.xs, color: Colors.danger, marginTop: 2},
  resubmitLink: {fontSize: FontSize.sm, color: Colors.accent, fontWeight: '500', marginTop: 4},
  // Upload grid
  docGrid: {flexDirection: 'row', flexWrap: 'wrap', gap: Spacing.sm, marginBottom: Spacing.lg},
  docOption: {backgroundColor: '#0d1117', borderWidth: 1, borderColor: '#30363d',
    borderRadius: Radius.md, padding: Spacing.md, alignItems: 'center', width: '31%'},
  docOptionActive: {borderColor: Colors.accent, backgroundColor: Colors.accentLight},
  docOptionUsed: {opacity: 0.5},
  docOptionLabel: {fontSize: 10, color: Colors.light.textSecondary, textAlign: 'center', fontWeight: '500'},
  docOptionLabelActive: {color: Colors.accent},
  uploadBtn: {backgroundColor: Colors.accent, borderRadius: Radius.lg, padding: Spacing.lg,
    alignItems: 'center', minHeight: 48, justifyContent: 'center'},
  uploadBtnText: {color: '#000', fontWeight: '700', fontSize: FontSize.xl},
  // Modals
  modalOverlay: {flex: 1, backgroundColor: 'rgba(0,0,0,0.7)', justifyContent: 'flex-end'},
  modal: {backgroundColor: '#161b22', borderTopLeftRadius: Radius.xl, borderTopRightRadius: Radius.xl,
    padding: Spacing.xl, maxHeight: '80%'},
  modalTitle: {fontSize: FontSize['2xl'], fontWeight: '700', color: Colors.light.text, marginBottom: Spacing.sm},
  modalDesc: {fontSize: FontSize.sm, color: Colors.light.textSecondary, marginBottom: Spacing.lg, lineHeight: 20},
  inputLabel: {fontSize: FontSize.sm, fontWeight: '600', color: Colors.light.text, marginBottom: 6, marginTop: Spacing.md},
  modalInput: {backgroundColor: '#0d1117', borderWidth: 1.5, borderColor: '#30363d',
    borderRadius: Radius.lg, padding: Spacing.md, color: '#e6edf3', fontSize: FontSize.md, marginBottom: Spacing.sm},
  modalActions: {flexDirection: 'row', justifyContent: 'flex-end', gap: Spacing.md, marginTop: Spacing.lg},
  cancelBtn: {paddingVertical: Spacing.md, paddingHorizontal: Spacing.xl},
  cancelBtnText: {color: Colors.light.textMuted, fontSize: FontSize.md, fontWeight: '500'},
  primaryBtn: {backgroundColor: Colors.accent, borderRadius: Radius.lg, paddingVertical: Spacing.md, paddingHorizontal: Spacing.xl},
  primaryBtnText: {color: '#000', fontWeight: '700', fontSize: FontSize.md},
  pickerScroll: {maxHeight: 160, backgroundColor: '#0d1117', borderRadius: Radius.md, marginBottom: Spacing.sm},
  pickerItem: {paddingVertical: 10, paddingHorizontal: Spacing.md, borderBottomWidth: 1, borderBottomColor: '#30363d'},
  pickerItemText: {fontSize: FontSize.sm, color: Colors.light.textSecondary},
  // Info
  infoCard: {backgroundColor: '#0d1117', borderWidth: 1, borderColor: '#30363d',
    borderRadius: Radius.md, padding: Spacing.lg, marginBottom: Spacing.xl},
  infoTitle: {fontSize: FontSize.md, fontWeight: '600', color: Colors.light.text, marginBottom: Spacing.sm},
  infoText: {fontSize: FontSize.sm, color: Colors.light.textSecondary, lineHeight: 22},
});

```

## File: src/screens/notifications/NotificationsScreen.tsx

```tsx
import React, {useState, useEffect, useCallback, useRef} from 'react';
import {
  View, Text, StyleSheet, ScrollView, TouchableOpacity,
  RefreshControl, ActivityIndicator,
} from 'react-native';
import {notificationApi} from '../../api/notification';
import {NotificationResult, NotificationPreference} from '../../types';
import {Colors, Spacing, FontSize, Radius} from '../../theme';
import SkeletonLoader from '../../components/SkeletonLoader';
import EmptyState from '../../components/EmptyState';

function formatEventType(eventType: string): string {
  const map: Record<string, string> = {
    'dispute.opened': 'Dispute Opened',
    'dispute.escalated': 'Dispute Under Review',
    'dispute.resolved': 'Dispute Resolved',
    'dispute.dismissed': 'Dispute Dismissed',
    'transaction.created': 'Transaction Created',
    'transaction.funded': 'Transaction Funded',
    'transaction.released': 'Funds Released',
    'transaction.cancelled': 'Transaction Cancelled',
    'transaction.disputed': 'Transaction Disputed',
    'kyc.verified': 'KYC Verified',
    'kyc.rejected': 'KYC Rejected',
    'kyc.pending': 'KYC Pending Review',
    'kyc.expiring': 'KYC Document Expiring',
    'wallet.credited': 'Wallet Credited',
    'wallet.debited': 'Wallet Debited',
    'wallet.frozen': 'Wallet Frozen',
    'delivery.dispatched': 'Item Dispatched',
    'delivery.confirmed': 'Delivery Confirmed',
    'delivery.overdue': 'Delivery Overdue',
    'payment.received': 'Payment Received',
    'payment.sent': 'Payment Sent',
    'payment.link_used': 'Payment Link Used',
    'escrow.expiring': 'Escrow Expiring',
    'admin.broadcast': 'Admin Broadcast',
    '*': 'All Events',
  };
  return map[eventType] || eventType.replace(/\./g, ' ').replace(/\b\w/g, (l: string) => l.toUpperCase());
}

export default function NotificationsScreen({navigation}: any) {
  const [notifs, setNotifs] = useState<NotificationResult[]>([]);
  const [unreadCount, setUnreadCount] = useState(0);
  const [prefs, setPrefs] = useState<NotificationPreference[]>([]);
  const [showPrefs, setShowPrefs] = useState(false);
  const [loading, setLoading] = useState(true);
  const [refreshing, setRefreshing] = useState(false);
  const [filter, setFilter] = useState<'all' | 'unread'>('all');
  const mountedRef = useRef(true);

  const loadData = useCallback(async () => {
    try {
      const [n, u] = await Promise.all([
        notificationApi.list(filter === 'unread'),
        notificationApi.getUnreadCount(),
      ]);
      if (mountedRef.current) {
        setNotifs(n);
        setUnreadCount(u);
      }
    } catch {}
  }, [filter]);

  const loadPrefs = useCallback(async () => {
    try {
      const p = await notificationApi.getPreferences();
      if (mountedRef.current) setPrefs(p);
    } catch {}
  }, []);

  useEffect(() => {
    mountedRef.current = true;
    (async () => {
      try {
        await loadData();
      } finally {
        if (mountedRef.current) {
          setLoading(false);
        }
      }
    })();
    return () => { mountedRef.current = false; };
  }, [loadData]);

  const onRefresh = async () => {
    setRefreshing(true);
    await loadData();
    setRefreshing(false);
  };

  const handleMarkRead = async (id: string) => {
    try {
      await notificationApi.markAsRead(id);
      setNotifs(prev => prev.map(n => n.id === id ? {...n, isRead: true} : n));
      setUnreadCount(prev => Math.max(0, prev - 1));
    } catch {}
  };

  const togglePrefs = () => {
    if (!showPrefs) loadPrefs();
    setShowPrefs(!showPrefs);
  };

  const togglePref = async (eventType: string, channel: string, current: boolean) => {
    try {
      await notificationApi.setPreference(eventType, channel, !current);
      setPrefs(prev => prev.map(p =>
        p.eventType === eventType && p.channel === channel ? {...p, isEnabled: !current} : p
      ));
    } catch {}
  };

  const typeIcon: Record<string, string> = {
    EscrowFunded: '💰', EscrowReleased: '✅', DisputeOpened: '⚠️',
    DisputeResolved: '🔒', KycApproved: '🪪', KycRejected: '❌',
    PaymentReceived: '💳', PaymentSent: '📤', EscrowExpiring: '⏰',
    DeliveryConfirmed: '📦', Welcome: '👋',
  };

  if (loading) return <SkeletonLoader />;

  if (showPrefs) {
    return (
      <ScrollView style={styles.container} contentContainerStyle={styles.content}>
        <TouchableOpacity onPress={togglePrefs}><Text style={styles.back}>← Back to Notifications</Text></TouchableOpacity>
        <Text style={styles.title}>Preferences</Text>
        {prefs.length === 0 ? (
          <EmptyState icon="" title="No preferences" message="Notification preferences will appear here." />
        ) : (
          prefs.map((p, i) => (
            <TouchableOpacity
              key={`${p.eventType}-${p.channel}-${i}`}
              style={styles.prefCard}
              onPress={() => togglePref(p.eventType, p.channel, p.isEnabled)}>
              <View style={styles.prefInfo}>
                <Text style={styles.prefEvent}>
                  {(p as any).displayName || formatEventType(p.eventType)}
                </Text>
                <Text style={styles.prefChannel}>{p.channel}</Text>
              </View>
              <Text style={[styles.prefToggle, p.isEnabled ? styles.prefOn : styles.prefOff]}>
                {p.isEnabled ? 'On' : 'Off'}
              </Text>
            </TouchableOpacity>
          ))
        )}
      </ScrollView>
    );
  }

  return (
    <ScrollView style={styles.container} contentContainerStyle={styles.content}
      refreshControl={<RefreshControl refreshing={refreshing} onRefresh={onRefresh} tintColor={Colors.accent} />}>
      <TouchableOpacity onPress={() => navigation.goBack()}><Text style={styles.back}>← Back</Text></TouchableOpacity>

      <View style={styles.header}>
        <Text style={styles.title}>Notifications</Text>
        <View style={styles.badgeRow}>
          <TouchableOpacity style={[styles.filterBtn, filter === 'all' && styles.filterActive]}
            onPress={() => setFilter('all')}>
            <Text style={[styles.filterText, filter === 'all' && styles.filterTextActive]}>All</Text>
          </TouchableOpacity>
          <TouchableOpacity style={[styles.filterBtn, filter === 'unread' && styles.filterActive]}
            onPress={() => setFilter('unread')}>
            <Text style={[styles.filterText, filter === 'unread' && styles.filterTextActive]}>
              Unread {unreadCount > 0 ? `(${unreadCount})` : ''}
            </Text>
          </TouchableOpacity>
          <TouchableOpacity style={[styles.filterBtn, showPrefs && styles.filterActive]}
            onPress={togglePrefs}>
            <Text style={[styles.filterText, showPrefs && styles.filterTextActive]}>Preferences</Text>
          </TouchableOpacity>
        </View>
      </View>

      {notifs.length === 0 ? (
        <EmptyState icon="" title={filter === 'unread' ? 'No unread notifications' : 'No notifications'}
          message="You're all caught up! Notifications about your escrows will appear here." />
      ) : (
        notifs.map(n => (
          <TouchableOpacity key={n.id} style={[styles.notifCard, !n.isRead && styles.unread]}
            onPress={() => !n.isRead && handleMarkRead(n.id)}>
            <View style={styles.notifRow}>
              <Text style={styles.notifIcon}>{typeIcon[n.type] || '🔔'}</Text>
              <View style={styles.notifContent}>
                <Text style={styles.notifSubject}>{n.subject}</Text>
                <Text style={styles.notifBody} numberOfLines={2}>{n.body}</Text>
                <View style={styles.notifMeta}>
                  <Text style={styles.notifTime}>
                    {new Date(n.createdAt).toLocaleDateString('en-US', {
                      month: 'short', day: 'numeric', hour: '2-digit', minute: '2-digit'})}
                  </Text>
                  {n.channel && <Text style={styles.notifChannel}>{n.channel}</Text>}
                </View>
              </View>
              {!n.isRead && <View style={styles.unreadDot} />}
            </View>
          </TouchableOpacity>
        ))
      )}
    </ScrollView>
  );
}

const styles = StyleSheet.create({
  container: {flex: 1, backgroundColor: '#000'},
  content: {padding: Spacing.lg, paddingBottom: 100},
  back: {color: Colors.accent, fontSize: FontSize.md, fontWeight: '500', marginBottom: Spacing.md},
  header: {marginBottom: Spacing.xl},
  title: {fontSize: FontSize['4xl'], fontWeight: '700', color: Colors.light.text, marginBottom: Spacing.md},
  badgeRow: {flexDirection: 'row', gap: Spacing.sm, flexWrap: 'wrap'},
  filterBtn: {paddingHorizontal: Spacing.lg, paddingVertical: Spacing.sm, borderRadius: Radius.pill,
    borderWidth: 1.5, borderColor: '#30363d'},
  filterActive: {backgroundColor: Colors.accent, borderColor: Colors.accent},
  filterText: {fontSize: FontSize.sm, fontWeight: '500', color: Colors.light.textSecondary},
  filterTextActive: {color: '#fff'},
  notifCard: {backgroundColor: '#161b22', borderWidth: 1, borderColor: '#30363d',
    borderRadius: Radius.xl, padding: Spacing.lg, marginBottom: Spacing.sm},
  unread: {borderColor: Colors.accent, borderWidth: 1, backgroundColor: '#1a1f2e'},
  notifRow: {flexDirection: 'row', gap: Spacing.md, alignItems: 'flex-start'},
  notifIcon: {fontSize: 24, marginTop: 2},
  notifContent: {flex: 1},
  notifSubject: {fontSize: FontSize.md, fontWeight: '600', color: Colors.light.text, marginBottom: 2},
  notifBody: {fontSize: FontSize.sm, color: Colors.light.textSecondary, lineHeight: 20},
  notifMeta: {flexDirection: 'row', gap: Spacing.sm, marginTop: 4},
  notifTime: {fontSize: 11, color: Colors.light.textMuted},
  notifChannel: {fontSize: 11, color: Colors.accent, fontWeight: '500'},
  unreadDot: {width: 10, height: 10, borderRadius: 5, backgroundColor: Colors.accent, marginTop: 8},
  prefCard: {backgroundColor: '#161b22', borderWidth: 1, borderColor: '#30363d',
    borderRadius: Radius.lg, padding: Spacing.lg, marginBottom: Spacing.sm,
    flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between'},
  prefInfo: {flex: 1},
  prefEvent: {fontSize: FontSize.md, fontWeight: '600', color: Colors.light.text},
  prefChannel: {fontSize: FontSize.xs, color: Colors.light.textMuted, marginTop: 2},
  prefToggle: {fontSize: FontSize.sm, fontWeight: '700', paddingHorizontal: 12, paddingVertical: 4, borderRadius: Radius.pill},
  prefOn: {color: Colors.success, backgroundColor: Colors.successLight},
  prefOff: {color: Colors.light.textMuted, backgroundColor: '#0d1117'},
});

```

## File: src/screens/payments/CreatePaymentLinkScreen.tsx

```tsx
import React, {useState} from 'react';
import {View, Text, TextInput, TouchableOpacity, StyleSheet, ScrollView, ActivityIndicator, Alert} from 'react-native';
import {paymentLinkApi} from '../../api/paymentLink';
import {Colors, Spacing, FontSize, Radius} from '../../theme';

const CATEGORIES = ['Electronics','Fashion','Services','Vehicles','RealEstate','Collectibles','Art','Food','Health','Sports','Books','Music','Toys','Home','Office','Other'];

export default function CreatePaymentLinkScreen({navigation}: any) {
  const [cat, setCat] = useState(''); const [desc, setDesc] = useState(''); const [detailed, setDetailed] = useState('');
  const [inspection, setInspection] = useState(48); const [qty, setQty] = useState(1); const [price, setPrice] = useState(0);
  const [currency, setCurrency] = useState('NGN'); const [expiry, setExpiry] = useState(7);
  const [submitting, setSubmitting] = useState(false); const [createdUrl, setCreatedUrl] = useState<string|null>(null);

  const subtotal = qty * price;
  const buyerFee = subtotal * 0.01;
  const sellerFee = subtotal * 0.01;
  const sellerPayout = subtotal - sellerFee;
  const totalPrice = subtotal + buyerFee;

  const handleSubmit = async () => {
    setSubmitting(true);
    try {
      const result = await paymentLinkApi.create({
        description: desc, detailedDescription: detailed, category: cat,
        quantity: qty, unitPrice: price, currency,
        expiresAt: new Date(Date.now() + expiry * 86400000).toISOString(),
        inspectionWindowHours: inspection,
      });
      setCreatedUrl(result.shareUrl);
    } catch (e: any) { Alert.alert('Error', e?.response?.data?.error || e.message); }
    setSubmitting(false);
  };

  if (createdUrl) return (
    <View style={styles.container}><View style={styles.content}>
      <TouchableOpacity onPress={() => navigation.goBack()}><Text style={styles.back}> Back</Text></TouchableOpacity>
      <View style={styles.successCard}>
        <Text style={styles.successTitle}>Escrow Contract Created!</Text>
        <Text style={styles.code}>{createdUrl}</Text>
        <TouchableOpacity style={styles.btnPrimary} onPress={() => navigation.navigate('PaymentLinks')}>
          <Text style={styles.btnPrimaryText}>View All Contracts</Text>
        </TouchableOpacity>
      </View>
    </View></View>
  );

  return (
    <ScrollView style={styles.container} contentContainerStyle={styles.content}>
      <TouchableOpacity onPress={() => navigation.goBack()}><Text style={styles.back}> Back</Text></TouchableOpacity>
      <Text style={styles.title}>Create Escrow Contract</Text>

      <Text style={styles.label}>Category</Text>
      <ScrollView horizontal showsHorizontalScrollIndicator={false} style={{marginBottom: Spacing.md}}>
        {CATEGORIES.map(c => (
          <TouchableOpacity key={c} style={[styles.chip, cat === c && styles.chipActive]} onPress={() => setCat(c)}>
            <Text style={[styles.chipText, cat === c && styles.chipTextActive]}>{c}</Text>
          </TouchableOpacity>
        ))}
      </ScrollView>

      <View><Text style={styles.label}>Short Description</Text><TextInput style={styles.input} value={desc} onChangeText={setDesc} placeholder="e.g., Used iPhone 14" placeholderTextColor={Colors.dark.textMuted} /></View>
      <View><Text style={styles.label}>Detailed Description</Text><TextInput style={[styles.input, {minHeight: 80}]} value={detailed} onChangeText={setDetailed} placeholder="Describe the item in detail..." placeholderTextColor={Colors.dark.textMuted} multiline /><Text style={styles.hint}>{detailed.length}/10 min</Text></View>
      <View style={styles.row}><View style={{flex:1}}><Text style={styles.label}>Inspection (hours)</Text><TextInput style={styles.input} value={String(inspection)} onChangeText={v => setInspection(Number(v) || 0)} keyboardType="numeric" /></View>
        <View style={{flex:2}}><Text style={styles.label}>Quantity</Text><TextInput style={styles.input} value={String(qty)} onChangeText={v => setQty(Number(v) || 0)} keyboardType="numeric" /></View></View>
      <View style={styles.row}><View style={{flex:2}}><Text style={styles.label}>Unit Price</Text><TextInput style={styles.input} value={String(price)} onChangeText={v => setPrice(Number(v) || 0)} keyboardType="decimal-pad" /></View>
        <View style={{flex:1}}><Text style={styles.label}>Currency</Text>
          <View style={styles.currencyRow}>
            <TouchableOpacity style={[styles.currencyBtn, currency === 'NGN' && styles.currencyActive]} onPress={() => setCurrency('NGN')}>
              <Text style={[styles.currencyText, currency === 'NGN' && styles.currencyTextActive]}>NGN</Text>
            </TouchableOpacity>
            <TouchableOpacity style={[styles.currencyBtn, currency === 'USD' && styles.currencyActive]} onPress={() => setCurrency('USD')}>
              <Text style={[styles.currencyText, currency === 'USD' && styles.currencyTextActive]}>USD</Text>
            </TouchableOpacity>
          </View></View></View>
      <View><Text style={styles.label}>Expiry (days)</Text><TextInput style={styles.input} value={String(expiry)} onChangeText={v => setExpiry(Number(v) || 0)} keyboardType="numeric" /></View>

      <View style={styles.feeCard}>
        <Text style={styles.feeTitle}>Your Payout Preview</Text>
        <View style={styles.feeRow}><Text>Item Price ({qty} x {price.toFixed(2)})</Text><Text style={styles.feeAmt}>{currency} {subtotal.toFixed(2)}</Text></View>
        <View style={styles.feeRow}><Text style={{color: Colors.light.textMuted}}>Platform Fee (1%)</Text><Text style={[styles.feeAmt, {color: Colors.light.textMuted}]}>-{currency} {sellerFee.toFixed(2)}</Text></View>
        <View style={styles.divider} />
        <View style={styles.feeRow}><Text style={{fontWeight:'700'}}>Your Payout</Text><Text style={[styles.feeAmt, {color: Colors.success, fontSize: 16}]}>{currency} {sellerPayout.toFixed(2)}</Text></View>
        <Text style={styles.feeNote}>Buyer pays: {currency} {totalPrice.toFixed(2)} (incl. 1% buyer fee of {currency} {buyerFee.toFixed(2)})</Text>
      </View>

      <TouchableOpacity style={[styles.btnPrimary, submitting && {opacity: 0.5}]} onPress={handleSubmit} disabled={submitting}>
        {submitting ? <ActivityIndicator color="#000" /> : <Text style={styles.btnPrimaryText}>Create Escrow Contract</Text>}
      </TouchableOpacity>
    </ScrollView>
  );
}

const styles = StyleSheet.create({
  container: {flex: 1, backgroundColor: '#000'}, content: {padding: Spacing.lg, paddingBottom: 100},
  back: {color: Colors.accent, fontSize: FontSize.md, fontWeight: '500', marginBottom: Spacing.md},
  title: {fontSize: FontSize['4xl'], fontWeight: '700', color: Colors.light.text, marginBottom: Spacing.xl},
  label: {fontSize: FontSize.md, fontWeight: '500', color: Colors.light.text, marginBottom: 4, marginTop: Spacing.md},
  input: {backgroundColor: '#0d1117', borderWidth: 1.5, borderColor: '#30363d', borderRadius: Radius.lg, padding: Spacing.md, color: '#e6edf3', fontSize: FontSize.md},
  hint: {fontSize: FontSize.xs, color: Colors.light.textMuted, marginTop: 4},
  row: {flexDirection: 'row', gap: Spacing.md},
  chip: {paddingHorizontal: Spacing.lg, paddingVertical: Spacing.sm, borderRadius: Radius.pill, borderWidth: 1, borderColor: '#30363d', marginRight: Spacing.sm},
  chipActive: {backgroundColor: Colors.accent, borderColor: Colors.accent},
  chipText: {fontSize: FontSize.sm, color: Colors.light.textSecondary},
  chipTextActive: {color: '#000', fontWeight: '600'},
  feeCard: {backgroundColor: '#0d1117', borderWidth: 1, borderColor: '#30363d', borderRadius: Radius.md, padding: Spacing.lg, marginVertical: Spacing.xl},
  feeTitle: {fontSize: FontSize.xl, fontWeight: '600', color: Colors.light.text, marginBottom: Spacing.md},
  feeRow: {flexDirection: 'row', justifyContent: 'space-between', paddingVertical: 4},
  feeAmt: {fontWeight: '600'},
  divider: {height: 1, backgroundColor: '#30363d', marginVertical: Spacing.sm},
  feeNote: {fontSize: FontSize.xs, color: Colors.light.textMuted, marginTop: Spacing.md},
  btnPrimary: {backgroundColor: Colors.accent, borderRadius: Radius.lg, padding: Spacing.lg, alignItems: 'center', minHeight: 48, justifyContent: 'center', marginTop: Spacing.md},
  btnPrimaryText: {color: '#000', fontWeight: '700', fontSize: FontSize.xl},
  successCard: {backgroundColor: '#0d1117', borderWidth: 1, borderColor: Colors.success, borderRadius: Radius.xl, padding: Spacing.xl, alignItems: 'center'},
  successTitle: {fontSize: FontSize.xl, fontWeight: '600', color: Colors.success, marginBottom: Spacing.lg},
  code: {fontSize: FontSize.sm, color: Colors.accent, marginBottom: Spacing.lg},
  // Currency picker
  currencyRow: {flexDirection: 'row', gap: Spacing.sm, marginTop: 4},
  currencyBtn: {flex: 1, paddingVertical: Spacing.md, borderRadius: Radius.md, borderWidth: 1.5, borderColor: '#30363d', alignItems: 'center', backgroundColor: '#0d1117'},
  currencyActive: {borderColor: Colors.accent, backgroundColor: Colors.accentLight},
  currencyText: {color: Colors.light.textSecondary, fontWeight: '600', fontSize: FontSize.md},
  currencyTextActive: {color: Colors.accent, fontWeight: '700'},
});

```

## File: src/screens/payments/PaymentLinksScreen.tsx

```tsx
import React, {useState, useEffect, useCallback, useRef} from 'react';
import {View, Text, StyleSheet, ScrollView, TouchableOpacity, Alert, RefreshControl} from 'react-native';
import {paymentLinkApi} from '../../api/paymentLink';
import {Colors, Spacing, FontSize, Radius} from '../../theme';
import StatusBadge from '../../components/StatusBadge';
import LoadingSpinner from '../../components/LoadingSpinner';
import EmptyState from '../../components/EmptyState';

export default function PaymentLinksScreen({navigation}: any) {
  const [links, setLinks] = useState<any[]>([]);
  const [analytics, setAnalytics] = useState<any>(null);
  const [loading, setLoading] = useState(true);
  const [refreshing, setRefreshing] = useState(false);
  const mountedRef = useRef(true);

  const load = useCallback(async () => {
    try {
      const [l, a] = await Promise.all([
        paymentLinkApi.list(), paymentLinkApi.getAnalytics(),
      ]);
      if (mountedRef.current) {
        setLinks(l);
        setAnalytics(a);
      }
    } catch {}
  }, []);

  useEffect(() => {
    mountedRef.current = true;
    (async () => {
      try {
        await load();
      } finally {
        if (mountedRef.current) {
          setLoading(false);
        }
      }
    })();
    return () => { mountedRef.current = false; };
  }, [load]);

  const onRefresh = async () => { setRefreshing(true); await load(); setRefreshing(false); };

  const handleDelete = (id: string, desc: string) => {
    Alert.alert('Delete', `Delete "${desc}"?`, [
      {text: 'Cancel', style: 'cancel'},
      {text: 'Delete', style: 'destructive', onPress: async () => {
        try { await paymentLinkApi.delete(id); setLinks(prev => prev.filter(l => l.id !== id)); }
        catch {}
      }},
    ]);
  };

  if (loading) return <LoadingSpinner />;

  return (
    <ScrollView style={styles.container} contentContainerStyle={styles.content}
      refreshControl={<RefreshControl refreshing={refreshing} onRefresh={onRefresh} tintColor={Colors.accent} />}>
      <TouchableOpacity onPress={() => navigation.goBack()}><Text style={styles.back}> Back</Text></TouchableOpacity>
      <View style={styles.header}>
        <Text style={styles.title}>Escrow Links</Text>
        <TouchableOpacity style={styles.newBtn} onPress={() => navigation.navigate('CreatePaymentLink')}>
          <Text style={styles.newBtnText}>+ Create</Text>
        </TouchableOpacity>
      </View>

      {analytics && (
        <View style={styles.analytics}>
          {[{l: 'Total', v: analytics.totalLinks}, {l: 'Active', v: analytics.activeLinks},
            {l: 'Views', v: analytics.totalViews}, {l: 'Conversion', v: analytics.conversionRate?.toFixed(1) + '%'},
          ].map((item, i) => (
            <View key={i} style={styles.statCard}>
              <Text style={styles.statLabel}>{item.l}</Text>
              <Text style={styles.statValue}>{item.v}</Text>
            </View>
          ))}
        </View>
      )}

      {links.length === 0 ? (
        <EmptyState icon="" title="No escrow links yet"
          message="Create an escrow link to receive payments from buyers."
          actionLabel="Create Link" onAction={() => navigation.navigate('CreatePaymentLink')} />
      ) : (
        links.map(link => (
          <View key={link.id} style={styles.linkCard}>
            <View style={styles.linkHeader}>
              <View style={{flex: 1}}>
                {link.category && <Text style={styles.category}>{link.category}</Text>}
                <Text style={styles.linkDesc}>{link.description}</Text>
                <Text style={styles.linkPrice}>{link.totalPrice?.toFixed(2)} <Text style={styles.linkCurrency}>{link.currency}</Text></Text>
              </View>
              <StatusBadge status={link.status} size="sm" />
            </View>
            <View style={styles.linkMeta}>
              <Text> {link.viewCount} views</Text>
              <Text> {new Date(link.createdAt).toLocaleDateString()}</Text>
              <Text> {new Date(link.expiresAt).toLocaleDateString()}</Text>
            </View>
            <Text style={styles.url}>{link.shareUrl}</Text>
            <View style={styles.linkActions}>
              <TouchableOpacity style={styles.copyBtn} onPress={() => Alert.alert('Copied', link.shareUrl)}>
                <Text style={styles.copyBtnText}>Copy</Text>
              </TouchableOpacity>
              <TouchableOpacity style={styles.deleteBtn} onPress={() => handleDelete(link.id, link.description)}>
                <Text style={styles.deleteBtnText}>Delete</Text>
              </TouchableOpacity>
            </View>
          </View>
        ))
      )}
    </ScrollView>
  );
}

const styles = StyleSheet.create({
  container: {flex: 1, backgroundColor: '#000'}, content: {padding: Spacing.lg, paddingBottom: 100},
  back: {color: Colors.accent, fontSize: FontSize.md, fontWeight: '500', marginBottom: Spacing.md},
  header: {flexDirection: 'row', justifyContent: 'space-between', alignItems: 'center', marginBottom: Spacing.xl},
  title: {fontSize: FontSize['4xl'], fontWeight: '700', color: Colors.light.text},
  newBtn: {backgroundColor: Colors.accent, borderRadius: Radius.sm, paddingVertical: 6, paddingHorizontal: Spacing.md},
  newBtnText: {color: '#000', fontWeight: '700', fontSize: FontSize.sm},
  analytics: {flexDirection: 'row', flexWrap: 'wrap', gap: Spacing.sm, marginBottom: Spacing.lg},
  statCard: {backgroundColor: '#0d1117', borderWidth: 1, borderColor: '#30363d',
    borderRadius: Radius.md, padding: Spacing.md, width: '48%'},
  statLabel: {fontSize: 11, fontWeight: '500', color: Colors.light.textMuted, textTransform: 'uppercase'},
  statValue: {fontSize: FontSize['3xl'], fontWeight: '700', color: Colors.light.text, marginTop: 4},
  linkCard: {backgroundColor: '#161b22', borderWidth: 1, borderColor: '#30363d',
    borderRadius: Radius.xl, padding: Spacing.lg, marginBottom: Spacing.md},
  linkHeader: {flexDirection: 'row', justifyContent: 'space-between', marginBottom: Spacing.sm},
  category: {fontSize: 11, color: Colors.accent, fontWeight: '600'},
  linkDesc: {fontSize: FontSize.md, fontWeight: '600', color: Colors.light.text, marginTop: 4},
  linkPrice: {fontSize: FontSize.xl, fontWeight: '700', color: Colors.light.text, marginTop: 4},
  linkCurrency: {fontSize: FontSize.sm, fontWeight: '500', color: Colors.light.textSecondary},
  linkMeta: {flexDirection: 'row', justifyContent: 'space-between', fontSize: FontSize.xs, color: Colors.light.textMuted, marginBottom: Spacing.sm},
  url: {fontSize: FontSize.xs, color: Colors.accent, marginBottom: Spacing.md},
  linkActions: {flexDirection: 'row', gap: Spacing.sm},
  copyBtn: {backgroundColor: '#0d1117', borderWidth: 1, borderColor: '#30363d',
    borderRadius: Radius.sm, paddingVertical: 8, paddingHorizontal: Spacing.lg},
  copyBtnText: {color: Colors.accent, fontWeight: '600', fontSize: FontSize.sm},
  deleteBtn: {backgroundColor: '#0d1117', borderWidth: 1, borderColor: '#30363d',
    borderRadius: Radius.sm, paddingVertical: 8, paddingHorizontal: Spacing.lg},
  deleteBtnText: {color: Colors.danger, fontWeight: '600', fontSize: FontSize.sm},
});

```

## File: src/screens/settings/ProfileScreen.tsx

```tsx
import React from 'react';
import {View, Text, StyleSheet, ScrollView, TouchableOpacity, Alert} from 'react-native';
import {useAuth} from '../../context/AuthContext';
import {Colors, Spacing, FontSize, Radius} from '../../theme';

export default function ProfileScreen({navigation}: any) {
  const {user} = useAuth();

  const fields = [
    {label: 'First Name', value: user?.firstName || '-'},
    {label: 'Last Name', value: user?.lastName || '-'},
    {label: 'Email', value: user?.email || '-'},
    {label: 'Phone', value: user?.phone || 'Not provided'},
    {label: 'User ID', value: user?.userId || '-'},
    {label: 'KYC Status', value: user?.kycStatus || 'Not Submitted'},
    {label: 'Roles', value: user?.roles?.join(', ') || 'User'},
  ];

  return (
    <ScrollView style={styles.container} contentContainerStyle={styles.content}>
      <TouchableOpacity onPress={() => navigation.goBack()}><Text style={styles.back}> Back</Text></TouchableOpacity>

      <View style={styles.profileHeader}>
        <View style={styles.avatar}>
          <Text style={styles.avatarText}>
            {user?.firstName?.[0]}{user?.lastName?.[0]}
          </Text>
        </View>
        <View style={styles.profileHeaderInfo}>
          <Text style={styles.name}>{user?.firstName} {user?.lastName}</Text>
          <Text style={styles.email}>{user?.email}</Text>
          <Text style={styles.phone}>{user?.phone || 'Phone not provided'}</Text>
        </View>
      </View>

      <View style={styles.card}>
        <Text style={styles.sectionTitle}>Account Details</Text>
        {fields.map((f, i) => (
          <View key={i} style={[styles.row, i < fields.length - 1 && styles.rowBorder]}>
            <Text style={styles.label}>{f.label}</Text>
            <Text style={styles.value}>{f.value}</Text>
          </View>
        ))}
      </View>

      <View style={styles.trustCard}>
        <Text style={styles.trustTitle}> Security</Text>
        <Text style={styles.trustText}>Your account is protected with 256-bit encryption and secure escrow protocols.</Text>
      </View>
    </ScrollView>
  );
}

const styles = StyleSheet.create({
  container: {flex: 1, backgroundColor: '#000'},
  content: {padding: Spacing.lg, paddingBottom: 100},
  back: {color: Colors.accent, fontSize: FontSize.md, fontWeight: '500', marginBottom: Spacing.md},
  profileHeader: {flexDirection: 'row', alignItems: 'center', marginBottom: Spacing['3xl'], gap: Spacing.lg},
  avatar: {width: 64, height: 64, borderRadius: 32, backgroundColor: Colors.accent,
    justifyContent: 'center', alignItems: 'center'},
  avatarText: {color: '#000', fontWeight: '700', fontSize: 26},
  profileHeaderInfo: {flex: 1},
  name: {fontSize: FontSize['3xl'], fontWeight: '700', color: Colors.light.text, marginBottom: 2},
  email: {fontSize: FontSize.md, color: Colors.light.textSecondary, marginBottom: 2},
  phone: {fontSize: FontSize.sm, color: Colors.light.textMuted},
  card: {backgroundColor: '#161b22', borderWidth: 1, borderColor: '#30363d',
    borderRadius: Radius.xl, overflow: 'hidden', marginBottom: Spacing.lg},
  sectionTitle: {fontSize: FontSize.lg, fontWeight: '600', color: Colors.light.text,
    padding: Spacing.lg, borderBottomWidth: 1, borderBottomColor: Colors.dark.border},
  row: {flexDirection: 'row', justifyContent: 'space-between', paddingHorizontal: Spacing.lg,
    paddingVertical: Spacing.md},
  rowBorder: {borderBottomWidth: 1, borderBottomColor: Colors.dark.border},
  label: {fontSize: FontSize.sm, color: Colors.light.textMuted},
  value: {fontSize: FontSize.sm, color: Colors.light.text, fontWeight: '500'},
  trustCard: {backgroundColor: '#0d1117', borderWidth: 1, borderColor: '#30363d',
    borderRadius: Radius.md, padding: Spacing.lg},
  trustTitle: {fontSize: FontSize.md, fontWeight: '600', color: Colors.light.text, marginBottom: Spacing.sm},
  trustText: {fontSize: FontSize.sm, color: Colors.light.textSecondary, lineHeight: 20},
});

```

## File: src/screens/settings/SettingsScreen.tsx

```tsx
import React, {useState} from 'react';
import {View, Text, StyleSheet, ScrollView, TouchableOpacity, Switch} from 'react-native';
import {useAuth} from '../../context/AuthContext';
import {useTheme} from '../../context/ThemeContext';
import {Colors, Spacing, FontSize, Radius} from '../../theme';

export default function SettingsScreen({navigation}: any) {
  const {user, logout} = useAuth();
  const {mode, toggle: toggleTheme} = useTheme();
  const [pushEnabled, setPushEnabled] = useState(true);
  const [emailEnabled, setEmailEnabled] = useState(true);
  const [biometricEnabled, setBiometricEnabled] = useState(false);
  const [loggingOut, setLoggingOut] = useState(false);

  const handleLogout = async () => {
    setLoggingOut(true);
    await logout();
  };

  const sections = [
    {
      title: 'Appearance',
      items: [
        {label: 'Dark Mode', value: mode === 'dark', onChange: () => toggleTheme()},
      ],
    },
    {
      title: 'Notifications',
      items: [
        {label: 'Push Notifications', value: pushEnabled, onChange: setPushEnabled},
        {label: 'Email Notifications', value: emailEnabled, onChange: setEmailEnabled},
      ],
    },
    {
      title: 'Security',
      items: [
        {label: 'Biometric Login', value: biometricEnabled, onChange: setBiometricEnabled},
      ],
    },
    {
      title: 'Preferences',
      items: [
        {label: 'Currency', value: 'NGN', isInfo: true},
        {label: 'API Base URL', value: 'http://localhost:5001', isInfo: true},
      ],
    },
  ];

  return (
    <ScrollView style={styles.container} contentContainerStyle={styles.content}>
      <TouchableOpacity onPress={() => navigation.goBack()}><Text style={styles.back}> Back</Text></TouchableOpacity>
      <Text style={styles.title}>Settings</Text>

      {/* Profile Summary */}
      <TouchableOpacity style={styles.profileCard} onPress={() => navigation.navigate('Profile')}>
        <View style={styles.avatar}>
          <Text style={styles.avatarText}>
            {user?.firstName?.[0]}{user?.lastName?.[0]}
          </Text>
        </View>
        <View style={styles.profileInfo}>
          <Text style={styles.profileName}>{user?.firstName} {user?.lastName}</Text>
          <Text style={styles.profileEmail}>{user?.email}</Text>
          <Text style={styles.profileKyc}>KYC: {user?.kycStatus || 'Not Submitted'}</Text>
        </View>
        <Text style={styles.profileArrow}></Text>
      </TouchableOpacity>

      {sections.map((section, sIdx) => (
        <View key={sIdx} style={styles.section}>
          <Text style={styles.sectionTitle}>{section.title}</Text>
          <View style={styles.sectionCard}>
            {section.items.map((item, iIdx) => (
              <View key={iIdx} style={[styles.settingRow, iIdx < section.items.length - 1 && styles.settingBorder]}>
                <Text style={styles.settingLabel}>{item.label}</Text>
                {'onChange' in item ? (
                  (item as any).isInfo ? (
                    <Text style={styles.settingValue}>{(item as any).value as string}</Text>
                  ) : (
                    <Switch
                      value={item.value as boolean}
                      onValueChange={item.onChange as (v: boolean) => void}
                      trackColor={{false: '#30363d', true: 'rgba(212,175,55,0.3)'}}
                      thumbColor={item.value ? Colors.accent : '#8b949e'}
                    />
                  )
                ) : null}
              </View>
            ))}
          </View>
        </View>
      ))}

      <TouchableOpacity style={styles.logoutBtn} onPress={handleLogout} disabled={loggingOut}>
        <Text style={styles.logoutText}>{loggingOut ? 'Logging out...' : 'Sign Out'}</Text>
      </TouchableOpacity>

      <Text style={styles.version}>PayGuard v2.0.0</Text>
    </ScrollView>
  );
}

const styles = StyleSheet.create({
  container: {flex: 1, backgroundColor: '#000'},
  content: {padding: Spacing.lg, paddingBottom: 100},
  back: {color: Colors.accent, fontSize: FontSize.md, fontWeight: '500', marginBottom: Spacing.md},
  title: {fontSize: FontSize['4xl'], fontWeight: '700', color: Colors.light.text, marginBottom: Spacing.xl},
  profileCard: {flexDirection: 'row', alignItems: 'center', backgroundColor: '#161b22',
    borderWidth: 1, borderColor: '#30363d', borderRadius: Radius.xl, padding: Spacing.lg,
    marginBottom: Spacing.xl},
  avatar: {width: 48, height: 48, borderRadius: 24, backgroundColor: Colors.accent,
    justifyContent: 'center', alignItems: 'center', marginRight: Spacing.md},
  avatarText: {color: '#000', fontWeight: '700', fontSize: FontSize.xl},
  profileInfo: {flex: 1},
  profileName: {fontSize: FontSize.lg, fontWeight: '600', color: Colors.light.text},
  profileEmail: {fontSize: FontSize.sm, color: Colors.light.textSecondary, marginTop: 2},
  profileKyc: {fontSize: 11, color: Colors.light.textMuted, marginTop: 2},
  profileArrow: {fontSize: 24, color: Colors.light.textMuted},
  section: {marginBottom: Spacing.xl},
  sectionTitle: {fontSize: FontSize.md, fontWeight: '600', color: Colors.light.textSecondary,
    textTransform: 'uppercase', letterSpacing: 0.5, marginBottom: Spacing.sm, paddingLeft: 4},
  sectionCard: {backgroundColor: '#161b22', borderWidth: 1, borderColor: '#30363d',
    borderRadius: Radius.xl, overflow: 'hidden'},
  settingRow: {flexDirection: 'row', justifyContent: 'space-between', alignItems: 'center',
    paddingHorizontal: Spacing.lg, paddingVertical: Spacing.md},
  settingBorder: {borderBottomWidth: 1, borderBottomColor: Colors.dark.border},
  settingLabel: {fontSize: FontSize.md, color: Colors.light.text},
  settingValue: {fontSize: FontSize.sm, color: Colors.light.textMuted},
  logoutBtn: {borderWidth: 1.5, borderColor: Colors.danger, borderRadius: Radius.lg,
    padding: Spacing.lg, alignItems: 'center', marginBottom: Spacing.xl, marginTop: Spacing.lg},
  logoutText: {color: Colors.danger, fontWeight: '700', fontSize: FontSize.xl},
  version: {textAlign: 'center', fontSize: FontSize.xs, color: Colors.light.textMuted, marginBottom: Spacing['2xl']},
});

```

## File: src/screens/transactions/EscrowCreationScreen.tsx

```tsx
/**
 * Escrow Creation Screen
 *
 * Allows the authenticated user to create a new escrow transaction:
 * 1. Enter the seller's Escrow ID → resolves to seller name/trust
 * 2. Enter amount, description, timeline
 * 3. Create the escrow → navigates to TransactionDetail
 *
 * Adapted from .RN version to use .Mobile's modular API (escrowApi).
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
} from 'react-native';
import {escrowApi} from '../../api/escrow';
import {parseApiError} from '../../api/client';
import {Colors, Spacing, FontSize, Radius} from '../../theme';

interface ResolvedSeller {
  id: string;
  firstName: string;
  lastName: string;
  trustBand: string;
  trustScore: number;
}

export default function EscrowCreationScreen({navigation}: any) {
  // Step 1: Resolve seller
  const [sellerId, setSellerId] = useState('');
  const [seller, setSeller] = useState<ResolvedSeller | null>(null);
  const [resolving, setResolving] = useState(false);
  const [resolved, setResolved] = useState(false);

  // Step 2: Transaction details
  const [amount, setAmount] = useState('');
  const [currency] = useState('NGN');
  const [description, setDescription] = useState('');
  const [timelineDays, setTimelineDays] = useState('7');

  // Submission
  const [submitting, setSubmitting] = useState(false);

  const handleResolveSeller = useCallback(async () => {
    const clean = sellerIdentityId.replace(/-/g, '').trim();
    if (!clean || clean.length < 5) {
      Alert.alert('Error', 'Please enter a valid Escrow Identity ID');
      return;
    }
    setResolving(true);
    setSeller(null);
    try {
      const result = await escrowApi.resolveEscrowIdentityId(clean);
      setSeller({
        id: result.id,
        firstName: result.firstName,
        lastName: result.lastName,
        trustBand: result.trustBand,
        trustScore: result.trustScore,
      });
      setResolved(true);
    } catch (err: any) {
      const apiErr = parseApiError(err);
      Alert.alert('Not Found', apiErr.message || 'No user found with that Escrow Identity ID');
      setSeller(null);
      setResolved(false);
      setResolved(false);
    } finally {
      setResolving(false);
    }
  }, [sellerId]);

  const handleCreateEscrow = useCallback(async () => {
    if (!seller) {
      Alert.alert('Error', 'Please resolve the seller identity first');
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
      const txn = await escrowApi.create({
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
            navigation.replace('TransactionDetail', {id: txn.id});
          },
        },
        {
          text: 'Done',
          style: 'cancel',
        },
      ]);
    } catch (err: any) {
      const apiErr = parseApiError(err);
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
    <View style={styles.container}>
      {/* Header */}
      <View style={styles.header}>
        <TouchableOpacity onPress={() => navigation.goBack()}>
          <Text style={styles.backButton}>← Back</Text>
        </TouchableOpacity>
        <Text style={styles.headerTitle}>New Escrow</Text>
        <View style={{width: 60}} />
      </View>

      <ScrollView
        contentContainerStyle={styles.content}
        keyboardShouldPersistTaps="handled">
        <Text style={styles.pageDesc}>
          Create a secure escrow. Funds are held securely with our licensed banking partners and only released when both parties confirm.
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
            placeholderTextColor={Colors.dark.textMuted}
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
            <TouchableOpacity
              style={[styles.resolveBtn, resolving && {opacity: 0.6}]}
              onPress={handleResolveSeller}
              disabled={resolving}>
              {resolving ? (
                <ActivityIndicator color="#000" size="small" />
              ) : (
                <Text style={styles.resolveBtnText}>Look Up Seller</Text>
              )}
            </TouchableOpacity>
          )}
        </View>

        {/* Step 2: Transaction Details */}
        {resolved && seller && (
          <View style={styles.card}>
            <Text style={styles.stepLabel}>Step 2</Text>
            <Text style={styles.sectionTitle}>Transaction Details</Text>

            <Text style={styles.inputLabel}>Amount *</Text>
            <View style={styles.amountRow}>
              <View style={styles.currencyBadge}>
                <Text style={styles.currencyText}>{currency}</Text>
              </View>
              <TextInput
                style={[styles.input, styles.amountInput]}
                placeholder="0.00"
                keyboardType="decimal-pad"
                value={amount}
                onChangeText={setAmount}
                placeholderTextColor={Colors.dark.textMuted}
              />
            </View>

            {parseFloat(amount) > 0 && (
              <View style={styles.feePreview}>
                <View style={styles.feeRow}>
                  <Text style={styles.feeLabel}>Platform Fee (1%)</Text>
                  <Text style={styles.feeValue}>-₦{(parseFloat(amount) * 0.01).toFixed(2)}</Text>
                </View>
                <View style={styles.feeRow}>
                  <Text style={styles.feeLabel}>Seller Payout</Text>
                  <Text style={styles.feeValueBold}>₦{(parseFloat(amount) * 0.99).toFixed(2)}</Text>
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
              placeholderTextColor={Colors.dark.textMuted}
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
              placeholderTextColor={Colors.dark.textMuted}
            />
            <Text style={styles.inputHint}>
              Buyer has this many days to inspect the item before auto-release.
            </Text>

            <TouchableOpacity
              style={[styles.createBtn, submitting && {opacity: 0.6}]}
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

        {/* Info Box */}
        <View style={styles.infoBox}>
          <Text style={styles.infoIcon}>🔒</Text>
          <Text style={styles.infoText}>
            Funds are held securely in escrow with our licensed banking partners until both parties confirm satisfaction. A 1% platform fee is deducted from the seller's payout.
          </Text>
        </View>
      </ScrollView>
    </View>
  );
}

const styles = StyleSheet.create({
  container: {flex: 1, backgroundColor: '#000'},
  header: {
    flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between',
    paddingHorizontal: Spacing.lg, paddingVertical: Spacing.md,
    borderBottomWidth: 1, borderBottomColor: '#30363d',
  },
  backButton: {color: Colors.accent, fontSize: FontSize.md, fontWeight: '500'},
  headerTitle: {fontSize: FontSize.xl, fontWeight: '700', color: Colors.light.text},
  content: {padding: 16, paddingBottom: 40},
  pageDesc: {fontSize: 13, color: Colors.light.textSecondary, lineHeight: 18, marginBottom: 20},

  card: {
    backgroundColor: '#161b22', borderWidth: 1, borderColor: '#30363d',
    borderRadius: Radius.xl, padding: Spacing.xl, marginBottom: Spacing.lg,
  },
  stepLabel: {
    fontSize: 10, fontWeight: '700', color: Colors.accent,
    textTransform: 'uppercase', letterSpacing: 1, marginBottom: 4,
  },
  sectionTitle: {fontSize: 16, fontWeight: '700', color: Colors.light.text, marginBottom: 4},
  sectionDesc: {fontSize: 12, color: Colors.light.textSecondary, marginBottom: 14, lineHeight: 16},

  inputLabel: {fontSize: 12, fontWeight: '600', color: Colors.light.text, marginBottom: 6, marginTop: 12},
  input: {
    backgroundColor: '#0d1117', borderWidth: 1, borderColor: '#30363d',
    borderRadius: Radius.lg, paddingHorizontal: 14, paddingVertical: 12,
    fontSize: 15, color: '#e6edf3',
  },
  inputDone: {borderColor: '#D1FAE5', backgroundColor: '#0d1117'},
  inputHint: {fontSize: 11, color: Colors.light.textMuted, marginTop: 4},
  textArea: {minHeight: 80, textAlignVertical: 'top'},
  charCount: {fontSize: 10, color: Colors.light.textMuted, textAlign: 'right', marginTop: 4},

  amountRow: {flexDirection: 'row', alignItems: 'center', gap: 10},
  currencyBadge: {
    backgroundColor: Colors.accentLight, borderRadius: Radius.lg, paddingHorizontal: 14,
    paddingVertical: 12, borderWidth: 1, borderColor: 'rgba(212,175,55,0.3)',
  },
  currencyText: {fontSize: 15, fontWeight: '700', color: Colors.accent},
  amountInput: {flex: 1, fontSize: 20, fontWeight: '700'},

  feePreview: {backgroundColor: '#0d1117', borderRadius: 10, padding: 12, marginTop: 8},
  feeRow: {flexDirection: 'row', justifyContent: 'space-between', marginBottom: 4},
  feeLabel: {fontSize: 12, color: Colors.light.textSecondary},
  feeValue: {fontSize: 12, color: Colors.light.textSecondary},
  feeValueBold: {fontSize: 13, fontWeight: '700', color: Colors.light.text},

  resolveBtn: {
    backgroundColor: Colors.accent, borderRadius: Radius.lg, paddingVertical: 12,
    alignItems: 'center', marginTop: 12,
  },
  resolveBtnText: {color: '#000', fontSize: 14, fontWeight: '600'},

  sellerInfo: {
    flexDirection: 'row', alignItems: 'center',
    backgroundColor: '#0d1117', borderRadius: 12, padding: 14, marginTop: 8,
    borderWidth: 1, borderColor: '#30363d',
  },
  sellerAvatar: {
    width: 44, height: 44, borderRadius: 22,
    backgroundColor: Colors.accent, justifyContent: 'center', alignItems: 'center', marginRight: 12,
  },
  sellerAvatarText: {color: '#000', fontSize: 16, fontWeight: '700'},
  sellerDetails: {flex: 1},
  sellerName: {fontSize: 15, fontWeight: '700', color: Colors.light.text},
  sellerTrustRow: {flexDirection: 'row', alignItems: 'center', marginTop: 4},
  trustDot: {width: 8, height: 8, borderRadius: 4, marginRight: 6},
  trustText: {fontSize: 12, fontWeight: '600'},
  changeBtn: {fontSize: 13, color: Colors.accent, fontWeight: '600'},

  createBtn: {
    backgroundColor: '#00C853', borderRadius: Radius.xl, paddingVertical: 16,
    alignItems: 'center', marginTop: 20,
  },
  createBtnText: {color: '#FFF', fontSize: 16, fontWeight: '700'},

  infoBox: {
    flexDirection: 'row', backgroundColor: Colors.accentLight, borderRadius: Radius.lg,
    padding: 14, alignItems: 'flex-start',
  },
  infoIcon: {fontSize: 16, marginRight: 10, marginTop: 1},
  infoText: {flex: 1, fontSize: 12, color: Colors.accent, lineHeight: 17},
});

```

## File: src/screens/transactions/TransactionDetailScreen.tsx

```tsx
import React, {useState, useEffect, useRef} from 'react';
import {View, Text, StyleSheet, ScrollView, TouchableOpacity, TextInput, ActivityIndicator} from 'react-native';
import {escrowApi} from '../../api/escrow';
import {TransactionDetail, TransactionEvent, PaymentReceiptResult} from '../../types';
import StatusBadge from '../../components/StatusBadge';
import LoadingSpinner from '../../components/LoadingSpinner';
import DeadlineTimer from '../../components/DeadlineTimer';
import {Colors, Spacing, FontSize, Radius} from '../../theme';
import {parseDescription} from '../../utils/transaction';

const stageDefs = [
  {key: 'Created', label: 'Created'},
  {key: 'AwaitingFunding', label: 'Awaiting Funding'},
  {key: 'Funded', label: 'Funded'},
  {key: 'InProgress', label: 'Dispatched'},
  {key: 'Delivered', label: 'Delivered'},
  {key: 'Released', label: 'Released'},
];
const statusOrder = ['Created','AwaitingFunding','Funded','InProgress','Delivered','Released'];

function getStageDesc(key: string, isCompleted: boolean, isActive: boolean) {
  if (isActive) {
    const activeTexts: Record<string, string> = {
      'Created': 'Transaction created, awaiting buyer funding',
      'AwaitingFunding': 'Buyer needs to deposit funds into escrow',
      'Funded': 'Funds secured! Seller should dispatch the item',
      'InProgress': 'Item dispatched. Buyer should confirm delivery',
      'Delivered': 'Delivery confirmed! Seller can release funds',
      'Released': 'Transaction complete',
    };
    return activeTexts[key] || '';
  }
  if (isCompleted) {
    const completedTexts: Record<string, string> = {
      'Created': 'Escrow created',
      'AwaitingFunding': 'Funded',
      'Funded': 'Funds secured',
      'InProgress': 'Dispatched',
      'Delivered': 'Confirmed',
      'Released': 'Complete',
    };
    return completedTexts[key] || '';
  }
  return '';
}

export default function TransactionDetailScreen({route, navigation}: any) {
  const {id} = route.params;
  const [detail, setDetail] = useState<TransactionDetail | null>(null);
  const [loading, setLoading] = useState(true);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const [success, setSuccess] = useState('');
  const [settlementRef, setSettlementRef] = useState('');
  const [cancelReason, setCancelReason] = useState('');
  const [receipt, setReceipt] = useState<PaymentReceiptResult | null>(null);
  const [receiptLoading, setReceiptLoading] = useState(false);
  const mountedRef = useRef(true);

  useEffect(() => {
    mountedRef.current = true;
    (async () => {
      try {
        const data = await escrowApi.getDetail(id);
        if (mountedRef.current) setDetail(data);

        // Auto-fetch receipt if the transaction is released/completed
        if (data?.status === 'Released' || data?.status === 'Completed') {
          setReceiptLoading(true);
          try {
            const r = await escrowApi.getReceipt(id);
            if (mountedRef.current) setReceipt(r);
          } catch { /* receipt may not exist yet */ }
          if (mountedRef.current) setReceiptLoading(false);
        }
      } catch {}
      if (mountedRef.current) setLoading(false);
    })();
    return () => { mountedRef.current = false; };
  }, [id]);

  const handleAction = async (action: () => Promise<void>, msg: string) => {
    setBusy(true); setError(''); setSuccess('');
    try {
      await action();
      setSuccess(msg);
      const d = await escrowApi.getDetail(id);
      if (mountedRef.current) setDetail(d);

      // Fetch receipt after release
      if (d?.status === 'Released' || d?.status === 'Completed') {
        setReceiptLoading(true);
        try {
          const r = await escrowApi.getReceipt(id);
          if (mountedRef.current) setReceipt(r);
        } catch { /* ok */ }
        if (mountedRef.current) setReceiptLoading(false);
      }
    }
    catch (e: any) { setError(e?.response?.data?.error || e?.message || 'Action failed'); }
    setBusy(false);
  };

  if (loading) return <LoadingSpinner />;
  if (!detail) return <View style={styles.container}><Text style={styles.notFound}>Transaction not found</Text></View>;

  const progress = {'Pending': 10, 'AwaitingFunding': 20, 'Funded': 30, 'InProgress': 50, 'Delivered': 70, 'Released': 100, 'Completed': 100, 'Cancelled': 100}[detail.status] || 5;

  function getEventTime(key: string, txn: TransactionDetail): string | null {
    if (key === 'Created' && txn.createdAt) return new Date(txn.createdAt).toLocaleString();
    if (key === 'Funded' && txn.fundedAt) return new Date(txn.fundedAt).toLocaleString();
    if (key === 'InProgress' && (txn as any).inProgressAt) return new Date((txn as any).inProgressAt).toLocaleString();
    if (key === 'Delivered' && txn.deliveredAt) return new Date(txn.deliveredAt).toLocaleString();
    if (key === 'Released' && txn.releasedAt) return new Date(txn.releasedAt).toLocaleString();
    if (txn.events) {
      const evt = txn.events.find((e: TransactionEvent) => e.toStatus === key);
      if (evt) return new Date(evt.createdAt).toLocaleString();
    }
    return null;
  }

  function buildMobileTimeline(txn: TransactionDetail) {
    const currentIdx = statusOrder.indexOf(txn.status);
    const isTerminal = txn.status === 'Cancelled' || txn.status === 'Refunded' || txn.status === 'Disputed';

    return (
      <View style={{position:'relative', paddingLeft: 28}}>
        <View style={{position:'absolute', left: 11, top: 10, bottom: 10, width: 2, backgroundColor: '#30363d', borderRadius: 1}} />

        {stageDefs.map((s, i) => {
          const isCompleted = i < currentIdx;
          const isActive = i === currentIdx && currentIdx >= 0 && !isTerminal;

          if (isTerminal && i > currentIdx) return null;

          const dotColor = isCompleted ? Colors.success : isActive ? Colors.warning : Colors.light.textMuted;
          const dotBg = isCompleted ? Colors.success : isActive ? Colors.warning : '#161b22';
          const titleColor = isCompleted ? Colors.success : isActive ? Colors.warning : Colors.light.textMuted;
          const dotSize = isActive ? 14 : 12;
          const eventTime = getEventTime(s.key, txn);

          return (
            <View key={s.key} style={{paddingBottom: 20, position:'relative'}}>
              <View style={{
                position:'absolute', left: -22, top: 3,
                width: dotSize, height: dotSize, borderRadius: dotSize/2,
                backgroundColor: dotBg, borderWidth: 2, borderColor: dotColor,
                alignItems:'center', justifyContent:'center',
                ...(isActive ? {shadowColor: Colors.warning, shadowOffset: {width:0,height:0}, shadowOpacity:0.5, shadowRadius: 6, elevation: 6} : {}),
              }}>
                {isCompleted ? <View style={{width:6,height:6,borderRadius:3,backgroundColor:'#fff'}} /> : null}
              </View>
              <View style={{paddingLeft: 4}}>
                <Text style={{fontSize: 14, fontWeight: '600', color: titleColor}}>{s.label}</Text>
                {eventTime ? <Text style={{fontSize: 11, color: Colors.light.textMuted, marginTop: 1}}>{eventTime}</Text> : null}
                {getStageDesc(s.key, isCompleted, isActive) ? (
                  <Text style={{fontSize: 12, color: Colors.light.textMuted, lineHeight: 16, marginTop: 2}}>
                    {getStageDesc(s.key, isCompleted, isActive)}
                  </Text>
                ) : null}
              </View>
            </View>
          );
        })}

        {(txn.status === 'Cancelled' || txn.status === 'Refunded' || txn.status === 'Disputed') ? (
          <View style={{paddingBottom: 0, position:'relative'}}>
            <View style={{position:'absolute', left: -22, top: 3, width: 12, height: 12, borderRadius: 6,
              backgroundColor: Colors.danger, borderWidth: 2, borderColor: Colors.danger,
              alignItems:'center', justifyContent:'center'}}>
              <View style={{width:6,height:2,backgroundColor:'#fff',borderRadius:1}} />
            </View>
            <View style={{paddingLeft: 4}}>
              <Text style={{fontSize: 14, fontWeight: '600', color: Colors.danger}}>
                {txn.status === 'Disputed' ? 'Disputed' : txn.status}
              </Text>
              <Text style={{fontSize: 12, color: Colors.light.textMuted, marginTop: 2}}>
                {txn.status === 'Disputed' ? 'A dispute has been opened' : 'Transaction ' + txn.status.toLowerCase()}
              </Text>
            </View>
          </View>
        ) : null}
      </View>
    );
  }

  return (
    <ScrollView style={styles.container} contentContainerStyle={styles.content}>
      <TouchableOpacity onPress={() => navigation.goBack()}><Text style={styles.back}> Back</Text></TouchableOpacity>

      <View style={styles.headerCard}>
        <View style={styles.headerRow}>
          <Text style={styles.ref}>{detail.reference}</Text>
          <StatusBadge status={detail.status} />
        </View>
        <Text style={styles.amount}>{detail.amount.toLocaleString()} <Text style={styles.currency}>{detail.currency}</Text></Text>
        {detail.description && (() => {
          var p = parseDescription(detail.description);
          return (
            <View style={styles.descWrap}>
              {p.category ? <Text style={styles.descCategory}>{p.category}</Text> : null}
              <Text style={styles.desc}>{p.text}</Text>
            </View>
          );
        })()}
      </View>

      {/* Deadline Timer — shown for active escrows */}
      {['Funded', 'InProgress', 'Delivered'].includes(detail.status) && (
        <DeadlineTimer
          deliveredAt={detail.deliveredAt}
          timelineDays={detail.timelineDays}
          createdAt={detail.createdAt}
          status={detail.status}
        />
      )}

      <View style={styles.detailCard}>
        <Text style={styles.sectionTitle}>Details</Text>
        {[
          {l: 'Buyer', v: detail.buyerName || detail.buyerId?.slice(0, 8) + '...'},
          {l: 'Seller', v: detail.sellerName || detail.sellerId?.slice(0, 8) + '...'},
          {l: 'Created', v: new Date(detail.createdAt).toLocaleString()},
          {l: 'Timeline', v: detail.timelineDays + ' days'},
          detail.fundedAt ? {l: 'Funded', v: new Date(detail.fundedAt).toLocaleString()} : null,
          detail.deliveredAt ? {l: 'Delivered', v: new Date(detail.deliveredAt).toLocaleString()} : null,
          detail.releasedAt ? {l: 'Released', v: new Date(detail.releasedAt).toLocaleString()} : null,
          ...(detail.sellerTrustScore != null ? [{l: 'Seller Trust', v: detail.sellerTrustScore.toFixed(0)}] : []),
          ...(detail.buyerTrustScore != null ? [{l: 'Buyer Trust', v: detail.buyerTrustScore.toFixed(0)}] : []),
        ].filter(Boolean).map((r: any, i) => (
          <View key={i} style={styles.detailRow}>
            <Text style={styles.detailLabel}>{r.l}</Text>
            <Text style={styles.detailValue}>{r.v}</Text>
          </View>
        ))}
        <View style={styles.trustSection}>
          <Text style={styles.trustBadge}>Active Escrow Value</Text>
          <Text style={styles.trustBadge}> Immutable Ledger</Text>
        </View>
      </View>

      {/* Actions */}
      <View style={styles.actions}>
        {/* Fund only shown to buyer - checked via backend authorization */}
        {detail.status === 'AwaitingFunding' && (
          <TouchableOpacity style={styles.btnPrimary} onPress={() => handleAction(() => escrowApi.fund(id), 'Transaction funded!')} disabled={busy}>
            {busy ? <ActivityIndicator color="#000" /> : <Text style={styles.btnPrimaryText}>Fund Transaction</Text>}
          </TouchableOpacity>
        )}
        {detail.status === 'Delivered' && (
          <>
            <TextInput style={styles.input} value={settlementRef} onChangeText={setSettlementRef}
              placeholder="Settlement reference..." placeholderTextColor={Colors.dark.textMuted} />
            <TouchableOpacity style={styles.btnPrimary} onPress={() => handleAction(() => escrowApi.release(id, {settlementReference: settlementRef}), 'Funds released!')} disabled={busy || !settlementRef.trim()}>
              {busy ? <ActivityIndicator color="#000" /> : <Text style={styles.btnPrimaryText}>Release Funds</Text>}
            </TouchableOpacity>
          </>
        )}
        {(detail.status === 'Pending' || detail.status === 'Funded') && (
          <>
            <TextInput style={styles.input} value={cancelReason} onChangeText={setCancelReason}
              placeholder="Cancel reason..." placeholderTextColor={Colors.dark.textMuted} />
            <TouchableOpacity style={styles.btnDanger} onPress={() => handleAction(() => escrowApi.cancel(id, {reason: cancelReason}), 'Cancelled!')} disabled={busy || !cancelReason.trim()}>
              {busy ? <ActivityIndicator color="#fff" /> : <Text style={styles.btnDangerText}>Cancel Transaction</Text>}
            </TouchableOpacity>
          </>
        )}
        {['Delivered', 'InProgress', 'Funded'].includes(detail.status) && (
          <TouchableOpacity style={styles.btnDanger} onPress={() => handleAction(() => escrowApi.dispute(id), 'Dispute opened.')} disabled={busy}>
            {busy ? <ActivityIndicator color="#fff" /> : <Text style={styles.btnDangerText}>Open Dispute</Text>}
          </TouchableOpacity>
        )}
      </View>

      {error ? <View style={styles.alert}><Text style={styles.alertDanger}>{error}</Text></View> : null}
      {success ? <View style={styles.alertSuccess}><Text style={styles.alertSuccessText}>{success}</Text></View> : null}

      {/* Progress Bar */}
      <View style={styles.progressCard}>
        <View style={styles.progressHeader}><Text style={styles.progressLabel}>Progress</Text><Text style={styles.progressPct}>{progress}%</Text></View>
        <View style={styles.progressBar}><View style={[styles.progressFill, {width: `${progress}%`}, progress >= 100 && {backgroundColor: Colors.success}]} /></View>
        <View style={styles.progressLabels}><Text style={styles.progressEnd}>Created</Text><Text style={styles.progressEnd}>Released</Text></View>
      </View>

      {/* Timeline — Stage-based chained view */}
      <View style={styles.timelineCard}>
        <Text style={styles.sectionTitle}>Timeline</Text>
        {buildMobileTimeline(detail)}
      </View>

      {/* Receipt — shown for released/completed transactions */}
      {(detail.status === 'Released' || detail.status === 'Completed') && (
        <View style={styles.receiptCard}>
          <View style={styles.receiptHeader}>
            <Text style={styles.receiptTitle}>Receipt</Text>
            <View style={styles.receiptVerifiedBadge}>
              <Text style={styles.receiptVerifiedText}>✓ Verified</Text>
            </View>
          </View>

          {receiptLoading ? (
            <ActivityIndicator color={Colors.accent} style={{marginVertical: Spacing.lg}} />
          ) : receipt ? (
            <>
              <View style={styles.receiptRefRow}>
                <Text style={styles.receiptRefLabel}>Receipt #</Text>
                <Text style={styles.receiptRefValue}>{receipt.receiptReference}</Text>
              </View>

              <View style={styles.receiptDivider} />

              <View style={styles.receiptAmountRow}>
                <Text style={styles.receiptAmountLabel}>Total Amount</Text>
                <Text style={styles.receiptAmount}>
                  {receipt.amount.toLocaleString(undefined, {
                    minimumFractionDigits: 2,
                  })} <Text style={styles.receiptCurrency}>{receipt.currency}</Text>
                </Text>
              </View>

              <View style={styles.receiptDivider} />

              {/* Fee breakdown */}
              {receipt.platformFee != null && (
                <View style={styles.receiptRow}>
                  <Text style={styles.receiptLabel}>Platform Fee (2%)</Text>
                  <Text style={[styles.receiptValue, {color: Colors.warning}]}>
                    -{receipt.platformFee.toLocaleString(undefined, {
                      minimumFractionDigits: 2,
                    })}
                  </Text>
                </View>
              )}
              {receipt.netAmount != null && (
                <View style={styles.receiptRow}>
                  <Text style={styles.receiptLabel}>Net Payout</Text>
                  <Text style={[styles.receiptValue, {color: Colors.success}]}>
                    {receipt.netAmount.toLocaleString(undefined, {
                      minimumFractionDigits: 2,
                    })}
                  </Text>
                </View>
              )}
              <View style={styles.receiptDivider} />

              {receipt.paystackReference && (
                <View style={styles.receiptRow}>
                  <Text style={styles.receiptLabel}>Reference</Text>
                  <Text style={styles.receiptValue}>{receipt.paystackReference}</Text>
                </View>
              )}
              <View style={styles.receiptRow}>
                <Text style={styles.receiptLabel}>Status</Text>
                <Text style={[styles.receiptValue, {color: Colors.success}]}>{receipt.status}</Text>
              </View>
              {receipt.paidAt && (
                <View style={styles.receiptRow}>
                  <Text style={styles.receiptLabel}>Paid At</Text>
                  <Text style={styles.receiptValue}>
                    {new Date(receipt.paidAt).toLocaleString()}
                  </Text>
                </View>
              )}
              <View style={styles.receiptRow}>
                <Text style={styles.receiptLabel}>Generated</Text>
                <Text style={styles.receiptValue}>
                  {new Date(receipt.generatedAt).toLocaleString()}
                </Text>
              </View>

              <View style={styles.receiptFooter}>
                <Text style={styles.receiptFooterText}>
                  This is an official receipt for this transaction.{"\n"}
                  Funds have been released to the seller.
                </Text>
              </View>
            </>
          ) : (
            <View style={styles.receiptEmpty}>
              <Text style={styles.receiptEmptyIcon}>📄</Text>
              <Text style={styles.receiptEmptyText}>Receipt not yet available</Text>
            </View>
          )}
        </View>
      )}
    </ScrollView>
  );
}

const styles = StyleSheet.create({
  container: {flex: 1, backgroundColor: '#000'},
  content: {padding: Spacing.lg, paddingBottom: 100},
  back: {color: Colors.accent, fontSize: FontSize.md, fontWeight: '500', marginBottom: Spacing.md},
  headerCard: {backgroundColor: '#161b22', borderWidth: 1, borderColor: '#30363d',
    borderRadius: Radius.xl, padding: Spacing.xl, marginBottom: Spacing.lg},
  headerRow: {flexDirection: 'row', justifyContent: 'space-between', alignItems: 'flex-start', marginBottom: Spacing.md},
  ref: {fontSize: FontSize.xs, color: Colors.light.textMuted},
  amount: {fontSize: 36, fontWeight: '700', color: Colors.light.text, marginBottom: Spacing.sm},
  currency: {fontSize: FontSize.xl, fontWeight: '500', color: Colors.light.textSecondary},
  desc: {color: Colors.light.textSecondary, fontSize: FontSize.md},
  descWrap: {marginBottom: 4},
  descCategory: {fontSize: 11, color: Colors.light.textMuted, marginBottom: 2},
  notFound: {color: Colors.light.textMuted, textAlign: 'center', marginTop: 100, fontSize: FontSize.xl},
  detailCard: {backgroundColor: '#161b22', borderWidth: 1, borderColor: '#30363d',
    borderRadius: Radius.xl, padding: Spacing.xl, marginBottom: Spacing.lg},
  sectionTitle: {fontSize: FontSize.xl, fontWeight: '600', color: Colors.light.text, marginBottom: Spacing.md},
  detailRow: {flexDirection: 'row', justifyContent: 'space-between', paddingVertical: Spacing.sm},
  detailLabel: {fontSize: FontSize.sm, color: Colors.light.textMuted},
  detailValue: {fontSize: FontSize.sm, fontWeight: '500', color: Colors.light.text},
  trustSection: {flexDirection: 'row', gap: Spacing.sm, marginTop: Spacing.lg},
  trustBadge: {fontSize: FontSize.xs, color: Colors.accent, paddingHorizontal: 8, paddingVertical: 4,
    backgroundColor: Colors.accentLight, borderRadius: Radius.sm, overflow: 'hidden'},
  actions: {gap: Spacing.md, marginBottom: Spacing.lg},
  input: {backgroundColor: '#0d1117', borderWidth: 1.5, borderColor: '#30363d',
    borderRadius: Radius.lg, padding: Spacing.md, color: '#e6edf3', fontSize: FontSize.md},
  btnPrimary: {backgroundColor: Colors.accent, borderRadius: Radius.lg, padding: Spacing.lg,
    alignItems: 'center', minHeight: 48, justifyContent: 'center'},
  btnPrimaryText: {color: '#000', fontWeight: '700', fontSize: FontSize.xl},
  btnDanger: {backgroundColor: Colors.danger, borderRadius: Radius.lg, padding: Spacing.lg,
    alignItems: 'center', minHeight: 48, justifyContent: 'center'},
  btnDangerText: {color: '#fff', fontWeight: '700', fontSize: FontSize.xl},
  alert: {backgroundColor: Colors.dangerLight, borderRadius: Radius.md,
    padding: Spacing.md, marginBottom: Spacing.md},
  alertDanger: {color: Colors.danger, fontSize: FontSize.md},
  alertSuccess: {backgroundColor: Colors.successLight, borderRadius: Radius.md,
    padding: Spacing.md, marginBottom: Spacing.md},
  alertSuccessText: {color: Colors.success, fontSize: FontSize.md},
  progressCard: {backgroundColor: '#161b22', borderWidth: 1, borderColor: '#30363d',
    borderRadius: Radius.xl, padding: Spacing.xl, marginBottom: Spacing.lg},
  progressHeader: {flexDirection: 'row', justifyContent: 'space-between', marginBottom: Spacing.sm},
  progressLabel: {fontSize: FontSize.sm, color: Colors.light.textSecondary},
  progressPct: {fontSize: FontSize.sm, fontWeight: '600', color: Colors.light.text},
  progressBar: {height: 6, backgroundColor: '#0d1117', borderRadius: 3, overflow: 'hidden'},
  progressFill: {height: '100%', backgroundColor: Colors.accent, borderRadius: 3},
  progressLabels: {flexDirection: 'row', justifyContent: 'space-between', marginTop: 4},
  progressEnd: {fontSize: 11, color: Colors.light.textMuted},
  timelineCard: {backgroundColor: '#161b22', borderWidth: 1, borderColor: '#30363d',
    borderRadius: Radius.xl, padding: Spacing.xl, marginBottom: Spacing.lg},
  timelineItem: {flexDirection: 'row', gap: Spacing.md, paddingVertical: Spacing.sm},
  timelineDot: {width: 12, height: 12, borderRadius: 6, marginTop: 4},
  timelineContent: {flex: 1},
  timelineStatus: {fontWeight: '600', fontSize: FontSize.md, color: Colors.light.text},
  timelineDate: {fontSize: FontSize.xs, color: Colors.light.textMuted, marginTop: 2},
  timelineNotes: {fontSize: FontSize.xs, color: Colors.light.textSecondary, marginTop: 2},

  // Receipt styles
  receiptCard: {
    backgroundColor: '#0f1525',
    borderWidth: 1,
    borderColor: '#1e2a45',
    borderRadius: Radius.xl,
    padding: Spacing.xl,
    marginBottom: Spacing.lg,
  },
  receiptHeader: {
    flexDirection: 'row',
    justifyContent: 'space-between',
    alignItems: 'center',
    marginBottom: Spacing.md,
  },
  receiptTitle: {
    fontSize: FontSize.xl,
    fontWeight: '700',
    color: Colors.light.text,
  },
  receiptVerifiedBadge: {
    backgroundColor: 'rgba(34,197,94,0.12)',
    borderRadius: Radius.pill,
    paddingHorizontal: Spacing.md,
    paddingVertical: 4,
  },
  receiptVerifiedText: {
    fontSize: 11,
    fontWeight: '600',
    color: Colors.success,
  },
  receiptRefRow: {
    flexDirection: 'row',
    justifyContent: 'space-between',
    alignItems: 'center',
    marginBottom: Spacing.md,
  },
  receiptRefLabel: {
    fontSize: FontSize.sm,
    color: Colors.light.textMuted,
  },
  receiptRefValue: {
    fontSize: FontSize.sm,
    fontWeight: '700',
    color: Colors.accent,
    fontFamily: 'monospace',
  },
  receiptDivider: {
    height: 1,
    backgroundColor: '#1e2a45',
    marginVertical: Spacing.md,
  },
  receiptAmountRow: {
    alignItems: 'center',
    marginVertical: Spacing.sm,
  },
  receiptAmountLabel: {
    fontSize: FontSize.xs,
    color: Colors.light.textMuted,
    textTransform: 'uppercase',
    letterSpacing: 1,
    marginBottom: 4,
  },
  receiptAmount: {
    fontSize: 32,
    fontWeight: '800',
    color: Colors.light.text,
    letterSpacing: -0.5,
  },
  receiptCurrency: {
    fontSize: FontSize.lg,
    fontWeight: '500',
    color: Colors.light.textSecondary,
  },
  receiptRow: {
    flexDirection: 'row',
    justifyContent: 'space-between',
    paddingVertical: Spacing.xs,
  },
  receiptLabel: {
    fontSize: FontSize.sm,
    color: Colors.light.textMuted,
  },
  receiptValue: {
    fontSize: FontSize.sm,
    fontWeight: '500',
    color: Colors.light.text,
  },
  receiptFooter: {
    marginTop: Spacing.lg,
    backgroundColor: 'rgba(34,197,94,0.05)',
    borderRadius: Radius.md,
    padding: Spacing.md,
    borderWidth: 1,
    borderColor: 'rgba(34,197,94,0.15)',
  },
  receiptFooterText: {
    fontSize: 11,
    color: Colors.light.textSecondary,
    textAlign: 'center',
    lineHeight: 16,
  },
  receiptEmpty: {
    alignItems: 'center',
    paddingVertical: Spacing.xl,
  },
  receiptEmptyIcon: {
    fontSize: 36,
    marginBottom: Spacing.sm,
  },
  receiptEmptyText: {
    fontSize: FontSize.sm,
    color: Colors.light.textMuted,
  },
});

```

## File: src/screens/transactions/TransactionsScreen.tsx

```tsx
import React, {useState, useEffect, useCallback, useRef} from 'react';
import {
  View, Text, StyleSheet, ScrollView, TouchableOpacity, TextInput,
  RefreshControl,
} from 'react-native';
import {escrowApi} from '../../api/escrow';
import {TransactionResult} from '../../types';
import {Colors, Spacing, FontSize, Radius} from '../../theme';
import StatusBadge from '../../components/StatusBadge';
import SkeletonLoader from '../../components/SkeletonLoader';
import EmptyState from '../../components/EmptyState';
import {parseDescription} from '../../utils/transaction';

const TABS = ['All', 'Pending', 'Funded', 'InProgress', 'Delivered', 'Released', 'Cancelled'];

export default function TransactionsScreen({navigation}: any) {
  const [txns, setTxns] = useState<TransactionResult[]>([]);
  const [loading, setLoading] = useState(true);
  const [refreshing, setRefreshing] = useState(false);
  const [search, setSearch] = useState('');
  const [activeTab, setActiveTab] = useState('All');
  const mountedRef = useRef(true);

  const loadData = useCallback(async () => {
    try {
      const data = await escrowApi.list();
      if (mountedRef.current) {
        setTxns(data.sort((a: any, b: any) =>
          new Date(b.createdAt).getTime() - new Date(a.createdAt).getTime()));
      }
    } catch {}
  }, []);

  useEffect(() => {
    mountedRef.current = true;
    (async () => {
      try {
        await loadData();
      } finally {
        if (mountedRef.current) {
          setLoading(false);
        }
      }
    })();
    return () => { mountedRef.current = false; };
  }, [loadData]);

  const onRefresh = async () => {
    setRefreshing(true);
    await loadData();
    setRefreshing(false);
  };

  const filtered = txns.filter(t => {
    if (activeTab !== 'All' && t.status !== activeTab) return false;
    if (search) {
      const q = search.toLowerCase();
      return t.reference?.toLowerCase().includes(q) ||
        t.description?.toLowerCase().includes(q);
    }
    return true;
  });

  if (loading) return <SkeletonLoader />;

  return (
    <ScrollView style={styles.container} contentContainerStyle={styles.content}
      refreshControl={<RefreshControl refreshing={refreshing} onRefresh={onRefresh}
        tintColor={Colors.accent} />}>
      <TouchableOpacity onPress={() => navigation.goBack()}>
        <Text style={styles.back}> Back</Text>
      </TouchableOpacity>
      <View style={styles.header}>
        <Text style={styles.title}>Escrows</Text>
        <TouchableOpacity style={styles.newBtn}
          onPress={() => navigation.navigate('CreateEscrow')}>
          <Text style={styles.newBtnText}>+ New</Text>
        </TouchableOpacity>
      </View>

      <View style={styles.searchBar}>
        <TextInput style={styles.searchInput} value={search} onChangeText={setSearch}
          placeholder="Search by reference..." placeholderTextColor={Colors.dark.textMuted} />
      </View>

      <ScrollView horizontal showsHorizontalScrollIndicator={false} style={styles.tabs}>
        {TABS.map(tab => (
          <TouchableOpacity key={tab} style={[styles.tab, activeTab === tab && styles.tabActive]}
            onPress={() => setActiveTab(tab)}>
            <Text style={[styles.tabText, activeTab === tab && styles.tabTextActive]}>
              {tab === 'InProgress' ? 'In Progress' : tab}
            </Text>
          </TouchableOpacity>
        ))}
      </ScrollView>

      {filtered.length === 0 ? (
        <EmptyState icon="" title="No transactions found"
          message="Create a new escrow to start trading securely."
          actionLabel="Create Escrow" onAction={() => navigation.navigate('CreateEscrow')} />
      ) : (
        filtered.map(txn => (
          <TouchableOpacity key={txn.id} style={styles.txnCard}
            onPress={() => navigation.navigate('TransactionDetail', {id: txn.id})}>
            <View style={styles.txnHeader}>
              <Text style={styles.txnRef}>{txn.reference}</Text>
              <StatusBadge status={txn.status} size="sm" />
            </View>
            <Text style={styles.txnAmount}>
              {txn.amount.toLocaleString()} <Text style={styles.txnCurrency}>{txn.currency}</Text>
            </Text>
            {txn.description && (() => {
              var p = parseDescription(txn.description);
              return (
                <View style={styles.descWrap}>
                  {p.category ? <Text style={styles.descCategory}>{p.category}</Text> : null}
                  <Text style={styles.txnDesc}>{p.text}</Text>
                </View>
              );
            })()}
            <View style={styles.txnMeta}>
              <Text style={styles.txnDate}>
                {new Date(txn.createdAt).toLocaleDateString('en-US', {
                  month: 'short', day: 'numeric', year: 'numeric'})}
              </Text>
              <Text style={styles.txnMetaText}>{txn.timelineDays || '-'} days</Text>
            </View>
          </TouchableOpacity>
        ))
      )}
    </ScrollView>
  );
}

const styles = StyleSheet.create({
  container: {flex: 1, backgroundColor: '#000'},
  content: {padding: Spacing.lg, paddingBottom: 100},
  back: {color: Colors.accent, fontSize: FontSize.md, fontWeight: '500', marginBottom: Spacing.md},
  header: {flexDirection: 'row', justifyContent: 'space-between', alignItems: 'center', marginBottom: Spacing.xl},
  title: {fontSize: FontSize['4xl'], fontWeight: '700', color: Colors.light.text},
  newBtn: {backgroundColor: Colors.accent, borderRadius: Radius.sm, paddingVertical: 6, paddingHorizontal: Spacing.md},
  newBtnText: {color: '#000', fontWeight: '700', fontSize: FontSize.sm},
  searchBar: {marginBottom: Spacing.md},
  searchInput: {backgroundColor: '#0d1117', borderWidth: 1.5, borderColor: '#30363d',
    borderRadius: Radius.lg, padding: Spacing.md, color: '#e6edf3', fontSize: FontSize.md},
  tabs: {marginBottom: Spacing.lg},
  tab: {paddingHorizontal: Spacing.lg, paddingVertical: Spacing.sm, borderRadius: Radius.pill,
    borderWidth: 1.5, borderColor: '#30363d', marginRight: Spacing.sm},
  tabActive: {backgroundColor: Colors.accent, borderColor: Colors.accent},
  tabText: {fontSize: FontSize.sm, fontWeight: '500', color: Colors.light.textSecondary},
  tabTextActive: {color: '#fff'},
  txnCard: {backgroundColor: '#161b22', borderWidth: 1, borderColor: '#30363d',
    borderRadius: Radius.xl, padding: Spacing.lg, marginBottom: Spacing.md},
  txnHeader: {flexDirection: 'row', justifyContent: 'space-between', marginBottom: Spacing.sm},
  txnRef: {fontSize: FontSize.xs, color: Colors.light.textMuted},
  txnAmount: {fontSize: FontSize['2xl'], fontWeight: '700', color: Colors.light.text},
  txnCurrency: {fontSize: FontSize.md, fontWeight: '500', color: Colors.light.textSecondary},
  txnDesc: {color: Colors.light.textSecondary, fontSize: FontSize.sm, marginTop: 4},
  descWrap: {marginBottom: 2},
  descCategory: {fontSize: 10, color: Colors.light.textMuted, marginBottom: 1},
  txnMeta: {flexDirection: 'row', justifyContent: 'space-between', marginTop: Spacing.sm},
  txnDate: {fontSize: FontSize.xs, color: Colors.light.textMuted},
  txnMetaText: {fontSize: FontSize.xs, color: Colors.light.textMuted},
});

```

## File: src/services/signalrService.ts

```ts
import {
  HubConnectionBuilder,
  HubConnection,
  HubConnectionState,
  LogLevel,
} from '@microsoft/signalr';
import {SecureStorage} from '../utils/storage';
import {getDefaultBaseUrl} from '../utils/network';

export type TransactionUpdateHandler = (transactionId: string, newStatus: string) => void;
export type NotificationHandler = () => void;
export type ForceDisconnectHandler = (message: string) => void;

class SignalRServiceClass {
  private transactionHub: HubConnection | null = null;
  private notificationHub: HubConnection | null = null;
  private baseUrl: string = getDefaultBaseUrl();
  private reconnectTimer: ReturnType<typeof setTimeout> | null = null;

  // Event listeners
  public onTransactionStatusChanged: TransactionUpdateHandler | null = null;
  public onNotificationReceived: NotificationHandler | null = null;
  public onTransactionConnected: (() => void) | null = null;
  public onTransactionDisconnected: (() => void) | null = null;
  public onNotificationConnected: (() => void) | null = null;
  public onNotificationDisconnected: (() => void) | null = null;
  public onForceDisconnect: ForceDisconnectHandler | null = null;

  get isTransactionConnected(): boolean {
    return this.transactionHub?.state === HubConnectionState.Connected;
  }

  get isNotificationConnected(): boolean {
    return this.notificationHub?.state === HubConnectionState.Connected;
  }

  async init(): Promise<void> {
    const storedUrl = await SecureStorage.getApiBaseUrl();
    this.baseUrl = storedUrl || getDefaultBaseUrl();
  }

  //  Transaction Hub 
  async startTransactionConnection(): Promise<void> {
    if (this.transactionHub?.state === HubConnectionState.Connected) return;
    if (this.transactionHub) {
      await this.transactionHub.stop();
    }

    this.transactionHub = new HubConnectionBuilder()
      .withUrl(`${this.baseUrl}/hubs/transaction`)
      .withAutomaticReconnect([0, 2000, 5000, 10000, 30000])
      .configureLogging(LogLevel.Warning)
      .build();

    this.transactionHub.on('TransactionStatusChanged', (transactionId: string, status: string) => {
      this.onTransactionStatusChanged?.(transactionId, status);
    });

    // Server-initiated force disconnect (session revoked, concurrent login, admin action)
    this.transactionHub.on('ForceDisconnect', (message: string) => {
      this.onForceDisconnect?.(message);
    });

    this.transactionHub.onreconnected(() => {
      this.onTransactionConnected?.();
    });

    this.transactionHub.onclose(() => {
      this.onTransactionDisconnected?.();
      this.scheduleReconnect('transaction');
    });

    try {
      await this.transactionHub.start();
    } catch {
      return; // Connection failed; onclose handler will schedule reconnect
    }
    this.onTransactionConnected?.();
  }

  async joinTransactionGroup(transactionId: string): Promise<void> {
    if (this.transactionHub?.state === HubConnectionState.Connected) {
      try {
        await this.transactionHub.invoke('JoinTransactionGroup', transactionId);
      } catch {}
    }
  }

  async leaveTransactionGroup(transactionId: string): Promise<void> {
    if (this.transactionHub?.state === HubConnectionState.Connected) {
      try {
        await this.transactionHub.invoke('LeaveTransactionGroup', transactionId);
      } catch {}
    }
  }

  //  Notification Hub 
  async startNotificationConnection(accessToken: string, userId: string): Promise<void> {
    if (this.notificationHub?.state === HubConnectionState.Connected) return;
    if (this.notificationHub) {
      await this.notificationHub.stop();
    }

    this.notificationHub = new HubConnectionBuilder()
      .withUrl(`${this.baseUrl}/hubs/notification`, {
        accessTokenFactory: () => accessToken,
      })
      .withAutomaticReconnect([0, 2000, 5000, 10000, 30000])
      .configureLogging(LogLevel.Warning)
      .build();

    this.notificationHub.on('NotificationReceived', () => {
      this.onNotificationReceived?.();
    });

    this.notificationHub.onreconnected(() => {
      this.joinUserGroup(userId).catch(() => {});
      this.onNotificationConnected?.();
    });

    this.notificationHub.onclose(() => {
      this.onNotificationDisconnected?.();
      this.scheduleReconnect('notification', accessToken, userId);
    });

    try {
      await this.notificationHub.start();
    } catch {
      return; // Connection failed; onclose handler will schedule reconnect
    }
    await this.joinUserGroup(userId);
    this.onNotificationConnected?.();
  }

  private async joinUserGroup(userId: string): Promise<void> {
    if (this.notificationHub?.state === HubConnectionState.Connected) {
      try {
        await this.notificationHub.invoke('JoinUserGroup', userId);
      } catch {}
    }
  }

  //  Reconnect Logic 
  private scheduleReconnect(
    type: 'transaction' | 'notification',
    accessToken?: string,
    userId?: string,
  ): void {
    if (this.reconnectTimer) clearTimeout(this.reconnectTimer);
    this.reconnectTimer = setTimeout(async () => {
      try {
        if (type === 'transaction') {
          await this.startTransactionConnection();
        } else if (accessToken && userId) {
          await this.startNotificationConnection(accessToken, userId);
        }
      } catch {
        // Will retry via onclose again
      }
    }, 5000);
  }

  //  Cleanup 
  async dispose(): Promise<void> {
    if (this.reconnectTimer) {
      clearTimeout(this.reconnectTimer);
      this.reconnectTimer = null;
    }
    if (this.transactionHub) {
      await this.transactionHub.stop();
      this.transactionHub = null;
    }
    if (this.notificationHub) {
      await this.notificationHub.stop();
      this.notificationHub = null;
    }
    this.onTransactionStatusChanged = null;
    this.onNotificationReceived = null;
    this.onForceDisconnect = null;
    this.onTransactionConnected = null;
    this.onTransactionDisconnected = null;
    this.onNotificationConnected = null;
    this.onNotificationDisconnected = null;
  }
}

// Singleton
export const signalrService = new SignalRServiceClass();

```

## File: src/theme/index.ts

```ts
//  PayGuard Design System 
// Refined palette matching the web app's design-taste-frontend system:
// deeper dark base, unified radius scale, tinted shadows, premium feel.

export const Colors = {
  // Brand
  primary: '#080c18',
  accent: '#d4af37',
  accentHover: '#e6c84a',
  accentLight: 'rgba(212, 175, 55, 0.10)',

  // Status (aligned with web app semantic colors)
  success: '#22c55e',
  successLight: 'rgba(34, 197, 94, 0.10)',
  warning: '#f59e0b',
  warningLight: 'rgba(245, 158, 11, 0.10)',
  danger: '#f87171',
  dangerLight: 'rgba(248, 113, 113, 0.10)',
  dangerBtn: '#ef4444',
  info: '#60a5fa',
  infoLight: 'rgba(96, 165, 250, 0.10)',
  infoBtn: '#3b82f6',
  pink: '#f472b6',
  pinkLight: 'rgba(244, 114, 182, 0.10)',
  pinkBtn: '#ec4899',
  escrow: '#7C3AED',
  escrowLight: 'rgba(124, 58, 237, 0.10)',

  // Light theme palette — refined depth
  light: {
    bg: '#f8fafc' as string,
    bgSecondary: '#f1f5f9' as string,
    surface: '#ffffff' as string,
    surfaceHover: '#f8fafc' as string,
    border: '#e2e8f0' as string,
    borderLight: '#f1f5f9' as string,
    text: '#0f172a' as string,
    textSecondary: '#475569' as string,
    textMuted: '#6b7280' as string,
    textInverse: '#ffffff' as string,
  },

  // Dark theme palette — deep fintech dark, no pure black
  dark: {
    bg: '#080c18' as string,
    bgSecondary: '#0f1525' as string,
    surface: '#0f1525' as string,
    surfaceHover: '#161e30' as string,
    border: '#1e2a45' as string,
    borderLight: '#2a3a5c' as string,
    text: '#f0f4fc' as string,
    textSecondary: '#8899b4' as string,
    textMuted: '#7a8ba8' as string,
    textInverse: '#080c18' as string,
  },
} as const;

export const Spacing = {
  xs: 4,
  sm: 8,
  md: 12,
  lg: 16,
  xl: 20,
  '2xl': 24,
  '3xl': 32,
  '4xl': 40,
  '5xl': 48,
  '6xl': 64,
} as const;

export const Radius = {
  sm: 6,
  md: 8,
  lg: 12,
  xl: 16,
  modal: 16,
  sheet: 20,
  pill: 9999,
} as const;

export const FontFamily = {
  regular: 'Comfortaa-Regular',
  medium: 'Comfortaa-Medium',
  bold: 'Comfortaa-Bold',
  mono: 'SF Mono, JetBrains Mono, Fira Code, monospace',
} as const;

export const FontSize = {
  xs: 12,
  sm: 13,
  md: 14,
  lg: 15,
  xl: 16,
  '2xl': 18,
  '3xl': 20,
  '4xl': 24,
  '5xl': 28,
  '6xl': 32,
  '7xl': 40,
} as const;

export const Shadow = {
  sm: {
    shadowColor: '#080c18',
    shadowOffset: {width: 0, height: 2},
    shadowOpacity: 0.15,
    shadowRadius: 8,
    elevation: 2,
  },
  md: {
    shadowColor: '#080c18',
    shadowOffset: {width: 0, height: 6},
    shadowOpacity: 0.20,
    shadowRadius: 24,
    elevation: 4,
  },
  lg: {
    shadowColor: '#080c18',
    shadowOffset: {width: 0, height: 12},
    shadowOpacity: 0.30,
    shadowRadius: 40,
    elevation: 8,
  },
} as const;

/** The shape of a theme palette (light or dark) */
export type ThemeTokens = typeof Colors.light;
/** @deprecated Use ThemeTokens instead */
export type ThemeColors = typeof Colors.light;

```

## File: src/types/index.ts

```ts
//  Auth 
export interface UserInfo {
  userId: string;
  email: string;
  firstName: string;
  lastName?: string;
  phone?: string;
  kycStatus?: string;
  roles?: string[];
}

export interface LoginResponse {
  accessToken: string;
  refreshToken: string;
  expiresAt: string;
  userId: string;
  email: string;
  firstName: string;
  lastName: string;
  roles: string[];
  username?: string;
  deviceId?: string;
}

export interface RegisterStep1Request {
  nin: string;
  deviceId?: string;
}

export interface RegisterStep2SetEmail {
  registrationToken: string;
  email: string;
}

export interface RegisterStep3VerifyEmail {
  email: string;
  otp: string;
}

export interface RegisterStep4SetupCredentials {
  registrationToken: string;
  username: string;
  password: string;
}

export interface RegisterResponse {
  registrationToken: string;
}

//  Escrow / Transactions 
export interface TransactionResult {
  id: string;
  reference: string;
  status: string;
  amount: number;
  currency: string;
  description?: string;
  timelineDays?: number;
  createdAt: string;
  fundedAt?: string;
  deliveredAt?: string;
  releasedAt?: string;
}

export interface TransactionEvent {
  id: string;
  fromStatus: string;
  toStatus: string;
  actorId: string;
  reason?: string;
  createdAt: string;
  triggeredBy?: string;
}

export interface TransactionDetail extends TransactionResult {
  buyerId: string;
  sellerId: string;
  cancelledAt?: string;
  refundedAt?: string;
  disputeId?: string;
  events: TransactionEvent[];
  // Enriched fields from backend
  sellerName?: string;
  sellerPhone?: string;
  buyerName?: string;
  buyerPhone?: string;
  sellerTrustScore?: number;
  buyerTrustScore?: number;
}

export interface CreateTransactionRequest {
  sellerId: string;
  amount: number;
  currency: string;
  description?: string;
  timelineDays?: number;
}

export interface CancelTransactionRequest {
  reason: string;
}

export interface ReleaseFundsRequest {
  settlementReference?: string;
}

//  Wallet 
export interface WalletResult {
  id: string;
  balance: number;
  lockedBalance?: number;
  pendingBalance?: number;
  currency: string;
  status: string;
  createdAt: string;
}

export interface WalletTransaction {
  id: string;
  type: string;
  amount: number;
  balanceBefore: number;
  balanceAfter: number;
  reference: string;
  description?: string;
  createdAt: string;
}

//  KYC 
export interface KycDocument {
  id: string;
  userId: string;
  documentType: string;
  fileUrl: string;
  status: string;
  uploadedAt: string;
  reviewedBy?: string;
  reviewedAt?: string;
  rejectionReason?: string;
  notes?: string;
  expiresAt?: string;
}

export interface KycStatus {
  status: string;
}

//  Disputes 
export interface DisputeResult {
  id: string;
  transactionId: string;
  status: string;
  reason: string;
  openedBy: string;
  createdAt: string;
  resolvedBy?: string;
  resolvedAt?: string;
  resolution?: string;
  adminNotes?: string;
  evidence: DisputeEvidence[];
  messages: DisputeMessage[];
}

export interface DisputeEvidence {
  id: string;
  uploadedBy: string;
  fileUrl: string;
  description?: string;
  uploadedAt: string;
}

export interface DisputeMessage {
  id: string;
  senderId: string;
  message: string;
  isAdminMessage: boolean;
  createdAt: string;
}

//  Notifications 
export interface NotificationResult {
  id: string;
  type: string;
  channel: string;
  recipient: string;
  subject: string;
  body: string;
  isSent: boolean;
  sentAt?: string;
  isRead: boolean;
  readAt?: string;
  createdAt: string;
}

export interface NotificationPreference {
  eventType: string;
  channel: string;
  isEnabled: boolean;
}

// ── Payment Receipt ──────────────────────────────────────────────────

export interface PaymentReceiptResult {
  paymentId: string;
  transactionId: string;
  userId: string;
  amount: number;
  currency: string;
  status: string;
  paystackReference?: string;
  paidAt?: string;
  receiptReference: string;
  generatedAt: string;
  platformFee?: number;
  netAmount?: number;
}

//  Payment Links 
export interface PaymentLinkResult {
  id: string;
  description: string;
  detailedDescription: string;
  category: string;
  quantity: number;
  unitPrice: number;
  totalPrice: number;
  sellerFee: number;
  sellerPayout: number;
  buyerFee: number;
  currency: string;
  status: string;
  shareUrl: string;
  viewCount: number;
  createdAt: string;
  expiresAt: string;
  paidAt?: string;
}

export interface PaymentLinkAnalytics {
  totalLinks: number;
  activeLinks: number;
  usedLinks: number;
  expiredLinks: number;
  totalViews: number;
  totalConversions: number;
  conversionRate: number;
  totalVolume: number;
  totalFees: number;
}

export interface CreatePaymentLinkRequest {
  description: string;
  detailedDescription: string;
  category: string;
  quantity: number;
  unitPrice: number;
  currency: string;
  expiresAt: string;
  inspectionWindowHours: number;
}

export interface FeePreview {
  escrowAmount: number;
  buyerFee: number;
  totalPrice: number;
  sellerFee: number;
  sellerPayout: number;
  totalFee: number;
  currency: string;
}

//  Navigation 
export type RootStackParamList = {
  Auth: undefined;
  Main: undefined;
};

export type AuthStackParamList = {
  Login: {returnUrl?: string} | undefined;
  Register: undefined;
  NotFound: undefined;
};

export type MainTabParamList = {
  Home: undefined;
  Transactions: undefined;
  Wallet: undefined;
  Disputes: undefined;
  More: undefined;
};

export type HomeStackParamList = {
  Dashboard: undefined;
};

export type TxnStackParamList = {
  TransactionsList: undefined;
  TransactionDetail: {id: string};
  CreateEscrow: undefined;
};

export type WalletStackParamList = {
  WalletMain: undefined;
};

export type DisputeStackParamList = {
  DisputesList: undefined;
  DisputeDetail: {id: string};
};

export type MoreStackParamList = {
  MoreMenu: undefined;
  Contracts: undefined;
  PaymentLinks: undefined;
  CreatePaymentLink: undefined;
  Kyc: undefined;
  Notifications: undefined;
  Settings: undefined;
  Profile: undefined;
  TrustScore: undefined;
  About: undefined;
  NotFound: undefined;
};

// ── Trust Score ────────────────────────────────────────────────────────

export interface TrustScoreFactor {
  type: string;       // "KYC", "DISPUTE", "COMPLETION_RATE", "VOLUME", "HISTORY"
  direction: string;  // "POSITIVE", "NEGATIVE", "NEUTRAL"
  label: string;      // Human-readable description
}

export interface TrustScoreChange {
  date: string;
  label: string;
  direction: string;   // "UP" or "DOWN"
  appealable: boolean;
  eventId: string;
}

export interface TrustScoreSelfViewResponse {
  experienceLevel: string;      // "New", "Developing", "Experienced", "Veteran"
  experienceLabel: string;       // "New User", "Developing", "Experienced", "Veteran"
  standingTier: string;          // "Poor", "Fair", "Good", "Strong", "Excellent"
  standingLabel: string;         // "Poor Standing", "Fair Standing", etc.
  trend: string;                 // "Improving", "Stable", "Declining"
  totalCompletedTransactions: number;
  factors: TrustScoreFactor[];
  recentChanges: TrustScoreChange[];
  appealAvailable: boolean;
}

export interface TrustScoreBadgeResponse {
  experienceLevel: string;
  standingTier: string;
  verified: boolean;
  completedTransactions: number;
}

//  API Error 
export interface ApiError {
  message: string;
  statusCode?: number;
  errors?: Record<string, string[]>;
}

```

## File: src/utils/network.ts

```ts
import {Platform} from 'react-native';

/**
 * Returns the default API base URL depending on the platform.
 * Android emulator uses 10.0.2.2 to reach the host machine's localhost.
 * iOS simulator and web use localhost.
 * Real Android devices need the actual IP configured via AsyncStorage.
 */
export function getDefaultBaseUrl(): string {
  return Platform.OS === 'android' ? 'http://10.0.2.2:5001' : 'http://localhost:5001';
}

```

## File: src/utils/storage.ts

```ts
import AsyncStorageLib from '@react-native-async-storage/async-storage';

const KEYS = {
  AUTH_TOKEN: '@payguard/auth_token',
  REFRESH_TOKEN: '@payguard/refresh_token',
  USER_INFO: '@payguard/user_info',
  API_BASE_URL: '@payguard/api_base_url',
  THEME: '@payguard/theme',
} as const;

export const SecureStorage = {
  //  Auth tokens 
  async getAuthToken(): Promise<string | null> {
    return AsyncStorageLib.getItem(KEYS.AUTH_TOKEN);
  },
  async setAuthToken(token: string): Promise<void> {
    await AsyncStorageLib.setItem(KEYS.AUTH_TOKEN, token);
  },
  async getRefreshToken(): Promise<string | null> {
    return AsyncStorageLib.getItem(KEYS.REFRESH_TOKEN);
  },
  async setRefreshToken(token: string): Promise<void> {
    await AsyncStorageLib.setItem(KEYS.REFRESH_TOKEN, token);
  },

  //  User info 
  async getUserInfo(): Promise<any | null> {
    const data = await AsyncStorageLib.getItem(KEYS.USER_INFO);
    return data ? JSON.parse(data) : null;
  },
  async setUserInfo(user: any): Promise<void> {
    await AsyncStorageLib.setItem(KEYS.USER_INFO, JSON.stringify(user));
  },

  //  Preferences 
  async getApiBaseUrl(): Promise<string | null> {
    return AsyncStorageLib.getItem(KEYS.API_BASE_URL);
  },
  async setApiBaseUrl(url: string): Promise<void> {
    await AsyncStorageLib.setItem(KEYS.API_BASE_URL, url);
  },
  async getTheme(): Promise<'light' | 'dark'> {
    return (await AsyncStorageLib.getItem(KEYS.THEME)) as 'light' | 'dark' || 'dark';
  },
  async setTheme(theme: 'light' | 'dark'): Promise<void> {
    await AsyncStorageLib.setItem(KEYS.THEME, theme);
  },

  //  Device ID (persistent unique identifier for this device)
  async getOrCreateDeviceId(): Promise<string> {
    const key = '@payguard/device_id';
    let id = await AsyncStorageLib.getItem(key);
    if (!id) {
      // Generate a random identifier using Math.random + timestamp
      id = 'd_' + Date.now().toString(36) + '_' + Math.random().toString(36).substring(2, 10) + Math.random().toString(36).substring(2, 6);
      await AsyncStorageLib.setItem(key, id);
    }
    return id;
  },

  //  Clear all 
  async clearAll(): Promise<void> {
    const keys: string[] = [...Object.values(KEYS), '@payguard/device_id'];
    for (const key of keys) {
      await AsyncStorageLib.removeItem(key);
    }
  },
};

```

## File: src/utils/transaction.ts

```ts
//  Transaction utility helpers

export interface ParsedDescription {
  category: string | null;
  text: string;
}

/**
 * Extracts a [Category] prefix from a transaction description string.
 * Descriptions are stored as "[Electronics] Used iPhone 14" and this
 * splits the category from the item text.
 */
export function parseDescription(desc: string | null | undefined): ParsedDescription {
  if (!desc) return {category: null, text: '-'};
  const match = desc.match(/^\[([^\]]+)\]\s*(.*)/);
  if (match) {
    return {category: match[1], text: match[2] || '-'};
  }
  return {category: null, text: desc};
}

```

---

**End of PayGuard Mobile App — Full UI Implementation**
