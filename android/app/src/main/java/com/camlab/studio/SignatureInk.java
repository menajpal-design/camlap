package com.camlab.studio;

import java.util.ArrayList;
import java.util.List;

/** Bounded session history of owned vectors; canceled gestures do not change committed ink. */
final class SignatureInk {
    static final int MAX_STROKES = 64, MAX_POINTS = 2048;
    static final long MAX_EXPORT_PIXELS = 4_000_000L;
    private final List<Stroke> ink = new ArrayList<>(), redo = new ArrayList<>();
    private Stroke pending;
    private boolean overflow;

    static final class Stroke {
        private final float[] coordinates = new float[MAX_POINTS * 2];
        private int points;
        int size() { return points; }
        float x(int point) { return coordinates[point * 2]; }
        float y(int point) { return coordinates[point * 2 + 1]; }
        private boolean append(float x, float y) {
            if (points > 0 && x == x(points - 1) && y == y(points - 1)) return true;
            if (points == MAX_POINTS) return false;
            coordinates[points * 2] = x;
            coordinates[points++ * 2 + 1] = y;
            return true;
        }
    }

    static final class Box {
        final int left, top, width, height;
        Box(int left, int top, int width, int height) {
            this.left = left; this.top = top; this.width = width; this.height = height;
        }
    }

    boolean begin(float x, float y) {
        if (ink.size() >= MAX_STROKES || !Float.isFinite(x) || !Float.isFinite(y)) return false;
        pending = new Stroke();
        overflow = false;
        add(x, y);
        return true;
    }

    void add(float x, float y) {
        if (pending != null && !overflow && Float.isFinite(x) && Float.isFinite(y))
            overflow = !pending.append(x, y);
    }

    boolean commit() {
        boolean valid = pending != null && !overflow && pending.size() > 0;
        if (valid) {
            ink.add(pending);
            redo.clear();
        }
        cancel();
        return valid;
    }

    void cancel() { pending = null; overflow = false; }
    void clear() { ink.clear(); redo.clear(); cancel(); }
    boolean hasInk() { return !ink.isEmpty(); }
    boolean canRedo() { return !redo.isEmpty(); }
    void undo() {
        cancel();
        if (hasInk()) redo.add(ink.remove(ink.size() - 1));
    }
    void redo() {
        cancel();
        if (canRedo()) ink.add(redo.remove(redo.size() - 1));
    }
    int count() { return ink.size(); }
    Stroke at(int index) { return ink.get(index); }
    Stroke pending() { return pending; }

    Box bounds(float padding) {
        if (!hasInk() || !Float.isFinite(padding) || padding < 0) return null;
        float minX = Float.POSITIVE_INFINITY, minY = minX, maxX = -minX, maxY = maxX;
        for (Stroke stroke : ink) for (int k = 0; k < stroke.size(); k++) {
            minX = Math.min(minX, stroke.x(k)); maxX = Math.max(maxX, stroke.x(k));
            minY = Math.min(minY, stroke.y(k)); maxY = Math.max(maxY, stroke.y(k));
        }
        int left = (int) Math.floor(minX - padding), top = (int) Math.floor(minY - padding);
        long width = (long) Math.ceil(maxX + padding) - left;
        long height = (long) Math.ceil(maxY + padding) - top;
        if (width < 1 || height < 1 || width > MAX_EXPORT_PIXELS || height > MAX_EXPORT_PIXELS
                || width * height > MAX_EXPORT_PIXELS) return null;
        return new Box(left, top, (int) width, (int) height);
    }
}
