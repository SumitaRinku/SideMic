import { useEffect, useState } from 'react'
import { Upload } from 'lucide-react'
import { bridge } from './api/bridge'
import { ClipEditorDrawer } from './components/ClipEditorDrawer'
import { MixerDock } from './components/MixerDock'
import { OnboardingWizard } from './components/OnboardingWizard'
import { RoutingSetupModal } from './components/RoutingSetupModal'
import { SettingsModal } from './components/SettingsModal'
import { Sidebar } from './components/Sidebar'
import { SoundboardView } from './components/SoundboardView'
import { TitleBar } from './components/TitleBar'
import { useT } from './i18n/translations'
import { useVoxDeckStore } from './store/useVoxDeckStore'

export default function App() {
  const init = useVoxDeckStore((s) => s.init)
  const settings = useVoxDeckStore((s) => s.settings)
  const toastMessage = useVoxDeckStore((s) => s.toastMessage)
  const [dragActive, setDragActive] = useState(false)
  const t = useT(settings.language)

  useEffect(() => {
    void init()
  }, [init])

  const isExternalFileDrag = (e: React.DragEvent) =>
    e.dataTransfer.types.includes('Files') &&
    !e.dataTransfer.types.includes('application/x-voxdeck-clip-id')

  return (
    <div
      onDragOver={(e) => {
        if (isExternalFileDrag(e)) {
          e.preventDefault()
          setDragActive(true)
        }
      }}
      onDragLeave={(e) => {
        if (e.currentTarget === e.target) setDragActive(false)
      }}
      onDrop={(e) => {
        if (isExternalFileDrag(e)) {
          e.preventDefault()
          setDragActive(false)
          if (e.dataTransfer.files?.length > 0) {
            bridge.postDroppedFiles(e.dataTransfer.files)
          }
        }
      }}
      className="h-screen w-screen flex flex-col bg-app text-primary overflow-hidden relative"
    >
      <TitleBar />

      <div className="flex-1 flex min-h-0 overflow-hidden">
        <Sidebar />
        <SoundboardView />
      </div>

      <MixerDock />

      <ClipEditorDrawer />
      <RoutingSetupModal />
      <SettingsModal />
      <OnboardingWizard />

      {dragActive && (
        <div
          onDragLeave={() => setDragActive(false)}
          className="fixed inset-0 z-50 bg-slate-950/80 backdrop-blur-sm border-2 border-dashed border-orange-400 flex flex-col items-center justify-center gap-3 pointer-events-none"
        >
          <div className="w-16 h-16 rounded-2xl bg-orange-500/20 border border-orange-400 flex items-center justify-center">
            <Upload className="w-8 h-8 text-orange-300" />
          </div>
          <p className="text-base font-semibold text-white">{t.dropHint}</p>
        </div>
      )}

      {toastMessage && (
        <div className="fixed bottom-24 left-1/2 -translate-x-1/2 z-50 px-4 py-2 rounded-full bg-elevated border border-strong shadow-xl text-xs font-medium text-primary">
          {toastMessage}
        </div>
      )}
    </div>
  )
}
