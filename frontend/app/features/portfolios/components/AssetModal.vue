<script setup lang="ts">
import type { AssetDto } from '../composables/usePortfolios'

const props = defineProps<{ portfolioId: string, asset?: AssetDto | null }>()
const open = defineModel<boolean>('open', { default: false })
const emit = defineEmits<{ saved: [] }>()

const { saveAsset } = usePortfolios()
const api = useApi()
const { t } = useI18n()
const toast = useToast()

const blank = () => ({ name: '', ticker: '', category: 'Deposit', unit: 'THB', yieldRatePct: undefined as number | undefined, isActive: true })
const form = reactive(blank())
const busy = ref(false)
const error = ref('')
const editing = computed(() => !!props.asset)

const unitItems = computed(() => [
  { value: 'THB', label: t('assetModal.unitThb') },
  { value: 'Share', label: t('assetModal.unitShare') },
  { value: 'Gram', label: t('assetModal.unitGram') },
  { value: 'Coin', label: t('assetModal.unitCoin') }
])

watch(open, (v) => {
  if (!v) return
  error.value = ''
  const a = props.asset
  Object.assign(form, a
    ? { name: a.name, ticker: a.ticker ?? '', category: a.category, unit: a.unit, yieldRatePct: a.yieldRatePct ?? undefined, isActive: a.isActive }
    : blank())
})

async function submit() {
  error.value = ''
  busy.value = true
  try {
    const saved = await saveAsset(props.asset?.id ?? null, {
      portfolioId: props.portfolioId,
      name: form.name,
      ticker: form.ticker || null,
      category: form.category,
      unit: form.unit,
      yieldRatePct: form.yieldRatePct ?? null,
      isActive: form.isActive
    })
    // Best effort: pull Yahoo prices for a new/changed ticker so suggestions exist at the next update.
    if (form.ticker.trim() && saved?.id) api.post('/api/price-history/sync', { assetIds: [saved.id] }).catch(() => {})
    toast.add({ title: t('common.saved'), color: 'success' })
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
  <UModal v-model:open="open" :title="editing ? t('assetModal.edit') : t('assetModal.add')">
    <template #body>
      <form id="asset-form" class="space-y-4" @submit.prevent="submit">
        <UFormField :label="t('assetModal.name')" required>
          <UInput v-model="form.name" class="w-full" autofocus />
        </UFormField>
        <UFormField :label="t('assetModal.category')">
          <USelect v-model="form.category" :items="categoryItems()" class="w-full" />
        </UFormField>
        <UFormField :label="t('assetModal.ticker')" :hint="t('assetModal.tickerHint')">
          <UInput v-model="form.ticker" placeholder="PTT.BK" class="w-full" autocapitalize="characters" />
        </UFormField>
        <UFormField :label="t('assetModal.unit')" :hint="t('assetModal.unitHint')">
          <USelect v-model="form.unit" :items="unitItems" class="w-full" />
        </UFormField>
        <UFormField :label="t('assetModal.yield')" :hint="t('assetModal.yieldHint')">
          <UInput v-model.number="form.yieldRatePct" type="number" step="0.01" class="w-full" />
        </UFormField>
        <UCheckbox v-if="editing" v-model="form.isActive" :label="t('assetModal.active')" />
        <UAlert v-if="error" color="error" variant="subtle" :title="error" />
      </form>
    </template>
    <template #footer>
      <UButton color="neutral" variant="ghost" @click="open = false">
        {{ t('common.cancel') }}
      </UButton>
      <UButton type="submit" form="asset-form" :loading="busy" :disabled="!form.name.trim()">
        {{ t('common.save') }}
      </UButton>
    </template>
  </UModal>
</template>
