import { Component, type ReactNode } from "react";
import { ErrorFallback } from "../pages/ErrorFallback";
import { createTraceId, reportClientError } from "../telemetry/clientErrors";

interface ErrorBoundaryProps {
  children: ReactNode;
}

interface ErrorBoundaryState {
  /** Set while a render error is shown; the same id is the Fehler-ID and the report's traceId. */
  traceId?: string;
}

/**
 * Catches render errors below it, reports them once to `/api/client-errors` and shows the
 * `unexpected` fallback with the Fehler-ID. "Erneut versuchen" renders the children again.
 */
export class ErrorBoundary extends Component<ErrorBoundaryProps, ErrorBoundaryState> {
  state: ErrorBoundaryState = {};

  static getDerivedStateFromError(): ErrorBoundaryState {
    return { traceId: createTraceId() };
  }

  componentDidCatch(error: unknown): void {
    void reportClientError(error, { traceId: this.state.traceId });
  }

  private readonly retry = () => {
    this.setState({ traceId: undefined });
  };

  render(): ReactNode {
    if (this.state.traceId) {
      return (
        <ErrorFallback variant="unexpected" traceId={this.state.traceId} onAction={this.retry} />
      );
    }
    return this.props.children;
  }
}
