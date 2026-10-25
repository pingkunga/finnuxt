<script setup lang="ts">
import type { Summary, AllocationSlice, HistoryPoint, Mover } from '../composables/useDashboard'

const { load } = useDashboard()
const summary = ref<Summary | null>(null)
const allocation = ref<AllocationSlice[]>([])
const history = ref<HistoryPoint[]>([])
const movers = ref<Mover[]>([])
const error = ref('')

onMounted(async () => {
  try {
    ({ summary: summary.value, allocation: allocation.value, history: history.value, movers: movers.value } = await load())
  } catch (e) {
    error.value = (e as Error).message
  }
})
</script>

<template>
  <div class="space-y-4">
    <UAlert v-if="error" color="error" variant="subtle" :title="error" />

    <div v-if="summary" class="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
      <UCard>
        <p class="text-sm text-muted">
          Net Worth (มูลค่าสุทธิ)
        </p>
        <p class="mt-1 text-2xl font-semibold tabular-nums">
          {{ formatBaht(summary.netWorth) }}
        </p>
        <p class="mt-1 text-xs text-muted">
          ณ {{ formatDate(summary.asOf) }}
        </p>
      </UCard>
      <UCard>
        <p class="text-sm text-muted">
          เปลี่ยนจากเดือนก่อน
        </p>
        <p class="mt-1 text-2xl font-semibold tabular-nums" :class="gainColor(summary.changeAmount)">
          {{ formatSigned(summary.changeAmount) }}
        </p>
        <p class="mt-1 text-xs" :class="gainColor(summary.changePct)">
          {{ summary.changePct == null ? '–' : formatSigned(summary.changePct, '%') }}
        </p>
      </UCard>
      <UCard>
        <p class="text-sm text-muted">
          กำไร/ขาดทุนสะสม
        </p>
        <p class="mt-1 text-2xl font-semibold tabular-nums" :class="gainColor(summary.unrealizedGain)">
          {{ formatSigned(summary.unrealizedGain) }}
        </p>
        <p class="mt-1 text-xs text-muted">
          เฉพาะสินทรัพย์ที่ใส่ต้นทุนไว้
        </p>
      </UCard>
      <UCard>
        <p class="text-sm text-muted">
          รายได้คาดการณ์ต่อปี
        </p>
        <p class="mt-1 text-2xl font-semibold tabular-nums">
          {{ formatBaht(summary.projectedAnnualIncome) }}
        </p>
        <p class="mt-1 text-xs text-muted">
          จาก % ผลตอบแทนที่ตั้งไว้
        </p>
      </UCard>
    </div>

    <UAlert
      v-if="summary && summary.staleAssets > 0"
      color="warning"
      variant="subtle"
      icon="i-lucide-clock"
      :title="`${summary.staleAssets} สินทรัพย์ยังไม่ได้อัปเดตเกิน 45 วัน`"
    >
      <template #actions>
        <UButton to="/update" size="xs" color="warning" variant="soft">
          ไปอัปเดตยอด
        </UButton>
      </template>
    </UAlert>

    <div class="grid gap-4 lg:grid-cols-3">
      <UCard class="lg:col-span-2">
        <template #header>
          <h2 class="font-medium">
            แนวโน้ม Net Worth
          </h2>
        </template>
        <NetWorthChart v-if="history.length" :points="history" />
        <p v-else class="py-10 text-center text-sm text-muted">
          ยังไม่มีข้อมูลพอจะวาดกราฟ
        </p>
      </UCard>
      <UCard>
        <template #header>
          <h2 class="font-medium">
            สัดส่วนสินทรัพย์
          </h2>
        </template>
        <AllocationPie v-if="allocation.length" :slices="allocation" />
        <p v-else class="py-10 text-center text-sm text-muted">
          ยังไม่มีข้อมูล
        </p>
      </UCard>
    </div>

    <UCard v-if="movers.length">
      <template #header>
        <h2 class="font-medium">
          ที่ขยับมากสุด (จากครั้งก่อน)
        </h2>
      </template>
      <ul class="divide-y divide-default">
        <li v-for="m in movers" :key="m.assetId" class="flex items-center gap-3 py-2">
          <span>{{ m.name }}</span>
          <span class="ml-auto tabular-nums" :class="gainColor(m.change)">{{ formatSigned(m.change) }}</span>
          <span class="w-16 text-right text-sm tabular-nums" :class="gainColor(m.changePct)">
            {{ m.changePct == null ? '' : formatSigned(m.changePct, '%') }}
          </span>
        </li>
      </ul>
    </UCard>
  </div>
</template>
