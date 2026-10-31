<script setup lang="ts">
import type { AssetDto, PortfolioDto } from '../composables/usePortfolios'

const { portfolios, assets, loading, load, removePortfolio, removeAsset } = usePortfolios()
const { t } = useI18n()
const toast = useToast()

const pModal = reactive({ open: false, item: null as PortfolioDto | null })
const aModal = reactive({ open: false, portfolioId: '', item: null as AssetDto | null })
const confirm = reactive({ open: false, kind: 'portfolio' as 'portfolio' | 'asset', id: '', label: '' })

onMounted(load)

const assetsOf = (pid: string) => assets.value.filter(a => a.portfolioId === pid)

function openPortfolio(item: PortfolioDto | null) {
  pModal.item = item
  pModal.open = true
}
function openAsset(portfolioId: string, item: AssetDto | null) {
  Object.assign(aModal, { portfolioId, item, open: true })
}
function askDelete(kind: 'portfolio' | 'asset', id: string, label: string) {
  Object.assign(confirm, { open: true, kind, id, label })
}
async function doDelete() {
  try {
    if (confirm.kind === 'portfolio') await removePortfolio(confirm.id)
    else await removeAsset(confirm.id)
    toast.add({ title: t('portfolios.deleted'), color: 'success' })
    confirm.open = false
    await load()
  } catch (e) {
    toast.add({ title: (e as Error).message, color: 'error' })
  }
}
</script>

<template>
  <div class="space-y-4">
    <div class="flex items-center justify-between">
      <div>
        <h1 class="text-xl font-semibold">
          {{ t('portfolios.title') }}
        </h1>
        <p class="text-sm text-muted">
          {{ t('portfolios.subtitle') }}
        </p>
      </div>
      <UButton icon="i-lucide-plus" @click="openPortfolio(null)">
        {{ t('portfolios.addAccount') }}
      </UButton>
    </div>

    <UCard v-if="!loading && !portfolios.length" class="text-center">
      <p class="py-6 text-muted">
        {{ t('portfolios.empty') }}
      </p>
    </UCard>

    <UCard v-for="p in portfolios" :key="p.id">
      <template #header>
        <div class="flex items-center gap-2">
          <h2 class="font-medium">
            {{ p.name }}
          </h2>
          <UBadge color="neutral" variant="subtle">
            {{ portfolioTypeLabel(p.type) }}
          </UBadge>
          <div class="ml-auto flex gap-1">
            <UButton icon="i-lucide-plus" size="sm" variant="soft" @click="openAsset(p.id, null)">
              {{ t('portfolios.asset') }}
            </UButton>
            <UButton icon="i-lucide-pencil" size="sm" color="neutral" variant="ghost" :aria-label="t('portfolios.editAccount')" @click="openPortfolio(p)" />
            <UButton icon="i-lucide-trash-2" size="sm" color="error" variant="ghost" :aria-label="t('portfolios.deleteAccount')" @click="askDelete('portfolio', p.id, p.name)" />
          </div>
        </div>
      </template>

      <p v-if="!assetsOf(p.id).length" class="text-sm text-muted">
        {{ t('portfolios.noAssets') }}
      </p>
      <ul class="divide-y divide-default">
        <li v-for="a in assetsOf(p.id)" :key="a.id" class="flex items-center gap-2 py-2">
          <span :class="{ 'text-muted line-through': !a.isActive }">{{ a.name }}</span>
          <UBadge color="neutral" variant="outline" size="sm">
            {{ categoryLabel(a.category) }}
          </UBadge>
          <div class="ml-auto flex gap-1">
            <UButton icon="i-lucide-pencil" size="xs" color="neutral" variant="ghost" :aria-label="t('common.edit')" @click="openAsset(p.id, a)" />
            <UButton icon="i-lucide-trash-2" size="xs" color="error" variant="ghost" :aria-label="t('common.delete')" @click="askDelete('asset', a.id, a.name)" />
          </div>
        </li>
      </ul>
    </UCard>

    <PortfolioModal v-model:open="pModal.open" :portfolio="pModal.item" @saved="load" />
    <AssetModal v-model:open="aModal.open" :portfolio-id="aModal.portfolioId" :asset="aModal.item" @saved="load" />

    <UModal v-model:open="confirm.open" :title="t('portfolios.confirmTitle')">
      <template #body>
        <p>
          <i18n-t keypath="portfolios.confirmBody" tag="span">
            <template #label>
              <strong>{{ confirm.label }}</strong>
            </template>
            <template #history>
              <strong>{{ t('portfolios.confirmHistory') }}</strong>
            </template>
          </i18n-t>
        </p>
        <p class="mt-2 text-sm text-muted">
          {{ t('portfolios.confirmHint') }}
        </p>
      </template>
      <template #footer>
        <UButton color="neutral" variant="ghost" @click="confirm.open = false">
          {{ t('common.cancel') }}
        </UButton>
        <UButton color="error" @click="doDelete">
          {{ t('portfolios.deleteForever') }}
        </UButton>
      </template>
    </UModal>
  </div>
</template>
