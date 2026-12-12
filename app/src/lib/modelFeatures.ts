// Which AI features have their models on this computer (the engine's `models.status`), so a screen can switch a control off and say why.
import { useEffect, useState } from 'react';
import { rpc } from './rpc';

export interface ModelFeatureStatus {
  id: string;
  available: boolean;
  missing: string[];
}

/**
 * A number that changes every time a model download ends (whichever screen started it). A screen that asks the engine what it can do adds
 * it to the effect that asks, so an extra downloaded on the spot («Descargar ahora») switches the feature on without reopening anything.
 */
export function useModelsRevision(): number {
  const [revision, setRevision] = useState(0);
  useEffect(() => window.muninn.models.onFinished(() => setRevision((n) => n + 1)), []);
  return revision;
}

/** True/false once the engine has answered, null while it has not (a screen should not block anything until it knows). */
export function useModelFeature(id: string): boolean | null {
  const [available, setAvailable] = useState<boolean | null>(null);
  const revision = useModelsRevision();
  useEffect(() => {
    let alive = true;
    void rpc<{ features: ModelFeatureStatus[] }>('models.status', {})
      .promise.then((reply) => {
        if (alive) {
          setAvailable(reply.features.find((f) => f.id === id)?.available ?? null);
        }
      })
      .catch(() => undefined);
    return () => {
      alive = false;
    };
  }, [id, revision]);
  return available;
}
