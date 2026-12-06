// Which AI features have their models on this computer (the engine's `models.status`), so a screen can switch a control off and say why.
import { useEffect, useState } from 'react';
import { rpc } from './rpc';

export interface ModelFeatureStatus {
  id: string;
  available: boolean;
  missing: string[];
}

/** True/false once the engine has answered, null while it has not (a screen should not block anything until it knows). */
export function useModelFeature(id: string): boolean | null {
  const [available, setAvailable] = useState<boolean | null>(null);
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
  }, [id]);
  return available;
}
