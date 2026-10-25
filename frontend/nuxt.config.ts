// SPA mode — the app is entirely behind login, so SSR adds nothing.
export default defineNuxtConfig({
  modules: ['@nuxt/ui'],
  ssr: false,
  devtools: { enabled: false },
  css: ['~/assets/css/main.css'],

  // Vertical slices: each feature owns its components + composables.
  // Features may import from `shared/` only, never from another feature.
  components: [
    { path: '~/features/auth/components', pathPrefix: false },
    { path: '~/features/portfolios/components', pathPrefix: false },
    { path: '~/features/update-entry/components', pathPrefix: false },
    { path: '~/features/dashboard/components', pathPrefix: false },
    { path: '~/features/onboarding/components', pathPrefix: false },
    { path: '~/shared/components', pathPrefix: false }
  ],
  imports: {
    dirs: [
      'features/*/composables',
      'shared/composables',
      'shared/utils'
    ]
  },

  runtimeConfig: {
    public: {
      // .NET backend base URL — override with NUXT_PUBLIC_API_BASE
      apiBase: 'http://localhost:5100'
    }
  },

  compatibilityDate: '2026-06-30'
})
