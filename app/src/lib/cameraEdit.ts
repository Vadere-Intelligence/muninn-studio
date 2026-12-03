import { createContext, useContext } from 'react';

/** The point of a camera path that is being edited on the preview. `nonce` changes each time the person picks a point, to bring the editing view back after playing. */
export interface CameraTarget {
  clipId: string;
  index: number;
  nonce: number;
}

export interface CameraEdit {
  target: CameraTarget | null;
  /** Called by the inspector: the point to edit, or null when it is not editing a path any more. */
  setTarget: (clipId: string | null, index?: number) => void;
}

export const CameraEditContext = createContext<CameraEdit>({ target: null, setTarget: () => undefined });

export function useCameraEdit(): CameraEdit {
  return useContext(CameraEditContext);
}
