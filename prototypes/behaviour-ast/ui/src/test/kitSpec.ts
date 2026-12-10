import fs from 'node:fs'
import path from 'node:path'
import { fileURLToPath } from 'node:url'

// Kit's own spec is a feature tree under .kit/ (claude-code-bot#151). Tests that read the live spec read it
// through here, composed the way the backend's FeatureTree.Compose does: project.kit, then each feature
// folder depth-first by name, its feature line (from its README) before its own .kit files and its children.
const HERE = path.dirname(fileURLToPath(import.meta.url))
export const KIT_SPEC = path.join(HERE, '..', '..', '..', '..', '..', '.kit')

const FIELD = /^(in (FEAT|EPIC)-[A-Z0-9-]+|stage [a-z]+)$/

function featureId(folder: string): string {
  return 'FEAT-' + folder.toUpperCase().replace(/[^A-Z0-9]+/g, '-').replace(/^-+|-+$/g, '')
}

function featureBlock(dir: string, parent: string | null): string {
  const readme = fs.readdirSync(dir).find((f) => f.toLowerCase() === 'readme.md')
  const text = readme ? fs.readFileSync(path.join(dir, readme), 'utf8') : ''
  const lines = text.split('\n').map((l) => l.trim())
  const title = lines.find((l) => l.startsWith('# '))?.slice(2).trim() ?? path.basename(dir)
  const fields = [...new Set(lines.filter((l) => FIELD.test(l)))]
  const parentTag = parent ? `in ${featureId(parent)}` : null
  const out = [`feature ${featureId(path.basename(dir))} "${title.replace(/"/g, "'")}"`]
  if (parentTag && !fields.includes(parentTag)) out.push(`  ${parentTag}`)
  for (const f of fields) out.push(`  ${f}`)
  return out.join('\n') + '\n'
}

function walk(dir: string, parent: string | null, parts: string[]): void {
  parts.push(featureBlock(dir, parent))
  const entries = fs.readdirSync(dir, { withFileTypes: true }).map((e) => e.name).sort()
  for (const f of entries.filter((n) => n.endsWith('.kit'))) parts.push(fs.readFileSync(path.join(dir, f), 'utf8'))
  for (const d of entries.filter((n) => fs.statSync(path.join(dir, n)).isDirectory())) walk(path.join(dir, d), path.basename(dir), parts)
}

/** Kit's whole spec as one corpus text. */
export function kitSpecText(): string {
  const parts = [fs.readFileSync(path.join(KIT_SPEC, 'project.kit'), 'utf8')]
  const features = path.join(KIT_SPEC, 'features')
  for (const d of fs.readdirSync(features).sort()) walk(path.join(features, d), null, parts)
  return parts.map((p) => (p.endsWith('\n') ? p : p + '\n')).join('')
}

/** Every behaviour id that a .tests.json in the tree maps. */
export function kitTestMappings(): string[] {
  const ids: string[] = []
  const visit = (dir: string) => {
    for (const e of fs.readdirSync(dir, { withFileTypes: true })) {
      const p = path.join(dir, e.name)
      if (e.isDirectory()) visit(p)
      else if (e.name.endsWith('.tests.json')) ids.push(...Object.keys(JSON.parse(fs.readFileSync(p, 'utf8'))))
    }
  }
  visit(path.join(KIT_SPEC, 'features'))
  return ids
}
