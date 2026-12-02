import * as React from 'react';
import { Toaster as S } from 'sonner';

export function Toaster({ theme }: { theme: 'dark' | 'light' }): React.JSX.Element {
  return (
    <S
      theme={theme}
      position="bottom-center"
      offset={150}
      toastOptions={{ style: { background: 'var(--raised)', color: 'var(--foreground)', border: '1px solid var(--border)', borderRadius: '14px', fontFamily: 'var(--font-sans)' } }}
    />
  );
}
