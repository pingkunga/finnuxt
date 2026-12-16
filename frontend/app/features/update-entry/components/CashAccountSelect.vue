<script setup lang="ts">
import type { GridRow } from '../composables/useUpdateEntry'

// Picks the cash/deposit account a trade is paid from (Buy) or settled into (Sell). '' = do not touch any account.
const props = defineProps<{ modelValue: string, cashRows: GridRow[] }>()
const emit = defineEmits<{ 'update:modelValue': [value: string] }>()
const { t } = useI18n()

const NONE = 'none'
const items = computed(() => [
  { label: t('update.cashNone'), value: NONE },
  ...props.cashRows.map(r => ({
    label: `${r.portfolioName} · ${r.assetName} (${formatBaht(r.marketValue)})`,
    value: r.assetId
  }))
])
const selected = computed({
  get: () => props.modelValue || NONE,
  set: (v: string) => emit('update:modelValue', v === NONE ? '' : v)
})
</script>

<template>
  <UFormField :label="t('update.cashAccount')" :help="t('update.cashHelp')">
    <USelect v-model="selected" :items="items" value-key="value" class="w-full" />
  </UFormField>
</template>
