import { api } from '../api/bridge'
import { useT } from '../i18n/translations'
import { callSafe } from '../lib/bridgeCall'
import { activeScene } from '../lib/scenes'
import { useSideMicStore } from '../store/useSideMicStore'

/** One-click scene switcher above the mixer; hidden until at least one scene is saved. */
export function SceneBar() {
  const settings = useSideMicStore((s) => s.settings)
  const t = useT(settings.language)
  const showToast = useSideMicStore((s) => s.showToast)
  if (settings.scenes.length === 0) return null
  const active = activeScene(settings)

  const apply = async (id: string, name: string) => {
    if ((await callSafe(api.applyScene(id))) !== undefined) showToast(t.sceneApplied(name))
  }

  return (
    <div className="flex items-center gap-2 min-w-0" role="group" aria-label={t.sceneBar}>
      <span className="text-(length:--fs-12) text-muted shrink-0">{t.sceneBar}</span>
      <div className="seg min-w-0 overflow-x-auto max-w-full">
        {settings.scenes.map((scene) => (
          <button
            key={scene.id}
            type="button"
            onClick={() => void apply(scene.id, scene.name)}
            title={scene.hotkey ? `${scene.name} · ${scene.hotkey}` : scene.name}
            data-active={active?.id === scene.id}
            className="seg-item shrink-0"
          >
            {scene.name}
          </button>
        ))}
      </div>
    </div>
  )
}
