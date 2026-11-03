<script setup lang="ts">
import { use } from 'echarts/core'
import { CanvasRenderer } from 'echarts/renderers'
import { LineChart } from 'echarts/charts'
import { GridComponent, TooltipComponent, LegendComponent } from 'echarts/components'
import VChart from 'vue-echarts'
import type { HistoryPoint } from '../composables/useDashboard'

use([CanvasRenderer, LineChart, GridComponent, TooltipComponent, LegendComponent])

const props = defineProps<{ points: HistoryPoint[] }>()
const { locale, t } = useI18n()
const dark = computed(() => useColorMode().value === 'dark')

const option = computed(() => ({
  grid: { left: 8, right: 16, top: 36, bottom: 8, containLabel: true },
  legend: { top: 0, textStyle: { color: dark.value ? '#cbd5e1' : '#475569' } },
  tooltip: {
    trigger: 'axis',
    valueFormatter: (v: number) => formatBaht(v)
  },
  xAxis: {
    type: 'category',
    data: props.points.map(p => formatDate(p.date)),
    axisLabel: { color: dark.value ? '#94a3b8' : '#64748b' }
  },
  yAxis: {
    type: 'value',
    scale: true,
    axisLabel: { color: dark.value ? '#94a3b8' : '#64748b', formatter: (v: number) => `${(v / 1000).toLocaleString(locale.value === 'en' ? 'en-GB' : 'th-TH')}k` },
    splitLine: { lineStyle: { color: dark.value ? '#334155' : '#e2e8f0' } }
  },
  series: [{
    name: t('dashboard.marketValue'),
    type: 'line',
    data: props.points.map(p => p.netWorth),
    smooth: true,
    showSymbol: props.points.length < 24,
    lineStyle: { width: 3, color: '#10b981' },
    itemStyle: { color: '#10b981' },
    areaStyle: { color: 'rgba(16,185,129,0.12)' }
  }, {
    name: t('dashboard.costBasis'),
    type: 'line',
    data: props.points.map(p => p.costBasis),
    smooth: true,
    showSymbol: false,
    lineStyle: { width: 2, type: 'dashed', color: '#f59e0b' },
    itemStyle: { color: '#f59e0b' }
  }]
}))
</script>

<template>
  <ClientOnly>
    <VChart :option="option" autoresize style="height: 280px" />
  </ClientOnly>
</template>
