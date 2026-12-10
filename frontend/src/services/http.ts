import type { ApiProblem, PublicQuestionDto, StartAssessmentDto, SubmitAnswerResult } from './contracts'
import type { Concept, DemoProfile, Flashcard, Preferences, Rating, Subject, Task, Workspace } from '../domain/models'

export const backendMode = import.meta.env.VITE_API_MODE === 'real'
const base = (import.meta.env.VITE_API_BASE_URL as string | undefined)?.replace(/\/+$/, '')
type Account = { userId: string; displayName: string; roles: string[] }
type Token = { accessToken: string; expiresAt: string; account: Account }
type RealConcept = Omit<Concept, 'mastery'> & { mastery: number | null }
type RealWorkspace = Omit<Workspace, 'concepts' | 'documents' | 'decks'> & { concepts: RealConcept[]; documents: ServerDocument[]; decks: ServerDeck[] }
type SessionStart = { sessionId: string; question: PublicQuestionDto; total: number }
type QuestionInput = { conceptId: string; difficulty: string; prompt: string; options: string[]; correctOption: number; explanation: string }
type GeneratedPlan = { tasks: Task[]; warnings: string[]; timeZone: string }
export type Dashboard = {
  subjectCount: number; today: string; mastery: number | null; concepts: number; assessedConcepts: number;
  masteredConcepts: number; weeklyStudyMinutes: number; dailyTasks: Task[]; upcomingAssessments: Task[];
}
export type Analytics = {
  masteryTrend: { at: string; mastery: number; measuredConcepts: number }[];
  studyByDay: { date: string; minutes: number }[]; focusMinutes: number;
}
export type ServerDocument = { id: string; subjectId: string; name: string; size: number; contentType: string; status: 'uploaded' | 'pending' | 'processing' | 'completed' | 'failed'; errorCode?: string }
export type ServerCard = { id: string; front: string; back: string; nextReview: string; interval: number }
type ServerDeck = { id: string; name: string; cards: ServerCard[] }
export type FocusStatus = 'running' | 'paused' | 'completed' | 'cancelled'
export type ServerFocus = {
  id: string; plannedMinutes: number; activeSeconds: number; status: FocusStatus; runningSince?: string;
  at: string; finishedAt?: string; energy?: string;
}
export type NotificationMessage = { id: string; kind: string; title: string; readAt?: string; at: string }
type ServerList<T> = { items: T[]; total: number; offset: number; limit: number }

let token: Token | undefined
let refreshing: Promise<Token> | undefined
let sessionVersion = 0

export class HttpProblem extends Error {
  constructor(readonly status: number, message: string, readonly traceId?: string) { super(message) }
}

async function request<T>(path: string, method: string, body?: unknown, session = false, binary = false): Promise<T> {
  if (!base) throw new HttpProblem(0, 'Set VITE_API_BASE_URL when running in real API mode.')
  const headers = new Headers({ Accept: 'application/json' })
  if (body !== undefined && !(body instanceof FormData)) headers.set('Content-Type', 'application/json')
  if (session) headers.set('X-NeuroLearn-Session', '1')
  if (token && path !== '/auth/refresh') headers.set('Authorization', `Bearer ${token.accessToken}`)
  let response: Response
  try {
    response = await fetch(`${base}/api/v1${path}`, {
      method, headers, credentials: session ? 'include' : 'omit',
      body: body instanceof FormData ? body : body === undefined ? undefined : JSON.stringify(body),
    })
  } catch { throw new HttpProblem(0, 'The NeuroLearn API could not be reached.') }
  if (!response.ok) {
    const error: ApiProblem | null = await response.json().catch(() => null)
    const validation = error?.errors && Object.values(error.errors).flat().join(' ')
    throw new HttpProblem(response.status, validation || error?.detail || error?.title || `Request failed (${response.status}).`, error?.traceId)
  }
  return (response.status === 204 ? undefined : binary ? response.blob() : response.json()) as T
}

function refresh() {
  if (!refreshing) {
    const expected = token?.account.userId
    const version = sessionVersion
    const dispatch = () => request<Token>('/auth/refresh', 'POST', undefined, true)
    const pending = navigator.locks ? navigator.locks.request('neurolearn-refresh', dispatch) : dispatch()
    refreshing = pending.then(async (value) => {
      const response = await value
      if (version !== sessionVersion || (expected && response.account.userId !== expected)) throw new HttpProblem(401, 'Your session changed. Sign in again.')
      token = response
      return response
    }).catch((error) => { if (version === sessionVersion) token = undefined; throw error })
      .finally(() => { refreshing = undefined })
  }
  return refreshing
}

async function authenticate(path: string, body: unknown) {
  if (refreshing) await refreshing.catch(() => undefined)
  sessionVersion += 1
  token = undefined
  token = await request<Token>(path, 'POST', body, true)
  return token.account
}

async function authorized<T>(path: string, method = 'GET', body?: unknown, binary = false): Promise<T> {
  if (!token || Date.parse(token.expiresAt) - Date.now() < 15_000) await refresh()
  const used = token
  try { return await request<T>(path, method, body, path.startsWith('/auth/'), binary) }
  catch (error) {
    if (!(error instanceof HttpProblem) || error.status !== 401 || path.startsWith('/auth/')) throw error
    if (token === used) await refresh()
    return request<T>(path, method, body, false, binary)
  }
}

export const toConcept = (value: RealConcept): Concept => ({ ...value, mastery: value.mastery ?? 0 })
export const toCard = (value: ServerCard): Flashcard => ({ ...value, due: value.nextReview.slice(0, 10) })

export const http = {
  login: (email: string, password: string) => authenticate('/auth/login', { email, password }),
  register: (email: string, password: string, name: string) => authenticate('/auth/register', { email, password, name }),
  async restore() { return (await refresh()).account },
  async logout() {
    await authorized<void>('/auth/logout', 'POST')
    sessionVersion += 1
    token = undefined
  },
  forgot(email: string) { return request<{ message: string }>('/auth/forgot-password', 'POST', { email }, true) },
  resetPassword(email: string, password: string, resetToken: string) {
    return request<void>('/auth/reset-password', 'POST', { email, password, token: resetToken }, true)
  },
  async deleteAccount(password: string) {
    await authorized<void>('/auth/account', 'DELETE', { password })
    sessionVersion += 1
    token = undefined
  },
  async workspace(): Promise<Workspace> {
    const data = await authorized<RealWorkspace>('/workspace')
    return {
      ...data, concepts: data.concepts.map(toConcept),
      documents: (data.documents ?? []).map((doc) => ({
        id: doc.id, subjectId: doc.subjectId, name: doc.name, size: doc.size, kind: doc.contentType === 'application/pdf' ? 'PDF' : 'TXT',
        status: doc.status === 'completed' ? 'ready' : doc.status === 'failed' ? 'failed' : 'processing',
        summary: '', text: '', conceptIds: [],
      })),
      decks: (data.decks ?? []).map((deck) => ({ ...deck, cards: deck.cards.map(toCard) })), conversations: data.conversations ?? [],
    }
  },
  profile: (input: DemoProfile) => authorized<DemoProfile>('/profile', 'PUT', input),
  preferences: (input: Preferences) => authorized<Preferences>('/preferences', 'PUT', input),
  saveSubject: (input: Omit<Subject, 'id'>, id?: string) => authorized<Subject>(id ? `/subjects/${id}` : '/subjects', id ? 'PUT' : 'POST', input),
  deleteSubject: (id: string) => authorized<void>(`/subjects/${id}`, 'DELETE'),
  saveConcept: (subject: string, input: Pick<Concept, 'name' | 'topic' | 'summary' | 'prerequisites'>, id?: string) =>
    authorized<RealConcept>(`/subjects/${subject}/concepts${id ? `/${id}` : ''}`, id ? 'PUT' : 'POST', input),
  deleteConcept: (subject: string, id: string) => authorized<void>(`/subjects/${subject}/concepts/${id}`, 'DELETE'),
  copyTemplate: (key: string) => authorized<Subject>(`/subject-templates/${key}/copy`, 'POST'),
  question: (subject: string, input: QuestionInput) => authorized<PublicQuestionDto>(`/subjects/${subject}/questions`, 'POST', input),
  start: (input: StartAssessmentDto) => authorized<SessionStart>('/assessments/sessions', 'POST', input),
  answer: (session: string, questionId: string, optionIndex: number, submissionId: string) =>
    authorized<SubmitAnswerResult>(`/assessments/sessions/${session}/answers`, 'POST', { questionId, optionIndex, submissionId }),
  knowledgeMap: (subject: string) => authorized<{ nodes: RealConcept[]; recommendations: { conceptId: string }[] }>(`/subjects/${subject}/knowledge-map`),
  dashboard: () => authorized<Dashboard>('/dashboard'),
  analytics: () => authorized<Analytics>('/analytics?days=14'),
  tasks: (start: string, end: string) => authorized<Task[]>(`/tasks?${new URLSearchParams({ start, end })}`),
  saveTask: (input: Task, existing: boolean) => authorized<Task>(existing ? `/tasks/${input.id}` : '/tasks', existing ? 'PUT' : 'POST', {
    title: input.title, date: input.date, minutes: input.minutes, priority: input.priority.toLowerCase(), kind: input.kind,
    conceptId: input.conceptId, startMinute: input.startMinute, locked: input.locked,
  }),
  completeTask: (id: string, done: boolean) => authorized<Task>(`/tasks/${id}/completion`, 'PUT', { done }),
  generatePlan: (startDate: string, days: number, availableMinutesPerDay: number, regenerate = false) =>
    authorized<GeneratedPlan>('/plans', 'POST', { startDate, days, availableMinutesPerDay, regenerate }),
  documents: () => authorized<ServerList<ServerDocument>>('/documents?limit=40'),
  upload: (data: FormData) => authorized<ServerDocument>('/documents', 'POST', data),
  sections: (id: string, offset: number) => authorized<ServerList<{ number: number; text: string }>>(`/documents/${id}/sections?limit=6&offset=${offset}`),
  documentContent: (id: string) => authorized<Blob>(`/documents/${id}/content`, 'GET', undefined, true),
  retryDocument: (id: string) => authorized<ServerDocument>(`/documents/${id}/retry`, 'POST'),
  deleteDocument: (id: string) => authorized<void>(`/documents/${id}`, 'DELETE'),
  saveDeck: (name: string, deck?: string) => authorized<ServerDeck>(deck ? `/decks/${deck}` : '/decks', deck ? 'PUT' : 'POST', { name }),
  deleteDeck: (id: string) => authorized<void>(`/decks/${id}`, 'DELETE'),
  saveCard: (deck: string, front: string, back: string, card?: string) =>
    authorized<ServerCard>(`/decks/${deck}/cards${card ? `/${card}` : ''}`, card ? 'PUT' : 'POST', { front, back }),
  deleteCard: (deck: string, card: string) => authorized<void>(`/decks/${deck}/cards/${card}`, 'DELETE'),
  due: (deck: string) => authorized<ServerCard[]>(`/decks/${deck}/due`),
  rateCard: (deck: string, card: string, rating: Rating, submissionId: string) =>
    authorized<ServerCard>(`/decks/${deck}/cards/${card}/reviews`, 'POST', { rating: rating.toLowerCase(), submissionId }),
  focus: () => authorized<{ sessions: ServerFocus[]; todayMinutes: number; weekMinutes: number }>('/focus-sessions'),
  startFocus: (minutes: number, energy?: string) => authorized<ServerFocus>('/focus-sessions', 'POST', { minutes, energy }),
  setFocus: (id: string, status: FocusStatus) => authorized<ServerFocus>(`/focus-sessions/${id}/state`, 'PUT', { status }),
  notifications: () => authorized<ServerList<NotificationMessage> & { unread: number }>('/notifications'),
  markRead: (id?: string) => authorized<void>(`/notifications/${id ? `${id}/read` : 'read-all'}`, 'PUT'),
}
