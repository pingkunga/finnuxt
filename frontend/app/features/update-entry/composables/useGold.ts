export const GRAMS_PER_BAHT = 15.244

export interface GoldPurchase {
  id: string
  assetId: string
  transactionId: string
  date: string
  amountPaid: number
  pricePerBaht: number
  grams: number
  externalRef: string | null
  note: string | null
  cashAssetId?: string | null
  warnings?: string[] | null
}

export interface GoldSummary {
  totalPaid: number
  totalGrams: number
  avgPricePerBaht: number | null
  marketPricePerBaht: number | null
  marketValue: number | null
  gain: number | null
  gainPct: number | null
  count: number
}

export interface GoldPurchaseBody {
  assetId: string
  date: string
  amountPaid: number
  pricePerBaht: number
  externalRef?: string
  note?: string
  cashAssetId?: string | null
}

// Same formula as backend GoldWeight.GramsFor (4 dp, half away from zero).
export const gramsFor = (amount: number, pricePerBaht: number) =>
  pricePerBaht > 0 ? Math.round(amount / pricePerBaht * GRAMS_PER_BAHT * 1e4) / 1e4 : 0

// Position.Price is stored per gram; the user thinks in price per baht-weight.
export const pricePerGram = (pricePerBaht: number) => Math.round(pricePerBaht / GRAMS_PER_BAHT * 1e6) / 1e6

export function useGold() {
  const api = useApi()
  const query = (assetId?: string) => (assetId ? { assetId } : undefined)

  return {
    loadPurchases: (assetId?: string) => api.get<GoldPurchase[]>('/api/gold/purchases', query(assetId)),
    loadSummary: (assetId?: string) => api.get<GoldSummary>('/api/gold/summary', query(assetId)),
    addPurchase: (body: GoldPurchaseBody) => api.post<GoldPurchase>('/api/gold/purchases', body),
    updatePurchase: (id: string, body: GoldPurchaseBody) => api.put<GoldPurchase>(`/api/gold/purchases/${id}`, body),
    deletePurchase: (id: string) => api.del(`/api/gold/purchases/${id}`)
  }
}
