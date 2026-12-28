/**
 * How far the user really is in a chapter. Pages of an EPUB are its files, which can be a line or half of the book
 */
export interface BookProgress {
  seriesId: number;
  volumeId: number;
  chapterId: number;
  pagesRead: number;
  pages: number;
  /** Between 0 and 1 */
  percentage: number;
}
