import * as React from 'react';

/** Wordmark: an amber lens (the raven's eye) and the name. */
export function Brand({ className }: { className?: string }): React.JSX.Element {
  return (
    <div className={`flex items-center gap-3 ${className ?? ''}`}>
      <svg width="28" height="28" viewBox="0 0 28 28" aria-hidden="true">
        <circle cx="14" cy="14" r="13" fill="var(--accent)" />
        <circle cx="14" cy="14" r="7.5" fill="var(--background)" />
        <circle cx="16.5" cy="11.5" r="2.6" fill="var(--accent)" />
      </svg>
      <span className="font-display text-xl font-semibold tracking-tight">Muninn</span>
    </div>
  );
}
