<script setup lang="ts">
import type { PortfolioDto } from '../composables/usePortfolios'

// Guided "add account" flow: one form creates the account and, optionally,
// its first asset with sensible defaults.
const props = defineProps<{ portfolio?: PortfolioDto | null }>()
const open = defineModel<boolean>('open', { default: false })
const emit = defineEmits<{ saved: [] }>()

const { savePortfolio, saveAsset } = usePortfolios()
const { t } = useI18n()
const toast = useToast()

const form = reactive({ name: '', type: 'Bank', firstAsset: '', firstCategory: 'Deposit' })
const busy = ref(false)
const error = ref('')
const editing = computed(() => !!props.portfolio)

watch(open, (v) => {
  if (!v) return
  error.value = ''
  Object.assign(form, props.portfolio
    ? { name: props.portfolio.name, type: props.portfolio.type, firstAsset: '', firstCategory: 'Deposit' }
    : { name: '', type: 'Bank', firstAsset: '', firstCategory: 'Deposit' })
})

async function submit() {
  error.value = ''
  busy.value = true
  try {
    const p = await savePortfolio(props.portfolio?.id ?? null, { name: form.name, type: form.type })
    if (!editing.value && form.firstAsset.trim()) {
      await saveAsset(null, { portfolioId: p.id, name: form.firstAsset, category: form.firstCategory })
    }
    toast.add({ title: editing.value ? t('common.saved') : t('portfolioModal.added'), color: 'success' })
    open.value = false
    emit('saved')
  } catch (e) {
    error.value = (e as Error).message
  } finally {
    busy.value = false
  }
}
</script>

<template>
  <UModal v-model:open="open" :title="editing ? t('portfolioModal.edit') : t('portfolioModal.add')" :description="t('portfolioModal.desc')">
    <template #body>
      <form id="portfolio-form" class="space-y-4" @submit.prevent="submit">
        <UFormField :label="t('portfolioModal.name')" required>
          <UInput v-model="form.name" :placeholder="t('portfolioModal.namePlaceholder')" class="w-full" autofocus />
        </UFormField>
        <UFormField :label="t('portfolioModal.type')">
          <USelect v-model="form.type" :items="portfolioTypeItems()" class="w-full" />
        </UFormField>
        <template v-if="!editing">
          <USeparator :label="t('portfolioModal.firstAsset')" />
          <UFormField :label="t('assetModal.name')" :hint="t('portfolioModal.firstAssetHint')">
            <UInput v-model="form.firstAsset" class="w-full" />
          </UFormField>
          <UFormField v-if="form.firstAsset.trim()" :label="t('portfolioModal.firstCategory')">
            <USelect v-model="form.firstCategory" :items="categoryItems()" class="w-full" />
          </UFormField>
        </template>
        <UAlert v-if="error" color="error" variant="subtle" :title="error" />
      </form>
    </template>
    <template #footer>
      <UButton color="neutral" variant="ghost" @click="open = false">
        {{ t('common.cancel') }}
      </UButton>
      <UButton type="submit" form="portfolio-form" :loading="busy" :disabled="!form.name.trim()">
        {{ t('common.save') }}
      </UButton>
    </template>
  </UModal>
</template>
