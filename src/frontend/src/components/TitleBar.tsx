import { ArrowUpCircle, Cable, ChevronRight, MessageSquareText, Minus, Square, X } from 'lucide-react'
import { api } from '../api/bridge'
import { useT } from '../i18n/translations'
import { callSafe } from '../lib/bridgeCall'
import { useSideMicStore } from '../store/useSideMicStore'
import { downloadRatio } from './UpdateProgress'
import { SideMicLogo } from './SideMicLogo'

/** Device names carry the driver in parentheses, which is redundant next to the health dot. */
function shortDeviceName(name: string | undefined): string | undefined {
  const short = name?.replace(/\s*\([^)]*\)\s*$/, '').trim()
  return short || undefined
}

export function TitleBar() {
  const language = useSideMicStore((s) => s.settings.language)
  const ttsBarOpen = useSideMicStore((s) => s.settings.ttsBarOpen)
  const ttsHotkey = useSideMicStore((s) => s.settings.ttsHotkey)
  const targetVirtualMicId = useSideMicStore((s) => s.settings.targetVirtualMicId)
  const manualRenderMode = useSideMicStore((s) => s.settings.manualRenderMode)
  const targetVirtualRenderId = useSideMicStore((s) => s.settings.targetVirtualRenderId)
  const devices = useSideMicStore((s) => s.devices)
  const audioStatus = useSideMicStore((s) => s.audioStatus)
  const updateSettings = useSideMicStore((s) => s.updateSettings)
  const setShowRoutingModal = useSideMicStore((s) => s.setShowRoutingModal)
  const updateReady = useSideMicStore((s) => (s.updateState.status === 'ready' ? s.updateState.newVersion : null))
  const updateDownloadPercent = useSideMicStore((s) =>
    s.updateState.status === 'downloading' ? Math.round(downloadRatio(s.updateState) * 100) : null
  )
  const setShowSettingsModal = useSideMicStore((s) => s.setShowSettingsModal)
  const t = useT(language)

  const selectedPair = devices.virtualPairs.find((p) => p.captureDevice.id === targetVirtualMicId)
  const manualDevice = manualRenderMode && targetVirtualRenderId
    ? devices.renderDevices.find((d) => d.id === targetVirtualRenderId)
    : undefined
  const hasVirtualMic = Boolean(selectedPair?.renderDevice || manualDevice)
  const isHealthy = manualDevice
    ? !manualDevice.isMuted && manualDevice.volumeScalar >= 0.5 && !audioStatus.virtualOutError
    : Boolean(selectedPair?.isHealthy && !audioStatus.virtualOutError)

  const status = audioStatus.virtualOutError
    ? 'error'
    : hasVirtualMic && isHealthy
      ? 'ok'
      : hasVirtualMic
        ? 'warn'
        : 'error'
  const statusDot = { ok: 'bg-success', warn: 'bg-warning', error: 'bg-danger' }[status]
  const deviceLabel = shortDeviceName(manualDevice?.friendlyName ?? selectedPair?.captureDevice.friendlyName)
  const statusText = audioStatus.virtualOutError
    ? t.virtualMicIssue
    : status === 'ok'
      ? (deviceLabel ?? t.virtualMicReady)
      : status === 'warn'
        ? t.virtualMicIssue
        : t.virtualMicMissing
  const deviceName = manualDevice?.friendlyName ?? selectedPair?.captureDevice.friendlyName
  const statusTooltip = audioStatus.virtualOutError
    ? t.audioVirtualOutFailed(audioStatus.virtualOutError)
    : deviceName
      ? `${t.audioDevices} · ${deviceName}`
      : t.audioDevices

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
        <SideMicLogo className="w-6 h-6 shrink-0" />
        <span className="font-semibold tracking-tight text-[13.5px] text-primary">SideMic</span>

        <div className="w-px h-4 bg-[var(--border-strong)] mx-1" />

        <button
          type="button"
          onClick={() => setShowRoutingModal(true)}
          title={statusTooltip}
          className="group h-7 pl-2 pr-1.5 rounded-full flex items-center gap-2 text-[12px] text-secondary hover:text-primary bg-elevated/70 border border-subtle hover:border-strong hover:bg-[var(--bg-hover)] active:scale-[0.98] transition-all cursor-pointer min-w-0"
        >
          <Cable className="w-3.5 h-3.5 text-muted shrink-0" />
          <span className="relative flex w-2 h-2 shrink-0">
            {status !== 'ok' && (
              <span className={`absolute inset-0 rounded-full ${statusDot} animate-vox-pulse`} />
            )}
            <span className={`relative w-2 h-2 rounded-full ${statusDot}`} />
          </span>
          <span className="truncate max-w-[260px]">{statusText}</span>
          <ChevronRight className="w-3.5 h-3.5 text-muted group-hover:text-secondary shrink-0" />
        </button>
      </div>

      <div className="flex items-center h-full">
        {updateDownloadPercent !== null && (
          <button
            type="button"
            onClick={() => setShowSettingsModal(true)}
            title={t.updateDownloadingShort(updateDownloadPercent)}
            className="h-7 pl-2 pr-2.5 mr-2 rounded-full text-[12px] text-secondary flex items-center gap-2 cursor-pointer hover-surface hover:text-primary transition-colors"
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
            className="h-7 px-2.5 mr-2 rounded-full text-[12px] font-medium flex items-center gap-1.5 cursor-pointer bg-[var(--accent-soft)] text-accent border border-[var(--accent)]/40 hover:border-[var(--accent)] transition-colors active:scale-95"
          >
            <ArrowUpCircle className="w-3.5 h-3.5" />
            <span>{t.updateTitleButton(updateReady)}</span>
          </button>
        )}
        <button
          type="button"
          onClick={() => void updateSettings({ ttsBarOpen: !ttsBarOpen }, true)}
          title={ttsHotkey ? `${t.ttsToggle} · ${ttsHotkey}` : t.ttsToggle}
          aria-pressed={ttsBarOpen}
          className={`h-7 px-2.5 mr-2 rounded-full text-[12px] font-medium flex items-center gap-1.5 border cursor-pointer transition-all duration-150 active:scale-95 ${
            ttsBarOpen
              ? 'bg-[var(--accent-soft)] text-accent border-[var(--accent)]/45 shadow-xs'
              : 'bg-elevated text-primary border-strong hover:bg-[var(--bg-hover)] hover:border-[var(--accent)]/40'
          }`}
        >
          <MessageSquareText className={`w-3.5 h-3.5 ${ttsBarOpen ? 'text-accent' : 'text-accent/85'}`} />
          <span>{t.ttsShort}</span>
          {ttsBarOpen && <span className="w-1.5 h-1.5 rounded-full bg-[var(--accent)]" />}
        </button>

        <button
          type="button"
          onClick={() => void callSafe(api.minimizeWindow())}
          title={t.winMinimize}
          aria-label={t.winMinimize}
          className="w-11 h-full flex items-center justify-center text-secondary hover-surface hover:text-primary cursor-pointer transition-colors"
        >
          <Minus className="w-4 h-4" strokeWidth={1.5} />
        </button>
        <button
          type="button"
          onClick={() => void callSafe(api.toggleMaximizeWindow())}
          title={t.winMaximize}
          aria-label={t.winMaximize}
          className="w-11 h-full flex items-center justify-center text-secondary hover-surface hover:text-primary cursor-pointer transition-colors"
        >
          <Square className="w-3 h-3" strokeWidth={1.5} />
        </button>
        <button
          type="button"
          onClick={() => void callSafe(api.closeWindow())}
          title={t.winClose}
          aria-label={t.winClose}
          className="w-11 h-full flex items-center justify-center text-secondary hover:bg-[var(--close-hover)] hover:text-white cursor-pointer transition-colors"
        >
          <X className="w-4 h-4" strokeWidth={1.5} />
        </button>
      </div>
    </header>
  )
}
