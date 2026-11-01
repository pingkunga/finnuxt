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
}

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
}

export const emptyEdit = (): RowEdit => ({ quantity: '', averageCost: '', price: '', marketValue: '', note: '' })

export function parseNum(s: string): number | null {
  const t = s.replace(/,/g, '').trim()
  if (t === '') return null
  const n = Number(t)
  return Number.isFinite(n) ? n : null
}

export const isDirty = (e: RowEdit | undefined) =>
  !!e && (e.quantity.trim() !== '' || e.averageCost.trim() !== '' || e.price.trim() !== '' || e.marketValue.trim() !== '' || e.note.trim() !== '')

// Live preview of the value a row will have after saving (mirrors the server's rule).
export function previewValue(row: GridRow, e: RowEdit | undefined): number | null {
  if (!e) return row.marketValue
  const mv = parseNum(e.marketValue)
  if (mv != null) return mv
  const q = parseNum(e.quantity) ?? row.quantity
  const p = parseNum(e.price) ?? row.price
  if (q != null && p != null) return q * p
  return row.marketValue
}

// Cost basis of a row after saving: quantity x average cost, null when either is unknown.
export function costOf(row: GridRow, e: RowEdit | undefined): number | null {
  const q = (e ? parseNum(e.quantity) : null) ?? row.quantity
  const c = (e ? parseNum(e.averageCost) : null) ?? row.averageCost
  return q != null && c != null ? q * c : null
}

export function useUpdateEntry() {
  const api = useApi()
  return {
    loadGrid: (includeInactive = false) => api.get<GridRow[]>('/api/update-entry', { includeInactive }),
    save: (date: string, rows: { assetId: string, quantity: number | null, averageCost: number | null, price: number | null, marketValue: number | null, note: string | null }[]) =>
      api.post<SaveResponse>('/api/update-entry', { date, rows }),
    // Best effort: pulls Yahoo prices for the saved assets' tickers into price_history.
    syncPrices: (assetIds: string[]) => api.post<{ symbol: string, added: number, error: string | null }[]>('/api/price-history/sync', { assetIds }),
    suggestPrices: (date: string) => api.get<SuggestedPrice[]>('/api/price-history/suggest', { date }),
    loadHistory: (assetId: string) => api.get<HistoryEntry[]>(`/api/assets/${assetId}/history`),
    deleteEntry: (transactionId: string) => api.del<{ laterEntries: number }>(`/api/transactions/${transactionId}`)
  }
}
