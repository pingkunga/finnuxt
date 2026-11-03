export interface Summary {
  netWorth: number
  asOf: string | null
  changeAmount: number | null
  changePct: number | null
  unrealizedGain: number | null
  projectedAnnualIncome: number | null
  staleAssets: number
  assetCount: number
  costBasis: number | null
  unrealizedGainPct: number | null
}
export interface AllocationSlice { category: string, value: number, pct: number, cost: number }
export interface PortfolioSlice {
  portfolioId: string
  name: string
  total: number
  pct: number
  categories: { category: string, value: number }[]
  cost: number | null
  gain: number | null
  gainPct: number | null
  chartCost: number
}
export interface HistoryPoint { date: string, netWorth: number, costBasis: number }
export interface Mover { assetId: string, name: string, change: number, changePct: number | null }

export function useDashboard() {
  const api = useApi()
  async function load() {
    const [summary, allocation, history, movers, byPortfolio] = await Promise.all([
      api.get<Summary>('/api/dashboard/summary'),
      api.get<AllocationSlice[]>('/api/dashboard/allocation'),
      api.get<HistoryPoint[]>('/api/dashboard/history'),
      api.get<Mover[]>('/api/dashboard/top-movers'),
      api.get<PortfolioSlice[]>('/api/dashboard/by-portfolio')
    ])
    return { summary, allocation, history, movers, byPortfolio }
  }
  return { load }
}
