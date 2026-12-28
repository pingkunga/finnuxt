// SPA mode — the app is entirely behind login, so SSR adds nothing.
export default defineNuxtConfig({
  modules: ['@nuxt/ui', '@nuxtjs/i18n'],
  ssr: false,

  // UI strings live in i18n/locales/*.json; no URL prefix (SPA behind login).
  i18n: {
    strategy: 'no_prefix',
    defaultLocale: 'th',
    locales: [
      { code: 'th', name: 'ไทย', language: 'th-TH', file: 'th.json' },
      { code: 'en', name: 'English', language: 'en-US', file: 'en.json' }
    ],
    detectBrowserLanguage: { useCookie: true, cookieKey: 'i18n_locale', fallbackLocale: 'th' }
  },
  devtools: { enabled: false },
  css: ['~/assets/css/main.css'],

  // Vertical slices: each feature owns its components + composables.
  // Features may import from `shared/` only, never from another feature.
  components: [
    { path: '~/features/auth/components', pathPrefix: false },
    { path: '~/features/portfolios/components', pathPrefix: false },
    { path: '~/features/update-entry/components', pathPrefix: false },
    { path: '~/features/dashboard/components', pathPrefix: false },
    { path: '~/features/risk/components', pathPrefix: false },
    { path: '~/features/research/components', pathPrefix: false },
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
