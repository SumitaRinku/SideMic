import { useEffect, useRef, useState } from 'react'
import { Upload } from 'lucide-react'
import { bridge } from './api/bridge'
import { BrowserView } from './components/BrowserView'
import { ClipEditorDrawer } from './components/ClipEditorDrawer'
import { CloseConfirmModal } from './components/CloseConfirmModal'
import { MixerDock } from './components/MixerDock'
import { TtsBar } from './components/TtsBar'
import { MusicProcessorModal } from './components/MusicProcessorModal'
import { OnboardingWizard } from './components/OnboardingWizard'
import { RoutingSetupModal } from './components/RoutingSetupModal'
import { RemoteApprovalPrompt } from './components/RemoteApprovalPrompt'
import { SettingsModal } from './components/SettingsModal'
import { Sidebar } from './components/Sidebar'
import { SoundboardView } from './components/SoundboardView'
import { TitleBar } from './components/TitleBar'
import { tFor, useT } from './i18n/translations'
import { nearestTextScale, stepTextScale, TEXT_SCALES } from './lib/textScale'
import { usePresence } from './lib/usePresence'
import { useSideMicStore } from './store/useSideMicStore'

export default function App() {
  const init = useSideMicStore((s) => s.init)
  const language = useSideMicStore((s) => s.settings.language)
  const toastMessage = useSideMicStore((s) => s.toastMessage)
  const toastAction = useSideMicStore((s) => s.toastAction)
  const dismissToast = useSideMicStore((s) => s.dismissToast)
  const view = useSideMicStore((s) => s.view)
  const selectedFilter = useSideMicStore((s) => s.selectedFilter)
  const categories = useSideMicStore((s) => s.categories)
  const pushOverlay = useSideMicStore((s) => s.pushOverlay)
  const popOverlay = useSideMicStore((s) => s.popOverlay)
  const [dragActive, setDragActive] = useState(false)
  const dragDepth = useRef(0)
  const { mounted: dragMounted, state: dragState } = usePresence(dragActive, 140)
  const { mounted: toastMounted, state: toastState } = usePresence(Boolean(toastMessage), 150)
  const lastToastRef = useRef<{ message: string; action: typeof toastAction }>({ message: '', action: null })
  if (toastMessage) {
    lastToastRef.current = { message: toastMessage, action: toastAction }
  }
  const shownToast = toastMessage ? { message: toastMessage, action: toastAction } : lastToastRef.current
  const t = useT(language)
  const dropCategory =
    (selectedFilter !== 'all' && selectedFilter !== 'favorites'
      ? categories.find((c) => c.id === selectedFilter)
      : undefined) ?? categories.find((c) => c.id === 'default')
  const dropHintText = dropCategory ? t.dropHintCategory(dropCategory.name) : t.dropHint

  useEffect(() => {
    void init()
  }, [init])

  // Ctrl +/−/0 change the text size, through the saved setting.
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (!e.ctrlKey || e.altKey || e.metaKey || e.defaultPrevented) return
      const { settings, updateSettings, showToast } = useSideMicStore.getState()
      const current = nearestTextScale(settings.textScale)
      let next: number
      if (e.key === '=' || e.key === '+') next = stepTextScale(current, 1)
      else if (e.key === '-' || e.key === '_') next = stepTextScale(current, -1)
      else if (e.key === '0') next = 1
      else return
      e.preventDefault()
      if (next === current) return
      void updateSettings({ textScale: next }, true)
      const tt = tFor(settings.language)
      showToast(tt.fontSizeToast(tt.fontSizes[TEXT_SCALES.indexOf(nearestTextScale(next))], Math.round(next * 100)))
    }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [])

  // Ctrl+O imports audio and Ctrl+, opens settings, unless a dialog is already in front.
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (!(e.ctrlKey || e.metaKey) || e.altKey || e.shiftKey || e.defaultPrevented) return
      const st = useSideMicStore.getState()
      if (st.showRoutingModal || st.showSettingsModal || st.showMusicModal || st.showCloseModal || st.showOnboardingWizard || st.editingClipId) return
      if (e.key.toLowerCase() === 'o') {
        e.preventDefault()
        void st.importClipsDialog()
      } else if (e.key === ',') {
        e.preventDefault()
        st.setShowSettingsModal(true)
      }
    }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [])

  // A drag can be cancelled with Esc or end outside the window without ever firing dragleave on
  // the root, which would leave the overlay stuck on screen.
  useEffect(() => {
    if (!dragActive) return
    pushOverlay()
    const reset = () => {
      dragDepth.current = 0
      setDragActive(false)
    }
    const onKey = (e: KeyboardEvent) => e.key === 'Escape' && reset()
    window.addEventListener('dragend', reset)
    window.addEventListener('blur', reset)
    window.addEventListener('keydown', onKey)
    return () => {
      popOverlay()
      window.removeEventListener('dragend', reset)
      window.removeEventListener('blur', reset)
      window.removeEventListener('keydown', onKey)
    }
  }, [dragActive, pushOverlay, popOverlay])

  const isExternalFileDrag = (e: React.DragEvent) =>
    e.dataTransfer.types.includes('Files') &&
    !e.dataTransfer.types.includes('application/x-sidemic-clip-id')

  return (
    <div
      onDragEnter={(e) => {
        if (!isExternalFileDrag(e)) return
        e.preventDefault()
        dragDepth.current += 1
        setDragActive(true)
      }}
      onDragOver={(e) => {
        if (isExternalFileDrag(e)) e.preventDefault()
      }}
      onDragLeave={(e) => {
        if (!isExternalFileDrag(e)) return
        dragDepth.current = Math.max(0, dragDepth.current - 1)
        if (dragDepth.current === 0) setDragActive(false)
      }}
      onDrop={(e) => {
        if (!isExternalFileDrag(e)) return
        e.preventDefault()
        dragDepth.current = 0
        setDragActive(false)
        if (e.dataTransfer.files?.length > 0) {
          const { selectedFilter, categories } = useSideMicStore.getState()
          const targetCategory =
            selectedFilter !== 'all' && selectedFilter !== 'favorites' && categories.some((c) => c.id === selectedFilter)
              ? selectedFilter
              : 'default'
          bridge.postDroppedFiles(e.dataTransfer.files, targetCategory)
        }
      }}
      className="h-screen w-screen flex flex-col bg-app text-primary overflow-hidden relative"
    >
      <TitleBar />

      {/* The toast anchors to this area, so it always sits just above the dock and TTS bar. */}
      <div className="flex-1 flex min-h-0 overflow-hidden relative">
        <Sidebar />
        <div key={view} className="flex-1 flex min-w-0 overflow-hidden animate-panel-in">
          {view === 'browser' ? <BrowserView /> : <SoundboardView />}
        </div>
        {toastMounted && shownToast.message && (
          <div
            data-state={toastState}
            role="status"
            aria-live="polite"
            className={`vox-toast absolute bottom-4 left-1/2 -translate-x-1/2 z-[45] max-w-[min(560px,calc(100%-32px))] pl-4 pr-3 py-2 rounded-xl bg-elevated border border-strong text-(length:--fs-12-5) font-medium text-primary flex items-center gap-3 [box-shadow:var(--shadow-pop)] ${
              toastState === 'exit' ? 'pointer-events-none' : ''
            }`}
          >
            <span>{shownToast.message}</span>
            {shownToast.action && (
              <button
                type="button"
                onClick={() => {
                  const act = shownToast.action?.onAction
                  dismissToast()
                  act?.()
                }}
                className="h-6 px-2 -my-1 rounded-md text-accent font-semibold hover:bg-[var(--accent-soft)] cursor-pointer transition-colors"
              >
                {shownToast.action.label}
              </button>
            )}
          </div>
        )}
      </div>

      <TtsBar />
      <MixerDock />

      <ClipEditorDrawer />
      <CloseConfirmModal />
      <MusicProcessorModal />
      <RoutingSetupModal />
      <SettingsModal />
      <RemoteApprovalPrompt />
      <OnboardingWizard />

      {dragMounted && (
        <div
          data-state={dragState}
          className="vox-backdrop fixed inset-0 z-50 bg-[var(--scrim)] flex items-center justify-center p-6 pointer-events-none"
        >
          <div className="vox-modal w-full max-w-[420px] h-[220px] rounded-2xl border-2 border-dashed border-[var(--accent)] bg-[color-mix(in_srgb,var(--bg-surface)_92%,transparent)] flex flex-col items-center justify-center gap-3 shadow-[var(--shadow-pop)]" data-state={dragState}>
            <div className="w-14 h-14 rounded-2xl bg-[var(--accent-soft)] flex items-center justify-center">
              <Upload className="w-7 h-7 text-accent" />
            </div>
            <p className="text-(length:--fs-15) font-semibold text-primary">{dropHintText}</p>
          </div>
        </div>
      )}
    </div>
  )
}
