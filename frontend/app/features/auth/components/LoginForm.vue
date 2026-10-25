<script setup lang="ts">
const { login, register } = useAuth()
const mode = ref<'login' | 'register'>('login')
const form = reactive({ email: '', password: '', displayName: '' })
const busy = ref(false)
const error = ref('')

async function submit() {
  error.value = ''
  busy.value = true
  try {
    if (mode.value === 'login') await login(form.email, form.password)
    else await register(form.email, form.password, form.displayName)
  } catch (e) {
    error.value = (e as Error).message
  } finally {
    busy.value = false
  }
}
</script>

<template>
  <UCard class="w-full max-w-sm">
    <template #header>
      <h1 class="text-lg font-semibold">
        {{ mode === 'login' ? 'เข้าสู่ระบบ' : 'สมัครใช้งาน' }}
      </h1>
      <p class="text-sm text-muted">
        จดยอดเงินรายเดือนในตารางเดียว แล้วดู Net Worth
      </p>
    </template>

    <form class="space-y-4" @submit.prevent="submit">
      <UFormField v-if="mode === 'register'" label="ชื่อที่แสดง">
        <UInput v-model="form.displayName" class="w-full" autocomplete="name" />
      </UFormField>
      <UFormField label="อีเมล">
        <UInput v-model="form.email" type="email" required class="w-full" autocomplete="email" />
      </UFormField>
      <UFormField label="รหัสผ่าน" :help="mode === 'register' ? 'อย่างน้อย 8 ตัวอักษร' : undefined">
        <UInput
          v-model="form.password"
          type="password"
          required
          class="w-full"
          :autocomplete="mode === 'login' ? 'current-password' : 'new-password'"
        />
      </UFormField>
      <UAlert v-if="error" color="error" variant="subtle" :title="error" />
      <UButton type="submit" block :loading="busy">
        {{ mode === 'login' ? 'เข้าสู่ระบบ' : 'สมัครและเริ่มใช้งาน' }}
      </UButton>
    </form>

    <template #footer>
      <button type="button" class="text-sm text-primary" @click="mode = mode === 'login' ? 'register' : 'login'">
        {{ mode === 'login' ? 'ยังไม่มีบัญชี? สมัครใช้งาน' : 'มีบัญชีแล้ว? เข้าสู่ระบบ' }}
      </button>
    </template>
  </UCard>
</template>
