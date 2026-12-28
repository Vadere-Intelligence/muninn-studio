// What the app decides that is not an edit of a film, for the agent server: the same functions the screens call, by name. As in `rules.ts`, here there is only
// the check of what came and the call; nothing may need a window. A query may take long: it says how far it is with `progress`, and stops with `signal`.
import { requestPower, runPowerCommand, isPowerAction } from '../../electron/power';
import { musicSongs, setSongs } from '@/lib/edit';
import { exportPlan, resolveSaved, sidecarPath, styleAvailable, uniquePalettes, withCrop, withHero, type CoverCrop, type CoverDesign, type CoverFormatId, type CoverImage, type CoverLoadReply, type CoverPalette } from '@/lib/covers';
import { cleanMenu, startingMenu, unreachable, type MenuCustomization, type MenuPage } from '@/lib/disc';
import { DEFAULT_CUSTOM, FORMATS, PROFILES, extensionOf, formatHint, profileHint, profileTitle, renderParams, settingsFor, suffixFor, type CustomChoice, type ProfileId } from '@/lib/exportProfiles';
import { playlistLibrarySongs, type MusicSuggestReply } from '@/lib/musicMatch';
import { changeablePages, DEFAULT_PAGES, dpiProblems, familyOf, normalisePages, pageStep, MAX_PAGES, type BookLayout } from '@/lib/photobook';
import { leftOutSongs, wholePlaylist } from '@/lib/playlist';
import { filledViews } from '@/lib/sections';
import { estimateFilmSeconds, moodForTheme, musicCut, proposeSongs, type LibrarySong } from '@/lib/startMusic';
import type { Project, ReframeMode, Song, SongInfo, Style } from '@/lib/types';
import { extras } from './extras';

export interface QueryContext {
  progress: (value: unknown) => void;
  signal: AbortSignal;
}

export type Query = (args: Record<string, unknown>, context: QueryContext) => unknown;

function current(project: Project): Song[] {
  return project.films[0] ? musicSongs(project.films[0]) : [];
}

export const QUERIES: Readonly<Record<string, Query>> = {
  // ---- a new film ----

  'playlist.leftOut': (a) => ({ files: leftOutSongs(current(a.project as Project), a.files as string[], a.infos as SongInfo[]) }),

  /** The film with every song back to its end; without `project` when there was nothing to put back. */
  'playlist.whole': (a) => {
    const project = a.project as Project;
    const songs = wholePlaylist(current(project), a.files as string[], a.infos as SongInfo[], new Map(Object.entries(a.credited as Record<string, Song>)));
    return { project: songs ? setSongs(project, songs) : undefined };
  },

  /** Songs of Muninn for a film: those that match the photos when the engine could look at them (`reply`), otherwise the ones for the mood of the theme. */
  'music.propose': (a) => {
    const reply = a.reply as MusicSuggestReply | undefined;
    const items = a.items as LibrarySong[];
    const chosen = reply?.available ? playlistLibrarySongs(reply, items) : proposeSongs(items, moodForTheme((a.theme as string | undefined) ?? null) ?? 'music-calm');
    return { songs: chosen };
  },

  'film.estimate': (a) => {
    const asked = { photos: a.photos as number, videos: a.videos as number, style: a.style as Style, photoSeconds: (a.photoSeconds as number | undefined) ?? null, intro: a.intro === true };
    const songs = a.songs as { title: string; seconds: number | null }[];
    return { seconds: estimateFilmSeconds({ ...asked, musicSeconds: songs.reduce((sum, s) => sum + (s.seconds ?? 0), 0) }), cut: musicCut({ ...asked, songs }) };
  },

  // ---- exporting ----

  'export.profiles': () => ({
    profiles: PROFILES.filter((p) => p.id !== 'custom').map((p) => ({ id: p.id, title: profileTitle(p.id), for: profileHint(p.id), settings: p.settings })),
    formats: FORMATS.map((x) => ({ id: x.id, name: x.label, extension: x.extension, about: formatHint(x.id) })),
  }),

  /** What `render.start` gets for the film, or for each of its sections, with the name the app would give the file. The path is put in by the engine. */
  'export.params': (a) => {
    const film = a.film as Project;
    const profile = a.profile as ProfileId;
    const settings = settingsFor(profile, { ...DEFAULT_CUSTOM, ...(a.custom as Partial<CustomChoice> | undefined) });
    const views = a.each === true ? filledViews(film) : [film];
    const reframe = (a.reframe as ReframeMode | undefined) ?? film.reframe ?? 'smart';
    const params = views.map((view) => renderParams(view, '', settings, { hw: a.hw === true ? 'auto' : null, reframe, canSmooth: a.canSmooth === true }));
    return { params, names: views.map((v) => v.name), suffix: suffixFor(profile), extension: extensionOf(settings.format) };
  },

  // ---- discs ----

  /** The menu the dialog starts with, for a film and the menu template of its theme. */
  'disc.startingMenu': (a) => startingMenu(a.film as Project, a.bluray === true, a.template as string | undefined),
  'disc.menu': (a) => cleanMenu(a.menu as MenuCustomization),
  'disc.unreachable': (a) => ({ buttons: unreachable(a.pages as MenuPage[]) }),

  // ---- covers ----

  /** A design with another main picture and another cut of it, and which styles it can have. */
  'covers.change': (a) => {
    let design = a.design as CoverDesign;
    if (a.hero) {
      design = withHero(design, a.hero as CoverImage);
    }
    if (a.crop) {
      design = withCrop(design, a.crop as Partial<CoverCrop>);
    }
    return { design };
  },
  'covers.styles': (a) => ({ styles: (a.styles as string[]).filter((id) => styleAvailable(id, a.design as CoverDesign, a.mapAvailable === true)) }),
  'covers.palettes': (a) => ({ palettes: uniquePalettes(a.palettes as CoverPalette[]) }),
  'covers.saved': (a) => resolveSaved(a.reply as CoverLoadReply),
  'covers.sidecar': (a) => ({ path: sidecarPath(a.film as string) }),
  'covers.exportPlan': (a) => ({ plan: exportPlan(new Set(a.formats as CoverFormatId[]), a.pdf === true, a.png === true) }),

  // ---- photobook ----

  /** How many pages a book of this format may have: what was asked for, rounded as the panel does, or what the panel starts with. */
  'photobook.pages': (a) => {
    const family = familyOf(a.format as string);
    const start = DEFAULT_PAGES[family];
    return { ...normalisePages((a.min as number | undefined) ?? start.min, (a.max as number | undefined) ?? Math.max(start.max, (a.min as number | undefined) ?? 0), family), family, step: pageStep(family), most: MAX_PAGES };
  },
  'photobook.look': (a) => {
    const layout = a.layout as BookLayout;
    return { lowResolution: dpiProblems(layout), changeable: changeablePages(layout, layout.pages.map((_, i) => i + 1)) };
  },

  // ---- the computer ----

  'power.request': async (a) => {
    if (!isPowerAction(a.action)) {
      throw new Error('not a power action');
    }
    await requestPower(a.action, { platform: process.platform, runner: runPowerCommand, fakeFile: (a.fakeFile as string | undefined) ?? null });
    return { asked: a.action };
  },

  ...extras,
};
