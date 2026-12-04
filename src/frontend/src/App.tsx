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
import { useT } from './i18n/translations'
import { useVoxDeckStore } from './store/useVoxDeckStore'

export default function App() {
  const init = useVoxDeckStore((s) => s.init)
  const language = useVoxDeckStore((s) => s.settings.language)
  const toastMessage = useVoxDeckStore((s) => s.toastMessage)
  const view = useVoxDeckStore((s) => s.view)
  const [dragActive, setDragActive] = useState(false)
  const dragDepth = useRef(0)
  const t = useT(language)

  useEffect(() => {
    void init()
  }, [init])

  // A drag can be cancelled with Esc or end outside the window without ever firing dragleave on
  // the root, which would leave the overlay stuck on screen.
  useEffect(() => {
    if (!dragActive) return
    const reset = () => {
      dragDepth.current = 0
      setDragActive(false)
    }
    const onKey = (e: KeyboardEvent) => e.key === 'Escape' && reset()
    window.addEventListener('dragend', reset)
    window.addEventListener('blur', reset)
    window.addEventListener('keydown', onKey)
    return () => {
      window.removeEventListener('dragend', reset)
      window.removeEventListener('blur', reset)
      window.removeEventListener('keydown', onKey)
    }
  }, [dragActive])

  const isExternalFileDrag = (e: React.DragEvent) =>
    e.dataTransfer.types.includes('Files') &&
    !e.dataTransfer.types.includes('application/x-voxdeck-clip-id')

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
          bridge.postDroppedFiles(e.dataTransfer.files)
        }
      }}
      className="h-screen w-screen flex flex-col bg-app text-primary overflow-hidden relative"
    >
      <TitleBar />

      <div className="flex-1 flex min-h-0 overflow-hidden">
        <Sidebar />
        {view === 'browser' ? <BrowserView /> : <SoundboardView />}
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

      {dragActive && (
        <div className="fixed inset-0 z-50 bg-slate-950/80 border-2 border-dashed border-orange-400 flex flex-col items-center justify-center gap-3 pointer-events-none">
          <div className="w-16 h-16 rounded-2xl bg-orange-500/20 border border-orange-400 flex items-center justify-center">
            <Upload className="w-8 h-8 text-orange-300" />
          </div>
          <p className="text-base font-semibold text-white">{t.dropHint}</p>
        </div>
      )}

      {toastMessage && (
        <div className="fixed bottom-24 left-1/2 -translate-x-1/2 z-50 px-4 py-2 rounded-full bg-elevated border border-strong shadow-xl text-xs font-medium text-primary animate-toast-in">
          {toastMessage}
        </div>
      )}
    </div>
  )
}
