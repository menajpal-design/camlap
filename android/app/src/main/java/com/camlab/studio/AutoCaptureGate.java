package com.camlab.studio;

/** Main-thread decision state for a stable, one-shot document shutter. */
final class AutoCaptureGate {
    private static final int MIN_STABLE_FRAMES = 4;
    private static final int MIN_MISSING_FRAMES = 3;
    private static final long MIN_STABLE_MS = 650L;
    private static final long MAX_FRAME_GAP_MS = 1_400L;

    private boolean waitingForRemoval;
    private int stableFrames, missingFrames;
    private long stableSince, lastFrameAt = -1L;

    /** Reject tiny targets and border/full-frame detections before an automatic shot. */
    static boolean isUsableQuad(float[] quad) {
        if (quad.length != 8) return false;
        float twiceArea = 0f;
        for (int i = 0; i < 8; i += 2) {
            float x = quad[i], y = quad[i + 1];
            if (!(x >= 0.015f && x <= 0.985f && y >= 0.015f && y <= 0.985f)) return false;
            int next = (i + 2) % 8;
            twiceArea += x * quad[next + 1] - y * quad[next];
        }
        float area = Math.abs(twiceArea) * 0.5f;
        return area >= 0.10f && area <= 0.88f;
    }

    boolean onFrame(long now, boolean detected, boolean steady) {
        if (lastFrameAt >= 0 && now - lastFrameAt > MAX_FRAME_GAP_MS) {
            stableFrames = 0;
            missingFrames = 0;
        }
        lastFrameAt = now;
        if (!detected) {
            stableFrames = 0;
            if (waitingForRemoval && ++missingFrames >= MIN_MISSING_FRAMES) {
                waitingForRemoval = false;
            }
            return false;
        }
        missingFrames = 0;
        if (waitingForRemoval) return false;
        if (!steady || stableFrames == 0) {
            stableFrames = 1;
            stableSince = now;
            return false;
        }
        stableFrames++;
        return stableFrames >= MIN_STABLE_FRAMES && now - stableSince >= MIN_STABLE_MS;
    }

    void onCaptureStarted() {
        resetStability();
        waitingForRemoval = true;
    }

    void resetStability() {
        stableFrames = 0;
        missingFrames = 0;
        lastFrameAt = -1L;
    }

    boolean isWaitingForRemoval() {
        return waitingForRemoval;
    }
}
