export enum GoodreadsProfileStatus {
  Missing = 0,
  Saved = 1,
  Accepted = 2,
  Invalid = 3,
  NotPublic = 4,
  Unreachable = 5
}

export interface GoodreadsProfile {
  /**
   * 0 when there is none
   */
  userId: number;
  status: GoodreadsProfileStatus;
}

export interface GoodreadsSyncSettings {
  /**
   * Turns it off for Hardcover, as a book has one rating
   */
  syncRatings: boolean;
  /**
   * Like ratings
   */
  syncGenres: boolean;
  /**
   * Only from Goodreads to Kavita. The other direction is listed as changes
   */
  syncWantToRead: boolean;
  /**
   * Only listed as changes
   */
  syncProgress: boolean;
}

export enum GoodreadsShelvesResult {
  Success = 0,
  Incomplete = 1,
  Empty = 2,
  Failed = 3
}

export interface GoodreadsShelves {
  runUtc: string;
  result: GoodreadsShelvesResult;
  shelfCount: number;
  matchCount: number;
  addedToKavita: number;
  removedFromKavita: number;
}

export interface GoodreadsSync {
  settings: GoodreadsSyncSettings;
  isRunning: boolean;
  lastRunUtc: string | null;
  hasFailed: boolean;
  bookCount: number;
  checkedCount: number;
  foundCount: number;
  ratedCount: number;
  genreCount: number;
  shelves: GoodreadsShelves | null;
}

export enum GoodreadsChangeKind {
  WantToRead = 0,
  CurrentlyReading = 1,
  Read = 2,
  Remove = 3
}

/**
 * Something the user did in Kavita that is still to be done on Goodreads
 */
export interface GoodreadsChange {
  bookId: number;
  kind: GoodreadsChangeKind;
  title: string;
  author: string | null;
  url: string;
  finishedOn: string | null;
  isbn: string | null;
}

export interface GoodreadsChanges {
  changes: GoodreadsChange[];
  ignoredCount: number;
}
