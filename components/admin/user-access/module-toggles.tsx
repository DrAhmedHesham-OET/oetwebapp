'use client';

import { Checkbox } from '@/components/ui/form-controls';
import { MODULE_KEYS, MODULE_LABELS, isModuleEnabled, type ModuleKey, type UserAccessModuleOverride } from '@/lib/user-access';

interface ModuleTogglesProps {
  overrides: UserAccessModuleOverride[];
  /** What the learner's packages grant before any switch; the boxes start from it. */
  packageModules?: readonly string[];
  onChange: (next: UserAccessModuleOverride[]) => void;
  disabled?: boolean;
}

/**
 * Four checkboxes — Recalls, Materials Library, Videos, Mocks. A box is checked when the package includes the module
 * (or an admin switched it on); only a change FROM the package is stored, as an exception in
 * `UserAccess.moduleOverrides`. Putting a box back to the package state removes the exception, so nothing here is
 * required set-up for a paid package.
 */
export function ModuleToggles({ overrides, packageModules = [], onChange, disabled }: ModuleTogglesProps) {
  function toggle(moduleKey: ModuleKey) {
    const packageGrants = packageModules.some((granted) => granted.toLowerCase() === moduleKey.toLowerCase());
    const enabled = !isModuleEnabled(overrides, moduleKey, packageModules);
    const others = overrides.filter((o) => o.moduleKey !== moduleKey);
    onChange(enabled === packageGrants ? others : [...others, { moduleKey, enabled }]);
  }

  return (
    <div className="space-y-2">
      <p className="text-xs text-muted">
        A box is ticked when the learner’s package includes that module; the package decides which content appears
        inside it, so nothing needs ticking for a paid package. Change a box only to make an exception for this
        learner.
      </p>
      <div className="grid grid-cols-1 gap-2 sm:grid-cols-2">
        {MODULE_KEYS.map((moduleKey) => (
          <Checkbox
            key={moduleKey}
            label={MODULE_LABELS[moduleKey]}
            checked={isModuleEnabled(overrides, moduleKey, packageModules)}
            onChange={() => toggle(moduleKey)}
            disabled={disabled}
          />
        ))}
      </div>
    </div>
  );
}
