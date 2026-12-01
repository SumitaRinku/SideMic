import { useState } from 'react'
import {
  Cable,
  Compass,
  FolderPlus,
  Layers,
  Plus,
  Settings,
  Sparkles,
  Star,
  Trash2,
} from 'lucide-react'
import { useT } from '../i18n/translations'
import { useVoxDeckStore } from '../store/useVoxDeckStore'

const CAT_COLORS = ['#F97316', '#38BDF8', '#F59E0B', '#E11D48', '#3B82F6', '#94A3B8']

export function Sidebar() {
  const settings = useVoxDeckStore((s) => s.settings)
  const categories = useVoxDeckStore((s) => s.categories)
  const clips = useVoxDeckStore((s) => s.clips)
  const selectedFilter = useVoxDeckStore((s) => s.selectedFilter)
  const setSelectedFilter = useVoxDeckStore((s) => s.setSelectedFilter)
  const importClipsDialog = useVoxDeckStore((s) => s.importClipsDialog)
  const generateDemoClips = useVoxDeckStore((s) => s.generateDemoClips)
  const createCategory = useVoxDeckStore((s) => s.createCategory)
  const deleteCategory = useVoxDeckStore((s) => s.deleteCategory)
  const updateClip = useVoxDeckStore((s) => s.updateClip)
  const setShowRoutingModal = useVoxDeckStore((s) => s.setShowRoutingModal)
  const setShowSettingsModal = useVoxDeckStore((s) => s.setShowSettingsModal)
  const setShowOnboardingWizard = useVoxDeckStore((s) => s.setShowOnboardingWizard)

  const [addingCat, setAddingCat] = useState(false)
  const [newCatName, setNewCatName] = useState('')
  const [dragOverCatId, setDragOverCatId] = useState<string | null>(null)
  const t = useT(settings.language)

  const favoriteCount = clips.filter((c) => c.favorite).length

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
    <aside className="w-56 shrink-0 border-r border-subtle bg-surface flex flex-col justify-between p-3 select-none">
      <div className="space-y-4 overflow-y-auto pr-0.5">
        <div className="space-y-2">
          <button
            type="button"
            onClick={() => void importClipsDialog()}
            className="w-full py-2 px-3 rounded-xl bg-orange-500 hover:bg-orange-400 text-white text-xs font-semibold flex items-center justify-center gap-2 shadow-sm shadow-orange-500/20 transition-colors cursor-pointer"
          >
            <Plus className="w-4 h-4" />
            <span>{t.importAudio}</span>
          </button>

          {clips.length === 0 && (
            <button
              type="button"
              onClick={() => void generateDemoClips()}
              className="w-full py-2 px-3 rounded-xl border border-sky-500/30 bg-sky-500/10 hover:bg-sky-500/20 text-sky-400 text-xs font-medium flex items-center justify-center gap-2 transition-colors cursor-pointer"
            >
              <Sparkles className="w-3.5 h-3.5" />
              <span>{t.generateDemos}</span>
            </button>
          )}
        </div>

        <div className="space-y-1">
          <button
            type="button"
            onClick={() => setSelectedFilter('all')}
            className={`w-full px-3 py-2 rounded-lg text-xs font-medium flex items-center justify-between transition-colors cursor-pointer ${
              selectedFilter === 'all'
                ? 'bg-orange-500/12 text-orange-400 border border-orange-500/25'
                : 'text-secondary hover-surface hover:text-primary border border-transparent'
            }`}
          >
            <span className="flex items-center gap-2.5">
              <Layers className="w-4 h-4" />
              <span>{t.allSounds}</span>
            </span>
            <span className="text-[11px] opacity-75">{clips.length}</span>
          </button>

          <button
            type="button"
            onClick={() => setSelectedFilter('favorites')}
            className={`w-full px-3 py-2 rounded-lg text-xs font-medium flex items-center justify-between transition-colors cursor-pointer ${
              selectedFilter === 'favorites'
                ? 'bg-amber-500/12 text-amber-400 border border-amber-500/25'
                : 'text-secondary hover-surface hover:text-primary border border-transparent'
            }`}
          >
            <span className="flex items-center gap-2.5">
              <Star className="w-4 h-4" />
              <span>{t.favorites}</span>
            </span>
            <span className="text-[11px] opacity-75">{favoriteCount}</span>
          </button>
        </div>

        <div className="space-y-1.5">
          <div className="px-2 flex items-center justify-between">
            <span className="text-[11px] font-semibold uppercase tracking-wider text-muted">
              {t.categories}
            </span>
            <button
              type="button"
              onClick={() => setAddingCat((v) => !v)}
              title={t.newCategory}
              className="p-1 rounded hover-surface text-muted hover:text-primary cursor-pointer"
            >
              <FolderPlus className="w-3.5 h-3.5" />
            </button>
          </div>

          {addingCat && (
            <form onSubmit={(e) => void handleCreateCategory(e)} className="px-1">
              <input
                autoFocus
                value={newCatName}
                onChange={(e) => setNewCatName(e.target.value)}
                onBlur={() => {
                  if (!newCatName.trim()) setAddingCat(false)
                }}
                placeholder="输入分类名称后回车..."
                className="w-full px-2.5 py-1.5 text-xs rounded-lg bg-elevated border border-orange-500/50 text-primary outline-none"
              />
            </form>
          )}

          <div className="space-y-0.5">
            {categories.map((cat) => {
              const count = clips.filter((c) => c.categoryId === cat.id).length
              const active = selectedFilter === cat.id
              const isDropTarget = dragOverCatId === cat.id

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
                  className={`group flex items-center justify-between rounded-lg px-3 py-1.5 text-xs font-medium transition-colors cursor-pointer ${
                    isDropTarget
                      ? 'bg-orange-500/20 border border-orange-400'
                      : active
                        ? 'bg-elevated text-primary border border-strong'
                        : 'text-secondary hover-surface hover:text-primary border border-transparent'
                  }`}
                  onClick={() => setSelectedFilter(cat.id)}
                >
                  <span className="flex items-center gap-2.5 truncate">
                    <span
                      className="w-2 h-2 rounded-full shrink-0"
                      style={{ backgroundColor: cat.color }}
                    />
                    <span className="truncate">{cat.name}</span>
                  </span>

                  <span className="flex items-center gap-1.5 shrink-0">
                    <span className="text-[11px] text-muted">{count}</span>
                    {cat.id !== 'default' && (
                      <button
                        type="button"
                        onClick={(e) => {
                          e.stopPropagation()
                          void deleteCategory(cat.id)
                        }}
                        className="opacity-0 group-hover:opacity-100 p-0.5 rounded hover:text-rose-400 transition-opacity cursor-pointer"
                      >
                        <Trash2 className="w-3 h-3" />
                      </button>
                    )}
                  </span>
                </div>
              )
            })}
          </div>
        </div>
      </div>

      <div className="pt-3 border-t border-subtle space-y-1">
        <button
          type="button"
          onClick={() => setShowOnboardingWizard(true)}
          className="w-full px-3 py-2 rounded-lg text-xs font-medium text-secondary hover-surface hover:text-primary flex items-center gap-2.5 cursor-pointer"
        >
          <Compass className="w-4 h-4 text-orange-400" />
          <span>{settings.language === 'en-US' ? 'Setup Wizard' : '初次配置向导'}</span>
        </button>

        <button
          type="button"
          onClick={() => setShowRoutingModal(true)}
          className="w-full px-3 py-2 rounded-lg text-xs font-medium text-secondary hover-surface hover:text-primary flex items-center gap-2.5 cursor-pointer"
        >
          <Cable className="w-4 h-4 text-sky-400" />
          <span>{t.routingDoctor}</span>
        </button>

        <button
          type="button"
          onClick={() => setShowSettingsModal(true)}
          className="w-full px-3 py-2 rounded-lg text-xs font-medium text-secondary hover-surface hover:text-primary flex items-center gap-2.5 cursor-pointer"
        >
          <Settings className="w-4 h-4 text-slate-400" />
          <span>{t.settingsAndBackup}</span>
        </button>
      </div>
    </aside>
  )
}
