import { ChevronsLeftRight } from 'lucide-react';
import * as React from 'react';
import { useRef } from 'react';
import { splitFromKey, splitFromPointer } from '@/lib/splitView';
import { useT } from '@/lib/i18n';
import { cn } from '@/lib/utils';

/**
 * The grip of a before / after divider, drawn over the picture: a round knob with ↔ on the line (and the line itself when `line` is set;
 * the preview draws its own line in the shader). Dragging it, or anywhere on the thin strip around the line, moves the divider; the arrows
 * move it from the keyboard. It measures against its parent, which must be the picture's box (zoom transforms included).
 */
export function SplitHandle({ value, onChange, line = false, className, testId = 'split-handle' }: { value: number; onChange: (v: number) => void; line?: boolean; className?: string; testId?: string }): React.JSX.Element {
  const { t } = useT();
  const self = useRef<HTMLDivElement>(null);
  const dragging = useRef(false);
  const place = (clientX: number): void => {
    const box = self.current?.parentElement?.getBoundingClientRect();
    if (box) {
      onChange(splitFromPointer(clientX, box.left, box.width));
    }
  };
  return (
    <div
      ref={self}
      role="slider"
      tabIndex={0}
      aria-label={t('editor.photo.divider')}
      aria-valuemin={0}
      aria-valuemax={100}
      aria-valuenow={Math.round(value * 100)}
      aria-orientation="horizontal"
      data-testid={testId}
      className={cn('group/split absolute inset-y-0 z-20 w-6 -translate-x-1/2 cursor-ew-resize touch-none select-none focus-visible:outline-none', className)}
      // in a box that scales with the photo, the grip keeps its size on the screen
      style={{ left: `${value * 100}%`, scale: 'calc(1 / var(--zoom, 1)) 1' }}
      onPointerDown={(e) => {
        if (e.button !== 0) {
          return;
        }
        // the handle wins over the picture's own gestures (pan, click to play)
        e.stopPropagation();
        e.preventDefault();
        e.currentTarget.setPointerCapture(e.pointerId);
        dragging.current = true;
      }}
      onPointerMove={(e) => {
        if (dragging.current) {
          place(e.clientX);
        }
      }}
      onPointerUp={() => (dragging.current = false)}
      onPointerCancel={() => (dragging.current = false)}
      onClick={(e) => e.stopPropagation()}
      onDoubleClick={(e) => e.stopPropagation()}
      onKeyDown={(e) => {
        const next = splitFromKey(value, e.key, e.shiftKey);
        if (next !== null) {
          e.preventDefault();
          e.stopPropagation();
          onChange(next);
        }
      }}
    >
      <SplitKnob line={line} />
    </div>
  );
}

/** The look of the divider's grip (a line and a round ↔ knob), for comparers that handle the dragging themselves. */
export function SplitKnob({ line = true, at }: { line?: boolean; at?: number }): React.JSX.Element {
  const place = at === undefined ? undefined : ({ left: `${at * 100}%` } as React.CSSProperties);
  return (
    <span className={cn('pointer-events-none', place ? 'absolute inset-y-0 w-6 -translate-x-1/2' : 'contents')} style={place} aria-hidden="true">
      {line ? <span className="absolute inset-y-0 left-1/2 w-0.5 -translate-x-1/2 bg-white shadow-[0_0_0_1px_rgba(0,0,0,0.35)]" /> : null}
      <span style={at === undefined ? { transform: 'scaleY(calc(1 / var(--zoom, 1)))' } : { transform: 'scale(calc(1 / var(--zoom, 1)))' }} className="absolute left-1/2 top-1/2 grid size-9 -translate-x-1/2 -translate-y-1/2 place-items-center rounded-full bg-white text-neutral-900 shadow-[0_2px_10px_rgba(0,0,0,0.45)] ring-1 ring-black/10 transition-transform group-hover/split:scale-110 group-focus-visible/split:ring-2 group-focus-visible/split:ring-accent">
        <ChevronsLeftRight className="size-5" />
      </span>
    </span>
  );
}
