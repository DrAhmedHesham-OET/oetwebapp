'use client';

import { useCallback, useEffect, useState } from 'react';
import { BookOpen, Plus, RefreshCcw, TestTube, Trash2 } from 'lucide-react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent } from '@/components/admin/ui/card';
import { Input } from '@/components/admin/ui/input';
import { NativeSelect } from '@/components/admin/ui/native-select';
import { Textarea } from '@/components/admin/ui/textarea';
import { Drawer } from '@/components/ui/modal';
import { PageHeader } from '@/components/admin/ui/page-header';
import { apiClient } from '@/lib/api';
import type { WritingCanonRuleV2Dto } from '@/lib/writing/types';

interface CanonRuleUpsertForm {
  id: string;
  category: string;
  appliesToLetterTypes: string;
  appliesToProfessions: string;
  severity: 'high' | 'medium' | 'low';
  ruleText: string;
  correctExamples: string;
  incorrectExamples: string;
  detectionType: 'regex' | 'llm' | 'structural';
  detectionConfig: string;
  lessonId: string;
  version: string;
  active: boolean;
  isNew: boolean;
}

const EMPTY_FORM: CanonRuleUpsertForm = {
  id: '',
  category: 'style',
  appliesToLetterTypes: '',
  appliesToProfessions: '',
  severity: 'medium',
  ruleText: '',
  correctExamples: '',
  incorrectExamples: '',
  detectionType: 'regex',
  detectionConfig: '{}',
  lessonId: '',
  version: '1.0',
  active: true,
  isNew: true,
};

export default function AdminWritingCanonPage() {
  const [rules, setRules] = useState<WritingCanonRuleV2Dto[]>([]);
  const [editing, setEditing] = useState<CanonRuleUpsertForm | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState<string | null>(null);
  const [testText, setTestText] = useState('');
  const [testRuleId, setTestRuleId] = useState('');
  const [testResult, setTestResult] = useState<string | null>(null);

  const load = useCallback(async () => {
    try {
      const r = await apiClient.get<{ items: WritingCanonRuleV2Dto[] }>('/v1/admin/writing/canon');
      setRules(r.items.slice().sort((a, b) => a.id.localeCompare(b.id)));
      setError(null);
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Failed to load canon rules.');
    }
  }, []);

  useEffect(() => {
    void load();
  }, [load]);

  const save = async () => {
    if (!editing) return;
    setBusy('save');
    try {
      let detectionConfig: unknown = {};
      try {
        detectionConfig = JSON.parse(editing.detectionConfig);
      } catch {
        setError('Detection config must be valid JSON.');
        setBusy(null);
        return;
      }
      const payload = {
        id: editing.id,
        category: editing.category,
        appliesToLetterTypes: editing.appliesToLetterTypes.split(',').map((s) => s.trim()).filter(Boolean),
        appliesToProfessions: editing.appliesToProfessions.split(',').map((s) => s.trim()).filter(Boolean),
        severity: editing.severity,
        ruleText: editing.ruleText,
        correctExamples: editing.correctExamples.split('\n').map((s) => s.trim()).filter(Boolean),
        incorrectExamples: editing.incorrectExamples.split('\n').map((s) => s.trim()).filter(Boolean),
        detectionType: editing.detectionType,
        detectionConfig,
        lessonId: editing.lessonId || null,
        version: editing.version,
        active: editing.active,
      };
      if (editing.isNew) {
        await apiClient.post('/v1/admin/writing/canon', payload);
      } else {
        await apiClient.put(`/v1/admin/writing/canon/${encodeURIComponent(editing.id)}`, payload);
      }
      setEditing(null);
      await load();
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Save failed.');
    } finally {
      setBusy(null);
    }
  };

  const remove = async (id: string) => {
    if (!window.confirm(`Delete rule ${id}?`)) return;
    setBusy(`del-${id}`);
    try {
      await apiClient.delete(`/v1/admin/writing/canon/${encodeURIComponent(id)}`);
      await load();
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Delete failed.');
    } finally {
      setBusy(null);
    }
  };

  const runTest = async () => {
    if (!testRuleId || !testText) return;
    setBusy('test');
    setTestResult(null);
    try {
      const r = await apiClient.post<{ ruleId: string; triggered: boolean; violations: Array<{ snippet: string; charStart: number; charEnd: number }> }>(
        `/v1/admin/writing/canon/${encodeURIComponent(testRuleId)}/test`,
        { letter: testText },
      );
      setTestResult(`${r.ruleId}: ${r.triggered ? `${r.violations.length} violation(s)` : 'no match'}`);
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Test failed.');
    } finally {
      setBusy(null);
    }
  };

  return (
    <div className="space-y-6">
      <PageHeader
        className="mb-0 sm:mb-0"
        title="Writing Canon Rules"
        description="Dr Ahmed's rule library. Versioning is manual: bump version before publishing breaking changes."
        icon={<BookOpen className="h-5 w-5" />}
        actions={
          <>
            <Button onClick={() => void load()} variant="outline"><RefreshCcw className="h-4 w-4" aria-hidden="true" /> Refresh</Button>
            <Button onClick={() => setEditing({ ...EMPTY_FORM })}><Plus className="h-4 w-4" aria-hidden="true" /> New rule</Button>
          </>
        }
      />

      {error ? <p role="alert" className="rounded-admin border border-admin-danger/30 bg-admin-danger/10 p-3 text-sm text-danger-strong">{error}</p> : null}

      <Card>
        <CardContent>
          <h2 className="text-base font-bold text-navy"><TestTube className="mr-1 inline h-4 w-4 text-admin-primary" aria-hidden="true" /> Test rule detection</h2>
          <p className="mt-1 text-xs text-muted">Paste a draft letter and pick a rule id. We&apos;ll show any violations the engine flags.</p>
          <div className="mt-3 grid gap-2 md:grid-cols-3">
            <Input label="Rule id" type="text" value={testRuleId} onChange={(e) => setTestRuleId(e.target.value)} placeholder="SC-012" />
            <div className="md:col-span-2">
              <Textarea label="Letter" rows={4} value={testText} onChange={(e) => setTestText(e.target.value)} placeholder="Paste a letter to scan…" />
            </div>
          </div>
          <div className="mt-3 flex items-center justify-end gap-2">
            <Button onClick={() => void runTest()} loading={busy === 'test'} disabled={!testText || !testRuleId}>Run test</Button>
          </div>
          {testResult ? <p role="status" className="mt-2 rounded-admin border border-admin-success/30 bg-admin-success/10 p-2 text-xs text-success-strong">{testResult}</p> : null}
        </CardContent>
      </Card>

      <Card>
        <CardContent>
          <div className="overflow-x-auto">
          <table className="w-full text-sm" aria-label="Canon rules">
            <thead>
              <tr className="border-b border-border text-xs uppercase tracking-wider text-muted">
                <th scope="col" className="py-2 text-left">Id</th>
                <th scope="col" className="text-left">Category</th>
                <th scope="col" className="text-left">Severity</th>
                <th scope="col" className="text-left">Detection</th>
                <th scope="col" className="text-left">Version</th>
                <th scope="col" className="text-left">Active</th>
                <th scope="col" className="text-right">Actions</th>
              </tr>
            </thead>
            <tbody>
              {rules.length === 0 ? <tr><td colSpan={7} className="py-4 text-center text-xs text-muted">No rules yet.</td></tr> : null}
              {rules.map((rule) => (
                <tr key={rule.id} className="border-b border-border/60">
                  <td className="py-2 font-bold text-navy">{rule.id}</td>
                  <td>{rule.category}</td>
                  <td><Badge variant={rule.severity === 'high' ? 'danger' : rule.severity === 'medium' ? 'warning' : 'muted'} size="sm">{rule.severity}</Badge></td>
                  <td className="capitalize">{rule.detectionType}</td>
                  <td>{rule.version}</td>
                  <td>{rule.active ? 'Yes' : 'No'}</td>
                  <td className="text-right">
                    <Button size="sm" variant="outline" onClick={() => setEditing({ id: rule.id, category: rule.category, appliesToLetterTypes: rule.appliesToLetterTypes.join(', '), appliesToProfessions: rule.appliesToProfessions.join(', '), severity: rule.severity, ruleText: rule.ruleText, correctExamples: rule.correctExamples.join('\n'), incorrectExamples: rule.incorrectExamples.join('\n'), detectionType: rule.detectionType, detectionConfig: '{}', lessonId: rule.lessonId ?? '', version: rule.version, active: rule.active, isNew: false })}>Edit</Button>
                    <Button size="sm" variant="ghost" onClick={() => void remove(rule.id)} loading={busy === `del-${rule.id}`} aria-label="Delete"><Trash2 className="h-4 w-4" aria-hidden="true" /></Button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
          </div>
        </CardContent>
      </Card>

      <Drawer closeOnBackdrop={false} open={editing !== null} onClose={() => setEditing(null)} title={editing ? (editing.isNew ? 'New rule' : `Edit ${editing.id}`) : 'Rule'} className="max-w-2xl">
        {editing ? (
          <div className="flex flex-col gap-3">
            <Input label="Rule id (e.g. SC-026)" type="text" value={editing.id} onChange={(e) => setEditing({ ...editing, id: e.target.value })} disabled={!editing.isNew} />

            <div className="grid gap-2 md:grid-cols-2">
              <Input label="Category" type="text" value={editing.category} onChange={(e) => setEditing({ ...editing, category: e.target.value })} />
              <NativeSelect label="Severity" value={editing.severity} onChange={(e) => setEditing({ ...editing, severity: e.target.value as 'high' | 'medium' | 'low' })}>
                <option value="high">High</option>
                <option value="medium">Medium</option>
                <option value="low">Low</option>
              </NativeSelect>
              <NativeSelect label="Detection type" value={editing.detectionType} onChange={(e) => setEditing({ ...editing, detectionType: e.target.value as 'regex' | 'llm' | 'structural' })}>
                <option value="regex">Regex</option>
                <option value="llm">LLM</option>
                <option value="structural">Structural</option>
              </NativeSelect>
              <Input label="Version" type="text" value={editing.version} onChange={(e) => setEditing({ ...editing, version: e.target.value })} />
            </div>

            <Textarea label="Rule text" rows={3} value={editing.ruleText} onChange={(e) => setEditing({ ...editing, ruleText: e.target.value })} />
            <Textarea label="Correct examples (one per line)" rows={3} value={editing.correctExamples} onChange={(e) => setEditing({ ...editing, correctExamples: e.target.value })} />
            <Textarea label="Incorrect examples (one per line)" rows={3} value={editing.incorrectExamples} onChange={(e) => setEditing({ ...editing, incorrectExamples: e.target.value })} />

            <div className="grid gap-2 md:grid-cols-2">
              <Input label="Applies to letter types (comma-separated)" type="text" value={editing.appliesToLetterTypes} onChange={(e) => setEditing({ ...editing, appliesToLetterTypes: e.target.value })} placeholder="LT-RR, LT-DG" />
              <Input label="Applies to professions (comma-separated)" type="text" value={editing.appliesToProfessions} onChange={(e) => setEditing({ ...editing, appliesToProfessions: e.target.value })} placeholder="medicine, nursing" />
              <Input label="Lesson id (optional)" type="text" value={editing.lessonId} onChange={(e) => setEditing({ ...editing, lessonId: e.target.value })} />
              <label className="flex items-center gap-2 text-sm">
                <input type="checkbox" checked={editing.active} onChange={(e) => setEditing({ ...editing, active: e.target.checked })} className="accent-primary" />
                Active
              </label>
            </div>

            <Textarea label="Detection config (JSON)" rows={5} value={editing.detectionConfig} onChange={(e) => setEditing({ ...editing, detectionConfig: e.target.value })} className="font-mono" />

            <footer className="mt-2 flex items-center justify-end gap-2">
              <Button variant="outline" onClick={() => setEditing(null)}>Cancel</Button>
              <Button onClick={() => void save()} loading={busy === 'save'}>Save</Button>
            </footer>
          </div>
        ) : null}
      </Drawer>
    </div>
  );
}
