export interface PortfolioDto {
  id: string
  name: string
  type: string
  sortOrder: number
  isActive: boolean
  assetCount: number
}

export interface AssetDto {
  id: string
  portfolioId: string
  name: string
  ticker: string | null
  category: string
  unit: string
  yieldRatePct: number | null
  maturityDate: string | null
  notes: string | null
  isActive: boolean
}

export function usePortfolios() {
  const api = useApi()
  const portfolios = useState<PortfolioDto[]>('portfolios', () => [])
  const assets = useState<AssetDto[]>('assets', () => [])
  const loading = ref(false)

  async function load() {
    loading.value = true
    try {
      const [p, a] = await Promise.all([
        api.get<PortfolioDto[]>('/api/portfolios'),
        api.get<AssetDto[]>('/api/assets')
      ])
      portfolios.value = p
      assets.value = a
    } finally {
      loading.value = false
    }
  }

  const savePortfolio = (id: string | null, body: { name: string, type: string, isActive?: boolean }) =>
    id ? api.put<PortfolioDto>(`/api/portfolios/${id}`, body) : api.post<PortfolioDto>('/api/portfolios', body)

  const saveAsset = (id: string | null, body: Partial<AssetDto> & { portfolioId: string, name: string, category: string }) =>
    id ? api.put<AssetDto>(`/api/assets/${id}`, body) : api.post<AssetDto>('/api/assets', body)

  const removePortfolio = (id: string) => api.del(`/api/portfolios/${id}`)
  const removeAsset = (id: string) => api.del(`/api/assets/${id}`)

  return { portfolios, assets, loading, load, savePortfolio, saveAsset, removePortfolio, removeAsset }
}
