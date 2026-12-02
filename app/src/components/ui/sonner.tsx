import * as React from 'react';
import { Toaster as S } from 'sonner';

/** Notices sit low over the storyboard: never over the preview, the play/time row or the scrubber. */
export function Toaster({ theme }: { theme: 'dark' | 'light' }): React.JSX.Element {
  return (
    <S
      theme={theme}
      position="bottom-center"
      offset={16}
      toastOptions={{
        style: { background: 'var(--raised)', color: 'var(--foreground)', border: '1px solid var(--border)', borderRadius: '14px', fontFamily: 'var(--font-sans)' },
        classNames: {
          actionButton: '!h-8 !rounded-lg !bg-accent !px-3 !text-sm !font-medium !text-accent-foreground hover:!opacity-90',
        },
      }}
    />
  );
}
