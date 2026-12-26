<script setup lang="ts">
import { use } from 'echarts/core'
import { CanvasRenderer } from 'echarts/renderers'
import { BarChart } from 'echarts/charts'
import { GridComponent, TooltipComponent, LegendComponent } from 'echarts/components'
import VChart from 'vue-echarts'
import type { RiskAsset } from '../composables/useRisk'

use([CanvasRenderer, BarChart, GridComponent, TooltipComponent, LegendComponent])

const props = defineProps<{ assets: RiskAsset[] }>()
const { t } = useI18n()
const dark = computed(() => useColorMode().value === 'dark')
const axisColor = computed(() => dark.value ? '#94a3b8' : '#64748b')
const pct = (v: number) => `${v.toFixed(1)}%`

// Weight next to the share of portfolio risk the same asset carries: the gap is the concentration.
const option = computed(() => ({
  grid: { left: 8, right: 16, top: 36, bottom: 8, containLabel: true },
  legend: { top: 0, textStyle: { color: dark.value ? '#cbd5e1' : '#475569' } },
  tooltip: { trigger: 'axis', axisPointer: { type: 'shadow' }, valueFormatter: pct },
  xAxis: { type: 'category', data: props.assets.map(a => a.ticker.replace('.BK', '')), axisLabel: { color: axisColor.value, interval: 0, rotate: 45 } },
  yAxis: {
    type: 'value',
    axisLabel: { color: axisColor.value, formatter: (v: number) => `${v}%` },
    splitLine: { lineStyle: { color: dark.value ? '#334155' : '#e2e8f0' } }
  },
  series: [
    { name: t('risk.weight'), type: 'bar', data: props.assets.map(a => a.weightPct), itemStyle: { color: '#10b981' } },
    { name: t('risk.riskContribution'), type: 'bar', data: props.assets.map(a => a.riskContributionPct), itemStyle: { color: '#ef4444' } },
    { name: t('risk.equalWeightRc'), type: 'bar', data: props.assets.map(a => a.equalWeightRiskContributionPct), itemStyle: { color: '#94a3b8' } }
  ]
}))
</script>

<template>
  <ClientOnly>
    <VChart :option="option" autoresize style="height: 320px" />
  </ClientOnly>
</template>
