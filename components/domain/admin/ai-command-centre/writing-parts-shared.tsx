'use client';

import type { ReactNode } from 'react';
import { Button } from '@/components/admin/ui/button';
import { Notice } from './shared';

/** A generic JSON object. The parts editor never models the whole content: it replaces ONE part and leaves every other property (including the private
 *  underscore keys such as _generation and _import) exactly as the server stored it. */
export type JsonObject = Record<string, unknown>;

export function isObject(value: unknown): value is JsonObject {
  return typeof value === 'object' && value !== null && !Array.isArray(value);
}

/** The value itself when it is an object (so a change is made in place), otherwise a new empty object. */
export function objectOf(value: unknown): JsonObject {
  return isObject(value) ? value : {};
}

/** Sets a text property, or removes it when the text is empty, so an emptied optional field does not leave an empty string behind. */
export function setText(target: JsonObject, key: string, value: string) {
  const text = value.trim();
  if (text) target[key] = text;
  else delete target[key];
}

/** One trimmed, non-empty line per entry. */
export function linesOf(text: string): string[] {
  return text
    .split('\n')
    .map((l) => l.trim())
    .filter(Boolean);
}

export interface PartMessage {
  key: string;
  tone: 'ok' | 'error';
  text: string;
}

/** What every part receives from the editor: who may save, which save is running, the last result, and the one function that saves. */
export interface PartContext {
  canEdit: boolean;
  busyKey: string | null;
  message: PartMessage | null;
  /** Reads the latest saved version, lets `mutate` change ONE part of it, and stores the result as a new draft version. Resolves true when the version was saved, false when it was not (the reason is in `message`). */
  save: (key: string, label: string, mutate: (root: JsonObject) => void) => Promise<boolean>;
}

interface SectionProps {
  partKey: string;
  title: string;
  hint: string;
  ctx: PartContext;
  /** False while the part is incomplete (for example an empty case-note line): Save stays off. */
  valid: boolean;
  onSave: () => void;
  children: ReactNode;
}

/** One independent editor: its own fields, its own Save button, its own result message. */
export function PartSection({ partKey, title, hint, ctx, valid, onSave, children }: SectionProps) {
  return (
    <section className="space-y-3 rounded-admin-lg border border-admin-border p-3" aria-label={title}>
      <div>
        <h3 className="text-sm font-semibold text-admin-fg-default">{title}</h3>
        <p className="text-xs text-admin-fg-muted">{hint}</p>
      </div>
      {children}
      {ctx.canEdit ? (
        <Button size="sm" className="min-h-11" loading={ctx.busyKey === partKey} disabled={ctx.busyKey !== null || !valid} onClick={onSave}>
          Save this part as a new draft version
        </Button>
      ) : null}
      {ctx.message && ctx.message.key === partKey ? <Notice tone={ctx.message.tone}>{ctx.message.text}</Notice> : null}
    </section>
  );
}
