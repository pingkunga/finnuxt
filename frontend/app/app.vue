<script setup lang="ts">
import { th, en } from '@nuxt/ui/locale'

const { t, locale } = useI18n()
const uiLocale = computed(() => locale.value === 'en' ? en : th)

useHead({
  htmlAttrs: { lang: locale },
  link: [
    { rel: 'preconnect', href: 'https://fonts.googleapis.com' },
    { rel: 'stylesheet', href: 'https://fonts.googleapis.com/css2?family=Noto+Sans+Thai:wght@400;500;600;700&display=swap' }
  ]
})
useSeoMeta({ title: 'Portfolio Tracker', description: () => t('app.tagline') })
</script>

<template>
  <UApp :locale="uiLocale">
    <NuxtLayout>
      <NuxtPage />
    </NuxtLayout>
  </UApp>
</template>
