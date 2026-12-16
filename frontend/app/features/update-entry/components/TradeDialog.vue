<script setup lang="ts">
import type { GridRow, TradeDraft } from '../composables/useUpdateEntry'

// Buy/Sell for one row. Works on a local draft: only "confirm" hands it back; cancel/Esc/backdrop discard it.
const props = defineProps<{
  row: GridRow | null
  date: string
  initial: TradeDraft | null
  suggestion: number | null
  cashRows: GridRow[]
}>()
const emit = defineEmits<{ confirm: [draft: TradeDraft], cancel: [] }>()

const { loadLots } = useUpdateEntry()
const { t } = useI18n()
const toast = useToast()

const draft = reactive<TradeDraft>({ tradeSide: 'Buy', tradeQty: '', tradePrice: '', tradeFee: '', cashAssetId: '', picks: {}, price: '' })
const loading = ref(false)

watch(() => props.row, async (r) => {
  if (!r) return
  const i = props.initial
  Object.assign(draft, {
    tradeSide: i?.tradeSide || 'Buy',
    tradeQty: i?.tradeQty ?? '',
    tradePrice: i?.tradePrice ?? '',
    tradeFee: i?.tradeFee ?? '',
    // Reopening a draft keeps its choice (even "none"); a fresh trade defaults to the portfolio's PortCash.
    cashAssetId: i?.tradeSide ? i.cashAssetId : defaultCashId(r, props.cashRows),
    picks: { ...(i?.picks ?? {}) },
    price: i?.price ?? ''
  })
  if (!lotsByAsset[r.assetId]) {
    loading.value = true
    try { lotsByAsset[r.assetId] = await loadLots(r.assetId) } catch (e) { toast.add({ title: (e as Error).message, color: 'error' }) } finally { loading.value = false }
  }
}, { immediate: true })

const preview = computed(() => props.row ? tradePreview(props.row, draft) : null)
const lots = computed(() => props.row ? (lotsByAsset[props.row.assetId]?.lots ?? []).filter(l => l.remaining > 0) : [])
const isSell = computed(() => draft.tradeSide === 'Sell')
// Cash balance after settling: Buy pays qty x price + fee, Sell receives qty x price - fee.
const cashAfter = computed(() => {
  const cash = props.cashRows.find(c => c.assetId === draft.cashAssetId)
  const qty = parseNum(draft.tradeQty)
  const price = parseNum(draft.tradePrice) ?? parseNum(draft.price)
  if (!cash || !qty || qty <= 0 || !price || price <= 0) return null
  const gross = qty * price
  const fee = parseNum(draft.tradeFee) ?? 0
  const before = cash.marketValue ?? 0
  return { name: cash.assetName, before, after: before + (isSell.value ? gross - fee : -(gross + fee)) }
})
const canConfirm = computed(() => !!preview.value && !preview.value.error)

const fifoQty = (key: string) => preview.value && !preview.value.manual
  ? preview.value.allocations.find(a => a.key === key)?.qty
  : undefined
const pickedTotal = computed(() => lots.value.reduce((s, l) => s + (parseNum(draft.picks[lotKey(l)] ?? '') ?? 0), 0))
const manual = computed(() => pickedTotal.value > 0)

function setPick(key: string, v: string) { draft.picks[key] = v }

function confirm() {
  if (!canConfirm.value) return
  const picks = isSell.value
    ? Object.fromEntries(Object.entries(draft.picks).filter(([, v]) => (parseNum(v) ?? 0) > 0))
    : {}
  emit('confirm', { ...draft, picks })
}
</script>

<template>
  <UModal
    :open="!!row"
    :title="row ? t('update.tradeTitle', { asset: row.assetName }) : ''"
    :description="t('update.tradeDate', { date: formatDate(date) })"
    :ui="{ content: 'sm:max-w-lg' }"
    @update:open="(v: boolean) => { if (!v) emit('cancel') }"
  >
    <template #body>
      <div v-if="row" class="space-y-4">
        <div class="flex gap-2">
          <UButton
            class="flex-1 justify-center"
            :color="draft.tradeSide === 'Buy' ? 'primary' : 'neutral'"
            :variant="draft.tradeSide === 'Buy' ? 'solid' : 'soft'"
            @click="draft.tradeSide = 'Buy'"
          >
            {{ t('update.buy') }}
          </UButton>
          <UButton
            class="flex-1 justify-center"
            :color="draft.tradeSide === 'Sell' ? 'primary' : 'neutral'"
            :variant="draft.tradeSide === 'Sell' ? 'solid' : 'soft'"
            @click="draft.tradeSide = 'Sell'"
          >
            {{ t('update.sell') }}
          </UButton>
        </div>

        <div class="grid grid-cols-3 gap-3">
          <UFormField :label="t('update.tradeQty')">
            <UInput v-model="draft.tradeQty" inputmode="decimal" autofocus class="w-full" @keydown.enter.prevent="confirm" />
          </UFormField>
          <UFormField :label="t('update.tradePrice')">
            <UInput
              v-model="draft.tradePrice"
              inputmode="decimal"
              :placeholder="draft.price || undefined"
              class="w-full"
              @keydown.enter.prevent="confirm"
            />
          </UFormField>
          <UFormField :label="t('update.tradeFee')">
            <UInput v-model="draft.tradeFee" inputmode="decimal" class="w-full" @keydown.enter.prevent="confirm" />
          </UFormField>
        </div>
        <button
          v-if="suggestion != null && !draft.tradePrice"
          type="button"
          class="-mt-2 text-xs text-primary hover:underline"
          @click="draft.tradePrice = String(suggestion)"
        >
          {{ t('update.usePrice', { price: formatNumber(suggestion) }) }}
        </button>

        <CashAccountSelect v-model="draft.cashAssetId" :cash-rows="cashRows" />
        <p v-if="cashAfter" class="-mt-2 text-xs tabular-nums" :class="cashAfter.after < 0 ? 'text-error' : 'text-muted'">
          {{ t('update.cashAfter', { name: cashAfter.name, before: formatBaht(cashAfter.before), after: formatBaht(cashAfter.after) }) }}<template v-if="cashAfter.after < 0"> · {{ t('update.cashNegative') }}</template>
        </p>

        <div v-if="loading" class="text-sm text-muted">
          {{ t('update.loadingLots') }}
        </div>

        <div v-if="preview" class="rounded-md bg-elevated/60 p-3 text-sm">
          <p v-if="preview.error === 'over'" class="text-error">
            {{ t('update.sellTooMuch') }}
          </p>
          <p v-else-if="preview.error === 'picks'" class="text-error">
            {{ t('update.picksMismatch') }}
          </p>
          <template v-else>
            <p class="tabular-nums">
              {{ t('update.after', { qty: formatNumber(preview.quantity), avg: formatNumber(preview.averageCost) }) }}
            </p>
            <p v-if="preview.realized != null" class="tabular-nums" :class="gainColor(preview.realized)">
              {{ t('update.realized') }} {{ formatSigned(preview.realized) }}
            </p>
          </template>
        </div>

        <div v-if="isSell && lots.length" class="space-y-2">
          <p class="text-xs text-muted">
            {{ t('update.lotsHint') }}
          </p>
          <table class="w-full text-sm">
            <thead class="text-left text-xs text-muted">
              <tr>
                <th class="py-1">
                  {{ t('update.lotDate') }}
                </th>
                <th class="py-1 text-right">
                  {{ t('update.lotRemaining') }}
                </th>
                <th class="py-1 text-right">
                  {{ t('update.lotUnitCost') }}
                </th>
                <th class="py-1 text-right">
                  {{ t('update.lotTake') }}
                </th>
              </tr>
            </thead>
            <tbody>
              <tr v-for="l in lots" :key="lotKey(l)" class="border-t border-default">
                <td class="py-1">
                  {{ l.isOpening ? t('update.lotOpening') : formatDate(l.date) }}
                </td>
                <td class="py-1 text-right tabular-nums">
                  {{ formatNumber(l.remaining) }}
                </td>
                <td class="py-1 text-right tabular-nums">
                  {{ formatNumber(l.unitCost) }}
                </td>
                <td class="py-1 text-right">
                  <UInput
                    :model-value="draft.picks[lotKey(l)] ?? ''"
                    inputmode="decimal"
                    size="sm"
                    class="w-24"
                    :placeholder="fifoQty(lotKey(l)) != null ? formatNumber(fifoQty(lotKey(l))) : undefined"
                    @update:model-value="(v: string) => setPick(lotKey(l), v)"
                  />
                </td>
              </tr>
            </tbody>
          </table>
          <p v-if="manual" class="text-xs tabular-nums text-muted">
            {{ t('update.pickedOf', { picked: formatNumber(pickedTotal), qty: formatNumber(parseNum(draft.tradeQty) ?? 0) }) }}
          </p>
        </div>
      </div>
    </template>
    <template #footer>
      <UButton v-if="isSell && manual" color="neutral" variant="soft" class="mr-auto" @click="draft.picks = {}">
        {{ t('update.useFifo') }}
      </UButton>
      <UButton color="neutral" variant="ghost" @click="emit('cancel')">
        {{ t('common.cancel') }}
      </UButton>
      <UButton :disabled="!canConfirm" @click="confirm">
        {{ t('update.tradeConfirm') }}
      </UButton>
    </template>
  </UModal>
</template>
