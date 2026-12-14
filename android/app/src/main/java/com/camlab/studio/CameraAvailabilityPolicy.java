package com.camlab.studio;

/** Pure permission/hardware policy. Gallery import is independent of every camera state. */
final class CameraAvailabilityPolicy {
    enum Action { NO_CAMERA, BIND, WAIT, REQUEST_PERMISSION, SHOW_PERMISSION_RETRY, SHOW_SETTINGS }
    enum Lens { BACK, FRONT, NONE }

    private CameraAvailabilityPolicy() {}

    static Action action(boolean hardwarePresent, boolean granted, boolean pending,
                         boolean askedBefore, boolean showRationale, boolean userInitiated) {
        if (!hardwarePresent) return Action.NO_CAMERA;
        if (pending) return Action.WAIT;
        if (granted) return Action.BIND;
        if (!askedBefore || (showRationale && userInitiated)) return Action.REQUEST_PERMISSION;
        return showRationale ? Action.SHOW_PERMISSION_RETRY : Action.SHOW_SETTINGS;
    }

    /** A missing preferred lens must not make another available lens unusable. */
    static Lens selectLens(Lens preferred, boolean back, boolean front) {
        if (preferred == Lens.FRONT && front) return Lens.FRONT;
        if (back) return Lens.BACK;
        return front ? Lens.FRONT : Lens.NONE;
    }
}
