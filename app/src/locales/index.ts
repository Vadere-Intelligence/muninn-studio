// The catalogues: one flat JSON file per area, merged here. Spanish is the reference for the key types; English must have the very same keys
// (a missing one is a compile error, an extra one fails test/i18n.test.ts).
import es_common from './es/common.json';
import es_start from './es/start.json';
import es_library from './es/library.json';
import es_editor from './es/editor.json';
import es_timeline from './es/timeline.json';
import es_inspector from './es/inspector.json';
import es_export from './es/export.json';
import es_audio from './es/audio.json';
import es_text from './es/text.json';
import es_overlay from './es/overlay.json';
import es_music from './es/music.json';
import es_settings from './es/settings.json';
import es_misc from './es/misc.json';
import es_main from './es/main.json';
import es_data from './es/data.json';
import es_errors from './es/errors.json';
import es_tools from './es/tools.json';
import es_models from './es/models.json';
import es_memories from './es/memories.json';
import es_devices from './es/devices.json';
import es_photobook from './es/photobook.json';
import es_covers from './es/covers.json';
import es_sections from './es/sections.json';
import en_common from './en/common.json';
import en_start from './en/start.json';
import en_library from './en/library.json';
import en_editor from './en/editor.json';
import en_timeline from './en/timeline.json';
import en_inspector from './en/inspector.json';
import en_export from './en/export.json';
import en_audio from './en/audio.json';
import en_text from './en/text.json';
import en_overlay from './en/overlay.json';
import en_music from './en/music.json';
import en_settings from './en/settings.json';
import en_misc from './en/misc.json';
import en_main from './en/main.json';
import en_data from './en/data.json';
import en_errors from './en/errors.json';
import en_tools from './en/tools.json';
import en_models from './en/models.json';
import en_memories from './en/memories.json';
import en_devices from './en/devices.json';
import en_photobook from './en/photobook.json';
import en_covers from './en/covers.json';
import en_sections from './en/sections.json';

export const es = {
  ...es_common,
  ...es_start,
  ...es_library,
  ...es_editor,
  ...es_timeline,
  ...es_inspector,
  ...es_export,
  ...es_audio,
  ...es_text,
  ...es_overlay,
  ...es_music,
  ...es_settings,
  ...es_misc,
  ...es_main,
  ...es_data,
  ...es_errors,
  ...es_tools,
  ...es_models,
  ...es_memories,
  ...es_devices,
  ...es_photobook,
  ...es_covers,
  ...es_sections,
};

export const en: { [K in keyof typeof es]: string } = {
  ...en_common,
  ...en_start,
  ...en_library,
  ...en_editor,
  ...en_timeline,
  ...en_inspector,
  ...en_export,
  ...en_audio,
  ...en_text,
  ...en_overlay,
  ...en_music,
  ...en_settings,
  ...en_misc,
  ...en_main,
  ...en_data,
  ...en_errors,
  ...en_tools,
  ...en_models,
  ...en_memories,
  ...en_devices,
  ...en_photobook,
  ...en_covers,
  ...en_sections,
};

type Base<K> = K extends `${infer B}_${'zero' | 'one' | 'two' | 'few' | 'many' | 'other'}` ? B : K;
/** Every message key (plural variants count as one). Typing `t('...')` against it makes a mistyped key a compile error. */
export type TKey = Base<keyof typeof es & string>;
export const AREAS = ['common', 'start', 'library', 'editor', 'timeline', 'inspector', 'export', 'audio', 'text', 'overlay', 'music', 'settings', 'misc', 'main', 'data', 'errors', 'tools'] as const;
