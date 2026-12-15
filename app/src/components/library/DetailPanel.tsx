import { Aperture, Clapperboard, FolderMinus, MapPin, X } from 'lucide-react';
import * as React from 'react';
import { useEffect, useState } from 'react';
import { Select } from '@/components/ui/select';
import { Button } from '@/components/ui/button';
import { Skeleton } from '@/components/ui/skeleton';
import { baseName, clock } from '@/lib/format';
import { useT } from '@/lib/i18n';
import { formatBytes, formatDay, parseTags, shortPlace, type LibAlbum, type LibDetail, type LibFacets, type LibRow } from '@/lib/library';
import { FaceAvatar, Stars, useThumb } from './bits';

interface Props {
  rows: LibRow[];
  detail: LibDetail | null;
  facets: LibFacets;
  album: LibAlbum | null;
  onRate: (rating: number) => void;
  onAddTags: (tags: string[]) => void;
  onRemoveTag: (tag: string) => void;
  onNamePerson: (id: number, name: string) => void;
  onCreateFilm: () => void;
  onAddToAlbum: (albumId: number | 'new') => void;
  onRemoveFromAlbum: () => void;
  onClear: () => void;
  creating: boolean;
}

/** Right column: what the selection is and what you can do with it (stars, tags, people, album, film). */
export function DetailPanel({ rows, detail, facets, album, onRate, onAddTags, onRemoveTag, onNamePerson, onCreateFilm, onAddToAlbum, onRemoveFromAlbum, onClear, creating }: Props): React.JSX.Element {
  const { t } = useT();
  const [tagText, setTagText] = useState('');
  const selectionKey = rows.map((r) => r.id).join(',');
  useEffect(() => setTagText(''), [selectionKey]);
  const single = rows.length === 1 && detail !== null && detail.id === rows[0]?.id;
  const manualAlbums = facets.albums.filter((a) => a.kind === 'manual');
  const ratings = rows.map((r) => r.rating);
  const common = ratings.every((r) => r === ratings[0]) ? (ratings[0] ?? 0) : 0;
  const preview = useThumb(single ? detail.path : rows[0]?.path ?? null, 720);

  const commitTags = (): void => {
    const tags = parseTags(tagText);
    if (tags.length > 0) {
      onAddTags(tags);
    }
    setTagText('');
  };

  return (
    <aside aria-label={t('library.detail.label')} className="flex h-full min-h-0 flex-col gap-4 overflow-y-auto rounded-xl border border-border bg-surface p-4" data-testid="library-detail">
      <div className="flex items-start justify-between gap-3">
        <div className="min-w-0">
          <h2 className="truncate font-display text-lg font-semibold tracking-tight">{single ? baseName(detail.path) : t('library.detail.selected', { count: rows.length })}</h2>
          {single ? (
            <p className="text-sm text-muted-foreground">
              {formatDay(detail.takenAt)}
              {detail.takenSource === 'mtime' ? t('library.detail.fileDate') : ''}
            </p>
          ) : (
            <p className="text-sm text-muted-foreground">{t('library.detail.appliesToAll')}</p>
          )}
        </div>
        <Button variant="ghost" size="icon" className="-mr-2 -mt-1 size-9" aria-label={t('library.detail.clearSelection')} onClick={onClear}>
          <X />
        </Button>
      </div>

      <div className="relative aspect-[4/3] overflow-hidden rounded-lg bg-raised">
        {preview ? <img src={preview} alt="" draggable={false} className="size-full object-contain" /> : <Skeleton className="size-full rounded-none" />}
        {rows.length > 1 ? <span className="absolute bottom-2 right-2 rounded-full bg-black/60 px-2.5 py-1 text-xs text-white">+{rows.length - 1}</span> : null}
      </div>

      {single ? (
        <dl className="grid grid-cols-[auto_1fr] gap-x-4 gap-y-1 text-sm">
          {detail.place ? (
            <>
              <dt className="text-muted-foreground">
                <MapPin className="size-4" aria-label={t('library.detail.place')} />
              </dt>
              <dd>{shortPlace(detail.place)}</dd>
            </>
          ) : null}
          {detail.motion ? (
            <>
              <dt className="text-muted-foreground">
                <Aperture className="size-4" aria-label={t('library.detail.motion')} />
              </dt>
              <dd>{t('library.detail.motionValue')}</dd>
            </>
          ) : null}
          <dt className="text-muted-foreground">{t('library.detail.size')}</dt>
          <dd className="tabular">
            {detail.width > 0 ? `${detail.width} × ${detail.height}` : '—'}
            {detail.kind === 'video' ? ` · ${clock(detail.duration)}` : ''} · {formatBytes(detail.size)}
          </dd>
        </dl>
      ) : null}

      <section aria-label={t('library.stars.label')} className="space-y-1.5">
        <h3 className="text-sm font-medium">{t('library.stars.label')}</h3>
        <Stars value={common} onChange={onRate} />
      </section>

      <section aria-label={t('library.detail.tags')} className="space-y-2">
        <h3 className="text-sm font-medium">{t('library.detail.tags')}</h3>
        {single && detail.tags.length > 0 ? (
          <div className="flex flex-wrap gap-1.5">
            {detail.tags.map((tag) => (
              <span key={tag} className="inline-flex h-7 items-center gap-1 rounded-full bg-raised pl-3 pr-1 text-xs">
                {tag}
                <button type="button" aria-label={t('library.detail.removeTag', { tag })} onClick={() => onRemoveTag(tag)} className="grid size-5 place-items-center rounded-full text-muted-foreground hover:bg-border hover:text-foreground">
                  <X className="size-3" />
                </button>
              </span>
            ))}
          </div>
        ) : null}
        <form
          onSubmit={(e) => {
            e.preventDefault();
            commitTags();
          }}
        >
          <input
            aria-label={t('library.detail.addTags')}
            list="library-tag-suggestions"
            placeholder={single ? t('library.detail.tagPlaceholderOne') : t('library.detail.tagPlaceholderMany')}
            value={tagText}
            onChange={(e) => setTagText(e.target.value)}
            className="h-10 w-full select-text rounded-lg border border-border bg-raised px-3 text-sm placeholder:text-muted-foreground"
          />
          <datalist id="library-tag-suggestions">
            {facets.tags.map((tag) => (
              <option key={tag.name} value={tag.name} />
            ))}
          </datalist>
        </form>
      </section>

      {single && detail.faces.some((f) => f.personId != null) ? (
        <section aria-label={t('library.detail.peopleLabel')} className="space-y-2">
          <h3 className="text-sm font-medium">{t('library.detail.whoIsIn')}</h3>
          <ul className="space-y-2">
            {detail.faces
              .filter((f) => f.personId != null)
              .map((f) => (
                <li key={f.faceId} className="flex items-center gap-3">
                  <FaceAvatar path={detail.path} box={f} size={44} />
                  <NameField key={`${f.personId}-${f.personName ?? ''}`} value={f.personName ?? ''} onCommit={(name) => onNamePerson(f.personId!, name)} />
                </li>
              ))}
          </ul>
          <p className="text-xs leading-relaxed text-muted-foreground">{t('library.detail.nameHint')}</p>
        </section>
      ) : null}

      <div className="mt-auto space-y-2 pt-2">
        <Button variant="primary" className="w-full" onClick={onCreateFilm} disabled={creating}>
          <Clapperboard /> {rows.length === 1 ? t('library.detail.newFilmOne') : t('library.detail.newFilmMany', { count: rows.length })}
        </Button>
        <div className="flex items-center gap-2">
          <Select<string>
            label={t('library.detail.addToAlbum')}
            className="min-w-0 flex-1"
            value="none"
            placeholder={t('library.detail.addToAlbumPlaceholder')}
            onChange={(v) => {
              if (v !== 'none') {
                onAddToAlbum(v === 'new' ? 'new' : Number(v));
              }
            }}
            options={[...manualAlbums.map((a) => ({ value: String(a.id), label: a.name })), { value: 'new', label: t('library.detail.newAlbum') }]}
          />
          {album?.kind === 'manual' ? (
            <Button variant="outline" onClick={onRemoveFromAlbum} aria-label={t('library.detail.removeFromAlbum')}>
              <FolderMinus /> {t('library.detail.removeShort')}
            </Button>
          ) : null}
        </div>
      </div>
    </aside>
  );
}

function NameField({ value, onCommit }: { value: string; onCommit: (name: string) => void }): React.JSX.Element {
  const { t } = useT();
  const [text, setText] = useState(value);
  const commit = (): void => {
    if (text.trim() && text.trim() !== value) {
      onCommit(text.trim());
    }
  };
  return (
    <input
      aria-label={t('library.detail.whoIsThis')}
      placeholder={t('library.detail.whoIsThis')}
      value={text}
      onChange={(e) => setText(e.target.value)}
      onBlur={commit}
      onKeyDown={(e) => {
        if (e.key === 'Enter') {
          e.currentTarget.blur();
        }
      }}
      className="h-10 min-w-0 flex-1 select-text rounded-lg border border-border bg-raised px-3 text-sm placeholder:text-muted-foreground"
    />
  );
}
