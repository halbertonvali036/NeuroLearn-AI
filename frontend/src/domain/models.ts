export type Difficulty = 'intro' | 'standard' | 'challenge'
export type AssessmentMode = 'diagnostic' | 'practice'
export type TutorMode = 'Hint first' | 'Simple explanation' | 'Step by step' | 'Practice question'
export type Language = 'en' | 'es' | 'tr'
export type Subject = { id: string; name: string; description: string; color: string }
export type Concept = { id: string; subjectId: string; topic: string; name: string; summary: string; prerequisites: string[]; mastery: number; evidenceCount?: number; masteryState?: string }
export type Question = { id: string; subjectId: string; conceptId: string; difficulty: Difficulty; prompt: string; options: string[]; correct: number; explanation: string }
export type Answer = { questionId: string; conceptId: string; correct: boolean }
export type Assessment = { id: string; subjectId: string; mode: AssessmentMode; answers: Answer[]; score: number; mastery: Record<string, number>; at: string }
export type Task = { id: string; title: string; date: string; minutes: number; priority: 'High' | 'Medium' | 'Low'; done: boolean; conceptId?: string; kind: 'study' | 'break' | 'deadline'; generated?: boolean; startMinute?: number; locked?: boolean; reason?: string }
export type StudyEntry = { id: string; title: string; minutes: number; at: string; subjectId?: string; kind: 'study' | 'focus'; energy?: string }
export type DocumentRecord = { id: string; subjectId: string; name: string; kind: 'PDF' | 'TXT'; status: 'processing' | 'ready' | 'failed'; summary: string; conceptIds: string[]; text: string; size?: number }
export type Rating = 'Again' | 'Hard' | 'Good' | 'Easy'
export type Flashcard = { id: string; front: string; back: string; due: string; interval: number; nextReview?: string }
export type Deck = { id: string; name: string; cards: Flashcard[] }
export type TutorRequest = { message: string; mode: TutorMode; subject?: Subject; concept?: Concept; document?: DocumentRecord }
export type TutorReply = { text: string; citation?: { label: string; detail: string }; followups: string[] }
export type Conversation = { id: string; title: string; turns: { id: string; question: string; reply: TutorReply; feedback?: 'helpful' | 'unhelpful' }[] }
export type Preferences = {
  theme: 'light' | 'dark' | 'system'; language: Language; font: number; contrast: boolean; motion: boolean; spacing: boolean
  notifications: boolean; timeZone?: string
  studyReminders: boolean; examReminders: boolean; planNotifications: boolean; announcements: boolean
  preferredStudyMinutes: number; sidebarCompact: boolean
}
export type PlanTierKey = 'free' | 'pro'
export type DemoProfile = {
  name: string; goal: string; email?: string; createdAt?: string
  biography?: string; educationLevel?: string
  hasAvatar?: boolean; avatarVersion?: string | null; plan?: PlanTierKey
}

export type Workspace = {
  profile: DemoProfile | null
  preferences: Preferences
  subjects: Subject[]
  concepts: Concept[]
  assessments: Assessment[]
  tasks: Task[]
  study: StudyEntry[]
  documents: DocumentRecord[]
  decks: Deck[]
  conversations: Conversation[]
}
