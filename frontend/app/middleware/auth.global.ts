export default defineNuxtRouteMiddleware((to) => {
  const { isLoggedIn } = useSession()
  const isPublic = to.path === '/login'
  if (!isLoggedIn.value && !isPublic) return navigateTo('/login')
  if (isLoggedIn.value && isPublic) return navigateTo('/')
})
