<script setup lang="ts">
const { t } = useI18n()
const { login, register, loadRegistration } = useAuth()
const mode = ref<'login' | 'register'>('login')
const form = reactive({ email: '', password: '', displayName: '', inviteCode: '' })
const reg = ref({ open: false, inviteRequired: false })

// If the check fails, hide sign-up; the server enforces the rule anyway.
onMounted(async () => {
  try { reg.value = await loadRegistration() } catch { /* keep closed */ }
})
const busy = ref(false)
const error = ref('')

async function submit() {
  error.value = ''
  busy.value = true
  try {
    if (mode.value === 'login') await login(form.email, form.password)
    else await register(form.email, form.password, form.displayName, form.inviteCode)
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
        {{ mode === 'login' ? t('auth.login') : t('auth.register') }}
      </h1>
      <p class="text-sm text-muted">
        {{ t('app.tagline') }}
      </p>
    </template>

    <form class="space-y-4" @submit.prevent="submit">
      <UFormField v-if="mode === 'register'" :label="t('auth.displayName')">
        <UInput v-model="form.displayName" class="w-full" autocomplete="name" />
      </UFormField>
      <UFormField :label="t('auth.email')">
        <UInput v-model="form.email" type="email" required class="w-full" autocomplete="email" />
      </UFormField>
      <UFormField :label="t('auth.password')" :help="mode === 'register' ? t('auth.passwordHelp') : undefined">
        <UInput
          v-model="form.password"
          type="password"
          required
          class="w-full"
          :autocomplete="mode === 'login' ? 'current-password' : 'new-password'"
        />
      </UFormField>
      <UFormField v-if="mode === 'register' && reg.inviteRequired" :label="t('auth.inviteCode')">
        <UInput v-model="form.inviteCode" required class="w-full" autocomplete="off" />
      </UFormField>
      <UAlert v-if="error" color="error" variant="subtle" :title="error" />
      <UButton type="submit" block :loading="busy">
        {{ mode === 'login' ? t('auth.login') : t('auth.registerSubmit') }}
      </UButton>
    </form>

    <template v-if="reg.open" #footer>
      <button type="button" class="text-sm text-primary" @click="mode = mode === 'login' ? 'register' : 'login'">
        {{ mode === 'login' ? t('auth.toRegister') : t('auth.toLogin') }}
      </button>
    </template>
  </UCard>
</template>
