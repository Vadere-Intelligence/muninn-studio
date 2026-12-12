import { Check, Folder, FolderPlus, Images, Pencil, Plus, RefreshCw, Sparkles, Tag, Trash2, Users, X } from 'lucide-react';
import * as React from 'react';
import { useState } from 'react';
import { Button } from '@/components/ui/button';
import { Tip } from '@/components/ui/tooltip';
import { baseName } from '@/lib/format';
import { useT } from '@/lib/i18n';
import { personLabel, type LibAlbum, type LibFacets, type LibFilter, type LibStatus } from '@/lib/library';
import { cn } from '@/lib/utils';
import { FaceAvatar } from './bits';
import { ModelOffer } from '@/components/ModelOffer';

interface Props {
  status: LibStatus;
  facets: LibFacets;
  filter: LibFilter;
  busy: boolean;
  onFilter: (patch: Partial<LibFilter>) => void;
  onAddFolder: () => void;
  onRemoveFolder: (path: string) => void;
  onRescan: () => void;
  onNewAlbum: (name: string) => void;
  onDeleteAlbum: (album: LibAlbum) => void;
  onNamePerson: (id: number, name: string) => void;
  onHidePerson: (id: number) => void;
}

function Section({ icon, title, action, children }: { icon: React.ReactNode; title: string; action?: React.ReactNode; children: React.ReactNode }): React.JSX.Element {
  return (
    <section className="space-y-1.5">
      <div className="flex h-8 items-center justify-between gap-2 px-2 text-sm font-semibold text-foreground">
        <h2 className="flex items-center gap-2 font-display text-[15px] font-semibold tracking-tight [&_svg]:size-4 [&_svg]:text-muted-foreground">
          {icon}
          {title}
        </h2>
        {action}
      </div>
      {children}
    </section>
  );
}

function Row({ active, onClick, children, count, label }: { active: boolean; onClick: () => void; children: React.ReactNode; count?: number; label: string }): React.JSX.Element {
  return (
    <button
      type="button"
      aria-pressed={active}
      aria-label={label}
      onClick={onClick}
      className={cn('flex h-9 w-full items-center gap-2.5 rounded-lg px-2 text-left text-sm transition-colors', active ? 'bg-accent/15 text-foreground' : 'text-muted-foreground hover:bg-raised hover:text-foreground')}
    >
      {children}
      {count != null ? <span className="ml-auto text-xs tabular text-muted-foreground">{count}</span> : null}
    </button>
  );
}

/** Left column: where you are (everything, albums, folders) and the quick filters (people, tags). */
export function Sidebar({ status, facets, filter, busy, onFilter, onAddFolder, onRemoveFolder, onRescan, onNewAlbum, onDeleteAlbum, onNamePerson, onHidePerson }: Props): React.JSX.Element {
  const { t } = useT();
  const [naming, setNaming] = useState(false);
  const [albumName, setAlbumName] = useState('');
  const [renaming, setRenaming] = useState<number | null>(null);
  const [showAllPeople, setShowAllPeople] = useState(false);
  const here = filter.albumId ?? null;
  const people = showAllPeople ? facets.people : facets.people.slice(0, 8);

  return (
    <nav aria-label={t('library.sidebar.label')} className="flex h-full min-h-0 flex-col gap-5 overflow-y-auto pb-4 pr-2">
      <div className="space-y-0.5">
        <Row label={t('library.sidebar.all')} active={here === null && filter.folderId == null} onClick={() => onFilter({ albumId: null, folderId: null })} count={status.counts.items}>
          <Images className="size-4" /> {t('library.sidebar.all')}
        </Row>
      </div>

      <Section
        icon={<Sparkles />}
        title={t('library.sidebar.albums')}
        action={
          <Tip label={t('library.sidebar.newAlbum')}>
            <Button variant="ghost" size="icon" className="size-8" aria-label={t('library.sidebar.newAlbum')} onClick={() => setNaming(true)}>
              <Plus />
            </Button>
          </Tip>
        }
      >
        {naming ? (
          <form
            className="flex items-center gap-1 px-1"
            onSubmit={(e) => {
              e.preventDefault();
              if (albumName.trim()) {
                onNewAlbum(albumName.trim());
              }
              setNaming(false);
              setAlbumName('');
            }}
          >
            <input
              autoFocus
              aria-label={t('library.sidebar.albumName')}
              placeholder={t('library.sidebar.albumName')}
              value={albumName}
              onChange={(e) => setAlbumName(e.target.value)}
              onKeyDown={(e) => e.key === 'Escape' && setNaming(false)}
              className="h-9 min-w-0 flex-1 select-text rounded-lg border border-border bg-raised px-3 text-sm placeholder:text-muted-foreground"
            />
            <Button type="submit" variant="ghost" size="icon" className="size-9" aria-label={t('library.sidebar.createAlbum')}>
              <Check />
            </Button>
          </form>
        ) : null}
        {facets.albums.length === 0 && !naming ? <p className="px-2 text-xs leading-relaxed text-muted-foreground">{t('library.sidebar.albumsHint')}</p> : null}
        {facets.albums.map((a) => (
          <div key={a.id} className="group relative">
            <Row label={t('library.sidebar.albumRow', { name: a.name })} active={here === a.id} onClick={() => onFilter({ albumId: here === a.id ? null : a.id, folderId: null })} count={a.items}>
              {a.kind === 'smart' ? <Sparkles className="size-4 text-accent-text" /> : <Folder className="size-4" />}
              <span className="truncate">{a.name}</span>
            </Row>
            <Tip label={t('library.sidebar.deleteAlbumTip')}>
              <button type="button" aria-label={t('library.sidebar.deleteAlbum', { name: a.name })} onClick={() => onDeleteAlbum(a)} className="absolute right-9 top-1.5 hidden size-6 place-items-center rounded-md text-muted-foreground hover:bg-border hover:text-destructive group-hover:grid">
                <Trash2 className="size-3.5" />
              </button>
            </Tip>
          </div>
        ))}
      </Section>

      <Section icon={<Users />} title={t('library.sidebar.people')}>
        {status.facesAvailable === false ? <ModelOffer pack="faces" note={t('library.sidebar.peopleNoAi')} className="mx-2 space-y-2 rounded-lg bg-raised p-2.5" /> : null}
        {status.facesAvailable !== false && facets.people.length === 0 ? <p className="px-2 text-xs leading-relaxed text-muted-foreground">{t('library.sidebar.peopleEmpty')}</p> : null}
        {people.map((p, i) => {
          const active = filter.people?.includes(p.id) ?? false;
          return (
            <div key={p.id} className="group relative">
              {renaming === p.id ? (
                <form
                  className="flex items-center gap-2 px-1"
                  onSubmit={(e) => {
                    e.preventDefault();
                    const v = new FormData(e.currentTarget).get('name');
                    if (typeof v === 'string' && v.trim()) {
                      onNamePerson(p.id, v.trim());
                    }
                    setRenaming(null);
                  }}
                >
                  <FaceAvatar path={p.samplePath} box={{ x: p.x, y: p.y, w: p.w, h: p.h }} size={32} />
                  <input autoFocus name="name" aria-label={t('library.sidebar.personName')} placeholder={t('library.sidebar.personPlaceholder')} defaultValue={p.name ?? ''} onKeyDown={(e) => e.key === 'Escape' && setRenaming(null)} className="h-9 min-w-0 flex-1 select-text rounded-lg border border-border bg-raised px-3 text-sm placeholder:text-muted-foreground" />
                  <Button type="submit" variant="ghost" size="icon" className="size-9" aria-label={t('library.sidebar.saveName')}>
                    <Check />
                  </Button>
                </form>
              ) : (
                <Row label={t('library.sidebar.personRow', { name: personLabel(p, i) })} active={active} onClick={() => onFilter({ people: active ? (filter.people ?? []).filter((x) => x !== p.id) : [...(filter.people ?? []), p.id] })} count={p.items}>
                  <FaceAvatar path={p.samplePath} box={{ x: p.x, y: p.y, w: p.w, h: p.h }} size={28} />
                  <span className={cn('truncate', p.name == null && 'italic')}>{p.name ?? t('library.sidebar.unnamed')}</span>
                </Row>
              )}
              {renaming !== p.id ? (
                <div className="absolute right-9 top-1.5 hidden items-center gap-0.5 group-hover:flex">
                  <Tip label={p.name ? t('library.sidebar.rename') : t('library.sidebar.nameThem')}>
                    <button type="button" aria-label={p.name ? t('library.sidebar.renameOf', { name: p.name }) : t('library.sidebar.nameThem')} onClick={() => setRenaming(p.id)} className="grid size-6 place-items-center rounded-md text-muted-foreground hover:bg-border hover:text-foreground">
                      <Pencil className="size-3.5" />
                    </button>
                  </Tip>
                  <Tip label={t('library.sidebar.notPerson')}>
                    <button type="button" aria-label={t('library.sidebar.notPerson')} onClick={() => onHidePerson(p.id)} className="grid size-6 place-items-center rounded-md text-muted-foreground hover:bg-border hover:text-destructive">
                      <X className="size-3.5" />
                    </button>
                  </Tip>
                </div>
              ) : null}
            </div>
          );
        })}
        {facets.people.length > 8 ? (
          <Button variant="ghost" className="h-8 w-full justify-start px-2 text-xs" onClick={() => setShowAllPeople((v) => !v)}>
            {showAllPeople ? t('library.sidebar.seeLess') : t('library.sidebar.seeAll', { count: facets.people.length })}
          </Button>
        ) : null}
      </Section>

      <Section icon={<Tag />} title={t('library.sidebar.tags')}>
        {facets.tags.length === 0 ? <p className="px-2 text-xs leading-relaxed text-muted-foreground">{t('library.sidebar.tagsHint')}</p> : null}
        <div className="flex flex-wrap gap-1.5 px-1">
          {facets.tags.slice(0, 30).map((tag) => {
            const active = filter.tags?.some((x) => x.toLowerCase() === tag.name.toLowerCase()) ?? false;
            return (
              <button
                key={tag.name}
                type="button"
                aria-pressed={active}
                onClick={() => onFilter({ tags: active ? (filter.tags ?? []).filter((x) => x.toLowerCase() !== tag.name.toLowerCase()) : [...(filter.tags ?? []), tag.name] })}
                className={cn('h-7 rounded-full px-3 text-xs transition-colors', active ? 'bg-accent text-accent-foreground' : 'bg-raised text-muted-foreground hover:text-foreground')}
              >
                {tag.name} <span className="opacity-60 tabular">{tag.count}</span>
              </button>
            );
          })}
        </div>
      </Section>

      <Section
        icon={<Folder />}
        title={t('library.sidebar.folders')}
        action={
          <div className="flex items-center">
            <Tip label={t('library.sidebar.rescanTip')}>
              <Button variant="ghost" size="icon" className="size-8" aria-label={t('library.sidebar.rescan')} onClick={onRescan} disabled={busy}>
                <RefreshCw className={cn(busy && 'animate-spin')} />
              </Button>
            </Tip>
            <Tip label={t('library.sidebar.addFolder')}>
              <Button variant="ghost" size="icon" className="size-8" aria-label={t('library.sidebar.addFolder')} onClick={onAddFolder}>
                <FolderPlus />
              </Button>
            </Tip>
          </div>
        }
      >
        {status.folders.length === 0 ? <p className="px-2 text-xs leading-relaxed text-muted-foreground">{t('library.sidebar.foldersHint')}</p> : null}
        {status.folders.map((f) => (
          <div key={f.id} className="group relative">
            <Row label={t('library.sidebar.folderRow', { name: baseName(f.path) })} active={filter.folderId === f.id} onClick={() => onFilter({ folderId: filter.folderId === f.id ? null : f.id, albumId: null })} count={f.items}>
              <Folder className={cn('size-4', !f.exists && 'text-destructive')} />
              <span className="truncate" title={f.exists ? f.path : t('library.sidebar.notConnected', { path: f.path })}>
                {baseName(f.path)}
              </span>
            </Row>
            <Tip label={t('library.sidebar.unwatchTip')}>
              <button type="button" aria-label={t('library.sidebar.unwatch', { name: baseName(f.path) })} onClick={() => onRemoveFolder(f.path)} className="absolute right-9 top-1.5 hidden size-6 place-items-center rounded-md text-muted-foreground hover:bg-border hover:text-destructive group-hover:grid">
                <X className="size-3.5" />
              </button>
            </Tip>
          </div>
        ))}
      </Section>
    </nav>
  );
}
