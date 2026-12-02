// Public entry of the renderer for the desktop app's live preview (the headless exporter bundles host/ instead).
export { FrameRenderer, type MediaProvider } from './renderer.js';
export { describeFrame, windowAt, ease, type RenderPlan, type PlanClip, type PlanTransition, type FrameState } from './plan.js';
export { listTransitions } from './transitionLibrary.js';
export { ensureTextFonts, ensureFontsFor, TEXT_FONT, FONT_CATALOG, type FontInfo } from './fonts.js';
export { measureItem, layoutText, safeRect, slotPosition, textState, drawTexts, type Rect as TextRect } from './text.js';
export { drawMapFrame, PALETTES, mapAttribution, type MapPalette } from './map/mapDraw.js';
export { drawMapInset, miniMapRect, miniMapPosition, nearestTrackIndex } from './map/miniMap.js';
export { VEHICLES, VEHICLE_BY_ID, VEHICLE_COLORS, vehicleFor, vehicleOrientation, vehicleColors, vehicleSvg, drawVehicle, isHexColor, type VehicleDef, type VehicleColors } from './map/vehicles.js';
export { loadGeo, type GeoData } from './map/geoData.js';
export { buildLegs, buildTimeline, cameraAt, markerAt, legVehicle, project as projectMercator, distanceKm } from './map/mapRoute.js';
export type { TextItem, TextAnimation, TextSecondary, PlanText, MapSpec, MapStop, MapStyle, MapTransport, MiniMapCorner, PlanMiniMap, ActiveText } from './plan.js';
export { default as TEXT_TEMPLATES } from './text-templates.json';
export { setTileProvider, planTiles, MAX_TILES, type TileProvider } from './map/tiles.js';
export * from './look.js';
export { planetView, planetSample, type PlanetMode, type PlanetView } from './planet.js';
export type { OverlayItem, OverlayMask, OverlayKey, OverlayMotion, OverlayAnimation, OverlayBlend, OverlayKind, PlanOverlay, ActiveOverlay, CollageSpec, PlanCollage } from './plan.js';
export { overlayPose, overlayBox, overlayDraw, collageDraws, collageSlots, collageTemplate, COLLAGE_TEMPLATES, STICKER_CATALOG, STICKER_GROUPS, SHAPES, boxAspect, refHeight, parseColor, type OverlayDraw, type CollageTemplate, type Slot, type StickerEntry, type Pose } from './overlay.js';
export { pathAt, withTrackedPosition, type TrackPoint, type TrackSpec, type TrackKeyframe } from './track.js';
