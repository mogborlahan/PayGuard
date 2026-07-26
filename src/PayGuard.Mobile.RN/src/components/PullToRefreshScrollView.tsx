/**
 * PullToRefreshScrollView
 *
 * Reusable wrapper around ScrollView with built-in pull-to-refresh (RefreshControl).
 * Both KycScreen and ProfileScreen can use this instead of duplicating the
 * RefreshControl setup.
 *
 * Usage:
 *   <PullToRefreshScrollView refreshing={refreshing} onRefresh={handleRefresh}>
 *     <YourContent />
 *   </PullToRefreshScrollView>
 */

import React from 'react';
import {ScrollView, RefreshControl, StyleProp, ViewStyle} from 'react-native';

interface PullToRefreshScrollViewProps {
  /** Whether a refresh is currently in progress */
  refreshing: boolean;
  /** Called when the user pulls down to refresh */
  onRefresh: () => void;
  /** Style applied to the ScrollView */
  style?: StyleProp<ViewStyle>;
  /** Style applied to the inner content container */
  contentContainerStyle?: StyleProp<ViewStyle>;
  /** Children to render inside the scroll view */
  children: React.ReactNode;
}

const PullToRefreshScrollView: React.FC<PullToRefreshScrollViewProps> = ({
  refreshing,
  onRefresh,
  style,
  contentContainerStyle,
  children,
}) => {
  return (
    <ScrollView
      style={style}
      contentContainerStyle={contentContainerStyle}
      refreshControl={
        <RefreshControl refreshing={refreshing} onRefresh={onRefresh} />
      }>
      {children}
    </ScrollView>
  );
};

export default PullToRefreshScrollView;
