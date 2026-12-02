import { Component } from 'react';
import { ErrorState } from './PageState';

const LOAD_FAILED_MESSAGE = 'This page could not be loaded. Please check your connection and reload the page.';
const CRASHED_MESSAGE = 'Something went wrong while showing this page. Please reload the page.';

// A failed lazy route import (network hiccup, new deployment) or a render error would otherwise unmount the whole
// app and leave a blank screen. This shows a friendly message with a Reload button instead.
// Give it a `resetKey` (e.g. the pathname) so navigating elsewhere clears the error.
export default class RouteErrorBoundary extends Component {
  constructor(props) {
    super(props);
    this.state = { error: null, resetKey: props.resetKey };
  }

  static getDerivedStateFromError(error) {
    return { error };
  }

  static getDerivedStateFromProps(props, state) {
    if (props.resetKey !== state.resetKey) return { error: null, resetKey: props.resetKey };
    return null;
  }

  componentDidCatch(error) {
    // Keep a trace for debugging; the user sees the friendly message.
    console.warn('Route failed to render:', error);
  }

  render() {
    const { error } = this.state;
    if (!error) return this.props.children;

    const text = String(error?.message || '');
    const isLoadError = /dynamically imported module|Importing a module script failed|error loading dynamically imported module|ChunkLoadError|Loading chunk/i.test(text)
      || error?.name === 'ChunkLoadError';

    return (
      <div role="alert">
        <ErrorState
          message={isLoadError ? LOAD_FAILED_MESSAGE : CRASHED_MESSAGE}
          onRefresh={() => window.location.reload()}
          refreshLabel="Reload"
        />
      </div>
    );
  }
}
