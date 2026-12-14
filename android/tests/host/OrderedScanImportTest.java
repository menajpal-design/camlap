package com.camlab.studio;

import java.util.concurrent.atomic.AtomicBoolean;

public final class OrderedScanImportTest {
    private static void check(boolean yes, String problem) {
        if (!yes) throw new AssertionError(problem);
    }

    private static void summary(OrderedScanImport.Summary s, int sources, int processed,
                                int failed, int pages, int unprocessed) {
        check(s != null && s.sources == sources && s.processed == processed && s.failed == failed
                && s.pages == pages && s.unprocessed == unprocessed, "Wrong source/page summary");
    }

    public static void main(String[] args) throws InterruptedException {
        OrderedScanImport imports = new OrderedScanImport();
        OrderedScanImport.Ticket a = imports.begin(4);
        check(imports.finish(a) == null, "Do not finish with outstanding sources");
        check(imports.accept(a, 1, 1) == null, "Reject out-of-order page");
        summary(imports.accept(a, 0, 2), 4, 1, 0, 2, 3);
        check(imports.accept(a, 0, 2) == null, "Reject duplicate delivery");
        summary(imports.accept(a, 1, 0), 4, 2, 1, 2, 2);
        summary(imports.cancel(), 4, 2, 1, 2, 2);
        check(imports.accept(a, 2, 1) == null, "Ignore callback arriving after cancel");
        check(imports.cancel() == null && !imports.isActive(), "Cancellation is idempotent");

        OrderedScanImport.Ticket b = imports.begin(2);
        OrderedScanImport.Ticket c = imports.begin(3);
        check(imports.accept(b, 0, 1) == null, "A newer import supersedes the old ticket");
        check(imports.accept(c, 0, -1) == null, "Reject invalid page count");
        summary(imports.accept(c, 0, 0), 3, 1, 1, 0, 2);
        summary(imports.accept(c, 1, 2), 3, 2, 1, 2, 1);
        summary(imports.accept(c, 2, 1), 3, 3, 1, 3, 0);
        check(imports.accept(c, 3, 1) == null, "No out-of-range sources");
        summary(imports.finish(c), 3, 3, 1, 3, 0);
        check(imports.finish(c) == null, "No second completion");
        check(imports.accept(null, 0, 1) == null, "Reject missing ticket");

        OrderedScanImport.Ticket d = imports.begin(1);
        AtomicBoolean fresh = new AtomicBoolean();
        Thread checker = new Thread(() -> fresh.set(imports.isCurrent(d)));
        checker.start(); checker.join();
        check(fresh.get(), "Worker sees active ticket");
        imports.cancel();
        checker = new Thread(() -> fresh.set(imports.isCurrent(d)));
        checker.start(); checker.join();
        check(!fresh.get(), "Worker sees invalidated ticket");
        System.out.println("OrderedScanImport: ordered commit, stale/cancelled rejection, and truthful source vs page counts passed");
    }
}
