import type { ApiProblem, PublicQuestionDto, StartAssessmentDto, SubmitAnswerResult } from './contracts'
import type { Concept, DemoProfile, Flashcard, Preferences, Rating, Subject, Task, Workspace } from '../domain/models'
import { parseSseFrames } from './sseFrames'

export { parseSseFrames }

export const backendMode = import.meta.env.VITE_API_MODE === 'real'
const base = (import.meta.env.VITE_API_BASE_URL as string | undefined)?.replace(/\/+$/, '')
type Account = { userId: string; displayName: string; roles: string[]; hasAvatar?: boolean; avatarVersion?: string | null; plan?: 'free' | 'pro' }
type Token = { accessToken: string; expiresAt: string; account: Account }
type RealConcept = Omit<Concept, 'mastery'> & { mastery: number | null }
type RealWorkspace = Omit<Workspace, 'concepts' | 'documents' | 'decks'> & { concepts: RealConcept[]; documents: ServerDocument[]; decks: ServerDeck[] }
type SessionStart = { sessionId: string; question: PublicQuestionDto; total: number }
type QuestionInput = { conceptId: string; difficulty: string; prompt: string; options: string[]; correctOption: number; explanation: string }
export type GeneratedPlan = { tasks: Task[]; warnings: string[]; timeZone: string }
export type Dashboard = {
  subjectCount: number; today: string; mastery: number | null; concepts: number; assessedConcepts: number;
  masteredConcepts: number; weeklyStudyMinutes: number; dailyTasks: Task[]; upcomingAssessments: Task[];
}
export type Analytics = {
  masteryTrend: { at: string; mastery: number; measuredConcepts: number }[];
  studyByDay: { date: string; minutes: number }[]; focusMinutes: number;
}
export type ServerDocument = { id: string; subjectId: string; name: string; size: number; contentType: string; status: 'uploaded' | 'pending' | 'processing' | 'completed' | 'failed'; errorCode?: string }
export type DocumentIntelligence = {
  status: 'NotStarted' | 'Pending' | 'Processing' | 'Completed' | 'Failed' | 'Unavailable'
  summary: string | null; keywords: string[]; concepts: { name: string; summary: string }[]
  prerequisiteSuggestions: string[]; errorCode: string | null; chunksEmbedded: number; chunksTotal: number
}
export type ConceptConfirmItem = { name: string; summary: string; topicName: string; prerequisiteNames: string[] }
export type ConceptConfirmResult = { name: string; status: string; conceptId: string | null }
export type ServerCard = { id: string; front: string; back: string; nextReview: string; interval: number; conceptId?: string | null; sourceReference?: string | null }
type ServerDeck = { id: string; name: string; cards: ServerCard[] }
export type GeneratedCard = { front: string; back: string; conceptId: string | null; sourceReference: string | null }
export type QuestionGenerationResult = { created: PublicQuestionDto[]; generated: number; skipped: number }
export type FocusStatus = 'running' | 'paused' | 'completed' | 'cancelled'
export type ServerFocus = {
  id: string; plannedMinutes: number; activeSeconds: number; status: FocusStatus; runningSince?: string;
  at: string; finishedAt?: string; energy?: string;
}
export type NotificationMessage = { id: string; kind: string; title: string; readAt?: string; at: string; classroomId?: string }
type ServerList<T> = { items: T[]; total: number; offset: number; limit: number }
export type TutorConversationDto = { id: string; title: string; createdAt: string }
export type TutorMessageDto = { id: string; text: string; role: 'user' | 'assistant'; helpful?: boolean; createdAt: string }
export type TutorCitationDto = { documentId: string; chunkId: string; quote: string }
export type TutorTurnResultDto = { messageId: string; reply: string; citations: TutorCitationDto[]; followUps: string[] }
export type TutorTurnInput = { message: string; conversationId: string; conceptId?: string; documentId?: string }
// citations/followUps are present only on the one trailing frame emitted after the visible text stream ends
// (deltaText empty on that frame) - resolved by a parallel non-streaming call on the backend, see TutorService.
export type TutorStreamFrame = { deltaText: string; isFinal: boolean; inputTokens?: number; outputTokens?: number; citations?: TutorCitationDto[]; followUps?: string[] }
export type VerificationPending = { verificationRequired: true; email: string; resendCooldownSeconds?: number }
export type PlanTierInfo = {
  key: 'free' | 'pro'; name: string; priceLabel: string; billingNote: string; dailyAiRequests: number
  features: string[]; current: boolean; purchaseAvailable: boolean; availabilityNote: string | null
}
export type PlanOverview = {
  currentPlan: 'free' | 'pro'; currentPlanName: string; dailyAiUsed: number; dailyAiLimit: number
  paymentsEnabled: boolean; proAvailable: boolean; notice: string; tiers: PlanTierInfo[]
}
export type TeacherApplicationStatus = 'Pending' | 'Approved' | 'Rejected' | 'Withdrawn'
export type TeacherApplicationDto = {
  id: string; userId: string; email: string; accountName: string; fullName: string; institution: string
  subjectArea: string; motivation: string; status: TeacherApplicationStatus; reviewNote: string | null
  createdAt: string; updatedAt: string; reviewedAt: string | null; reviewedByEmail: string | null
}
export type TeacherApplicationInput = { fullName: string; institution: string; subjectArea: string; motivation: string }
export type TeacherApplicationMine = { isTeacher: boolean; application: TeacherApplicationDto | null }
export type ClassroomSummary = {
  id: string; name: string; createdAt: string; students: number; acceptedStudents: number; assignments: number
}
export type RosterMember = { studentId: string; name: string; email: string; accepted: boolean; acceptedAt: string | null; createdAt: string }
export type TeacherAssignment = {
  id: string; title: string; dueAt: string; isGraded: boolean; assessmentId: string | null; submissions: number; completed: number
}
export type StudentSearchResult = { id: string; email: string; name: string }
export type ClassroomProgress = {
  members: { studentId: string; name: string }[]
  submissions: { studentId: string; assignmentId: string; score: number | null; completed: boolean }[]
  weaknesses: { concept: string; learners: number }[]
}

let token: Token | undefined
let refreshing: Promise<Token> | undefined
let sessionVersion = 0

export class HttpProblem extends Error {
  constructor(readonly status: number, message: string, readonly traceId?: string, readonly code?: string) { super(message) }
}

async function request<T>(path: string, method: string, body?: unknown, session = false, binary = false): Promise<T> {
  if (!base) throw new HttpProblem(0, 'Set VITE_API_BASE_URL when running in real API mode.')
  const headers = new Headers({ Accept: 'application/json' })
  if (body !== undefined && !(body instanceof FormData)) headers.set('Content-Type', 'application/json')
  if (session) headers.set('X-NeuroLearn-Session', '1')
  if (token && path !== '/auth/refresh') headers.set('Authorization', `Bearer ${token.accessToken}`)
  const signal = path.startsWith('/auth/') ? AbortSignal.timeout(90_000) : undefined
  let response: Response
  try {
    response = await fetch(`${base}/api/v1${path}`, {
      method, headers, credentials: session ? 'include' : 'omit', signal,
      body: body instanceof FormData ? body : body === undefined ? undefined : JSON.stringify(body),
    })
  } catch {
    if (signal?.aborted) throw new HttpProblem(0, 'The server took too long to respond. Please try again.', undefined, 'request_timeout')
    throw new HttpProblem(0, 'The NeuroLearn API could not be reached.')
  }
  if (!response.ok) {
    const error: ApiProblem | null = await response.json().catch(() => null)
    const validation = error?.errors && Object.values(error.errors).flat().join(' ')
    throw new HttpProblem(response.status, validation || error?.detail || error?.title || `Request failed (${response.status}).`, error?.traceId, error?.code)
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

export async function authorized<T>(path: string, method = 'GET', body?: unknown, binary = false): Promise<T> {
  if (!token || Date.parse(token.expiresAt) - Date.now() < 15_000) await refresh()
  const used = token
  try { return await request<T>(path, method, body, path.startsWith('/auth/'), binary) }
  catch (error) {
    if (!(error instanceof HttpProblem) || error.status !== 401 || path.startsWith('/auth/')) throw error
    if (token === used) await refresh()
    return request<T>(path, method, body, false, binary)
  }
}

/** Populated as a side effect of the first authorized() call each session (login/register set it directly;
 * a page reload populates it via the internal silent-refresh in authorized()/refresh() above). Undefined only
 * before that has happened yet, or once signed out. */
export const currentAccount = (): Account | undefined => token?.account

export const inboxUrl = `${base}/api/v1/inbox-hub`
export async function inboxToken(owner: string) {
  if (token?.account.userId !== owner) throw new Error('Session changed')
  if (Date.parse(token.expiresAt) - Date.now() < 30_000) await refresh()
  if (token?.account.userId !== owner) throw new Error('Session changed')
  return token.accessToken
}

export const toConcept = (value: RealConcept): Concept => ({ ...value, mastery: value.mastery ?? 0 })
export const toCard = (value: ServerCard): Flashcard => ({ ...value, due: value.nextReview.slice(0, 10) })

export type AuthConfig = { googleSignIn: boolean; emailRegistration: boolean; passwordRecovery: boolean }

export const http = {
  authConfig: () => request<AuthConfig>('/auth/config', 'GET'),
  login: (email: string, password: string) => authenticate('/auth/login', { email, password }),
  google: (credential: string) => authenticate('/auth/google', { credential }),
  verifyEmail: (email: string, code: string, password: string) => authenticate('/auth/verify-email', { email, code, password }),
  resendVerification: (email: string) => request<{ message: string; resendCooldownSeconds?: number }>('/auth/resend-verification', 'POST', { email }, true),
  async register(email: string, password: string, name: string, language = 'en'): Promise<Account | VerificationPending> {
    if (refreshing) await refreshing.catch(() => undefined)
    sessionVersion += 1
    token = undefined
    const result = await request<Token | VerificationPending>('/auth/register', 'POST', { email, password, name, language }, true)
    if ('verificationRequired' in result) return result
    token = result
    return result.account
  },
  async restore() { return (await refresh()).account },
  async logout() {
    await authorized<void>('/auth/logout', 'POST')
    sessionVersion += 1
    token = undefined
  },
  forgot(email: string) { return request<{ message: string }>('/auth/forgot-password', 'POST', { email }, true) },
  async resetPassword(email: string, password: string, resetToken: string) {
    if (refreshing) await refreshing.catch(() => undefined)
    await request<void>('/auth/reset-password', 'POST', { email, password, token: resetToken }, true)
    sessionVersion += 1
    token = undefined
  },
  async deleteAccount(password: string) {
    await authorized<void>('/auth/account', 'DELETE', { password })
    sessionVersion += 1
    token = undefined
  },
  async changePassword(currentPassword: string, newPassword: string) {
    // The backend revokes every session (including this one) on a successful password change, matching the
    // same "re-authenticate everywhere" behavior as a password reset - treat it like a forced sign-out here too.
    await authorized<void>('/auth/change-password', 'POST', { currentPassword, newPassword })
    sessionVersion += 1
    token = undefined
  },
  profileSessions: () => authorized<{ id: string; current: boolean; startedAt: string; lastIssuedAt: string; expiresAt: string }[]>('/profile/sessions'),
  revokeSession: (id: string) => authorized<void>(`/profile/sessions/${encodeURIComponent(id)}`, 'DELETE'),
  revokeOtherSessions: () => authorized<{ activeCount: number }>('/auth/sessions/revoke-others', 'POST'),
  submitFeedback(category: 'general' | 'bug' | 'content' | 'ai' | 'account', subject: string, message: string, rating?: number) {
    return authorized<{ id: string }>('/feedback', 'POST', { category, subject, message, rating })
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
  accountPlan: () => authorized<PlanOverview>('/account/plan'),
  uploadAvatar: (file: File) => {
    const data = new FormData()
    data.append('file', file)
    return authorized<{ hasAvatar: boolean; avatarVersion: string }>('/profile/avatar', 'PUT', data)
  },
  deleteAvatar: () => authorized<void>('/profile/avatar', 'DELETE'),
  avatar: (userId: string, version: string) => authorized<Blob>(`/profile/avatar/${encodeURIComponent(userId)}?v=${encodeURIComponent(version)}`, 'GET', undefined, true),
  teacherApplication: () => authorized<TeacherApplicationMine>('/teacher-application'),
  submitTeacherApplication: (input: TeacherApplicationInput) => authorized<TeacherApplicationDto>('/teacher-applications', 'POST', input),
  withdrawTeacherApplication: (id: string) => authorized<void>(`/teacher-applications/${encodeURIComponent(id)}`, 'DELETE'),
  classrooms: () => authorized<ClassroomSummary[]>('/teacher/classrooms'),
  createClassroom: (name: string) => authorized<{ id: string; name: string }>('/teacher/classrooms', 'POST', { name }),
  renameClassroom: (id: string, name: string) => authorized<{ id: string; name: string }>(`/teacher/classrooms/${id}`, 'PUT', { name }),
  deleteClassroom: (id: string) => authorized<void>(`/teacher/classrooms/${id}`, 'DELETE'),
  roster: (room: string) => authorized<RosterMember[]>(`/teacher/classrooms/${room}/roster`),
  removeMember: (room: string, student: string) => authorized<void>(`/teacher/classrooms/${room}/memberships/${student}`, 'DELETE'),
  teacherAssignments: (room: string) => authorized<TeacherAssignment[]>(`/teacher/classrooms/${room}/assignments`),
  deleteAssignment: (room: string, id: string) => authorized<void>(`/teacher/classrooms/${room}/assignments/${id}`, 'DELETE'),
  searchStudents: (q: string) => authorized<StudentSearchResult[]>(`/teacher/classrooms/students/search?q=${encodeURIComponent(q)}`),
  inviteStudent: (room: string, studentId: string) => authorized<void>(`/teacher/classrooms/${room}/memberships`, 'POST', { studentId }),
  createAssignment: (room: string, input: { title: string; dueAt: string; assessmentId?: string | null }) =>
    authorized<TeacherAssignment>(`/teacher/classrooms/${room}/assignments`, 'POST', input),
  classroomProgress: (room: string) => authorized<ClassroomProgress>(`/teacher/classrooms/${room}/progress`),
  preferences: (input: Preferences) => authorized<Preferences>('/preferences', 'PUT', input),
  saveSubject: (input: Omit<Subject, 'id'>, id?: string) => authorized<Subject>(id ? `/subjects/${id}` : '/subjects', id ? 'PUT' : 'POST', input),
  deleteSubject: (id: string) => authorized<void>(`/subjects/${id}`, 'DELETE'),
  saveConcept: (subject: string, input: Pick<Concept, 'name' | 'topic' | 'summary' | 'prerequisites'>, id?: string) =>
    authorized<RealConcept>(`/subjects/${subject}/concepts${id ? `/${id}` : ''}`, id ? 'PUT' : 'POST', input),
  deleteConcept: (subject: string, id: string) => authorized<void>(`/subjects/${subject}/concepts/${id}`, 'DELETE'),
  copyTemplate: (key: string) => authorized<Subject>(`/subject-templates/${key}/copy`, 'POST'),
  question: (subject: string, input: QuestionInput) => authorized<PublicQuestionDto>(`/subjects/${subject}/questions`, 'POST', input),
  generateQuestions: (subject: string, input: { conceptId: string; difficulty: string; documentId?: string; count: number }) =>
    authorized<QuestionGenerationResult>(`/subjects/${subject}/questions/generate`, 'POST', input),
  start: (input: StartAssessmentDto) => authorized<SessionStart>('/assessments/sessions', 'POST', input),
  answer: (session: string, questionId: string, optionIndex: number, submissionId: string) =>
    authorized<SubmitAnswerResult>(`/assessments/sessions/${session}/answers`, 'POST', { questionId, optionIndex, submissionId }),
  knowledgeMap: (subject: string) => authorized<{ nodes: RealConcept[]; recommendations: { conceptId: string }[] }>(`/subjects/${subject}/knowledge-map`),
  explainRecommendations: (subject: string) => authorized<{ explanation: string }>(`/subjects/${subject}/learning-path/explain`),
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
  explainPlan: (plan: GeneratedPlan) => authorized<{ explanation: string }>('/plans/explain', 'POST', plan),
  documents: () => authorized<ServerList<ServerDocument>>('/documents?limit=40'),
  upload: (data: FormData) => authorized<ServerDocument>('/documents', 'POST', data),
  sections: (id: string, offset: number) => authorized<ServerList<{ number: number; text: string }>>(`/documents/${id}/sections?limit=6&offset=${offset}`),
  documentContent: (id: string) => authorized<Blob>(`/documents/${id}/content`, 'GET', undefined, true),
  retryDocument: (id: string) => authorized<ServerDocument>(`/documents/${id}/retry`, 'POST'),
  deleteDocument: (id: string) => authorized<void>(`/documents/${id}`, 'DELETE'),
  documentIntelligence: (id: string) => authorized<DocumentIntelligence>(`/documents/${id}/intelligence`),
  retryDocumentIntelligence: (id: string) => authorized<DocumentIntelligence>(`/documents/${id}/intelligence/retry`, 'POST'),
  confirmDocumentConcepts: (id: string, items: ConceptConfirmItem[]) =>
    authorized<ConceptConfirmResult[]>(`/documents/${id}/concepts/confirm`, 'POST', { items }),
  saveDeck: (name: string, deck?: string) => authorized<ServerDeck>(deck ? `/decks/${deck}` : '/decks', deck ? 'PUT' : 'POST', { name }),
  deleteDeck: (id: string) => authorized<void>(`/decks/${id}`, 'DELETE'),
  saveCard: (deck: string, front: string, back: string, card?: string) =>
    authorized<ServerCard>(`/decks/${deck}/cards${card ? `/${card}` : ''}`, card ? 'PUT' : 'POST', { front, back }),
  deleteCard: (deck: string, card: string) => authorized<void>(`/decks/${deck}/cards/${card}`, 'DELETE'),
  generateFlashcards: (deck: string, input: { conceptId?: string; documentId?: string; count: number }) =>
    authorized<GeneratedCard[]>(`/decks/${deck}/cards/generate`, 'POST', input),
  confirmFlashcards: (deck: string, items: GeneratedCard[]) =>
    authorized<ServerCard[]>(`/decks/${deck}/cards/confirm`, 'POST', { items }),
  due: (deck: string) => authorized<ServerCard[]>(`/decks/${deck}/due`),
  rateCard: (deck: string, card: string, rating: Rating, submissionId: string) =>
    authorized<ServerCard>(`/decks/${deck}/cards/${card}/reviews`, 'POST', { rating: rating.toLowerCase(), submissionId }),
  focus: () => authorized<{ sessions: ServerFocus[]; todayMinutes: number; weekMinutes: number }>('/focus-sessions'),
  startFocus: (minutes: number, energy?: string) => authorized<ServerFocus>('/focus-sessions', 'POST', { minutes, energy }),
  setFocus: (id: string, status: FocusStatus) => authorized<ServerFocus>(`/focus-sessions/${id}/state`, 'PUT', { status }),
  notifications: (offset = 0) => authorized<ServerList<NotificationMessage> & { unread: number }>(`/notifications?offset=${offset}&limit=20`),
  markRead: (id?: string) => authorized<void>(`/notifications/${id ? `${id}/read` : 'read-all'}`, 'PUT'),
  tutorConversations: () => authorized<TutorConversationDto[]>('/tutor/conversations'),
  createTutorConversation: (title: string) => authorized<{ id: string; title: string }>('/tutor/conversations', 'POST', { title }),
  renameTutorConversation: (id: string, title: string) => authorized<{ id: string; title: string }>(`/tutor/conversations/${id}`, 'PATCH', { title }),
  deleteTutorConversation: (id: string) => authorized<void>(`/tutor/conversations/${id}`, 'DELETE'),
  tutorMessages: async (id: string) => {
    // The endpoint returns chronological arrays, not a ServerList. Include the newest turn even after page one.
    const items: TutorMessageDto[] = []
    for (;;) {
      const page = await authorized<TutorMessageDto[]>(`/tutor/conversations/${id}/messages?offset=${items.length}&limit=100`)
      items.push(...page)
      if (page.length < 100) return items
    }
  },
  tutorTurn: (input: TutorTurnInput) => authorized<TutorTurnResultDto>('/tutor/turns', 'POST', input),
}

function isErrorFrame(value: unknown): value is { error: true; title: string; detail?: string } {
  return !!value && typeof value === 'object' && (value as { error?: unknown }).error === true
}

/**
 * Streams an AI tutor turn via SSE. Kept outside `authorized()`/`request()` since those assume a single JSON body;
 * this re-applies the same near-expiry refresh check those helpers use before opening the stream (a long chat
 * session can start right as the access token is about to expire), then reads the response itself.
 */
export async function* streamTutorTurn(input: TutorTurnInput, signal?: AbortSignal): AsyncGenerator<TutorStreamFrame> {
  if (!base) throw new HttpProblem(0, 'Set VITE_API_BASE_URL when running in real API mode.')
  if (!token || Date.parse(token.expiresAt) - Date.now() < 15_000) await refresh()
  const headers = new Headers({ Accept: 'text/event-stream', 'Content-Type': 'application/json' })
  if (token) headers.set('Authorization', `Bearer ${token.accessToken}`)
  let response: Response
  try {
    response = await fetch(`${base}/api/v1/tutor/turns/stream`, { method: 'POST', headers, body: JSON.stringify(input), signal })
  } catch (error) {
    if (error instanceof DOMException && error.name === 'AbortError') throw error
    throw new HttpProblem(0, 'The NeuroLearn API could not be reached.')
  }
  if (!response.ok) {
    const error: ApiProblem | null = await response.json().catch(() => null)
    throw new HttpProblem(response.status, error?.detail || error?.title || `Request failed (${response.status}).`, error?.traceId)
  }
  if (!response.body) throw new HttpProblem(0, 'Streaming is not supported by this response.')
  const reader = response.body.getReader()
  const decoder = new TextDecoder()
  let buffer = ''
  let completed = false
  try {
    while (true) {
      const { done, value } = await reader.read()
      if (done) {
        if (!completed) throw new HttpProblem(0, 'The tutor response was interrupted. Please try again.')
        return
      }
      buffer += decoder.decode(value, { stream: true })
      const { frames, rest } = parseSseFrames(buffer)
      buffer = rest
      for (const frame of frames) {
        if (isErrorFrame(frame)) throw new HttpProblem(0, frame.detail || frame.title)
        const chunk = frame as TutorStreamFrame | null
        if (typeof chunk?.deltaText !== 'string' || typeof chunk.isFinal !== 'boolean')
          throw new HttpProblem(0, 'The tutor returned an invalid response. Please try again.')
        completed = chunk.isFinal
        yield chunk
      }
    }
  } finally { reader.cancel().catch(() => undefined) }
}
