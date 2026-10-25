<script setup lang="ts">
defineProps<{ hasPortfolios: boolean }>()
</script>

<template>
  <div class="mx-auto max-w-2xl space-y-4">
    <div class="text-center">
      <h1 class="text-2xl font-semibold">
        ยินดีต้อนรับ 👋
      </h1>
      <p class="mt-1 text-muted">
        เริ่มใช้งานได้ใน 3 ขั้นตอน
      </p>
    </div>

    <UCard>
      <ol class="space-y-5">
        <li class="flex gap-3">
          <UBadge :color="hasPortfolios ? 'success' : 'primary'" class="size-7 justify-center rounded-full">
            <UIcon v-if="hasPortfolios" name="i-lucide-check" />
            <template v-else>
              1
            </template>
          </UBadge>
          <div class="flex-1">
            <p class="font-medium">
              เพิ่มบัญชีของคุณ
            </p>
            <p class="text-sm text-muted">
              เช่น ธนาคาร โบรกเกอร์ กระเป๋าคริปโต — ตั้งค่าครั้งเดียว
            </p>
          </div>
          <UButton to="/portfolios" size="sm" :variant="hasPortfolios ? 'soft' : 'solid'">
            {{ hasPortfolios ? 'ดู/แก้ไข' : 'เพิ่มบัญชี' }}
          </UButton>
        </li>
        <li class="flex gap-3">
          <UBadge color="primary" class="size-7 justify-center rounded-full">
            2
          </UBadge>
          <div class="flex-1">
            <p class="font-medium">
              ใส่ยอดเงิน
            </p>
            <p class="text-sm text-muted">
              กรอกในตาราง หรือนำเข้าประวัติเก่าจากไฟล์ CSV (Excel → บันทึกเป็น CSV)
            </p>
          </div>
          <div class="flex gap-1">
            <UButton to="/update" size="sm" variant="soft" :disabled="!hasPortfolios">
              กรอกยอด
            </UButton>
            <UButton to="/import" size="sm" variant="soft">
              นำเข้า
            </UButton>
          </div>
        </li>
        <li class="flex gap-3">
          <UBadge color="neutral" class="size-7 justify-center rounded-full">
            3
          </UBadge>
          <div class="flex-1">
            <p class="font-medium">
              ดูภาพรวม
            </p>
            <p class="text-sm text-muted">
              Net Worth สัดส่วนสินทรัพย์ และแนวโน้มจะแสดงที่หน้านี้ทันที
            </p>
          </div>
        </li>
      </ol>
    </UCard>
  </div>
</template>
