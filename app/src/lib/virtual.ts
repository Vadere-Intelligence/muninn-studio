/** Window maths for long horizontal lists (the storyboard of a film with thousands of scenes): only the items near the viewport are mounted. */

export interface Range {
  /** First mounted index. */
  start: number;
  /** One past the last mounted index. */
  end: number;
}

/** The items that must be mounted for a viewport, with `overscan` extra items on each side. */
export function visibleRange(scrollLeft: number, viewport: number, itemWidth: number, count: number, overscan = 10): Range {
  if (count <= 0 || itemWidth <= 0) {
    return { start: 0, end: 0 };
  }
  const first = Math.floor(Math.max(0, scrollLeft) / itemWidth);
  const last = Math.ceil((Math.max(0, scrollLeft) + Math.max(0, viewport)) / itemWidth);
  return { start: Math.max(0, first - overscan), end: Math.min(count, last + overscan) };
}

/** Scroll position that puts item `index` in the middle of the viewport (clamped to the scrollable width). */
export function scrollLeftFor(index: number, viewport: number, itemWidth: number, count: number, leading = 0): number {
  const centre = leading + index * itemWidth + itemWidth / 2;
  const max = Math.max(0, leading + count * itemWidth - viewport);
  return Math.min(max, Math.max(0, centre - viewport / 2));
}

/** Puts a reordered slice (what the drag-and-drop list reports) back into the full order. */
export function mergeWindowOrder(order: string[], range: Range, slice: string[]): string[] {
  return [...order.slice(0, range.start), ...slice, ...order.slice(range.end)];
}

/** Only changes the window when it really moved, so scrolling does not re-render every frame. */
export function sameRange(a: Range, b: Range): boolean {
  return a.start === b.start && a.end === b.end;
}
