import { useEffect, useLayoutEffect, useRef, useState } from 'react'
import { ArrowLeft, ArrowRight, Globe, RotateCw, Volume2, VolumeX, X } from 'lucide-react'
import { api, bridge } from '../api/bridge'
import { useT } from '../i18n/translations'
import { callSafe } from '../lib/bridgeCall'
import { useSideMicStore } from '../store/useSideMicStore'
import type { BrowserViewport } from '../types/sidemic'
import { VuMeterCanvas } from './VuMeterCanvas'

const QUICK_LINKS = [
  { label: 'Bilibili', url: 'https://www.bilibili.com' },
  { label: 'YouTube', url: 'https://www.youtube.com' },
]

/**
 * True while anything React draws could sit on top of the page area. The page itself is a native
 * control above this web page, so it has to step aside for modals, drawers and dropdowns.
 */
function useOverlayOpen() {
  return useSideMicStore(
    (s) =>
      s.overlayCount > 0 ||
      s.editingClipId !== null ||
      s.showRoutingModal ||
      s.showSettingsModal ||
      s.showMusicModal ||
      s.showCloseModal ||
      s.showOnboardingWizard ||
      (s.settings.remoteEnabled && s.remoteDevices.pending.length > 0)
  )
}

/** Keeps the native browser glued to the reserved box: on resize, layout shifts and overlay changes. */
function useNativeViewport(target: React.RefObject<HTMLDivElement | null>, visible: boolean) {
  useLayoutEffect(() => {
    if (!bridge.isNativeHost) return
    const el = target.current
    let last = ''
    let frame = 0

    const send = () => {
      frame = 0
      const r = el?.getBoundingClientRect()
      const vp: BrowserViewport = r
        ? { x: r.left, y: r.top, width: r.width, height: r.height, visible }
        : { x: 0, y: 0, width: 0, height: 0, visible: false }
      const key = `${Math.round(vp.x)},${Math.round(vp.y)},${Math.round(vp.width)},${Math.round(vp.height)},${vp.visible}`
      if (key === last) return
      last = key
      void api.setBrowserViewport(vp).catch(() => undefined)
    }
    const schedule = () => {
      if (!frame) frame = requestAnimationFrame(send)
    }

    send()
    const ro = new ResizeObserver(schedule)
    if (el) ro.observe(el)
    window.addEventListener('resize', schedule)
    return () => {
      ro.disconnect()
      window.removeEventListener('resize', schedule)
      if (frame) cancelAnimationFrame(frame)
      // Leaving the view only hides the page; it keeps playing until closed.
      void api.setBrowserViewport({ x: 0, y: 0, width: 0, height: 0, visible: false }).catch(() => undefined)
    }
  }, [target, visible])
}

export function BrowserView() {
  const language = useSideMicStore((s) => s.settings.language)
  const browserState = useSideMicStore((s) => s.browserState)
  const browserMixEnabled = useSideMicStore((s) => s.settings.browserMixEnabled)
  const openBrowser = useSideMicStore((s) => s.openBrowser)
  const closeBrowser = useSideMicStore((s) => s.closeBrowser)
  const overlayOpen = useOverlayOpen()
  const t = useT(language)

  const pageRef = useRef<HTMLDivElement | null>(null)
  const [address, setAddress] = useState(browserState.currentUrl)
  const [editing, setEditing] = useState(false)

  useNativeViewport(pageRef, !overlayOpen)

  useEffect(() => {
    if (!browserState.isOpen) void openBrowser()
    // Only on mount: reopening after an explicit close goes through openBrowser() as well.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [])

  useEffect(() => {
    if (!editing) setAddress(browserState.currentUrl)
  }, [browserState.currentUrl, editing])

  const go = (input: string) => {
    const trimmed = input.trim()
    if (!trimmed) return
    void api.navigateBrowser(trimmed).catch(() => undefined)
  }

  const status = !browserState.captureSupported
    ? { tone: 'warn', text: t.browserCaptureUnsupported }
    : browserState.captureError
      ? { tone: 'error', text: browserState.captureError }
      : browserState.isCapturing
        ? { tone: 'ok', text: t.browserCapturing }
        : { tone: 'idle', text: t.browserCaptureStarting }
  const statusDot = {
    ok: browserMixEnabled ? 'bg-success' : 'bg-[var(--text-muted)]',
    warn: 'bg-warning',
    error: 'bg-danger',
    idle: 'bg-[var(--text-muted)] animate-vox-pulse',
  }[status.tone]

  return (
    <main className="flex-1 min-w-0 flex flex-col bg-app">
      <div className="h-12 px-3 flex items-center gap-2 border-b border-subtle bg-surface shrink-0">
        <div className="flex items-center gap-0.5">
          <button
            type="button"
            title={t.browserBack}
            disabled={!browserState.canGoBack}
            onClick={() => void callSafe(api.browserCommand('back'))}
            className="icon-btn disabled:opacity-35 disabled:pointer-events-none"
          >
            <ArrowLeft className="w-4 h-4" />
          </button>
          <button
            type="button"
            title={t.browserForward}
            disabled={!browserState.canGoForward}
            onClick={() => void callSafe(api.browserCommand('forward'))}
            className="icon-btn disabled:opacity-35 disabled:pointer-events-none"
          >
            <ArrowRight className="w-4 h-4" />
          </button>
          <button
            type="button"
            title={browserState.isLoading ? t.browserStop : t.browserReload}
            onClick={() => void callSafe(api.browserCommand(browserState.isLoading ? 'stop' : 'reload'))}
            className="icon-btn"
          >
            {browserState.isLoading ? <X className="w-4 h-4" /> : <RotateCw className="w-3.5 h-3.5" />}
          </button>
        </div>

        <form
          className="field flex-1 min-w-0 flex items-center gap-2 h-8"
          onSubmit={(e) => {
            e.preventDefault()
            go(address)
            ;(document.activeElement as HTMLElement | null)?.blur()
          }}
        >
          <Globe className="w-3.5 h-3.5 text-muted shrink-0" />
          <input
            value={address}
            onChange={(e) => setAddress(e.target.value)}
            onFocus={(e) => {
              setEditing(true)
              e.currentTarget.select()
            }}
            onBlur={() => setEditing(false)}
            onKeyDown={(e) => {
              if (e.key === 'Escape') {
                setAddress(browserState.currentUrl)
                e.currentTarget.blur()
              }
            }}
            placeholder={t.browserAddressPlaceholder}
            spellCheck={false}
            className="flex-1 min-w-0 bg-transparent outline-none text-(length:--fs-12-5) text-primary placeholder:text-[var(--text-muted)]"
          />
        </form>

        <div className="hidden md:flex items-center gap-1">
          {QUICK_LINKS.map((link) => (
            <button key={link.url} type="button" onClick={() => go(link.url)} className="btn btn-outline h-8 !px-2.5 text-(length:--fs-12)">
              {link.label}
            </button>
          ))}
        </div>

        <div className="flex items-center gap-2 pl-2 ml-1 border-l border-subtle" title={status.text}>
          <span className={`w-1.5 h-1.5 rounded-full shrink-0 ${statusDot}`} />
          <VuMeterCanvas channel="browser" width={72} height={6} />
        </div>

        <button
          type="button"
          title={browserState.isMuted ? t.browserUnmutePage : t.browserMutePage}
          onClick={() => void callSafe(api.browserCommand('mute', !browserState.isMuted))}
          className={`icon-btn ${browserState.isMuted ? '!text-danger' : ''}`}
        >
          {browserState.isMuted ? <VolumeX className="w-4 h-4" /> : <Volume2 className="w-4 h-4" />}
        </button>
        <button type="button" title={t.browserClose} onClick={() => void closeBrowser()} className="icon-btn hover:!text-danger">
          <X className="w-4 h-4" />
        </button>
      </div>

      {status.tone !== 'ok' && status.tone !== 'idle' && (
        <div
          className={`px-4 h-8 flex items-center text-(length:--fs-12) border-b border-subtle shrink-0 ${
            status.tone === 'error' ? 'text-danger bg-danger-soft' : 'text-warning bg-[var(--bg-surface)]'
          }`}
        >
          {status.text}
        </div>
      )}

      {/* The native web page is laid over this box. */}
      <div ref={pageRef} className="flex-1 min-h-0 relative">
        <div className="absolute inset-0 flex flex-col items-center justify-center gap-2 text-muted text-(length:--fs-12-5) pointer-events-none">
          <Globe className="w-6 h-6 opacity-40" />
          <span>{browserState.title || browserState.currentUrl || t.webBrowser}</span>
          <span className="text-(length:--fs-11-5) opacity-70">{t.browserKeepsPlaying}</span>
        </div>
      </div>
    </main>
  )
}
