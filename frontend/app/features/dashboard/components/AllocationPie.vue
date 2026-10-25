<script setup lang="ts">
import { use } from 'echarts/core'
import { CanvasRenderer } from 'echarts/renderers'
import { PieChart } from 'echarts/charts'
import { TooltipComponent, LegendComponent } from 'echarts/components'
import VChart from 'vue-echarts'
import type { AllocationSlice } from '../composables/useDashboard'

use([CanvasRenderer, PieChart, TooltipComponent, LegendComponent])

const props = defineProps<{ slices: AllocationSlice[] }>()
const dark = computed(() => useColorMode().value === 'dark')

const option = computed(() => ({
  tooltip: { trigger: 'item', formatter: (p: { name: string, value: number, percent: number }) => `${p.name}<br/>${formatBaht(p.value)} (${p.percent}%)` },
  legend: { bottom: 0, textStyle: { color: dark.value ? '#cbd5e1' : '#475569' } },
  color: ['#10b981', '#0ea5e9', '#f59e0b', '#8b5cf6', '#ef4444', '#14b8a6', '#ec4899', '#64748b'],
  series: [{
    type: 'pie',
    radius: ['45%', '70%'],
    center: ['50%', '45%'],
    label: { show: false },
    itemStyle: { borderColor: dark.value ? '#0f172a' : '#fff', borderWidth: 2 },
    data: props.slices.map(s => ({ name: CATEGORY_LABELS[s.category] ?? s.category, value: s.value }))
  }]
}))
</script>

<template>
  <ClientOnly>
    <VChart :option="option" autoresize style="height: 280px" />
  </ClientOnly>
</template>
