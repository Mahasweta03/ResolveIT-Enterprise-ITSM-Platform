import axios from 'axios'

export const api = axios.create({ baseURL: import.meta.env.VITE_API_BASE_URL ?? 'http://localhost:5156', withCredentials: true })

export function getUserTimezone() {
  const rawUser = localStorage.getItem('resolveit-user')
  if (!rawUser) return 'UTC'
  const user = JSON.parse(rawUser) as { id?: string }
  return user.id ? localStorage.getItem(`resolveit-timezone-${user.id}`) || 'UTC' : 'UTC'
}

api.interceptors.request.use(config => {
  config.headers['X-Requested-With'] = 'XMLHttpRequest'
  return config
})

let redirectingAfterUnauthorized = false

api.interceptors.response.use(response => response, error => {
  const publicAuthRoute = ['/api/auth/login', '/api/auth/me', '/api/auth/forgot-password', '/api/auth/setup-password', '/api/auth/reset-password']
  if (axios.isAxiosError(error) && error.response?.status === 401 &&
    !publicAuthRoute.some(path => error.config?.url?.includes(path)) && !redirectingAfterUnauthorized) {
    redirectingAfterUnauthorized = true
    localStorage.removeItem('resolveit-user')
    localStorage.removeItem('resolveit-expires-at')
    window.location.assign('/')
  }
  return Promise.reject(error)
})
