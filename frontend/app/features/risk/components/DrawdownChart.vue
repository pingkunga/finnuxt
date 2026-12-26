<script setup lang="ts">
import { use } from 'echarts/core'
import { CanvasRenderer } from 'echarts/renderers'
import { LineChart } from 'echarts/charts'
import { GridComponent, TooltipComponent, LegendComponent } from 'echarts/components'
import VChart from 'vue-echarts'
import type { RiskResponse } from '../composables/useRisk'

use([CanvasRenderer, LineChart, GridComponent, TooltipComponent, LegendComponent])

const props = defineProps<{ points: RiskResponse['drawdown'] }>()
const { t } = useI18n()
const dark = computed(() => useColorMode().value === 'dark')
const axisColor = computed(() => dark.value ? '#94a3b8' : '#64748b')

const option = computed(() => ({
  grid: { left: 8, right: 16, top: 36, bottom: 8, containLabel: true },
  legend: { top: 0, textStyle: { color: dark.value ? '#cbd5e1' : '#475569' } },
  tooltip: { trigger: 'axis', valueFormatter: (v: number) => `${v.toFixed(1)}%` },
  xAxis: { type: 'category', data: props.points.map(p => formatDate(p.date)), axisLabel: { color: axisColor.value } },
  yAxis: {
    type: 'value',
    max: 0,
    axisLabel: { color: axisColor.value, formatter: (v: number) => `${v}%` },
    splitLine: { lineStyle: { color: dark.value ? '#334155' : '#e2e8f0' } }
  },
  series: [
    { name: t('risk.holdings'), type: 'line', data: props.points.map(p => p.holdingsPct), showSymbol: false, lineStyle: { width: 2, color: '#ef4444' }, itemStyle: { color: '#ef4444' }, areaStyle: { color: 'rgba(239,68,68,0.10)' } },
    { name: t('risk.equalWeight'), type: 'line', data: props.points.map(p => p.equalWeightPct), showSymbol: false, lineStyle: { width: 2, type: 'dashed', color: '#94a3b8' }, itemStyle: { color: '#94a3b8' } }
  ]
}))
</script>

<template>
  <ClientOnly>
    <VChart :option="option" autoresize style="height: 280px" />
  </ClientOnly>
</template>
