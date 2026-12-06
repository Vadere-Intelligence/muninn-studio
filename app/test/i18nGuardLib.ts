// Finds text a person can read that bypasses the catalogue: JSX text, text attributes, text-like object properties and sentence-like literals.
import ts from 'typescript';
import { readdirSync, readFileSync, statSync } from 'node:fs';
import path from 'node:path';

export interface Violation {
  file: string;
  line: number;
  text: string;
  why: string;
}

export interface AllowList {
  /** Texts allowed anywhere (brand names, technical tokens). */
  texts: string[];
  /** Texts allowed only in one file (relative to app/). */
  files: Record<string, string[]>;
}

/** JSX attributes whose value is read by a person. */
const TEXT_ATTRIBUTES = new Set(['title', 'placeholder', 'alt', 'label', 'description', 'tooltip', 'aria-label', 'aria-description', 'aria-valuetext', 'caption', 'hint', 'heading']);
/** Object properties whose string value is shown to a person. */
const TEXT_PROPERTIES = new Set(['label', 'title', 'description', 'hint', 'tooltip', 'message', 'placeholder', 'caption', 'heading', 'subtitle', 'text', 'tip', 'help', 'summary', 'detail', 'reason']);
/** Calls whose arguments are catalogue keys or never shown. */
const SAFE_CALLEES = new Set(['t', 'tm', 'tDynamic', 'hasMessage', 'require', 'import']);
const SPANISH_CHARS = /[áéíóúñ¿¡Ñ]/;
const SENTENCE = /^[A-ZÁÉÍÓÚÑ¿¡][\p{L}\d'’,.:;!?¿¡()\-–—… ]*\s+[\p{L}\d]/u;
/** A capitalised word at the start of a template («Quitar ${name}»): a label with a value in it. */
const LABEL_HEAD = /^[A-ZÁÉÍÓÚÑ][\p{L}]{2,}\s*[:,]?\s*$/u;
const LETTERS = /\p{L}/u;

export function listSources(root: string): string[] {
  const out: string[] = [];
  const walk = (dir: string): void => {
    for (const name of readdirSync(dir)) {
      const full = path.join(dir, name);
      if (name === 'node_modules' || name === 'locales' || name === 'dist') {
        continue;
      }
      if (statSync(full).isDirectory()) {
        walk(full);
      } else if (/\.(ts|tsx)$/.test(name) && !/\.d\.ts$/.test(name)) {
        out.push(full);
      }
    }
  };
  walk(root);
  return out;
}

/** A call that shows its first argument to the person (`toast('Guardado')`, `toast.error(...)`): even a single word there must come from the catalogue. */
function isToastCall(node: ts.Node): boolean {
  if (!ts.isCallExpression(node)) {
    return false;
  }
  const e = node.expression;
  return (ts.isIdentifier(e) && e.text === 'toast') || (ts.isPropertyAccessExpression(e) && ts.isIdentifier(e.expression) && e.expression.text === 'toast');
}

function calleeName(node: ts.CallExpression): string {
  const e = node.expression;
  return ts.isIdentifier(e) ? e.text : ts.isPropertyAccessExpression(e) ? e.name.text : '';
}

export function scanFile(file: string, appRoot: string, allow: AllowList): Violation[] {
  const rel = path.relative(appRoot, file).split(path.sep).join('/');
  const source = ts.createSourceFile(file, readFileSync(file, 'utf8'), ts.ScriptTarget.Latest, true, file.endsWith('x') ? ts.ScriptKind.TSX : ts.ScriptKind.TS);
  const allowed = new Set([...allow.texts, ...(allow.files[rel] ?? [])]);
  const found: Violation[] = [];

  const report = (node: ts.Node, text: string, why: string): void => {
    const clean = text.replace(/\s+/g, ' ').trim();
    if (!clean || allowed.has(clean) || !LETTERS.test(clean)) {
      return;
    }
    found.push({ file: rel, line: source.getLineAndCharacterOfPosition(node.getStart(source)).line + 1, text: clean, why });
  };

  const insideSafeCall = (node: ts.Node): boolean => {
    for (let p = node.parent; p; p = p.parent) {
      if (ts.isCallExpression(p) && SAFE_CALLEES.has(calleeName(p))) {
        return true;
      }
      if (ts.isImportDeclaration(p) || ts.isExportDeclaration(p) || ts.isLiteralTypeNode(p) || ts.isTypeNode(p)) {
        return true;
      }
    }
    return false;
  };

  const visit = (node: ts.Node): void => {
    if (ts.isJsxText(node)) {
      report(node, node.text, 'JSX text');
    } else if (ts.isJsxAttribute(node) && TEXT_ATTRIBUTES.has(node.name.getText(source)) && node.initializer) {
      const init = node.initializer;
      if (ts.isStringLiteral(init)) {
        report(init, init.text, `attribute ${node.name.getText(source)}`);
      } else if (ts.isJsxExpression(init) && init.expression && (ts.isStringLiteral(init.expression) || ts.isNoSubstitutionTemplateLiteral(init.expression))) {
        report(init.expression, init.expression.text, `attribute ${node.name.getText(source)}`);
      } else if (ts.isJsxExpression(init) && init.expression && ts.isTemplateExpression(init.expression)) {
        report(init.expression, init.expression.head.text, `attribute ${node.name.getText(source)} (template)`);
      }
    } else if (ts.isPropertyAssignment(node) && (ts.isIdentifier(node.name) || ts.isStringLiteral(node.name)) && TEXT_PROPERTIES.has(node.name.text) && (ts.isStringLiteral(node.initializer) || ts.isNoSubstitutionTemplateLiteral(node.initializer)) && !insideSafeCall(node)) {
      report(node.initializer, node.initializer.text, `property ${node.name.text}`);
    } else if ((ts.isStringLiteral(node) || ts.isNoSubstitutionTemplateLiteral(node)) && !insideSafeCall(node)) {
      const parent = node.parent;
      const isKey = ts.isPropertyAssignment(parent) && parent.name === node;
      const isJsxAttrValue = ts.isJsxAttribute(parent);
      if (!isKey && !isJsxAttrValue && !ts.isImportDeclaration(parent) && (SPANISH_CHARS.test(node.text) || SENTENCE.test(node.text))) {
        report(node, node.text, SPANISH_CHARS.test(node.text) ? 'Spanish text in a literal' : 'sentence-like literal');
      } else if (isToastCall(parent) && (parent as ts.CallExpression).arguments[0] === node) {
        report(node, node.text, 'literal in a toast');
      }
    } else if (ts.isTemplateHead(node) || ts.isTemplateMiddle(node) || ts.isTemplateTail(node)) {
      if (!insideSafeCall(node) && (SPANISH_CHARS.test(node.text) || SENTENCE.test(node.text) || (ts.isTemplateHead(node) && LABEL_HEAD.test(node.text)))) {
        report(node, node.text, 'text in a template');
      }
    }
    ts.forEachChild(node, visit);
  };
  visit(source);
  return found;
}

export function scanAll(appRoot: string, allow: AllowList): Violation[] {
  const roots = ['src', 'electron', 'shared'].map((d) => path.join(appRoot, d));
  return roots.flatMap((r) => listSources(r)).flatMap((f) => scanFile(f, appRoot, allow));
}
