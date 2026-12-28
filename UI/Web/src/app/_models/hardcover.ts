export enum HardcoverKeyStatus {
  Missing = 0,
  Saved = 1,
  Accepted = 2,
  Rejected = 3,
  MissingPermission = 4,
  Unreachable = 5
}

/**
 * The server never sends the key itself
 */
export interface HardcoverKey {
  hasKey: boolean;
  status: HardcoverKeyStatus;
}

export interface HardcoverSyncSettings {
  syncRatings: boolean;
  syncGenres: boolean;
  /**
   * In both directions
   */
  syncWantToRead: boolean;
  /**
   * Only from Kavita to Hardcover
   */
  syncProgress: boolean;
}

export enum HardcoverShelfResult {
  Success = 0,
  EmptyLibrary = 1,
  Failed = 2,
  MissingPermission = 3
}

export interface HardcoverWantToRead {
  runUtc: string;
  result: HardcoverShelfResult;
  shelfCount: number;
  matchCount: number;
  addedToKavita: number;
  removedFromKavita: number;
  addedToHardcover: number;
  removedFromHardcover: number;
}

export interface HardcoverProgress {
  runUtc: string;
  result: HardcoverShelfResult;
  startedCount: number;
  updatedCount: number;
  finishedCount: number;
}

export interface HardcoverSync {
  settings: HardcoverSyncSettings;
  isRunning: boolean;
  lastRunUtc: string | null;
  hasFailed: boolean;
  bookCount: number;
  checkedCount: number;
  foundCount: number;
  ratedCount: number;
  genreCount: number;
  wantToRead: HardcoverWantToRead | null;
  progress: HardcoverProgress | null;
}
