<script setup lang="ts">
const route = useRoute()
const { user } = useSession()
const { logout } = useAuth()

const links = computed(() => [
  { label: 'ภาพรวม', icon: 'i-lucide-layout-dashboard', to: '/' },
  { label: 'อัปเดตยอด', icon: 'i-lucide-table', to: '/update' },
  { label: 'บัญชี', icon: 'i-lucide-landmark', to: '/portfolios' },
  { label: 'นำเข้าข้อมูล', icon: 'i-lucide-upload', to: '/import' }
].map(l => ({ ...l, active: l.to === '/' ? route.path === '/' : route.path.startsWith(l.to) })))
</script>

<template>
  <div class="min-h-screen bg-default">
    <header class="sticky top-0 z-20 border-b border-default bg-default/90 backdrop-blur">
      <div class="mx-auto flex max-w-6xl items-center gap-3 px-4 py-2">
        <NuxtLink to="/" class="font-semibold text-primary whitespace-nowrap">
          Portfolio Tracker
        </NuxtLink>
        <UNavigationMenu :items="links" class="hidden flex-1 sm:flex" />
        <div class="ml-auto flex items-center gap-2">
          <span class="hidden text-sm text-muted md:inline">{{ user?.displayName }}</span>
          <UColorModeButton />
          <UButton icon="i-lucide-log-out" color="neutral" variant="ghost" aria-label="ออกจากระบบ" @click="logout" />
        </div>
      </div>
    </header>

    <main class="mx-auto max-w-6xl px-4 py-6 pb-24 sm:pb-6">
      <slot />
    </main>

    <!-- Mobile: bottom tab bar -->
    <nav class="fixed inset-x-0 bottom-0 z-20 grid grid-cols-4 border-t border-default bg-default sm:hidden">
      <NuxtLink
        v-for="l in links"
        :key="l.to"
        :to="l.to"
        class="flex flex-col items-center gap-0.5 py-2 text-xs"
        :class="l.active ? 'text-primary' : 'text-muted'"
      >
        <UIcon :name="l.icon" class="size-5" />
        {{ l.label }}
      </NuxtLink>
    </nav>
  </div>
</template>
