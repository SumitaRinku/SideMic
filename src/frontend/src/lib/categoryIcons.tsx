import {
  Bell,
  Clapperboard,
  Coffee,
  Drum,
  Flame,
  Folder,
  Gamepad2,
  Ghost,
  Heart,
  Laugh,
  Megaphone,
  MessageCircle,
  Mic,
  Music,
  PartyPopper,
  Radio,
  Skull,
  Swords,
  Trophy,
  Zap,
  type LucideIcon,
} from 'lucide-react'
import type { Category } from '../types/sidemic'
import { PALETTE } from './palette'

const [Slate, Blue, Cyan, Violet, Pink, Lime, Sand] = PALETTE

/** The icons a category can wear, by the name stored in the library. */
export const CATEGORY_ICONS: Record<string, LucideIcon> = {
  folder: Folder,
  music: Music,
  gamepad: Gamepad2,
  laugh: Laugh,
  mic: Mic,
  message: MessageCircle,
  megaphone: Megaphone,
  bell: Bell,
  drum: Drum,
  party: PartyPopper,
  zap: Zap,
  flame: Flame,
  heart: Heart,
  ghost: Ghost,
  skull: Skull,
  swords: Swords,
  trophy: Trophy,
  film: Clapperboard,
  radio: Radio,
  coffee: Coffee,
}

export const CATEGORY_ICON_NAMES = Object.keys(CATEGORY_ICONS)

/** Each icon's color, which its category and the category's sounds take on; kept in step with ClipColors.cs. */
export const CATEGORY_ICON_COLORS: Record<string, string> = {
  folder: Slate, music: Violet, gamepad: Blue, laugh: Pink, mic: Cyan,
  message: Blue, megaphone: Sand, bell: Lime, drum: Sand, party: Pink,
  zap: Lime, flame: Sand, heart: Pink, ghost: Violet, skull: Slate,
  swords: Blue, trophy: Lime, film: Violet, radio: Cyan, coffee: Sand,
}

/** Icons for the built-in categories until the user picks one. */
const BUILT_IN: Record<string, string> = { default: 'folder', gaming: 'gamepad', bgm: 'music' }

export function categoryIconName(cat: Pick<Category, 'id' | 'icon'>): string {
  if (cat.icon && CATEGORY_ICONS[cat.icon]) return cat.icon
  return BUILT_IN[cat.id] ?? 'folder'
}

export function categoryColor(cat: Pick<Category, 'id' | 'icon'>): string {
  return CATEGORY_ICON_COLORS[categoryIconName(cat)]
}

/** The category's icon, drawn in the category's color. */
export function CategoryIcon({ cat, className = 'w-4 h-4' }: { cat: Pick<Category, 'id' | 'icon'>; className?: string }) {
  const name = categoryIconName(cat)
  const Icon = CATEGORY_ICONS[name]
  return <Icon className={className} style={{ color: CATEGORY_ICON_COLORS[name] }} aria-hidden />
}
