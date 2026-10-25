const baht = new Intl.NumberFormat('th-TH', { maximumFractionDigits: 0 })
const num = new Intl.NumberFormat('th-TH', { maximumFractionDigits: 4 })

export const formatBaht = (v: number | null | undefined) => v == null ? '–' : `฿${baht.format(v)}`
export const formatNumber = (v: number | null | undefined) => v == null ? '–' : num.format(v)

export function formatSigned(v: number | null | undefined, suffix = '') {
  if (v == null) return '–'
  return `${v > 0 ? '+' : ''}${baht.format(v)}${suffix}`
}

export const formatDate = (iso: string | null | undefined) =>
  iso ? new Date(`${iso}T00:00:00`).toLocaleDateString('th-TH', { day: 'numeric', month: 'short', year: '2-digit' }) : '–'

export const todayIso = () => {
  const d = new Date()
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`
}

export function relativeDays(days: number | null | undefined) {
  if (days == null) return 'ยังไม่เคยจด'
  if (days <= 0) return 'วันนี้'
  if (days < 31) return `${days} วันก่อน`
  return `${Math.round(days / 30)} เดือนก่อน`
}

export const gainColor = (v: number | null | undefined) =>
  v == null || v === 0 ? 'text-muted' : v > 0 ? 'text-success' : 'text-error'

// Plain-language labels (PRD §1.1): no finance jargon in the main flow.
export const CATEGORY_LABELS: Record<string, string> = {
  StockPort: 'พอร์ตหุ้น', MutualFund: 'กองทุนรวม', RMF: 'RMF', LTF_SSF: 'LTF/SSF',
  FixedIncome: 'ตราสารหนี้', Deposit: 'เงินฝาก', Crypto: 'คริปโต', GoldSaving: 'ออมทอง',
  Lottery: 'สลาก', CashOnHand: 'เงินสด', P2PLending: 'P2P', PortCash: 'เงินสดในพอร์ต'
}
export const PORTFOLIO_TYPE_LABELS: Record<string, string> = {
  Broker: 'โบรกเกอร์', Bank: 'ธนาคาร', AssetMgmt: 'บลจ.', CryptoExchange: 'Exchange คริปโต',
  P2P: 'P2P', GoldShop: 'ร้านทอง', Other: 'อื่นๆ'
}
export const categoryItems = Object.entries(CATEGORY_LABELS).map(([value, label]) => ({ value, label }))
export const portfolioTypeItems = Object.entries(PORTFOLIO_TYPE_LABELS).map(([value, label]) => ({ value, label }))
