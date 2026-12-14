package com.camlab.studio;

/** One bounded session entry, using immutable image identities rather than a page index. */
final class LastPageRotation<T> {
    static final long MAX_BYTES = 32L * 1024 * 1024;

    static final class State<T> {
        final T cropSource, scan, edited;
        State(T cropSource, T scan, T edited) {
            this.cropSource = cropSource;
            this.scan = scan;
            this.edited = edited;
        }
        boolean matches(State<T> other) {
            return other != null && cropSource == other.cropSource && scan == other.scan && edited == other.edited;
        }
    }

    private State<T> before, after;
    private boolean undone;

    boolean record(State<T> previous, State<T> next, long bytes) {
        before = null;
        after = null;
        undone = false;
        if (bytes < 0 || bytes > MAX_BYTES || previous == null || next == null || previous.matches(next)) return false;
        before = previous;
        after = next;
        return true;
    }

    boolean canUndo(State<T> selected) { return !undone && after != null && after.matches(selected); }
    boolean canRedo(State<T> selected) { return undone && before != null && before.matches(selected); }

    State<T> change(State<T> selected, boolean redo) {
        if (redo ? !canRedo(selected) : !canUndo(selected)) return null;
        undone = !redo;
        return redo ? after : before;
    }
}
