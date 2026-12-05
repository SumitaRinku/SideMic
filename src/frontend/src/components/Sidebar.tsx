import { useMemo, useState } from 'react'
import {
  Cable,
  FolderPlus,
  Globe,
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
} from 'lucide-react'
import { useT } from '../i18n/translations'
import { useVoxDeckStore } from '../store/useVoxDeckStore'
import type { Category } from '../types/voxdeck'
import { HotkeyInput } from './HotkeyInput'
import { Popover } from './Popover'

const CAT_COLORS = ['#F2702A', '#4F97C8', '#D9A43A', '#D9475C', '#8B7CF6', '#3FB68B', '#8E9AAF']

const menuItem =
  'w-full h-8 px-2.5 rounded-md flex items-center gap-2.5 text-[12.5px] text-primary hover-surface cursor-pointer'

/** Rename, hotkey, export and delete for one category, behind a single button. */
function CategoryMenu({ cat, onRename }: { cat: Category; onRename: () => void }) {
  const language = useVoxDeckStore((s) => s.settings.language)
  const settings = useVoxDeckStore((s) => s.settings)
  const clips = useVoxDeckStore((s) => s.clips)
  const categories = useVoxDeckStore((s) => s.categories)
  const updateCategory = useVoxDeckStore((s) => s.updateCategory)
  const deleteCategory = useVoxDeckStore((s) => s.deleteCategory)
  const exportPack = useVoxDeckStore((s) => s.exportPack)
  const t = useT(language)

  const conflict = useMemo(() => {
    const hk = (cat.hotkey ?? '').toLowerCase()
    if (!hk) return null
    const clip = clips.find((c) => c.hotkey.toLowerCase() === hk)
    if (clip) return clip.name
    const other = categories.find((c) => c.id !== cat.id && (c.hotkey ?? '').toLowerCase() === hk)
    if (other) return other.name
    const named: Array<[string, string]> = [
      [settings.stopAllHotkey, t.hkStopAll],
      [settings.toggleMicMuteHotkey, t.hkMicMute],
      [settings.micPushToTalkHotkey, t.hkMicPtt],
      [settings.toggleSoundboardMuteHotkey, t.hkSoundboardMute],
      [settings.playRandomHotkey, t.hkPlayRandom],
      [settings.nextCategoryHotkey, t.hkNextPage],
      [settings.previousCategoryHotkey, t.hkPreviousPage],
    ]
    return named.find(([key]) => key.toLowerCase() === hk)?.[1] ?? null
  }, [cat.hotkey, cat.id, clips, categories, settings, t])

  return (
    <Popover
      width={248}
      align="start"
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
          className={`w-5 h-5 items-center justify-center rounded text-muted hover:text-primary cursor-pointer ${
            open ? 'flex' : 'hidden group-hover:flex group-focus-within:flex'
          }`}
        >
          <MoreHorizontal className="w-3.5 h-3.5" />
        </button>
      )}
    >
      {(close) => (
      /* Clicks inside must not select the category row underneath. */
      <div onClick={(e) => e.stopPropagation()} className="-m-2 flex flex-col">
        <div className="px-2.5 pt-1.5 pb-1 text-[11px] text-muted truncate">{cat.name}</div>
        <button type="button" onClick={() => { close(); onRename() }} className={menuItem}>
          <Pencil className="w-3.5 h-3.5 text-secondary" />
          <span>{t.renameCategory}</span>
        </button>
        <button type="button" onClick={() => { close(); void exportPack(cat.id) }} className={menuItem}>
          <PackageOpen className="w-3.5 h-3.5 text-secondary" />
          <span>{t.exportPack}</span>
        </button>
        <div className="px-2.5 pt-2 pb-1.5 flex flex-col gap-1.5">
          <span className="text-[11.5px] text-muted">{t.categoryHotkey}</span>
          <HotkeyInput
            value={cat.hotkey ?? ''}
            onChange={(hotkey) => void updateCategory({ ...cat, hotkey })}
            conflictLabel={conflict}
            width={208}
          />
        </div>
        {cat.id !== 'default' && (
          <>
            <div className="my-1 mx-1 border-t border-subtle" />
            <button
              type="button"
              onClick={() => {
                close()
                void deleteCategory(cat.id)
              }}
              className="w-full h-8 px-2.5 rounded-md flex items-center gap-2.5 text-[12.5px] text-danger hover:bg-danger-soft cursor-pointer"
            >
              <Trash2 className="w-3.5 h-3.5" />
              <span>{t.deleteCategory}</span>
            </button>
          </>
        )}
      </div>
      )}
    </Popover>
  )
}

const navItem = (active: boolean) =>
  `w-full h-8 pl-2 pr-2.5 rounded-lg text-[12.5px] flex items-center justify-between transition-colors cursor-pointer border-l-2 ${
    active
      ? 'bg-[var(--bg-hover)] text-primary font-medium border-accent'
      : 'text-secondary hover-surface hover:text-primary border-transparent'
  }`

export function Sidebar() {
  const language = useVoxDeckStore((s) => s.settings.language)
  const categories = useVoxDeckStore((s) => s.categories)
  const clips = useVoxDeckStore((s) => s.clips)
  const selectedFilter = useVoxDeckStore((s) => (s.view === 'soundboard' ? s.selectedFilter : ''))
  const setSelectedFilter = useVoxDeckStore((s) => s.setSelectedFilter)
  const importClipsDialog = useVoxDeckStore((s) => s.importClipsDialog)
  const generateDemoClips = useVoxDeckStore((s) => s.generateDemoClips)
  const createCategory = useVoxDeckStore((s) => s.createCategory)
  const importPack = useVoxDeckStore((s) => s.importPack)
  const scopeHotkeys = useVoxDeckStore((s) => s.settings.scopeHotkeysToCategory)
  const hotkeyCategoryId = useVoxDeckStore((s) => s.settings.hotkeyCategoryId)
  const renameCategory = useVoxDeckStore((s) => s.renameCategory)
  const updateClip = useVoxDeckStore((s) => s.updateClip)
  const setShowRoutingModal = useVoxDeckStore((s) => s.setShowRoutingModal)
  const setShowSettingsModal = useVoxDeckStore((s) => s.setShowSettingsModal)
  const openBrowser = useVoxDeckStore((s) => s.openBrowser)
  const browserIsOpen = useVoxDeckStore((s) => s.browserState.isOpen)
  const view = useVoxDeckStore((s) => s.view)
  const browserMixEnabled = useVoxDeckStore((s) => s.settings.browserMixEnabled)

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
    const color = CAT_COLORS[categories.length % CAT_COLORS.length]
    await createCategory(trimmed, color)
    setNewCatName('')
    setAddingCat(false)
  }

  const handleDropClipToCategory = async (e: React.DragEvent, categoryId: string) => {
    e.preventDefault()
    setDragOverCatId(null)
    const clipId = e.dataTransfer.getData('application/x-voxdeck-clip-id')
    if (!clipId) return
    const clip = clips.find((c) => c.id === clipId)
    if (clip && clip.categoryId !== categoryId) {
      await updateClip({ ...clip, categoryId })
    }
  }

  return (
    <aside className="w-[188px] lg:w-[220px] shrink-0 border-r border-subtle bg-surface flex flex-col select-none">
      <div className="p-3 space-y-2">
        <button type="button" onClick={() => void importClipsDialog()} className="btn btn-primary w-full h-8">
          <Plus className="w-4 h-4" />
          <span>{t.importAudio}</span>
        </button>
        {clips.length === 0 && (
          <button type="button" onClick={() => void generateDemoClips()} className="btn btn-outline w-full h-8">
            <Sparkles className="w-3.5 h-3.5 text-accent" />
            <span>{t.generateDemos}</span>
          </button>
        )}
      </div>

      <div className="flex-1 overflow-y-auto px-3 pb-3 space-y-5">
        <div className="space-y-0.5">
          <button type="button" onClick={() => setSelectedFilter('all')} className={navItem(selectedFilter === 'all')}>
            <span className="flex items-center gap-2.5">
              <Layers className={`w-4 h-4 ${selectedFilter === 'all' ? 'text-accent' : 'text-muted'}`} />
              <span>{t.allSounds}</span>
            </span>
            <span className="text-[11px] text-muted tnum">{clips.length}</span>
          </button>

          <button
            type="button"
            onClick={() => setSelectedFilter('favorites')}
            className={navItem(selectedFilter === 'favorites')}
          >
            <span className="flex items-center gap-2.5">
              <Star className={`w-4 h-4 ${selectedFilter === 'favorites' ? 'text-warning' : 'text-muted'}`} />
              <span>{t.favorites}</span>
            </span>
            <span className="text-[11px] text-muted tnum">{favoriteCount}</span>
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

          {addingCat && (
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
          )}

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
                    if (e.dataTransfer.types.includes('application/x-voxdeck-clip-id')) {
                      e.preventDefault()
                      setDragOverCatId(cat.id)
                    }
                  }}
                  onDragLeave={() => setDragOverCatId(null)}
                  onDrop={(e) => void handleDropClipToCategory(e, cat.id)}
                  onClick={() => setSelectedFilter(cat.id)}
                  className={`group ${navItem(active)} ${
                    isDropTarget ? '!bg-[var(--accent-soft)] ring-1 ring-[var(--accent)]' : ''
                  }`}
                >
                  <span className="flex items-center gap-2.5 min-w-0">
                    <span className="w-4 flex justify-center shrink-0">
                      <span className="w-2 h-2 rounded-[3px]" style={{ backgroundColor: cat.color }} />
                    </span>
                    <span
                      className="truncate"
                      title={cat.name}
                      onDoubleClick={(e) => {
                        e.stopPropagation()
                        startRename()
                      }}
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
                    <span className="w-5 text-right text-[11px] text-muted tnum">{count}</span>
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
          <span className="flex items-center gap-2.5">
            <Globe className={`w-4 h-4 ${view === 'browser' ? 'text-accent' : 'text-muted'}`} />
            <span>{t.webBrowser}</span>
          </span>
          {browserIsOpen && (
            <span
              className={`w-2 h-2 rounded-full ${browserMixEnabled ? 'bg-success' : 'bg-warning'}`}
            />
          )}
        </button>
        <button type="button" onClick={() => setShowRoutingModal(true)} className={navItem(false)}>
          <span className="flex items-center gap-2.5">
            <Cable className="w-4 h-4 text-muted" />
            <span>{t.audioDevices}</span>
          </span>
        </button>
        <button type="button" onClick={() => setShowSettingsModal(true)} className={navItem(false)}>
          <span className="flex items-center gap-2.5">
            <Settings className="w-4 h-4 text-muted" />
            <span>{t.settings}</span>
          </span>
        </button>
      </div>
    </aside>
  )
}
