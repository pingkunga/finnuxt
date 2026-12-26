export interface RiskAsset {
  ticker: string
  weightPct: number
  riskContributionPct: number
  equalWeightRiskContributionPct: number
  annVolPct: number
  ercWeightPct: number
}
export interface RiskSummary { annVolPct: number, maxDrawdownPct: number, varPct: number, esPct: number, effectiveBets: number }
export interface EngineSummary {
  name: string
  available: boolean
  annVolPct: number | null
  varPct: number | null
  esPct: number | null
  effectiveBets: number | null
  message: string | null
}
export interface EnginePair { a: string, b: string, maxAbsDiffRiskContributionPct: number, maxAbsDiffErcWeightPct: number }
export interface RiskResponse {
  from: string | null
  to: string | null
  weightsAsOf: string | null
  dataLimit: string | null
  days: number
  engine: string
  alpha: number
  assets: RiskAsset[]
  excluded: { ticker: string, reason: string }[]
  holdings: RiskSummary | null
  equalWeight: RiskSummary | null
  drawdown: { date: string, holdingsPct: number, equalWeightPct: number }[]
  years: { year: number, returnPct: number, days: number }[]
  engines: EngineSummary[]
  universe: string[]
  defaultCutoff: string | null
  pairs: EnginePair[]
}
export interface RiskParams { engine: string, from?: string, to?: string, weightsAsOf?: string, tickers?: string[], maxDate?: string }

export function useRisk() {
  const api = useApi()
  const load = (p: RiskParams) => api.get<RiskResponse>('/api/risk', {
    engine: p.engine,
    from: p.from || undefined,
    to: p.to || undefined,
    weightsAsOf: p.weightsAsOf || undefined,
    tickers: p.tickers?.length ? p.tickers.join(',') : undefined,
    maxDate: p.maxDate || undefined
  })
  return { load }
}
