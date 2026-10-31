<script setup lang="ts">
interface Preview {
  rows: number
  newPortfolios: number
  newAssets: number
  newPositions: number
  overwrittenPositions: number
  from: string | null
  to: string | null
  errors: { line: number, message: string }[]
}

const { t } = useI18n()
const api = useApi()
const toast = useToast()

const csv = ref('')
const fileName = ref('')
const preview = ref<Preview | null>(null)
const busy = ref(false)
const error = ref('')
const done = ref<{ positions: number, portfoliosCreated: number, assetsCreated: number } | null>(null)

const sample = `date,account,asset,value,category
2026-01-28,SCBS,Port หุ้น,100000,StockPort
2026-02-28,SCBS,Port หุ้น,108500,StockPort
2026-01-28,ธนาคารกรุงไทย,เงินฝากออมทรัพย์,50000,Deposit
2026-02-28,ธนาคารกรุงไทย,เงินฝากออมทรัพย์,52000,Deposit
`

function downloadSample() {
  // BOM so Excel opens Thai text correctly
  const url = URL.createObjectURL(new Blob(['﻿' + sample], { type: 'text/csv;charset=utf-8' }))
  const a = document.createElement('a')
  a.href = url
  a.download = 'portfolio-import-sample.csv'
  a.click()
  URL.revokeObjectURL(url)
}

async function onFile(e: Event) {
  const f = (e.target as HTMLInputElement).files?.[0]
  if (!f) return
  fileName.value = f.name
  csv.value = (await f.text()).replace(/^﻿/, '')
  await runPreview()
}

async function runPreview() {
  error.value = ''
  preview.value = null
  busy.value = true
  try {
    preview.value = await api.post<Preview>('/api/import/preview', { csv: csv.value })
  } catch (e) {
    error.value = (e as Error).message
  } finally {
    busy.value = false
  }
}

async function commit() {
  busy.value = true
  error.value = ''
  try {
    done.value = await api.post('/api/import/commit', { csv: csv.value })
    toast.add({ title: t('import.success'), color: 'success' })
  } catch (e) {
    error.value = (e as Error).message
  } finally {
    busy.value = false
  }
}
</script>

<template>
  <div class="mx-auto max-w-2xl space-y-4">
    <div>
      <h1 class="text-xl font-semibold">
        {{ t('import.title') }}
      </h1>
      <p class="text-sm text-muted">
        {{ t('import.subtitle') }}
      </p>
    </div>

    <UCard v-if="done">
      <div class="space-y-3 text-center">
        <UIcon name="i-lucide-circle-check" class="size-10 text-success" />
        <p class="font-medium">
          {{ t('import.done', { positions: done.positions, portfolios: done.portfoliosCreated, assets: done.assetsCreated }) }}
        </p>
        <UButton to="/">
          {{ t('import.viewDashboard') }}
        </UButton>
      </div>
    </UCard>

    <template v-else>
      <UCard>
        <template #header>
          <h2 class="font-medium">
            {{ t('import.step1') }}
          </h2>
        </template>
        <p class="text-sm">
          {{ t('import.format') }} <code>date, account, asset, value</code>
          ({{ t('import.optional') }} <code>category, quantity, price, average_cost</code>)
        </p>
        <p class="mt-1 text-sm text-muted">
          {{ t('import.formatHint') }}
        </p>
        <UButton class="mt-3" size="sm" variant="soft" icon="i-lucide-download" @click="downloadSample">
          {{ t('import.sample') }}
        </UButton>
      </UCard>

      <UCard>
        <template #header>
          <h2 class="font-medium">
            {{ t('import.step2') }}
          </h2>
        </template>
        <input type="file" accept=".csv,text/csv" class="block w-full text-sm" @change="onFile">
        <p v-if="fileName" class="mt-2 text-sm text-muted">
          {{ fileName }}
        </p>
        <UAlert v-if="error" class="mt-3" color="error" variant="subtle" :title="error" />
      </UCard>

      <UCard v-if="preview">
        <template #header>
          <h2 class="font-medium">
            {{ t('import.step3') }}
          </h2>
        </template>
        <dl class="grid grid-cols-2 gap-2 text-sm">
          <dt class="text-muted">
            {{ t('import.rows') }}
          </dt><dd>{{ preview.rows }}</dd>
          <dt class="text-muted">
            {{ t('import.dateRange') }}
          </dt><dd>{{ formatDate(preview.from) }} – {{ formatDate(preview.to) }}</dd>
          <dt class="text-muted">
            {{ t('import.newAccountsAssets') }}
          </dt><dd>{{ preview.newPortfolios }} / {{ preview.newAssets }}</dd>
          <dt class="text-muted">
            {{ t('import.newOverwritten') }}
          </dt><dd>{{ preview.newPositions }} / {{ preview.overwrittenPositions }}</dd>
        </dl>

        <UAlert
          v-if="preview.errors.length"
          class="mt-3"
          color="error"
          variant="subtle"
          :title="t('import.errorsFound', { n: preview.errors.length })"
          :description="preview.errors.slice(0, 5).map(x => t('import.errorLine', { line: x.line, message: x.message })).join(' · ')"
        />
        <UAlert
          v-else-if="preview.overwrittenPositions"
          class="mt-3"
          color="warning"
          variant="subtle"
          :title="t('import.overwriteWarning', { n: preview.overwrittenPositions })"
        />

        <template #footer>
          <UButton :loading="busy" :disabled="!!preview.errors.length || !preview.rows" icon="i-lucide-upload" @click="commit">
            {{ t('import.commit', { n: preview.rows }) }}
          </UButton>
        </template>
      </UCard>
    </template>
  </div>
</template>
