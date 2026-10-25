<script setup lang="ts">
import type { AssetDto } from '../composables/usePortfolios'

const props = defineProps<{ portfolioId: string, asset?: AssetDto | null }>()
const open = defineModel<boolean>('open', { default: false })
const emit = defineEmits<{ saved: [] }>()

const { saveAsset } = usePortfolios()
const toast = useToast()

const blank = () => ({ name: '', ticker: '', category: 'Deposit', unit: 'THB', yieldRatePct: undefined as number | undefined, isActive: true })
const form = reactive(blank())
const busy = ref(false)
const error = ref('')
const editing = computed(() => !!props.asset)

const unitItems = [
  { value: 'THB', label: 'บาท (กรอกมูลค่าตรงๆ)' },
  { value: 'Share', label: 'หุ้น/หน่วย' },
  { value: 'Gram', label: 'กรัม (ทอง)' },
  { value: 'Coin', label: 'เหรียญ' }
]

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
    await saveAsset(props.asset?.id ?? null, {
      portfolioId: props.portfolioId,
      name: form.name,
      ticker: form.ticker || null,
      category: form.category,
      unit: form.unit,
      yieldRatePct: form.yieldRatePct ?? null,
      isActive: form.isActive
    })
    toast.add({ title: 'บันทึกแล้ว', color: 'success' })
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
  <UModal v-model:open="open" :title="editing ? 'แก้ไขสินทรัพย์' : 'เพิ่มสินทรัพย์'">
    <template #body>
      <form id="asset-form" class="space-y-4" @submit.prevent="submit">
        <UFormField label="ชื่อสินทรัพย์" required>
          <UInput v-model="form.name" class="w-full" autofocus />
        </UFormField>
        <UFormField label="ประเภท">
          <USelect v-model="form.category" :items="categoryItems" class="w-full" />
        </UFormField>
        <UFormField label="วิธีนับ" hint="เงินฝาก/เงินสด เลือก 'บาท'">
          <USelect v-model="form.unit" :items="unitItems" class="w-full" />
        </UFormField>
        <UFormField label="ผลตอบแทนที่คาด (% ต่อปี)" hint="ไม่บังคับ ใช้ประมาณรายได้ต่อปี">
          <UInput v-model.number="form.yieldRatePct" type="number" step="0.01" class="w-full" />
        </UFormField>
        <UCheckbox v-if="editing" v-model="form.isActive" label="ใช้งานอยู่ (ปิดไว้ = เก็บเข้ากรุ ไม่นับใน Net Worth)" />
        <UAlert v-if="error" color="error" variant="subtle" :title="error" />
      </form>
    </template>
    <template #footer>
      <UButton color="neutral" variant="ghost" @click="open = false">
        ยกเลิก
      </UButton>
      <UButton type="submit" form="asset-form" :loading="busy" :disabled="!form.name.trim()">
        บันทึก
      </UButton>
    </template>
  </UModal>
</template>
