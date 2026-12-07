import { api } from '../api/bridge'
import { callSafe } from './bridgeCall'

/** Opens a web page in the user's default browser (or a new tab when running outside the app). */
export function openExternal(url: string) {
  if (typeof window !== 'undefined' && (window as { chrome?: { webview?: unknown } }).chrome?.webview) {
    void callSafe(api.openExternalUrl(url))
    return
  }
  window.open(url, '_blank', 'noopener,noreferrer')
}
