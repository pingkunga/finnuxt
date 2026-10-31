import type { AuthPayload } from './useSession'

interface ApiOptions {
  method?: 'GET' | 'POST' | 'PUT' | 'DELETE'
  body?: unknown
  query?: Record<string, string | number | boolean | undefined>
}

export class ApiError extends Error {
  constructor(public status: number, message: string) {
    super(message)
  }
}

let refreshing: Promise<boolean> | null = null

export function useApi() {
  const base = useRuntimeConfig().public.apiBase as string
  const session = useSession()
  const { t } = useI18n()

  async function raw<T>(path: string, o: ApiOptions, token: string | null): Promise<T> {
    return await $fetch<T>(path, {
      baseURL: base,
      method: o.method ?? 'GET',
      body: o.body as Record<string, unknown> | undefined,
      query: o.query,
      headers: token ? { Authorization: `Bearer ${token}` } : undefined
    })
  }

  // Single in-flight refresh so parallel 401s don't rotate the token twice.
  function refresh(): Promise<boolean> {
    refreshing ??= (async () => {
      if (!session.refreshToken.value) return false
      try {
        const p = await raw<AuthPayload>('/api/auth/refresh', { method: 'POST', body: { refreshToken: session.refreshToken.value } }, null)
        session.set(p)
        return true
      } catch {
        return false
      } finally {
        setTimeout(() => (refreshing = null), 0)
      }
    })()
    return refreshing
  }

  async function request<T>(path: string, o: ApiOptions = {}): Promise<T> {
    try {
      return await raw<T>(path, o, session.accessToken.value)
    } catch (e: unknown) {
      let err = toApiError(e, t)
      if (err.status === 401 && session.refreshToken.value && !path.startsWith('/api/auth/')) {
        if (await refresh()) {
          try {
            return await raw<T>(path, o, session.accessToken.value)
          } catch (e2) {
            err = toApiError(e2, t)
          }
        }
        if (err.status === 401) {
          session.clear()
          await navigateTo('/login')
        }
      }
      throw err
    }
  }

  return {
    get: <T>(path: string, query?: ApiOptions['query']) => request<T>(path, { query }),
    post: <T>(path: string, body?: unknown) => request<T>(path, { method: 'POST', body }),
    put: <T>(path: string, body?: unknown) => request<T>(path, { method: 'PUT', body }),
    del: <T>(path: string) => request<T>(path, { method: 'DELETE' })
  }
}

function toApiError(e: unknown, t: (key: string) => string): ApiError {
  const x = e as { statusCode?: number, status?: number, data?: { detail?: string, title?: string }, message?: string }
  const status = x.statusCode ?? x.status ?? 0
  const message = x.data?.detail ?? (status === 0 ? t('common.errors.network') : (x.data?.title ?? x.message ?? t('common.errors.generic')))
  return new ApiError(status, message)
}
