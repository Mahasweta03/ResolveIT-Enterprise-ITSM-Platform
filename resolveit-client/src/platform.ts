/** True in the mobile app, which is built with `vite build --mode app`. */
export const isApp = import.meta.env.MODE === 'app'

const serverKey = 'resolveit-server'
const tokenKey = 'resolveit-token'

export const getServer = () => localStorage.getItem(serverKey) ?? ''
export const setServer = (address: string) => localStorage.setItem(serverKey, address)
export const getToken = () => localStorage.getItem(tokenKey)
export const setToken = (token: string) => localStorage.setItem(tokenKey, token)
export const clearToken = () => localStorage.removeItem(tokenKey)

/** Completes what a person types, such as 192.168.0.100:5156. Returns null when it is not an address. */
export function completeServerAddress(input: string) {
  const text = input.trim()
  if (!text || /\s/.test(text)) return null
  const isLocal = /^(localhost|10\.|127\.|192\.168\.|172\.(1[6-9]|2\d|3[01])\.)/.test(text)
  try {
    const url = new URL(/^https?:\/\//i.test(text) ? text : `${isLocal ? 'http' : 'https'}://${text}`)
    return url.origin
  } catch { return null }
}

/** Downloads a file. An app has no downloads, so there it opens the share window: save it, or send it to another app. */
export async function saveFile(content: Blob, fileName: string) {
  if (isApp) {
    const { Capacitor } = await import('@capacitor/core')
    if (Capacitor.isNativePlatform()) {
      const [{ Directory, Filesystem }, { Share }] = await Promise.all([import('@capacitor/filesystem'), import('@capacitor/share')])
      const data = await new Promise<string>((resolve, reject) => {
        const reader = new FileReader()
        reader.onload = () => resolve(String(reader.result).split(',')[1] ?? '')
        reader.onerror = () => reject(reader.error)
        reader.readAsDataURL(content)
      })
      const { uri } = await Filesystem.writeFile({ path: fileName.replace(/[\\/:*?"<>|]/g, '_'), data, directory: Directory.Cache })
      // Closing the window without choosing anything also counts as an error.
      await Share.share({ title: fileName, files: [uri] }).catch(() => undefined)
      return
    }
  }
  const url = URL.createObjectURL(content)
  const anchor = document.createElement('a')
  anchor.href = url
  anchor.download = fileName
  document.body.appendChild(anchor)
  anchor.click()
  anchor.remove()
  window.setTimeout(() => URL.revokeObjectURL(url), 1000)
}

/** The back button of the phone goes to the previous page, and closes the app on the first one. */
export async function listenToBackButton() {
  const { App } = await import('@capacitor/app')
  await App.addListener('backButton', ({ canGoBack }) => { if (canGoBack) window.history.back(); else void App.exitApp() })
}
