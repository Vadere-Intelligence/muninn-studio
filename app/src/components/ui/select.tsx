import { Check, ChevronDown } from 'lucide-react';
import { Select as S } from 'radix-ui';
import * as React from 'react';
import { cn } from '@/lib/utils';

export interface SelectOption<T extends string> {
  value: T;
  label: string;
  /** Second, smaller line under the label (optional). */
  hint?: string;
  disabled?: boolean;
}

export interface SelectGroup<T extends string> {
  label: string;
  options: SelectOption<T>[];
}

interface Props<T extends string> {
  value: T;
  onChange: (value: T) => void;
  /** Accessible name of the control (also what e2e tests look for: `getByRole('combobox', { name })`). */
  label: string;
  options?: SelectOption<T>[];
  groups?: SelectGroup<T>[];
  placeholder?: string;
  disabled?: boolean;
  /** `default` is 40 px (same as buttons and inputs); `sm` is 32 px for dense rows (the whole row must use it). */
  size?: 'default' | 'sm';
  className?: string;
  id?: string;
}

/**
 * The app's own drop-down (Radix Select), in place of the native `<select>`: same height as buttons and inputs, themed in light and dark.
 * Rendered as `role="combobox"`; its items are `role="option"`.
 */
export function Select<T extends string>({ value, onChange, label, options, groups, placeholder, disabled, size = 'default', className, id }: Props<T>): React.JSX.Element {
  const all = groups ? groups.flatMap((g) => g.options) : (options ?? []);
  const current = all.find((o) => o.value === value);
  return (
    <S.Root value={value} onValueChange={(v) => onChange(v as T)} disabled={disabled}>
      <S.Trigger
        id={id}
        aria-label={label}
        className={cn(
          'inline-flex min-w-0 items-center justify-between gap-2 rounded-lg border border-border bg-raised text-left text-sm text-foreground transition-colors hover:border-muted-foreground/50 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-accent disabled:opacity-45 data-[placeholder]:text-muted-foreground',
          size === 'sm' ? 'h-8 px-2.5' : 'h-10 px-3',
          className,
        )}
      >
        <span className="min-w-0 truncate">
          <S.Value placeholder={placeholder}>{current?.label}</S.Value>
        </span>
        <S.Icon asChild>
          <ChevronDown className="size-4 shrink-0 text-muted-foreground" />
        </S.Icon>
      </S.Trigger>
      <S.Portal>
        <S.Content
          position="popper"
          sideOffset={6}
          collisionPadding={12}
          className="z-[60] max-h-[min(380px,var(--radix-select-content-available-height))] min-w-[var(--radix-select-trigger-width)] overflow-hidden rounded-xl border border-border bg-surface shadow-2xl data-[state=open]:animate-in data-[state=open]:fade-in-0 data-[state=open]:zoom-in-95 motion-reduce:animate-none"
        >
          <S.Viewport className="p-1">
            {groups
              ? groups.map((g, i) => (
                  <S.Group key={g.label}>
                    {i > 0 ? <S.Separator className="my-1 h-px bg-border" /> : null}
                    <S.Label className="px-3 pb-1 pt-2 text-xs font-medium text-muted-foreground">{g.label}</S.Label>
                    {g.options.map((o) => (
                      <Item key={o.value} option={o} />
                    ))}
                  </S.Group>
                ))
              : (options ?? []).map((o) => <Item key={o.value} option={o} />)}
          </S.Viewport>
        </S.Content>
      </S.Portal>
    </S.Root>
  );
}

function Item<T extends string>({ option }: { option: SelectOption<T> }): React.JSX.Element {
  return (
    <S.Item
      value={option.value}
      disabled={option.disabled}
      className="relative flex min-h-9 cursor-default select-none items-center rounded-lg py-1.5 pl-8 pr-3 text-sm outline-none data-[disabled]:opacity-45 data-[highlighted]:bg-raised"
    >
      <S.ItemIndicator className="absolute left-2.5 inline-flex">
        <Check className="size-4 text-accent-text" />
      </S.ItemIndicator>
      <span className="flex min-w-0 flex-col">
        <S.ItemText>{option.label}</S.ItemText>
        {option.hint ? <span className="text-xs text-muted-foreground">{option.hint}</span> : null}
      </span>
    </S.Item>
  );
}
