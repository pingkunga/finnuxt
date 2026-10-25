<script setup lang="ts">
useHead({
  htmlAttrs: { lang: 'th' },
  link: [
    { rel: 'preconnect', href: 'https://fonts.googleapis.com' },
    { rel: 'stylesheet', href: 'https://fonts.googleapis.com/css2?family=Noto+Sans+Thai:wght@400;500;600;700&display=swap' }
  ]
})
useSeoMeta({ title: 'Portfolio Tracker', description: 'จดยอดเงินรายเดือนในตารางเดียว แล้วดู Net Worth' })
</script>

<template>
  <UApp>
    <NuxtLayout>
      <NuxtPage />
    </NuxtLayout>
  </UApp>
</template>
