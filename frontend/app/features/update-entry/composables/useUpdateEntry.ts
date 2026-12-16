export interface GridRow {
  assetId: string
  portfolioId: string
  portfolioName: string
  assetName: string
  ticker: string | null
  category: string
  unit: string
  lastUpdated: string | null
  daysSinceUpdate: number | null
  quantity: number | null
  // Effective cost (THB): the user's value while isCostManual, else the system value. averageCost is kept in step.
  totalCost: number | null
  averageCost: number | null
  price: number | null
  marketValue: number | null
  // calcTotalCost = the system value (Auto); manualTotalCost = the user's remembered value (Manual).
  calcTotalCost: number | null
  costAdjusted: boolean
  isCostManual: boolean
  manualTotalCost: number | null
}

export type CostMode = '' | 'auto' | 'manual'
// Mode a row ends up in after saving: the pending switch, else what it already has.
export const costModeOf = (row: GridRow, e: RowEdit | undefined): 'auto' | 'manual' =>
  e && (e.totalCost.trim() !== '' || e.averageCost.trim() !== '') ? 'manual' : (e?.costMode || (row.isCostManual ? 'manual' : 'auto'))

export interface RowResult {
  assetId: string
  ok: boolean
  error: string | null
  marketValue: number | null
}

export interface SaveResponse {
  saved: number
  failed: number
  results: RowResult[]
  // e.g. a cash account that went negative after a trade settled against it
  warnings?: string[] | null
}

export interface HistoryEntry {
  transactionId: string
  date: string
  type: string
  amount: number
  note: string | null
  quantity: number | null
  price: number | null
  marketValue: number | null
  change: number | null
  marketPrice: number | null
  fee?: number | null
  realizedGain?: number | null
  lots?: { lotTxnId: string | null, quantity: number, unitCost: number }[] | null
}

export interface LotInfo {
  transactionId: string | null
  date: string
  year: number
  quantity: number
  remaining: number
  unitCost: number
  isOpening: boolean
}

export interface LotsResponse {
  assetId: string
  held: number
  averageCost: number
  lots: LotInfo[]
}

// Lots of rows being edited, loaded on demand (cleared after each load/save of the grid).
export const lotsByAsset = reactive<Record<string, LotsResponse>>({})

// Categories that hold units and so support Buy/Sell (the rest are entered as a value).
const NO_TRADE = ['Deposit', 'CashOnHand', 'PortCash', 'P2PLending', 'Lottery']
export const canTrade = (row: GridRow) => !NO_TRADE.includes(row.category)
// Accounts a Buy/Sell can be paid from / settled into.
export const isCashAccount = (row: GridRow) => ['Deposit', 'CashOnHand', 'PortCash'].includes(row.category)
// Default settlement account: the PortCash of the asset's own portfolio, if there is exactly one.
export function defaultCashId(row: GridRow, cashRows: GridRow[]): string {
  const own = cashRows.filter(c => c.portfolioId === row.portfolioId && c.category === 'PortCash')
  return own.length === 1 ? own[0]!.assetId : ''
}
export const lotKey = (l: { transactionId: string | null }) => l.transactionId ?? 'opening'

// Yahoo close offered for a row's Price cell on the chosen entry date (THB only).
export interface SuggestedPrice {
  assetId: string
  symbol: string
  price: number
  priceDate: string
}

// Cell text typed by the user. Empty string = "no change" (server carries the latest value forward).
export interface RowEdit {
  quantity: string
  // Type the total OR the average (the other derives); costMode '' = keep, else switch Auto/Manual.
  totalCost: string
  averageCost: string
  costMode: CostMode
  price: string
  marketValue: string
  note: string
  tradeSide: '' | 'Buy' | 'Sell'
  tradeQty: string
  tradePrice: string
  tradeFee: string
  // Cash account the trade settles against ('' = none)
  cashAssetId: string
  // Manual lot choice for a sale (lotKey -> quantity). Empty = FIFO.
  picks: Record<string, string>
}

export const emptyEdit = (): RowEdit => ({
  quantity: '', totalCost: '', averageCost: '', costMode: '', price: '', marketValue: '', note: '',
  tradeSide: '', tradeQty: '', tradePrice: '', tradeFee: '', cashAssetId: '', picks: {}
})

export function parseNum(s: string): number | null {
  const t = s.replace(/,/g, '').trim()
  if (t === '') return null
  const n = Number(t)
  return Number.isFinite(n) ? n : null
}

export const isDirty = (e: RowEdit | undefined) =>
  !!e && (e.quantity.trim() !== '' || e.totalCost.trim() !== '' || e.averageCost.trim() !== '' || e.costMode !== '' || e.price.trim() !== '' || e.marketValue.trim() !== '' || e.note.trim() !== '' || (e.tradeSide !== '' && e.tradeQty.trim() !== ''))

export interface TradePreview {
  quantity: number
  totalCost: number
  averageCost: number
  price: number
  realized: number | null
  error: string | null
  // Lots the sale would consume (FIFO unless picked), by lotKey. Empty for a Buy.
  allocations: { key: string, qty: number }[]
  manual: boolean
}

export type TradeDraft = Pick<RowEdit, 'tradeSide' | 'tradeQty' | 'tradePrice' | 'tradeFee' | 'cashAssetId' | 'picks' | 'price'>

const sum = (xs: number[]) => xs.reduce((a, b) => a + b, 0)

// Mirrors the server's lot maths (FIFO unless lots were picked). Null when no trade is typed.
export function tradePreview(row: GridRow, e: TradeDraft | undefined): TradePreview | null {
  if (!e || !e.tradeSide) return null
  const qty = parseNum(e.tradeQty)
  const price = parseNum(e.tradePrice) ?? parseNum(e.price)
  if (!qty || qty <= 0 || !price || price <= 0) return null
  const fee = parseNum(e.tradeFee) ?? 0
  const lots = lotsByAsset[row.assetId]?.lots.filter(l => l.remaining > 0)
  const held = lots ? sum(lots.map(l => l.remaining)) : row.quantity ?? 0
  const cost = lots ? sum(lots.map(l => l.remaining * l.unitCost)) : row.totalCost ?? 0
  // Server builds on the latest effective total (keeps a manual adjustment); lots only decide which units are consumed.
  const base = row.quantity && row.quantity > 0 && row.totalCost != null ? row.totalCost : cost

  if (e.tradeSide === 'Buy') {
    const q = held + qty
    const total = base + qty * price + fee
    return { quantity: q, totalCost: total, averageCost: total / q, price, realized: null, error: null, allocations: [], manual: false }
  }
  if (qty > held) return { quantity: held, totalCost: cost, averageCost: held ? cost / held : 0, price, realized: null, error: 'over', allocations: [], manual: false }

  let consumed = 0
  const allocations: { key: string, qty: number }[] = []
  const picked = lots ? lots.map(l => ({ l, q: parseNum(e.picks[lotKey(l)] ?? '') ?? 0 })).filter(x => x.q > 0) : []
  if (picked.length) {
    const total = sum(picked.map(x => x.q))
    if (total !== qty || picked.some(x => x.q > x.l.remaining)) {
      return { quantity: held, totalCost: cost, averageCost: held ? cost / held : 0, price, realized: null, error: 'picks', allocations: [], manual: true }
    }
    consumed = sum(picked.map(x => x.q * x.l.unitCost))
    for (const x of picked) allocations.push({ key: lotKey(x.l), qty: x.q })
  } else if (lots) {
    let need = qty
    for (const l of lots) {
      if (need <= 0) break
      const take = Math.min(need, l.remaining)
      consumed += take * l.unitCost
      allocations.push({ key: lotKey(l), qty: take })
      need -= take
    }
  } else {
    consumed = qty * (held ? cost / held : 0)
  }
  const left = held - qty
  const leftCost = base - consumed
  return {
    quantity: left, totalCost: left > 0 ? leftCost : 0, averageCost: left > 0 ? leftCost / left : 0, price,
    realized: qty * price - fee - consumed, error: null, allocations, manual: picked.length > 0
  }
}

// Live preview of the value a row will have after saving (mirrors the server's rule).
export function previewValue(row: GridRow, e: RowEdit | undefined): number | null {
  if (!e) return row.marketValue
  const mv = parseNum(e.marketValue)
  if (mv != null) return mv
  const tp = tradePreview(row, e)
  if (tp && !tp.error) return tp.quantity * tp.price
  const q = parseNum(e.quantity) ?? row.quantity
  const p = parseNum(e.price) ?? row.price
  if (q != null && p != null) return q * p
  return row.marketValue
}

// Cost basis of a row after saving (mirrors the server): a typed total wins; a quantity-only edit keeps the
// per-unit cost, so the total scales; otherwise the row's stored total. Null when unknown.
export function costOf(row: GridRow, e: RowEdit | undefined): number | null {
  const tp = tradePreview(row, e)
  if (tp && !tp.error) return tp.totalCost
  const typed = e ? parseNum(e.totalCost) : null
  if (typed != null) return typed
  const q = e ? parseNum(e.quantity) : null
  const avg = e ? parseNum(e.averageCost) : null
  if (avg != null) { const qq = q ?? row.quantity; if (qq) return avg * qq }
  // Auto = the system value, Manual = the remembered user value; either scales with a quantity-only edit.
  const base = costModeOf(row, e) === 'manual' ? (row.manualTotalCost ?? row.totalCost) : (row.calcTotalCost ?? row.totalCost)
  if (q != null && base != null && row.quantity) return base * q / row.quantity
  return base
}

export function useUpdateEntry() {
  const api = useApi()
  return {
    loadGrid: (includeInactive = false) => api.get<GridRow[]>('/api/update-entry', { includeInactive }),
    save: (date: string, rows: {
      assetId: string, quantity: number | null, totalCost: number | null, averageCost?: number | null, costMode?: string | null,
      price: number | null, marketValue: number | null, note: string | null,
      tradeSide?: string | null, tradeQuantity?: number | null, tradePrice?: number | null, tradeFee?: number | null,
      lotAllocations?: { lotTxnId: string | null, quantity: number }[] | null, cashAssetId?: string | null
    }[]) =>
      api.post<SaveResponse>('/api/update-entry', { date, rows }),
    // Best effort: pulls Yahoo prices for the saved assets' tickers into price_history.
    syncPrices: (assetIds: string[]) => api.post<{ symbol: string, added: number, error: string | null }[]>('/api/price-history/sync', { assetIds }),
    suggestPrices: (date: string) => api.get<SuggestedPrice[]>('/api/price-history/suggest', { date }),
    loadLots: (assetId: string) => api.get<LotsResponse>(`/api/assets/${assetId}/lots`),
    loadHistory: (assetId: string) => api.get<HistoryEntry[]>(`/api/assets/${assetId}/history`),
    deleteEntry: (transactionId: string) => api.del<{ laterEntries: number }>(`/api/transactions/${transactionId}`)
  }
}
