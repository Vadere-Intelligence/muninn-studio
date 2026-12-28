// The rules of the texts for an agent: titles over the film, the automatic ones, the credits and the names of the chapters. Each calls the functions of
// `TextPanel` and `AutoTextSettings`.
import { FONT_CATALOG, slotPosition } from 'muninn-renderer';
import { dataLabel } from '@/lib/dataLabels';
import { startAt } from '@/lib/overlay';
import { nameChapter } from '@/lib/suggest';
import { addText, anchorAt, autoTextOf, CAPTION_TEMPLATES, CREDIT_TEMPLATES, NEW_TEXT_START, newText, patchText, removeText, restyleText, setAutoText, startingText, TEMPLATES, textItems, withFont } from '@/lib/text';
import { describeTrack } from '@/lib/track';
import type { OverlayItem, Project, TextItem } from '@/lib/types';
import { compact, filmOf, hostOf, isInFilm, requireSeen, short, startsOf, teller, textOf, withoutScene } from './common';
import { RuleError, type Read, type Rule } from './rule';

const NONE = { kind: 'none' } as const;
const UPDATE = { kind: 'update' } as const;

const SLOTS = ['top-left', 'top', 'top-right', 'left', 'center', 'right', 'bottom-left', 'bottom', 'bottom-right'] as const;

/** The look of a text in the names of the action; the ones of the panel that are only a value have the same name in the project. */
interface TextArgs {
  words?: string;
  template?: string;
  font?: string;
  weight?: number;
  size?: number;
  color?: string;
  opacity?: number;
  uppercase?: boolean;
  italic?: boolean;
  tracking?: number;
  lineHeight?: number;
  align?: TextItem['align'];
  outline?: number;
  shadow?: number;
  box?: boolean;
  boxOpacity?: number;
  bar?: boolean;
  scrim?: number;
  maxWidth?: number;
  position?: (typeof SLOTS)[number];
  x?: number;
  y?: number;
  seconds?: number;
  scene?: string;
  start?: number;
  at?: number;
  in?: string;
  inSeconds?: number;
  out?: string;
  outSeconds?: number;
  emphasis?: string;
  easing?: TextItem['animation']['easing'];
}

const PLAIN = ['size', 'color', 'opacity', 'uppercase', 'tracking', 'lineHeight', 'align', 'outline', 'shadow', 'boxOpacity', 'scrim', 'maxWidth', 'x', 'y'] as const;

function requireTemplate(id: string, list = TEMPLATES, field = 'template'): string {
  if (!list.some((x) => x.id === id)) {
    throw new RuleError('unknown-choice', { value: id, what: field });
  }
  return id;
}

/** Everything the panel would write, one control after another. */
function changed(project: Project, id: string, a: TextArgs, starts: Map<string, number>): Project {
  let next = project;
  const item = (): TextItem => textOf(filmOf(next), id);
  const put = (change: Partial<TextItem>): void => {
    next = patchText(next, id, change);
  };
  if (a.template !== undefined && a.template !== item().template) {
    next = restyleText(next, id, requireTemplate(a.template));
  }
  if (a.font !== undefined) {
    const font = FONT_CATALOG.find((x) => x.family === a.font);
    if (!font) {
      throw new RuleError('unknown-choice', { value: a.font, what: 'font' });
    }
    put(withFont(item(), font));
  }
  const font = FONT_CATALOG.find((x) => x.family === item().font);
  if (a.weight !== undefined) {
    if (font && !font.weights.includes(a.weight)) {
      throw new RuleError('unknown-choice', { value: a.weight, what: `weight (${font.family}: ${font.weights.join(', ')})` });
    }
    put({ weight: a.weight });
  }
  if (a.italic !== undefined) {
    if (a.italic && !font?.italic) {
      throw new RuleError('no-italic', { font: item().font });
    }
    put({ italic: a.italic });
  }
  if (a.words !== undefined) {
    put({ text: a.words });
  }
  if (a.position !== undefined) {
    if (a.x !== undefined || a.y !== undefined) {
      throw new RuleError('one-of', { fields: 'position, x and y' });
    }
    put(slotPosition(SLOTS.indexOf(a.position), next.output.width, next.output.height));
  }
  put(compact({ ...Object.fromEntries(PLAIN.map((k) => [k, a[k]])), duration: a.seconds }) as Partial<TextItem>);
  if (a.box !== undefined) {
    put({ boxColor: a.box ? (item().boxColor ?? '#000000') : null });
  }
  if (a.bar !== undefined) {
    put({ barColor: a.bar ? (item().barColor ?? '#f4b24b') : null });
  }
  const animation = compact({ in: a.in, inSeconds: a.inSeconds, out: a.out, outSeconds: a.outSeconds, emphasis: a.emphasis, easing: a.easing });
  if (Object.keys(animation).length > 0) {
    put({ animation: { ...item().animation, ...animation } });
  }
  if (a.at !== undefined) {
    if (a.scene !== undefined || a.start !== undefined) {
      throw new RuleError('one-of', { fields: 'at, scene and start' });
    }
    put(startAt(item() as unknown as OverlayItem, a.at, filmOf(next), starts));
  } else if (a.scene !== undefined) {
    put({ anchor: 'clip', clipId: hostOf(filmOf(next), a.scene), start: a.start ?? NEW_TEXT_START });
  } else if (a.start !== undefined) {
    if (item().anchor !== 'clip') {
      throw new RuleError('not-on-a-scene', { item: id });
    }
    put({ start: a.start });
  }
  return next;
}

const isSame = (a: unknown, b: unknown): boolean => JSON.stringify(a) === JSON.stringify(b);

const add: Rule = (project, args) => {
  const a = args as unknown as TextArgs & { template: string };
  const film = filmOf(project);
  if ((a.scene === undefined) === (a.at === undefined)) {
    throw new RuleError('one-of', { fields: 'scene, at' });
  }
  requireTemplate(a.template);
  const starts = startsOf(args);
  const where = a.at === undefined ? { anchor: 'clip' as const, clipId: hostOf(film, a.scene), start: a.start ?? NEW_TEXT_START } : anchorAt(film, starts, a.at);
  const made = newText(film, a.template, where);
  if (!(a.words ?? made.text).trim()) {
    // the panel takes a text left empty out again
    throw new RuleError('needs-words', { template: a.template });
  }
  const { template: _made, scene: _scene, start: _start, at: _at, ...rest } = a;
  requireSeen(null, made, starts, args.filmSeconds as number);
  return { project: changed(addText(project, made), made.id, rest, starts), step: NONE };
};

const set: Rule = (project, args) => {
  const a = args as unknown as TextArgs & { text: string };
  const before = textOf(filmOf(project), a.text);
  if (a.words !== undefined && !a.words.trim()) {
    throw new RuleError('needs-words', { template: before.template ?? '' });
  }
  if ((a.position !== undefined || a.x !== undefined || a.y !== undefined) && before.track?.keyframes.length) {
    throw new RuleError('follows-something', { item: before.id });
  }
  const starts = startsOf(args);
  const next = changed(project, before.id, a, starts);
  requireSeen(before, textOf(filmOf(next), before.id), starts, args.filmSeconds as number);
  // an automatic text that did not change is not the person's yet
  return { project: isSame({ ...textOf(filmOf(next), before.id), locked: before.locked }, before) ? project : next, step: NONE };
};

const remove: Rule = (project, args) => {
  const ids = [...new Set(args.texts as string[])].map((id) => textOf(filmOf(project), id).id);
  return { project: ids.reduce(removeText, project), step: NONE };
};

const automatic: Rule = (project, args) => {
  const now = autoTextOf(filmOf(project));
  const credits = (args.credits ?? {}) as { enabled?: boolean; template?: string; closing?: string; showMusic?: boolean; lines?: string[] };
  const change = compact({
    chapterCaptions: args.captions as boolean | undefined,
    captionTemplate: args.captionTemplate === undefined ? undefined : requireTemplate(args.captionTemplate as string, CAPTION_TEMPLATES, 'caption_template'),
    credits: args.credits === undefined ? undefined : { ...now.credits, ...compact({ ...credits, template: credits.template === undefined ? undefined : requireTemplate(credits.template, CREDIT_TEMPLATES, 'credits.template') }) },
  });
  return { project: isSame({ ...now, ...change }, now) ? project : setAutoText(project, change), step: UPDATE };
};

const chapterName: Rule = (project, args) => {
  const chapters = filmOf(project).chapters;
  const n = args.chapter as number;
  if (!chapters[n - 1]) {
    throw new RuleError('no-item', { what: 'chapter', position: n, count: chapters.length });
  }
  return { project: chapters[n - 1]!.title === (args.title as string).trim() ? project : nameChapter(project, n - 1, args.title as string, (args.firstClip as string | undefined) ?? null), step: NONE };
};

export const TEXT_RULES: Readonly<Record<string, Rule>> = {
  'text.add': add,
  'text.set': set,
  'text.remove': remove,
  'text.automatic': automatic,
  'text.chapter_name': chapterName,
};

// ---- reading ----

const templatesOf = (list: typeof TEMPLATES): unknown[] => list.map((x) => ({ id: x.id, name: dataLabel('textTemplate', x.id, x.name), group: dataLabel('textTemplateGroup', x.group, x.group), kind: x.kind, example: startingText(x.id, null) || null, seconds: x.duration }));

const options: Read = () => ({
  templates: templatesOf(TEMPLATES),
  forCaptions: CAPTION_TEMPLATES.map((x) => x.id),
  forCredits: CREDIT_TEMPLATES.map((x) => x.id),
  fonts: FONT_CATALOG.map((x) => ({ family: x.family, name: dataLabel('font', x.family, x.label), weights: x.weights, italic: x.italic })),
  positions: SLOTS,
});

function described(item: TextItem, tell: ReturnType<typeof teller>, starts: Map<string, number>): Record<string, unknown> {
  const base = item.clipId ? starts.get(item.clipId) : 0;
  return compact({
    text: item.id,
    // the caption of a chapter is where it was taken, and any other may name it too
    words: tell(item.text, `text/${item.id}`, item.auto === 'chapter-caption'),
    automatic: item.auto,
    changedByHand: item.auto ? (item.locked ?? false) : null,
    template: item.template,
    scene: item.anchor === 'clip' ? item.clipId : null,
    start: item.anchor === 'clip' ? short(item.start, 2) : null,
    atFilmSecond: item.anchor === 'end' || base === undefined ? null : short(base + item.start, 2),
    atTheEnd: item.anchor === 'end' || null,
    seconds: short(item.duration, 2),
    font: item.font,
    weight: item.weight,
    size: item.size,
    color: item.color,
    x: short(item.x),
    y: short(item.y),
    align: item.align,
    follows: item.track?.keyframes.length ? { scene: item.track.clipId, how: describeTrack(item.track) } : null,
  });
}

const DETAIL = ['opacity', 'uppercase', 'italic', 'tracking', 'lineHeight', 'outline', 'shadow', 'boxOpacity', 'scrim', 'maxWidth'] as const;

const view: Read = (project, args) => {
  const film = filmOf(project);
  const tell = teller(film, args.typed);
  const starts = startsOf(args);
  if (args.text !== undefined) {
    const item = textOf(film, args.text);
    return {
      texts: [
        {
          ...described(item, tell, starts),
          ...Object.fromEntries(DETAIL.map((k) => [k, item[k]])),
          box: !!item.boxColor,
          bar: !!item.barColor,
          in: item.animation.in,
          inSeconds: item.animation.inSeconds,
          out: item.animation.out,
          outSeconds: item.animation.outSeconds,
          emphasis: item.animation.emphasis,
          easing: item.animation.easing,
        },
      ],
    };
  }
  const auto = autoTextOf(film);
  return {
    texts: textItems(film)
      .filter((x) => isInFilm(film, x) && (args.scene === undefined || x.clipId === hostOf(film, args.scene)))
      .map((x) => described(x, tell, starts)),
    ofScenesTakenOut: withoutScene(film, textItems(film)),
    automatic: {
      captions: auto.chapterCaptions,
      captionTemplate: auto.captionTemplate,
      credits: { enabled: auto.credits.enabled, template: auto.credits.template, closing: auto.credits.closing ? tell(auto.credits.closing, 'closing') : null, showMusic: auto.credits.showMusic, lines: auto.credits.lines.map((l, i) => tell(l, `credit/${i}`)) },
    },
    chapters: film.chapters.map((c, i) => ({ chapter: i + 1, title: c.title, atFilmSecond: short(c.time, 1) })),
  };
};

export const TEXT_READS: Readonly<Record<string, Read>> = {
  'text.options': options,
  'text.view': view,
};
