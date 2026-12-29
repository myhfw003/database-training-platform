import { theme, type ThemeConfig } from 'antd';

// 与原型（prototype/src/theme.ts）保持同一套深色 token
export const appTheme: ThemeConfig = {
  algorithm: theme.darkAlgorithm,
  token: {
    colorPrimary: '#4C8DFF',
    colorBgBase: '#070D1A',
    colorBgContainer: '#0C1528',
    colorBgElevated: '#101C33',
    colorBorder: '#1F3354',
    borderRadius: 8,
    fontFamily:
      "'PingFang SC', 'Microsoft YaHei', 'HarmonyOS Sans SC', -apple-system, BlinkMacSystemFont, 'Segoe UI', Roboto, sans-serif",
  },
};
