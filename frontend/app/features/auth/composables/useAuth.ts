import type { AuthPayload } from '~/shared/composables/useSession'

export function useAuth() {
  const api = useApi()
  const session = useSession()

  async function login(email: string, password: string) {
    session.set(await api.post<AuthPayload>('/api/auth/login', { email, password }))
    await navigateTo('/')
  }

  async function register(email: string, password: string, displayName: string) {
    session.set(await api.post<AuthPayload>('/api/auth/register', { email, password, displayName }))
    await navigateTo('/')
  }

  async function logout() {
    session.clear()
    await navigateTo('/login')
  }

  return { login, register, logout }
}
