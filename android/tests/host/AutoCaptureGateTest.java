package com.camlab.studio;

/** Run with android/tests/host/test-auto-capture.sh (no Android SDK required). */
public final class AutoCaptureGateTest {
    private static void check(boolean condition, String message) {
        if (!condition) throw new AssertionError(message);
    }

    private static float[] rect(float lo, float hi) {
        return new float[]{lo, lo, hi, lo, hi, hi, lo, hi};
    }

    public static void main(String[] args) {
        check(AutoCaptureGate.isUsableQuad(rect(.12f, .88f)), "inset document");
        check(!AutoCaptureGate.isUsableQuad(rect(0f, 1f)), "full-frame fallback");
        check(!AutoCaptureGate.isUsableQuad(rect(.45f, .53f)), "small target");
        check(!AutoCaptureGate.isUsableQuad(rect(Float.NaN, .9f)), "invalid outline");

        AutoCaptureGate gate = new AutoCaptureGate();
        check(!gate.onFrame(0, true, false), "initial frame");
        check(!gate.onFrame(230, true, true), "second frame");
        check(!gate.onFrame(460, true, true), "third frame");
        check(!gate.onFrame(600, true, true), "too early despite four frames");
        check(gate.onFrame(700, true, true), "steady and old enough");

        gate.onCaptureStarted();
        check(!gate.onFrame(1000, true, true), "same page remains blocked");
        check(!gate.onFrame(1200, false, false), "one missed frame");
        check(!gate.onFrame(1400, true, true), "one missed frame cannot rearm");
        check(gate.isWaitingForRemoval(), "still waiting for removal");
        for (long t = 1600; t <= 2000; t += 200) {
            check(!gate.onFrame(t, false, false), "no document never fires");
        }
        check(!gate.isWaitingForRemoval(), "three misses rearm next page");
        check(!gate.onFrame(2200, true, false), "new page");
        check(!gate.onFrame(2400, true, true), "new page settling");
        check(!gate.onFrame(2600, true, false), "motion resets stability");
        check(!gate.onFrame(2800, true, true), "not yet settled");
        check(!gate.onFrame(5000, true, true), "long frame gap resets");
        check(!gate.onFrame(5230, true, true), "settling frame 2");
        check(!gate.onFrame(5460, true, true), "settling frame 3");
        check(gate.onFrame(5690, true, true), "stable replacement page");

        gate.resetStability();
        check(!gate.onFrame(5900, true, true), "session transition clears history");
        System.out.println("AutoCaptureGate: outline, stability, motion and duplicate guards passed");
    }
}
