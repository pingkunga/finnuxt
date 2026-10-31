<script setup lang="ts">
// Pages are thin route shells: they pick which feature slice to show.
// First run (no recorded balances yet) shows the 3-step onboarding instead of an empty dashboard.
const { t } = useI18n()
const api = useApi()
const state = ref<'loading' | 'first-run' | 'dashboard'>('loading')
const hasPortfolios = ref(false)

onMounted(async () => {
  try {
    const [portfolios, summary] = await Promise.all([
      api.get<unknown[]>('/api/portfolios'),
      api.get<{ asOf: string | null }>('/api/dashboard/summary')
    ])
    hasPortfolios.value = portfolios.length > 0
    state.value = summary.asOf ? 'dashboard' : 'first-run'
  } catch {
    state.value = 'dashboard' // let DashboardView surface the error
  }
})
</script>

<template>
  <div v-if="state === 'loading'" class="py-20 text-center text-muted">
    {{ t('common.loading') }}
  </div>
  <FirstRunSteps v-else-if="state === 'first-run'" :has-portfolios="hasPortfolios" />
  <DashboardView v-else />
</template>
