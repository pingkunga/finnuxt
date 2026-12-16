<script setup lang="ts">
import type { GridRow, RowEdit, SuggestedPrice, TradeDraft } from '../composables/useUpdateEntry'
import { costModeOf } from '../composables/useUpdateEntry'

const { loadGrid, save, syncPrices, suggestPrices } = useUpdateEntry()
const { t } = useI18n()
const toast = useToast()

const rows = ref<GridRow[]>([])
const edits = reactive<Record<string, RowEdit>>({})
const errors = reactive<Record<string, string>>({})
const date = ref(todayIso())
const advanced = ref(false)
const loading = ref(true)
const saving = ref(false)

async function load() {
  loading.value = true
  for (const k of Object.keys(lotsByAsset)) delete lotsByAsset[k]
  try {
    rows.value = await loadGrid()
    for (const r of rows.value) edits[r.assetId] ??= emptyEdit()
  } catch (e) {
    toast.add({ title: (e as Error).message, color: 'error' })
  } finally {
    loading.value = false
  }
}
// Yahoo close on the entry date, offered (never applied) in the Price cell.
const suggestions = ref<Record<string, SuggestedPrice>>({})
async function loadSuggestions() {
  const forDate = date.value
  try {
    const list = await suggestPrices(forDate)
    if (forDate === date.value) suggestions.value = Object.fromEntries(list.map(s => [s.assetId, s]))
  } catch {
    suggestions.value = {}
  }
}
watch(date, () => { if (date.value) loadSuggestions() })

onMounted(async () => {
  await load()
  loadSuggestions()
  // Make sure prices exist for tickered assets (server skips symbols fetched in the last 6 h).
  const ids = rows.value.filter(r => r.ticker).map(r => r.assetId)
  if (ids.length) syncPrices(ids).then(loadSuggestions).catch(() => {})
})

const useSuggestion = (r: GridRow) => {
  const s = suggestions.value[r.assetId]
  if (s) edit(r.assetId).price = String(s.price)
}
const suggestionFor = (r: GridRow) => isEmptyCell(edits[r.assetId]?.price) ? suggestions.value[r.assetId] : undefined
const isEmptyCell = (v: string | undefined) => !v || v.trim() === ''

const edit = (id: string) => edits[id]!

// ---- Buy / Sell (lots): staged from the dialog, saved with everything else ----
const tradeRow = ref<GridRow | null>(null)
const goldRow = ref<GridRow | null>(null)
const hasTrade = (r: GridRow) => !!edits[r.assetId]?.tradeSide && parseNum(edits[r.assetId]!.tradeQty) != null
const tradeOf = (r: GridRow) => tradePreview(r, edits[r.assetId])

function confirmTrade(d: TradeDraft) {
  const r = tradeRow.value
  if (!r) return
  const e = edit(r.assetId)
  Object.assign(e, { tradeSide: d.tradeSide, tradeQty: d.tradeQty, tradePrice: d.tradePrice, tradeFee: d.tradeFee, cashAssetId: d.cashAssetId, picks: d.picks, quantity: '', totalCost: '', averageCost: '', costMode: '' })
  tradeRow.value = null
}

function clearTrade(r: GridRow) {
  Object.assign(edit(r.assetId), { tradeSide: '', tradeQty: '', tradePrice: '', tradeFee: '', cashAssetId: '', picks: {} })
}

// Auto <-> Manual. Typed cost values count as Manual; switching drops them. Only a change from the stored mode is sent.
function toggleCostMode(r: GridRow) {
  const e = edit(r.assetId)
  const target = costModeOf(r, e) === 'manual' ? 'auto' : 'manual'
  e.totalCost = ''
  e.averageCost = ''
  e.costMode = target === (r.isCostManual ? 'manual' : 'auto') ? '' : target
}

// Group by account, oldest-updated first inside each group (stale rows float up).
const groups = computed(() => {
  const map = new Map<string, { name: string, rows: GridRow[] }>()
  for (const r of rows.value) {
    if (!map.has(r.portfolioId)) map.set(r.portfolioId, { name: r.portfolioName, rows: [] })
    map.get(r.portfolioId)!.rows.push(r)
  }
  for (const g of map.values()) g.rows.sort((a, b) => (b.daysSinceUpdate ?? 9999) - (a.daysSinceUpdate ?? 9999))
  return [...map.values()].map((g) => {
    // Totals follow what Save will store (typed value, else qty x price, else the saved value).
    let total = 0
    let saved = 0
    let dirty = false
    let cost = 0
    let costedValue = 0
    let anyCost = false
    const byCat = new Map<string, number>()
    for (const r of g.rows) {
      saved += r.marketValue ?? 0
      const v = previewValue(r, edits[r.assetId]) ?? 0
      total += v
      if (isDirty(edits[r.assetId])) dirty = true
      const c = costOf(r, edits[r.assetId])
      if (c != null) { cost += c; costedValue += v; anyCost = true }
      if (v > 0) byCat.set(r.category, (byCat.get(r.category) ?? 0) + v)
    }
    const categories = [...byCat].map(([category, value]) => ({ category, value })).sort((a, b) => b.value - a.value)
    const gain = anyCost ? costedValue - cost : null
    return {
      ...g, total, change: dirty ? total - saved : null, categories,
      cost: anyCost ? cost : null, gain, gainPct: gain != null && cost !== 0 ? gain / cost * 100 : null
    }
  })
})

const cashRows = computed(() => rows.value.filter(isCashAccount))
const flat = computed(() => groups.value.flatMap(g => g.rows))
const dirtyRows = computed(() => rows.value.filter(r => isDirty(edits[r.assetId])))

// Gain/loss of one row against its cost basis, following typed values (null when no cost is known).
function gainOf(r: GridRow) {
  const e = edits[r.assetId]
  const cost = costOf(r, e)
  const v = previewValue(r, e)
  if (cost == null || v == null) return null
  const gain = v - cost
  return { cost, gain, pct: cost === 0 ? null : gain / cost * 100 }
}

function delta(r: GridRow) {
  const next = previewValue(r, edits[r.assetId])
  if (next == null || r.marketValue == null || !isDirty(edits[r.assetId])) return null
  return next - r.marketValue
}

// "Copy latest": record today's date with every current value as-is, then tweak what moved.
function copyLatest() {
  for (const r of rows.value) {
    if (r.marketValue != null) edit(r.assetId).marketValue = String(r.marketValue)
  }
}

function clearAll() {
  for (const k of Object.keys(edits)) edits[k] = emptyEdit()
  for (const k of Object.keys(errors)) delete errors[k]
}

function focusNext(col: string, index: number) {
  const el = document.querySelector<HTMLElement>(`[data-cell="${col}-${index + 1}"]`)
  const input = el?.matches('input') ? el : el?.querySelector('input')
  input?.focus()
  input?.select()
}

async function submit() {
  if (!dirtyRows.value.length) return
  saving.value = true
  for (const k of Object.keys(errors)) delete errors[k]
  try {
    const res = await save(date.value, dirtyRows.value.map((r) => {
      const e = edits[r.assetId]!
      const trade = hasTrade(r)
      const picks = trade && e.tradeSide === 'Sell'
        ? Object.entries(e.picks).map(([k, v]) => ({ lotTxnId: k === 'opening' ? null : k, quantity: parseNum(v) ?? 0 })).filter(p => p.quantity > 0)
        : []
      return {
        tradeSide: trade ? e.tradeSide : null,
        tradeQuantity: trade ? parseNum(e.tradeQty) : null,
        tradePrice: trade ? parseNum(e.tradePrice) : null,
        tradeFee: trade ? parseNum(e.tradeFee) : null,
        lotAllocations: picks.length ? picks : null,
        cashAssetId: trade ? e.cashAssetId || null : null,
        assetId: r.assetId,
        quantity: trade ? null : parseNum(e.quantity),
        totalCost: trade ? null : parseNum(e.totalCost),
        averageCost: trade ? null : parseNum(e.averageCost),
        costMode: trade ? null : e.costMode || null,
        price: parseNum(e.price),
        marketValue: parseNum(e.marketValue),
        note: e.note.trim() || null
      }
    }))
    for (const r of res.results) {
      if (r.ok) edits[r.assetId] = emptyEdit()
      else errors[r.assetId] = r.error ?? t('update.saveFailed')
    }
    toast.add({
      title: res.failed ? t('update.savedPartial', { saved: res.saved, failed: res.failed }) : t('update.savedAll', { n: res.saved }),
      color: res.failed ? 'warning' : 'success'
    })
    for (const w of res.warnings ?? []) toast.add({ title: w, color: 'warning' })
    // Fire and forget: a slow or failing Yahoo call must never affect saving.
    const savedIds = res.results.filter(r => r.ok).map(r => r.assetId)
    if (savedIds.length) syncPrices(savedIds).catch(() => {})
    await load()
  } catch (e) {
    toast.add({ title: (e as Error).message, color: 'error' })
  } finally {
    saving.value = false
  }
}

onBeforeRouteLeave(() => {
  if (dirtyRows.value.length && !window.confirm(t('update.leaveConfirm'))) return false
})

// Narrower inputs in advanced mode so qty/price/cost fit without a horizontal scrollbar.
const numCls = computed(() => advanced.value ? 'w-24 text-right' : 'w-28 text-right')
</script>

<template>
  <div class="space-y-4 pb-20">
    <div class="flex flex-wrap items-end gap-3">
      <div class="mr-auto">
        <h1 class="text-xl font-semibold">
          {{ t('update.title') }}
        </h1>
        <p class="text-sm text-muted">
          {{ t('update.subtitle') }}
        </p>
      </div>
      <UFormField :label="t('update.date')">
        <UInput v-model="date" type="date" />
      </UFormField>
      <UButton icon="i-lucide-copy" color="neutral" variant="soft" :disabled="!rows.length" @click="copyLatest">
        {{ t('update.copyLatest') }}
      </UButton>
      <USwitch v-model="advanced" :label="t('update.showAdvanced')" />
    </div>

    <UCard v-if="!loading && !rows.length" class="text-center">
      <p class="py-6 text-muted">
        <i18n-t keypath="update.empty" tag="span">
          <template #add>
            <NuxtLink to="/portfolios" class="text-primary underline">{{ t('update.emptyAdd') }}</NuxtLink>
          </template>
          <template #import>
            <NuxtLink to="/import" class="text-primary underline">{{ t('update.emptyImport') }}</NuxtLink>
          </template>
        </i18n-t>
      </p>
    </UCard>

    <UCard v-else :ui="{ body: 'p-0 sm:p-0' }">
      <div class="overflow-x-auto">
        <table class="w-full text-sm" :class="advanced ? 'min-w-[900px] [&_td]:!px-2 [&_th]:!px-2' : 'min-w-[820px]'">
          <thead class="border-b border-default text-left text-xs text-muted">
            <tr>
              <th class="px-3 py-2">
                {{ t('update.colAsset') }}
              </th>
              <th v-if="!advanced" class="px-3 py-2">
                {{ t('update.colLast') }}
              </th>
              <th class="px-3 py-2 text-right">
                {{ t('update.colLastValue') }}
              </th>
              <template v-if="advanced">
                <th class="px-3 py-2 text-right">
                  {{ t('update.colQty') }}
                </th>
                <th class="px-3 py-2 text-right">
                  {{ t('update.colPrice') }}
                </th>
                <th class="px-3 py-2 text-right">
                  {{ t('update.colAvgCost') }}
                </th>
              </template>
              <th class="px-3 py-2 text-right">
                {{ t('update.colNewValue') }}
              </th>
              <th class="px-3 py-2 text-right">
                {{ t('update.colChange') }}
              </th>
              <th class="px-3 py-2 text-right">
                {{ t('update.colCostGain') }}
              </th>
              <th class="px-3 py-2">
                {{ t('update.colNote') }}
              </th>
              <th class="w-16" />
            </tr>
          </thead>
          <tbody>
            <template v-for="g in groups" :key="g.name">
              <tr class="bg-elevated/50">
                <td :colspan="advanced ? 10 : 8" class="px-3 py-1.5">
                  <div class="flex flex-wrap items-baseline gap-x-3">
                    <span class="text-xs font-semibold text-muted">{{ g.name }}</span>
                    <span class="ml-auto text-sm font-semibold tabular-nums">{{ formatBaht(g.total) }}</span>
                    <span v-if="g.change != null" class="text-xs tabular-nums" :class="gainColor(g.change)">{{ formatSigned(g.change) }}</span>
                  </div>
                  <div v-if="g.categories.length" class="flex flex-wrap gap-x-4 text-xs font-normal text-muted">
                    <span v-for="c in g.categories" :key="c.category" class="tabular-nums">
                      {{ categoryLabel(c.category) }} {{ formatBaht(c.value) }}
                    </span>
                  </div>
                  <div v-if="g.cost != null" class="flex flex-wrap gap-x-4 text-xs text-muted">
                    <span class="tabular-nums">{{ t('update.cost') }} {{ formatBaht(g.cost) }}</span>
                    <span class="tabular-nums" :class="gainColor(g.gain)">
                      {{ formatSigned(g.gain) }}<template v-if="g.gainPct != null"> ({{ formatSigned(g.gainPct, '%') }})</template>
                    </span>
                  </div>
                </td>
              </tr>
              <tr v-for="r in g.rows" :key="r.assetId" class="border-b border-default last:border-0" :class="{ 'bg-primary/5': isDirty(edits[r.assetId]) }">
                <td class="px-3 py-1.5">
                  <div class="font-medium">
                    {{ r.assetName }}
                  </div>
                  <div class="text-xs text-muted">
                    {{ categoryLabel(r.category) }}
                  </div>
                  <div v-if="hasTrade(r)" class="mt-1 flex items-center gap-1 text-xs">
                    <UBadge color="primary" variant="subtle" size="sm" class="tabular-nums">
                      {{ t('update.chip', { side: edits[r.assetId]!.tradeSide === 'Buy' ? t('update.buy') : t('update.sell'), qty: edits[r.assetId]!.tradeQty, price: edits[r.assetId]!.tradePrice || edits[r.assetId]!.price || '–' }) }}<template v-if="tradeOf(r)?.realized != null"> · {{ t('update.realized') }} {{ formatSigned(tradeOf(r)!.realized) }}</template>
                    </UBadge>
                    <UButton icon="i-lucide-x" size="xs" color="neutral" variant="ghost" :aria-label="t('update.clearTrade')" @click="clearTrade(r)" />
                  </div>
                  <UBadge
                    v-if="advanced"
                    class="mt-1"
                    :color="r.daysSinceUpdate == null ? 'error' : r.daysSinceUpdate > 30 ? 'warning' : 'neutral'"
                    variant="subtle"
                    size="sm"
                  >
                    {{ relativeDays(r.daysSinceUpdate) }}
                  </UBadge>
                  <div v-if="errors[r.assetId]" class="text-xs text-error">
                    {{ errors[r.assetId] }}
                  </div>
                </td>
                <td v-if="!advanced" class="px-3 py-1.5">
                  <UBadge
                    :color="r.daysSinceUpdate == null ? 'error' : r.daysSinceUpdate > 30 ? 'warning' : 'neutral'"
                    variant="subtle"
                    size="sm"
                  >
                    {{ relativeDays(r.daysSinceUpdate) }}
                  </UBadge>
                </td>
                <td class="px-3 py-1.5 text-right tabular-nums text-muted">
                  {{ formatBaht(r.marketValue) }}
                </td>
                <template v-if="advanced">
                  <td class="px-3 py-1.5">
                    <UInput
                      v-model="edit(r.assetId).quantity"
                      inputmode="decimal"
                      :disabled="!!edit(r.assetId).tradeSide"
                      :placeholder="formatNumber(r.quantity)"
                      :class="numCls"
                      :data-cell="`qty-${flat.indexOf(r)}`"
                      @keydown.enter.prevent="focusNext('qty', flat.indexOf(r))"
                    />
                  </td>
                  <td class="px-3 py-1.5">
                    <UInput
                      v-model="edit(r.assetId).price"
                      inputmode="decimal"
                      :placeholder="formatNumber(r.price)"
                      :class="numCls"
                      :data-cell="`price-${flat.indexOf(r)}`"
                      @keydown.enter.prevent="focusNext('price', flat.indexOf(r))"
                    />
                    <button
                      v-if="suggestionFor(r)"
                      type="button"
                      class="mt-0.5 block w-24 text-right text-xs text-primary hover:underline"
                      :title="t('update.suggestedHint', { symbol: suggestionFor(r)!.symbol, date: formatDate(suggestionFor(r)!.priceDate) })"
                      @click="useSuggestion(r)"
                    >
                      {{ t('update.usePrice', { price: formatNumber(suggestionFor(r)!.price) }) }}
                    </button>
                  </td>
                  <td class="px-3 py-1.5">
                    <UInput
                      v-model="edit(r.assetId).totalCost"
                      inputmode="decimal"
                      :disabled="!!edit(r.assetId).tradeSide"
                      :placeholder="formatNumber(r.totalCost)"
                      :title="t('update.totalCostHint')"
                      :class="numCls"
                      :data-cell="`avg-${flat.indexOf(r)}`"
                      @update:model-value="edit(r.assetId).averageCost = ''"
                      @keydown.enter.prevent="focusNext('avg', flat.indexOf(r))"
                    />
                    <UInput
                      v-model="edit(r.assetId).averageCost"
                      class="mt-0.5"
                      :class="numCls"
                      inputmode="decimal"
                      size="xs"
                      :disabled="!!edit(r.assetId).tradeSide"
                      :placeholder="r.averageCost != null ? r.averageCost.toLocaleString('en-US', { maximumFractionDigits: 4 }) : t('update.colAvgShort')"
                      :title="t('update.avgCostHint', { avg: r.averageCost != null ? r.averageCost.toLocaleString('en-US', { maximumFractionDigits: 6 }) : '-' })"
                      @update:model-value="edit(r.assetId).totalCost = ''"
                    />
                    <UButton
                      v-if="!edit(r.assetId).tradeSide"
                      type="button"
                      size="xs"
                      variant="subtle"
                      :color="costModeOf(r, edits[r.assetId]) === 'manual' ? 'warning' : 'neutral'"
                      class="mt-0.5"
                      :disabled="costModeOf(r, edits[r.assetId]) === 'auto' && r.manualTotalCost == null"
                      :title="costModeOf(r, edits[r.assetId]) === 'manual'
                        ? t('update.costToAutoHint', { value: formatNumber(r.calcTotalCost) })
                        : r.manualTotalCost != null ? t('update.costToManualHint', { value: formatNumber(r.manualTotalCost) }) : t('update.costNoManualHint')"
                      @click="toggleCostMode(r)"
                    >
                      {{ costModeOf(r, edits[r.assetId]) === 'manual' ? t('update.costManual') : t('update.costAuto') }}
                    </UButton>
                  </td>
                </template>
                <td class="px-3 py-1.5">
                  <UInput
                    v-model="edit(r.assetId).marketValue"
                    inputmode="decimal"
                    :placeholder="advanced ? formatNumber(previewValue(r, undefined)) : t('update.unchanged')"
                    :class="numCls"
                    :data-cell="`mv-${flat.indexOf(r)}`"
                    @keydown.enter.prevent="focusNext('mv', flat.indexOf(r))"
                  />
                </td>
                <td class="px-3 py-1.5 text-right tabular-nums" :class="gainColor(delta(r))">
                  {{ delta(r) == null ? '' : formatSigned(delta(r)) }}
                </td>
                <td class="px-3 py-1.5 text-right tabular-nums">
                  <template v-if="gainOf(r)">
                    <div :class="gainColor(gainOf(r)!.gain)">
                      {{ formatSigned(gainOf(r)!.gain) }}<template v-if="gainOf(r)!.pct != null"> ({{ formatSigned(gainOf(r)!.pct, '%') }})</template>
                    </div>
                    <div class="text-xs text-muted">
                      {{ t('update.cost') }} {{ formatBaht(gainOf(r)!.cost) }}
                    </div>
                  </template>
                  <span v-else class="text-muted">–</span>
                </td>
                <td class="px-3 py-1.5">
                  <UInput
                    v-model="edit(r.assetId).note"
                    placeholder="–"
                    :class="advanced ? 'w-28' : 'w-36'"
                    :data-cell="`note-${flat.indexOf(r)}`"
                    @keydown.enter.prevent="focusNext('note', flat.indexOf(r))"
                  />
                </td>
                <td class="whitespace-nowrap px-1">
                  <UButton
                    v-if="canTrade(r)"
                    icon="i-lucide-arrow-left-right"
                    size="xs"
                    color="neutral"
                    variant="ghost"
                    :aria-label="t('update.tradeBtn')"
                    :title="t('update.tradeBtn')"
                    @click="tradeRow = r"
                  />
                  <UButton
                    v-if="r.category === 'GoldSaving'"
                    icon="i-lucide-coins"
                    size="xs"
                    color="warning"
                    variant="ghost"
                    :aria-label="t('gold.button')"
                    :title="t('gold.button')"
                    @click="goldRow = r"
                  />
                  <UButton
                    :to="`/update/history?asset=${r.assetId}`"
                    icon="i-lucide-history"
                    size="xs"
                    color="neutral"
                    variant="ghost"
                    :aria-label="t('update.viewHistory')"
                  />
                </td>
              </tr>
            </template>
          </tbody>
        </table>
      </div>
    </UCard>

    <TradeDialog
      :row="tradeRow"
      :date="date"
      :initial="tradeRow ? edits[tradeRow.assetId] ?? null : null"
      :suggestion="tradeRow ? suggestions[tradeRow.assetId]?.price ?? null : null"
      :cash-rows="cashRows"
      @confirm="confirmTrade"
      @cancel="tradeRow = null"
    />

    <GoldDialog :row="goldRow" :date="date" :cash-rows="cashRows" @changed="load" @close="goldRow = null" />

    <!-- Sticky save bar -->
    <div v-if="dirtyRows.length" class="fixed inset-x-0 bottom-14 z-10 px-4 sm:bottom-4">
      <div class="mx-auto flex max-w-6xl items-center gap-3 rounded-lg border border-default bg-default p-3 shadow-lg">
        <i18n-t keypath="update.unsaved" tag="span" class="mr-auto text-sm">
          <template #n>
            <strong>{{ dirtyRows.length }}</strong>
          </template>
        </i18n-t>
        <UButton color="neutral" variant="ghost" @click="clearAll">
          {{ t('update.clear') }}
        </UButton>
        <UButton :loading="saving" icon="i-lucide-save" @click="submit">
          {{ t('update.saveAll') }}
        </UButton>
      </div>
    </div>
  </div>
</template>
