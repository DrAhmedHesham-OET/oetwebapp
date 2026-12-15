'use client';

import { useCallback, useEffect, useState } from 'react';
import { ClipboardList, Plus, RefreshCcw, Trash2 } from 'lucide-react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent } from '@/components/admin/ui/card';
import { Input } from '@/components/admin/ui/input';
import { NativeSelect } from '@/components/admin/ui/native-select';
import { Textarea } from '@/components/admin/ui/textarea';
import { Drawer } from '@/components/ui/modal';
import { PageHeader } from '@/components/admin/ui/page-header';
import { apiClient } from '@/lib/api';
import { AdminPermission, hasPermission } from '@/lib/admin-permissions';
import { useCurrentUser } from '@/lib/hooks/use-current-user';
import type { WritingDrillDto } from '@/lib/writing/types';

type DrillStatus = WritingDrillDto['status'];

interface DrillForm {
  id?: string;
  originalStatus?: DrillStatus;
  drillType: string;
  inputVariant: string;
  targetSubSkill: string;
  targetCanonRuleId: string;
  appliesToProfessions: string;
  appliesToLetterTypes: string;
  difficulty: number;
  promptMarkdown: string;
  expectedAnswer: string;
  alternatives: string;
  options: string;
  gradingMethod: string;
  status: DrillStatus;
}

const EMPTY_FORM: DrillForm = {
  drillType: 'opening-builder',
  inputVariant: 'open',
  targetSubSkill: 'W2',
  targetCanonRuleId: '',
  appliesToProfessions: 'medicine, pharmacy, nursing',
  appliesToLetterTypes: 'LT-RR',
  difficulty: 3,
  promptMarkdown: '',
  expectedAnswer: '',
  alternatives: '',
  options: '',
  gradingMethod: 'exact',
  status: 'draft',
};

const statusTone = (status: DrillStatus) => status === 'published' ? 'success' : status === 'archived' ? 'muted' : 'warning';
const splitComma = (value: string) => value.split(',').map((item) => item.trim()).filter(Boolean);
const splitLines = (value: string) => value.split('\n').map((item) => item.trim()).filter(Boolean);

export default function AdminWritingDrillsPage() {
  const { user } = useCurrentUser();
  const canWriteContent = hasPermission(user?.adminPermissions, AdminPermission.ContentWrite);
  const canPublishContent = hasPermission(user?.adminPermissions, AdminPermission.ContentPublish);
  const [items, setItems] = useState<WritingDrillDto[]>([]);
  const [editing, setEditing] = useState<DrillForm | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState<string | null>(null);

  const load = useCallback(async () => {
    try {
      const response = await apiClient.get<{ items: WritingDrillDto[]; total: number }>('/v1/admin/writing/drills?pageSize=100');
      setItems(response.items);
      setError(null);
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Failed to load drills.');
    }
  }, []);

  useEffect(() => {
    void load();
  }, [load]);

  const save = async () => {
    if (!editing) return;
    if (!canWriteContent) {
      setError('Content write permission is required to save drills.');
      return;
    }
    if ((editing.originalStatus === 'published' || editing.status === 'published') && !canPublishContent) {
      setError('Content publish permission is required to modify published drills.');
      return;
    }
    setBusy('save');
    try {
      const payload = {
        drillType: editing.drillType,
        inputVariant: editing.inputVariant,
        targetSubSkill: editing.targetSubSkill,
        targetCanonRuleId: editing.targetCanonRuleId.trim() || null,
        appliesToProfessions: splitComma(editing.appliesToProfessions),
        appliesToLetterTypes: splitComma(editing.appliesToLetterTypes),
        difficulty: editing.difficulty,
        promptMarkdown: editing.promptMarkdown,
        expectedAnswer: editing.expectedAnswer.trim() || null,
        alternatives: splitLines(editing.alternatives),
        options: splitLines(editing.options),
        gradingMethod: editing.gradingMethod,
        status: editing.status,
      };
      if (editing.id) {
        await apiClient.put(`/v1/admin/writing/drills/${encodeURIComponent(editing.id)}`, payload);
      } else {
        await apiClient.post('/v1/admin/writing/drills', payload);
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
    if (!window.confirm('Delete this drill?')) return;
    setBusy(`del-${id}`);
    try {
      await apiClient.delete(`/v1/admin/writing/drills/${encodeURIComponent(id)}`);
      await load();
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Delete failed.');
    } finally {
      setBusy(null);
    }
  };

  const edit = (drill: WritingDrillDto) => setEditing({
    id: drill.id,
    originalStatus: drill.status,
    drillType: drill.drillType,
    inputVariant: drill.inputVariant,
    targetSubSkill: drill.targetSubSkill,
    targetCanonRuleId: drill.targetCanonRuleId ?? '',
    appliesToProfessions: drill.appliesToProfessions.join(', '),
    appliesToLetterTypes: drill.appliesToLetterTypes.join(', '),
    difficulty: drill.difficulty,
    promptMarkdown: drill.promptMarkdown,
    expectedAnswer: drill.expectedAnswer ?? '',
    alternatives: (drill.alternatives ?? []).join('\n'),
    options: (drill.options ?? []).join('\n'),
    gradingMethod: drill.gradingMethod,
    status: drill.status,
  });

  const publishLocked = (editing?.originalStatus === 'published' || editing?.status === 'published') && !canPublishContent;

  return (
    <div className="space-y-6">
      <PageHeader
        className="mb-0 sm:mb-0"
        title="Writing Drills"
        description="Manage sentence-level drill items for W1-W8 practice and canon reinforcement."
        icon={<ClipboardList className="h-5 w-5" />}
        actions={
          <>
            <Button onClick={() => void load()} variant="outline"><RefreshCcw className="h-4 w-4" aria-hidden="true" /> Refresh</Button>
            {canWriteContent ? <Button onClick={() => setEditing({ ...EMPTY_FORM })}><Plus className="h-4 w-4" aria-hidden="true" /> New drill</Button> : null}
          </>
        }
      />

      {error ? <p role="alert" className="rounded-admin border border-admin-danger/30 bg-admin-danger/10 p-3 text-sm text-danger-strong">{error}</p> : null}

      <Card>
        <CardContent>
          <div className="overflow-x-auto">
          <table className="w-full text-sm" aria-label="Writing drills">
            <thead>
              <tr className="border-b border-border text-xs uppercase tracking-wider text-muted">
                <th className="py-2 text-left">Type</th>
                <th className="text-left">Skill</th>
                <th className="text-left">Input</th>
                <th className="text-left">Status</th>
                <th className="text-right">Actions</th>
              </tr>
            </thead>
            <tbody>
              {items.length === 0 ? <tr><td colSpan={5} className="py-4 text-center text-xs text-muted">No drills yet.</td></tr> : null}
              {items.map((drill) => (
                <tr key={drill.id} className="border-b border-border/60">
                  <td className="py-2 font-bold text-navy">{drill.drillType}</td>
                  <td>{drill.targetSubSkill}</td>
                  <td>{drill.inputVariant}</td>
                  <td><Badge variant={statusTone(drill.status)} size="sm">{drill.status}</Badge></td>
                  <td className="text-right">
                    {canWriteContent && (drill.status !== 'published' || canPublishContent) ? (
                      <>
                        <Button size="sm" variant="outline" onClick={() => edit(drill)}>Edit</Button>
                        <Button size="sm" variant="ghost" onClick={() => void remove(drill.id)} loading={busy === `del-${drill.id}`} aria-label="Delete drill"><Trash2 className="h-4 w-4" aria-hidden="true" /></Button>
                      </>
                    ) : <span className="text-xs text-muted">View only</span>}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
          </div>
        </CardContent>
      </Card>

      <Drawer closeOnBackdrop={false} open={editing !== null} onClose={() => setEditing(null)} title={editing?.id ? 'Edit drill' : 'New drill'} className="max-w-2xl">
        {editing ? (
          <div className="flex flex-col gap-3">
            <div className="grid gap-2 md:grid-cols-2">
              <Input label="Drill type" value={editing.drillType} onChange={(event) => setEditing({ ...editing, drillType: event.target.value })} />
              <NativeSelect label="Input variant" value={editing.inputVariant} onChange={(event) => setEditing({ ...editing, inputVariant: event.target.value })}><option value="mcq">MCQ</option><option value="fill">Fill</option><option value="open">Open</option><option value="drag-drop">Drag/drop</option></NativeSelect>
              <NativeSelect label="Target skill" value={editing.targetSubSkill} onChange={(event) => setEditing({ ...editing, targetSubSkill: event.target.value })}>{['W1', 'W2', 'W3', 'W4', 'W5', 'W6', 'W7', 'W8'].map((skill) => <option key={skill} value={skill}>{skill}</option>)}</NativeSelect>
              <Input label="Canon rule" value={editing.targetCanonRuleId} onChange={(event) => setEditing({ ...editing, targetCanonRuleId: event.target.value })} placeholder="SC-012" />
              <NativeSelect label="Grading method" value={editing.gradingMethod} onChange={(event) => setEditing({ ...editing, gradingMethod: event.target.value })}><option value="exact">Exact</option><option value="regex">Regex</option><option value="llm">LLM</option><option value="multiple-choice">Multiple choice</option></NativeSelect>
            </div>

            <div className="grid gap-2 md:grid-cols-2">
              <Input label="Professions" value={editing.appliesToProfessions} onChange={(event) => setEditing({ ...editing, appliesToProfessions: event.target.value })} />
              <Input label="Letter types" value={editing.appliesToLetterTypes} onChange={(event) => setEditing({ ...editing, appliesToLetterTypes: event.target.value })} />
            </div>

            <Textarea label="Prompt" rows={7} value={editing.promptMarkdown} onChange={(event) => setEditing({ ...editing, promptMarkdown: event.target.value })} />
            <Input label="Expected answer" value={editing.expectedAnswer} onChange={(event) => setEditing({ ...editing, expectedAnswer: event.target.value })} />
            <Textarea label="Alternatives (one per line)" rows={4} value={editing.alternatives} onChange={(event) => setEditing({ ...editing, alternatives: event.target.value })} />
            <Textarea label="Options (one per line)" rows={4} value={editing.options} onChange={(event) => setEditing({ ...editing, options: event.target.value })} />
            <NativeSelect label="Status" value={editing.status} onChange={(event) => setEditing({ ...editing, status: event.target.value as DrillStatus })}><option value="draft">Draft</option>{canPublishContent || editing.status === 'published' ? <option value="published" disabled={!canPublishContent}>Published</option> : null}<option value="archived">Archived</option></NativeSelect>
            {publishLocked ? <p className="rounded-admin border border-admin-warning/40 bg-admin-warning/10 p-2 text-xs text-admin-fg-strong">Content publish permission is required to modify a published drill.</p> : null}

            <footer className="mt-2 flex items-center justify-end gap-2">
              <Button variant="outline" onClick={() => setEditing(null)}>Cancel</Button>
              <Button onClick={() => void save()} loading={busy === 'save'} disabled={publishLocked || !canWriteContent}>Save</Button>
            </footer>
          </div>
        ) : null}
      </Drawer>
    </div>
  );
}