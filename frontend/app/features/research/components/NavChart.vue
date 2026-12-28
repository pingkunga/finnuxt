<script setup lang="ts">
import { use } from 'echarts/core'
import { CanvasRenderer } from 'echarts/renderers'
import { LineChart } from 'echarts/charts'
import { GridComponent, TooltipComponent, LegendComponent } from 'echarts/components'
import VChart from 'vue-echarts'
import type { WfRun } from '../composables/useWalkForward'

use([CanvasRenderer, LineChart, GridComponent, TooltipComponent, LegendComponent])

const props = defineProps<{ runs: WfRun[], baselineNames: string[] }>()
const { t } = useI18n()
const dark = computed(() => useColorMode().value === 'dark')
const axisColor = computed(() => dark.value ? '#94a3b8' : '#64748b')
const shown = computed(() => props.runs.filter(r => r.available && r.nav.length))
const dates = computed(() => shown.value[0]?.nav.map(p => formatDate(p.date)) ?? [])

const option = computed(() => ({
  grid: { left: 8, right: 16, top: 56, bottom: 8, containLabel: true },
  legend: { top: 0, type: 'scroll', textStyle: { color: dark.value ? '#cbd5e1' : '#475569' } },
  tooltip: { trigger: 'axis', valueFormatter: (v: number) => v.toFixed(3) },
  xAxis: { type: 'category', data: dates.value, axisLabel: { color: axisColor.value } },
  yAxis: { type: 'value', scale: true, axisLabel: { color: axisColor.value }, splitLine: { lineStyle: { color: dark.value ? '#334155' : '#e2e8f0' } } },
  series: shown.value.map(r => ({
    name: t(`research.names.${r.name}`, r.name),
    type: 'line',
    data: r.nav.map(p => p.nav),
    showSymbol: false,
    lineStyle: { width: 2, type: props.baselineNames.includes(r.name) ? 'dashed' : 'solid' }
  }))
}))
</script>

<template>
  <ClientOnly>
    <VChart :option="option" autoresize style="height: 320px" />
  </ClientOnly>
</template>
