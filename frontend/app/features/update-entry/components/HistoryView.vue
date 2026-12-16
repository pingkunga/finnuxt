<script setup lang="ts">
import type { GridRow, HistoryEntry } from '../composables/useUpdateEntry'

const { loadGrid, loadHistory, deleteEntry } = useUpdateEntry()
const { t } = useI18n()
const route = useRoute()
const toast = useToast()

const assets = ref<GridRow[]>([])
const assetId = ref<string>((route.query.asset as string) ?? '')
const entries = ref<HistoryEntry[]>([])
const loading = ref(false)
const pending = ref<HistoryEntry | null>(null)

const typeLabel = (type: string) =>
  type === 'Buy' ? t('history.typeBuy') : type === 'Sell' ? t('history.typeSell') : type === 'Adjust' ? t('history.typeAdjust') : type === 'Withdraw' ? t('history.typeWithdraw') : type === 'Deposit' ? t('history.typeDeposit') : type

const items = computed(() => assets.value.map(a => ({ value: a.assetId, label: `${a.portfolioName} · ${a.assetName}` })))

async function loadEntries() {
  if (!assetId.value) { entries.value = []; return }
  loading.value = true
  try {
    entries.value = await loadHistory(assetId.value)
  } catch (e) {
    toast.add({ title: (e as Error).message, color: 'error' })
  } finally {
    loading.value = false
  }
}

onMounted(async () => {
  assets.value = await loadGrid(true)
  if (!assetId.value && assets.value.length) assetId.value = assets.value[0]!.assetId
})
watch(assetId, loadEntries, { immediate: true })

async function confirmDelete() {
  if (!pending.value) return
  try {
    const res = await deleteEntry(pending.value.transactionId)
    toast.add({
      title: t('history.deleted'),
      description: res.laterEntries ? t('history.laterEntries', { n: res.laterEntries }) : undefined,
      color: res.laterEntries ? 'warning' : 'success'
    })
    pending.value = null
    await loadEntries()
  } catch (e) {
    toast.add({ title: (e as Error).message, color: 'error' })
  }
}
</script>

<template>
  <div class="space-y-4">
    <div class="flex flex-wrap items-end gap-3">
      <div class="mr-auto">
        <h1 class="text-xl font-semibold">
          {{ t('history.title') }}
        </h1>
        <p class="text-sm text-muted">
          {{ t('history.subtitle') }}
        </p>
      </div>
      <UFormField :label="t('history.asset')">
        <USelect v-model="assetId" :items="items" class="w-72" :placeholder="t('history.pickAsset')" />
      </UFormField>
      <UButton to="/update" icon="i-lucide-arrow-left" color="neutral" variant="soft">
        {{ t('history.back') }}
      </UButton>
    </div>

    <UCard v-if="!loading && !entries.length" class="text-center">
      <p class="py-6 text-muted">
        {{ t('history.empty') }}
      </p>
    </UCard>

    <UCard v-else :ui="{ body: 'p-0 sm:p-0' }">
      <div class="overflow-x-auto">
        <table class="w-full min-w-[640px] text-sm">
          <thead class="border-b border-default text-left text-xs text-muted">
            <tr>
              <th class="px-3 py-2">
                {{ t('history.date') }}
              </th>
              <th class="px-3 py-2">
                {{ t('history.type') }}
              </th>
              <th class="px-3 py-2 text-right">
                {{ t('history.amount') }}
              </th>
              <th class="px-3 py-2 text-right">
                {{ t('history.marketPrice') }}
              </th>
              <th class="px-3 py-2 text-right">
                {{ t('history.change') }}
              </th>
              <th class="px-3 py-2">
                {{ t('history.note') }}
              </th>
              <th class="w-10" />
            </tr>
          </thead>
          <tbody>
            <tr v-for="e in entries" :key="e.transactionId" class="border-b border-default last:border-0">
              <td class="px-3 py-2">
                {{ formatDate(e.date) }}
              </td>
              <td class="px-3 py-2">
                <div>{{ typeLabel(e.type) }}</div>
                <div v-if="e.type === 'Buy' || e.type === 'Sell'" class="text-xs tabular-nums text-muted">
                  {{ formatNumber(e.quantity) }} × {{ formatNumber(e.price) }}<template v-if="e.fee"> · {{ t('history.fee') }} {{ formatNumber(e.fee) }}</template>
                </div>
                <div v-if="e.realizedGain != null" class="text-xs tabular-nums" :class="gainColor(e.realizedGain)">
                  {{ t('history.realized') }} {{ formatSigned(e.realizedGain) }}
                </div>
                <div v-if="e.lots?.length" class="text-xs tabular-nums text-muted">
                  {{ t('history.lotsUsed') }}: {{ e.lots.map(l => `${formatNumber(l.quantity)}@${formatNumber(l.unitCost)}`).join(', ') }}
                </div>
              </td>
              <td class="px-3 py-2 text-right tabular-nums">
                {{ formatBaht(e.marketValue ?? e.amount) }}
              </td>
              <td class="px-3 py-2 text-right tabular-nums text-muted">
                {{ formatNumber(e.marketPrice) }}
              </td>
              <td class="px-3 py-2 text-right tabular-nums" :class="gainColor(e.change)">
                {{ formatSigned(e.change) }}
              </td>
              <td class="px-3 py-2 text-muted">
                {{ e.note ?? '' }}
              </td>
              <td class="px-1">
                <UButton icon="i-lucide-trash-2" size="xs" color="error" variant="ghost" :aria-label="t('common.delete')" @click="pending = e" />
              </td>
            </tr>
          </tbody>
        </table>
      </div>
    </UCard>

    <UModal :open="!!pending" :title="t('history.confirmTitle')" @update:open="(v: boolean) => { if (!v) pending = null }">
      <template #body>
        <p>
          <i18n-t keypath="history.confirmBody" tag="span">
            <template #date>
              <strong>{{ formatDate(pending?.date) }}</strong>
            </template>
            <template #amount>
              {{ formatBaht(pending?.marketValue ?? pending?.amount) }}
            </template>
          </i18n-t>
        </p>
        <p class="mt-2 text-sm text-muted">
          {{ t('history.confirmHint') }}
        </p>
      </template>
      <template #footer>
        <UButton color="neutral" variant="ghost" @click="pending = null">
          {{ t('common.cancel') }}
        </UButton>
        <UButton color="error" @click="confirmDelete">
          {{ t('common.delete') }}
        </UButton>
      </template>
    </UModal>
  </div>
</template>
