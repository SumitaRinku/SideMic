import { useEffect, useRef, useState } from 'react'
import { Check, Plus, RefreshCw, Trash2 } from 'lucide-react'
import { api } from '../api/bridge'
import { callSafe } from '../lib/bridgeCall'
import { findSceneHotkeyConflict } from '../lib/hotkeyConflicts'
import { activeScene } from '../lib/scenes'
import { useT } from '../i18n/translations'
import { useSideMicStore } from '../store/useSideMicStore'
import { HotkeyInput } from './HotkeyInput'
import { Section } from './ui'

const MAX_NAME = 24

/** Settings page for scenes: one-click sound setups such as "gaming" or "meeting". */
export function SceneSettings() {
  const settings = useSideMicStore((s) => s.settings)
  const clips = useSideMicStore((s) => s.clips)
  const categories = useSideMicStore((s) => s.categories)
  const showToast = useSideMicStore((s) => s.showToast)
  const t = useT(settings.language)
  const [name, setName] = useState('')
  const [confirmDeleteId, setConfirmDeleteId] = useState<string | null>(null)
  const confirmTimer = useRef<number | undefined>(undefined)
  const active = activeScene(settings)

  useEffect(() => () => window.clearTimeout(confirmTimer.current), [])

  const save = async () => {
    const trimmed = name.trim()
    if (!trimmed) return
    if ((await callSafe(api.saveScene(trimmed))) !== undefined) {
      setName('')
      showToast(t.sceneSaved(trimmed))
    }
  }

  const overwrite = async (id: string, sceneName: string) => {
    if ((await callSafe(api.saveScene(sceneName, id))) !== undefined) showToast(t.sceneUpdated(sceneName))
  }

  const rename = (id: string, current: string, next: string) => {
    const trimmed = next.trim()
    if (trimmed && trimmed !== current) void callSafe(api.updateScene(id, { name: trimmed }))
  }

  return (
    <Section title={t.scenes} help={t.scenesHelp}>
      {settings.scenes.length === 0 ? (
        <p className="text-(length:--fs-12) text-muted py-1">{t.sceneNone}</p>
      ) : (
        <div className="flex flex-col gap-1">
          {settings.scenes.map((scene) => {
            const isActive = active?.id === scene.id
            const modified = !isActive && settings.activeSceneId === scene.id
            return (
              <div
                key={scene.id}
                className={`flex items-center gap-2 min-h-11 px-2 -mx-2 rounded-md ${isActive ? 'bg-[var(--bg-hover)]' : ''}`}
              >
                <span className="w-4 shrink-0 text-accent">{isActive && <Check className="w-3.5 h-3.5" />}</span>
                <input
                  key={scene.name}
                  defaultValue={scene.name}
                  maxLength={MAX_NAME}
                  aria-label={t.sceneRename}
                  onBlur={(e) => rename(scene.id, scene.name, e.target.value)}
                  onKeyDown={(e) => e.key === 'Enter' && !e.nativeEvent.isComposing && e.currentTarget.blur()}
                  className="field h-8 flex-1 min-w-0 select-text"
                />
                {modified && (
                  <span title={t.sceneAdjustedTip} className="text-(length:--fs-11) text-muted shrink-0">
                    {t.sceneAdjusted}
                  </span>
                )}
                <HotkeyInput
                  width={140}
                  value={scene.hotkey}
                  conflictLabel={findSceneHotkeyConflict(scene.hotkey, scene.id, settings, clips, categories, t)}
                  onChange={(hotkey) => void callSafe(api.updateScene(scene.id, { hotkey }))}
                />
                {!isActive && (
                  <button
                    type="button"
                    onClick={() => void callSafe(api.applyScene(scene.id))}
                    className="btn btn-outline h-7 shrink-0"
                  >
                    {t.sceneApply}
                  </button>
                )}
                <button
                  type="button"
                  onClick={() => void overwrite(scene.id, scene.name)}
                  title={t.sceneOverwrite}
                  aria-label={t.sceneOverwrite}
                  className="icon-btn"
                >
                  <RefreshCw className="w-3.5 h-3.5" />
                </button>
                <button
                  type="button"
                  onClick={() => {
                    if (confirmDeleteId !== scene.id) {
                      setConfirmDeleteId(scene.id)
                      window.clearTimeout(confirmTimer.current)
                      confirmTimer.current = window.setTimeout(
                        () => setConfirmDeleteId((cur) => (cur === scene.id ? null : cur)),
                        3000,
                      )
                      return
                    }
                    window.clearTimeout(confirmTimer.current)
                    setConfirmDeleteId(null)
                    void callSafe(api.deleteScene(scene.id))
                  }}
                  title={confirmDeleteId === scene.id ? t.ttsRemoveConfirm : t.ttsRemove}
                  className={confirmDeleteId === scene.id ? 'btn btn-danger h-7 text-(length:--fs-11-5)' : 'icon-btn'}
                >
                  <Trash2 className="w-3.5 h-3.5" />
                  {confirmDeleteId === scene.id && <span>{t.ttsRemoveConfirm}</span>}
                </button>
              </div>
            )
          })}
        </div>
      )}
      <div className="flex gap-2 pt-2">
        <input
          value={name}
          maxLength={MAX_NAME}
          onChange={(e) => setName(e.target.value)}
          onKeyDown={(e) => e.key === 'Enter' && !e.nativeEvent.isComposing && void save()}
          placeholder={t.sceneName}
          className="field h-8 flex-1 min-w-0 select-text"
        />
        <button type="button" onClick={() => void save()} disabled={!name.trim()} className="btn btn-outline h-8">
          <Plus className="w-3.5 h-3.5" />
          <span>{t.sceneSaveCurrent}</span>
        </button>
      </div>
    </Section>
  )
}
