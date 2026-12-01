// Public entry of the renderer for the desktop app's live preview (the headless exporter bundles host/ instead).
export { FrameRenderer, type MediaProvider } from './renderer.js';
export { describeFrame, windowAt, ease, type RenderPlan, type PlanClip, type PlanTransition, type FrameState } from './plan.js';
export { listTransitions } from './transitionLibrary.js';
export { ensureTextFonts, TEXT_FONT } from './fonts.js';
