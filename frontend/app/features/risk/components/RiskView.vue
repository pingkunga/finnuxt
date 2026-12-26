<script setup lang="ts">
import type { RiskResponse } from '../composables/useRisk'

const { t } = useI18n()
const { load } = useRisk()

const data = ref<RiskResponse | null>(null)
const loading = ref(true)
const error = ref('')
const engine = ref('plain')
const from = ref('')
const to = ref('')
const weightsAsOf = ref('')
const selected = ref<string[]>([])   // empty = all holdings
// Data cut-off: no price after this date is read. Empty on first load -> the server's default (Risk:MaxPriceDate) fills it.
const CUTOFF_KEY = 'risk.cutoff'
const cutoff = ref(import.meta.client ? (localStorage.getItem(CUTOFF_KEY) ?? '') : '')
watch(cutoff, v => localStorage.setItem(CUTOFF_KEY, v))
const today = todayIso()
const errors = computed(() => {
  const e: { from?: string, to?: string, cutoff?: string, weights?: string } = {}
  if (from.value && to.value && from.value >= to.value) e.from = t('risk.errFromTo')
  if (to.value && cutoff.value && to.value > cutoff.value) e.to = t('risk.errToCutoff', { date: formatDate(cutoff.value) })
  if (cutoff.value && cutoff.value > today) e.cutoff = t('risk.errFuture')
  if (weightsAsOf.value && weightsAsOf.value > today) e.weights = t('risk.errFuture')
  return e
})
const invalid = computed(() => Object.keys(errors.value).length > 0)
const universe = computed(() => data.value?.universe ?? [])
const isOn = (t: string) => selected.value.length === 0 || selected.value.includes(t)
function toggle(t: string) {
  const cur = selected.value.length === 0 ? [...universe.value] : [...selected.value]
  const next = cur.includes(t) ? cur.filter(x => x !== t) : [...cur, t]
  selected.value = next.length === universe.value.length ? [] : next
  refresh()
}
function selectAll() {
  selected.value = []
  refresh()
}

const engineItems = computed(() => [
  { label: t('risk.engines.plain'), value: 'plain' },
  { label: t('risk.engines.mathnet'), value: 'mathnet' },
  { label: t('risk.engines.python'), value: 'python' }
])
const engineLabel = (name: string) => t(`risk.engines.${name}`)
const fmt = (v: number | null | undefined, d = 2) => v == null ? '–' : v.toFixed(d)
const sci = (v: number | null | undefined) => v == null ? '–' : (v === 0 ? '0' : v.toExponential(1))
// One-line verdict on the pairwise table: do all available engines agree within tolerance (percentage points)?
const AGREE_TOL = 0.001
const agreement = computed(() => {
  const pairs = data.value?.pairs ?? []
  const engines = data.value?.engines ?? []
  const ready = engines.filter(e => e.available).length
  if (!pairs.length) return { color: 'warning' as const, icon: 'i-lucide-triangle-alert', text: t('risk.agreeNone') }
  const worst = pairs.reduce((m, p) => p.maxAbsDiffRiskContributionPct > m.v || p.maxAbsDiffErcWeightPct > m.v
    ? { v: Math.max(p.maxAbsDiffRiskContributionPct, p.maxAbsDiffErcWeightPct), p }
    : m, { v: 0, p: pairs[0]! })
  if (worst.v > AGREE_TOL) return { color: 'error' as const, icon: 'i-lucide-circle-x', text: t('risk.agreeDiff', { pair: `${engineLabel(worst.p.a)} ↔ ${engineLabel(worst.p.b)}`, v: sci(worst.v) }) }
  const partial = ready < engines.length ? ` ${t('risk.agreePartial', { n: ready, total: engines.length })}` : ''
  return { color: ready < engines.length ? 'warning' as const : 'success' as const, icon: 'i-lucide-circle-check', text: t('risk.agreeOk', { n: pairs.length, v: sci(worst.v) }) + partial }
})
const gain = (v: number) => v < 0 ? 'text-error' : 'text-success'

async function refresh() {
  if (invalid.value) return
  loading.value = true
  error.value = ''
  try {
    const asked = { from: from.value, to: to.value }
    data.value = await load({ engine: engine.value, from: asked.from, to: asked.to, weightsAsOf: weightsAsOf.value, tickers: selected.value, maxDate: cutoff.value })
    // Fill empty inputs with the server's resolved window; never overwrite what the user typed
    if (!cutoff.value) cutoff.value = data.value.defaultCutoff ?? ''
    if (!asked.from) from.value = data.value.from ?? ''
    if (!asked.to) to.value = data.value.to ?? ''
    if (!weightsAsOf.value) weightsAsOf.value = data.value.weightsAsOf ?? ''
  } catch (e) {
    error.value = (e as Error).message
  } finally {
    loading.value = false
  }
}
onMounted(refresh)
watch(engine, refresh)
</script>

<template>
  <div class="space-y-4">
    <div>
      <h1 class="text-xl font-semibold">
        {{ t('risk.title') }}
      </h1>
      <p class="text-sm text-muted">
        {{ t('risk.subtitle') }}
      </p>
    </div>

    <UCard>
      <div class="grid gap-3 sm:grid-cols-2 lg:grid-cols-6 lg:items-end">
        <UFormField :label="t('risk.from')" :error="errors.from">
          <UInput v-model="from" type="date" class="w-full" />
        </UFormField>
        <UFormField :label="t('risk.to')" :error="errors.to">
          <UInput v-model="to" type="date" class="w-full" />
        </UFormField>
        <UFormField :label="t('risk.cutoff')" :error="errors.cutoff" :hint="t('risk.cutoffHint')">
          <UInput v-model="cutoff" type="date" class="w-full" :max="today" />
        </UFormField>
        <UFormField :label="t('risk.weightsAsOf')" :error="errors.weights">
          <UInput v-model="weightsAsOf" type="date" class="w-full" :max="today" />
        </UFormField>
        <UFormField :label="t('risk.engine')">
          <USelect v-model="engine" :items="engineItems" class="w-full" />
        </UFormField>
        <UButton :loading="loading" :disabled="invalid" icon="i-lucide-refresh-cw" @click="refresh">
          {{ t('risk.recalculate') }}
        </UButton>
      </div>
    </UCard>

    <UCard v-if="universe.length">
      <div class="mb-2 flex items-center justify-between">
        <span class="text-sm font-medium">{{ t('risk.pickStocks') }} ({{ selected.length || universe.length }}/{{ universe.length }})</span>
        <UButton size="xs" variant="ghost" color="neutral" @click="selectAll">
          {{ t('risk.selectAll') }}
        </UButton>
      </div>
      <div class="flex flex-wrap gap-2">
        <UButton v-for="tk in universe" :key="tk" size="xs" :variant="isOn(tk) ? 'solid' : 'outline'"
                 :color="isOn(tk) ? 'primary' : 'neutral'" @click="toggle(tk)">
          {{ tk.replace('.BK', '') }}
        </UButton>
      </div>
      <p class="mt-2 text-xs text-muted">
        {{ t('risk.pickNote') }}
      </p>
    </UCard>

    <UAlert v-if="error" color="error" variant="subtle" :title="error" />
    <div v-if="loading && !data" class="py-16 text-center text-muted">
      {{ t('common.loading') }}
    </div>

    <template v-if="data">
      <UAlert v-if="data.dataLimit" color="info" variant="subtle" icon="i-lucide-lock" :title="t('risk.limitNote', { date: formatDate(data.dataLimit) })" />
      <UAlert v-if="data.days === 0" color="warning" variant="subtle" :title="t('risk.empty')" />

      <template v-else-if="data.holdings && data.equalWeight">
        <UAlert color="neutral" variant="subtle" icon="i-lucide-info"
                :title="t('risk.descriptiveNote', { days: data.days, from: formatDate(data.from), to: formatDate(data.to), weights: formatDate(data.weightsAsOf) })" />
        <UAlert v-if="data.excluded.length" color="warning" variant="subtle"
                :title="t('risk.excluded', { list: data.excluded.map(e => `${e.ticker} (${e.reason})`).join(', ') })" />

        <div class="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
          <UCard>
            <p class="text-sm text-muted">
              {{ t('risk.effectiveBets') }}
            </p>
            <p class="mt-1 text-2xl font-semibold tabular-nums">
              {{ fmt(data.holdings.effectiveBets, 1) }} <span class="text-sm text-muted">/ {{ data.assets.length }}</span>
            </p>
            <p class="mt-1 text-xs text-muted">
              {{ t('risk.equalWeight') }}: {{ fmt(data.equalWeight.effectiveBets, 1) }}
            </p>
          </UCard>
          <UCard>
            <p class="text-sm text-muted">
              {{ t('risk.annVol') }}
            </p>
            <p class="mt-1 text-2xl font-semibold tabular-nums">
              {{ fmt(data.holdings.annVolPct, 1) }}%
            </p>
            <p class="mt-1 text-xs text-muted">
              {{ t('risk.equalWeight') }}: {{ fmt(data.equalWeight.annVolPct, 1) }}%
            </p>
          </UCard>
          <UCard>
            <p class="text-sm text-muted">
              {{ t('risk.maxDrawdown') }}
            </p>
            <p class="mt-1 text-2xl font-semibold tabular-nums" :class="gain(data.holdings.maxDrawdownPct)">
              {{ fmt(data.holdings.maxDrawdownPct, 1) }}%
            </p>
            <p class="mt-1 text-xs text-muted">
              {{ t('risk.equalWeight') }}: {{ fmt(data.equalWeight.maxDrawdownPct, 1) }}%
            </p>
          </UCard>
          <UCard>
            <p class="text-sm text-muted">
              {{ t('risk.varEs', { level: Math.round(data.alpha * 100) }) }}
            </p>
            <p class="mt-1 text-2xl font-semibold tabular-nums">
              {{ fmt(data.holdings.varPct) }}% / {{ fmt(data.holdings.esPct) }}%
            </p>
            <p class="mt-1 text-xs text-muted">
              {{ t('risk.equalWeight') }}: {{ fmt(data.equalWeight.varPct) }}% / {{ fmt(data.equalWeight.esPct) }}% · {{ t('risk.daily') }}
            </p>
          </UCard>
        </div>

        <UCard>
          <template #header>
            <span class="font-medium">{{ t('risk.weightVsRisk') }}</span>
          </template>
          <WeightRiskBar :assets="data.assets" />
        </UCard>

        <UCard>
          <template #header>
            <span class="font-medium">{{ t('risk.drawdown') }}</span>
          </template>
          <DrawdownChart :points="data.drawdown" />
        </UCard>

        <UCard>
          <template #header>
            <span class="font-medium">{{ t('risk.assetTable') }}</span>
          </template>
          <div class="overflow-x-auto">
            <table class="w-full text-sm tabular-nums">
              <thead class="text-left text-muted">
                <tr>
                  <th class="py-1 pr-3">{{ t('risk.ticker') }}</th>
                  <th class="py-1 pr-3 text-right">{{ t('risk.weight') }} %</th>
                  <th class="py-1 pr-3 text-right">{{ t('risk.riskContribution') }} %</th>
                  <th class="py-1 pr-3 text-right">{{ t('risk.equalWeightRc') }} %</th>
                  <th class="py-1 pr-3 text-right">{{ t('risk.annVol') }} %</th>
                  <th class="py-1 text-right">{{ t('risk.ercWeight') }} %</th>
                </tr>
              </thead>
              <tbody>
                <tr v-for="a in data.assets" :key="a.ticker" class="border-t border-default">
                  <td class="py-1 pr-3 font-medium">{{ a.ticker }}</td>
                  <td class="py-1 pr-3 text-right">{{ fmt(a.weightPct) }}</td>
                  <td class="py-1 pr-3 text-right" :class="a.riskContributionPct > a.weightPct * 1.5 ? 'text-error font-medium' : ''">{{ fmt(a.riskContributionPct) }}</td>
                  <td class="py-1 pr-3 text-right">{{ fmt(a.equalWeightRiskContributionPct) }}</td>
                  <td class="py-1 pr-3 text-right">{{ fmt(a.annVolPct) }}</td>
                  <td class="py-1 text-right">{{ fmt(a.ercWeightPct) }}</td>
                </tr>
              </tbody>
            </table>
          </div>
        </UCard>

        <UCard>
          <template #header>
            <span class="font-medium">{{ t('risk.calendarYears') }}</span>
          </template>
          <div class="flex flex-wrap gap-6 tabular-nums">
            <div v-for="y in data.years" :key="y.year">
              <p class="text-xs text-muted">
                {{ y.year }} ({{ y.days }} {{ t('risk.days') }})
              </p>
              <p class="text-lg font-semibold" :class="gain(y.returnPct)">
                {{ fmt(y.returnPct, 1) }}%
              </p>
            </div>
          </div>
        </UCard>

        <UCard>
          <template #header>
            <span class="font-medium">{{ t('risk.engineCompare') }}</span>
          </template>
          <p class="mb-2 text-xs text-muted">
            {{ t('risk.engineCompareNote') }}
          </p>
          <div class="overflow-x-auto">
            <table class="w-full text-sm tabular-nums">
              <thead class="text-left text-muted">
                <tr>
                  <th class="py-1 pr-3">{{ t('risk.engine') }}</th>
                  <th class="py-1 pr-3 text-right">{{ t('risk.annVol') }} %</th>
                  <th class="py-1 pr-3 text-right">VaR %</th>
                  <th class="py-1 pr-3 text-right">ES %</th>
                  <th class="py-1 text-right">{{ t('risk.effectiveBets') }}</th>
                </tr>
              </thead>
              <tbody>
                <tr v-for="e in data.engines" :key="e.name" class="border-t border-default">
                  <td class="py-1 pr-3 font-medium">{{ engineLabel(e.name) }}</td>
                  <template v-if="e.available">
                    <td class="py-1 pr-3 text-right">{{ fmt(e.annVolPct, 4) }}</td>
                    <td class="py-1 pr-3 text-right">{{ fmt(e.varPct, 4) }}</td>
                    <td class="py-1 pr-3 text-right">{{ fmt(e.esPct, 4) }}</td>
                    <td class="py-1 text-right">{{ fmt(e.effectiveBets, 4) }}</td>
                  </template>
                  <td v-else colspan="4" class="py-1 text-muted">
                    {{ t('risk.unavailable') }}
                  </td>
                </tr>
              </tbody>
            </table>
          </div>

          <p class="mt-4 mb-1 text-sm font-medium">
            {{ t('risk.pairTitle') }}
          </p>
          <div class="overflow-x-auto">
            <table class="w-full text-sm tabular-nums">
              <thead class="text-left text-muted">
                <tr>
                  <th class="py-1 pr-3">{{ t('risk.pair') }}</th>
                  <th class="py-1 pr-3 text-right">{{ t('risk.diffRc') }}</th>
                  <th class="py-1 text-right">{{ t('risk.diffErc') }}</th>
                </tr>
              </thead>
              <tbody>
                <tr v-for="p in data.pairs" :key="p.a + p.b" class="border-t border-default">
                  <td class="py-1 pr-3 font-medium">{{ engineLabel(p.a) }} ↔ {{ engineLabel(p.b) }}</td>
                  <td class="py-1 pr-3 text-right">{{ sci(p.maxAbsDiffRiskContributionPct) }}</td>
                  <td class="py-1 text-right">{{ sci(p.maxAbsDiffErcWeightPct) }}</td>
                </tr>
              </tbody>
            </table>
          </div>
          <UAlert class="mt-3" variant="subtle" :color="agreement.color" :icon="agreement.icon" :title="agreement.text" />
        </UCard>
      </template>
    </template>
  </div>
</template>
