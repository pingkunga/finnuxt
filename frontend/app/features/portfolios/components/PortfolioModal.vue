<script setup lang="ts">
import type { PortfolioDto } from '../composables/usePortfolios'

// Guided "add account" flow: one form creates the account and, optionally,
// its first asset with sensible defaults.
const props = defineProps<{ portfolio?: PortfolioDto | null }>()
const open = defineModel<boolean>('open', { default: false })
const emit = defineEmits<{ saved: [] }>()

const { savePortfolio, saveAsset } = usePortfolios()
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
    toast.add({ title: editing.value ? 'บันทึกแล้ว' : 'เพิ่มบัญชีแล้ว', color: 'success' })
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
  <UModal v-model:open="open" :title="editing ? 'แก้ไขบัญชี' : 'เพิ่มบัญชี'" description="บัญชี = ที่ที่เก็บเงิน เช่น ธนาคาร โบรกเกอร์ กระเป๋าคริปโต">
    <template #body>
      <form id="portfolio-form" class="space-y-4" @submit.prevent="submit">
        <UFormField label="ชื่อบัญชี" required>
          <UInput v-model="form.name" placeholder="เช่น SCBS, ธนาคารกรุงไทย, Bitkub" class="w-full" autofocus />
        </UFormField>
        <UFormField label="ประเภท">
          <USelect v-model="form.type" :items="portfolioTypeItems" class="w-full" />
        </UFormField>
        <template v-if="!editing">
          <USeparator label="สินทรัพย์ชิ้นแรก (ไม่บังคับ)" />
          <UFormField label="ชื่อสินทรัพย์" hint="เช่น เงินฝากออมทรัพย์, Port หุ้น, BTC">
            <UInput v-model="form.firstAsset" class="w-full" />
          </UFormField>
          <UFormField v-if="form.firstAsset.trim()" label="ประเภทสินทรัพย์">
            <USelect v-model="form.firstCategory" :items="categoryItems" class="w-full" />
          </UFormField>
        </template>
        <UAlert v-if="error" color="error" variant="subtle" :title="error" />
      </form>
    </template>
    <template #footer>
      <UButton color="neutral" variant="ghost" @click="open = false">
        ยกเลิก
      </UButton>
      <UButton type="submit" form="portfolio-form" :loading="busy" :disabled="!form.name.trim()">
        บันทึก
      </UButton>
    </template>
  </UModal>
</template>
