import { ToggleGroup } from 'radix-ui';
import * as React from 'react';
import { cn } from '@/lib/utils';

export interface Option<T extends string> {
  value: T;
  label: string;
}

/** Single-choice segmented control (shadcn ToggleGroup, same 40px height as buttons and inputs). */
export function Segmented<T extends string>({ value, onChange, options, label, className, fill = false, disabled = false }: { value: T; onChange: (v: T) => void; options: Option<T>[]; label: string; className?: string; fill?: boolean; disabled?: boolean }): React.JSX.Element {
  return (
    <ToggleGroup.Root
      type="single"
      value={value}
      aria-label={label}
      disabled={disabled}
      onValueChange={(v) => {
        if (v) {
          onChange(v as T);
        }
      }}
      className={cn('inline-flex h-10 items-center gap-1 rounded-lg bg-raised p-1', fill && 'flex w-full', className)}
    >
      {options.map((o) => (
        <ToggleGroup.Item
          key={o.value}
          value={o.value}
          className={cn('h-8 rounded-md px-4 text-sm font-medium text-muted-foreground transition-colors hover:text-foreground disabled:cursor-not-allowed disabled:opacity-50 disabled:hover:text-muted-foreground data-[state=on]:bg-surface data-[state=on]:text-foreground data-[state=on]:shadow-sm', fill && 'min-w-0 flex-1 truncate px-2')}
        >
          {o.label}
        </ToggleGroup.Item>
      ))}
    </ToggleGroup.Root>
  );
}
