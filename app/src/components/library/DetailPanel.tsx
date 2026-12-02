import { Clapperboard, FolderMinus, MapPin, X } from 'lucide-react';
import * as React from 'react';
import { useEffect, useState } from 'react';
import { Button } from '@/components/ui/button';
import { baseName, clock, plural } from '@/lib/format';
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
    <aside aria-label="Lo seleccionado" className="flex h-full min-h-0 flex-col gap-4 overflow-y-auto rounded-xl border border-border bg-surface p-4" data-testid="library-detail">
      <div className="flex items-start justify-between gap-3">
        <div className="min-w-0">
          <h2 className="truncate font-display text-lg font-semibold tracking-tight">{single ? baseName(detail.path) : plural(rows.length, 'seleccionada', 'seleccionadas')}</h2>
          {single ? (
            <p className="text-sm text-muted-foreground">
              {formatDay(detail.takenAt)}
              {detail.takenSource === 'mtime' ? ' (fecha del archivo)' : ''}
            </p>
          ) : (
            <p className="text-sm text-muted-foreground">Lo que hagas aquí vale para todas.</p>
          )}
        </div>
        <Button variant="ghost" size="icon" className="-mr-2 -mt-1 size-9" aria-label="Quitar la selección" onClick={onClear}>
          <X />
        </Button>
      </div>

      <div className="relative aspect-[4/3] overflow-hidden rounded-lg bg-raised">
        {preview ? <img src={preview} alt="" draggable={false} className="size-full object-contain" /> : <span className="breathe block size-full" />}
        {rows.length > 1 ? <span className="absolute bottom-2 right-2 rounded-full bg-black/60 px-2.5 py-1 text-xs text-white">+{rows.length - 1}</span> : null}
      </div>

      {single ? (
        <dl className="grid grid-cols-[auto_1fr] gap-x-4 gap-y-1 text-sm">
          {detail.place ? (
            <>
              <dt className="text-muted-foreground">
                <MapPin className="size-4" aria-label="Lugar" />
              </dt>
              <dd>{shortPlace(detail.place)}</dd>
            </>
          ) : null}
          <dt className="text-muted-foreground">Tamaño</dt>
          <dd className="tabular">
            {detail.width > 0 ? `${detail.width} × ${detail.height}` : '—'}
            {detail.kind === 'video' ? ` · ${clock(detail.duration)}` : ''} · {formatBytes(detail.size)}
          </dd>
        </dl>
      ) : null}

      <section aria-label="Estrellas" className="space-y-1.5">
        <h3 className="text-sm font-medium">Estrellas</h3>
        <Stars value={common} onChange={onRate} />
      </section>

      <section aria-label="Etiquetas" className="space-y-2">
        <h3 className="text-sm font-medium">Etiquetas</h3>
        {single && detail.tags.length > 0 ? (
          <div className="flex flex-wrap gap-1.5">
            {detail.tags.map((t) => (
              <span key={t} className="inline-flex h-7 items-center gap-1 rounded-full bg-raised pl-3 pr-1 text-xs">
                {t}
                <button type="button" aria-label={`Quitar la etiqueta ${t}`} onClick={() => onRemoveTag(t)} className="grid size-5 place-items-center rounded-full text-muted-foreground hover:bg-border hover:text-foreground">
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
            aria-label="Añadir etiquetas"
            list="library-tag-suggestions"
            placeholder={single ? 'Escribe una etiqueta y pulsa Intro' : 'Etiqueta para todas, Intro'}
            value={tagText}
            onChange={(e) => setTagText(e.target.value)}
            className="h-10 w-full select-text rounded-lg border border-border bg-raised px-3 text-sm placeholder:text-muted-foreground"
          />
          <datalist id="library-tag-suggestions">
            {facets.tags.map((t) => (
              <option key={t.name} value={t.name} />
            ))}
          </datalist>
        </form>
      </section>

      {single && detail.faces.some((f) => f.personId != null) ? (
        <section aria-label="Personas en la foto" className="space-y-2">
          <h3 className="text-sm font-medium">Quién sale</h3>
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
          <p className="text-xs leading-relaxed text-muted-foreground">Ponle nombre una vez y Muninn lo reconoce en todas sus fotos, también en las que añadas más adelante.</p>
        </section>
      ) : null}

      <div className="mt-auto space-y-2 pt-2">
        <Button variant="primary" className="w-full" onClick={onCreateFilm} disabled={creating}>
          <Clapperboard /> {rows.length === 1 ? 'Nueva película con esta' : `Nueva película con ${rows.length}`}
        </Button>
        <div className="flex items-center gap-2">
          <select
            aria-label="Añadir a un álbum"
            value=""
            onChange={(e) => {
              const v = e.target.value;
              if (v) {
                onAddToAlbum(v === 'new' ? 'new' : Number(v));
              }
            }}
            className="h-10 min-w-0 flex-1 rounded-lg border border-border bg-raised px-3 text-sm text-foreground"
          >
            <option value="">Añadir a un álbum…</option>
            {manualAlbums.map((a) => (
              <option key={a.id} value={a.id}>
                {a.name}
              </option>
            ))}
            <option value="new">Álbum nuevo…</option>
          </select>
          {album?.kind === 'manual' ? (
            <Button variant="outline" onClick={onRemoveFromAlbum} aria-label="Quitar del álbum">
              <FolderMinus /> Quitar
            </Button>
          ) : null}
        </div>
      </div>
    </aside>
  );
}

function NameField({ value, onCommit }: { value: string; onCommit: (name: string) => void }): React.JSX.Element {
  const [text, setText] = useState(value);
  const commit = (): void => {
    if (text.trim() && text.trim() !== value) {
      onCommit(text.trim());
    }
  };
  return (
    <input
      aria-label="¿Quién es?"
      placeholder="¿Quién es?"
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
