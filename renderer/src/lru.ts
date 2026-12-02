/**
 * Least-recently-used set with a weight per entry (texture bytes). `touch` marks an entry as just used; `evict` returns the keys that must go
 * to bring the total weight under the budget, oldest first, never the `protect`ed ones and never leaving fewer than `keepAtLeast` entries.
 * The renderer uses it to cap the GPU memory of decoded photos in a film with thousands of scenes.
 */
export class WeightedLru<K> {
  private readonly entries = new Map<K, number>();
  private total = 0;

  get size(): number {
    return this.entries.size;
  }

  get weight(): number {
    return this.total;
  }

  has(key: K): boolean {
    return this.entries.has(key);
  }

  /** Adds the entry (or refreshes it, replacing its weight) as the most recently used. */
  touch(key: K, weight?: number): void {
    const previous = this.entries.get(key);
    const next = weight ?? previous ?? 0;
    if (previous !== undefined) {
      this.total -= previous;
      this.entries.delete(key);
    }
    this.entries.set(key, next);
    this.total += next;
  }

  remove(key: K): void {
    const previous = this.entries.get(key);
    if (previous !== undefined) {
      this.total -= previous;
      this.entries.delete(key);
    }
  }

  /** Keys to drop (already removed from the set) so that the weight fits `budget`. */
  evict(budget: number, protect: ReadonlySet<K> = new Set(), keepAtLeast = 0): K[] {
    const dropped: K[] = [];
    for (const [key, weight] of this.entries) {
      if (this.total <= budget || this.entries.size <= keepAtLeast) {
        break;
      }
      if (protect.has(key)) {
        continue;
      }
      this.entries.delete(key);
      this.total -= weight;
      dropped.push(key);
    }
    return dropped;
  }

  clear(): void {
    this.entries.clear();
    this.total = 0;
  }
}
