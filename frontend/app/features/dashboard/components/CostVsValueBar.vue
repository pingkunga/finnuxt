<script setup lang="ts">
import { use } from 'echarts/core'
import { CanvasRenderer } from 'echarts/renderers'
import { BarChart } from 'echarts/charts'
import { GridComponent, TooltipComponent, LegendComponent } from 'echarts/components'
import VChart from 'vue-echarts'

use([CanvasRenderer, BarChart, GridComponent, TooltipComponent, LegendComponent])

const props = defineProps<{ rows: { label: string, cost: number, value: number }[] }>()
const { locale, t } = useI18n()
const dark = computed(() => useColorMode().value === 'dark')
const axisColor = computed(() => dark.value ? '#94a3b8' : '#64748b')

const option = computed(() => ({
  grid: { left: 8, right: 16, top: 36, bottom: 8, containLabel: true },
  legend: { top: 0, textStyle: { color: dark.value ? '#cbd5e1' : '#475569' } },
  tooltip: { trigger: 'axis', axisPointer: { type: 'shadow' }, valueFormatter: (v: number) => formatBaht(v) },
  xAxis: { type: 'category', data: props.rows.map(r => r.label), axisLabel: { color: axisColor.value } },
  yAxis: {
    type: 'value',
    axisLabel: { color: axisColor.value, formatter: (v: number) => `${(v / 1000).toLocaleString(locale.value === 'en' ? 'en-GB' : 'th-TH')}k` },
    splitLine: { lineStyle: { color: dark.value ? '#334155' : '#e2e8f0' } }
  },
  series: [
    { name: t('dashboard.costBasis'), type: 'bar', data: props.rows.map(r => r.cost), itemStyle: { color: '#f59e0b' } },
    { name: t('dashboard.marketValue'), type: 'bar', data: props.rows.map(r => r.value), itemStyle: { color: '#10b981' } }
  ]
}))
</script>

<template>
  <ClientOnly>
    <VChart :option="option" autoresize style="height: 280px" />
  </ClientOnly>
</template>
