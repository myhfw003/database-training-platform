import { theme, type ThemeConfig } from 'antd';

// 深色底 + 浅青色主色调（浅青用于主按钮、选中态、进度与链接）
export const appTheme: ThemeConfig = {
  algorithm: theme.darkAlgorithm,
  token: {
    colorPrimary: '#5CE1E6',
    colorInfo: '#5CE1E6',
    colorLink: '#6FE8EC',
    colorLinkHover: '#9AF3F5',
    colorSuccess: '#3DDC97',
    colorWarning: '#F2B84B',
    colorError: '#FF6B6B',
    // 浅青色实底按钮/徽标上的文字用深色，保证对比度
    colorTextLightSolid: '#052026',
    colorText: '#E4F6F8',
    colorTextSecondary: '#9EC5CE',
    colorTextTertiary: '#6E9AA3',
    colorTextQuaternary: '#4F7A82',
    colorBgBase: '#061318',
    colorBgLayout: '#061318',
    colorBgContainer: '#0B2129',
    colorBgElevated: '#10303A',
    colorBorder: '#1B4551',
    colorBorderSecondary: '#14343F',
    colorFillSecondary: 'rgba(92, 225, 230, 0.08)',
    colorFillTertiary: 'rgba(92, 225, 230, 0.06)',
    colorFillQuaternary: 'rgba(92, 225, 230, 0.04)',
    borderRadius: 8,
    controlHeight: 34,
    fontFamily:
      "'PingFang SC', 'Microsoft YaHei', 'HarmonyOS Sans SC', -apple-system, BlinkMacSystemFont, 'Segoe UI', Roboto, sans-serif",
  },
  components: {
    Layout: {
      headerBg: '#081A20',
      bodyBg: '#061318',
      siderBg: '#081A20',
    },
    Menu: {
      darkItemBg: 'transparent',
      darkSubMenuItemBg: '#081A20',
      darkItemColor: '#B8D6DB',
      darkItemHoverColor: '#E6FAFB',
      darkItemHoverBg: '#10303A',
      darkItemSelectedBg: '#123B45',
      darkItemSelectedColor: '#5CE1E6',
    },
    Table: {
      headerBg: '#0E2A32',
      rowHoverBg: '#10303A',
      borderColor: '#14343F',
    },
    Card: {
      colorBgContainer: '#0B2129',
    },
    Tabs: {
      itemColor: '#9EC5CE',
      itemSelectedColor: '#5CE1E6',
      itemHoverColor: '#E4F6F8',
      inkBarColor: '#5CE1E6',
    },
    Segmented: {
      itemSelectedBg: '#123B45',
      itemSelectedColor: '#5CE1E6',
      trackBg: '#0B2129',
    },
    Modal: {
      contentBg: '#0B2129',
      headerBg: '#0B2129',
    },
    Drawer: {
      colorBgElevated: '#081A20',
    },
  },
};
