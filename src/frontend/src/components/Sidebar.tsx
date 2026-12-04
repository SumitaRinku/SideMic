import { useMemo, useState } from 'react'
import { Cable, FolderPlus, Globe, Layers, Pencil, Plus, Settings, Sparkles, Star, Trash2 } from 'lucide-react'
import { useT } from '../i18n/translations'
import { useVoxDeckStore } from '../store/useVoxDeckStore'

const CAT_COLORS = ['#F2702A', '#4F97C8', '#D9A43A', '#D9475C', '#8B7CF6', '#3FB68B', '#8E9AAF']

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
  const deleteCategory = useVoxDeckStore((s) => s.deleteCategory)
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
            <button type="button" onClick={() => setAddingCat((v) => !v)} title={t.newCategory} className="icon-btn w-6 h-6">
              <FolderPlus className="w-3.5 h-3.5" />
            </button>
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
                    <span className="hidden group-hover:flex group-focus-within:flex items-center gap-0.5">
                      <button
                        type="button"
                        title={t.renameCategory}
                        onClick={(e) => {
                          e.stopPropagation()
                          startRename()
                        }}
                        className="flex w-5 h-5 items-center justify-center rounded text-muted hover:text-primary cursor-pointer"
                      >
                        <Pencil className="w-3 h-3" />
                      </button>
                      {cat.id !== 'default' && (
                        <button
                          type="button"
                          title={t.deleteCategory}
                          onClick={(e) => {
                            e.stopPropagation()
                            void deleteCategory(cat.id)
                          }}
                          className="flex w-5 h-5 items-center justify-center rounded text-muted hover:text-danger cursor-pointer"
                        >
                          <Trash2 className="w-3 h-3" />
                        </button>
                      )}
                    </span>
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
