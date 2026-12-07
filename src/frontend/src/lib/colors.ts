import { useSideMicStore } from '../store/useSideMicStore'
import type { Category, SoundClip } from '../types/sidemic'

export const NEUTRAL_COLOR = '#8E9AAF'

/**
 * Category colors, kept in step with ClipColors.Palette on the native side. Hues stay clear of the interface's own
 * signals (orange accent, red stop / on-air, amber warning, green OK), so a sound's color never reads as a status.
 */
export const PALETTE = ['#8E9AAF', '#4F97C8', '#2BAEC4', '#8B7CF6', '#D45DB0', '#9BBF3A', '#A99178'] as const

/** The color for a new category: the palette in order, leaving neutral grey to the default category. */
export function nextCategoryColor(existingCount: number): string {
  return PALETTE[1 + (existingCount % (PALETTE.length - 1))]
}

/** A sound's own color if it has one, else its category's (an empty color means "follow the category"). */
export function resolveClipColor(clip: Pick<SoundClip, 'color' | 'categoryId'>, categories: Category[]): string {
  if (clip.color) return clip.color
  return categories.find((c) => c.id === clip.categoryId)?.color || NEUTRAL_COLOR
}

export function useClipColor(clip: Pick<SoundClip, 'color' | 'categoryId'>): string {
  const categoryColor = useSideMicStore((s) => s.categories.find((c) => c.id === clip.categoryId)?.color)
  return clip.color || categoryColor || NEUTRAL_COLOR
}
