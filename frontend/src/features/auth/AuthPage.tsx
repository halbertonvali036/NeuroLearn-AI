import { zodResolver } from '@hookform/resolvers/zod'
import { ArrowLeft, ArrowRight, ShieldCheck } from 'lucide-react'
import { useState } from 'react'
import { useForm } from 'react-hook-form'
import { Link, useNavigate, useParams } from 'react-router-dom'
import { z } from 'zod'
import { ThemeToggle } from '../../app/Shell'
import { useApp, useWorkspace } from '../../app/store'
import { Brand } from '../../components/Brand'
import { Button, ErrorState, Pill } from '../../components/ui'
import { demoAuth } from '../../services/mock'

const schema = z.object({ name: z.string().trim().min(2, 'Enter a fictional name with at least two characters.').max(40), goal: z.string().trim().max(120, 'Keep your goal under 120 characters.') })
type Form = z.infer<typeof schema>
const variants = {
  login: { title: 'Welcome to your demo', description: 'Continue as a fictional student. No password or account is needed.', button: 'Enter workspace' },
  register: { title: 'Set up a demo profile', description: 'This creates a profile in this browser only. Use a fictional name.', button: 'Continue to onboarding' },
  onboarding: { title: 'Make it your workspace', description: 'Choose a fictional name and a goal for this demo.', button: 'Finish onboarding' },
  forgot: { title: 'Try demo recovery', description: 'There are no credentials to recover and no email will be sent.', button: 'Simulate recovery' },
}

export default function AuthPage() {
  const { page } = useParams()
  const mode = page && Object.hasOwn(variants, page) ? page as keyof typeof variants : 'login'
  const content = variants[mode]
  const update = useApp((state) => state.update)
  const profile = useWorkspace().profile
  const navigate = useNavigate()
  const [recovered, setRecovered] = useState(false)
  const [failure, setFailure] = useState('')
  const { register, handleSubmit, formState: { errors, isSubmitting } } = useForm<Form>({ resolver: zodResolver(schema), defaultValues: { name: profile?.name ?? (mode === 'login' ? 'Alex Morgan' : ''), goal: profile?.goal ?? '' } })
  const submit = handleSubmit(async (values) => {
    try {
      if (mode === 'forgot') { await demoAuth.recover(); setRecovered(true); return }
      update((workspace) => ({ ...workspace, profile: demoAuth.enter(values) }))
      navigate(mode === 'register' ? '/auth/onboarding' : '/app')
    } catch { setFailure('The demo action could not be completed. Please try again.') }
  })
  return <div className="public-shell auth-shell">
    <header className="public-header"><Brand /><div className="actions"><ThemeToggle /><Button asChild><Link to="/"><ArrowLeft size={16} /> Home</Link></Button></div></header>
    <main className="auth-main">
      <section className="panel auth-card">
        <Pill tone="violet"><ShieldCheck size={14} /> DEMO AUTHENTICATION</Pill>
        <h1>{content.title}</h1><p>{content.description}</p>
        {recovered ? <div className="stack" role="status"><p>Demo recovery complete. There is no account to reset, and no message was sent.</p><Button variant="primary" asChild><Link to="/auth/login">Return to demo sign-in</Link></Button></div> :
          <form className="form-stack" onSubmit={(event) => void submit(event)} noValidate>
            {mode !== 'forgot' && <label>Fictional name<input {...register('name')} maxLength={40} aria-invalid={!!errors.name} aria-describedby={errors.name ? 'name-error' : undefined} />{errors.name && <span id="name-error" className="field-error" role="alert">{errors.name.message}</span>}</label>}
            {mode === 'forgot' && <input type="hidden" {...register('name')} value="Demo student" />}
            {mode === 'onboarding' && <label>Study goal (optional)<textarea {...register('goal')} maxLength={120} aria-invalid={!!errors.goal} aria-describedby={errors.goal ? 'goal-error' : undefined} />{errors.goal && <span id="goal-error" className="field-error" role="alert">{errors.goal.message}</span>}</label>}
            {failure && <ErrorState message={failure} />}<Button type="submit" variant="primary" disabled={isSubmitting}>{isSubmitting ? 'Working…' : content.button}<ArrowRight size={17} /></Button>
          </form>}
        <div className="auth-links">{mode === 'login' ? <><Link to="/auth/register">Create a demo profile</Link><Link to="/auth/forgot">Forgot password demo</Link></> : <Link to="/auth/login">Back to demo sign-in</Link>}</div>
      </section>
    </main>
  </div>
}
