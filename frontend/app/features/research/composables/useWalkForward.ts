export interface WfSummary {
  days: number, cagrPct: number, annVolPct: number, sharpe: number, maxDrawdownPct: number,
  var95DailyPct: number, es95DailyPct: number, turnoverPerYear: number, worstCalendarYearPct: number
}
export interface WfRun {
  name: string
  kind: string
  available: boolean
  message: string | null
  summary: WfSummary | null
  years: { year: number, returnPct: number, days: number }[]
  capBreachYears: number[]
  partialYears: number[]
  trackingErrorPct: number | null
  mddLimitBreached: boolean | null
  esLimitBreached: boolean | null
  nav: { date: string, nav: number }[]
  events: string[]
}
export interface WfLimits {
  mddLimitPct: number, killDrawdownPct: number, var95DailyPct: number, es95DailyPct: number,
  calendarYearLossCapPct: number, cooldownDays: number, matchesLockedUniverse: boolean, note: string
}
export interface WfResponse {
  status: string
  message: string | null
  label: string
  from: string | null
  to: string | null
  dataLimit: string | null
  overlay: boolean
  lag: number
  bpsPerSide: number
  universe: string[]
  excluded: { ticker: string, reason: string }[]
  droppedFilledDays: string[]
  limits: WfLimits
  bestBaseline: string
  strategies: WfRun[]
  baselines: WfRun[]
  riskContribution: { strategy: string, when: string, date: string, rows: { ticker: string, weightPct: number, riskContributionPct: number }[] }[]
}
export interface WfParams { from?: string, to?: string, maxDate?: string, overlay: boolean }

export function useWalkForward() {
  const api = useApi()
  // The server takes no symbols and no engine settings: only the date window, the data cut-off and the overlay switch.
  const load = (p: WfParams) => api.get<WfResponse>('/api/research/walkforward', {
    from: p.from || undefined,
    to: p.to || undefined,
    maxDate: p.maxDate || undefined,
    overlay: p.overlay
  })
  return { load }
}
