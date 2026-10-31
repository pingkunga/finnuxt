<script setup lang="ts">
import type { Summary, AllocationSlice, HistoryPoint, Mover } from '../composables/useDashboard'

const { t } = useI18n()
const { load } = useDashboard()
const summary = ref<Summary | null>(null)
const allocation = ref<AllocationSlice[]>([])
const history = ref<HistoryPoint[]>([])
const movers = ref<Mover[]>([])
const error = ref('')

onMounted(async () => {
  try {
    ({ summary: summary.value, allocation: allocation.value, history: history.value, movers: movers.value } = await load())
  } catch (e) {
    error.value = (e as Error).message
  }
})
</script>

<template>
  <div class="space-y-4">
    <UAlert v-if="error" color="error" variant="subtle" :title="error" />

    <div v-if="summary" class="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
      <UCard>
        <p class="text-sm text-muted">
          {{ t('dashboard.netWorth') }}
        </p>
        <p class="mt-1 text-2xl font-semibold tabular-nums">
          {{ formatBaht(summary.netWorth) }}
        </p>
        <p class="mt-1 text-xs text-muted">
          {{ t('dashboard.asOf') }} {{ formatDate(summary.asOf) }}
        </p>
      </UCard>
      <UCard>
        <p class="text-sm text-muted">
          {{ t('dashboard.changeFromPrev') }}
        </p>
        <p class="mt-1 text-2xl font-semibold tabular-nums" :class="gainColor(summary.changeAmount)">
          {{ formatSigned(summary.changeAmount) }}
        </p>
        <p class="mt-1 text-xs" :class="gainColor(summary.changePct)">
          {{ summary.changePct == null ? '–' : formatSigned(summary.changePct, '%') }}
        </p>
      </UCard>
      <UCard>
        <p class="text-sm text-muted">
          {{ t('dashboard.cumulativeGain') }}
        </p>
        <p class="mt-1 text-2xl font-semibold tabular-nums" :class="gainColor(summary.unrealizedGain)">
          {{ formatSigned(summary.unrealizedGain) }}
        </p>
        <p class="mt-1 text-xs text-muted">
          {{ t('dashboard.gainNote') }}
        </p>
      </UCard>
      <UCard>
        <p class="text-sm text-muted">
          {{ t('dashboard.projectedIncome') }}
        </p>
        <p class="mt-1 text-2xl font-semibold tabular-nums">
          {{ formatBaht(summary.projectedAnnualIncome) }}
        </p>
        <p class="mt-1 text-xs text-muted">
          {{ t('dashboard.projectedIncomeNote') }}
        </p>
      </UCard>
    </div>

    <UAlert
      v-if="summary && summary.staleAssets > 0"
      color="warning"
      variant="subtle"
      icon="i-lucide-clock"
      :title="t('dashboard.stale', { n: summary.staleAssets })"
    >
      <template #actions>
        <UButton to="/update" size="xs" color="warning" variant="soft">
          {{ t('dashboard.goUpdate') }}
        </UButton>
      </template>
    </UAlert>

    <div class="grid gap-4 lg:grid-cols-3">
      <UCard class="lg:col-span-2">
        <template #header>
          <h2 class="font-medium">
            {{ t('dashboard.trend') }}
          </h2>
        </template>
        <NetWorthChart v-if="history.length" :points="history" />
        <p v-else class="py-10 text-center text-sm text-muted">
          {{ t('dashboard.noChartData') }}
        </p>
      </UCard>
      <UCard>
        <template #header>
          <h2 class="font-medium">
            {{ t('dashboard.allocation') }}
          </h2>
        </template>
        <AllocationPie v-if="allocation.length" :slices="allocation" />
        <p v-else class="py-10 text-center text-sm text-muted">
          {{ t('dashboard.noData') }}
        </p>
      </UCard>
    </div>

    <UCard v-if="movers.length">
      <template #header>
        <h2 class="font-medium">
          {{ t('dashboard.movers') }}
        </h2>
      </template>
      <ul class="divide-y divide-default">
        <li v-for="m in movers" :key="m.assetId" class="flex items-center gap-3 py-2">
          <span>{{ m.name }}</span>
          <span class="ml-auto tabular-nums" :class="gainColor(m.change)">{{ formatSigned(m.change) }}</span>
          <span class="w-16 text-right text-sm tabular-nums" :class="gainColor(m.changePct)">
            {{ m.changePct == null ? '' : formatSigned(m.changePct, '%') }}
          </span>
        </li>
      </ul>
    </UCard>
  </div>
</template>
