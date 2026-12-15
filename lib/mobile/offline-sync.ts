// Offline Sync Module
// Manages offline content caching, attempt queuing, and sync-on-reconnect

import { encryptForStorage, decryptFromStorage, isEncryptionAvailable } from './offline-crypto';

const OFFLINE_DB_NAME = 'oet-offline';
const OFFLINE_DB_VERSION = 1;
const STORES = {
  content: 'content',
  attempts: 'attempts',
  vocabulary: 'vocabulary',
  meta: 'meta',
} as const;

export type OfflineAttempt = {
  id: string;
  subtest: string;
  contentId: string;
  payload: unknown;
  createdAt: string;
  synced: boolean;
};

type StoredOfflineAttempt = Omit<OfflineAttempt, 'payload'> & {
  payload: string;
  _encrypted: true;
  _conflict?: boolean;
};

type OfflineContent = {
  id: string;
  type: string;
  data: unknown;
  cachedAt: string;
  expiresAt: string;
};

type SyncStatus = {
  lastSyncedAt: string | null;
  pendingAttempts: number;
  cachedContentCount: number;
  isOnline: boolean;
};

function isBrowser(): boolean {
  return typeof window !== 'undefined' && typeof indexedDB !== 'undefined';
}

function openDb(): Promise<IDBDatabase> {
  return new Promise((resolve, reject) => {
    if (!isBrowser()) {
      reject(new Error('IndexedDB not available'));
      return;
    }

    const request = indexedDB.open(OFFLINE_DB_NAME, OFFLINE_DB_VERSION);

    request.onupgradeneeded = () => {
      const db = request.result;
      if (!db.objectStoreNames.contains(STORES.content)) {
        db.createObjectStore(STORES.content, { keyPath: 'id' });
      }
      if (!db.objectStoreNames.contains(STORES.attempts)) {
        const attemptsStore = db.createObjectStore(STORES.attempts, { keyPath: 'id' });
        attemptsStore.createIndex('synced', 'synced', { unique: false });
      }
      if (!db.objectStoreNames.contains(STORES.vocabulary)) {
        db.createObjectStore(STORES.vocabulary, { keyPath: 'id' });
      }
      if (!db.objectStoreNames.contains(STORES.meta)) {
        db.createObjectStore(STORES.meta, { keyPath: 'key' });
      }
    };

    request.onsuccess = () => resolve(request.result);
    request.onerror = () => reject(request.error);
  });
}

// Content Cache

/** Session-scoped encryption passphrase — set once per user session. */
let _encryptionKey: string | null = null;

/** Configure encryption for offline cache. Call after login with a user-unique key. */
export function setOfflineEncryptionKey(key: string): void {
  _encryptionKey = key.trim() || null;
}

/** Clear the in-memory key without deleting queued data. The same account can
 * decrypt its pending records after a later authenticated session; another
 * account cannot read them. */
export function clearOfflineEncryptionKey(): void {
  _encryptionKey = null;
}

export async function cacheContent(id: string, type: string, data: unknown): Promise<void> {
  const db = await openDb();
  const tx = db.transaction(STORES.content, 'readwrite');
  const store = tx.objectStore(STORES.content);

  // Encrypt data at rest when encryption is configured
  let storedData: unknown = data;
  let encrypted = false;
  if (_encryptionKey && isEncryptionAvailable()) {
    storedData = await encryptForStorage(data, _encryptionKey);
    encrypted = true;
  }

  const entry: OfflineContent = {
    id,
    type,
    data: storedData,
    cachedAt: new Date().toISOString(),
    expiresAt: new Date(Date.now() + 7 * 24 * 60 * 60 * 1000).toISOString(), // 7 days
  };

  // Tag as encrypted for transparent decryption on read
  (entry as Record<string, unknown>)._encrypted = encrypted;

  store.put(entry);
  return new Promise((resolve, reject) => {
    tx.oncomplete = () => resolve();
    tx.onerror = () => reject(tx.error);
  });
}

export async function getCachedContent(id: string): Promise<unknown | null> {
  const db = await openDb();
  const tx = db.transaction(STORES.content, 'readonly');
  const store = tx.objectStore(STORES.content);

  return new Promise((resolve, reject) => {
    const request = store.get(id);
    request.onsuccess = async () => {
      const entry = request.result as (OfflineContent & { _encrypted?: boolean }) | undefined;
      if (!entry) {
        resolve(null);
        return;
      }
      // Check expiry
      if (new Date(entry.expiresAt) < new Date()) {
        resolve(null);
        return;
      }
      // Decrypt if encrypted
      if (entry._encrypted && _encryptionKey) {
        const decrypted = await decryptFromStorage(entry.data as string, _encryptionKey);
        resolve(decrypted);
      } else {
        resolve(entry.data);
      }
    };
    request.onerror = () => reject(request.error);
  });
}

export async function clearExpiredContent(): Promise<number> {
  const db = await openDb();
  const tx = db.transaction(STORES.content, 'readwrite');
  const store = tx.objectStore(STORES.content);
  const now = new Date().toISOString();
  let cleared = 0;

  return new Promise((resolve, reject) => {
    const cursor = store.openCursor();
    cursor.onsuccess = () => {
      const result = cursor.result;
      if (result) {
        const entry = result.value as OfflineContent;
        if (entry.expiresAt < now) {
          result.delete();
          cleared++;
        }
        result.continue();
      } else {
        resolve(cleared);
      }
    };
    cursor.onerror = () => reject(cursor.error);
  });
}

// Offline Attempt Queue

export async function queueOfflineAttempt(
  subtest: string,
  contentId: string,
  payload: unknown,
  options: { id?: string } = {},
): Promise<string> {
  // Learner answers are sensitive attempt data. Fail closed rather than ever
  // putting an unencrypted answer into IndexedDB.
  if (!_encryptionKey || !isEncryptionAvailable()) {
    throw new Error('Offline answer encryption is unavailable.');
  }

  const db = await openDb();
  const tx = db.transaction(STORES.attempts, 'readwrite');
  const store = tx.objectStore(STORES.attempts);

  const id = options.id ?? (typeof crypto !== 'undefined' && typeof crypto.randomUUID === 'function' ? `offline-${crypto.randomUUID()}` : `offline-${Date.now()}-${Math.random().toString(36).slice(2, 8)}`);
  const encryptedPayload = await encryptForStorage(payload, _encryptionKey);
  const attempt: StoredOfflineAttempt = {
    id,
    subtest,
    contentId,
    payload: encryptedPayload,
    createdAt: new Date().toISOString(),
    synced: false,
    _encrypted: true,
  };

  store.put(attempt);
  return new Promise((resolve, reject) => {
    tx.oncomplete = () => resolve(id);
    tx.onerror = () => reject(tx.error);
  });
}

export async function getPendingAttempts(): Promise<OfflineAttempt[]> {
  const db = await openDb();
  const tx = db.transaction(STORES.attempts, 'readonly');
  const store = tx.objectStore(STORES.attempts);

  return new Promise((resolve, reject) => {
    const request = store.getAll();
    request.onsuccess = async () => {
      if (!_encryptionKey || !isEncryptionAvailable()) {
        resolve([]);
        return;
      }

      const entries = request.result as StoredOfflineAttempt[];
      const pending = await Promise.all(entries
        .filter((entry) => !entry.synced && entry._encrypted)
        .map(async (entry): Promise<OfflineAttempt | null> => {
          const payload = await decryptFromStorage(entry.payload, _encryptionKey!);
          if (payload === null) return null;
          return { ...entry, payload };
        }));
      resolve(pending.filter((entry): entry is OfflineAttempt => entry !== null));
    };
    request.onerror = () => reject(request.error);
  });
}

export async function markAttemptSynced(id: string): Promise<void> {
  const db = await openDb();
  const tx = db.transaction(STORES.attempts, 'readwrite');
  const store = tx.objectStore(STORES.attempts);

  return new Promise((resolve, reject) => {
    const request = store.get(id);
    request.onsuccess = () => {
      const entry = request.result as OfflineAttempt | undefined;
      if (entry) {
        entry.synced = true;
        store.put(entry);
      }
      resolve();
    };
    request.onerror = () => reject(request.error);
  });
}

/** Mark a queued record as reconciled with a newer server value. It is kept
 * encrypted for audit/recovery hygiene but excluded from future sync passes. */
export async function markAttemptConflict(id: string): Promise<void> {
  const db = await openDb();
  const tx = db.transaction(STORES.attempts, 'readwrite');
  const store = tx.objectStore(STORES.attempts);

  return new Promise((resolve, reject) => {
    const request = store.get(id);
    request.onsuccess = () => {
      const entry = request.result as StoredOfflineAttempt | undefined;
      if (entry) {
        entry.synced = true;
        entry._conflict = true;
        store.put(entry);
      }
      resolve();
    };
    request.onerror = () => reject(request.error);
  });
}

// Sync Engine

type SyncCallback = (attempt: OfflineAttempt) => Promise<boolean>;

export async function syncPendingAttempts(syncFn: SyncCallback): Promise<{ synced: number; failed: number }> {
  const pending = await getPendingAttempts();
  let synced = 0;
  let failed = 0;

  for (const attempt of pending) {
    try {
      const success = await syncFn(attempt);
      if (success) {
        await markAttemptSynced(attempt.id);
        synced++;
      } else {
        failed++;
      }
    } catch {
      failed++;
    }
  }

  // Update last sync timestamp
  if (synced > 0) {
    await setMeta('lastSyncedAt', new Date().toISOString());
  }

  return { synced, failed };
}

// Online/Offline Detection

export function isOnline(): boolean {
  if (!isBrowser()) return true;
  return navigator.onLine;
}

export function onConnectivityChange(callback: (online: boolean) => void): () => void {
  if (!isBrowser()) return () => {};

  const handleOnline = () => callback(true);
  const handleOffline = () => callback(false);

  window.addEventListener('online', handleOnline);
  window.addEventListener('offline', handleOffline);

  return () => {
    window.removeEventListener('online', handleOnline);
    window.removeEventListener('offline', handleOffline);
  };
}

// Auto-sync when coming back online
export function enableAutoSync(syncFn: SyncCallback): () => void {
  return onConnectivityChange(async (online) => {
    if (online) {
      await syncPendingAttempts(syncFn);
    }
  });
}

// Meta Store

async function setMeta(key: string, value: string): Promise<void> {
  const db = await openDb();
  const tx = db.transaction(STORES.meta, 'readwrite');
  tx.objectStore(STORES.meta).put({ key, value });
  return new Promise((resolve, reject) => {
    tx.oncomplete = () => resolve();
    tx.onerror = () => reject(tx.error);
  });
}

async function getMeta(key: string): Promise<string | null> {
  const db = await openDb();
  const tx = db.transaction(STORES.meta, 'readonly');

  return new Promise((resolve, reject) => {
    const request = tx.objectStore(STORES.meta).get(key);
    request.onsuccess = () => {
      const entry = request.result as { key: string; value: string } | undefined;
      resolve(entry?.value ?? null);
    };
    request.onerror = () => reject(request.error);
  });
}

// Status

export async function getOfflineSyncStatus(): Promise<SyncStatus> {
  try {
    const pending = await getPendingAttempts();
    const lastSynced = await getMeta('lastSyncedAt');

    const db = await openDb();
    const tx = db.transaction(STORES.content, 'readonly');
    const contentCount = await new Promise<number>((resolve, reject) => {
      const request = tx.objectStore(STORES.content).count();
      request.onsuccess = () => resolve(request.result);
      request.onerror = () => reject(request.error);
    });

    return {
      lastSyncedAt: lastSynced,
      pendingAttempts: pending.length,
      cachedContentCount: contentCount,
      isOnline: isOnline(),
    };
  } catch {
    return {
      lastSyncedAt: null,
      pendingAttempts: 0,
      cachedContentCount: 0,
      isOnline: isOnline(),
    };
  }
}

// Vocabulary Offline Cache

export async function cacheVocabularyTerms(terms: unknown[]): Promise<void> {
  const db = await openDb();
  const tx = db.transaction(STORES.vocabulary, 'readwrite');
  const store = tx.objectStore(STORES.vocabulary);

  for (const term of terms) {
    store.put(term);
  }

  return new Promise((resolve, reject) => {
    tx.oncomplete = () => resolve();
    tx.onerror = () => reject(tx.error);
  });
}

export async function getCachedVocabularyTerms(): Promise<unknown[]> {
  const db = await openDb();
  const tx = db.transaction(STORES.vocabulary, 'readonly');

  return new Promise((resolve, reject) => {
    const request = tx.objectStore(STORES.vocabulary).getAll();
    request.onsuccess = () => resolve(request.result);
    request.onerror = () => reject(request.error);
  });
}

// Clear All Offline Data

export async function clearOfflineData(): Promise<void> {
  if (!isBrowser()) return;

  return new Promise((resolve, reject) => {
    const request = indexedDB.deleteDatabase(OFFLINE_DB_NAME);
    request.onsuccess = () => resolve();
    request.onerror = () => reject(request.error);
  });
}

export function setStorageEncryptionKey(_key?: string | null): void {
  // Key derivation is automated via per-device salt and session
}

export function initOfflineDatabase(): Promise<IDBDatabase | null> {
  if (!isBrowser()) return Promise.resolve(null);
  return openDb();
}
