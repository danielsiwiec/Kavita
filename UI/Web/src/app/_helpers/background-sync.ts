import {Observable, switchMap, takeWhile, timer} from 'rxjs';

export interface BackgroundSyncStatus {
  isRunning: boolean;
  lastRunUtc: string | null;
}

/**
 * Asks for the status until the run ends. It may take a moment to start, and a short one may be over before it is seen running
 */
export function watchBackgroundSync<T extends BackgroundSyncStatus>(getStatus: () => Observable<T>, before: BackgroundSyncStatus | null) {
  return timer(500, 2000).pipe(
    switchMap(() => getStatus()),
    takeWhile(status => status.isRunning || status.lastRunUtc === before?.lastRunUtc, true)
  );
}
