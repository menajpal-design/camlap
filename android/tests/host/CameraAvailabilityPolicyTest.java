package com.camlab.studio;

import com.camlab.studio.CameraAvailabilityPolicy.Action;
import com.camlab.studio.CameraAvailabilityPolicy.Lens;

public final class CameraAvailabilityPolicyTest {
    private static void expect(Object expected, Object actual) {
        if (expected != actual) throw new AssertionError("Expected " + expected + ", got " + actual);
    }

    private static Action action(boolean hardware, boolean grant, boolean pending,
                                 boolean asked, boolean rationale, boolean user) {
        return CameraAvailabilityPolicy.action(hardware, grant, pending, asked, rationale, user);
    }

    public static void main(String[] args) {
        expect(Action.NO_CAMERA, action(false, true, false, false, false, true));
        expect(Action.BIND, action(true, true, false, true, false, false));
        expect(Action.WAIT, action(true, false, true, true, false, true));
        expect(Action.WAIT, action(true, true, true, true, false, false));
        expect(Action.REQUEST_PERMISSION, action(true, false, false, false, false, false));
        expect(Action.SHOW_PERMISSION_RETRY, action(true, false, false, true, true, false));
        expect(Action.REQUEST_PERMISSION, action(true, false, false, true, true, true));
        expect(Action.SHOW_SETTINGS, action(true, false, false, true, false, false));
        expect(Action.SHOW_SETTINGS, action(true, false, false, true, false, true));
        expect(Lens.NONE, CameraAvailabilityPolicy.selectLens(Lens.BACK, false, false));
        expect(Lens.FRONT, CameraAvailabilityPolicy.selectLens(Lens.BACK, false, true));
        expect(Lens.BACK, CameraAvailabilityPolicy.selectLens(Lens.FRONT, true, false));
        expect(Lens.FRONT, CameraAvailabilityPolicy.selectLens(Lens.FRONT, true, true));
        expect(Lens.BACK, CameraAvailabilityPolicy.selectLens(Lens.BACK, true, true));
        System.out.println("CameraAvailabilityPolicy: no hardware, grant, pending, denial, explicit retry, settings and lens fallbacks passed");
    }
}
