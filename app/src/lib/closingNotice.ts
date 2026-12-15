import { CLOSING_NOTICE_AFTER_MS } from '@shared/api';

/** When «Guardando la película antes de cerrar…» is on screen: while the last save before closing goes on, once it has lasted a moment (R4-2). */
export class ClosingNotice {
  private timer: ReturnType<typeof setTimeout> | null = null;
  /** The close request the notice belongs to: one that the person gave up on may still be saving when they close again. */
  private latest = 0;

  constructor(
    private readonly show: (on: boolean) => void,
    private readonly afterMs = CLOSING_NOTICE_AFTER_MS,
  ) {}

  /** Runs the save of one close request, with the notice while it lasts. */
  async during<T>(save: () => Promise<T>): Promise<T> {
    this.hide();
    const mine = ++this.latest;
    this.timer = setTimeout(() => {
      this.timer = null;
      this.show(true);
    }, this.afterMs);
    try {
      return await save();
    } finally {
      if (mine === this.latest) {
        this.hide();
      }
    }
  }

  /** The window is not closing any more. */
  hide(): void {
    if (this.timer) {
      clearTimeout(this.timer);
      this.timer = null;
    }
    this.show(false);
  }
}
