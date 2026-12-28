import { describe, expect, it } from 'vitest';
import { cleanMenu, describeAction, keyOf, MAIN_MENU, pageById, percentRect, press, startingMenu, startSim, unreachable, type MenuButton, type MenuPage } from '../src/lib/disc';
import type { Project } from '../src/lib/types';

function button(id: string, x: number, y: number, extra: Partial<MenuButton> = {}): MenuButton {
  return { id, label: id, role: 'navigate', x, y, w: 300, h: 40, target: null, filmId: null, contentRef: null, up: id, down: id, left: id, right: id, ...extra };
}

/** main: play-all, film, chapters (column) -> chapters page: two chapters + back; the links are those the server computes. */
function pages(): MenuPage[] {
  const main: MenuPage = {
    id: MAIN_MENU,
    name: 'Menú',
    png: '/m/main.png',
    shape: 'triangle',
    animated: false,
    defaultButton: 'btn_play_all',
    buttons: [
      button('btn_play_all', 100, 300, { target: 'film1_all', down: 'btn_film_1', up: 'btn_chapters' }),
      button('btn_film_1', 100, 380, { target: 'film1', up: 'btn_play_all', down: 'btn_chapters' }),
      button('btn_chapters', 100, 460, { target: 'menu_chapters_1', up: 'btn_film_1', down: 'btn_play_all' }),
    ],
  };
  const chapters: MenuPage = {
    id: 'menu_chapters_1',
    name: 'Capítulos 1',
    png: '/m/ch.png',
    shape: 'line',
    animated: false,
    defaultButton: 'btn_ch_1',
    buttons: [
      button('btn_ch_1', 100, 300, { role: 'chapter', filmId: 'film1', contentRef: 'film1_c1', right: 'btn_ch_2', label: '1. Inicio' }),
      button('btn_ch_2', 500, 300, { role: 'chapter', filmId: 'film1', contentRef: 'film1_c2', left: 'btn_ch_1', down: 'btn_back', label: '2. Playa' }),
      button('btn_back', 100, 900, { target: MAIN_MENU, up: 'btn_ch_1' }),
    ],
  };
  chapters.buttons[0]!.down = 'btn_back';
  chapters.buttons[2]!.right = 'btn_back';
  return [main, chapters];
}

describe('menu simulator', () => {
  it('starts on the default button of the main menu', () => {
    expect(startSim(pages())).toEqual({ page: MAIN_MENU, focus: 'btn_play_all' });
  });

  it('moves with the arrow links and wraps like the disc', () => {
    const p = pages();
    let s = startSim(p);
    s = press(p, s, 'down').state;
    expect(s.focus).toBe('btn_film_1');
    s = press(p, s, 'down').state;
    s = press(p, s, 'down').state;
    expect(s.focus).toBe('btn_play_all');
    s = press(p, s, 'up').state;
    expect(s.focus).toBe('btn_chapters');
  });

  it('OK on a film plays it, on play-all plays everything, and says so in Spanish', () => {
    const p = pages();
    const all = press(p, startSim(p), 'ok');
    expect(all.action).toMatchObject({ kind: 'play', target: 'film1_all' });
    expect(describeAction(all.action, ['Viaje'])).toContain('todas las películas');
    const film = press(p, press(p, startSim(p), 'down').state, 'ok');
    expect(describeAction(film.action, ['Viaje al sur'])).toBe('Se reproduciría «Viaje al sur» y, al acabar, volverías al menú.');
  });

  it('OK on a navigation button opens the page on its default button; Esc goes back to the main menu', () => {
    const p = pages();
    let s = startSim(p);
    s = press(p, press(p, s, 'up').state, 'ok').state;
    expect(s).toEqual({ page: 'menu_chapters_1', focus: 'btn_ch_1' });
    const chapter = press(p, press(p, s, 'right').state, 'ok');
    expect(chapter.action).toMatchObject({ kind: 'play', chapter: 'film1_c2' });
    expect(describeAction(chapter.action, [])).toBe('Se reproduciría desde «2. Playa».');
    const back = press(p, s, 'back');
    expect(back.state.page).toBe(MAIN_MENU);
    expect(press(p, back.state, 'back').action.kind).toBe('none');
  });

  it('chapter buttons are reachable and the back button returns', () => {
    const p = pages();
    let s = { page: 'menu_chapters_1', focus: 'btn_ch_1' };
    s = press(p, s, 'down').state;
    expect(s.focus).toBe('btn_back');
    s = press(p, s, 'ok').state;
    expect(s.page).toBe(MAIN_MENU);
  });

  it('a lost focus (a new set of pages) falls back to the main menu', () => {
    const p = pages();
    expect(press(p, { page: 'gone', focus: 'x' }, 'ok').state).toEqual(startSim(p));
  });

  it('maps keyboard keys like a remote', () => {
    expect(keyOf({ key: 'ArrowUp' })).toBe('up');
    expect(keyOf({ key: 'ArrowLeft' })).toBe('left');
    expect(keyOf({ key: 'Enter' })).toBe('ok');
    expect(keyOf({ key: ' ' })).toBe('ok');
    expect(keyOf({ key: 'Escape' })).toBe('back');
    expect(keyOf({ key: 'a' })).toBeNull();
  });

  it('lays buttons over the picture as percentages of the 1920x1080 menu', () => {
    expect(percentRect({ x: 960, y: 540, w: 192, h: 108 })).toEqual({ left: '50%', top: '50%', width: '10%', height: '10%' });
  });

  it('finds buttons that the arrow keys cannot reach', () => {
    expect(unreachable(pages())).toEqual([]);
    const broken = pages();
    pageById(broken, MAIN_MENU)!.buttons[2]!.up = 'btn_chapters';
    pageById(broken, MAIN_MENU)!.buttons[1]!.down = 'btn_film_1';
    pageById(broken, MAIN_MENU)!.buttons[0]!.down = 'btn_play_all';
    expect(unreachable(broken).length).toBeGreaterThan(0);
  });

  it('follows the arrows through a long column', () => {
    const ids = ['a', 'b', 'c', 'd', 'e'];
    const column = ids.map((id, i) => button(id, 100, 300 + i * 80, { role: 'chapter', up: ids[(i + 4) % 5], down: ids[(i + 1) % 5] }));
    const page: MenuPage = { ...pages()[0]!, defaultButton: 'a', buttons: column };
    expect(unreachable([page])).toEqual([]);
    page.buttons.push(button('alone', 900, 300, { role: 'chapter' }));
    expect(unreachable([page])).toEqual([`${MAIN_MENU}:alone`]);
  });
});

describe('menu customisation', () => {
  it('sends only what differs from the defaults', () => {
    expect(cleanMenu({ template: 'cine', title: '  ', labels: { play_all: '', audio: '' }, animated: false })).toEqual({ template: 'cine' });
    expect(cleanMenu({ template: 'boda', title: ' Nuestro viaje ', labels: { play_all: 'Ver todo', audio: ' ' }, animated: true, musicFile: '/m/a.mp3', backgroundImage: '/p/x.jpg', chapterImages: { film1_c2: '/p/c.jpg' } })).toEqual({
      template: 'boda',
      title: 'Nuestro viaje',
      labels: { play_all: 'Ver todo' },
      backgroundImage: '/p/x.jpg',
      animated: true,
      musicFile: '/m/a.mp3',
      chapterImages: { film1_c2: '/p/c.jpg' },
    });
  });
});

describe('startingMenu', () => {
  const film = (...songs: string[]): Project => ({ films: [{ tracks: { audio: [{ songs: songs.map((file) => ({ file })) }] } }] }) as unknown as Project;

  it('moves and plays the first song on a Blu-ray', () => {
    expect(startingMenu(film('/a.mp3', '/b.mp3', '/a.mp3'), true, 'viaje')).toEqual({ template: 'viaje', animated: true, musicFile: '/a.mp3' });
    expect(startingMenu(film(), true)).toEqual({ template: 'cine', animated: true, musicFile: null });
  });

  it('is still and silent on a DVD', () => {
    expect(startingMenu(film('/a.mp3'), false)).toEqual({ template: 'cine', animated: false, musicFile: null });
  });
});
