import { Pause, Play, Plus, Search } from 'lucide-react';
import * as React from 'react';
import { useEffect, useMemo, useRef, useState } from 'react';
import { toast } from 'sonner';
import { type Transport } from '@/components/audio/shared';
import { SuggestedSongs } from '@/components/SuggestedSongs';
import { useAudioTools } from '@/components/audio/useVoices';
import { Input } from '@/components/ui/input';
import { Segmented } from '@/components/ui/segmented';
import { Tip } from '@/components/ui/tooltip';
import { addClip, nextClipId, trackOf } from '@/lib/audio';
import { setSongs } from '@/lib/edit';
import { clock } from '@/lib/format';
import { useMusicSuggest, type MatchSong } from '@/lib/musicMatch';
import { errorMessage, fileUrl, rpc } from '@/lib/rpc';
import type { Session } from '@/lib/session';
import type { AudioClip, Song } from '@/lib/types';
import { cn } from '@/lib/utils';

interface Item {
  id: string;
  kind: 'music' | 'effect' | 'ambience';
  title: string;
  titleEs: string;
  category: string;
  categoryEs: string;
  duration: number;
  license: string;
  author: string;
  credit: string;
}

interface ListReply {
  installed: boolean;
  total: number;
  items: Item[];
  categories: { id: string; labelEs: string; count: number }[];
}

const HIDDEN_CATEGORY = 'ui';

export function SoundsTab({ session, transport, onSelect }: { session: Session; transport: Transport; onSelect: (id: string) => void }): React.JSX.Element {
  const tools = useAudioTools();
  const [kind, setKind] = useState<'sound' | 'music'>('sound');
  const [query, setQuery] = useState('');
  const [category, setCategory] = useState<string | null>(null);
  const [data, setData] = useState<ListReply | null>(null);
  const [playing, setPlaying] = useState<string | null>(null);
  const audio = useRef<HTMLAudioElement | null>(null);

  useEffect(() => {
    let alive = true;
    const timer = setTimeout(() => {
      void rpc<ListReply>('library.list', { query, kind, category: category ?? undefined })
        .promise.then((r) => alive && setData(r))
        .catch(() => undefined);
    }, 120);
    return () => {
      alive = false;
      clearTimeout(timer);
    };
  }, [query, kind, category]);

  useEffect(
    () => () => {
      audio.current?.pause();
    },
    [],
  );

  const preview = async (item: Item): Promise<void> => {
    if (playing === item.id) {
      audio.current?.pause();
      setPlaying(null);
      return;
    }
    audio.current?.pause();
    try {
      transport.pause();
      const { path } = await rpc<{ path: string }>('library.preview', { id: item.id }).promise;
      const el = (audio.current ??= new Audio());
      el.src = fileUrl(path);
      el.onended = () => setPlaying(null);
      await el.play();
      setPlaying(item.id);
    } catch (e) {
      setPlaying(null);
      toast.error('No se puede oír este sonido', { description: errorMessage(e) });
    }
  };

  // Music that fits the photos of this film: asked again when the photos or chapters change, never added without a click.
  const film = session.project.films[0]!;
  const musicTrackSongs = trackOf(film, 'music')?.songs ?? [];
  const takenIds = useMemo(() => new Set(musicTrackSongs.map((s) => s.libraryId).filter((id): id is string => typeof id === 'string')), [musicTrackSongs]);
  const photoKey = `${film.id}:${film.tracks.visual.length}:${film.chapters.length}`;
  const match = useMusicSuggest({ project: session.project }, 'soft', kind === 'music' && tools?.library.installed === true, [], photoKey);

  const addSuggested = async (song: MatchSong): Promise<void> => {
    await add({ id: song.id });
  };
  const pickForMe = async (): Promise<void> => {
    if (match.status !== 'ready') {
      return;
    }
    const ids = match.reply.playlist.filter((p) => p.song.source === 'library').map((p) => p.song.id);
    for (const id of ids.filter((i, n) => ids.indexOf(i) === n && !takenIds.has(i))) {
      await add({ id });
    }
  };

  const add = async (item: { id: string }): Promise<void> => {
    try {
      const used = await rpc<{ file: string; song: Song | null; clip: AudioClip | null }>('library.use', { id: item.id }).promise;
      if (used.song) {
        const current = trackOf(session.project.films[0]!, 'music')?.songs ?? [];
        session.edit((p) => setSongs(p, [...current, used.song!]));
        toast.success('Canción añadida al final de la música');
      } else if (used.clip) {
        const film = session.project.films[0]!;
        const id = nextClipId(film, 'e');
        const clip = { ...used.clip, id, start: Math.round(transport.time() * 100) / 100 };
        session.edit((p) => addClip(p, 'effects', clip), { kind: 'none' });
        onSelect(id);
        toast.success('Sonido puesto donde está la película');
      }
    } catch (e) {
      toast.error('No se ha podido añadir', { description: errorMessage(e) });
      throw e;
    }
  };

  // Interface clicks (open, back, close) have no place in a family film.
  const items = (data?.items ?? []).filter((i) => i.category !== HIDDEN_CATEGORY);
  const categories = (data?.categories ?? []).filter((c) => c.id !== HIDDEN_CATEGORY);

  if (tools && !tools.library.installed) {
    return (
      <div className="space-y-2 rounded-xl bg-raised p-4 text-sm">
        <p className="font-medium">La biblioteca no está instalada</p>
        <p className="text-xs text-muted-foreground">Trae música y sonidos libres de derechos (aplausos, olas, risas, clics…). Ejecuta tools/setup-audio-library.sh y vuelve a abrir Muninn.</p>
      </div>
    );
  }

  return (
    <div className="space-y-4">
      <Segmented
        label="Qué buscas"
        value={kind}
        onChange={(v) => {
          setKind(v);
          setCategory(null);
        }}
        options={[
          { value: 'sound', label: 'Sonidos' },
          { value: 'music', label: 'Música' },
        ]}
      />
      <div className="relative">
        <Search className="pointer-events-none absolute left-3 top-3 size-4 text-muted-foreground" />
        <Input value={query} onChange={(e) => setQuery(e.target.value)} placeholder="Aplausos, olas, cumpleaños…" aria-label="Buscar" className="w-full pl-9" />
      </div>
      {kind === 'music' ? <SuggestedSongs state={match} taken={takenIds} onAdd={addSuggested} onPickForMe={pickForMe} onBeforePlay={() => transport.pause()} /> : null}
      {data && categories.length > 1 ? (
        <div className="flex flex-wrap gap-1.5" role="group" aria-label="Categorías">
          {categories.map((c) => (
            <button
              key={c.id}
              type="button"
              aria-pressed={category === c.id}
              onClick={() => setCategory(category === c.id ? null : c.id)}
              className={cn('h-8 rounded-full border px-3 text-xs transition-colors', category === c.id ? 'border-accent bg-accent/15 text-accent-text' : 'border-border text-muted-foreground hover:text-foreground')}
            >
              {c.labelEs}
            </button>
          ))}
        </div>
      ) : null}
      <ul className="space-y-1.5">
        {items.map((item) => (
          <li key={item.id} className="group flex items-center gap-2 rounded-xl bg-raised/60 p-1.5 pr-2 hover:bg-raised">
            <button type="button" onClick={() => void preview(item)} aria-label={playing === item.id ? `Parar ${item.titleEs}` : `Oír ${item.titleEs}`} className="grid size-10 shrink-0 place-items-center rounded-lg bg-surface text-foreground hover:text-accent-text">
              {playing === item.id ? <Pause className="size-4 fill-current" /> : <Play className="size-4 fill-current" />}
            </button>
            <div className="min-w-0 flex-1">
              <div className="truncate text-sm font-medium">{item.titleEs || item.title}</div>
              <div className="truncate text-xs text-muted-foreground">
                {item.duration < 1 ? '<1 s' : clock(item.duration)} · {item.kind === 'music' ? item.author : item.categoryEs}
                {item.credit ? ' · con crédito' : ''}
              </div>
            </div>
            <Tip label={item.kind === 'music' ? 'Añadir a la música' : 'Poner donde está la película'}>
              <button type="button" onClick={() => void add(item).catch(() => undefined)} aria-label={`Añadir ${item.titleEs}`} className="grid size-9 shrink-0 place-items-center rounded-lg text-muted-foreground transition-colors hover:bg-accent hover:text-accent-foreground">
                <Plus className="size-4" />
              </button>
            </Tip>
          </li>
        ))}
      </ul>
      {data && items.length === 0 ? <p className="text-sm text-muted-foreground">No hay nada con ese nombre. Prueba con otra palabra.</p> : null}
      <p className="text-xs text-muted-foreground">Todo es de uso libre. Si algo pide nombrar al autor, Muninn lo apunta en los créditos del final.</p>
    </div>
  );
}
