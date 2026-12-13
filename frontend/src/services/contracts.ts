import type { Assessment, Concept, Deck, DemoProfile, Difficulty, DocumentRecord, Flashcard, Preferences, Question, Rating, StudyEntry, Subject, Task, TutorReply, TutorRequest, Workspace } from '../domain/models'

export type ApiProblem = { title: string; status: number; detail?: string; traceId?: string; code?: string; errors?: Record<string, string[]> }

export interface WorkspaceRepository { read(): Workspace; write(workspace: Workspace): void }
export interface DemoAuthGateway {
  enter(profile: DemoProfile): DemoProfile
  recover(): Promise<{ delivered: false }>
}
export interface TutorGateway { reply(request: TutorRequest): Promise<TutorReply> }
export interface DocumentGateway { process(document: DocumentRecord, concepts: Concept[]): Promise<Pick<DocumentRecord, 'summary' | 'conceptIds'>> }
export interface AssessmentGateway { load(subjectId: string, conceptId?: string): Promise<Question[]> }

export type StartAssessmentDto = { subjectId: string; conceptId?: string; difficulty: Difficulty; mode: Assessment['mode'] }
export type SubmitAnswerDto = { sessionId: string; questionId: string; optionIndex: number; submissionId: string }
export type PublicQuestionDto = Omit<Question, 'correct' | 'explanation'>
export type StartAssessmentResult = { sessionId: string; question: PublicQuestionDto; total: number }
export type QuestionSourceReferenceDto = { documentId: string; chunkId: string; quote: string }
export type SubmitAnswerResult = { correct: boolean; correctOptionIndex: number; explanation: string;
  sourceReference?: QuestionSourceReferenceDto | null; next?: PublicQuestionDto; result?: Assessment }
export type TutorRequestDto = { message: string; mode: TutorRequest['mode']; subjectId?: string; conceptId?: string; documentId?: string; conversationId?: string }
export type TutorTurnDto = TutorReply & { conversationId: string; turnId: string }
export type PlanRequestDto = { startDate: string; days: number; availableMinutesPerDay: number }
export type SessionDto = { userId: string; displayName: string; role: 'student' | 'teacher' }
export interface SessionApi {
  getSession(): Promise<SessionDto | null>
  signOut(): Promise<void>
}
export interface LearningApi {
  getWorkspace(): Promise<Workspace>
  saveProfile(profile: DemoProfile): Promise<DemoProfile>
  savePreferences(preferences: Preferences): Promise<Preferences>
  saveSubject(subject: Subject): Promise<Subject>
  deleteSubject(subjectId: string): Promise<void>
  saveConcept(concept: Concept): Promise<Concept>
  deleteConcept(conceptId: string): Promise<void>
  uploadDocument(file: File, subjectId: string): Promise<DocumentRecord>
  getDocument(documentId: string): Promise<DocumentRecord>
  startAssessment(request: StartAssessmentDto): Promise<StartAssessmentResult>
  submitAnswer(request: SubmitAnswerDto): Promise<SubmitAnswerResult>
  saveTask(task: Task): Promise<Task>
  generatePlan(request: PlanRequestDto): Promise<Task[]>
  setTaskCompletion(taskId: string, done: boolean): Promise<Task>
  tutor(request: TutorRequestDto): Promise<TutorTurnDto>
  setTutorFeedback(turnId: string, feedback: 'helpful' | 'unhelpful' | null): Promise<void>
  saveDeck(deck: Deck): Promise<Deck>
  saveCard(deckId: string, card: Flashcard): Promise<Flashcard>
  rateCard(deckId: string, cardId: string, rating: Rating, submissionId: string): Promise<Flashcard>
  saveFocusSession(entry: StudyEntry): Promise<StudyEntry>
}
