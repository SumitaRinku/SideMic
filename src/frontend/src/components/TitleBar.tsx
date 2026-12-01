import { AudioWaveform, Languages, Minus, Moon, Square, Sun, Volume2, AlertTriangle, X } from 'lucide-react'
import { api } from '../api/bridge'
import { useT } from '../i18n/translations'
import { useVoxDeckStore } from '../store/useVoxDeckStore'

export function TitleBar() {
  const settings = useVoxDeckStore((s) => s.settings)
  const devices = useVoxDeckStore((s) => s.devices)
  const updateSettings = useVoxDeckStore((s) => s.updateSettings)
  const setShowRoutingModal = useVoxDeckStore((s) => s.setShowRoutingModal)
  const t = useT(settings.language)

  const selectedPair = devices.virtualPairs.find(
    (p) => p.captureDevice.id === settings.targetVirtualMicId
  )
  const hasVirtualMic = Boolean(selectedPair?.renderDevice || (settings.manualRenderMode && settings.targetVirtualRenderId))
  const isHealthy = selectedPair ? selectedPair.isHealthy : false

  return (
    <header
      onMouseDown={(e) => {
        if ((e.target as HTMLElement).closest('button')) return
        if (e.button === 0) void api.startWindowDrag()
      }}
      onDoubleClick={(e) => {
        if ((e.target as HTMLElement).closest('button')) return
        void api.toggleMaximizeWindow()
      }}
      className="h-12 px-4 flex items-center justify-between border-b border-subtle bg-surface shrink-0 select-none"
    >
      {/* Brand */}
      <div className="flex items-center gap-3">
        <div className="w-7 h-7 rounded-lg bg-gradient-to-br from-indigo-500 to-emerald-500 flex items-center justify-center shadow-sm shadow-indigo-500/30">
          <AudioWaveform className="w-4 h-4 text-white" />
        </div>
        <div className="flex items-baseline gap-2">
          <span className="font-bold tracking-tight text-sm text-primary">VoxDeck</span>
          <span className="text-[11px] text-muted hidden sm:inline">{t.appTagline}</span>
        </div>

        {/* Live Virtual Mic Status Pill */}
        <button
          type="button"
          onClick={() => setShowRoutingModal(true)}
          className={`ml-2 flex items-center gap-2 px-3 py-1 rounded-full text-xs font-medium border transition-colors cursor-pointer ${
            hasVirtualMic && isHealthy
              ? 'bg-emerald-500/10 border-emerald-500/30 text-emerald-400 hover:bg-emerald-500/20'
              : hasVirtualMic
                ? 'bg-amber-500/10 border-amber-500/30 text-amber-400 hover:bg-amber-500/20'
                : 'bg-rose-500/10 border-rose-500/30 text-rose-400 hover:bg-rose-500/20'
          }`}
        >
          {hasVirtualMic && isHealthy ? (
            <>
              <span className="w-2 h-2 rounded-full bg-emerald-400 animate-pulse" />
              <Volume2 className="w-3.5 h-3.5" />
              <span className="max-w-[240px] truncate">
                {selectedPair?.captureDevice.friendlyName ?? t.virtualMicReady}
              </span>
            </>
          ) : (
            <>
              <AlertTriangle className="w-3.5 h-3.5" />
              <span>{hasVirtualMic ? t.virtualMicIssue : t.virtualMicMissing}</span>
            </>
          )}
        </button>
      </div>

      {/* Right controls */}
      <div className="flex items-center gap-1.5">
        <button
          type="button"
          onClick={() =>
            void updateSettings({ language: settings.language === 'zh-CN' ? 'en-US' : 'zh-CN' })
          }
          title="切换语言 / Switch Language"
          className="h-7 px-2.5 rounded-md text-xs font-medium text-secondary hover-surface hover:text-primary flex items-center gap-1 cursor-pointer"
        >
          <Languages className="w-3.5 h-3.5" />
          <span>{settings.language === 'zh-CN' ? '中' : 'EN'}</span>
        </button>

        <button
          type="button"
          onClick={() =>
            void updateSettings({ theme: settings.theme === 'dark' ? 'light' : 'dark' })
          }
          title="切换深浅主题"
          className="w-7 h-7 rounded-md flex items-center justify-center text-secondary hover-surface hover:text-primary cursor-pointer"
        >
          {settings.theme === 'dark' ? <Sun className="w-3.5 h-3.5" /> : <Moon className="w-3.5 h-3.5" />}
        </button>

        <div className="w-px h-4 bg-white/10 mx-1" />

        <button
          type="button"
          onClick={() => void api.minimizeWindow()}
          className="w-8 h-7 rounded-md flex items-center justify-center text-secondary hover-surface hover:text-primary cursor-pointer"
        >
          <Minus className="w-3.5 h-3.5" />
        </button>
        <button
          type="button"
          onClick={() => void api.toggleMaximizeWindow()}
          className="w-8 h-7 rounded-md flex items-center justify-center text-secondary hover-surface hover:text-primary cursor-pointer"
        >
          <Square className="w-3 h-3" />
        </button>
        <button
          type="button"
          onClick={() => void api.closeWindow()}
          className="w-8 h-7 rounded-md flex items-center justify-center text-secondary hover:bg-rose-500/85 hover:text-white cursor-pointer"
        >
          <X className="w-3.5 h-3.5" />
        </button>
      </div>
    </header>
  )
}
