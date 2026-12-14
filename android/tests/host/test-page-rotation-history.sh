#!/bin/sh
set -eu
here=$(CDPATH='' cd -- "$(dirname -- "$0")" && pwd)
android=$(CDPATH='' cd -- "$here/../.." && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT HUP INT TERM
cat > "$work/Test.java" <<'JAVA'
package com.camlab.studio;
public class Test {
    private static void check(boolean condition) {
        if (!condition) throw new AssertionError("Rotation history invariant failed");
    }
    public static void main(String[] args) {
        LastPageRotation<Object> history = new LastPageRotation<>();
        Object source = new Object(), scan = new Object(), edited = new Object();
        LastPageRotation.State<Object> before = new LastPageRotation.State<>(source, scan, edited);
        LastPageRotation.State<Object> after = new LastPageRotation.State<>(new Object(), new Object(), new Object());
        LastPageRotation.State<Object> moved = new LastPageRotation.State<>(after.cropSource, after.scan, after.edited);
        LastPageRotation.State<Object> conflicting = new LastPageRotation.State<>(after.cropSource, after.scan, new Object());
        check(history.record(before, after, LastPageRotation.MAX_BYTES));
        check(history.change(conflicting, false) == null);
        check(history.canUndo(moved) && !history.canRedo(moved));
        LastPageRotation.State<Object> undone = history.change(moved, false);
        check(undone.cropSource == source && undone.scan == scan && undone.edited == edited);
        check(history.change(undone, false) == null);
        check(history.change(undone, true) == after);
        check(!history.record(before, after, LastPageRotation.MAX_BYTES + 1));
        check(history.change(after, false) == null);
        check(!history.record(before, before, 0));
        System.out.println("Page rotation snapshot identity, undo/redo and memory guard passed");
    }
}
JAVA
javac -d "$work" "$android/app/src/main/java/com/camlab/studio/LastPageRotation.java" "$work/Test.java"
java -cp "$work" com.camlab.studio.Test
