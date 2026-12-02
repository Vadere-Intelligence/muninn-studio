import { ImagePlus, Plus, X } from 'lucide-react';
import { Dialog as D } from 'radix-ui';
import * as React from 'react';
import { useEffect, useMemo, useState } from 'react';
import { Button } from '@/components/ui/button';
import { baseName } from '@/lib/format';
import { thumbnail } from '@/lib/media';
import { errorMessage, fileUrl, rpc } from '@/lib/rpc';
import type { ExcludedItem, Project } from '@/lib/types';

const GROUPS: { id: string; title: string; test: (codes: string[]) => boolean }[] = [
  { id: 'removed', title: 'Las que quitaste tú', test: (c) => c.includes('removed') },
  { id: 'dup', title: 'Muy parecidas a otra', test: (c) => c.includes('duplicate') || c.includes('burst') },
  { id: 'blur', title: 'Movidas o desenfocadas', test: (c) => c.includes('blurry') },
  { id: 'shot', title: 'Capturas y documentos', test: (c) => c.includes('screenshot') || c.includes('document') || c.includes('meme') },
  { id: 'light', title: 'Muy oscuras, muy claras o vacías', test: (c) => c.includes('dark') || c.includes('bright') || c.includes('exposure') || c.includes('blank') },
  { id: 'other', title: 'Otras', test: () => true },
];

/** True once the element has come near the viewport (and stays true): thumbnails of a list of thousands load only for the rows that were seen. */
function useSeen(ref: React.RefObject<HTMLElement | null>): boolean {
  const [seen, setSeen] = useState(false);
  useEffect(() => {
    const el = ref.current;
    if (!el || seen) {
      return;
    }
    const observer = new IntersectionObserver(
      (entries) => {
        if (entries.some((e) => e.isIntersecting)) {
          setSeen(true);
          observer.disconnect();
        }
      },
      { rootMargin: '240px' },
    );
    observer.observe(el);
    return () => observer.disconnect();
  }, [ref, seen]);
  return seen;
}

function Row({ item, onAdd, busy }: { item: ExcludedItem; onAdd: () => void; busy: boolean }): React.JSX.Element {
  const [src, setSrc] = useState<string | null>(null);
  const rowRef = React.useRef<HTMLLIElement>(null);
  const seen = useSeen(rowRef);
  useEffect(() => {
    if (!seen) {
      return;
    }
    let alive = true;
    void thumbnail(item.source, 160)
      .then((p) => alive && setSrc(p))
      .catch(() => undefined);
    return () => {
      alive = false;
    };
  }, [item.source, seen]);
  return (
    <li ref={rowRef} style={{ contentVisibility: 'auto', containIntrinsicSize: 'auto 66px' }} className="flex items-center gap-3 rounded-lg p-1.5 hover:bg-raised/60">
      <div className="h-[54px] w-24 shrink-0 overflow-hidden rounded-md bg-raised">{src ? <img src={fileUrl(src)} alt="" className="size-full object-cover" draggable={false} /> : null}</div>
      <div className="min-w-0 flex-1">
        <p className="truncate text-sm font-medium" title={item.source}>
          {baseName(item.source)}
        </p>
        <p className="text-xs text-muted-foreground">{item.reasons[0] ?? 'Muninn la ha dejado fuera.'}</p>
      </div>
      <Button variant="secondary" className="h-9 px-3" disabled={busy} onClick={onAdd} aria-label={`Añadir ${baseName(item.source)}`}>
        <Plus /> Añadir
      </Button>
    </li>
  );
}

/** Photos and videos Muninn left out, with the reason in plain words and a button to bring each one back where it belongs by date. */
export function ExcludedDrawer({ open, onOpenChange, project, onAdded, onAddFiles }: { open: boolean; onOpenChange: (open: boolean) => void; project: Project; onAdded: (project: Project, count: number) => void; onAddFiles: () => void }): React.JSX.Element {
  const [items, setItems] = useState<ExcludedItem[] | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    if (!open) {
      return;
    }
    let alive = true;
    setItems(null);
    rpc<{ items: ExcludedItem[] }>('project.excluded', { project })
      .promise.then((r) => alive && setItems(r.items))
      .catch((e) => alive && setError(errorMessage(e)));
    return () => {
      alive = false;
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [open, project.films[0]?.excluded]);

  const groups = useMemo(() => {
    const taken = new Set<string>();
    return GROUPS.map((g) => {
      const list = (items ?? []).filter((i) => !taken.has(i.source) && g.test(i.reasonCodes));
      list.forEach((i) => taken.add(i.source));
      return { ...g, list };
    }).filter((g) => g.list.length > 0);
  }, [items]);

  const add = async (sources: string[]): Promise<void> => {
    setBusy(true);
    try {
      const reply = await rpc<{ project: Project }>('project.addMedia', { project, sources }).promise;
      onAdded(reply.project, sources.length);
      setItems((prev) => (prev ?? []).filter((i) => !sources.includes(i.source)));
    } catch (e) {
      setError(errorMessage(e));
    } finally {
      setBusy(false);
    }
  };

  return (
    <D.Root open={open} onOpenChange={onOpenChange}>
      <D.Portal>
        <D.Overlay className="fixed inset-0 z-40 bg-black/50 data-[state=open]:animate-in data-[state=open]:fade-in-0" />
        <D.Content className="fixed inset-y-0 right-0 z-50 flex w-[min(460px,100vw)] flex-col border-l border-border bg-surface shadow-2xl outline-none data-[state=open]:animate-in data-[state=open]:slide-in-from-right-8 data-[state=open]:fade-in-0">
          <header className="flex shrink-0 items-start justify-between gap-3 px-6 pb-3 pt-6">
            <div>
              <D.Title className="font-display text-2xl font-semibold tracking-tight">Lo que quedó fuera</D.Title>
              <D.Description className="mt-1 text-sm text-muted-foreground">Fotos que Muninn no ha puesto en la película. Añade las que quieras: se colocan según su fecha.</D.Description>
            </div>
            <D.Close className="grid size-9 shrink-0 place-items-center rounded-lg text-muted-foreground hover:bg-raised hover:text-foreground" aria-label="Cerrar">
              <X className="size-4" />
            </D.Close>
          </header>
          <div className="min-h-0 flex-1 space-y-6 overflow-y-auto px-6 pb-6">
            {items === null && !error ? <p className="py-8 text-center text-sm text-muted-foreground">Un momento…</p> : null}
            {error ? <p className="text-sm text-destructive select-text">{error}</p> : null}
            {items?.length === 0 ? <p className="py-8 text-center text-sm text-muted-foreground">Muninn ha usado todas tus fotos.</p> : null}
            {groups.map((g) => (
              <section key={g.id} className="space-y-1.5">
                <h3 className="text-sm font-medium">
                  {g.title} <span className="font-normal text-muted-foreground">· {g.list.length}</span>
                </h3>
                <ul>
                  {g.list.map((item) => (
                    <Row key={item.source} item={item} busy={busy} onAdd={() => void add([item.source])} />
                  ))}
                </ul>
              </section>
            ))}
          </div>
          <footer className="shrink-0 border-t border-border px-6 py-4">
            <Button variant="secondary" className="w-full" onClick={onAddFiles}>
              <ImagePlus /> Añadir fotos desde otra carpeta…
            </Button>
          </footer>
        </D.Content>
      </D.Portal>
    </D.Root>
  );
}
