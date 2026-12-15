'use client';

import { cn } from '@/lib/utils';
import {
  Children,
  cloneElement,
  forwardRef,
  isValidElement,
  type ButtonHTMLAttributes,
  type MouseEvent,
  type ReactElement,
  type ReactNode,
} from 'react';
import { Loader2 } from 'lucide-react';
import { motion, useReducedMotionConfig, AnimatePresence } from 'motion/react';
import { getMicroHover, getMicroTap, motionTokens, prefersReducedMotion } from '@/lib/motion';
import { triggerImpactHaptic, type HapticImpactStyle } from '@/lib/mobile/haptics';

export interface ButtonProps extends Omit<ButtonHTMLAttributes<HTMLButtonElement>, 'onDrag' | 'onDragEnd' | 'onDragStart' | 'onAnimationStart' | 'onAnimationEnd'> {
  variant?: 'primary' | 'secondary' | 'ghost' | 'destructive' | 'outline';
  /** `xs` is for dense desktop tables/queues; it keeps a 44px target below lg (touch). */
  size?: 'xs' | 'sm' | 'md' | 'lg';
  loading?: boolean;
  fullWidth?: boolean;
  asChild?: boolean;
}

const variantStyles: Record<string, string> = {
  // Dark-mode `--color-primary` is lightened (#a78bfa) for accent text/icons,
  // but `text-white` on top of that lighter fill only reaches ~2.88:1 (WCAG
  // AA fail). Pin the dark-mode button background to primary-700 so contrast
  // with white stays at ~7.3:1.
  primary: 'bg-primary text-white hover:bg-primary/90 shadow-sm dark:bg-primary-700 dark:hover:bg-primary-600',
  // Dark-mode `--color-navy` inverts to #e5eef9 (near-white). `text-white`
  // on top of that is ~1.06:1 — effectively invisible. Force a dark
  // foreground in dark mode so the button reaches ~13:1.
  secondary: 'bg-navy text-white hover:bg-navy/90 shadow-sm dark:text-slate-900',
  ghost: 'text-navy hover:bg-lavender/40 dark:hover:bg-white/5',
  // White on base danger (#ef4444) is ~3.8:1; the strong fill reaches AA in both themes.
  destructive: 'bg-danger-strong text-white hover:bg-danger-strong/90 shadow-sm dark:bg-red-700 dark:hover:bg-red-600',
  outline: 'border border-border text-navy hover:bg-background-light hover:border-border-hover',
};

const sizeStyles: Record<string, string> = {
  xs: 'min-h-11 px-3 py-2 text-xs lg:min-h-8 lg:px-2.5 lg:py-1',
  sm: 'min-h-11 px-3 py-2 text-xs',
  md: 'min-h-11 px-5 py-2.5 text-sm',
  lg: 'min-h-12 px-6 py-3 text-base',
};

const hapticStyles: Record<NonNullable<ButtonProps['variant']>, HapticImpactStyle> = {
  primary: 'MEDIUM',
  secondary: 'MEDIUM',
  ghost: 'LIGHT',
  destructive: 'HEAVY',
  outline: 'LIGHT',
};

type ButtonClassNameOptions = {
  variant?: NonNullable<ButtonProps['variant']>;
  size?: NonNullable<ButtonProps['size']>;
  fullWidth?: boolean;
  className?: string;
};

type AsChildProps = Record<string, unknown> & {
  className?: string;
  onClick?: (event: MouseEvent<HTMLElement>) => void;
  tabIndex?: number;
  children?: ReactNode;
  'aria-disabled'?: boolean;
};

export function buttonClassName({ variant = 'primary', size = 'md', fullWidth, className }: ButtonClassNameOptions = {}) {
  return cn(
    'inline-flex items-center justify-center gap-2 rounded-control font-medium transition-[background-color,border-color,color,box-shadow,opacity] duration-200 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary focus-visible:ring-offset-2 disabled:cursor-not-allowed disabled:opacity-50 aria-disabled:cursor-not-allowed aria-disabled:opacity-50',
    variantStyles[variant],
    sizeStyles[size],
    fullWidth && 'w-full',
    className,
  );
}

export const Button = forwardRef<HTMLButtonElement, ButtonProps>(
  ({ className, variant = 'primary', size = 'md', loading, fullWidth, disabled, asChild, children, onClick, ...props }, ref) => {
    const reducedMotion = prefersReducedMotion(useReducedMotionConfig());
    const isDisabled = disabled || loading;
    const classes = buttonClassName({ variant, size, fullWidth, className });

    const handleClick: NonNullable<ButtonProps['onClick']> = (event) => {
      if (!isDisabled) {
        void triggerImpactHaptic(hapticStyles[variant]);
      }

      onClick?.(event);
    };

    if (asChild) {
      const child = Children.only(children);

      if (!isValidElement<AsChildProps>(child)) {
        return null;
      }

      const typedChild = child as ReactElement<AsChildProps>;
      const { type: _buttonType, ...childPropsFromButton } = props;
      const handleChildClick = (event: MouseEvent<HTMLElement>) => {
        if (isDisabled) {
          event.preventDefault();
          event.stopPropagation();
          return;
        }

        void triggerImpactHaptic(hapticStyles[variant]);
        typedChild.props.onClick?.(event);
      };

      return cloneElement(typedChild, {
        ...childPropsFromButton,
        // motion.button animates below; the Link path gets the CSS equivalent.
        className: cn(classes, 'pressable', typedChild.props.className),
        onClick: handleChildClick,
        'aria-disabled': isDisabled || typedChild.props['aria-disabled'],
        tabIndex: isDisabled ? -1 : typedChild.props.tabIndex,
      });
    }

    return (
      <motion.button
        ref={ref}
        disabled={isDisabled}
        aria-busy={loading || undefined}
        aria-disabled={isDisabled || undefined}
        whileHover={isDisabled ? undefined : getMicroHover(reducedMotion)}
        whileTap={isDisabled ? undefined : getMicroTap(reducedMotion)}
        className={classes}
        onClick={handleClick}
        {...props}
      >
        <AnimatePresence mode="wait" initial={false}>
          {loading && (
            <motion.span
              key="loader"
              initial={{ opacity: 0, scale: 0.6, width: 0 }}
              animate={{ opacity: 1, scale: 1, width: 'auto' }}
              exit={{ opacity: 0, scale: 0.6, width: 0 }}
              transition={{ duration: motionTokens.duration.fast, ease: motionTokens.ease.standard }}
              className="inline-flex"
            >
              <Loader2 className="w-4 h-4 animate-spin" aria-hidden="true" />
            </motion.span>
          )}
        </AnimatePresence>
        {children}
      </motion.button>
    );
  },
);
Button.displayName = 'Button';
