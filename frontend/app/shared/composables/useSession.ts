export interface SessionUser {
  id: string
  email: string
  displayName: string
}

export interface AuthPayload {
  accessToken: string
  refreshToken: string
  user: SessionUser
}

const STORAGE_KEY = 'pt.session'

// Token store shared by every slice. Kept in shared/ so `useApi` never has to
// import from the auth feature (features may only depend on shared/).
export function useSession() {
  const accessToken = useState<string | null>('session.access', () => null)
  const refreshToken = useState<string | null>('session.refresh', () => null)
  const user = useState<SessionUser | null>('session.user', () => null)
  const hydrated = useState('session.hydrated', () => false)

  function hydrate() {
    if (hydrated.value || !import.meta.client) return
    hydrated.value = true
    try {
      const raw = localStorage.getItem(STORAGE_KEY)
      if (!raw) return
      const s = JSON.parse(raw)
      accessToken.value = s.accessToken
      refreshToken.value = s.refreshToken
      user.value = s.user
    } catch { /* corrupt or blocked storage: start logged out */ }
  }

  function set(p: AuthPayload) {
    accessToken.value = p.accessToken
    refreshToken.value = p.refreshToken
    user.value = p.user
    try {
      localStorage.setItem(STORAGE_KEY, JSON.stringify(p))
    } catch { /* storage blocked: session lives for this tab only */ }
  }

  function clear() {
    accessToken.value = null
    refreshToken.value = null
    user.value = null
    try {
      localStorage.removeItem(STORAGE_KEY)
    } catch { /* ignore */ }
  }

  hydrate()
  return { accessToken, refreshToken, user, set, clear, isLoggedIn: computed(() => !!accessToken.value) }
}
