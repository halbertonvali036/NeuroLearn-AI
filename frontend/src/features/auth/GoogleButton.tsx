import { useEffect, useRef, useState } from 'react'
import { useTranslation } from 'react-i18next'

type CredentialResponse = { credential?: string }
type GoogleAccounts = {
  id: {
    initialize(options: {
      client_id: string
      callback: (response: CredentialResponse) => void
      ux_mode?: 'popup' | 'redirect'
      auto_select?: boolean
      cancel_on_tap_outside?: boolean
      locale?: string
    }): void
    renderButton(parent: HTMLElement, options: {
      type?: 'standard' | 'icon'
      theme?: 'outline' | 'filled_blue' | 'filled_black'
      size?: 'large' | 'medium' | 'small'
      text?: 'signin_with' | 'signup_with' | 'continue_with' | 'signin'
      shape?: 'rectangular' | 'pill' | 'circle' | 'square'
      logo_alignment?: 'left' | 'center'
      width?: number
      locale?: string
    }): void
  }
}

declare global {
  interface Window { google?: { accounts: GoogleAccounts } }
}

const SCRIPT = 'https://accounts.google.com/gsi/client'
let loading: Promise<void> | undefined

function loadGoogle() {
  if (window.google?.accounts?.id) return Promise.resolve()
  if (!loading) {
    loading = new Promise<void>((resolve, reject) => {
      const existing = document.querySelector<HTMLScriptElement>(`script[src="${SCRIPT}"]`)
      const loaded = () => window.google?.accounts?.id ? resolve() : reject(new Error('Google Identity Services did not initialise.'))
      if (existing) {
        if (window.google?.accounts?.id) return resolve()
        existing.addEventListener('load', loaded, { once: true })
        existing.addEventListener('error', () => reject(new Error('Google Identity Services failed to load.')), { once: true })
        return
      }
      const script = document.createElement('script')
      script.src = SCRIPT
      script.async = true
      script.defer = true
      script.addEventListener('load', loaded, { once: true })
      script.addEventListener('error', () => reject(new Error('Google Identity Services failed to load.')), { once: true })
      document.head.appendChild(script)
    })
  }
  return loading
}

/**
 * Renders the official Google Identity Services button. The returned ID token is sent to the API, which validates
 * it against Google's signing keys - the browser never handles a client secret. When VITE_GOOGLE_CLIENT_ID is not
 * configured (for example a local checkout without Google credentials) the button is simply absent.
 */
export function GoogleButton({ onCredential, onFailure }: {
  onCredential: (credential: string) => void
  onFailure?: () => void
}) {
  const { i18n, t } = useTranslation()
  const host = useRef<HTMLDivElement>(null)
  const callbacks = useRef({ onCredential, onFailure })
  callbacks.current = { onCredential, onFailure }
  const [failed, setFailed] = useState(false)
  const clientId = (import.meta.env.VITE_GOOGLE_CLIENT_ID as string | undefined)?.trim()

  useEffect(() => {
    if (!clientId || !host.current) return
    let cancelled = false
    void loadGoogle().then(() => {
      if (cancelled || !host.current || !window.google?.accounts?.id) return
      window.google.accounts.id.initialize({
        client_id: clientId, ux_mode: 'popup', auto_select: false, cancel_on_tap_outside: true, locale: i18n.language,
        callback: (response) => {
          if (cancelled) return
          if (response.credential) callbacks.current.onCredential(response.credential)
          else callbacks.current.onFailure?.()
        },
      })
      host.current.replaceChildren()
      window.google.accounts.id.renderButton(host.current, {
        type: 'standard', theme: 'outline', size: 'large', text: 'continue_with', shape: 'pill',
        logo_alignment: 'left', width: Math.min(400, Math.max(240, host.current.clientWidth)), locale: i18n.language,
      })
    }).catch(() => {
      if (cancelled) return
      setFailed(true)
      callbacks.current.onFailure?.()
    })
    return () => { cancelled = true }
  }, [clientId, i18n.language])

  if (!clientId || failed) return null
  return <div className="auth-google-wrap">
    <span className="auth-divider"><span>{t('or continue with')}</span></span>
    <div ref={host} className="auth-google" />
  </div>
}
