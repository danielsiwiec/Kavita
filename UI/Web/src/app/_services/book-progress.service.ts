import {HttpClient} from '@angular/common/http';
import {inject, Injectable, signal} from '@angular/core';
import {takeUntilDestroyed, toObservable} from '@angular/core/rxjs-interop';
import {catchError, debounceTime, EMPTY, filter, merge, switchMap} from 'rxjs';
import {environment} from '../../environments/environment';
import {IHasProgress} from '../_models/common/i-has-progress';
import {UserProgressUpdateEvent} from '../_models/events/user-progress-update-event';
import {BookProgress} from '../_models/progress/book-progress';
import {AccountService} from './account.service';
import {EVENTS, MessageHubService} from './message-hub.service';

/**
 * Turns the pages the user read into how far they really are in the book, for the books the server knows better about
 */
@Injectable({
  providedIn: 'root'
})
export class BookProgressService {
  private readonly http = inject(HttpClient);
  private readonly accountService = inject(AccountService);
  private readonly messageHub = inject(MessageHubService);

  private readonly inProgress = signal<BookProgress[]>([]);

  constructor() {
    const progressed = this.messageHub.messages$.pipe(
      filter(message => message.event === EVENTS.UserProgressUpdate),
      filter(message => (message.payload as UserProgressUpdateEvent).userId === this.accountService.userId())
    );

    merge(toObservable(this.accountService.userId), progressed).pipe(
      filter(() => this.accountService.userId() !== undefined),
      debounceTime(250),
      switchMap(() => this.http.get<BookProgress[]>(environment.apiUrl + 'bookprogress').pipe(catchError(() => EMPTY))),
      takeUntilDestroyed()
    ).subscribe(books => this.inProgress.set(books));
  }

  /**
   * The same progress, with as many pages read as match how far the user is. Not a whole number, so only for showing it
   */
  exact(type: 'series' | 'volume' | 'chapter', id: number, progress: IHasProgress): IHasProgress {
    const {pages, pagesRead} = progress;
    if (pagesRead <= 0 || pagesRead >= pages) return {pages, pagesRead};

    const books = this.inProgress().filter(book => book[`${type}Id` as const] === id);
    const difference = books.reduce((sum, book) => sum + book.percentage * book.pages - book.pagesRead, 0);
    // A tile can be older than the percentages for a moment, and has to stay in progress
    return {pages, pagesRead: Math.min(Math.max(pagesRead + difference, pages * 0.001), pages * 0.999)};
  }

  /**
   * Between 0 and 1. Undefined when the pages are all there is
   */
  percentage(chapterId: number): number | undefined {
    return this.inProgress().find(book => book.chapterId === chapterId)?.percentage;
  }
}
