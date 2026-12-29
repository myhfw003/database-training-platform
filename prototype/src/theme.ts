import { theme, type ThemeConfig } from 'antd';

export const appTheme: ThemeConfig = {
  algorithm: theme.darkAlgorithm,
  token: {
    colorPrimary: '#4C8DFF',
    colorInfo: '#4C8DFF',
    colorSuccess: '#34D399',
    colorWarning: '#FBBF24',
    colorError: '#F87171',
    colorBgBase: '#070D1A',
    colorBgContainer: '#0C1528',
    colorBgElevated: '#101C33',
    colorBorder: '#1F3354',
    colorBorderSecondary: '#16253F',
    colorText: '#E6EDF7',
    colorTextSecondary: '#8DA2C0',
    colorTextTertiary: '#64799A',
    borderRadius: 8,
    fontFamily: '-apple-system, "PingFang SC", "Microsoft YaHei", "Noto Sans SC", sans-serif',
    fontFamilyCode: '"JetBrains Mono", Consolas, monospace',
  },
  components: {
    Layout: { headerBg: '#0C1528', siderBg: '#0A1222', bodyBg: '#070D1A' },
    Card: { colorBgContainer: '#0C1528' },
    Table: { headerBg: '#101C33', rowHoverBg: '#12203A' },
    Modal: { contentBg: '#0C1528', headerBg: '#0C1528' },
  },
};
