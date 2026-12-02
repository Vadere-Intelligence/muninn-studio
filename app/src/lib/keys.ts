/** The bits of a focused element the editor's shortcuts look at (an HTMLElement in the app; a plain object in the tests). */
export interface KeyTarget {
  tagName: string;
  isContentEditable?: boolean;
  getAttribute(name: string): string | null;
}

/** Widgets that use letters, arrows, Space, Delete... themselves: a single-key shortcut must leave them alone. */
const WIDGET_ROLES = new Set(['slider', 'spinbutton', 'textbox', 'searchbox', 'combobox', 'listbox', 'option', 'menu', 'menubar', 'menuitem', 'menuitemradio', 'menuitemcheckbox', 'tab', 'radio', 'switch', 'checkbox', 'tree', 'treeitem', 'grid', 'gridcell']);

/** Where the user types text: no shortcut at all (not even Ctrl+Z, which undoes the typing there). */
export function isTyping(t: KeyTarget | null): boolean {
  if (!t) {
    return false;
  }
  if (t.tagName === 'INPUT' || t.tagName === 'TEXTAREA' || t.isContentEditable) {
    return true;
  }
  const role = t.getAttribute('role');
  return role === 'textbox' || role === 'searchbox' || role === 'combobox' || role === 'spinbutton';
}

/**
 * True when the focused element handles this key itself, so a single-key editor shortcut (S, J/K/L, arrows, Delete, Space) must not
 * fire: text fields and native selects take every key, widgets with a role (sliders, tabs, menus, switches...) too, and buttons and
 * links are pressed with Space and Enter.
 */
export function ownsKey(t: KeyTarget | null, key: string): boolean {
  if (!t) {
    return false;
  }
  if (key === 'Escape') {
    // Escape closes the panel from any control (no widget uses it), except while typing, where it ends the typing.
    return isTyping(t);
  }
  if (isTyping(t) || t.tagName === 'SELECT' || t.tagName === 'OPTION') {
    return true;
  }
  const role = t.getAttribute('role');
  if (role && WIDGET_ROLES.has(role)) {
    return true;
  }
  if (key === ' ' || key === 'Enter') {
    return t.tagName === 'BUTTON' || t.tagName === 'A' || t.tagName === 'SUMMARY' || role === 'button' || role === 'link';
  }
  return false;
}
