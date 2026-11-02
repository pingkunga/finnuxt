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
  averageCost: number | null
  price: number | null
  marketValue: number | null
}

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
  averageCost: string
  price: string
  marketValue: string
  note: string
  tradeSide: '' | 'Buy' | 'Sell'
  tradeQty: string
  tradePrice: string
  tradeFee: string
  // Manual lot choice for a sale (lotKey -> quantity). Empty = FIFO.
  picks: Record<string, string>
}

export const emptyEdit = (): RowEdit => ({
  quantity: '', averageCost: '', price: '', marketValue: '', note: '',
  tradeSide: '', tradeQty: '', tradePrice: '', tradeFee: '', picks: {}
})

export function parseNum(s: string): number | null {
  const t = s.replace(/,/g, '').trim()
  if (t === '') return null
  const n = Number(t)
  return Number.isFinite(n) ? n : null
}

export const isDirty = (e: RowEdit | undefined) =>
  !!e && (e.quantity.trim() !== '' || e.averageCost.trim() !== '' || e.price.trim() !== '' || e.marketValue.trim() !== '' || e.note.trim() !== '' || (e.tradeSide !== '' && e.tradeQty.trim() !== ''))

export interface TradePreview {
  quantity: number
  averageCost: number
  price: number
  realized: number | null
  error: string | null
  // Lots the sale would consume (FIFO unless picked), by lotKey. Empty for a Buy.
  allocations: { key: string, qty: number }[]
  manual: boolean
}

export type TradeDraft = Pick<RowEdit, 'tradeSide' | 'tradeQty' | 'tradePrice' | 'tradeFee' | 'picks' | 'price'>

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
  const cost = lots ? sum(lots.map(l => l.remaining * l.unitCost)) : (row.quantity ?? 0) * (row.averageCost ?? 0)

  if (e.tradeSide === 'Buy') {
    const q = held + qty
    return { quantity: q, averageCost: (cost + qty * price + fee) / q, price, realized: null, error: null, allocations: [], manual: false }
  }
  if (qty > held) return { quantity: held, averageCost: held ? cost / held : 0, price, realized: null, error: 'over', allocations: [], manual: false }

  let consumed = 0
  const allocations: { key: string, qty: number }[] = []
  const picked = lots ? lots.map(l => ({ l, q: parseNum(e.picks[lotKey(l)] ?? '') ?? 0 })).filter(x => x.q > 0) : []
  if (picked.length) {
    const total = sum(picked.map(x => x.q))
    if (total !== qty || picked.some(x => x.q > x.l.remaining)) {
      return { quantity: held, averageCost: held ? cost / held : 0, price, realized: null, error: 'picks', allocations: [], manual: true }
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
  const leftCost = cost - consumed
  return {
    quantity: left, averageCost: left > 0 ? leftCost / left : (row.averageCost ?? 0), price,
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

// Cost basis of a row after saving: quantity x average cost, null when either is unknown.
export function costOf(row: GridRow, e: RowEdit | undefined): number | null {
  const tp = tradePreview(row, e)
  if (tp && !tp.error) return tp.quantity * tp.averageCost
  const q = (e ? parseNum(e.quantity) : null) ?? row.quantity
  const c = (e ? parseNum(e.averageCost) : null) ?? row.averageCost
  return q != null && c != null ? q * c : null
}

export function useUpdateEntry() {
  const api = useApi()
  return {
    loadGrid: (includeInactive = false) => api.get<GridRow[]>('/api/update-entry', { includeInactive }),
    save: (date: string, rows: {
      assetId: string, quantity: number | null, averageCost: number | null, price: number | null, marketValue: number | null, note: string | null,
      tradeSide?: string | null, tradeQuantity?: number | null, tradePrice?: number | null, tradeFee?: number | null,
      lotAllocations?: { lotTxnId: string | null, quantity: number }[] | null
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
