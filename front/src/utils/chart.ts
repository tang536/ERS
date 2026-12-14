import * as echarts from 'echarts/core'
import { LineChart, BarChart, PieChart } from 'echarts/charts'
import {
  GridComponent,
  TooltipComponent,
  LegendComponent,
  TitleComponent,
  DatasetComponent,
  TransformComponent,
} from 'echarts/components'
import { LabelLayout, UniversalTransition } from 'echarts/features'
import { CanvasRenderer } from 'echarts/renderers'

echarts.use([
  LineChart,
  BarChart,
  PieChart,
  GridComponent,
  TooltipComponent,
  LegendComponent,
  TitleComponent,
  DatasetComponent,
  TransformComponent,
  LabelLayout,
  UniversalTransition,
  CanvasRenderer,
])

export default echarts

export function chartTheme(theme: boolean | 'light' | 'dark' | 'pink') {
  const t = typeof theme === 'boolean' ? (theme ? 'dark' : 'light') : theme
  if (t === 'pink') {
    return {
      axisLine: '#e8c5d0',
      axisLabel: '#7b5f68',
      nameText: '#8a6b75',
      splitLine: 'rgba(201, 75, 110, 0.12)',
      tooltipBg: '#fffafb',
      tooltipText: '#33232a',
      tooltipBorder: '#e2bcc7',
      barLabel: '#33232a',
      gap: '#fffdfd',
      pieText: '#7b5f68',
    }
  }
  return t === 'dark'
    ? {
      axisLine: '#334155',
      axisLabel: '#94a3b8',
      nameText: '#94a3b8',
      splitLine: 'rgba(148, 163, 184, 0.14)',
      tooltipBg: '#1a2334',
      tooltipText: '#e2e8f0',
      tooltipBorder: '#2c3a52',
      barLabel: '#e2e8f0',
      gap: '#151c2c',
      pieText: '#94a3b8',
    }
    : {
      axisLine: '#e2e8f0',
      axisLabel: '#64748b',
      nameText: '#94a3b8',
      splitLine: '#f1f5f9',
      tooltipBg: '#ffffff',
      tooltipText: '#0f172a',
      tooltipBorder: '#e2e8f0',
      barLabel: '#0f172a',
      gap: '#ffffff',
      pieText: '#64748b',
    }
}
