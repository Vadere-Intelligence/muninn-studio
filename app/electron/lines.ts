// Cuts the text of a pipe into lines. Free of Electron imports so the unit tests can load it.

/**
 * Gathers the pieces of a stream and hands over each whole line. Only the new piece is searched for the end of the line and the pieces are joined
 * once: the answer of a big library or a long film is several MB in pieces of 64 KB, and looking through all of it again with every piece stops
 * the main process (the window then does not answer the desktop).
 */
export class LineReader {
  private pieces: string[] = [];

  constructor(private readonly onLine: (line: string) => void) {}

  push(chunk: string): void {
    let from = 0;
    for (let end = chunk.indexOf('\n'); end >= 0; end = chunk.indexOf('\n', from)) {
      this.pieces.push(chunk.slice(from, end));
      const line = (this.pieces.length === 1 ? this.pieces[0]! : this.pieces.join('')).trim();
      this.pieces = [];
      from = end + 1;
      if (line) {
        this.onLine(line);
      }
    }
    if (from < chunk.length) {
      this.pieces.push(from === 0 ? chunk : chunk.slice(from));
    }
  }

  /** Forgets half a line (the program that was writing it has gone). */
  clear(): void {
    this.pieces = [];
  }
}
