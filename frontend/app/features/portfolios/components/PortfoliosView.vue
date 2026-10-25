<script setup lang="ts">
import type { AssetDto, PortfolioDto } from '../composables/usePortfolios'

const { portfolios, assets, loading, load, removePortfolio, removeAsset } = usePortfolios()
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
    toast.add({ title: 'ลบแล้ว', color: 'success' })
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
          บัญชีและสินทรัพย์
        </h1>
        <p class="text-sm text-muted">
          ตั้งค่าครั้งเดียว แล้วไปจดยอดที่หน้า "อัปเดตยอด"
        </p>
      </div>
      <UButton icon="i-lucide-plus" @click="openPortfolio(null)">
        เพิ่มบัญชี
      </UButton>
    </div>

    <UCard v-if="!loading && !portfolios.length" class="text-center">
      <p class="py-6 text-muted">
        ยังไม่มีบัญชี — กด "เพิ่มบัญชี" เพื่อเริ่มต้น
      </p>
    </UCard>

    <UCard v-for="p in portfolios" :key="p.id">
      <template #header>
        <div class="flex items-center gap-2">
          <h2 class="font-medium">
            {{ p.name }}
          </h2>
          <UBadge color="neutral" variant="subtle">
            {{ PORTFOLIO_TYPE_LABELS[p.type] ?? p.type }}
          </UBadge>
          <div class="ml-auto flex gap-1">
            <UButton icon="i-lucide-plus" size="sm" variant="soft" @click="openAsset(p.id, null)">
              สินทรัพย์
            </UButton>
            <UButton icon="i-lucide-pencil" size="sm" color="neutral" variant="ghost" aria-label="แก้ไขบัญชี" @click="openPortfolio(p)" />
            <UButton icon="i-lucide-trash-2" size="sm" color="error" variant="ghost" aria-label="ลบบัญชี" @click="askDelete('portfolio', p.id, p.name)" />
          </div>
        </div>
      </template>

      <p v-if="!assetsOf(p.id).length" class="text-sm text-muted">
        ยังไม่มีสินทรัพย์ในบัญชีนี้
      </p>
      <ul class="divide-y divide-default">
        <li v-for="a in assetsOf(p.id)" :key="a.id" class="flex items-center gap-2 py-2">
          <span :class="{ 'text-muted line-through': !a.isActive }">{{ a.name }}</span>
          <UBadge color="neutral" variant="outline" size="sm">
            {{ CATEGORY_LABELS[a.category] ?? a.category }}
          </UBadge>
          <div class="ml-auto flex gap-1">
            <UButton icon="i-lucide-pencil" size="xs" color="neutral" variant="ghost" aria-label="แก้ไข" @click="openAsset(p.id, a)" />
            <UButton icon="i-lucide-trash-2" size="xs" color="error" variant="ghost" aria-label="ลบ" @click="askDelete('asset', a.id, a.name)" />
          </div>
        </li>
      </ul>
    </UCard>

    <PortfolioModal v-model:open="pModal.open" :portfolio="pModal.item" @saved="load" />
    <AssetModal v-model:open="aModal.open" :portfolio-id="aModal.portfolioId" :asset="aModal.item" @saved="load" />

    <UModal v-model:open="confirm.open" title="ยืนยันการลบ">
      <template #body>
        <p>
          ลบ <strong>{{ confirm.label }}</strong> และ<strong>ประวัติยอดทั้งหมด</strong>ที่เกี่ยวข้อง? ย้อนกลับไม่ได้
        </p>
        <p class="mt-2 text-sm text-muted">
          ถ้าแค่เลิกใช้ ให้แก้ไขแล้วปิด "ใช้งานอยู่" แทน — ประวัติ Net Worth จะยังอยู่
        </p>
      </template>
      <template #footer>
        <UButton color="neutral" variant="ghost" @click="confirm.open = false">
          ยกเลิก
        </UButton>
        <UButton color="error" @click="doDelete">
          ลบถาวร
        </UButton>
      </template>
    </UModal>
  </div>
</template>
