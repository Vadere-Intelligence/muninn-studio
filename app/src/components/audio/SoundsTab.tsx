import { Pause, Play, Plus, Search } from 'lucide-react';
import * as React from 'react';
import { memo, useEffect, useMemo, useRef, useState } from 'react';
import { toast } from 'sonner';
import type { SoundsRequest } from '@/components/audio/AudioPanel';
import { type Transport } from '@/components/audio/shared';
import { SuggestedSongs } from '@/components/SuggestedSongs';
import { useAudioTools } from '@/components/audio/useVoices';
import { LibraryDownload } from '@/components/audio/LibraryDownload';
import { Input } from '@/components/ui/input';
import { SkeletonRows } from '@/components/ui/loading';
import { useSlow } from '@/lib/slow';
import { Segmented } from '@/components/ui/segmented';
import { Spinner } from '@/components/ui/spinner';
import { Tip } from '@/components/ui/tooltip';
import { addClip, nextClipId, trackOf } from '@/lib/audio';
import { setSongs } from '@/lib/edit';
import { clock } from '@/lib/format';
import { useMusicSuggest, type MatchSong } from '@/lib/musicMatch';
import { toastError } from '@/lib/errors';
import { tDynamic, useT } from '@/lib/i18n';
import { originalTitles, shownTitle } from '@/lib/libraryTitles';
import { fileUrl, rpc } from '@/lib/rpc';
import type { Session } from '@/lib/session';
import { useStable } from '@/lib/stable';
import type { AudioClip, Song } from '@/lib/types';
import { cn } from '@/lib/utils';
import { callWorking } from '@/lib/workingCall';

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

/** Songs keep their original title in every language; sounds are described, so they come in the person's language (Spanish when there is one). */
const titleOf = (item: Item, locale: string): string => (item.kind === 'music' || locale === 'en' ? item.title : item.titleEs || item.title);
const categoryOf = (id: string, labelEs: string): string => tDynamic(`audio.category.${id}`, labelEs);

/** One song or sound. Memoised, and only laid out when it is near the view: the library has hundreds, and each key typed in the search draws the panel again. */
const SoundRow = memo(function SoundRow({ item, playing, starting, onPreview, onAdd }: { item: Item; playing: boolean; starting: boolean; onPreview: (item: Item) => void; onAdd: (item: Item) => void }): React.JSX.Element {
  const { t, locale } = useT();
  const title = titleOf(item, locale);
  return (
    <li className="group flex items-center gap-2 rounded-xl bg-raised/60 p-1.5 pr-2 [contain-intrinsic-size:auto_52px] [content-visibility:auto] hover:bg-raised">
      <button type="button" onClick={() => onPreview(item)} aria-label={playing ? t('audio.sounds.stop', { title }) : t('audio.sounds.play', { title })} className="grid size-10 shrink-0 place-items-center rounded-lg bg-surface text-foreground hover:text-accent-text">
        {starting ? <Spinner /> : playing ? <Pause className="size-4 fill-current" /> : <Play className="size-4 fill-current" />}
      </button>
      <div className="min-w-0 flex-1">
        <div className="truncate text-sm font-medium">{title}</div>
        <div className="truncate text-xs text-muted-foreground">
          {t(item.credit ? 'audio.sounds.metaCredit' : 'audio.sounds.meta', {
            duration: item.duration < 1 ? t('audio.sounds.underOneSecond') : clock(item.duration),
            what: item.kind === 'music' ? item.author : categoryOf(item.category, item.categoryEs),
          })}
        </div>
      </div>
      <Tip label={item.kind === 'music' ? t('audio.sounds.addToMusic') : t('audio.sounds.placeHere')}>
        <button type="button" onClick={() => onAdd(item)} aria-label={t('audio.sounds.addAria', { title })} className="grid size-9 shrink-0 place-items-center rounded-lg text-muted-foreground transition-colors hover:bg-accent hover:text-accent-foreground">
          <Plus className="size-4" />
        </button>
      </Tip>
    </li>
  );
});

export function SoundsTab({ session, transport, onSelect, request = null }: { session: Session; transport: Transport; onSelect: (id: string) => void; request?: SoundsRequest | null }): React.JSX.Element {
  const { t } = useT();
  const tools = useAudioTools();
  // the tab is «Música»: songs first, sound effects one click away
  const [kind, setKind] = useState<'sound' | 'music'>(request?.kind ?? 'music');
  const [query, setQuery] = useState('');
  const [category, setCategory] = useState<string | null>(null);
  // opened again from the music label or «Añadir → Música de Muninn»: straight to that list
  useEffect(() => {
    if (request) {
      setKind(request.kind);
      setCategory(null);
    }
  }, [request]);
  // the answer and the list it belongs to: the songs never stay on screen under «Efectos de sonido» while the sounds come
  const [answer, setAnswer] = useState<{ kind: 'sound' | 'music'; reply: ListReply } | null>(null);
  const data = answer?.kind === kind ? answer.reply : null;
  const typed = useRef(query);
  const [playing, setPlaying] = useState<string | null>(null);
  const [starting, setStarting] = useState<string | null>(null);
  const startingSlow = useSlow(starting !== null);
  const audio = useRef<HTMLAudioElement | null>(null);

  useEffect(() => {
    let alive = true;
    // only typing waits a little for the next key
    const wait = typed.current === query ? 0 : 120;
    typed.current = query;
    const timer = setTimeout(() => {
      void rpc<ListReply>('library.list', { query, kind, category: category ?? undefined })
        .promise.then((r) => alive && setAnswer({ kind, reply: r }))
        .catch(() => undefined);
    }, wait);
    return () => {
      alive = false;
      clearTimeout(timer);
    };
  }, [query, kind, category, tools?.library.installed]);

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
    setStarting(item.id);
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
      toastError(t('audio.sounds.previewFailed'), e);
    } finally {
      setStarting(null);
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
      const used = await callWorking(t('editor.toast.adding'), () => rpc<{ file: string; song: Song | null; clip: AudioClip | null }>('library.use', { id: item.id }));
      if (used.song) {
        const current = trackOf(session.project.films[0]!, 'music')?.songs ?? [];
        // the server names library songs in Spanish: the film keeps the original title
        const song: Song = { ...used.song, title: shownTitle(await originalTitles(), item.id, used.song.title ?? '') || used.song.title };
        session.edit((p) => setSongs(p, [...current, song]));
        toast.success(t('audio.sounds.songAdded'));
      } else if (used.clip) {
        const film = session.project.films[0]!;
        const id = nextClipId(film, 'e');
        const clip = { ...used.clip, id, start: Math.round(transport.time() * 100) / 100 };
        session.edit((p) => addClip(p, 'effects', clip), { kind: 'none' });
        onSelect(id);
        toast.success(t('audio.sounds.soundPlaced'));
      }
    } catch (e) {
      toastError(t('audio.sounds.addFailed'), e);
      throw e;
    }
  };

  const onPreview = useStable((item: Item) => void preview(item));
  const onAdd = useStable((item: Item) => void add(item).catch(() => undefined));

  // Interface clicks (open, back, close) have no place in a family film.
  const items = (data?.items ?? []).filter((i) => i.category !== HIDDEN_CATEGORY);
  const categories = (data?.categories ?? []).filter((c) => c.id !== HIDDEN_CATEGORY);

  if (tools && !tools.library.installed) {
    return (
      <div className="space-y-2 rounded-xl bg-raised p-4 text-sm">
        <p className="font-medium">{t('audio.sounds.notInstalled')}</p>
        <p className="text-xs text-muted-foreground">{t('audio.sounds.notInstalledHint')}</p>
        <LibraryDownload />
      </div>
    );
  }

  return (
    <div className="space-y-4">
      <Segmented
        label={t('audio.sounds.whatLabel')}
        value={kind}
        onChange={(v) => {
          setKind(v);
          setCategory(null);
        }}
        options={[
          { value: 'music', label: t('audio.sounds.kindMusic') },
          { value: 'sound', label: t('audio.sounds.kindSounds') },
        ]}
      />
      <div className="relative">
        <Search className="pointer-events-none absolute left-3 top-3 size-4 text-muted-foreground" />
        <Input value={query} onChange={(e) => setQuery(e.target.value)} placeholder={kind === 'music' ? t('audio.sounds.searchMusicPlaceholder') : t('audio.sounds.searchPlaceholder')} aria-label={t('common.search')} className="w-full pl-9" />
      </div>
      {kind === 'music' ? <SuggestedSongs state={match} taken={takenIds} onAdd={addSuggested} onPickForMe={pickForMe} onBeforePlay={() => transport.pause()} /> : null}
      {data && categories.length > 1 ? (
        <div className="flex flex-wrap gap-1.5" role="group" aria-label={t('audio.sounds.categories')}>
          {categories.map((c) => (
            <button
              key={c.id}
              type="button"
              aria-pressed={category === c.id}
              onClick={() => setCategory(category === c.id ? null : c.id)}
              className={cn('h-8 rounded-full border px-3 text-xs transition-colors', category === c.id ? 'border-accent bg-accent/15 text-accent-text' : 'border-border text-muted-foreground hover:text-foreground')}
            >
              {categoryOf(c.id, c.labelEs)}
            </button>
          ))}
        </div>
      ) : null}
      {data ? null : <SkeletonRows rows={8} rowClassName="h-[52px] rounded-xl" label={t('common.loading')} className="space-y-1.5" />}
      <ul className="space-y-1.5">
        {items.map((item) => (
          <SoundRow key={item.id} item={item} playing={playing === item.id} starting={starting === item.id && startingSlow} onPreview={onPreview} onAdd={onAdd} />
        ))}
      </ul>
      {data && items.length === 0 ? <p className="text-sm text-muted-foreground">{t('audio.sounds.noResults')}</p> : null}
      <p className="text-xs text-muted-foreground">{t('audio.sounds.licenceNote')}</p>
    </div>
  );
}
