// Standalone Part C practice keeps its sections in client state, so a refresh
// or reopen would otherwise land back on Extract 1 after the one-way lock.
// The lock is remembered per attempt on this device (the Full Exam persists its
// own server-side cursor instead).
// shortcut: device-local; the server one-way cursor accepts one boundary at a
// time from the start of the paper, so it cannot record a Part C-only jump.
// Move this server-side if cross-device resume of separate Part C is needed.

const keyFor = (attemptId: string) => `oet.listening.part-c-locked.${attemptId}`;

export function readPartCLock(attemptId: string | null | undefined): boolean {
  if (!attemptId) return false;
  try {
    return window.localStorage.getItem(keyFor(attemptId)) === '1';
  } catch {
    return false;
  }
}

export function writePartCLock(attemptId: string | null | undefined): void {
  if (!attemptId) return;
  try {
    window.localStorage.setItem(keyFor(attemptId), '1');
  } catch {
    // Private mode or blocked storage: the lock still holds for this session.
  }
}

export function clearPartCLock(attemptId: string | null | undefined): void {
  if (!attemptId) return;
  try {
    window.localStorage.removeItem(keyFor(attemptId));
  } catch {
    // Nothing to clear.
  }
}
