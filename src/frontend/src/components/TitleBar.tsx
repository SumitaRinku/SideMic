import { ArrowUpCircle, ChevronRight, Languages, MessageSquareText, Minus, Moon, Square, Sun, X } from 'lucide-react'
import { api } from '../api/bridge'
import { useT } from '../i18n/translations'
import { callSafe } from '../lib/bridgeCall'
import { useVoxDeckStore } from '../store/useVoxDeckStore'
import { downloadRatio } from './UpdateProgress'

function LogoMark() {
  return (
    <div className="w-6 h-6 rounded-[7px] bg-[var(--accent)] flex items-center justify-center shadow-[inset_0_1px_0_rgba(255,255,255,0.25)]">
      <svg viewBox="0 0 16 16" className="w-3.5 h-3.5 text-white" fill="currentColor" aria-hidden>
        <rect x="2" y="6" width="2" height="4" rx="1" />
        <rect x="5.5" y="3.5" width="2" height="9" rx="1" />
        <rect x="9" y="5" width="2" height="6" rx="1" />
        <rect x="12.5" y="7" width="1.6" height="2" rx="0.8" />
      </svg>
    </div>
  )
}

/** Device names carry the driver in parentheses, which is redundant next to the health dot. */
function shortDeviceName(name: string | undefined): string | undefined {
  const short = name?.replace(/\s*\([^)]*\)\s*$/, '').trim()
  return short || undefined
}

export function TitleBar() {
  const language = useVoxDeckStore((s) => s.settings.language)
  const theme = useVoxDeckStore((s) => s.settings.theme)
  const ttsBarOpen = useVoxDeckStore((s) => s.settings.ttsBarOpen)
  const targetVirtualMicId = useVoxDeckStore((s) => s.settings.targetVirtualMicId)
  const manualRenderMode = useVoxDeckStore((s) => s.settings.manualRenderMode)
  const targetVirtualRenderId = useVoxDeckStore((s) => s.settings.targetVirtualRenderId)
  const devices = useVoxDeckStore((s) => s.devices)
  const updateSettings = useVoxDeckStore((s) => s.updateSettings)
  const setShowRoutingModal = useVoxDeckStore((s) => s.setShowRoutingModal)
  const updateReady = useVoxDeckStore((s) => (s.updateState.status === 'ready' ? s.updateState.newVersion : null))
  const updateDownloadPercent = useVoxDeckStore((s) =>
    s.updateState.status === 'downloading' ? Math.round(downloadRatio(s.updateState) * 100) : null
  )
  const setShowSettingsModal = useVoxDeckStore((s) => s.setShowSettingsModal)
  const t = useT(language)

  const selectedPair = devices.virtualPairs.find((p) => p.captureDevice.id === targetVirtualMicId)
  const hasVirtualMic = Boolean(selectedPair?.renderDevice || (manualRenderMode && targetVirtualRenderId))
  const isHealthy = selectedPair ? selectedPair.isHealthy : false

  const status = hasVirtualMic && isHealthy ? 'ok' : hasVirtualMic ? 'warn' : 'error'
  const statusDot = { ok: 'bg-success', warn: 'bg-warning', error: 'bg-danger' }[status]
  const statusText =
    status === 'ok'
      ? (shortDeviceName(selectedPair?.captureDevice.friendlyName) ?? t.virtualMicReady)
      : status === 'warn'
        ? t.virtualMicIssue
        : t.virtualMicMissing

  return (
    <header
      onMouseDown={(e) => {
        if ((e.target as HTMLElement).closest('button')) return
        if (e.button === 0) void callSafe(api.startWindowDrag())
      }}
      onDoubleClick={(e) => {
        if ((e.target as HTMLElement).closest('button')) return
        void callSafe(api.toggleMaximizeWindow())
      }}
      className="relative h-11 pl-4 flex items-center justify-between border-b border-subtle bg-surface shrink-0 select-none"
    >
      {/* Top-edge resize grip: the native frame keeps left/right/bottom, the caption strip is ours */}
      <div
        className="absolute inset-x-0 top-0 h-[5px] z-10 cursor-ns-resize"
        onMouseDown={(e) => {
          if (e.button !== 0) return
          e.stopPropagation()
          void callSafe(api.startWindowResizeTop())
        }}
        onDoubleClick={(e) => e.stopPropagation()}
      />

      <div className="flex items-center gap-3 min-w-0">
        <LogoMark />
        <span className="font-semibold tracking-tight text-[13.5px] text-primary">VoxDeck</span>

        <div className="w-px h-4 bg-[var(--border-strong)] mx-1" />

        <button
          type="button"
          onClick={() => setShowRoutingModal(true)}
          title={selectedPair?.captureDevice.friendlyName ?? t.audioDevices}
          className="group h-7 pl-2.5 pr-1.5 rounded-full flex items-center gap-2 text-[12px] text-secondary hover:text-primary hover-surface border border-transparent hover:border-[var(--border-subtle)] transition-colors cursor-pointer min-w-0"
        >
          <span className="relative flex w-2 h-2 shrink-0">
            {status !== 'ok' && (
              <span className={`absolute inset-0 rounded-full ${statusDot} animate-vox-pulse`} />
            )}
            <span className={`relative w-2 h-2 rounded-full ${statusDot}`} />
          </span>
          <span className="truncate max-w-[280px]">{statusText}</span>
          <ChevronRight className="w-3.5 h-3.5 text-muted group-hover:text-secondary shrink-0" />
        </button>
      </div>

      <div className="flex items-center h-full">
        {updateDownloadPercent !== null && (
          <button
            type="button"
            onClick={() => setShowSettingsModal(true)}
            title={t.updateDownloadingShort(updateDownloadPercent)}
            className="h-7 pl-2 pr-2.5 mr-2 rounded-full text-[12px] text-secondary flex items-center gap-2 cursor-pointer hover-surface hover:text-primary"
          >
            <span className="w-14 h-1 rounded-full bg-[var(--border-strong)] overflow-hidden">
              <span
                className="block h-full rounded-full bg-[var(--accent)] transition-[width] duration-500"
                style={{ width: `${Math.max(4, updateDownloadPercent)}%` }}
              />
            </span>
            <span className="tnum">{updateDownloadPercent}%</span>
          </button>
        )}
        {updateReady && (
          <button
            type="button"
            onClick={() => void callSafe(api.applyUpdate())}
            title={t.restartToUpdate}
            className="h-7 px-2.5 mr-2 rounded-full text-[12px] font-medium flex items-center gap-1.5 cursor-pointer bg-[var(--accent-soft)] text-accent border border-[var(--accent)]/40 hover:border-[var(--accent)]"
          >
            <ArrowUpCircle className="w-3.5 h-3.5" />
            <span>{t.updateTitleButton(updateReady)}</span>
          </button>
        )}
        <button
          type="button"
          onClick={() => void updateSettings({ ttsBarOpen: !ttsBarOpen }, true)}
          title={t.ttsToggle}
          data-active={ttsBarOpen}
          className="icon-btn mr-0.5"
        >
          <MessageSquareText className="w-3.5 h-3.5" />
        </button>
        <button
          type="button"
          onClick={() => void updateSettings({ language: language === 'zh-CN' ? 'en-US' : 'zh-CN' }, true)}
          title={t.switchLanguage}
          className="h-7 px-2 mr-0.5 rounded-md text-[12px] font-medium text-secondary hover-surface hover:text-primary flex items-center gap-1.5 cursor-pointer"
        >
          <Languages className="w-3.5 h-3.5" />
          <span>{language === 'zh-CN' ? '中文' : 'EN'}</span>
        </button>

        <button
          type="button"
          onClick={() => void updateSettings({ theme: theme === 'dark' ? 'light' : 'dark' }, true)}
          title={t.toggleTheme}
          className="icon-btn mr-2"
        >
          {theme === 'dark' ? <Sun className="w-3.5 h-3.5" /> : <Moon className="w-3.5 h-3.5" />}
        </button>

        <button
          type="button"
          onClick={() => void callSafe(api.minimizeWindow())}
          className="w-11 h-full flex items-center justify-center text-secondary hover-surface hover:text-primary cursor-pointer"
        >
          <Minus className="w-4 h-4" strokeWidth={1.5} />
        </button>
        <button
          type="button"
          onClick={() => void callSafe(api.toggleMaximizeWindow())}
          className="w-11 h-full flex items-center justify-center text-secondary hover-surface hover:text-primary cursor-pointer"
        >
          <Square className="w-3 h-3" strokeWidth={1.5} />
        </button>
        <button
          type="button"
          onClick={() => void callSafe(api.closeWindow())}
          className="w-11 h-full flex items-center justify-center text-secondary hover:bg-[var(--close-hover)] hover:text-white cursor-pointer"
        >
          <X className="w-4 h-4" strokeWidth={1.5} />
        </button>
      </div>
    </header>
  )
}
