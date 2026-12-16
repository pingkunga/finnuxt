<script setup lang="ts">
import type { GridRow } from '../composables/useUpdateEntry'
import type { GoldPurchase, GoldSummary } from '../composables/useGold'
import { gramsFor, pricePerGram } from '../composables/useGold'

// Gold-savings purchases for one row. Unlike Buy/Sell these save immediately (the receipt + Buy transaction are written together).
const props = defineProps<{ row: GridRow | null, date: string, cashRows: GridRow[] }>()
const emit = defineEmits<{ changed: [], close: [] }>()

const { loadPurchases, loadSummary, addPurchase, updatePurchase, deletePurchase } = useGold()
const { save: saveEntries } = useUpdateEntry()
const { t } = useI18n()
const toast = useToast()

const purchases = ref<GoldPurchase[]>([])
const summary = ref<GoldSummary | null>(null)
const busy = ref(false)
const pending = ref<GoldPurchase | null>(null)

const date = ref(props.date)
const amount = ref<number | undefined>(3500)
const price = ref<number | undefined>()
const orderRef = ref('')
const cashAssetId = ref('')
const editingId = ref<string | null>(null)
const marketPrice = ref<number | undefined>()
const savingMarket = ref(false)

const grams = computed(() => gramsFor(amount.value ?? 0, price.value ?? 0))
const valid = computed(() => (amount.value ?? 0) > 0 && (price.value ?? 0) > 0 && grams.value > 0)

async function refresh() {
  if (!props.row) return
  try {
    const [p, s] = await Promise.all([loadPurchases(props.row.assetId), loadSummary(props.row.assetId)])
    purchases.value = p
    summary.value = s
    marketPrice.value = s.marketPricePerBaht ?? undefined
  } catch (e) {
    toast.add({ title: (e as Error).message, color: 'error' })
  }
}

watch(() => props.row, (r) => {
  if (!r) return
  date.value = props.date
  price.value = undefined
  orderRef.value = ''
  cashAssetId.value = defaultCashId(r, props.cashRows)
  editingId.value = null
  amount.value = 3500
  marketPrice.value = undefined
  pending.value = null
  purchases.value = []
  summary.value = null
  refresh()
}, { immediate: true })

function startEdit(p: GoldPurchase) {
  editingId.value = p.id
  date.value = p.date
  amount.value = p.amountPaid
  price.value = p.pricePerBaht
  orderRef.value = p.externalRef ?? ''
  cashAssetId.value = p.cashAssetId ?? ''
}

function cancelEdit() {
  editingId.value = null
  date.value = props.date
  amount.value = 3500
  price.value = undefined
  orderRef.value = ''
  cashAssetId.value = props.row ? defaultCashId(props.row, props.cashRows) : ''
}

async function submit() {
  if (!props.row || !valid.value) return
  busy.value = true
  try {
    const body = {
      assetId: props.row.assetId, date: date.value, amountPaid: amount.value!, pricePerBaht: price.value!,
      externalRef: orderRef.value.trim() || undefined,
      cashAssetId: cashAssetId.value || null
    }
    const saved = editingId.value ? await updatePurchase(editingId.value, body) : await addPurchase(body)
    for (const w of saved.warnings ?? []) toast.add({ title: w, color: 'warning' })
    toast.add({ title: t(editingId.value ? 'gold.updated' : 'gold.added'), color: 'success' })
    cancelEdit()
    await refresh()
    emit('changed')
  } catch (e) {
    toast.add({ title: (e as Error).message, color: 'error' })
  } finally {
    busy.value = false
  }
}

async function saveMarketPrice() {
  if (!props.row || !(marketPrice.value && marketPrice.value > 0)) return
  savingMarket.value = true
  try {
    const res = await saveEntries(props.date, [{
      assetId: props.row.assetId, quantity: null, totalCost: null, price: pricePerGram(marketPrice.value),
      marketValue: null, note: null
    }])
    const failed = res.results?.find(r => !r.ok)
    if (failed) throw new Error(failed.error ?? t('gold.marketFailed'))
    toast.add({ title: t('gold.marketSaved'), color: 'success' })
    await refresh()
    emit('changed')
  } catch (e) {
    toast.add({ title: (e as Error).message, color: 'error' })
  } finally {
    savingMarket.value = false
  }
}

async function confirmDelete() {
  if (!pending.value) return
  try {
    await deletePurchase(pending.value.id)
    toast.add({ title: t('gold.deleted'), color: 'success' })
    pending.value = null
    await refresh()
    emit('changed')
  } catch (e) {
    toast.add({ title: (e as Error).message, color: 'error' })
  }
}
</script>

<template>
  <UModal
    :open="!!row"
    :title="row ? t('gold.title', { asset: row.assetName }) : ''"
    :description="t('gold.subtitle')"
    :ui="{ content: 'sm:max-w-2xl' }"
    @update:open="(v: boolean) => { if (!v) emit('close') }"
  >
    <template #body>
      <div v-if="row" class="space-y-4">
        <div v-if="summary && summary.count" class="grid grid-cols-2 gap-2 sm:grid-cols-4">
          <div>
            <div class="text-xs text-muted">
              {{ t('gold.totalPaid') }}
            </div>
            <div class="font-semibold tabular-nums">
              {{ formatBaht(summary.totalPaid) }}
            </div>
          </div>
          <div>
            <div class="text-xs text-muted">
              {{ t('gold.totalGrams') }}
            </div>
            <div class="font-semibold tabular-nums">
              {{ formatNumber(summary.totalGrams) }} {{ t('gold.gram') }}
            </div>
          </div>
          <div>
            <div class="text-xs text-muted">
              {{ t('gold.avgPrice') }}
            </div>
            <div class="font-semibold tabular-nums">
              {{ formatBaht(summary.avgPricePerBaht) }}
            </div>
          </div>
          <div>
            <div class="text-xs text-muted">
              {{ t('gold.gain') }}
            </div>
            <div class="font-semibold tabular-nums" :class="gainColor(summary.gain)">
              {{ formatSigned(summary.gain) }}
            </div>
            <div class="text-xs tabular-nums" :class="gainColor(summary.gainPct)">
              {{ formatSigned(summary.gainPct, '%') }}
            </div>
          </div>
        </div>

        <form class="flex items-end gap-2" @submit.prevent="saveMarketPrice">
          <UFormField :label="t('gold.marketPriceInput')" class="flex-1">
            <UInput v-model.number="marketPrice" type="number" min="0" step="0.01" inputmode="decimal" class="w-full" />
          </UFormField>
          <UButton type="submit" color="neutral" variant="outline" icon="i-lucide-save" :loading="savingMarket" :disabled="!(marketPrice && marketPrice > 0)">
            {{ t('gold.saveMarket') }}
          </UButton>
        </form>

        <form class="grid gap-3 sm:grid-cols-2" @submit.prevent="submit">
          <UFormField :label="t('gold.date')">
            <UInput v-model="date" type="date" class="w-full" :disabled="!!editingId" />
          </UFormField>
          <UFormField :label="t('gold.amount')">
            <UInput v-model.number="amount" type="number" min="0" step="0.01" inputmode="decimal" class="w-full" />
          </UFormField>
          <UFormField :label="t('gold.pricePerBaht')">
            <UInput v-model.number="price" type="number" min="0" step="0.01" inputmode="decimal" class="w-full" />
          </UFormField>
          <UFormField :label="t('gold.ref')">
            <UInput v-model="orderRef" class="w-full" />
          </UFormField>
          <div class="sm:col-span-2">
            <CashAccountSelect v-model="cashAssetId" :cash-rows="cashRows" />
          </div>
          <p class="text-sm text-muted sm:self-center">
            {{ t('gold.preview') }}: <strong class="tabular-nums text-default">{{ formatNumber(grams) }} {{ t('gold.gram') }}</strong>
          </p>
          <div class="flex gap-2">
            <UButton type="submit" :icon="editingId ? 'i-lucide-check' : 'i-lucide-plus'" :loading="busy" :disabled="!valid" class="flex-1 justify-center">
              {{ editingId ? t('gold.save') : t('gold.add') }}
            </UButton>
            <UButton v-if="editingId" type="button" color="neutral" variant="ghost" @click="cancelEdit">
              {{ t('common.cancel') }}
            </UButton>
          </div>
        </form>

        <div v-if="purchases.length" class="max-h-64 overflow-auto rounded-lg border border-default">
          <table class="w-full text-sm">
            <thead class="border-b border-default text-left text-xs text-muted">
              <tr>
                <th class="px-3 py-2">
                  {{ t('gold.date') }}
                </th>
                <th class="px-3 py-2 text-right">
                  {{ t('gold.amount') }}
                </th>
                <th class="px-3 py-2 text-right">
                  {{ t('gold.pricePerBaht') }}
                </th>
                <th class="px-3 py-2 text-right">
                  {{ t('gold.gramCol') }}
                </th>
                <th class="w-20" />
              </tr>
            </thead>
            <tbody>
              <tr v-for="p in purchases" :key="p.id" class="border-b border-default last:border-0">
                <td class="px-3 py-1.5">
                  {{ formatDate(p.date) }}
                  <div v-if="p.externalRef" class="text-xs text-muted">
                    {{ p.externalRef }}
                  </div>
                </td>
                <td class="px-3 py-1.5 text-right tabular-nums">
                  {{ formatBaht(p.amountPaid) }}
                </td>
                <td class="px-3 py-1.5 text-right tabular-nums">
                  {{ formatBaht(p.pricePerBaht) }}
                </td>
                <td class="px-3 py-1.5 text-right tabular-nums">
                  {{ formatNumber(p.grams) }}
                </td>
                <td class="whitespace-nowrap px-1">
                  <UButton icon="i-lucide-pencil" size="xs" color="neutral" variant="ghost" :aria-label="t('gold.edit')" @click="startEdit(p)" />
                  <UButton icon="i-lucide-trash-2" size="xs" color="error" variant="ghost" :aria-label="t('common.delete')" @click="pending = p" />
                </td>
              </tr>
            </tbody>
          </table>
        </div>
        <p v-else class="text-center text-sm text-muted">
          {{ t('gold.empty') }}
        </p>

        <div v-if="pending" class="flex items-center gap-2 rounded-lg border border-error/40 bg-error/5 p-3 text-sm">
          <span class="mr-auto">{{ t('gold.confirmBody', { date: formatDate(pending.date), amount: formatBaht(pending.amountPaid) }) }}</span>
          <UButton color="neutral" variant="ghost" size="sm" @click="pending = null">
            {{ t('common.cancel') }}
          </UButton>
          <UButton color="error" size="sm" @click="confirmDelete">
            {{ t('common.delete') }}
          </UButton>
        </div>
      </div>
    </template>
  </UModal>
</template>
