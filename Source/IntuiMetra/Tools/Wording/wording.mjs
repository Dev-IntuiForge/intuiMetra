// Finds IntuiMetra's own wording in its source (M76, design note §4.8). Each text is as it will be looked up:
// entities and escapes decoded, spaces collapsed, {0} {1} for the values put in, and inline tags such as
// <strong> kept so a sentence stays whole.
//   dotnet build, then: node wording.mjs <path to a typescript package>
// A language is one file here, named by its code: es.json is the Spanish, from the English text to the translation. Each is
// checked against the source, and Database\translations_<code>.sql is written from it. To add a language, run this with an
// empty one ({}), and obj\missing_<code>.json lists what to translate; after a change to the wording it lists what is new.
// A new language's .sql goes in spike_setup.sql too, and its name in js\translations.js.
// rewrite-in-code.json: texts put together from pieces in the code ("file" + "s"), which can't be translated into any
// language until the code is changed. not-wording.json: texts that look like wording and aren't.
// obj\ also gets found.json (wording, with where it is used) and rejected.json (every other string, and why).
import { createRequire } from 'node:module';
import { execFileSync } from 'node:child_process';
import { readFileSync, writeFileSync, mkdirSync, readdirSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
const here = dirname(fileURLToPath(import.meta.url)), root = join(here, '..', '..');
const ts = createRequire(import.meta.url)(process.argv[2]);
const files = execFileSync('git', ['-C', root, 'ls-files', 'IntuiMetra.Server', 'IntuiMetra.Central', 'IntuiMetra.Automation', 'Shared'], { encoding: 'utf8' })
    .split('\n').filter(f => /\.(cs|js|cshtml)$/.test(f) && !/wwwroot\/(lib|licences)\/|copy-lib|_ViewImports/.test(f));

const found = new Map(), rejected = [];
const INLINE = /^(strong|em|b|i|code|a|br|kbd|u)$/i, SPOKEN = /^(title|placeholder|aria-label|alt|label|data-title)$/i;
const ENTITY = { amp: '&', lt: '<', gt: '>', quot: '"', nbsp: ' ', hellip: '…', mdash: '—', ndash: '–', rsquo: '’', lsquo: '‘', ldquo: '“', rdquo: '”', times: '×', middot: '·', rarr: '→' };
const decode = s => s.replace(/&(#x?[\da-f]+|\w+);/gi, (m, e) => e[0] === '#' ? String.fromCodePoint(e[1] === 'x' ? parseInt(e.slice(2), 16) : +e.slice(1)) : ENTITY[e] ?? m);

// Text that is certainly for the machine.
const SQL = /^\s*(SELECT|INSERT|UPDATE|DELETE|WITH|CREATE|ALTER|DROP|SET|FROM|WHERE|AND|ORDER BY|LISTEN|NOTIFY|GRANT|JOIN|LEFT JOIN|VALUES|UNION|RESET|COPY)\b(?=.*[\s(*$])/;
// Single small words that are shown, not just names in the code.
const READ = new Set(['SKU', 'waiting', 'running', 'done', 'failed', 'missed', 'needed', 'usual', 'default', 'lowest', 'highest', 'days', 'weeks', 'months', 'quarters', 'years', 'read-only', 'everyone', 'saved', 'starting', 'ago', 'address', 'certificate', 'key']);
function machine(t) {
    const s = t.replace(/\{\d+\}/g, '').replace(/<[^>]*>/g, '').trim();
    if (!/\p{L}{2}/u.test(s)) return 'no words';
    if (/^M[\d. -]+[a-zA-Z][a-zA-Z\d. -]*$|\{[\w-]+:[^{}]+[;}]|^\d+px /.test(t)) return 'drawing or style';
    if (/^@\{|^\{\d+\}\.Dashboard\(|^_\(|^\} else|\(me is null\)/.test(t)) return 'razor';
    if ((SQL.test(t) || /\bPARTITION BY\b|row_number|period_start\(|^(SAVEPOINT|RELEASE|ROLLBACK|COMMENT ON|ANALYZE|FOR UPDATE)\b|\bAS explore|^(explore|above)\.|^\{\d+\} IS |^[a-z_]+, [a-z_]+, [a-z_]+, [a-z_, ]+$/.test(t)) && !/[.…]$/.test(t)) return 'sql';
    if (/^(https?:|\/|\.\/|\\\\|#[\w-]+$|[\w.-]+\/[\w.+*-]+)/.test(s) && !/\s/.test(s)) return 'path';
    if (/\{\d+\}/.test(t) && /(^|\s)[a-z]{2,}(\s|[.,)]|$)/.test(t) && !/[-:"'=\[#]|\w\.\w|\bsb\b|\bim\b/.test(s)) return null;   // {0} rows
    if (READ.has(s)) return null;
    if (!/\s/.test(s) && !/^\p{Lu}[\p{Ll}’]+(-\p{L}+)?[.…:?!]?$/u.test(s) && !/…$/.test(s)) return 'identifier';
    return null;
}
function keep(text, at, use, composed) {
    let n = 0; const seen = new Map();
    const t = decode(text).replace(/\s+/g, ' ').trim().replace(/\{(\d+)\}/g, (_, i) => { if (!seen.has(i)) seen.set(i, n++); return `{${seen.get(i)}}`; });
    if (!t) return;
    const why = (use === 'database' || use === 'looked up' ? null : machine(t)) ?? skip(use, t) ?? (IGNORE.has(t) ? 'listed in not-wording.json' : null);
    if (why) { rejected.push({ why, text: t, at, use }); return; }
    const f = found.get(t) ?? { text: t, at: [], use: [], composed: false };
    f.at.push(at); if (!f.use.includes(use)) f.use.push(use); f.composed ||= composed;
    found.set(t, f);
}
function html(text, at, use, composed) {
    let run = '';
    const flush = () => { keep(run.replace(/^(\s*<br>\s*)+|(\s*<br>\s*)+$/g, ''), at, use + ' html', composed && /\{\d+\}/.test(run)); run = ''; };
    let last = 0;
    for (const m of text.matchAll(/<!--[\s\S]*?-->|<(\/?)([a-zA-Z][\w-]*)((?:"[^"]*"|'[^']*'|[^>"'])*)>/g)) {
        run += text.slice(last, m.index); last = m.index + m[0].length;
        if (!m[2]) continue;
        for (const a of (m[3] ?? '').matchAll(/([\w-]+)\s*=\s*(?:"([^"]*)"|'([^']*)')/g))
            if (SPOKEN.test(a[1])) keep(a[2] ?? a[3], at, a[1], composed && /\{\d+\}/.test(a[2] ?? a[3]));
        if (INLINE.test(m[2])) run += `<${m[1]}${m[2].toLowerCase()}>`; else flush();
    }
    run += text.slice(last); flush();
}
const put = (text, at, use, composed) => /<\/?[a-zA-Z][^<]*>?/.test(text) ? html(text, at, use, composed) : keep(text, at, use, composed);

// What a string is used for says whether anyone reads it.
const SKIP = [/^attribute /, /^(compare|index|key|import)$/, /^call (.*\.)?(Log\w*|log\w*|LogInformation|LogWarning|LogError|Write(Line)?|AddWithValue|querySelector(All)?|getElementById|closest|matches|addEventListener|removeEventListener|createElement|add|remove|toggle|contains|getAttribute|setItem|getItem|removeItem|setProperty|getPropertyValue|dispatchEvent|Map(Get|Post|Put|Delete|Group|Methods)|GetProperty|TryGetProperty|Attribute|Attributes|Element|Elements|Descendants|SetAttributeValue|postMessage|Regex\.\w+|Combine|GetSection|GetValue|includes|startsWith|StartsWith|EndsWith|Split|split|IndexOf|ToString|ParseExact|TryParseExact)$/,
    /^set (.*\.)?(className|CommandText|id|type|cssText|RangeFilter|DateFilter|CertificateName|href|src|ContentType|CacheControl)$|^var CertificateName$/];
const IGNORE = new Set(JSON.parse(readFileSync(join(here, 'not-wording.json'), 'utf8')));
const skip = (use, t) => SKIP.some(r => r.test(use)) && !/ html$/.test(use) ? 'use: ' + use : null;

function script(source, file, first = 0) {
    const sf = ts.createSourceFile(file, source, ts.ScriptTarget.Latest, true, ts.ScriptKind.JS);
    const isText = n => ts.isStringLiteral(n) || ts.isNoSubstitutionTemplateLiteral(n) || ts.isTemplateExpression(n);
    const plus = n => ts.isBinaryExpression(n) && n.operatorToken.kind === ts.SyntaxKind.PlusToken;
    const hasText = n => isText(n) || (ts.isParenthesizedExpression(n) ? hasText(n.expression) : plus(n) && (hasText(n.left) || hasText(n.right)));
    const use = n => {
        for (let c = n, p = n.parent; p; c = p, p = p.parent) {
            if (ts.isTaggedTemplateExpression(p) && p.tag.getText(sf) === 'imT' || ts.isCallExpression(p) && p.expression.getText(sf) === 'imT' && (c === n)) return 'looked up';
            if (ts.isCallExpression(p) && p.expression.getText(sf) === 'imTIn') return p.arguments[0] === c ? 'key' : 'looked up';
            if (ts.isPropertyAssignment(p)) return p.name === c ? 'key' : 'set .' + p.name.getText(sf);
            if (ts.isCallExpression(p)) return 'call ' + p.expression.getText(sf).split('\n').pop();
            if (ts.isNewExpression(p)) return 'new ' + p.expression.getText(sf);
            if (ts.isElementAccessExpression(p) && p.argumentExpression === c) return 'index';
            if (ts.isCaseClause(p) && p.expression === c) return 'compare';
            if (ts.isBinaryExpression(p)) {
                const k = p.operatorToken.getText(sf);
                if (/^[!=]==?$|^in$/.test(k)) return 'compare';
                if (/^\+?=$/.test(k)) return 'set ' + p.left.getText(sf);
            }
            if (ts.isVariableDeclaration(p)) return 'var ' + p.name.getText(sf);
            if (ts.isReturnStatement(p) || ts.isArrowFunction(p)) return 'return';
            if (ts.isThrowStatement(p)) return 'throw';
            if (ts.isStatement(p)) return 'statement';
        }
        return '';
    };
    const worded = n => { let y = false; const v = x => { if (isText(x) && /\p{L}{2}/u.test(x.getText(sf)) && !/^['"`][\w-]*['"`]$/.test(x.getText(sf)) || isText(x) && ts.isConditionalExpression(x.parent) && x.parent.condition !== x && /\p{L}/u.test(x.getText(sf))) y = true; ts.forEachChild(x, v); }; v(n); return y; };
    const visit = n => {
        if (isText(n) || plus(n) && hasText(n)) {
            let text = '', holes = 0, composed = false;
            const hole = x => { text += `{${holes++}}`; if (worded(x)) composed = true; visit(x); };
            const add = x => {
                if (ts.isStringLiteral(x) || ts.isNoSubstitutionTemplateLiteral(x)) text += x.text;
                else if (ts.isTemplateExpression(x)) { text += x.head.text; for (const s of x.templateSpans) { hole(s.expression); text += s.literal.text; } }
                else if (ts.isParenthesizedExpression(x) && hasText(x.expression)) add(x.expression);
                else if (plus(x)) { add(x.left); add(x.right); }
                else hole(x);
            };
            add(n);
            if (ts.isCallExpression(n.parent) && n.parent.expression.getText(sf) === 'imTIn' && n.parent.arguments[1] === n) text += ` [${n.parent.arguments[0].text}]`;
            put(text, `${file}:${first + sf.getLineAndCharacterOfPosition(n.getStart(sf)).line + 1}`, use(n), composed);
        } else ts.forEachChild(n, visit);
    };
    visit(sf);
}

for (const f of files.filter(f => f.endsWith('.js'))) script(readFileSync(join(root, f), 'utf8'), f);
for (const f of files.filter(f => f.endsWith('.cshtml'))) {
    let s = readFileSync(join(root, f), 'utf8').replace(/@\*[\s\S]*?\*@/g, m => m.replace(/[^\n]/g, ''));
    s = s.replace(/<script\b[^>]*>([\s\S]*?)<\/script>/g, (m, js, i) => { script(js.replace(/@(?=[\w(])/g, '_'), f, s.slice(0, i).split('\n').length - 1); return m.replace(/[^\n]/g, ''); }).replace(/<style\b[\s\S]*?<\/style>/g, m => m.replace(/[^\n]/g, ''));
    // @T("…"), and T("…") inside a longer expression.
    for (const m of s.matchAll(/\bT\(("(?:[^"\\]|\\.)*")\)/g)) keep(JSON.parse(m[1]), `${f}:${s.slice(0, m.index).split('\n').length}`, 'looked up', false);
    for (const m of s.matchAll(/\bTIn\("([^"]+)", "([^"]+)"\)/g)) keep(`${m[2]} [${m[1]}]`, `${f}:${s.slice(0, m.index).split('\n').length}`, 'looked up', false);
    s = s.replace(/@TIn\([^)]*\)/g, '').replace(/@T\("(?:[^"\\]|\\.)*"\)/g, '');
    // Razor's own lines go; a value it writes becomes a hole.
    s = s.replace(/^\s*@(page|model|using|inject|namespace|addTagHelper|\{.*\}$).*$/gm, '');
    let n = 0; s = s.replace(/@(\([^)]*\)|[\w.]+(\([^)]*\))?)/g, () => `{${n++}}`);
    s.split(/(?<=>)(?=\s*\n)/).reduce((line, part) => { put(part, `${f}:${line + 1}`, 'page', false); return line + part.split('\n').length - 1; }, 0);
}
const cs = files.filter(f => f.endsWith('.cs'));
const dll = join(here, 'bin', 'Debug', 'net8.0', 'Wording.dll');
for (const x of JSON.parse(execFileSync('dotnet', [dll, ...cs], { cwd: root, encoding: 'utf8', maxBuffer: 1 << 28 })))
    put(x.text, `${x.file}:${x.line}`, x.use === 'call T' ? 'looked up' : x.use, x.holes.some(h => /\?[^?.[].*:|"[^"]*\p{L}{2}[^"]*\s[^"]*"/u.test(h)));

// Captions and ready-made queries that come with the database.
for (const [f, from] of [['translations.sql', /INSERT INTO metra\.translation \(type, source, text[\s\S]*?;/], ['field_picker.sql', /INSERT INTO metra\.(canned_query|view_field) [\s\S]*?;$/gm]])
    for (const m of readFileSync(join(root, 'Database', f), 'utf8').match(from instanceof RegExp && from.global ? from : new RegExp(from, 'g')))
        for (const [, t] of m.matchAll(/'((?:[^']|'')*)'/g)) if (/^(\p{Lu}\p{Ll}|SKU)/u.test(t)) put(t.replace(/''/g, "'"), 'Database/' + f, 'database', false);

mkdirSync(join(here, 'obj'), { recursive: true });
writeFileSync(join(here, 'obj', 'found.json'), JSON.stringify([...found.values()], null, 1));
writeFileSync(join(here, 'obj', 'rejected.json'), JSON.stringify(rejected, null, 1));

const rewrite = new Set(JSON.parse(readFileSync(join(here, 'rewrite-in-code.json'), 'utf8')));
console.log(`${files.length} files: ${found.size} texts, ${rewrite.size} of them to rewrite in the code first; ${rejected.length} other strings`);
const report = (title, list) => { if (list.length) { console.log(`${title} (${list.length})\n  ${list.slice(0, 20).join('\n  ')}${list.length > 20 ? '\n  …' : ''}`); process.exitCode = 1; } };
report('To rewrite, but no longer in the source', [...rewrite].filter(t => !found.has(t)));

const same = (a, b, r) => String((a.match(r) ?? []).sort()) === String((b.match(r) ?? []).sort());
const q = s => `'${s.replace(/'/g, "''")}'`;
for (const file of readdirSync(here).filter(f => /^[a-z]{2}(-[A-Z]{2})?\.json$/.test(f))) {
    const code = file.slice(0, -5), name = new Intl.DisplayNames('en', { type: 'language' }).of(code), words = Object.entries(JSON.parse(readFileSync(join(here, file), 'utf8')));
    const has = new Set(words.map(([t]) => t)), missing = [...found.keys()].filter(t => !has.has(t) && !rewrite.has(t)), wrong = [];
    for (const [t, x] of words) {
        if (!x?.trim()) wrong.push(`Empty: ${t}`);
        else if (!same(t, x, /\{\w+\}/g)) wrong.push(`Values differ: ${t} => ${x}`);
        else if (!same(t, x, /<\/?\w+>/g)) wrong.push(`Tags differ: ${t} => ${x}`);
        else if (t.length > 500 || x.length > 500) wrong.push(`Over 500 characters: ${t.slice(0, 60)}`);
        else if (rewrite.has(t)) wrong.push(`Also in rewrite-in-code.json: ${t}`);
    }
    const ready = words.filter(([t]) => found.has(t));
    console.log(`${name}: ${ready.length} translated`);
    writeFileSync(join(here, 'obj', `missing_${code}.json`), JSON.stringify(Object.fromEntries(missing.map(t => [t, ''])), null, 1));
    report(`${name}: not translated yet, listed in obj\\missing_${code}.json`, missing);
    report(`${name}: no longer in the source, so left out`, words.filter(([t]) => !found.has(t)).map(([t]) => t));
    report(`${name}: to put right, nothing written`, wrong);
    if (wrong.length || !ready.length) continue;
    writeFileSync(join(root, 'Database', `translations_${code}.sql`), `-- =============================================================================
-- ${name} for IntuiMetra's own wording (M76, design note §4.8), as general translations. Made by
-- Tools\\Wording\\wording.mjs from ${file}: change it there, not here. Included by spike_setup.sql, after
-- translations.sql; can be run by itself, as postgres. Safe to run again: it adds the
-- texts that are missing and corrects the ones nobody has edited here (modified_by is NULL). A site's own stay.
-- =============================================================================
SET client_encoding = 'UTF8';
BEGIN;
SET LOCAL standard_conforming_strings = on;

CREATE TEMP TABLE wording (source varchar(500) PRIMARY KEY, text varchar(500) NOT NULL) ON COMMIT DROP;
INSERT INTO wording (source, text) VALUES
${ready.map(([t, x]) => `    (${q(t)}, ${q(x)})`).join(',\n')};

UPDATE metra.translation t SET text = w.text, modified_local = localtimestamp(0) FROM wording w
WHERE t.type IS NULL AND t.language = '${code}' AND t.source = w.source AND t.is_default AND t.modified_by IS NULL AND t.text <> w.text
  AND NOT EXISTS (SELECT 1 FROM metra.translation o WHERE o.type IS NULL AND o.language = '${code}' AND o.source = w.source AND o.id <> t.id AND lower(o.text) = lower(w.text));

INSERT INTO metra.translation (type, language, source, text, is_default)
SELECT NULL, '${code}', w.source, w.text, true FROM wording w
WHERE NOT EXISTS (SELECT 1 FROM metra.translation t WHERE t.type IS NULL AND t.language = '${code}' AND t.source = w.source);

COMMIT;
`);
    console.log(`  Wrote Database\\translations_${code}.sql`);
}
