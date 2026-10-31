<script setup lang="ts">
defineProps<{ hasPortfolios: boolean }>()
const { t } = useI18n()
</script>

<template>
  <div class="mx-auto max-w-2xl space-y-4">
    <div class="text-center">
      <h1 class="text-2xl font-semibold">
        {{ t('onboarding.welcome') }}
      </h1>
      <p class="mt-1 text-muted">
        {{ t('onboarding.subtitle') }}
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
              {{ t('onboarding.step1Title') }}
            </p>
            <p class="text-sm text-muted">
              {{ t('onboarding.step1Desc') }}
            </p>
          </div>
          <UButton to="/portfolios" size="sm" :variant="hasPortfolios ? 'soft' : 'solid'">
            {{ hasPortfolios ? t('onboarding.viewEdit') : t('onboarding.addAccount') }}
          </UButton>
        </li>
        <li class="flex gap-3">
          <UBadge color="primary" class="size-7 justify-center rounded-full">
            2
          </UBadge>
          <div class="flex-1">
            <p class="font-medium">
              {{ t('onboarding.step2Title') }}
            </p>
            <p class="text-sm text-muted">
              {{ t('onboarding.step2Desc') }}
            </p>
          </div>
          <div class="flex gap-1">
            <UButton to="/update" size="sm" variant="soft" :disabled="!hasPortfolios">
              {{ t('onboarding.enterBalances') }}
            </UButton>
            <UButton to="/import" size="sm" variant="soft">
              {{ t('onboarding.import') }}
            </UButton>
          </div>
        </li>
        <li class="flex gap-3">
          <UBadge color="neutral" class="size-7 justify-center rounded-full">
            3
          </UBadge>
          <div class="flex-1">
            <p class="font-medium">
              {{ t('onboarding.step3Title') }}
            </p>
            <p class="text-sm text-muted">
              {{ t('onboarding.step3Desc') }}
            </p>
          </div>
        </li>
      </ol>
    </UCard>
  </div>
</template>
