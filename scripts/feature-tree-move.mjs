#!/usr/bin/env node
// claude-code-bot#151, feature-tree slice 3 (docs/design/feature-tree.md): move Kit's own spec,
// kit.beh + kit-ui.beh + kit-hosted.beh and their sidecars, into the .kit/ feature tree.
//
//   node scripts/feature-tree-move.mjs [--dry]      acts on the repo this script sits in
//
// Mechanical and one-shot. Every judgement it makes is listed in REPORT below and printed, so the
// pull request can quote it and he can deny any of it:
//   - a feature is a folder, nested under its first `in` feature; further parents go in its README
//   - a card goes to <folder of its first in>/<area>.kit (design rule 5); a card with no `in` goes to
//     features/<area>/ and gains `in FEAT-<AREA>`, which the tree's gate requires
//   - kit.beh's file-wide `# kit:layer technical` becomes `layer technical` on each of its cards
//     that has no layer, because a directive in project.kit would make every card technical
//   - ids that clash across the three files are renumbered on the side with fewer readers, and the
//     two `FEAT-SCHEDULE "Schedule"` features become one
//   - comment lines touching a card's header travel with the card; other prose goes to the README
//     of the folder the next block lands in, and the files' opening prose to .kit/README.md
//   - `source … kit-ui.notes.md#` and `kit-hosted.notes.md#` refs become `kit.notes.md#` (the app
//     is now `kit`), and the three notes files merge into notes.md in time order
import fs from 'node:fs'
import path from 'node:path'

const dry = process.argv.includes('--dry')
const root = path.resolve(path.dirname(new URL(import.meta.url).pathname), '..')
const flat = path.join(root, 'prototypes/behaviour-ast/behaviours')
const kitDir = path.join(root, '.kit')
const SOURCES = ['kit.beh', 'kit-ui.beh', 'kit-hosted.beh']

// Renames, per source file: [old, new]. Chosen so the card with more readers (code, tests,
// conformance, UI) keeps its id.
const RENAMES = {
  'kit.beh': [['BEH-SCHED-1', 'BEH-SCHED-4'], ['BEH-ADJ-1', 'BEH-ADJ-3'], ['BEH-ADJ-2', 'BEH-ADJ-4']],
  'kit-ui.beh': [['BEH-GATE-H2', 'BEH-GATE-H4']],
  'kit-hosted.beh': [],
}
// A feature declared in more than one file with the same title is one feature: keep the first
// file's declaration listed here, drop the others.
const MERGE_FEATURES = { 'FEAT-SCHEDULE': 'kit-ui.beh' }
// Directives that described one file and cannot be project-wide.
const FILE_ONLY = new Set(['kit:layer', 'kit:no-ui'])
const ONCE = new Set(['kit:project', 'kit:repo'])

const HDR = /^(behaviour|feature|epic|decision)[ \t]+([A-Z][A-Z0-9-]*)\b/
const FIELD = /^(in (FEAT|EPIC)-[A-Z0-9-]+|stage [a-z]+)$/
const REPORT = []
const fail = (m) => { console.error('feature-tree-move: ' + m); process.exit(1) }

const wordRe = (id) => new RegExp(`(?<![A-Z0-9-])${id.replace(/-/g, '\\-')}(?![A-Z0-9-]|-[0-9])`, 'g')
const renameIn = (text, file) => RENAMES[file].reduce((t, [a, b]) => t.replace(wordRe(a), b), text)

// ── read the three files into blocks ────────────────────────────────────────
// A block is a header line and the indented lines under it. Prose between blocks is either a lead
// (comment lines with no blank line between them and the header) or loose.
const blocks = []
const directives = []
const opening = {}
for (const file of SOURCES) {
  const lines = fs.readFileSync(path.join(flat, file), 'utf8').replace(/^﻿/, '').split('\n')
  let i = 0
  let pending = [] // prose lines since the last block
  let seenBlock = false
  const take = () => { const p = pending; pending = []; return p }
  while (i < lines.length) {
    const line = lines[i]
    const m = HDR.exec(line)
    if (m) {
      const gap = take()
      let cut = gap.length
      while (cut > 0 && gap[cut - 1].startsWith('#')) cut--
      const lead = gap.slice(cut)
      const loose = trimBlank(gap.slice(0, cut))
      if (!seenBlock) { opening[file] = loose; } else if (loose.length) blocks.push({ kind: 'prose', file, lines: loose })
      seenBlock = true
      const body = []
      i++
      while (i < lines.length && /^[ \t]+\S/.test(lines[i])) body.push(lines[i++])
      blocks.push({ kind: m[1], id: m[2], file, header: line, body, lead })
      continue
    }
    if (/^# kit:[a-z-]+/.test(line)) {
      const name = /^# (kit:[a-z-]+)/.exec(line)[1]
      const cont = []
      while (i + 1 < lines.length && /^#[ \t]{2,}\S/.test(lines[i + 1])) cont.push(lines[++i])
      directives.push({ file, name, line, cont })
      i++
      continue
    }
    if (line.trim() !== '' && !line.startsWith('#')) fail(`${file}:${i + 1}: a line that is no block, comment or blank: ${line}`)
    pending.push(line)
    i++
  }
  const tail = trimBlank(take())
  if (tail.length) blocks.push({ kind: 'prose', file, lines: tail })
}
function trimBlank(ls) {
  let a = 0, b = ls.length
  while (a < b && ls[a].trim() === '') a++
  while (b > a && ls[b - 1].trim() === '') b--
  return ls.slice(a, b)
}

// ── renames and merges ──────────────────────────────────────────────────────
for (const b of blocks) {
  if (b.kind === 'prose') { b.lines = b.lines.map((l) => renameIn(l, b.file)); continue }
  const before = b.id
  b.header = renameIn(b.header, b.file)
  b.body = b.body.map((l) => renameIn(l, b.file))
  b.lead = b.lead.map((l) => renameIn(l, b.file))
  b.id = HDR.exec(b.header)[2]
  if (before !== b.id) REPORT.push(`renumbered ${b.file} ${before} → ${b.id}`)
}
for (const [id, keep] of Object.entries(MERGE_FEATURES)) {
  const decls = blocks.filter((b) => b.kind === 'feature' && b.id === id)
  const kept = decls.find((d) => d.file === keep) ?? fail(`${id}: no declaration in ${keep}`)
  for (const d of decls) {
    if (d === kept) continue
    if (title(d) !== title(kept)) fail(`${id}: titles differ, so these are not one feature`)
    blocks.splice(blocks.indexOf(d), 1)
    REPORT.push(`merged ${d.file}'s ${id} "${title(d)}" into ${keep}'s (its fields: ${d.body.map((l) => l.trim()).join(', ') || 'none'})`)
  }
}
function title(b) { return (/"([^"]*)"/.exec(b.header) || [])[1] ?? '' }

const seen = new Map()
for (const b of blocks.filter((x) => x.kind !== 'prose')) {
  if (seen.has(b.id)) fail(`${b.id} is declared in ${seen.get(b.id)} and ${b.file}: add it to RENAMES`)
  seen.set(b.id, b.file)
}

// ── features become folders ─────────────────────────────────────────────────
const feats = new Map(blocks.filter((b) => b.kind === 'feature').map((b) => [b.id, b]))
const allIns = (b) => b.body.map((l) => l.trim()).filter((l) => /^in (FEAT|EPIC)-/.test(l)).map((l) => l.split(/\s+/)[1])
// Only a feature can be a folder's parent; an epic tag stays a field.
const ins = (b) => allIns(b).filter((t) => t.startsWith('FEAT-'))
const slug = (id) => id.replace(/^FEAT-/, '').toLowerCase()
const folderOf = new Map()
function folder(id, trail = []) {
  if (folderOf.has(id)) return folderOf.get(id)
  if (trail.includes(id)) fail(`feature cycle: ${[...trail, id].join(' → ')}`)
  const f = feats.get(id)
  const parent = f ? ins(f)[0] : undefined
  const dir = parent ? `${folder(parent, [...trail, id])}/${slug(id)}` : `features/${slug(id)}`
  folderOf.set(id, dir)
  return dir
}
for (const f of feats.values()) {
  for (const l of f.body) if (!FIELD.test(l.trim())) fail(`${f.id}: a feature field a README cannot carry: ${l.trim()}`)
  folder(f.id)
}

// ── place every block ───────────────────────────────────────────────────────
const area = (id) => { const p = id.split('-'); return (p.length >= 3 ? p.slice(1, -1) : p.slice(0, 1)).join('-').toLowerCase() }
const kitFiles = new Map() // path → lines
const readmeProse = new Map() // folder → lines
const projectBlocks = []
const homeOf = new Map() // card id → .kit path
const addTo = (map, k, ls) => map.set(k, [...(map.get(k) ?? []), ...ls])
const technical = new Set(directives.filter((d) => d.name === 'kit:layer' && /technical/.test(d.line)).map((d) => d.file))

let loose = []
const flushLoose = (dir) => { if (loose.length) { addTo(readmeProse, dir, ['', `<!-- carried from ${loose[0].file} -->`, ...loose.flatMap((p) => p.lines.map(proseLine))]); loose = [] } }
for (const b of blocks) {
  if (b.kind === 'prose') { loose.push(b); continue }
  if (b.kind === 'feature') {
    flushLoose(folderOf.get(b.id))
    if (b.lead.length) addTo(readmeProse, folderOf.get(b.id), ['', ...b.lead.map(proseLine)])
    continue
  }
  if (b.kind === 'epic' || b.kind === 'decision') {
    if (loose.length) { projectBlocks.push('', ...loose.flatMap((p) => p.lines)); loose = [] }
    projectBlocks.push('', ...b.lead, b.header, ...b.body)
    continue
  }
  let first = ins(b)[0]
  let body = b.body
  if (!first) {
    first = 'FEAT-' + area(b.id).toUpperCase()
    if (!folderOf.has(first)) folderOf.set(first, `features/${area(b.id)}`)
    body = [`  in ${first}`, ...body]
    REPORT.push(`${b.id} had no feature; it goes to ${folderOf.get(first)}/ tagged in ${first}`)
  }
  if (!folderOf.has(first)) fail(`${b.id}: in ${first}, which no file declares`)
  if (technical.has(b.file) && !body.some((l) => /^\s+layer /.test(l))) {
    const at = body.findLastIndex((l) => /^\s+in FEAT-/.test(l)) + 1
    body = [...body.slice(0, at), '  layer technical', ...body.slice(at)]
  }
  body = body.map((l) => l.replace(/(source [a-z]+ )kit-(ui|hosted)\.notes\.md#/, '$1kit.notes.md#'))
  const dir = folderOf.get(first)
  flushLoose(dir)
  const file = `${dir}/${area(b.id)}.kit`
  homeOf.set(b.id, { file, from: b.file })
  const prev = kitFiles.get(file)
  addTo(kitFiles, file, [...(prev ? [''] : []), ...b.lead, b.header, ...body])
}
if (loose.length) projectBlocks.push('', ...loose.flatMap((p) => p.lines))

function proseLine(l) {
  const t = l.replace(/^#( |$)/, '')
  if (FIELD.test(t.trim())) fail(`prose line would read as a feature field in a README: ${l}`)
  return t
}

// ── project.kit ─────────────────────────────────────────────────────────────
const project = ['# Kit, described in Kit\'s own notation: one project (claude-code-bot#151, docs/design/feature-tree.md).', '# Its features are the folders under features/; this file holds what is project-wide.', '']
const onceSeen = new Map()
for (const d of directives) {
  if (FILE_ONLY.has(d.name)) { REPORT.push(`dropped ${d.file}'s file-wide \`# ${d.name}\` (${d.name === 'kit:layer' ? 'now `layer technical` on each of its cards' : 'it named one file, and the project is now one'})`); continue }
  if (ONCE.has(d.name)) {
    if (onceSeen.has(d.name)) { if (onceSeen.get(d.name) !== d.line) fail(`${d.name} differs between files`); continue }
    onceSeen.set(d.name, d.line)
  }
  project.push(d.line, ...d.cont)
}
project.push(...projectBlocks)

// ── tests, notes, schedule, bindings ────────────────────────────────────────
const testFiles = new Map()
const testHistory = []
for (const src of SOURCES) {
  const tf = path.join(flat, src.replace(/\.beh$/, '.tests.json'))
  if (!fs.existsSync(tf)) continue
  const json = JSON.parse(fs.readFileSync(tf, 'utf8'))
  const ren = Object.fromEntries(RENAMES[src])
  for (const [k, v] of Object.entries(json)) {
    if (k.startsWith('_')) { testHistory.push([`${path.basename(tf)} ${k}`, v]); continue }
    if (k === 'lastImprovedBy') continue
    const id = ren[k] ?? k
    const home = homeOf.get(id) ?? fail(`${path.basename(tf)} maps ${k}, which is no card`)
    const out = home.file.replace(/\.kit$/, '.tests.json')
    const t = testFiles.get(out) ?? {}
    if (json.lastImprovedBy && !t.lastImprovedBy) t.lastImprovedBy = json.lastImprovedBy
    if (t[id]) fail(`${id} mapped twice`)
    t[id] = v
    testFiles.set(out, t)
  }
}

const notes = []
let notesHead = ['# Notes on kit', '', 'Left in Kit (kit#118). Fold each one into the spec or the code, and delete it in the same pull request.']
for (const src of SOURCES) {
  const nf = path.join(flat, src.replace(/\.beh$/, '.notes.md'))
  if (!fs.existsSync(nf)) continue
  const parts = fs.readFileSync(nf, 'utf8').split(/^(?=## )/m)
  for (const p of parts.slice(1)) notes.push({ at: /^## (\S+ \S+)/.exec(p)?.[1] ?? '', src, text: p.replace(/\s*$/, '\n') })
}
notes.sort((a, b) => (a.at < b.at ? -1 : a.at > b.at ? 1 : 0))
const notesText = notesHead.join('\n') + '\n\n' + notes.map((n) => n.text).join('\n')
const minutes = new Map()
for (const n of notes) { const k = n.at; minutes.set(k, [...(minutes.get(k) ?? []), n.src]) }
for (const [k, v] of minutes) if (new Set(v).size > 1) REPORT.push(`two notes share the minute ${k} (${v.join(', ')}): a citation of that anchor now folds both`)
for (const n of notes) for (const src of Object.keys(RENAMES)) for (const [a] of RENAMES[src]) if (wordRe(a).test(n.text)) REPORT.push(`note ${n.at} (${n.src}) names ${a}, renumbered in ${src}: left as he wrote it`)

// ── write ───────────────────────────────────────────────────────────────────
const writes = new Map()
writes.set('.kit/project.kit', project.join('\n') + '\n')
for (const [f, ls] of kitFiles) writes.set(`.kit/${f}`, ls.join('\n') + '\n')
for (const [f, t] of testFiles) writes.set(`.kit/${f}`, JSON.stringify(t, null, 2) + '\n')
for (const [id, f] of feats) {
  const dir = folderOf.get(id)
  // Every parent, the folder's own included: the gate wants a nested README to name it (rule 4).
  const extra = allIns(f).map((p) => `in ${p}`)
  const stage = f.body.map((l) => l.trim()).filter((l) => /^stage /.test(l))
  const fields = [...extra, ...stage]
  writes.set(`.kit/${dir}/README.md`, [`# ${title(f)}`, '', ...(fields.length ? [...fields, ''] : []), ...(readmeProse.get(dir) ?? []).slice(1)].join('\n').replace(/\n*$/, '\n'))
}
for (const [dir, prose] of readmeProse) {
  if (writes.has(`.kit/${dir}/README.md`)) continue
  writes.set(`.kit/${dir}/README.md`, [`# ${dir.split('/').pop()}`, ...prose].join('\n').replace(/\n*$/, '\n'))
}
const readme = ['# Kit\'s spec', '', 'Kit, described in its own notation, as a feature tree (claude-code-bot#151, docs/design/feature-tree.md).',
  'Kit reads project.kit and features/; this file is for people, and Kit never reads it.', '',
  '## What the three old files opened with', '', 'Until the move, the spec was kit.beh, kit-ui.beh and kit-hosted.beh. Their opening prose is kept here.']
for (const src of SOURCES) readme.push('', `### ${src}`, '', ...(opening[src] ?? []).map(proseLine))
readme.push('', '## The test maps\' notes', '')
for (const [k, v] of testHistory) readme.push(`- **${k}**: ${typeof v === 'string' ? v : JSON.stringify(v)}`)
writes.set('.kit/README.md', readme.join('\n') + '\n')
writes.set('.kit/notes.md', notesText)
const moves = [['kit-ui.schedule', '.kit/schedule'], ['kit-ui.bindings.json', '.kit/bindings.json']]
for (const [a, b] of moves) writes.set(b, fs.readFileSync(path.join(flat, a), 'utf8'))
const removes = SOURCES.flatMap((s) => ['.beh', '.tests.json', '.notes.md'].map((x) => s.replace(/\.beh$/, x)))
  .concat(moves.map(([a]) => a)).map((f) => path.join('prototypes/behaviour-ast/behaviours', f))
  .filter((f) => fs.existsSync(path.join(root, f)))

for (const r of REPORT) console.log('- ' + r)
const cards = [...homeOf.keys()].length
console.log(`${cards} cards in ${kitFiles.size} .kit files, ${feats.size} features (+${[...folderOf.keys()].length - feats.size} from card areas), ${testFiles.size} test maps, ${notes.length} notes; removes ${removes.length} files`)
if (dry) process.exit(0)
for (const [f, t] of writes) { fs.mkdirSync(path.dirname(path.join(root, f)), { recursive: true }); fs.writeFileSync(path.join(root, f), t) }
for (const f of removes) fs.rmSync(path.join(root, f))
