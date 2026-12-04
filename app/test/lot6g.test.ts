import { describe, expect, it } from 'vitest';
import { registerUserLabels, TRANSITION_FAMILIES, transitionFamily, transitionLabel } from '../src/lib/edit';
import { patchLook, tidyLook } from '../src/lib/look';
import { overlayLabel } from '../src/lib/overlay';

describe('lot 6g helpers', () => {
  it('3D and imported transitions have their families and names', () => {
    expect(TRANSITION_FAMILIES).toContain('3D');
    expect(TRANSITION_FAMILIES).toContain('Mis efectos');
    expect(transitionFamily('M3dCube')).toBe('3D');
    expect(transitionLabel('M3dCube')).toBe('Cubo 3D');
    registerUserLabels([{ id: 'user:cortina-mia', label: 'Cortina mía' }]);
    expect(transitionFamily('user:cortina-mia')).toBe('Mis efectos');
    expect(transitionLabel('user:cortina-mia')).toBe('Cortina mía');
    expect(transitionLabel('user:sin-registrar')).toBe('Sin registrar');
  });

  it('the xfade-style X* transitions have Spanish names and sit in the existing families', () => {
    expect(transitionFamily('XCoverLeft')).toBe('Deslizamientos');
    expect(transitionLabel('XCoverLeft')).toBe('Tapar hacia la izquierda');
    expect(transitionFamily('XSqueezeH')).toBe('Distorsión');
    expect(transitionFamily('XFadeSlow')).toBe('Fundidos');
  });

  it('the Cortinillas have their own family, in the picker order before Efectos', () => {
    expect(TRANSITION_FAMILIES).toContain('Cortinillas');
    expect(TRANSITION_FAMILIES.indexOf('Cortinillas')).toBeLessThan(TRANSITION_FAMILIES.indexOf('Efectos'));
    expect(transitionFamily('LumaSpiral')).toBe('Cortinillas');
    expect(transitionLabel('LumaSpiral')).toBe('Espiral');
    expect(transitionLabel('LumaBlindsDiagonal')).toBe('Persiana diagonal');
    expect(transitionFamily('luma')).toBe('Cortinillas');
    expect(transitionFamily('displacement')).toBe('Distorsión');
  });

  it('a look keeps its effect and drops the amount when the effect goes', () => {
    const withFx = patchLook(null, { fx: 'sketch', fxAmount: 0.5 });
    expect(withFx).toEqual({ fx: 'sketch', fxAmount: 0.5 });
    expect(tidyLook({ fxAmount: 0.5 })).toBeNull();
    expect(patchLook(withFx, { fx: null, fxAmount: null })).toBeNull();
  });

  it('particle overlays are called "Partículas"', () => {
    expect(overlayLabel({ kind: 'particles', source: 'particles:snow' } as never)).toBe('Partículas');
  });
});
