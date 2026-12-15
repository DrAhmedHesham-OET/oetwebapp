'use client';

import { ChevronDown } from 'lucide-react';
import { cn } from '@/lib/utils';
import { type InputHTMLAttributes, type SelectHTMLAttributes, type TextareaHTMLAttributes, forwardRef, useId } from 'react';
import { AnimatePresence, motion, useReducedMotionConfig } from 'motion/react';
import { motionTokens, prefersReducedMotion } from '@/lib/motion';

function useErrorReveal() {
  const reducedMotion = prefersReducedMotion(useReducedMotionConfig());
  return reducedMotion
    ? {
        initial: false as const,
        animate: { opacity: 1, y: 0, height: 'auto' },
        exit: { opacity: 0 },
        transition: { duration: 0 },
      }
    : {
        initial: { opacity: 0, y: -4, height: 0 },
        animate: { opacity: 1, y: 0, height: 'auto' },
        exit: { opacity: 0, y: -4, height: 0 },
        transition: { duration: motionTokens.duration.fast, ease: motionTokens.ease.entrance },
      };
}

/* ─── Input ─── */
export interface InputProps extends InputHTMLAttributes<HTMLInputElement> {
  label?: string;
  error?: string;
  hint?: string;
}

export const Input = forwardRef<HTMLInputElement, InputProps>(
  ({ label, error, hint, className, id, ...props }, ref) => {
    const generatedId = useId();
    const inputId = id ?? generatedId;
    const errorId = `${inputId}-error`;
    const hintId = `${inputId}-hint`;
    const describedBy = [error ? errorId : hint ? hintId : null, props['aria-describedby']].filter(Boolean).join(' ') || undefined;
    const errorReveal = useErrorReveal();
    return (
      <div className="flex flex-col gap-1.5">
        {label && <label htmlFor={inputId} className="text-sm font-semibold tracking-tight text-navy">{label}</label>}
        <input
          ref={ref}
          id={inputId}
          className={cn(
            // text-base (16px) on phones: iOS Safari zooms the page when a field under 16px is focused.
            'min-h-11 rounded-control border border-border bg-background-light px-4 py-3 text-base text-navy shadow-sm transition-[border-color,box-shadow,color,background-color] duration-200 sm:text-sm',
            'focus:outline-none focus:ring-4 focus:ring-primary/15 focus:border-primary focus:bg-surface',
            'disabled:cursor-not-allowed disabled:opacity-60',
            error ? 'border-danger focus:ring-danger/20' : 'hover:border-border-hover',
            className,
          )}
          aria-invalid={!!error}
          {...props}
          aria-describedby={describedBy}
        />
        <AnimatePresence mode="wait" initial={false}>
          {error && (
            <motion.p key="error" {...errorReveal} id={errorId} className="text-xs text-danger-strong overflow-hidden">{error}</motion.p>
          )}
          {hint && !error && (
            <motion.p key="hint" {...errorReveal} id={hintId} className="text-xs leading-5 text-muted overflow-hidden">{hint}</motion.p>
          )}
        </AnimatePresence>
      </div>
    );
  },
);
Input.displayName = 'Input';

/* ─── Textarea ─── */
export interface TextareaProps extends TextareaHTMLAttributes<HTMLTextAreaElement> {
  label?: string;
  error?: string;
  hint?: string;
}

export const Textarea = forwardRef<HTMLTextAreaElement, TextareaProps>(
  ({ label, error, hint, className, id, ...props }, ref) => {
    const generatedId = useId();
    const inputId = id ?? generatedId;
    const errorId = `${inputId}-error`;
    const hintId = `${inputId}-hint`;
    const describedBy = [error ? errorId : hint ? hintId : null, props['aria-describedby']].filter(Boolean).join(' ') || undefined;
    const errorReveal = useErrorReveal();
    return (
      <div className="flex flex-col gap-1.5">
        {label && <label htmlFor={inputId} className="text-sm font-semibold tracking-tight text-navy">{label}</label>}
        <textarea
          ref={ref}
          id={inputId}
          className={cn(
            'min-h-[80px] resize-y rounded-control border border-border bg-background-light px-4 py-3 text-base text-navy shadow-sm transition-[border-color,box-shadow,color,background-color] duration-200 sm:text-sm',
            'focus:outline-none focus:ring-4 focus:ring-primary/15 focus:border-primary focus:bg-surface',
            'disabled:cursor-not-allowed disabled:opacity-60',
            error ? 'border-danger focus:ring-danger/20' : 'hover:border-border-hover',
            className,
          )}
          aria-invalid={!!error}
          {...props}
          aria-describedby={describedBy}
        />
        <AnimatePresence mode="wait" initial={false}>
          {error && (
            <motion.p key="error" {...errorReveal} id={errorId} className="text-xs text-danger-strong overflow-hidden">{error}</motion.p>
          )}
          {hint && !error && (
            <motion.p key="hint" {...errorReveal} id={hintId} className="text-xs leading-5 text-muted overflow-hidden">{hint}</motion.p>
          )}
        </AnimatePresence>
      </div>
    );
  },
);
Textarea.displayName = 'Textarea';

/* ─── Select ─── */
export interface SelectProps extends SelectHTMLAttributes<HTMLSelectElement> {
  label?: string;
  error?: string;
  hint?: string;
  /** Consecutive options sharing a `group` render inside one `<optgroup>`. */
  options: { value: string; label: string; disabled?: boolean; group?: string }[];
  placeholder?: string;
}

export const Select = forwardRef<HTMLSelectElement, SelectProps>(
  ({ label, error, hint, options, placeholder, className, id, ...props }, ref) => {
    const generatedId = useId();
    const inputId = id ?? generatedId;
    const errorId = `${inputId}-error`;
    const hintId = `${inputId}-hint`;
    const describedBy = [error ? errorId : hint ? hintId : null, props['aria-describedby']].filter(Boolean).join(' ') || undefined;
    const errorReveal = useErrorReveal();
    return (
      <div className="flex flex-col gap-1.5">
        {label && <label htmlFor={inputId} className="text-sm font-semibold tracking-tight text-navy">{label}</label>}
        {/* appearance-none drops the native arrow, so the chevron says "this opens a list". */}
        <div className="relative">
          <select
            ref={ref}
            id={inputId}
            className={cn(
              'min-h-11 w-full appearance-none rounded-control border border-border bg-background-light py-3 ps-4 pe-10 text-base text-navy shadow-sm transition-[border-color,box-shadow,color,background-color] duration-200 sm:text-sm',
              'focus:outline-none focus:ring-4 focus:ring-primary/15 focus:border-primary focus:bg-surface',
              'disabled:cursor-not-allowed disabled:opacity-60',
              error ? 'border-danger focus:ring-danger/20' : 'hover:border-border-hover',
              className,
            )}
            aria-invalid={!!error}
            {...props}
            aria-describedby={describedBy}
          >
            {placeholder && <option value="">{placeholder}</option>}
            {options
              .reduce<{ group?: string; items: typeof options }[]>((segments, opt) => {
                const last = segments[segments.length - 1];
                if (last && last.group === opt.group) last.items.push(opt);
                else segments.push({ group: opt.group, items: [opt] });
                return segments;
              }, [])
              .map((segment) => {
                const items = segment.items.map((opt) => (
                  <option key={opt.value} value={opt.value} disabled={opt.disabled}>{opt.label}</option>
                ));
                return segment.group
                  ? <optgroup key={`group:${segment.group}`} label={segment.group}>{items}</optgroup>
                  : items;
              })}
          </select>
          <ChevronDown aria-hidden="true" className="pointer-events-none absolute end-3 top-1/2 h-4 w-4 -translate-y-1/2 text-muted" />
        </div>
        <AnimatePresence mode="wait" initial={false}>
          {error && (
            <motion.p key="error" {...errorReveal} id={errorId} className="text-xs text-danger-strong overflow-hidden">{error}</motion.p>
          )}
          {hint && !error && (
            <motion.p key="hint" {...errorReveal} id={hintId} className="text-xs leading-5 text-muted overflow-hidden">{hint}</motion.p>
          )}
        </AnimatePresence>
      </div>
    );
  },
);
Select.displayName = 'Select';

/* ─── Checkbox ─── */
export interface CheckboxProps extends Omit<InputHTMLAttributes<HTMLInputElement>, 'type'> {
  label: string;
  error?: string;
}

export const Checkbox = forwardRef<HTMLInputElement, CheckboxProps>(
  ({ label, error, className, ...props }, ref) => {
    const errorId = useId();
    return (
      <label className={cn('flex items-start gap-3 rounded-2xl border border-border bg-background-light px-4 py-3 shadow-sm transition-colors hover:border-border-hover', className)}>
        <input
          ref={ref}
          type="checkbox"
          className="mt-0.5 h-4 w-4 rounded border-border accent-primary focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary disabled:cursor-not-allowed"
          aria-invalid={error ? true : undefined}
          aria-describedby={error ? errorId : undefined}
          {...props}
        />
        <span className="flex-1 text-sm text-navy">{label}</span>
        {error && <span id={errorId} className="text-xs text-danger-strong">{error}</span>}
      </label>
    );
  },
);
Checkbox.displayName = 'Checkbox';

/* ─── Checkbox Group (multi-select) ─── */
export interface CheckboxGroupOption {
  value: string;
  label: string;
  description?: string;
}

interface CheckboxGroupProps {
  label?: string;
  options: CheckboxGroupOption[];
  values: string[];
  onChange: (values: string[]) => void;
  error?: string;
  className?: string;
}

export function CheckboxGroup({ label, options, values, onChange, error, className }: CheckboxGroupProps) {
  const toggle = (value: string) => {
    onChange(values.includes(value) ? values.filter((v) => v !== value) : [...values, value]);
  };
  return (
    <fieldset className={cn('flex flex-col gap-2', className)}>
      {label && <legend className="mb-1 text-sm font-semibold tracking-tight text-navy">{label}</legend>}
      <div className="flex flex-col gap-2">
        {options.map((opt) => (
          <label key={opt.value} className="flex items-start gap-3 rounded-2xl border border-border bg-background-light px-4 py-3 shadow-sm transition-colors hover:border-border-hover">
            <input
              type="checkbox"
              checked={values.includes(opt.value)}
              onChange={() => toggle(opt.value)}
              className="mt-0.5 h-4 w-4 rounded border-border accent-primary focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary"
            />
            <div>
              <span className="text-sm font-medium text-navy">{opt.label}</span>
              {opt.description && <p className="mt-1 text-xs leading-5 text-muted">{opt.description}</p>}
            </div>
          </label>
        ))}
      </div>
      {error && <p className="text-xs text-danger-strong mt-1">{error}</p>}
    </fieldset>
  );
}

/* ─── Radio Group ─── */
export interface RadioOption {
  value: string;
  label: string;
  description?: string;
}

interface RadioGroupProps {
  name: string;
  label?: string;
  options: RadioOption[];
  value?: string;
  onChange?: (value: string) => void;
  error?: string;
  className?: string;
}

export function RadioGroup({ name, label, options, value, onChange, error, className }: RadioGroupProps) {
  return (
    <fieldset className={cn('flex flex-col gap-2', className)}>
      {label && <legend className="mb-1 text-sm font-semibold tracking-tight text-navy">{label}</legend>}
      <div className="flex flex-col gap-2">
        {options.map((opt) => (
          <label key={opt.value} className="flex items-start gap-3 rounded-2xl border border-border bg-background-light px-4 py-3 shadow-sm transition-colors hover:border-border-hover">
            <input
              type="radio"
              name={name}
              value={opt.value}
              checked={value === opt.value}
              onChange={() => onChange?.(opt.value)}
              className="mt-0.5 h-4 w-4 accent-primary focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary"
            />
            <div>
              <span className="text-sm font-medium text-navy">{opt.label}</span>
              {opt.description && <p className="mt-1 text-xs leading-5 text-muted">{opt.description}</p>}
            </div>
          </label>
        ))}
      </div>
      {error && <p className="text-xs text-danger-strong mt-1">{error}</p>}
    </fieldset>
  );
}
