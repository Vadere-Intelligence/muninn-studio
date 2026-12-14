// Project files the system hands to Muninn: a double click on a `.muninn` (macOS sends `open-file`; Windows and Linux start the program with the
// file as an argument, or pass it to the running one through `second-instance`).

/** A file Muninn opens as a film: a `.muninn` project or an old `.muninn.json`. */
export function isProjectArgument(arg: string): boolean {
  const lower = arg.toLowerCase();
  return lower.endsWith('.muninn') || lower.endsWith('.muninn.json');
}

/** The project file among the arguments of the program (the last one wins), or null; switches and files that are not there are skipped. */
export function projectFromArgs(argv: readonly string[], exists: (file: string) => boolean): string | null {
  for (let i = argv.length - 1; i >= 1; i--) {
    const arg = argv[i]!;
    if (!arg.startsWith('-') && isProjectArgument(arg) && exists(arg)) {
      return arg;
    }
  }
  return null;
}

/**
 * Holds the project the system asked for until the page can take it: a file opened before the window exists (macOS sends it before `ready`) waits
 * here, and one that arrives later goes straight to the page.
 */
export class PendingOpen {
  private file: string | null = null;
  private deliver: ((file: string) => void) | null = null;

  /** The system asked to open a file. */
  request(file: string): void {
    if (this.deliver) {
      this.deliver(file);
    } else {
      this.file = file;
    }
  }

  /** The page is listening: what waited is handed over now, and the next files go to it at once. */
  attach(deliver: (file: string) => void): void {
    this.deliver = deliver;
    const waiting = this.take();
    if (waiting) {
      deliver(waiting);
    }
  }

  /** The page went away (a reload): files wait again. */
  detach(): void {
    this.deliver = null;
  }

  take(): string | null {
    const file = this.file;
    this.file = null;
    return file;
  }
}
