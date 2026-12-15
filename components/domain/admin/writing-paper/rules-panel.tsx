'use client';

import { useCallback, useEffect, useState, type FormEvent } from 'react';
import { Pencil, Plus, Trash2 } from 'lucide-react';
import { SettingsSection } from '@/components/admin/layout/admin-settings-layout';
import {
  AlertDialog,
  AlertDialogAction,
  AlertDialogCancel,
  AlertDialogContent,
  AlertDialogDescription,
  AlertDialogFooter,
  AlertDialogHeader,
  AlertDialogTitle,
} from '@/components/admin/ui/alert-dialog';
import { Badge } from '@/components/admin/ui/badge';
import { Button, buttonVariants } from '@/components/admin/ui/button';
import { Card, CardContent } from '@/components/admin/ui/card';
import { Input } from '@/components/admin/ui/input';
import { Label } from '@/components/admin/ui/label';
import { NativeSelect } from '@/components/admin/ui/native-select';
import { Skeleton } from '@/components/admin/ui/skeleton';
import { Switch } from '@/components/admin/ui/switch';
import {
  deleteWritingPaperAdminRule,
  listWritingPaperAdminRules,
  upsertWritingPaperAdminRule,
} from '@/lib/writing/paper-api';
import type { WritingPaperAccessRule, WritingPaperRuleScope } from '@/lib/writing/paper-types';
import { errorText, fmtDateTime } from './format';

const SCOPES: Array<{ value: WritingPaperRuleScope; label: string }> = [
  { value: 'profession', label: 'Profession' },
  { value: 'plan', label: 'Plan (package)' },
  { value: 'user', label: 'User (candidate)' },
];

const KEY_HINT: Record<WritingPaperRuleScope, string> = {
  profession: 'Lowercase, hyphenated profession id (underscores become hyphens), e.g. occupational-therapy.',
  plan: 'The plan (package) code; stored in lowercase.',
  user: 'The candidate user id exactly as stored (case-sensitive).',
};

interface FormState {
  scope: WritingPaperRuleScope;
  key: string;
  enabled: boolean;
  note: string;
}

const EMPTY_FORM: FormState = { scope: 'profession', key: '', enabled: true, note: '' };

export function PaperRulesPanel() {
  const [rules, setRules] = useState<WritingPaperAccessRule[] | null>(null);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [form, setForm] = useState<FormState>(EMPTY_FORM);
  const [editing, setEditing] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [message, setMessage] = useState('');
  const [toDelete, setToDelete] = useState<WritingPaperAccessRule | null>(null);

  const load = useCallback(async () => {
    setLoadError(null);
    try {
      const res = await listWritingPaperAdminRules();
      setRules(res.items);
    } catch (err) {
      setLoadError(errorText(err));
    }
  }, []);

  useEffect(() => {
    void load();
  }, [load]);

  const reset = () => {
    setForm(EMPTY_FORM);
    setEditing(false);
  };

  const keyTrimmed = form.key.trim();

  const submit = async (e: FormEvent) => {
    e.preventDefault();
    if (!keyTrimmed) return;
    setBusy(true);
    setError(null);
    setMessage('');
    try {
      const saved = await upsertWritingPaperAdminRule({
        scope: form.scope,
        key: keyTrimmed,
        enabled: form.enabled,
        note: form.note.trim() ? form.note.trim() : null,
      });
      setMessage(`${editing ? 'Updated' : 'Added'} ${form.scope} rule "${saved.key}".`);
      reset();
      await load();
    } catch (err) {
      setError(errorText(err));
    } finally {
      setBusy(false);
    }
  };

  const remove = async (rule: WritingPaperAccessRule) => {
    setBusy(true);
    setError(null);
    setMessage('');
    try {
      await deleteWritingPaperAdminRule(rule.id);
      setMessage(`Deleted ${rule.scope} rule "${rule.key}". It now follows the global switch.`);
      if (editing && form.scope === rule.scope && form.key === rule.key) reset();
      await load();
    } catch (err) {
      setError(errorText(err));
    } finally {
      setBusy(false);
    }
  };

  return (
    <SettingsSection
      id="access-rules"
      title="Access rules"
      description="Resolution order: candidate > package > profession > global switch. No rule = follow the global switch."
    >
      <div className="space-y-5">
        <div aria-live="polite" role="status" className="text-sm text-success-strong empty:hidden">{message}</div>
        {error ? <p role="alert" className="text-sm text-danger-strong">{error}</p> : null}

        {loadError ? (
          <Card surface="tinted-danger">
            <CardContent className="p-4 text-sm text-danger-strong" role="alert">{loadError}</CardContent>
          </Card>
        ) : !rules ? (
          <Skeleton className="h-24 w-full" />
        ) : (
          <div className="overflow-x-auto">
            <table className="w-full text-sm">
              <caption className="sr-only">Paper-Based access rules</caption>
              <thead>
                <tr className="text-2xs uppercase tracking-wider text-admin-fg-muted">
                  <th scope="col" className="px-3 py-2 text-start">Scope</th>
                  <th scope="col" className="px-3 py-2 text-start">Key</th>
                  <th scope="col" className="px-3 py-2 text-start">Rule</th>
                  <th scope="col" className="px-3 py-2 text-start">Note</th>
                  <th scope="col" className="px-3 py-2 text-start">Updated</th>
                  <th scope="col" className="px-3 py-2 text-end">Actions</th>
                </tr>
              </thead>
              <tbody>
                {rules.length === 0 ? (
                  <tr><td colSpan={6} className="px-3 py-3 text-admin-fg-muted">No rules. Everyone follows the global switch.</td></tr>
                ) : rules.map((r) => (
                  <tr key={r.id} className="border-t border-admin-border align-top">
                    <td className="px-3 py-2 capitalize">{r.scope}</td>
                    <td className="px-3 py-2 font-medium text-admin-fg-strong break-all">{r.key}</td>
                    <td className="px-3 py-2">
                      {r.enabled ? <Badge variant="success">Enabled</Badge> : <Badge variant="danger">Disabled</Badge>}
                    </td>
                    <td className="px-3 py-2 text-admin-fg-muted">{r.note ?? 'None'}</td>
                    <td className="px-3 py-2 text-xs text-admin-fg-muted">
                      {fmtDateTime(r.updatedAt)}
                      {r.updatedBy ? <span className="block">{r.updatedBy}</span> : null}
                    </td>
                    <td className="px-3 py-2">
                      <div className="flex justify-end gap-2">
                        <Button
                          variant="outline"
                          size="sm"
                          startIcon={<Pencil className="h-3.5 w-3.5" />}
                          disabled={busy}
                          aria-label={`Edit ${r.scope} rule ${r.key}`}
                          onClick={() => {
                            setForm({ scope: r.scope, key: r.key, enabled: r.enabled, note: r.note ?? '' });
                            setEditing(true);
                            setMessage('');
                            setError(null);
                          }}
                        >
                          Edit
                        </Button>
                        <Button
                          variant="outline"
                          size="sm"
                          startIcon={<Trash2 className="h-3.5 w-3.5" />}
                          disabled={busy}
                          aria-label={`Delete ${r.scope} rule ${r.key}`}
                          onClick={() => setToDelete(r)}
                        >
                          Delete
                        </Button>
                      </div>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}

        <form onSubmit={(e) => void submit(e)} className="rounded-admin-lg border border-admin-border p-4" aria-label={editing ? 'Edit access rule' : 'Add access rule'}>
          <h3 className="text-sm font-semibold text-admin-fg-strong">{editing ? 'Edit rule' : 'Add rule'}</h3>
          <div className="mt-3 grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
            <NativeSelect
              label="Scope"
              options={SCOPES}
              value={form.scope}
              disabled={editing || busy}
              onChange={(e) => setForm((f) => ({ ...f, scope: e.target.value as WritingPaperRuleScope }))}
            />
            <Input
              label="Key"
              hint={KEY_HINT[form.scope]}
              value={form.key}
              maxLength={128}
              disabled={editing || busy}
              required
              onChange={(e) => setForm((f) => ({ ...f, key: e.target.value }))}
            />
            <Input
              label="Note"
              hint="Optional. Why this rule exists."
              value={form.note}
              maxLength={256}
              disabled={busy}
              onChange={(e) => setForm((f) => ({ ...f, note: e.target.value }))}
            />
            <div className="flex flex-col gap-1.5">
              <Label htmlFor="paper-rule-enabled">Paper-Based for this key</Label>
              <div className="flex h-10 items-center gap-2">
                <Switch
                  id="paper-rule-enabled"
                  checked={form.enabled}
                  disabled={busy}
                  onCheckedChange={(v) => setForm((f) => ({ ...f, enabled: v }))}
                />
                <span className="text-sm text-admin-fg-default">{form.enabled ? 'Enabled' : 'Disabled'}</span>
              </div>
            </div>
          </div>
          <div className="mt-4 flex flex-wrap gap-2">
            <Button type="submit" variant="primary" size="sm" startIcon={<Plus className="h-4 w-4" />} disabled={!keyTrimmed} loading={busy}>
              {editing ? 'Save rule' : 'Add rule'}
            </Button>
            {editing ? (
              <Button type="button" variant="outline" size="sm" disabled={busy} onClick={reset}>
                Cancel edit
              </Button>
            ) : null}
          </div>
          {editing ? (
            <p className="mt-2 text-xs text-admin-fg-muted">Scope and key identify the rule; to change them, delete it and add a new one.</p>
          ) : null}
        </form>
      </div>

      <AlertDialog open={toDelete !== null} onOpenChange={(open) => { if (!open) setToDelete(null); }}>
        <AlertDialogContent>
          <AlertDialogHeader>
            <AlertDialogTitle>Delete this access rule?</AlertDialogTitle>
            <AlertDialogDescription>
              {toDelete ? `The ${toDelete.scope} rule "${toDelete.key}" is removed and that key follows the next rule down, or the global switch.` : ''}
            </AlertDialogDescription>
          </AlertDialogHeader>
          <AlertDialogFooter>
            <AlertDialogCancel>Keep rule</AlertDialogCancel>
            <AlertDialogAction
              className={buttonVariants({ variant: 'destructive' })}
              onClick={() => { if (toDelete) void remove(toDelete); }}
            >
              Delete rule
            </AlertDialogAction>
          </AlertDialogFooter>
        </AlertDialogContent>
      </AlertDialog>
    </SettingsSection>
  );
}
