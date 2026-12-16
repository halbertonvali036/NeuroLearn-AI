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
export const googleClientId = import.meta.env.VITE_GOOGLE_CLIENT_ID?.trim()
let loading: Promise<void> | undefined

function loadGoogle() {
  if (window.google?.accounts?.id) return Promise.resolve()
  if (!loading) {
    loading = new Promise<void>((resolve, reject) => {
      const script = document.createElement('script')
      const fail = () => {
        window.clearTimeout(timer)
        script.remove()
        reject(new Error('Google Identity Services failed to load.'))
      }
      const timer = window.setTimeout(fail, 15_000)
      script.src = SCRIPT
      script.async = true
      script.onload = () => {
        if (!window.google?.accounts?.id) { fail(); return }
        window.clearTimeout(timer)
        resolve()
      }
      script.onerror = fail
      document.head.appendChild(script)
    }).catch((error) => {
      loading = undefined
      throw error
    })
  }
  return loading
}

/**
 * Renders the official Google Identity Services button. The returned ID token is sent to the API, which validates
 * it against Google's signing keys - the browser never handles a client secret. When VITE_GOOGLE_CLIENT_ID is not
 * configured (for example a local checkout without Google credentials) the button is simply absent.
 */
export function GoogleButton({ onCredential, onFailure, disabled }: {
  onCredential: (credential: string) => void
  onFailure?: () => void
  disabled: boolean
}) {
  const { i18n, t } = useTranslation()
  const host = useRef<HTMLDivElement>(null)
  const callbacks = useRef({ onCredential, onFailure })
  callbacks.current = { onCredential, onFailure }
  const [status, setStatus] = useState<'loading' | 'ready' | 'failed'>('loading')
  const [attempt, setAttempt] = useState(0)
  useEffect(() => { if (host.current) host.current.inert = disabled }, [disabled])

  useEffect(() => {
    if (!googleClientId) return
    const clientId = googleClientId
    // GIS validates the embedding origin. Never send the auth path, query, or recovery tokens.
    const policy = document.createElement('meta')
    policy.name = 'referrer'
    policy.content = 'strict-origin'
    document.head.appendChild(policy)
    let cancelled = false
    let observer: ResizeObserver | undefined
    let appearance: MutationObserver | undefined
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
      const element = host.current
      let lastStyle = ''
      const render = () => {
        const width = Math.min(400, element.clientWidth)
        const theme = document.documentElement.classList.contains('dark') ? 'filled_black' : 'outline'
        if (!width || lastStyle === `${width}:${theme}`) return
        lastStyle = `${width}:${theme}`
        element.replaceChildren()
        window.google?.accounts.id.renderButton(element, {
          type: 'standard', theme, size: 'large', text: 'continue_with', shape: 'pill',
          logo_alignment: 'center', width, locale: i18n.language,
        })
        const frame = element.querySelector('iframe')
        if (frame) frame.addEventListener('load', () => {
          if (!cancelled && element.contains(frame)) setStatus('ready')
        }, { once: true })
        else setStatus('ready')
      }
      render()
      observer = new ResizeObserver(render)
      observer.observe(element)
      appearance = new MutationObserver(render)
      appearance.observe(document.documentElement, { attributes: true, attributeFilter: ['class'] })
    }).catch(() => {
      if (cancelled) return
      setStatus('failed')
    })
    return () => {
      cancelled = true
      observer?.disconnect()
      appearance?.disconnect()
      // Removing a meta element alone doesn't restore the document's header policy.
      policy.content = 'no-referrer'
      policy.remove()
    }
  }, [attempt, i18n.language])

  if (!googleClientId) return null
  return <div className="auth-google-wrap" data-state={status} aria-busy={status === 'loading' || disabled}>
    {status === 'loading' && <p className="auth-google-loading" role="status">{t('Loading Google sign-in…')}</p>}
    {status === 'failed' && <div className="error-state" role="alert">
      <p>{t('Google sign-in couldn’t load.')}</p>
      <button className="button button-secondary" type="button" onClick={() => { setStatus('loading'); setAttempt((value) => value + 1) }}>{t('Retry')}</button>
    </div>}
    <div ref={host} className="auth-google" hidden={status === 'failed'} />
  </div>
}
