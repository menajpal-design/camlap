/* One revision-checked, atomic snapshot for the local library. No remote storage. */
const CAMLAB_LIBRARY_SCOPE = new URL('../', document.currentScript.src).pathname;

class CamLabLibraryStorage {
    constructor() {
        this.db = null;
        this.revision = 0;
    }

    async open() {
        return new Promise((resolve, reject) => {
            if (!globalThis.indexedDB) return reject(new Error('IndexedDB unavailable'));
            const request = indexedDB.open('camlab-library:' + CAMLAB_LIBRARY_SCOPE, 1);
            let done = false;
            const fail = error => {
                if (!done) {
                    done = true;
                    clearTimeout(timer);
                    reject(error);
                }
            };
            const timer = setTimeout(() => fail(new Error('Opening local database timed out')), 7000);
            request.onupgradeneeded = () => {
                if (!request.result.objectStoreNames.contains('snapshots')) {
                    request.result.createObjectStore('snapshots');
                }
            };
            request.onerror = () => fail(request.error);
            request.onblocked = () => fail(new Error('Local database is blocked'));
            request.onsuccess = () => {
                const db = request.result;
                if (done) { db.close(); return; }
                done = true;
                clearTimeout(timer);
                this.db = db;
                db.onversionchange = () => { db.close(); this.db = null; };
                resolve();
            };
        });
    }

    async read() {
        if (!this.db) await this.open();
        const snapshot = await new Promise((resolve, reject) => {
            const transaction = this.db.transaction('snapshots', 'readonly');
            const request = transaction.objectStore('snapshots').get('library');
            transaction.oncomplete = () => resolve(request.result);
            transaction.onabort = () => reject(transaction.error || new Error('Local read aborted'));
            transaction.onerror = () => reject(transaction.error || new Error('Local read failed'));
        });
        if (snapshot === undefined) return null;
        if (!snapshot || !Number.isSafeInteger(snapshot.revision) || snapshot.revision < 1
                || !Array.isArray(snapshot.documents) || !Array.isArray(snapshot.trashDocuments)
                || !Array.isArray(snapshot.folders)) {
            throw new Error('Local snapshot invalid; refusing to overwrite');
        }
        this.revision = snapshot.revision;
        return snapshot;
    }

    async write(library) {
        if (!this.db) throw new Error('Local database unavailable');
        const revision = this.revision + 1;
        await new Promise((resolve, reject) => {
            const tx = this.db.transaction('snapshots', 'readwrite', { durability: 'strict' });
            const store = tx.objectStore('snapshots');
            let failure;
            tx.oncomplete = resolve;
            tx.onabort = () => reject(failure || tx.error || new Error('Local write aborted'));
            tx.onerror = event => { failure ||= event.target.error; };
            const current = store.get('library');
            current.onsuccess = () => {
                // Detect a save from another tab (even an initial save from a second tab).
                if ((current.result === undefined ? 0 : current.result?.revision) !== this.revision) {
                    failure = new Error('A different tab updated the local library');
                    failure.name = 'CamLabLibraryConflict';
                    tx.abort();
                    return;
                }
                try {
                    store.put({ ...library, revision }, 'library');
                } catch (error) {
                    failure = error;
                    tx.abort();
                }
            };
        });
        this.revision = revision;
    }
}
