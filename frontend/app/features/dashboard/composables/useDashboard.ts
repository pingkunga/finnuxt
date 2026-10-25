export interface Summary {
  netWorth: number
  asOf: string | null
  changeAmount: number | null
  changePct: number | null
  unrealizedGain: number | null
  projectedAnnualIncome: number | null
  staleAssets: number
  assetCount: number
}
export interface AllocationSlice { category: string, value: number, pct: number }
export interface HistoryPoint { date: string, netWorth: number }
export interface Mover { assetId: string, name: string, change: number, changePct: number | null }

export function useDashboard() {
  const api = useApi()
  async function load() {
    const [summary, allocation, history, movers] = await Promise.all([
      api.get<Summary>('/api/dashboard/summary'),
      api.get<AllocationSlice[]>('/api/dashboard/allocation'),
      api.get<HistoryPoint[]>('/api/dashboard/history'),
      api.get<Mover[]>('/api/dashboard/top-movers')
    ])
    return { summary, allocation, history, movers }
  }
  return { load }
}
