import { categoryColor } from './categoryIcons'
import { useSideMicStore } from '../store/useSideMicStore'
import type { Category, SoundClip } from '../types/sidemic'
import { NEUTRAL_COLOR } from './palette'

export { NEUTRAL_COLOR, PALETTE } from './palette'

/** A sound's own color if it has one, else its category's, which is the color of the category's icon. */
export function resolveClipColor(clip: Pick<SoundClip, 'color' | 'categoryId'>, categories: Category[]): string {
  if (clip.color) return clip.color
  const cat = categories.find((c) => c.id === clip.categoryId)
  return cat ? categoryColor(cat) : NEUTRAL_COLOR
}

export function useClipColor(clip: Pick<SoundClip, 'color' | 'categoryId'>): string {
  const cat = useSideMicStore((s) => s.categories.find((c) => c.id === clip.categoryId))
  if (clip.color) return clip.color
  return cat ? categoryColor(cat) : NEUTRAL_COLOR
}
