#!/bin/sh
set -eu
here=$(CDPATH='' cd -- "$(dirname -- "$0")" && pwd)
android=$(CDPATH='' cd -- "$here/../.." && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT HUP INT TERM
cat > "$work/Test.java" <<'JAVA'
package com.camlab.studio;
public class Test {
    private static void check(boolean ok) {
        if (!ok) throw new AssertionError("Signature state or crop invariant failed");
    }
    public static void main(String[] args) {
        SignatureInk ink = new SignatureInk();
        check(ink.bounds(5) == null);
        check(ink.begin(0, 0) && ink.commit());
        check(ink.at(0).size() == 1);
        SignatureInk.Box dot = ink.bounds(5);
        check(dot.width == 10 && dot.height == 10 && dot.left == -5 && dot.top == -5);
        ink.undo();
        check(!ink.hasInk() && ink.canRedo());
        check(ink.begin(10, 10));
        ink.add(26, 30);
        ink.cancel();
        check(!ink.hasInk() && ink.canRedo());
        ink.redo();
        check(ink.begin(4, 7));
        ink.add(44, 12);
        check(ink.commit());
        SignatureInk.Box line = ink.bounds(5);
        check(line.width == 54 && line.height == 22 && line.left == -5 && line.top == -5);
        ink.undo();
        check(ink.begin(8, 10) && ink.commit() && !ink.canRedo());
        check(ink.begin(0, 1));
        for (int i = 1; i <= SignatureInk.MAX_POINTS; i++) ink.add(i, i);
        check(!ink.commit() && ink.count() == 2);
        for (int i = 2; i < SignatureInk.MAX_STROKES; i++) check(ink.begin(i, i) && ink.commit());
        check(!ink.begin(500, 500));
        ink.clear();
        check(!ink.hasInk() && !ink.canRedo());
        check(ink.begin(0, 0));
        ink.add(5000, 5000);
        check(ink.commit() && ink.bounds(5) == null);
        System.out.println("Signature dot, line crop, cancellation, history and memory guards passed");
    }
}
JAVA
javac -d "$work" "$android/app/src/main/java/com/camlab/studio/SignatureInk.java" "$work/Test.java"
java -cp "$work" com.camlab.studio.Test
