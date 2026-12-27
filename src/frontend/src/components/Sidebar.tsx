import { useEffect, useMemo, useRef, useState } from 'react'
import {
  FolderPlus,
  Globe,
  Headphones,
  Keyboard,
  Layers,
  MoreHorizontal,
  PackageOpen,
  PackagePlus,
  Pencil,
  Plus,
  Settings,
  Sparkles,
  Star,
  Trash2,
  Volume2,
} from 'lucide-react'
import { useT } from '../i18n/translations'
import { CATEGORY_ICON_COLORS, CATEGORY_ICONS, CATEGORY_ICON_NAMES, CategoryIcon, categoryColor, categoryIconName } from '../lib/categoryIcons'
import { findCategoryHotkeyConflict } from '../lib/hotkeyConflicts'
import { useSideMicStore } from '../store/useSideMicStore'
import type { Category } from '../types/sidemic'
import { HotkeyInput } from './HotkeyInput'
import { Popover } from './Popover'
import { Collapse } from './ui'


const menuItem =
  'w-full h-8 px-2.5 rounded-md flex items-center gap-2.5 text-(length:--fs-12-5) text-primary hover-surface cursor-pointer'

/** Rename, hotkey, export and delete for one category, behind a single button. */
function CategoryMenu({ cat, onRename }: { cat: Category; onRename: () => void }) {
  const language = useSideMicStore((s) => s.settings.language)
  const settings = useSideMicStore((s) => s.settings)
  const clips = useSideMicStore((s) => s.clips)
  const categories = useSideMicStore((s) => s.categories)
  const updateCategory = useSideMicStore((s) => s.updateCategory)
  const deleteCategory = useSideMicStore((s) => s.deleteCategory)
  const exportPack = useSideMicStore((s) => s.exportPack)
  const [confirmDelete, setConfirmDelete] = useState(false)
  const confirmTimer = useRef<number | undefined>(undefined)
  const t = useT(language)

  useEffect(() => () => window.clearTimeout(confirmTimer.current), [])

  const conflict = useMemo(
    () => findCategoryHotkeyConflict(cat.hotkey, cat.id, settings, clips, categories, t),
    [cat.hotkey, cat.id, clips, categories, settings, t]
  )

  return (
    <Popover
      width={268}
      align="start"
      onOpenChange={(open) => {
        if (!open) {
          setConfirmDelete(false)
          window.clearTimeout(confirmTimer.current)
        }
      }}
      trigger={({ open, toggle, ref }) => (
        <button
          ref={ref}
          type="button"
          title={t.categoryMore}
          aria-expanded={open}
          onClick={(e) => {
            e.stopPropagation()
            toggle()
          }}
          onDoubleClick={(e) => e.stopPropagation()}
          className={`h-5 items-center justify-center rounded text-muted hover:text-primary cursor-pointer flex overflow-hidden transition-all duration-150 ${
            open ? 'w-5 opacity-100' : 'w-0 opacity-0 group-hover:w-5 group-hover:opacity-100 group-focus-within:w-5 group-focus-within:opacity-100'
          }`}
        >
          <MoreHorizontal className="w-3.5 h-3.5" />
        </button>
      )}
    >
      {(close) => (
      /* Clicks inside must not select the category row underneath. */
      <div onClick={(e) => e.stopPropagation()} className="-m-2 flex flex-col">
        <div className="px-2.5 pt-1.5 pb-1 text-(length:--fs-11) text-muted truncate">{cat.name}</div>
        <button type="button" onClick={() => { close(); onRename() }} className={menuItem}>
          <Pencil className="w-3.5 h-3.5 text-secondary" />
          <span>{t.renameCategory}</span>
        </button>
        <button type="button" onClick={() => { close(); void exportPack(cat.id) }} className={menuItem}>
          <PackageOpen className="w-3.5 h-3.5 text-secondary" />
          <span>{t.exportPack}</span>
        </button>
        <div className="px-2.5 pt-2 pb-1 flex flex-col gap-1.5">
          <span className="text-(length:--fs-11-5) text-muted">{t.categoryIcon}</span>
          <IconPicker
            value={categoryIconName(cat)}
            label={t.categoryIcon}
            iconNames={t.categoryIconNames}
            onChange={(icon) => void updateCategory({ ...cat, icon, color: CATEGORY_ICON_COLORS[icon] })}
          />
        </div>
        <div className="px-2.5 pt-2 pb-1.5 flex flex-col gap-1.5">
          <span className="text-(length:--fs-11-5) text-muted">{t.categoryHotkey}</span>
          <HotkeyInput
            value={cat.hotkey ?? ''}
            onChange={(hotkey) => void updateCategory({ ...cat, hotkey })}
            conflictLabel={conflict}
            block
          />
        </div>
        {cat.id !== 'default' && (
          <>
            <div className="my-1 mx-1 border-t border-subtle" />
            <button
              type="button"
              onClick={() => {
                if (!confirmDelete) {
                  setConfirmDelete(true)
                  window.clearTimeout(confirmTimer.current)
                  confirmTimer.current = window.setTimeout(() => setConfirmDelete(false), 3000)
                  return
                }
                setConfirmDelete(false)
                window.clearTimeout(confirmTimer.current)
                close()
                void deleteCategory(cat.id)
              }}
              className={`w-full h-8 px-2.5 rounded-md flex items-center gap-2.5 text-(length:--fs-12-5) cursor-pointer ${
                confirmDelete ? 'bg-danger-soft text-danger font-medium' : 'text-danger hover:bg-danger-soft'
              }`}
            >
              <Trash2 className="w-3.5 h-3.5" />
              <span className="truncate">{confirmDelete ? t.deleteCategoryConfirm : t.deleteCategory}</span>
            </button>
          </>
        )}
      </div>
      )}
    </Popover>
  )
}

/** A grid of the category icons; the current one is highlighted. */
function IconPicker({
  value,
  label,
  iconNames,
  onChange,
}: {
  value: string
  label: string
  iconNames: Record<string, string>
  onChange: (icon: string) => void
}) {
  return (
    <div role="radiogroup" aria-label={label} className="grid grid-cols-7 gap-0.5">
      {CATEGORY_ICON_NAMES.map((name) => {
        const Icon = CATEGORY_ICONS[name]
        const checked = name === value
        const localizedName = iconNames[name] ?? name
        return (
          <button
            key={name}
            type="button"
            role="radio"
            aria-checked={checked}
            aria-label={localizedName}
            title={localizedName}
            onClick={() => onChange(name)}
            style={{ color: CATEGORY_ICON_COLORS[name] }}
            className={`h-7 rounded-md flex items-center justify-center cursor-pointer transition-colors ${
              checked ? 'bg-[var(--bg-hover)] ring-1 ring-[var(--border-strong)]' : 'hover-surface opacity-75 hover:opacity-100'
            }`}
          >
            <Icon className="w-3.5 h-3.5" />
          </button>
        )
      })}
    </div>
  )
}

// The selected row carries a short lit bar on its left edge, in the category's colour.
const navItem = (active: boolean) =>
  `relative w-full h-8 pl-2.5 pr-2.5 rounded-lg text-(length:--fs-12-5) flex items-center justify-between transition-colors cursor-pointer before:absolute before:left-0 before:top-2 before:bottom-2 before:w-[3px] before:rounded-full before:bg-[var(--nav-color,var(--accent))] before:transition-opacity ${
    active
      ? 'bg-[var(--bg-hover)] text-primary font-medium before:opacity-100'
      : 'text-secondary hover-surface hover:text-primary before:opacity-0'
  }`

export function Sidebar() {
  const language = useSideMicStore((s) => s.settings.language)
  const categories = useSideMicStore((s) => s.categories)
  const clips = useSideMicStore((s) => s.clips)
  const selectedFilter = useSideMicStore((s) => (s.view === 'soundboard' ? s.selectedFilter : ''))
  const setSelectedFilter = useSideMicStore((s) => s.setSelectedFilter)
  const importClipsDialog = useSideMicStore((s) => s.importClipsDialog)
  const generateDemoClips = useSideMicStore((s) => s.generateDemoClips)
  const createCategory = useSideMicStore((s) => s.createCategory)
  const importPack = useSideMicStore((s) => s.importPack)
  const scopeHotkeys = useSideMicStore((s) => s.settings.scopeHotkeysToCategory)
  const hotkeyCategoryId = useSideMicStore((s) => s.settings.hotkeyCategoryId)
  const renameCategory = useSideMicStore((s) => s.renameCategory)
  const updateClip = useSideMicStore((s) => s.updateClip)
  const setShowSettingsModal = useSideMicStore((s) => s.setShowSettingsModal)
  const openBrowser = useSideMicStore((s) => s.openBrowser)
  const browserIsOpen = useSideMicStore((s) => s.browserState.isOpen)
  const view = useSideMicStore((s) => s.view)
  const browserMixEnabled = useSideMicStore((s) => s.settings.browserMixEnabled)

  const [addingCat, setAddingCat] = useState(false)
  const [newCatName, setNewCatName] = useState('')
  const [dragOverCatId, setDragOverCatId] = useState<string | null>(null)
  const [renamingId, setRenamingId] = useState<string | null>(null)
  const [renameText, setRenameText] = useState('')
  const t = useT(language)

  const { favoriteCount, categoryCounts } = useMemo(() => {
    const counts = new Map<string, number>()
    let favs = 0
    for (const c of clips) {
      if (c.favorite) favs++
      counts.set(c.categoryId, (counts.get(c.categoryId) ?? 0) + 1)
    }
    return { favoriteCount: favs, categoryCounts: counts }
  }, [clips])

  const handleCreateCategory = async (e: React.FormEvent) => {
    e.preventDefault()
    const trimmed = newCatName.trim()
    if (!trimmed) return
    await createCategory(trimmed)
    setNewCatName('')
    setAddingCat(false)
  }

  const handleDropClipToCategory = async (e: React.DragEvent, categoryId: string) => {
    e.preventDefault()
    setDragOverCatId(null)
    const clipId = e.dataTransfer.getData('application/x-sidemic-clip-id')
    if (!clipId) return
    const clip = clips.find((c) => c.id === clipId)
    // Only the category changes: a sound that follows its category takes the new color by itself,
    // and one the user colored keeps that color.
    if (clip && clip.categoryId !== categoryId) {
      await updateClip({ ...clip, categoryId })
    }
  }

  return (
    <aside className="w-[188px] lg:w-[220px] shrink-0 border-r border-subtle bg-surface flex flex-col select-none">
      <div className="p-3 space-y-2">
        <button type="button" onClick={() => void importClipsDialog()} title={`${t.importAudio} (Ctrl+O)`} className="btn btn-primary w-full h-8">
          <Plus className="w-4 h-4 shrink-0" />
          <span className="truncate">{t.importAudio}</span>
        </button>
        {clips.length === 0 && (
          <button type="button" onClick={() => void generateDemoClips()} className="btn btn-outline w-full h-8">
            <Sparkles className="w-3.5 h-3.5 text-accent shrink-0" />
            <span className="truncate">{t.generateDemos}</span>
          </button>
        )}
      </div>

      <div className="flex-1 overflow-y-auto px-3 pb-3 space-y-5">
        <div className="space-y-0.5">
          <button
            type="button"
            onClick={() => setSelectedFilter('all')}
            aria-current={selectedFilter === 'all' ? 'page' : undefined}
            className={navItem(selectedFilter === 'all')}
          >
            <span className="flex items-center gap-2.5 min-w-0">
              <Layers className={`w-4 h-4 shrink-0 ${selectedFilter === 'all' ? 'text-accent' : 'text-muted'}`} />
              <span className="truncate">{t.allSounds}</span>
            </span>
            <span className="text-(length:--fs-11) text-muted tnum shrink-0">{clips.length}</span>
          </button>

          <button
            type="button"
            onClick={() => setSelectedFilter('favorites')}
            aria-current={selectedFilter === 'favorites' ? 'page' : undefined}
            style={{ '--nav-color': 'var(--warning)' } as React.CSSProperties}
            className={navItem(selectedFilter === 'favorites')}
          >
            <span className="flex items-center gap-2.5 min-w-0">
              <Star className={`w-4 h-4 shrink-0 ${selectedFilter === 'favorites' ? 'text-warning' : 'text-muted'}`} />
              <span className="truncate">{t.favorites}</span>
            </span>
            <span className="text-(length:--fs-11) text-muted tnum shrink-0">{favoriteCount}</span>
          </button>
        </div>

        <div className="space-y-1">
          <div className="pl-2.5 pr-0.5 h-6 flex items-center justify-between">
            <span className="section-label">{t.categories}</span>
            <span className="flex items-center">
              <button type="button" onClick={() => void importPack()} title={t.importPack} className="icon-btn w-6 h-6">
                <PackagePlus className="w-3.5 h-3.5" />
              </button>
              <button type="button" onClick={() => setAddingCat((v) => !v)} title={t.newCategory} className="icon-btn w-6 h-6">
                <FolderPlus className="w-3.5 h-3.5" />
              </button>
            </span>
          </div>

          <Collapse open={addingCat}>
            <form onSubmit={(e) => void handleCreateCategory(e)} className="pb-1">
              <input
                autoFocus
                value={newCatName}
                onChange={(e) => setNewCatName(e.target.value)}
                onBlur={() => {
                  if (!newCatName.trim()) setAddingCat(false)
                }}
                onKeyDown={(e) => {
                  if (e.key === 'Escape') {
                    setNewCatName('')
                    setAddingCat(false)
                  }
                }}
                placeholder={t.categoryPlaceholder}
                className="field w-full h-8"
              />
            </form>
          </Collapse>

          <div className="space-y-0.5">
            {categories.map((cat) => {
              const count = categoryCounts.get(cat.id) ?? 0
              const active = selectedFilter === cat.id
              const isDropTarget = dragOverCatId === cat.id

              if (renamingId === cat.id) {
                const finish = (commit: boolean) => {
                  if (commit) void renameCategory(cat.id, renameText)
                  setRenamingId(null)
                }
                return (
                  <form
                    key={cat.id}
                    onSubmit={(e) => {
                      e.preventDefault()
                      finish(true)
                    }}
                  >
                    <input
                      autoFocus
                      value={renameText}
                      onChange={(e) => setRenameText(e.target.value)}
                      onFocus={(e) => e.currentTarget.select()}
                      onBlur={() => finish(true)}
                      onKeyDown={(e) => {
                        if (e.key === 'Escape') {
                          e.preventDefault()
                          finish(false)
                        }
                      }}
                      maxLength={40}
                      aria-label={t.renameCategory}
                      className="field w-full h-8"
                    />
                  </form>
                )
              }

              const startRename = () => {
                setRenameText(cat.name)
                setRenamingId(cat.id)
              }

              return (
                <div
                  key={cat.id}
                  onDragOver={(e) => {
                    if (e.dataTransfer.types.includes('application/x-sidemic-clip-id')) {
                      e.preventDefault()
                      setDragOverCatId(cat.id)
                    }
                  }}
                  onDragLeave={(e) => {
                    if (!e.currentTarget.contains(e.relatedTarget as Node)) setDragOverCatId(null)
                  }}
                  onDrop={(e) => void handleDropClipToCategory(e, cat.id)}
                  onClick={() => setSelectedFilter(cat.id)}
                  onDoubleClick={() => startRename()}
                  role="button"
                  tabIndex={0}
                  aria-current={active ? 'page' : undefined}
                  onKeyDown={(e) => {
                    if (e.target !== e.currentTarget) return
                    if (e.key === 'Enter' || e.key === ' ') {
                      e.preventDefault()
                      setSelectedFilter(cat.id)
                    } else if (e.key === 'F2') {
                      e.preventDefault()
                      startRename()
                    }
                  }}
                  style={{ '--nav-color': categoryColor(cat) } as React.CSSProperties}
                  className={`group ${navItem(active)} ${
                    isDropTarget ? '!bg-[var(--accent-soft)] ring-1 ring-[var(--accent)]' : ''
                  }`}
                >
                  <span className="flex items-center gap-2.5 min-w-0">
                    <CategoryIcon cat={cat} className="w-4 h-4 shrink-0" />
                    <span
                      className="truncate"
                      title={`${cat.name}
${t.renameHint}`}
                    >
                      {cat.name}
                    </span>
                  </span>

                  <span className="flex items-center gap-0.5 shrink-0">
                    {scopeHotkeys && cat.id === hotkeyCategoryId && (
                      <span title={t.currentPage} className="text-muted group-hover:hidden">
                        <Keyboard className="w-3 h-3" />
                      </span>
                    )}
                    <CategoryMenu cat={cat} onRename={startRename} />
                    <span className="min-w-5 text-right text-(length:--fs-11) text-muted tnum">{count}</span>
                  </span>
                </div>
              )
            })}
          </div>
        </div>
      </div>

      <div className="p-3 border-t border-subtle space-y-0.5">
        <button
          type="button"
          onClick={() => void openBrowser()}
          title={t.browserOpenHint}
          className={navItem(view === 'browser')}
        >
          <span className="flex items-center gap-2.5 min-w-0">
            <Globe className={`w-4 h-4 shrink-0 ${view === 'browser' ? 'text-accent' : 'text-muted'}`} />
            <span className="truncate">{t.webBrowser}</span>
          </span>
          {browserIsOpen && (
            <span title={browserMixEnabled ? t.browserMixOn : t.browserMixOff} className="shrink-0">
              {browserMixEnabled ? (
                <Volume2 className="w-3.5 h-3.5 text-accent" />
              ) : (
                <Headphones className="w-3.5 h-3.5 text-muted" />
              )}
            </span>
          )}
        </button>
        <button type="button" onClick={() => setShowSettingsModal(true)} title={`${t.settings} (Ctrl+,)`} className={navItem(false)}>
          <span className="flex items-center gap-2.5 min-w-0">
            <Settings className="w-4 h-4 text-muted shrink-0" />
            <span className="truncate">{t.settings}</span>
          </span>
        </button>
      </div>
    </aside>
  )
}
