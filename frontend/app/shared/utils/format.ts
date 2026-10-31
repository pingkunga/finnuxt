// Active UI locale. Read inside render/formatter calls so templates re-render on switch.
// th -> Buddhist-era years (th-TH default calendar); en -> Gregorian.
const localeTag = () => useNuxtApp().$i18n.locale.value === 'en' ? 'en-GB' : 'th-TH'
const baht = () => new Intl.NumberFormat(localeTag(), { minimumFractionDigits: 2, maximumFractionDigits: 2 })
const num = () => new Intl.NumberFormat(localeTag(), { maximumFractionDigits: 4 })

export const formatBaht = (v: number | null | undefined) => v == null ? '–' : `฿${baht().format(v)}`
export const formatNumber = (v: number | null | undefined) => v == null ? '–' : num().format(v)

export function formatSigned(v: number | null | undefined, suffix = '') {
  if (v == null) return '–'
  return `${v > 0 ? '+' : ''}${baht().format(v)}${suffix}`
}

export const formatDate = (iso: string | null | undefined) =>
  iso ? new Date(`${iso}T00:00:00`).toLocaleDateString(localeTag(), { day: 'numeric', month: 'short', year: '2-digit' }) : '–'

export const todayIso = () => {
  const d = new Date()
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`
}

export function relativeDays(days: number | null | undefined) {
  const { t } = useNuxtApp().$i18n
  if (days == null) return t('format.never')
  if (days <= 0) return t('format.today')
  if (days < 31) return t('format.daysAgo', { n: days })
  return t('format.monthsAgo', { n: Math.round(days / 30) })
}

export const gainColor = (v: number | null | undefined) =>
  v == null || v === 0 ? 'text-muted' : v > 0 ? 'text-success' : 'text-error'

// Plain-language labels (PRD §1.1): no finance jargon in the main flow.
// Backend enum keys -> i18n keys `category.*` / `portfolioType.*`; unknown keys fall back to the raw value.
const CATEGORY_KEYS = ['StockPort', 'MutualFund', 'RMF', 'LTF_SSF', 'FixedIncome', 'Deposit', 'Crypto', 'GoldSaving', 'Lottery', 'CashOnHand', 'P2PLending', 'PortCash']
const PORTFOLIO_TYPE_KEYS = ['Broker', 'Bank', 'AssetMgmt', 'CryptoExchange', 'P2P', 'GoldShop', 'Other']

const label = (prefix: string, key: string) => {
  const { t, te } = useNuxtApp().$i18n
  return te(`${prefix}.${key}`) ? t(`${prefix}.${key}`) : key
}
export const categoryLabel = (key: string) => label('category', key)
export const portfolioTypeLabel = (key: string) => label('portfolioType', key)
// Call inside a computed / render so the list follows the locale.
export const categoryItems = () => CATEGORY_KEYS.map(value => ({ value, label: categoryLabel(value) }))
export const portfolioTypeItems = () => PORTFOLIO_TYPE_KEYS.map(value => ({ value, label: portfolioTypeLabel(value) }))
