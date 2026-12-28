<script setup lang="ts">
import type { WfResponse, WfRun } from '../composables/useWalkForward'

const { t, te } = useI18n()
const { load } = useWalkForward()

const data = ref<WfResponse | null>(null)
const loading = ref(true)
const error = ref('')
const from = ref('')
const to = ref('')
const overlay = ref(false)
const today = todayIso()

// Data cut-off shares the /risk setting so both pages read the same window.
const cutoff = ref(import.meta.client ? (localStorage.getItem('risk.cutoff') ?? '') : '')

// User-set limits live only in this browser (no server storage, no migration). Empty = not set.
const LIMITS_KEY = 'research.userLimits'
interface UserLimits { mddPct: string, esPct: string }
const stored = import.meta.client ? localStorage.getItem(LIMITS_KEY) : null
const userLimits = reactive<UserLimits>(stored ? JSON.parse(stored) : { mddPct: '', esPct: '' })
watch(userLimits, v => localStorage.setItem(LIMITS_KEY, JSON.stringify(v)), { deep: true })
const num = (s: string) => (s.trim() === '' || Number.isNaN(Number(s)) ? null : Number(s))
const userMdd = computed(() => num(userLimits.mddPct))
const userEs = computed(() => num(userLimits.esPct))
const mddHit = (r: WfRun) => userMdd.value != null && r.summary != null && -r.summary.maxDrawdownPct > userMdd.value
const esHit = (r: WfRun) => userEs.value != null && r.summary != null && r.summary.es95DailyPct > userEs.value

const errors = computed(() => {
  const e: { to?: string } = {}
  if (from.value && to.value && from.value >= to.value) e.to = t('risk.errFromTo')
  return e
})
const invalid = computed(() => Object.keys(errors.value).length > 0)
const fmt = (v: number | null | undefined, d = 2) => v == null ? '–' : v.toFixed(d)
const name = (n: string) => te(`research.names.${n}`) ? t(`research.names.${n}`) : n
const bad = 'text-error font-medium'
const allRuns = computed(() => [...(data.value?.strategies ?? []), ...(data.value?.baselines ?? [])])
const baselineNames = computed(() => data.value?.baselines.map(b => b.name) ?? [])
const unavailable = computed(() => allRuns.value.filter(r => !r.available))

async function refresh() {
  if (invalid.value) return
  loading.value = true
  error.value = ''
  try {
    data.value = await load({ from: from.value, to: to.value, maxDate: cutoff.value, overlay: overlay.value })
    if (!from.value) from.value = data.value.from ?? ''
    if (!to.value) to.value = data.value.to ?? ''
  } catch (e) {
    error.value = (e as Error).message
  } finally {
    loading.value = false
  }
}
onMounted(refresh)
watch(overlay, refresh)
</script>

<template>
  <div class="space-y-4">
    <div>
      <h1 class="text-xl font-semibold">
        {{ t('research.title') }}
      </h1>
      <p class="text-sm text-muted">
        {{ t('research.subtitle') }}
      </p>
    </div>

    <UAlert color="warning" icon="i-lucide-flask-conical" :title="t('research.exploratory')" :description="data?.label" />

    <UCard>
      <div class="grid gap-3 sm:grid-cols-2 lg:grid-cols-5 lg:items-end">
        <UFormField :label="t('risk.from')">
          <UInput v-model="from" type="date" class="w-full" />
        </UFormField>
        <UFormField :label="t('risk.to')" :error="errors.to">
          <UInput v-model="to" type="date" class="w-full" />
        </UFormField>
        <UFormField :label="t('risk.cutoff')" :hint="t('risk.cutoffHint')">
          <UInput v-model="cutoff" type="date" class="w-full" :max="today" />
        </UFormField>
        <UFormField :label="t('research.overlay')" :hint="t('research.overlayHint')">
          <USwitch v-model="overlay" />
        </UFormField>
        <UButton :loading="loading" :disabled="invalid" icon="i-lucide-refresh-cw" @click="refresh">
          {{ t('risk.recalculate') }}
        </UButton>
      </div>
    </UCard>

    <UAlert v-if="error" color="error" icon="i-lucide-circle-x" :title="error" />
    <UAlert v-else-if="data && data.status !== 'ok'" color="warning" icon="i-lucide-triangle-alert" :title="data.message ?? data.status" />

    <template v-if="data && data.status === 'ok'">
      <UCard>
        <template #header>
          <span class="font-medium">{{ t('research.limitsTitle') }}</span>
        </template>
        <div class="grid gap-4 lg:grid-cols-2">
          <div class="space-y-1 text-sm">
            <p class="font-medium">
              {{ t('research.lockedLimits') }}
            </p>
            <p>{{ t('research.mddLimit') }}: {{ fmt(data.limits.mddLimitPct) }}% · {{ t('research.esLimit') }}: {{ fmt(data.limits.es95DailyPct) }}% · {{ t('research.capLimit') }}: {{ fmt(data.limits.calendarYearLossCapPct, 0) }}%</p>
            <UBadge :color="data.limits.matchesLockedUniverse ? 'success' : 'warning'" variant="subtle">
              {{ data.limits.matchesLockedUniverse ? t('research.universeMatch') : t('research.universeMismatch') }}
            </UBadge>
            <p class="text-xs text-muted">
              {{ data.limits.note }}
            </p>
          </div>
          <div class="grid grid-cols-2 gap-3">
            <UFormField :label="t('research.myMdd')" :hint="t('research.myLimitHint')">
              <UInput v-model="userLimits.mddPct" type="number" min="0" class="w-full" placeholder="30" />
            </UFormField>
            <UFormField :label="t('research.myEs')" :hint="t('research.myLimitHint')">
              <UInput v-model="userLimits.esPct" type="number" min="0" step="0.1" class="w-full" placeholder="2" />
            </UFormField>
          </div>
        </div>
      </UCard>

      <UCard>
        <template #header>
          <span class="font-medium">{{ t('research.navTitle') }}</span>
        </template>
        <NavChart :runs="allRuns" :baseline-names="baselineNames" />
      </UCard>

      <UCard>
        <template #header>
          <span class="font-medium">{{ t('research.metrics') }}</span>
          <span class="ml-2 text-xs text-muted">{{ t('research.assumptions', { lag: data.lag, bps: data.bpsPerSide }) }}</span>
        </template>
        <div class="overflow-x-auto">
          <table class="w-full text-sm">
            <thead>
              <tr class="text-left text-muted">
                <th class="py-1 pr-3">
                  {{ t('research.strategy') }}
                </th>
                <th class="pr-3 text-right">
                  Sharpe
                </th>
                <th class="pr-3 text-right">
                  CAGR %
                </th>
                <th class="pr-3 text-right">
                  MDD %
                </th>
                <th class="pr-3 text-right">
                  ES95 %
                </th>
                <th class="pr-3 text-right">
                  {{ t('research.turnover') }}
                </th>
                <th class="pr-3 text-right">
                  {{ t('research.worstYear') }}
                </th>
                <th class="pr-3 text-right">
                  {{ t('research.capBreach') }}
                </th>
                <th class="text-right">
                  TE %
                </th>
              </tr>
            </thead>
            <tbody>
              <tr v-for="r in allRuns" :key="r.kind + r.name" class="border-t border-default" :class="{ 'text-muted': !r.available }">
                <td class="py-1 pr-3">
                  {{ name(r.name) }}
                  <UBadge v-if="r.kind === 'baseline'" size="sm" variant="subtle" color="neutral" class="ml-1">
                    {{ r.name === data.bestBaseline ? t('research.bestBaseline') : t('research.baseline') }}
                  </UBadge>
                </td>
                <template v-if="r.available && r.summary">
                  <td class="pr-3 text-right">
                    {{ fmt(r.summary.sharpe) }}
                  </td>
                  <td class="pr-3 text-right">
                    {{ fmt(r.summary.cagrPct) }}
                  </td>
                  <td class="pr-3 text-right" :class="{ [bad]: r.mddLimitBreached || mddHit(r) }">
                    {{ fmt(r.summary.maxDrawdownPct) }}
                  </td>
                  <td class="pr-3 text-right" :class="{ [bad]: r.esLimitBreached || esHit(r) }">
                    {{ fmt(r.summary.es95DailyPct) }}
                  </td>
                  <td class="pr-3 text-right">
                    {{ fmt(r.summary.turnoverPerYear, 1) }}
                  </td>
                  <td class="pr-3 text-right">
                    {{ fmt(r.summary.worstCalendarYearPct) }}
                  </td>
                  <td class="pr-3 text-right" :class="{ [bad]: r.capBreachYears.length }">
                    {{ r.capBreachYears.length }}
                  </td>
                  <td class="text-right">
                    {{ fmt(r.trackingErrorPct) }}
                  </td>
                </template>
                <td v-else colspan="8" class="text-xs">
                  {{ t('research.unavailable') }}: {{ r.message }}
                </td>
              </tr>
            </tbody>
          </table>
        </div>
        <p class="mt-2 text-xs text-muted">
          {{ t('research.limitNote') }}
        </p>
      </UCard>

      <UCard v-if="data.riskContribution.length">
        <template #header>
          <span class="font-medium">{{ t('research.riskContribution') }}</span>
        </template>
        <div class="grid gap-4 lg:grid-cols-2">
          <div v-for="rc in data.riskContribution" :key="rc.when">
            <p class="mb-1 text-sm font-medium">
              {{ name(rc.strategy) }} · {{ t(`research.when.${rc.when}`, rc.when) }} ({{ formatDate(rc.date) }})
            </p>
            <table class="w-full text-sm">
              <thead>
                <tr class="text-left text-muted">
                  <th>{{ t('risk.ticker', 'Ticker') }}</th>
                  <th class="text-right">
                    {{ t('research.weight') }} %
                  </th>
                  <th class="text-right">
                    {{ t('research.rc') }} %
                  </th>
                </tr>
              </thead>
              <tbody>
                <tr v-for="row in rc.rows" :key="row.ticker" class="border-t border-default">
                  <td>{{ row.ticker }}</td>
                  <td class="text-right">
                    {{ fmt(row.weightPct, 1) }}
                  </td>
                  <td class="text-right">
                    {{ fmt(row.riskContributionPct, 1) }}
                  </td>
                </tr>
              </tbody>
            </table>
          </div>
        </div>
      </UCard>

      <UCard v-if="data.excluded.length || unavailable.length">
        <p v-for="x in data.excluded" :key="x.ticker" class="text-sm text-muted">
          {{ x.ticker }}: {{ x.reason }}
        </p>
      </UCard>
    </template>
  </div>
</template>
