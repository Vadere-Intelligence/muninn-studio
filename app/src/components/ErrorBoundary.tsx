import * as React from 'react';
import { Button } from '@/components/ui/button';

interface Props {
  children: React.ReactNode;
  /** Goes back to the start screen. */
  onHome: () => void;
  /** Opens the project again (when one was open). */
  onReopen?: (() => void) | null;
  /** Changes when the screen changes: a new screen starts without the old error. */
  resetKey: string;
}

interface State {
  message: string | null;
  key: string;
}

/** A crash while drawing a screen shows a way out instead of an empty window. */
export class ErrorBoundary extends React.Component<Props, State> {
  state: State = { message: null, key: this.props.resetKey };

  static getDerivedStateFromError(error: unknown): Partial<State> {
    return { message: error instanceof Error ? error.message : String(error) };
  }

  static getDerivedStateFromProps(props: Props, state: State): Partial<State> | null {
    return props.resetKey !== state.key ? { key: props.resetKey, message: null } : null;
  }

  componentDidCatch(error: unknown, info: React.ErrorInfo): void {
    console.error('Screen crashed', error, info.componentStack);
  }

  render(): React.ReactNode {
    if (this.state.message === null) {
      return this.props.children;
    }
    return (
      <div role="alert" className="screen-in grid h-full place-items-center px-12">
        <div className="max-w-[560px] space-y-5 text-center">
          <h1 className="font-display text-3xl font-semibold tracking-tight">No ha podido ser</h1>
          <p className="text-muted-foreground">Algo ha fallado al mostrar esta pantalla.</p>
          <p className="text-sm text-muted-foreground select-text">{this.state.message}</p>
          <div className="flex justify-center gap-2">
            {this.props.onReopen ? (
              <Button variant="secondary" onClick={this.props.onReopen}>
                Reabrir el proyecto
              </Button>
            ) : null}
            <Button variant="primary" onClick={this.props.onHome}>
              Volver al inicio
            </Button>
          </div>
        </div>
      </div>
    );
  }
}
