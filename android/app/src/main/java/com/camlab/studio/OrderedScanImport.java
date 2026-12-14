package com.camlab.studio;

/**
 * One active import. All mutating operations run on the UI thread; workers may
 * check an immutable ticket against the volatile active identity before using resources.
 */
final class OrderedScanImport {
    static final class Ticket {
        final int sources;
        private int processed, failed, pages;

        private Ticket(int sources) {
            this.sources = sources;
        }
    }

    static final class Summary {
        final int sources, processed, failed, pages, unprocessed;

        private Summary(Ticket ticket) {
            sources = ticket.sources;
            processed = ticket.processed;
            failed = ticket.failed;
            pages = ticket.pages;
            unprocessed = sources - processed;
        }
    }

    private volatile Ticket active;

    Ticket begin(int sources) {
        if (sources <= 0) throw new IllegalArgumentException("No scan inputs");
        Ticket ticket = new Ticket(sources);
        active = ticket;
        return ticket;
    }

    boolean isActive() { return active != null; }
    boolean isCurrent(Ticket ticket) { return ticket != null && active == ticket; }

    /** Reject out-of-order, duplicate or obsolete callbacks before they touch document pages. */
    Summary accept(Ticket ticket, int sourceIndex, int pageCount) {
        if (!isCurrent(ticket) || sourceIndex != ticket.processed || sourceIndex >= ticket.sources
                || pageCount < 0) return null;
        ticket.processed++;
        if (pageCount == 0) ticket.failed++;
        ticket.pages += pageCount;
        return new Summary(ticket);
    }

    Summary finish(Ticket ticket) {
        if (!isCurrent(ticket) || ticket.processed != ticket.sources) return null;
        active = null;
        return new Summary(ticket);
    }

    Summary cancel() {
        Ticket ticket = active;
        if (ticket == null) return null;
        active = null;
        return new Summary(ticket);
    }
}
