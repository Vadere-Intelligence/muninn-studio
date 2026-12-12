import { Switch as S } from 'radix-ui';
import * as React from 'react';

export function Switch(props: React.ComponentProps<typeof S.Root>): React.JSX.Element {
  return (
    <S.Root
      // the inset ring keeps an «off» track visible on a raised card, in both themes
      className="inline-flex h-6 w-11 shrink-0 items-center rounded-full bg-raised p-0.5 ring-1 ring-inset ring-muted-foreground/45 transition-colors data-[state=checked]:bg-accent data-[state=checked]:ring-transparent"
      {...props}
    >
      <S.Thumb className="block size-5 rounded-full bg-foreground shadow transition-transform data-[state=checked]:translate-x-5 data-[state=checked]:bg-accent-foreground" />
    </S.Root>
  );
}
