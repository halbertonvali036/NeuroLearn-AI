import * as Dialog from '@radix-ui/react-dialog'
import { Slot } from '@radix-ui/react-slot'
import { cva } from 'class-variance-authority'
import { clsx } from 'clsx'
import { AlertCircle, Inbox, X } from 'lucide-react'
import { forwardRef, useRef, type ButtonHTMLAttributes, type ReactNode } from 'react'
import { useTranslation } from 'react-i18next'
import { twMerge } from 'tailwind-merge'

export const cn = (...classes: Parameters<typeof clsx>) => twMerge(clsx(classes))
const button = cva('button', {
  variants: { variant: { primary: 'button-primary', secondary: 'button-secondary', ghost: 'button-ghost', danger: 'button-danger' }, size: { normal: '', small: 'button-small', icon: 'button-icon' } },
  defaultVariants: { variant: 'secondary', size: 'normal' },
})
export const Button = forwardRef<HTMLButtonElement, ButtonHTMLAttributes<HTMLButtonElement> & {
  variant?: 'primary' | 'secondary' | 'ghost' | 'danger'; size?: 'normal' | 'small' | 'icon'; asChild?: boolean
}>(function Button({ asChild, variant, size, className, ...props }, ref) {
  const Component = asChild ? Slot : 'button'
  return <Component ref={ref} className={cn(button({ variant, size }), className)} {...props} />
})

export function Panel({ children, className, title, subtitle, action }: { children: ReactNode; className?: string; title?: string; subtitle?: string; action?: ReactNode }) {
  return <section className={cn('panel', className)}>
    {(title || action) && <div className="panel-heading"><div>{title && <h2>{title}</h2>}{subtitle && <p>{subtitle}</p>}</div>{action}</div>}
    {children}
  </section>
}
export function PageHeading({ title, description, actions }: { title: string; description: string; actions?: ReactNode }) {
  return <header className="page-heading"><div><h1>{title}</h1><p>{description}</p></div>{actions && <div className="actions">{actions}</div>}</header>
}
export function Pill({ children, tone }: { children: ReactNode; tone?: string }) {
  return <span className={cn('pill', tone && `tone-${tone}`)}>{children}</span>
}
export function Progress({ value, label, tone }: { value: number; label: string; tone?: string }) {
  return <div className={cn('progress', tone && `tone-${tone}`)} role="progressbar" aria-label={label} aria-valuemin={0} aria-valuemax={100} aria-valuenow={value}><span style={{ width: `${value}%` }} /></div>
}
export function Empty({ title, description, action }: { title: string; description?: string; action?: ReactNode }) {
  return <div className="empty"><Inbox size={23} aria-hidden="true"/><strong>{title}</strong>{description && <p>{description}</p>}{action}</div>
}
export function ErrorState({ message, retry, retryLabel }: { message: string; retry?: () => void; retryLabel?: string }) {
  const { t } = useTranslation()
  return <div className="error-state" role="alert"><AlertCircle size={19} aria-hidden="true" /><p>{message}</p>{retry && <Button onClick={retry}>{retryLabel ?? t('Retry')}</Button>}</div>
}
export function Skeleton({ label }: { label?: string }) {
  const { t } = useTranslation()
  return <div className="skeleton-wrap" role="status" aria-label={label ?? t('Loading…')}><span className="skeleton" /><span className="skeleton" /><span className="skeleton" /></div>
}
export function Modal({ open, onOpenChange, title, description, children, contentClassName }: { open: boolean; onOpenChange: (open: boolean) => void; title: string; description: string; children: ReactNode; contentClassName?: string }) {
  const { t } = useTranslation()
  const origin = useRef<{ element: Element | null; route: string }>()
  return <Dialog.Root open={open} onOpenChange={onOpenChange}>
    <Dialog.Portal><Dialog.Overlay className="dialog-overlay" />
      <Dialog.Content className={cn('dialog-content', contentClassName)} onOpenAutoFocus={() => { origin.current = { element: document.activeElement, route: window.location.pathname } }} onCloseAutoFocus={(event) => {
        const previous = origin.current
        if (previous?.route === window.location.pathname && previous.element instanceof HTMLElement && previous.element.isConnected) {
          event.preventDefault()
          previous.element.focus()
        }
      }}>
        <Dialog.Title className="dialog-title">{title}</Dialog.Title><Dialog.Description className="dialog-description">{description}</Dialog.Description>
        <Dialog.Close asChild><Button size="icon" variant="ghost" className="dialog-close" aria-label={t('Close')}><X size={18} /></Button></Dialog.Close>
        {children}
      </Dialog.Content></Dialog.Portal>
  </Dialog.Root>
}
