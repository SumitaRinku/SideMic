import type { AppSettings, SceneProfile } from '../types/sidemic'

/** True when every setting the scene stores still has the saved value. */
export function sceneMatches(scene: SceneProfile, settings: AppSettings): boolean {
  const current = settings as unknown as Record<string, unknown>
  return Object.entries(scene.values).every(([name, saved]) => {
    // The native side stores PascalCase property names; the page uses camelCase.
    const key = name.charAt(0).toLowerCase() + name.slice(1)
    return !(key in current) || current[key] === saved
  })
}

/** The scene last applied, as long as nothing it stores was changed by hand since. */
export function activeScene(settings: AppSettings): SceneProfile | undefined {
  if (!settings.activeSceneId) return undefined
  const scene = settings.scenes.find((s) => s.id === settings.activeSceneId)
  return scene && sceneMatches(scene, settings) ? scene : undefined
}
