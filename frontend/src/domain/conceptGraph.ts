import type { Concept } from './models'

export function prerequisiteOrder(concepts: Concept[], startingPoints = concepts) {
  const byId = new Map(concepts.map((concept) => [concept.id, concept]))
  const seen = new Set<string>()
  const ordered: Concept[] = []
  function visit(concept: Concept) {
    if (seen.has(concept.id)) return
    seen.add(concept.id)
    concept.prerequisites.forEach((id) => {
      const parent = byId.get(id)
      if (parent) visit(parent)
    })
    ordered.push(concept)
  }
  startingPoints.forEach(visit)
  return ordered
}

export function learningPath(concepts: Concept[]) {
  const targets = concepts.filter((concept) => concept.mastery < 75).sort((a, b) => a.mastery - b.mastery)
  return prerequisiteOrder(concepts, targets).filter((concept) => concept.mastery < 75)
}

export function prerequisiteChoices(concepts: Concept[], currentId?: string) {
  return concepts.filter((concept) => !prerequisiteOrder(concepts, [concept]).some((parent) => parent.id === currentId))
}
