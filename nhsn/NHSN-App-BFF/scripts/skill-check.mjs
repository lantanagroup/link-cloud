#!/usr/bin/env node
// Checks your changes against the non-negotiables (NB-rules) in nhsn/.claude/standards/bff/non-negotiables.md.
// Report only: it prints a table and exits 1 when any rule has findings. A finding is either fixed
// or listed in the report's Open Items with the reason. It uses git and Node only (no dependencies).
//
//   node scripts/skill-check.mjs                 your uncommitted changes (staged, unstaged and new files)
//   node scripts/skill-check.mjs --base dev      everything that differs from the ref `dev` (for review)
//
// Run it from nhsn/NHSN-App-BFF. Only ADDED lines are judged for the line-level rules, so code that
// was already there is not blamed. C# files only; Migrations, *.Designer.cs, *ModelSnapshot.cs, bin/ and obj/ are skipped.

import {execFileSync} from 'node:child_process';
import fs from 'node:fs';
import path from 'node:path';
import {fileURLToPath} from 'node:url';

const MAX_LINES = 400;

// A file already over the limit may take a small addition that belongs with its method; only
// larger growth is reported.
const GROWTH_TOLERANCE = 30;
const DUPLICATE_WINDOW = 8;
const SHOW = 8;

const bffDir = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const run = (args, cwd) =>
  execFileSync('git', args, {cwd, encoding: 'utf8', maxBuffer: 256 * 1024 * 1024, stdio: ['ignore', 'pipe', 'ignore']}).replace(/\r\n/g, '\n');
const root = run(['rev-parse', '--show-toplevel'], bffDir).trim();
const bffRel = path.relative(root, bffDir).replace(/\\/g, '/');
const baseIndex = process.argv.indexOf('--base');
const base = baseIndex > -1 ? process.argv[baseIndex + 1] : 'HEAD';
// Tests for the BFF live in link-cloud/DotNet/ServiceTests/{UnitTests,IntegrationTests}/NhsnAppBff (two levels above the BFF).
const testDirs = ['UnitTests', 'IntegrationTests'].map((d) => path.resolve(bffDir, '../../DotNet/ServiceTests', d, 'NhsnAppBff'));

const SKIPPED = /(^|\/)(Migrations|bin|obj)\//;
const isCode = (f) => f.endsWith('.cs') && !SKIPPED.test(f) && !/\.Designer\.cs$|ModelSnapshot\.cs$/.test(f);
const inDir = (f, dir) => f.startsWith(`${dir}/`);

// ---- what changed ---------------------------------------------------------------------------------
const added = new Map(); // file -> [{n, text}] added lines
const status = new Map(); // file -> 'A' | 'M'
const toBff = (p) => (p.startsWith(`${bffRel}/`) ? p.slice(bffRel.length + 1) : null);

for (const line of run(['diff', '--name-status', '--no-renames', base, '--', bffRel], root).split('\n')) {
  const [s, p] = line.split('\t');
  const f = p && toBff(p);
  if (f && s !== 'D' && isCode(f)) status.set(f, s === 'A' ? 'A' : 'M');
}
for (const p of run(['ls-files', '--others', '--exclude-standard', '--', bffRel], root).split('\n').filter(Boolean)) {
  const f = toBff(p);
  if (f && isCode(f)) status.set(f, 'A');
}

const diff = run(['diff', '-U0', '--no-color', '--no-renames', base, '--', bffRel], root);
let current = null;
let n = 0;
for (const line of diff.split('\n')) {
  if (line.startsWith('+++ ')) {
    current = line.startsWith('+++ /dev/null') ? null : toBff(line.slice(6));
    if (current && !isCode(current)) current = null;
    if (current && !added.has(current)) added.set(current, []);
  } else if (line.startsWith('@@')) {
    n = Number(/\+(\d+)/.exec(line)[1]);
  } else if (current && line.startsWith('+') && !line.startsWith('+++')) {
    added.get(current).push({n: n++, text: line.slice(1)});
  }
}
const readLines = (file) => fs.readFileSync(path.join(bffDir, file), 'utf8').replace(/\r\n/g, '\n').split('\n');
for (const [f, s] of status) {
  if (s === 'A' && !added.has(f) && fs.existsSync(path.join(bffDir, f))) {
    added.set(f, readLines(f).map((text, i) => ({n: i + 1, text})));
  }
}

const changed = [...status.keys()].filter((f) => fs.existsSync(path.join(bffDir, f)));

// ---- the rules ------------------------------------------------------------------------------------
const findings = {NB2: [], NB3: [], NB4: [], NB5: [], NB7: [], NB9: [], NB11: [], NB12: [], NB13: []};
const add = (rule, file, line, text) => findings[rule].push(`${file}${line ? `:${line}` : ''}  ${text}`.trimEnd());

// Commented-out C#: a `//` (not `///`) line that starts like a statement and ends like one.
const COMMENTED_CODE = [
  /^\s*\/\/(?!\/)\s*(var|await|return|if|else|for|foreach|while|throw|using|try|catch|switch|case|public|private|internal|protected|static|new)\b.*[;{}]\s*$/,
  /^\s*\/\/(?!\/)\s*[A-Za-z_][\w.<>\[\]]*(\(.*\)|\s*[-+]?=\s*.+);\s*$/,
  /^\s*\/\/(?!\/)\s*(if|for|foreach|while|catch|switch)\s*\(.*\)\s*$/
];
const isComment = (t) => /^\s*\/\//.test(t);

// NB12 heuristics (a line check, so it errs on the side of silence):
//  - .Wait(, GetAwaiter().GetResult( and async void: always flagged.
//  - .Result: flagged only when the line also has "Async(" or "Task", or the receiver name ends in Task/task.
//  - CancellationToken.None: flagged only when a token is in scope. Scan back up to 25 lines (the line itself
//    included) for a CancellationToken parameter or variable (or one named cancellationToken/ct/token), and stop
//    at the enclosing method or lambda declaration. No token in scope (startup code, static helpers) is not flagged.
const isDeclaration = (l) => /^\s*(public|private|internal|protected)\b.*\(|=>\s*\{?\s*$|\)\s*=>/.test(l);
const tokenInScope = (file, no) => {
  const lines = readLines(file);
  for (let i = no - 1, left = 25; i >= 0 && left > 0; i--, left--) {
    const l = lines[i].replace(/CancellationToken\.None/g, '');
    if (/\bCancellationToken\s+\w+|\b(cancellationToken|ct|token)\b/.test(l)) return true;
    if (i !== no - 1 && isDeclaration(lines[i])) return false;
  }
  return false;
};
const isBlockingOrNoToken = (file, no, text) =>
  /\.Wait\(|GetAwaiter\(\)\.GetResult\(|\basync\s+void\b/.test(text) ||
  (/\.Result\b/.test(text) && (/Async\(|\bTask\b/.test(text) || /\b\w*[tT]ask\.Result\b/.test(text))) ||
  (/CancellationToken\.None/.test(text) && tokenInScope(file, no));

for (const [file, lines] of added) {
  const underPresentation = inDir(file, 'Presentation');
  const underLink = inDir(file, 'Infrastructure/Link');
  const underErrors = inDir(file, 'Infrastructure/Errors');
  for (const {n: no, text} of lines) {
    const t = text.trim();
    if (COMMENTED_CODE.some((re) => re.test(text))) add('NB7', file, no, t);
    if (isComment(text)) continue; // the remaining rules read code, not comments
    // NB3: an endpoint takes a gateway or a DbContext as a parameter.
    if (underPresentation && /\b(I[A-Z]\w*Gateway|\w*DbContext)\s+\w+/.test(text) && !/^\s*using\b/.test(text)) add('NB3', file, no, t);
    // NB4: the response boundary. Response.StatusCode (writing a reply) is fine; so is the error handler folder.
    if (!underLink && !underErrors && (/\bLinkServiceException\b|\bIsSuccessStatusCode\b/.test(text) || /\.StatusCode\b/.test(text.replace(/\b\w*[Rr]esponse\.StatusCode\b/g, '')))) {
      add('NB4', file, no, t);
    }
    // NB5: LinkSdk or the Link adapter folder imported outside it. Program.cs registers the gateways, so it is the one exception.
    if (!underLink && file !== 'Program.cs' && /^\s*using\s+(static\s+)?(LantanaGroup\.Link\.Sdk\b|[\w.]*\.Infrastructure\.Link\b)/.test(text)) add('NB5', file, no, t);
    if (isBlockingOrNoToken(file, no, text)) add('NB12', file, no, t);
    if (/new\s*\{\s*message\b/.test(text)) add('NB13', file, no, `${t}  (use ProblemDetails)`);
    else if (/\b(Results\.|Problem\(|BadRequest\()/.test(text) && /\b\w*[eE]x(ception)?\.Message\b/.test(text)) add('NB13', file, no, `${t}  (do not return exception text)`);
  }
}

// NB11: new files stay under the limit, and a file over it does not grow by more than the tolerance.
for (const file of changed) {
  const text = readLines(file).join('\n');
  const now = text.split('\n').length;
  if (now > MAX_LINES) {
    if (status.get(file) === 'A') {
      add('NB11', file, null, `new file has ${now} lines (limit ${MAX_LINES})`);
    } else {
      let before = 0;
      try {
        before = run(['show', `${base}:${bffRel}/${file}`], root).split('\n').length;
      } catch {
        /* new on this base */
      }
      if (now - before > GROWTH_TOLERANCE) add('NB11', file, null, `grew from ${before} to ${now} lines (limit ${MAX_LINES}, tolerance ${GROWTH_TOLERANCE})`);
    }
  }
}

// NB9: logic ADDED in this change needs a test file, added or changed in the same change, that names the class.
// Added logic is (a) a new file under Application/ or Infrastructure/ with a method that has a body, or
// (b) added lines in a changed file that declare a method or constructor with a body, or add branching
// (if, else, switch, for, foreach, while, catch, ?:, ??). An existing, unchanged test does not count.
// Skipped: Program.cs, DI/registration files, ports and models, and files with no method body.
// It checks that a test file naming the class changed with the logic, not what the test covers.
const testFiles = new Map(); // changed test file -> text
for (const dir of testDirs.map((d) => path.relative(root, d).replace(/\\/g, '/'))) {
  const names = run(['diff', '--name-only', '--no-renames', '--diff-filter=d', base, '--', dir], root).split('\n');
  const fresh = run(['ls-files', '--others', '--exclude-standard', '--', dir], root).split('\n');
  for (const p of [...names, ...fresh].filter((x) => x.endsWith('.cs') && fs.existsSync(path.join(root, x)))) {
    testFiles.set(p, fs.readFileSync(path.join(root, p), 'utf8'));
  }
}
const METHOD = /^[ \t]*(?:public|private|internal|protected)\s[^=;(){}]*?\b(\w+)\s*(?:<[^>(){}]*>)?\s*\([^;{}]*?\)\s*(?:where\s[^{=;]*)?(?:\{|=>)/gm;
const BRANCH = /\b(if|switch|for|foreach|while|catch)\b|\belse\b|\?\?|\s\?\s.+\s:\s/;
const stripLine = (t) => t.replace(/"(?:[^"\\]|\\.)*"/g, '""').replace(/\/\/.*$/, '');
for (const file of changed) {
  if (!(inDir(file, 'Application') || inDir(file, 'Infrastructure'))) continue;
  if (/(^|\/)(Interfaces|Models)\//.test(file) || file === 'Program.cs' || /DependencyInjection|Registration/.test(file)) continue;
  const text = readLines(file).join('\n');
  const types = [...text.matchAll(/\b(?:class|record|struct)\s+(\w+)/g)].map((m) => m[1]);
  const all = [...text.matchAll(METHOD)];
  const methods = all.filter((m) => !types.includes(m[1]));
  if (!methods.length || !types.length) continue;
  const addedAt = new Set((added.get(file) || []).map((l) => l.n));
  const lineOf = (i) => text.slice(0, i).split('\n').length;
  let why = null;
  if (status.get(file) === 'A') why = `new file with ${methods.length} method(s) with a body`;
  else if (all.some((m) => addedAt.has(lineOf(m.index + m[0].search(/\S/))))) why = 'added a method or constructor with a body';
  else if ((added.get(file) || []).some((l) => BRANCH.test(stripLine(l.text)))) why = 'added branching logic';
  if (!why) continue;
  // The class the file is named after (a helper record in the same file must not satisfy the rule).
  const main = types.includes(path.basename(file, '.cs')) ? path.basename(file, '.cs') : types[0];
  const word = new RegExp(`\\b${main}\\b`);
  if ([...testFiles.values()].some((t) => word.test(t))) continue;
  const hint = testFiles.size ? `; changed test files do not name it: ${[...testFiles.keys()].slice(0, 3).map((p) => path.basename(p)).join(', ')}${testFiles.size > 3 ? ', ...' : ''}` : '; no test file changed';
  add('NB9', file, null, `${main}: ${why}, and no test file naming it changed${hint}`);
}

// NB2: blocks copied from another place (a small clone detector: 8 meaningful lines in a row).
const meaningful = (text) => {
  const t = text.trim().replace(/\s+/g, ' ');
  if (t.length < 4 || /^(using |namespace |\/\/|\/\*|\*|\[assembly|[})\]];?,?$)/.test(t)) return null;
  return t;
};
const windows = (file) => {
  const out = [];
  const seq = [];
  readLines(file).forEach((text, i) => {
    const t = meaningful(text);
    if (t) seq.push({n: i + 1, t});
  });
  for (let i = 0; i + DUPLICATE_WINDOW <= seq.length; i++) {
    const slice = seq.slice(i, i + DUPLICATE_WINDOW);
    const key = slice.map((s) => s.t).join('\n');
    if (key.length >= 180) out.push({key, from: slice[0].n, to: slice[slice.length - 1].n});
  }
  return out;
};
const walk = (dir) =>
  fs.readdirSync(dir, {withFileTypes: true}).flatMap((e) => {
    const p = path.join(dir, e.name);
    return e.isDirectory() ? (['node_modules', 'bin', 'obj', 'Migrations'].includes(e.name) ? [] : walk(p)) : [p];
  });
const every = walk(bffDir)
  .map((p) => path.relative(bffDir, p).replace(/\\/g, '/'))
  .filter(isCode);
const index = new Map();
for (const f of every) {
  for (const w of windows(f)) {
    if (!index.has(w.key)) index.set(w.key, []);
    index.get(w.key).push({file: f, from: w.from, to: w.to});
  }
}
for (const file of changed.filter((f) => every.includes(f))) {
  const addedAt = new Set((added.get(file) || []).map((l) => l.n));
  const seen = new Map(); // where it was copied from (file) -> merged run
  for (const w of windows(file)) {
    if (![...Array(w.to - w.from + 1).keys()].some((k) => addedAt.has(w.from + k))) continue;
    for (const hit of index.get(w.key) || []) {
      // In the same file, blame the later copy only, and ignore overlapping windows.
      if (hit.file === file && hit.to >= w.from) continue;
      const run = seen.get(hit.file);
      if (run && w.from <= run.to + 1) run.to = Math.max(run.to, w.to);
      else {
        if (run) add('NB2', file, run.from, `lines ${run.from}-${run.to} also appear in ${run.hit.file}:${run.hit.from}`);
        seen.set(hit.file, {from: w.from, to: w.to, hit});
      }
    }
  }
  for (const run of seen.values()) add('NB2', file, run.from, `lines ${run.from}-${run.to} also appear in ${run.hit.file}:${run.hit.from}`);
}

// ---- report ---------------------------------------------------------------------------------------
const TITLES = {
  NB2: 'copied blocks (extract on the second use)',
  NB3: 'endpoint takes a gateway or DbContext',
  NB4: 'LinkServiceException or StatusCode outside Infrastructure/Link',
  NB5: 'LinkSdk or Infrastructure.Link imported outside Infrastructure/Link',
  NB7: 'commented-out code added',
  NB9: 'logic added without a test file naming its class in the same change',
  NB11: `file over ${MAX_LINES} lines (new, or grew by more than ${GROWTH_TOLERANCE})`,
  NB12: 'blocking on a Task, async void, or CancellationToken.None with a token in scope',
  NB13: 'new { message } body or exception text returned to the client'
};
const total = Object.values(findings).reduce((sum, list) => sum + list.length, 0);
console.log(`NHSN BFF skill check   base: ${base}   changed C# files: ${changed.length}\n`);
console.log('Rule  Findings  Check');
for (const [rule, list] of Object.entries(findings)) console.log(`${rule.padEnd(5)} ${String(list.length).padStart(8)}  ${TITLES[rule]}`);
console.log('\nNB1 (reuse), NB6 (one rule one place), NB8 (remove what you orphan) and NB10 (no unrelated edits) cannot be checked by a command: answer them in the report.');
for (const [rule, list] of Object.entries(findings)) {
  if (!list.length) continue;
  console.log(`\n${rule}  ${TITLES[rule]}`);
  list.slice(0, SHOW).forEach((l) => console.log(`  ${l}`));
  if (list.length > SHOW) console.log(`  ... and ${list.length - SHOW} more`);
}
console.log(total ? `\n${total} finding(s). Fix each one, or list it in Open Items with the reason.` : '\nNo findings.');
process.exit(total ? 1 : 0);
